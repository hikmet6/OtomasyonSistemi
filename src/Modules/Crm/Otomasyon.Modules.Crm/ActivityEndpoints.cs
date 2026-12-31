using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Crm.Persistence;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.SharedKernel;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Modules.Crm;

/// <summary>What happened with a company, the newest first. Whoever may manage activities edits and deletes anybody's.</summary>
internal static class ActivityEndpoints
{
    private const string StaleMessage = "Aktivite siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.";
    private const string ChangedBeforeDeleteMessage = "Aktivite bu sırada başka biri tarafından değiştirildi, silinmedi. Yeni halini okuyup gerekiyorsa yeniden silin.";
    private const string DeletedMessage = "Bu aktivite kaydedildikten sonra silinmiş.";

    public static void Map(IEndpointRouteBuilder api)
    {
        var activities = api.MapGroup("/crm/parties/{id:guid}/activities");
        activities.MapGet("/", ListAsync).RequireAuthorization(PermissionPolicy.For(CrmPermissions.ActivitiesView));

        var manage = activities.MapGroup("").RequireAuthorization(PermissionPolicy.For(CrmPermissions.ActivitiesManage)).PublishesLive(LiveTopic.PartyCrm);
        manage.MapPost("/", CreateAsync);
        manage.MapPut("/{activityId:guid}", UpdateAsync);
        manage.MapDelete("/{activityId:guid}", DeleteAsync);
    }

    private static async Task<IResult> ListAsync(
        Guid id, int? skip, int? take, IPartyDirectory parties, IUserDirectory users, CrmAccess access, CrmDbContext db, CancellationToken cancellationToken)
    {
        var (from, count) = (skip ?? 0, take ?? ActivityLimits.PageSize);
        if (CrmRules.CheckPage(from, count) is { } problem)
        {
            return ApiProblems.Validation(problem);
        }

        if (await parties.FindAsync(id, cancellationToken) is null)
        {
            return Results.NotFound();
        }

        var all = db.Activities.AsNoTracking().Where(a => a.PartyId == id);
        var total = await all.CountAsync(cancellationToken);
        var rows = await all
            .OrderByDescending(a => a.OccurredAt).ThenByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id)
            .Skip(from).Take(count).ToListAsync(cancellationToken);
        return Results.Ok(new ActivityPage(await ToInfosAsync(rows, users, await access.SeesContactsAsync(), cancellationToken), total));
    }

    /// <summary>The same key answers the activity it made (200), as it is by now; a new one is 201.</summary>
    private static async Task<IResult> CreateAsync(
        Guid id, SaveActivityRequest request, IPartyDirectory parties, IUserDirectory users, CrmAccess access, CrmDbContext db, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        if (CrmRules.CheckKey(request.IdempotencyKey) is { } key)
        {
            return ApiProblems.Validation(key);
        }

        if (await parties.FindAsync(id, cancellationToken) is null)
        {
            return Results.NotFound();
        }

        var activityId = CrmRules.IdOf("activity", id, request.IdempotencyKey!);
        var seesContacts = await access.SeesContactsAsync();
        if (await MadeBeforeAsync(db, activityId, users, seesContacts, cancellationToken) is { } before)
        {
            return before;
        }

        var (clean, problem) = CrmRules.Check(request, clock.GetUtcNow());
        if (problem is not null)
        {
            return ApiProblems.Validation(problem);
        }

        var activity = new Activity { Id = activityId, PartyId = id };
        if (await CopyAsync(clean!, activity, seesContacts, db, cancellationToken) is { } refused)
        {
            return ApiProblems.Validation(refused);
        }

        db.Activities.Add(activity);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
        {
            // The same form was sent twice at once and the other one won.
            if (await MadeBeforeAsync(db, activityId, users, seesContacts, cancellationToken) is { } winner)
            {
                return winner;
            }

            throw;
        }

        // Once written, a caller who hangs up stops nothing: the live signal of the answer goes out.
        return Results.Created($"/api/crm/parties/{id}/activities/{activity.Id}", await ToInfoAsync(activity, users, seesContacts, CancellationToken.None));
    }

    private static async Task<IResult> UpdateAsync(
        Guid id, Guid activityId, SaveActivityRequest request, IUserDirectory users, CrmAccess access, CrmDbContext db, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var activity = await db.Activities.SingleOrDefaultAsync(a => a.Id == activityId && a.PartyId == id, cancellationToken);
        if (activity is null)
        {
            return Results.NotFound();
        }

        if (RowVersions.IsStale(request.RowVersion, activity.RowVersion))
        {
            return ApiProblems.Conflict(StaleMessage);
        }

        var (clean, problem) = CrmRules.Check(request, clock.GetUtcNow());
        if (problem is not null)
        {
            return ApiProblems.Validation(problem);
        }

        var seesContacts = await access.SeesContactsAsync();
        if (await CopyAsync(clean!, activity, seesContacts, db, cancellationToken) is { } refused)
        {
            return ApiProblems.Validation(refused);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApiProblems.Conflict(StaleMessage);
        }

        return Results.Ok(await ToInfoAsync(activity, users, seesContacts, CancellationToken.None));
    }

    /// <summary>
    /// The row stays with its kind, its time and who deleted it; the text, the person's name and the link to the person are
    /// personal data and go (KVKK). Nothing brings them back, so a text changed since the caller read it is not deleted (409).
    /// One that is deleted already is not found.
    /// </summary>
    private static async Task<IResult> DeleteAsync(
        Guid id, Guid activityId, [FromBody] DeleteActivityRequest request, ICurrentUser user, CrmDbContext db, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var activity = await db.Activities.SingleOrDefaultAsync(a => a.Id == activityId && a.PartyId == id, cancellationToken);
        if (activity is null)
        {
            return Results.NotFound();
        }

        if (RowVersions.IsStale(request.RowVersion, activity.RowVersion))
        {
            return ApiProblems.Conflict(ChangedBeforeDeleteMessage);
        }

        (activity.DeletedAt, activity.DeletedBy) = (clock.GetUtcNow(), user.UserId);
        (activity.Text, activity.ContactId, activity.ContactName) = (string.Empty, null, null);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApiProblems.Conflict(ChangedBeforeDeleteMessage);
        }

        return Results.NoContent();
    }

    /// <summary>
    /// Copies a checked form onto the row. The person is looked up only when another one is chosen, so the name written then
    /// stays. Who may not see the persons cannot choose one either, and leaves the one written; so does a form that was opened
    /// before the caller got that right and names nobody.
    /// </summary>
    private static async Task<CrmProblem?> CopyAsync(
        SaveActivityRequest clean, Activity activity, bool seesContacts, CrmDbContext db, CancellationToken cancellationToken)
    {
        if (!seesContacts)
        {
            if (clean.ContactId is not null)
            {
                return new("contactId", "İlgili kişileri görme yetkiniz yok; kişi seçmeden kaydedin.");
            }
        }
        else if (clean.ContactId != activity.ContactId && (clean.ContactShown || clean.ContactId is not null))
        {
            string? name = null;
            if (clean.ContactId is { } chosen)
            {
                name = await db.Contacts.Where(c => c.Id == chosen && c.PartyId == activity.PartyId).Select(c => c.FullName).SingleOrDefaultAsync(cancellationToken);
                if (name is null)
                {
                    return new("contactId", "Bu carinin ilgili kişilerinden birini seçin.");
                }
            }

            (activity.ContactId, activity.ContactName) = (clean.ContactId, name);
        }

        activity.Kind = clean.Kind;
        activity.OccurredAt = clean.OccurredAt;
        activity.Text = clean.Text;
        return null;
    }

    private static async Task<IResult?> MadeBeforeAsync(
        CrmDbContext db, Guid activityId, IUserDirectory users, bool seesContacts, CancellationToken cancellationToken)
    {
        var made = await db.Activities.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(a => a.Id == activityId, cancellationToken);
        return made is null ? null
            : made.DeletedAt is not null ? ApiProblems.Conflict(DeletedMessage)
            : Results.Ok(await ToInfoAsync(made, users, seesContacts, cancellationToken));
    }

    private static async Task<ActivityInfo> ToInfoAsync(Activity activity, IUserDirectory users, bool seesContacts, CancellationToken cancellationToken) =>
        (await ToInfosAsync([activity], users, seesContacts, cancellationToken))[0];

    private static async Task<IReadOnlyList<ActivityInfo>> ToInfosAsync(
        IReadOnlyList<Activity> rows, IUserDirectory users, bool seesContacts, CancellationToken cancellationToken)
    {
        Guid[] ids = [.. rows.SelectMany(a => new[] { a.CreatedBy, a.UpdatedBy }).OfType<Guid>().Distinct()];
        var names = await users.FindManyAsync(ids, cancellationToken);
        string? NameOf(Guid? user) => user is { } known && names.TryGetValue(known, out var found) ? found.FullName : null;

        return
        [
            .. rows.Select(a => new ActivityInfo(
                a.Id, a.PartyId, a.Kind, a.OccurredAt, seesContacts ? a.ContactId : null, seesContacts ? a.ContactName : null, a.Text,
                a.CreatedAt, NameOf(a.CreatedBy), a.UpdatedAt, NameOf(a.UpdatedBy), a.RowVersion, seesContacts)),
        ];
    }
}
