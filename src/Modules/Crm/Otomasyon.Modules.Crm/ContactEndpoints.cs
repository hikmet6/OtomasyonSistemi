using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Crm.Persistence;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Modules.Crm;

/// <summary>The contact persons of a company card. There is no delete: a person is made passive, and the fields may be emptied.</summary>
internal static class ContactEndpoints
{
    private const string StaleMessage = "İlgili kişi siz düzenlerken başka biri tarafından değiştirildi; yeniden açın.";

    public static void Map(IEndpointRouteBuilder api)
    {
        var contacts = api.MapGroup("/crm/parties/{id:guid}/contacts");
        contacts.MapGet("/", ListAsync).RequireAuthorization(PermissionPolicy.For(CrmPermissions.ContactsView));

        var manage = contacts.MapGroup("").RequireAuthorization(PermissionPolicy.For(CrmPermissions.ContactsManage)).PublishesLive(LiveTopic.PartyCrm);
        manage.MapPost("/", CreateAsync);
        manage.MapPut("/{contactId:guid}", UpdateAsync);
    }

    /// <summary>Every person of the company, the active ones first; without the details permission the personal fields are null.</summary>
    private static async Task<IResult> ListAsync(Guid id, IPartyDirectory parties, CrmAccess access, CrmDbContext db, CancellationToken cancellationToken)
    {
        if (await parties.FindAsync(id, cancellationToken) is null)
        {
            return Results.NotFound();
        }

        var details = await access.SeesContactDetailsAsync();
        return Results.Ok(await db.Contacts.AsNoTracking()
            .Where(c => c.PartyId == id)
            .OrderByDescending(c => c.IsActive).ThenBy(c => c.FullName).ThenBy(c => c.Id)
            .Select(c => new ContactInfo(
                c.Id, c.PartyId, c.FullName, c.Role,
                details ? c.Mobile : null, details ? c.Phone : null, details ? c.Email : null, details ? c.Note : null,
                c.IsActive, c.RowVersion))
            .ToListAsync(cancellationToken));
    }

    /// <summary>The same key answers the person it made (200), as he or she is by now; a new one is 201.</summary>
    private static async Task<IResult> CreateAsync(
        Guid id, SaveContactRequest request, IPartyDirectory parties, CrmDbContext db, CancellationToken cancellationToken)
    {
        if (CrmRules.CheckKey(request.IdempotencyKey) is { } key)
        {
            return ApiProblems.Validation(key);
        }

        if (await parties.FindAsync(id, cancellationToken) is null)
        {
            return Results.NotFound();
        }

        var contactId = CrmRules.IdOf("contact", id, request.IdempotencyKey!);
        if (await MadeBeforeAsync(db, contactId, cancellationToken) is { } before)
        {
            return before;
        }

        var (clean, problem) = CrmRules.Check(request);
        if (problem is not null)
        {
            return ApiProblems.Validation(problem);
        }

        var contact = new Contact { Id = contactId, PartyId = id };
        Copy(clean!, contact);
        db.Contacts.Add(contact);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
        {
            // The same form was sent twice at once and the other one won.
            if (await MadeBeforeAsync(db, contactId, cancellationToken) is { } winner)
            {
                return winner;
            }

            throw;
        }

        return Results.Created($"/api/crm/parties/{id}/contacts/{contact.Id}", ToInfo(contact));
    }

    private static async Task<IResult> UpdateAsync(
        Guid id, Guid contactId, SaveContactRequest request, CrmDbContext db, CancellationToken cancellationToken)
    {
        var contact = await db.Contacts.SingleOrDefaultAsync(c => c.Id == contactId && c.PartyId == id, cancellationToken);
        if (contact is null)
        {
            return Results.NotFound();
        }

        if (RowVersions.IsStale(request.RowVersion, contact.RowVersion))
        {
            return ApiProblems.Conflict(StaleMessage);
        }

        var (clean, problem) = CrmRules.Check(request);
        if (problem is not null)
        {
            return ApiProblems.Validation(problem);
        }

        Copy(clean!, contact);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApiProblems.Conflict(StaleMessage);
        }

        return Results.Ok(ToInfo(contact));
    }

    private static async Task<IResult?> MadeBeforeAsync(CrmDbContext db, Guid contactId, CancellationToken cancellationToken) =>
        await db.Contacts.AsNoTracking().SingleOrDefaultAsync(c => c.Id == contactId, cancellationToken) is { } made ? Results.Ok(ToInfo(made)) : null;

    private static void Copy(SaveContactRequest clean, Contact contact)
    {
        contact.FullName = clean.FullName;
        contact.Role = clean.Role;
        contact.Mobile = clean.Mobile;
        contact.Phone = clean.Phone;
        contact.Email = clean.Email;
        contact.Note = clean.Note;
        contact.IsActive = clean.IsActive;
    }

    // Whole, for the answers of a write: who may write sees the personal fields.
    private static ContactInfo ToInfo(Contact c) =>
        new(c.Id, c.PartyId, c.FullName, c.Role, c.Mobile, c.Phone, c.Email, c.Note, c.IsActive, c.RowVersion);
}
