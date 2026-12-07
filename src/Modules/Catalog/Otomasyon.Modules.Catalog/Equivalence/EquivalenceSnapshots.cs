using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Otomasyon.Modules.Catalog.Belts;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;

namespace Otomasyon.Modules.Catalog.Equivalence;

/// <summary>
/// The dictionary snapshot in memory, keyed by <see cref="EquivalenceState.Version"/>: a card save reads one row, not
/// the tables. The category tree, brand names and belt profiles do not raise the version (they change no key), so a save
/// that changes them calls <see cref="Invalidate"/> (<see cref="EquivalenceSourceInterceptor"/>); a category or brand
/// the snapshot does not know also reloads it (a row written straight to the database, as a test or an import does).
/// </summary>
internal sealed class EquivalenceSnapshots
{
    private readonly Lock gate = new();
    private long stamp;
    private (EquivalenceDictionary Dictionary, long Stamp)? current;

    public void Invalidate() => Interlocked.Increment(ref stamp);

    public async Task<EquivalenceDictionary> GetAsync(CatalogDbContext db, Guid? categoryId, Guid? brandId, CancellationToken cancellationToken)
    {
        var wanted = Interlocked.Read(ref stamp);
        var version = await db.EquivalenceStates.AsNoTracking().Where(s => s.Id == EquivalenceState.SingleId).Select(s => s.Version).SingleAsync(cancellationToken);
        if (current is { } cached && cached.Dictionary.Version == version && cached.Stamp == wanted
            && (categoryId is not { } category || cached.Dictionary.Category(category) is not null)
            && (brandId is not { } brand || cached.Dictionary.BrandNames.ContainsKey(brand)))
        {
            return cached.Dictionary;
        }

        var loaded = await LoadAsync(db, version, cancellationToken);
        lock (gate)
        {
            if (current is not { } now || now.Dictionary.Version < version || (now.Dictionary.Version == version && now.Stamp <= wanted))
            {
                current = (loaded, wanted);
            }
        }

        return loaded;
    }

    /// <summary>Reads the tables. The version is read first, so the rows are at least that new: a card stamped with it is never newer than its key.</summary>
    private static async Task<EquivalenceDictionary> LoadAsync(CatalogDbContext db, long version, CancellationToken cancellationToken)
    {
        var categories = await db.Categories.AsNoTracking()
            .Select(c => new CategoryNode(c.Id, c.ParentId, c.EquivalenceMode, c.CodeScheme)).ToListAsync(cancellationToken);
        var affixes = (await db.AffixDefinitions.AsNoTracking().Where(a => a.IsActive).ToListAsync(cancellationToken))
            .Select(a => new AffixEntry(a.Id, a.Token, a.Position, a.CategoryId, a.BrandId, a.Classes, a.Effect));
        var aliases = await db.BaseCodeAliases.AsNoTracking()
            .Select(a => new AliasEntry(a.CategoryId, a.FromCode, a.ToCode, a.Kind)).ToListAsync(cancellationToken);
        var rules = await db.CodeRules.AsNoTracking().Select(r => new RuleEntry(r.CategoryId, r.FromPattern, r.ToPattern)).ToListAsync(cancellationToken);
        var relations = await db.EquivalenceClassRelations.AsNoTracking().Select(r => new ClassRelation(r.ClassA, r.ClassB)).ToListAsync(cancellationToken);
        var brands = await db.Brands.AsNoTracking().ToDictionaryAsync(b => b.Id, b => b.Name, cancellationToken);
        var profiles = await db.BeltProfiles.AsNoTracking()
            .Select(p => new BeltProfileInfo(
                p.Id, p.Code, p.CanonicalCode, p.Kind, p.Structure, p.TopWidthMm, p.DefaultLengthType, p.EffectiveOffsetMm, p.OuterOffsetMm, p.IsActive))
            .ToListAsync(cancellationToken);
        return new EquivalenceDictionary(version, categories, affixes, aliases, rules, relations, brands, profiles);
    }
}

/// <summary>
/// What the catalog tells the rest of the system after it writes: a card saved, a group of cards re-keyed, the
/// definitions changed (dictionary, relations, aliases, exceptions, groups), a base code's sizes saved, or the reference
/// data changed (categories, brands, units, size roles). Publishers call it after their transaction commits and await
/// it, so the search index (issue 08) has the change before the request answers: whoever saved can search for it at once.
/// </summary>
internal interface ICatalogChangeFeed
{
    Task ProductSavedAsync(Guid productId);

    Task ProductsRecomputedAsync(IReadOnlyList<Guid> productIds);

    Task DefinitionsChangedAsync();

    Task BaseCodeSavedAsync(Guid baseCodeId);

    Task ReferenceDataChangedAsync();
}

/// <summary>A listener of <see cref="ICatalogChangeFeed"/>; it must not throw (a failure must not fail the save).</summary>
internal interface ICatalogChangeSubscriber
{
    Task ProductsChangedAsync(IReadOnlyCollection<Guid> productIds);

    Task DefinitionsChangedAsync();

    Task BaseCodeSavedAsync(Guid baseCodeId);

    Task ReferenceDataChangedAsync();
}

/// <summary>
/// The feed: the subscribers (the search index) are awaited in turn; an error of one is logged and does not reach the
/// publisher. The events are for tests that watch what is published.
/// </summary>
internal sealed partial class CatalogChangeFeed(IEnumerable<ICatalogChangeSubscriber> subscribers, ILogger<CatalogChangeFeed> logger) : ICatalogChangeFeed
{
    private readonly ICatalogChangeSubscriber[] subscribers = [.. subscribers];

    public event Action<Guid>? Saved;

    public event Action<IReadOnlyList<Guid>>? Recomputed;

    public event Action? Changed;

    public Task ProductSavedAsync(Guid productId)
    {
        Saved?.Invoke(productId);
        return EachAsync(s => s.ProductsChangedAsync([productId]));
    }

    public Task ProductsRecomputedAsync(IReadOnlyList<Guid> productIds)
    {
        Recomputed?.Invoke(productIds);
        return EachAsync(s => s.ProductsChangedAsync(productIds));
    }

    public Task DefinitionsChangedAsync()
    {
        Changed?.Invoke();
        return EachAsync(s => s.DefinitionsChangedAsync());
    }

    public Task BaseCodeSavedAsync(Guid baseCodeId) => EachAsync(s => s.BaseCodeSavedAsync(baseCodeId));

    public Task ReferenceDataChangedAsync() => EachAsync(s => s.ReferenceDataChangedAsync());

    private async Task EachAsync(Func<ICatalogChangeSubscriber, Task> publish)
    {
        foreach (var subscriber in subscribers)
        {
            try
            {
                await publish(subscriber);
            }
            catch (Exception exception)
            {
                SubscriberFailed(logger, subscriber.GetType().Name, exception);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "A catalog change subscriber ({Subscriber}) failed; the save stands.")]
    private static partial void SubscriberFailed(ILogger logger, string subscriber, Exception exception);
}

/// <summary>Reads a card's full code with the current snapshot and writes the result onto the card.</summary>
internal sealed class ProductEquivalence(CatalogDbContext db, EquivalenceSnapshots snapshots)
{
    public async Task<(DesignationParse Parse, long Version)> ReadAsync(string designation, Guid categoryId, Guid brandId, CancellationToken cancellationToken)
    {
        var dictionary = await snapshots.GetAsync(db, categoryId, brandId, cancellationToken);
        return (DesignationParser.Parse(designation, categoryId, brandId, dictionary), dictionary.Version);
    }

    /// <summary>
    /// The card's status: a code with no readable base code whose base code was chosen by hand is Elle (the marked
    /// exception of issue 07), otherwise what the parse says.
    /// </summary>
    public static ParseStatus StatusFor(DesignationParse parse, bool hasBaseCode) =>
        parse is { Status: ParseStatus.Ambiguous, BaseCode: null } && hasBaseCode ? ParseStatus.Manual : parse.Status;

    /// <summary>Writes the key, canonical base, root, status, version and the affix rows (changed in place, by position).</summary>
    public static void Apply(Product product, DesignationParse parse, long version, CatalogDbContext db)
    {
        var status = StatusFor(parse, product.BaseCodeId is not null);
        product.ParseStatus = status;
        product.EquivalenceKey = status == ParseStatus.Parsed ? parse.Key : null;
        product.EquivalenceBase = parse.BaseCodeDerivable ? Cut(parse.CanonicalBase, EquivalenceRules.BaseLength) : null;
        product.EquivalenceRootCategoryId = parse.RootCategoryId;
        product.KeyVersion = version;

        var rows = parse.Affixes.Select((a, i) => new ProductAffix
        {
            ProductId = product.Id,
            Ordinal = i,
            Token = Cut(a.Token, EquivalenceRules.ProductTokenLength)!,
            Position = a.Position,
            AffixDefinitionId = a.Entry?.Id,
            ClassCodes = Cut(a.Entry is { } entry ? string.Join(',', entry.Classes) : string.Empty, EquivalenceRules.ClassCodesLength)!,
            Effect = a.Entry?.Effect,
        }).ToList();

        var existing = product.Affixes.OrderBy(a => a.Ordinal).ToList();
        for (var i = 0; i < Math.Max(rows.Count, existing.Count); i++)
        {
            if (i >= rows.Count)
            {
                product.Affixes.Remove(existing[i]);
                db.ProductAffixes.Remove(existing[i]);
            }
            else if (i >= existing.Count)
            {
                product.Affixes.Add(rows[i]);
            }
            else
            {
                existing[i].Token = rows[i].Token;
                existing[i].Position = rows[i].Position;
                existing[i].AffixDefinitionId = rows[i].AffixDefinitionId;
                existing[i].ClassCodes = rows[i].ClassCodes;
                existing[i].Effect = rows[i].Effect;
            }
        }
    }

    private static string? Cut(string? text, int length) => text is null || text.Length <= length ? text : text[..length];
}
