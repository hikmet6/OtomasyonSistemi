using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;
using Otomasyon.SharedKernel.Live;
using static Otomasyon.Modules.Inventory.Stock.OpeningStockRules;

namespace Otomasyon.Modules.Inventory.Stock;

/// <summary>
/// The "Açılış stoğu" Excel template (issue 14, ADR 0012): the business's stock on the day it starts using the system,
/// read from the owner's stock file (its headers are aliases of the columns). Each (Marka, Tam kod) is a card, found or
/// opened through <see cref="IOpeningCards"/>; missing shelves are opened; every file row is one ledger line of an
/// <see cref="MovementKind.OpeningBalance"/> posting, and rows of one card, shelf, condition and receipt date add up to
/// one balance (K4). A part is at most 500 rows of one location and is posted as one movement whose idempotency key
/// is the import's id and the part's number (K9).
/// </summary>
internal sealed class OpeningStockImportTemplate(
    InventoryDbContext db,
    IOpeningCards cards,
    IBranchDirectory branches,
    BinAccess access,
    BinWriter binWriter,
    IStockPosting posting,
    TimeProvider clock,
    IOptionsMonitor<CountLockOptions> countLock,
    ILiveSignals live) : IImportTemplate
{
    public const string OpeningDateParameter = Otomasyon.SharedKernel.Excel.ImportTexts.OpeningDateParameter;
    public const string PassiveShelfMessage = "Raf pasif; önce Raflar ekranından aktifleştirin.";
    public const string PassiveCardMessage = "Kart pasif; önce aktifleştirin.";
    public const string NoUserMessage = "Kullanıcı bilinmiyor; açılış yazılamaz.";
    public const string SamePartMessage = "Aynı parçadaki başka bir satır yazılamadı; parça yazılmadı.";
    public const string EquivalenceNote = "Eşdeğerlik anahtarları arka planda hesaplanıyor.";

    /// <summary>Review 14, platform N5: the note on a shelf the import opened, so the Raflar screen tells it from one made by hand.</summary>
    public const string ShelfNote = "Açılış aktarımı";

    /// <summary>
    /// M-3: the part was written and then reversed. Its idempotency key stays taken, so the same file cannot write it
    /// again; a corrected file is another import and may (K1 does not count a reversed opening).
    /// </summary>
    public const string ReversedPartMessage =
        "Bu satır bu dosyayla yazılmış, sonra ters kayıtla geri alınmış; aynı dosya yeniden yazılamaz. Düzeltilmiş dosyayı yükleyin "
        + "(değişen dosya yeni bir aktarımdır ve geri alınan satırları yeniden yazabilir).";

    /// <summary>M-5: a resume takes the opening date of the parts written, not the one on the screen.</summary>
    public static string ResumedDateNote(DateOnly written, DateOnly asked) =>
        string.Create(CultureInfo.InvariantCulture,
            $"Bu aktarımın yazılmış satırları {written:dd.MM.yyyy} açılış tarihiyle yazıldı; kalan satırlardan Giriş tarihi boş olanlara da "
            + $"{written:dd.MM.yyyy} yazılır (ekranda seçilen {asked:dd.MM.yyyy} kullanılmaz).");

    /// <summary>I-1: this import's written parts are not the parts the file makes now (the server was updated meanwhile).</summary>
    public const string ResumeMismatchMessage =
        "Bu dosyanın bir kısmı daha önce başka bir parça düzeniyle yazılmış (sunucu ya da lokasyonlar bu arada değişmiş olabilir); aynı dosya kaldığı yerden "
        + "tamamlanamaz. Yazılmamış satırları yeni bir dosyaya alıp yükleyin: yazılmış satırlar yeni dosyada \"daha önce açılış\" hatası verir.";

    private readonly Dictionary<int, int> partOf = [];
    private readonly List<int> partSizes = [];
    private readonly List<string> partFingerprints = [];
    private Dictionary<int, WrittenPart>? writtenParts;
    private readonly Dictionary<Guid, bool> operate = [];
    private readonly OpeningTally tally = new();
    private readonly List<int> ignoredConditions = [];
    private readonly List<(int Row, string Written, string Read)> baseCodes = [];
    private readonly List<(int Row, string Designation, string Shelf)> otherShelves = [];
    private readonly List<int> lotRows = [];
    private readonly List<int> veryOldRows = [];
    private readonly HashSet<OpeningBaseCode> newBaseCodes = [];
    private readonly Dictionary<string, HashSet<string>> undefinedAffixes = new(StringComparer.Ordinal);
    private IReadOnlyList<BranchInfo>? branchList;
    private IReadOnlyList<StorageConditionInfo>? conditions;
    private DateOnly openingDate;
    private string? resumedDateNote;
    private readonly Dictionary<int, RowPlan> rowPlans = [];

    /// <summary>The locations a part of this import was posted at: the closing live signal names them (issue 17).</summary>
    private readonly HashSet<Guid> postedBranches = [];

    private int openedShelves;

    public string Key => "acilis-stogu";

    public string Title => "Açılış stoğu";

    public IReadOnlyList<ExcelColumn> Columns => OpeningStockRules.Columns;

    public string ImportPermission => InventoryPermissions.OpeningStockImport;

    public bool SupportsUpdate => false;

    public int BatchSize => 500;

    public string? Parameter => OpeningDateParameter;

    public IReadOnlyList<string> GuideNotes { get; } =
    [
        "Her satır bir rafta bir kartın miktarıdır. Marka + Tam kod bir karttır: kart yoksa açılır (takip Yok, ad = tam kod), varsa değiştirilmez.",
        "Aynı kart + raf + muhafaza + giriş tarihi satırları tek bakiyede birleşir (2 + 16 = 18); her satır hareket geçmişinde ayrı görünür.",
        "Açılış bir kart ve raf için bir kez yazılır: aynı dosya yeniden yüklenince yazılmış satırlar \"Aynı\" sayılır; başka bir dosyayla aynı karta aynı rafta yeniden açılış yapılamaz (yanlış miktar Raf Sayımı, eksik Stok Giriş › Düzeltme girişi ile düzeltilir).",
        "Yazma yarıda kalırsa aynı dosyayı düzeltmeden yeniden yükleyin: yazılmış satırlar \"Aynı\" sayılır, kalanı yazılır. Dosyayı değiştirirseniz yazılmış satırlar \"daha önce açılış\" hatası verir; o satırları dosyadan silip kalanını yükleyin.",
        "Eksik raf ve kart açılır; kategori, birim, lokasyon ve muhafaza durumu açılmaz (önce ilgili ekranda tanımlayın).",
        "Muhafaza durumu boşsa Belirtilmemiş yazılır. Kategori muhafaza takip etmiyorsa yazılan durum yok sayılır.",
        "Giriş tarihi boşsa ekrandaki Açılış tarihi yazılır. Üretim Tarihi sütunu kullanılmaz.",
        "Kod sütunlarını (Tam kod, Ana kod, Raf kodu) Metin biçiminde tutun: Excel 6004-1 gibi kodları tarihe çevirebilir.",
    ];

    public async Task<IReadOnlyList<ExcelColumn>> ColumnsAsync(IReadOnlyDictionary<string, string> parameters, CancellationToken cancellationToken)
    {
        // K3: a wrong opening date stops the run before the file is read (400), as a wrong category does for base codes.
        var (date, problem) = OpeningDate(parameters.GetValueOrDefault(OpeningDateParameter), Today());
        if (problem is not null)
        {
            throw new ImportParameterException(problem);
        }

        openingDate = date;

        // The locations, for Partition (it groups rows by the location they name, M-2).
        branchList ??= await branches.ListAsync(cancellationToken);
        return Columns;
    }

    /// <summary>
    /// One location per part, in the order locations first appear, at most 500 rows each; every row number is mapped to
    /// its part's number, the second half of the part's idempotency key (K9). Rows are grouped by the location their text
    /// names (code first, then name), so "SUBE" (a code) and "Şube" (another location's name) are two parts (M-2); a text
    /// naming no location, or a name two locations share, is a group of its own (folded) whose rows are refused.
    /// </summary>
    public IEnumerable<IReadOnlyList<ExcelRow>> Partition(IReadOnlyList<ExcelRow> rows)
    {
        var parts = rows.GroupBy(row => ResolveLocation(row[LocationColumn]).Branch is { } branch
                ? "L:" + branch.Id.ToString("N")
                : "T:" + SearchText.Fold(row[LocationColumn]), StringComparer.Ordinal)
            .SelectMany(group => group.Chunk(BatchSize))
            .ToList();
        partOf.Clear();
        partSizes.Clear();
        partFingerprints.Clear();
        for (var i = 0; i < parts.Count; i++)
        {
            partSizes.Add(parts[i].Length);
            partFingerprints.Add(PartFingerprint(parts[i].Select(row => row.Number)));
            foreach (var row in parts[i])
            {
                partOf[row.Number] = i;
            }
        }

        return parts;
    }

    public async Task<IReadOnlyList<ImportOutcome>> ValidateAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken)
    {
        if (context.Commit && context.UserId is null)
        {
            return [.. part.Select(_ => ImportOutcome.Invalid(string.Empty, NoUserMessage))];
        }

        var (branch, branchProblem) = await LocationAsync(part[0][LocationColumn], cancellationToken);
        if (branch is null)
        {
            return [.. part.Select(_ => ImportOutcome.Invalid(LocationColumn, branchProblem!))];
        }

        // K1: a part this import already posted (the same file uploaded again, or a write that stopped half-way) is "Aynı".
        var written = await WrittenPartsAsync(context, cancellationToken);
        if (written.TryGetValue(partOf[part[0].Number], out var writtenPart))
        {
            return writtenPart.Reversed
                ? Refuse(part, string.Empty, ReversedPartMessage)
                : [.. part.Select(_ => ImportOutcome.Unchanged)];
        }

        conditions ??= (await db.StorageConditions.AsNoTracking().ToListAsync(cancellationToken)).Select(StorageConditionWriter.ToInfo).ToList();
        var today = Today();

        // The part's shelves in one query (K6).
        var shelfCodes = new string?[part.Count];
        var shelfProblems = new string?[part.Count];
        for (var i = 0; i < part.Count; i++)
        {
            shelfCodes[i] = BinCodeRules.TryNormalize(part[i][ShelfColumn], out var code, out var message) ? code : null;
            shelfProblems[i] = shelfCodes[i] is null ? message ?? BinCodeRules.FormatMessage : null;
        }

        var codes = shelfCodes.OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        var bins = await db.Bins.AsNoTracking()
            .Where(b => b.BranchId == branch.Id && codes.Contains(b.Code))
            .Select(b => new ShelfRow(b.Id, b.Code, b.Kind, b.IsActive, b.CountLockId))
            .ToDictionaryAsync(b => b.Code, StringComparer.Ordinal, cancellationToken);

        // The part's cards in one call (K5, K7, K8).
        var plans = await cards.PlanAsync(
            [.. part.Select(row => new OpeningCardRequest(row[BrandColumn], row[CategoryColumn], row[DesignationColumn], row[UnitColumn], row[BaseCodeColumn]))],
            cancellationToken);

        var openings = await OpeningsAsync(context.ImportId, [.. plans.Select(p => p.Existing?.Id).OfType<Guid>().Distinct()], cancellationToken);

        var outcomes = new ImportOutcome[part.Count];
        for (var i = 0; i < part.Count; i++)
        {
            var row = part[i];
            var plan = plans[i];
            var issues = new List<ExcelCellIssue>();
            void Refuse(string column, string message) => issues.Add(new ExcelCellIssue(column, message));

            if (plan.Problem is not null)
            {
                Refuse(ColumnOf(plan.Field), plan.Problem);
            }
            else if (plan.Existing is { } existing)
            {
                if (existing.TrackingType == TrackingType.Serial)
                {
                    Refuse(DesignationColumn, StockPosting.SerialMessage);
                }
                else if (!existing.IsActive)
                {
                    Refuse(DesignationColumn, PassiveCardMessage);
                }
            }

            // K7: the quantity as the posting will check it (in base units, with the card's factor).
            if (!row.Has(QuantityColumn))
            {
                Refuse(QuantityColumn, "Miktar gerekli.");
            }
            else
            {
                var known = plan.Problem is null;
                var (_, quantityProblem) = Quantity(
                    row[QuantityColumn], row.IsNumber(QuantityColumn), known ? plan.UnitFactor ?? 1m : 1m, !known || plan.BaseUnitAllowsFraction);
                if (quantityProblem is not null)
                {
                    Refuse(QuantityColumn, quantityProblem);
                }
            }

            // K6: the shelf; a missing one is opened by the write.
            ShelfRow? bin = null;
            if (shelfProblems[i] is { } shelfProblem)
            {
                Refuse(ShelfColumn, shelfProblem);
            }
            else if (bins.TryGetValue(shelfCodes[i]!, out bin))
            {
                if (bin.Kind != BinKind.Shelf)
                {
                    Refuse(ShelfColumn, BinCodeRules.FormatMessage);
                }
                else if (!bin.IsActive)
                {
                    Refuse(ShelfColumn, PassiveShelfMessage);
                }
                else if (CountLockPolicy.Check(LockDirection.Entry, bin.CountLockId, null, countLock.CurrentValue.BlocksEntry) is { } locked)
                {
                    Refuse(ShelfColumn, locked);
                }
                else if (plan.Existing is { } known && openings.GetValueOrDefault(known.Id)?.FirstOrDefault(o => o.BinId == bin.Id) is { } opened)
                {
                    // K1: another opening (another file, or the seed) already put this card on this shelf.
                    Refuse(DesignationColumn, AlreadyOpened(branch.Code, bin.Code, opened.Day));
                }
            }

            // I-2, F-2: the card was opened on another shelf of this location before; not an error, but a mistyped shelf
            // corrected looks like this. Another location is the normal case (a store and a depot are opened separately).
            var elsewhere = plan.Existing is { } other && openings.TryGetValue(other.Id, out var earlier)
                ? earlier.FirstOrDefault(o => o.BranchId == branch?.Id && o.BinId != bin?.Id)
                : null;

            // K2: the condition; where the card's tracking is unknown (the card is refused) only the name is checked.
            var condition = Condition(row[ConditionColumn], plan.Problem is not null || plan.TracksStorageCondition, conditions);
            if (condition.Problem is not null)
            {
                Refuse(ConditionColumn, condition.Problem);
            }

            // K3: the receipt date, explicit on every row.
            var (receiptDate, dateProblem) = ReceiptDate(row[ReceiptDateColumn], openingDate, today);
            if (dateProblem is not null)
            {
                Refuse(ReceiptDateColumn, dateProblem);
            }

            if (issues.Count > 0)
            {
                outcomes[i] = ImportOutcome.Invalid(issues);
                continue;
            }

            if (condition.Ignored)
            {
                ignoredConditions.Add(row.Number);
            }

            if (plan.BaseCodeDiffers)
            {
                baseCodes.Add((row.Number, row[BaseCodeColumn].Trim(), plan.DerivedBaseCode!));
            }

            if (plan.Existing is { TrackingType: TrackingType.Lot })
            {
                lotRows.Add(row.Number);
            }

            if (IsVeryOld(receiptDate))
            {
                veryOldRows.Add(row.Number);
            }

            // B1: only a row that will be written opens its card's base code.
            if (plan.NewBaseCode is { } newBaseCode)
            {
                newBaseCodes.Add(newBaseCode);
            }

            if (elsewhere is not null)
            {
                otherShelves.Add((row.Number, row[DesignationColumn], $"{BranchCodeOf(elsewhere.BranchId)} / {elsewhere.BinCode}"));
            }

            foreach (var affix in plan.UndefinedAffixes)
            {
                if (!undefinedAffixes.TryGetValue(affix, out var keys))
                {
                    keys = new HashSet<string>(StringComparer.Ordinal);
                    undefinedAffixes[affix] = keys;
                }

                keys.Add(plan.CardKey);
            }

            ExcelValue.TryDecimal(row, QuantityColumn, out var entered, out _);
            // M-1: the row's own unit always goes with the line, so a card opened meanwhile by someone else in another base
            // unit (or a base unit changed since) is converted or refused by the posting, never read in the wrong unit.
            rowPlans[row.Number] = new RowPlan(
                branch.Id, shelfCodes[i]!, new OpeningCardRequest(row[BrandColumn], row[CategoryColumn], row[DesignationColumn], row[UnitColumn], row[BaseCodeColumn]),
                plan.UnitId, entered, condition.Id, receiptDate);
            tally.Row(plan.CardKey, plan.IsNew, branch.Code, shelfCodes[i]!, bin is null, condition.Id, receiptDate);
            outcomes[i] = ImportOutcome.Create;
        }

        return outcomes;
    }

    public Task ValidatedAsync(ImportContext context, CancellationToken cancellationToken)
    {
        context.AddNote(string.Create(CultureInfo.InvariantCulture, $"Açılış tarihi {openingDate:dd.MM.yyyy}: Giriş tarihi boş satırlara yazılır."));
        if (resumedDateNote is not null)
        {
            context.AddNote(resumedDateNote);
        }

        AddWarnings(context);

        // What would be opened is the dry run's news; the write reports what it opened (WrittenAsync).
        if (context.Commit)
        {
            return Task.CompletedTask;
        }

        if (cards.NewBrands.Count > 0)
        {
            context.AddNote($"{cards.NewBrands.Count} yeni marka açılacak: {string.Join(", ", cards.NewBrands.Take(ListedRows))}.");
        }

        foreach (var note in tally.Notes())
        {
            context.AddNote(note);
        }

        if (newBaseCodes.Count > 0)
        {
            context.AddNote($"{newBaseCodes.Count} yeni ana kod açılacak.");
        }

        if (undefinedAffixes.Count > 0)
        {
            context.AddNote(UndefinedAffixesNote(undefinedAffixes.ToDictionary(a => a.Key, a => a.Value.Count, StringComparer.Ordinal)));
        }

        return Task.CompletedTask;
    }

    private void AddWarnings(ImportContext context)
    {
        if (ignoredConditions.Count > 0)
        {
            context.AddWarning(IgnoredConditionsWarning(ignoredConditions, context.Commit));
        }

        if (baseCodes.Count > 0)
        {
            context.AddWarning(BaseCodeWarning(baseCodes));
        }

        if (otherShelves.Count > 0)
        {
            context.AddWarning(OtherShelfWarning(otherShelves));
        }

        if (lotRows.Count > 0)
        {
            context.AddWarning(LotWarning(lotRows));
        }

        if (veryOldRows.Count > 0)
        {
            context.AddWarning(VeryOldDateWarning(veryOldRows));
        }
    }

    /// <summary>
    /// Writes one part (K10), each step its own transaction: (1) the shelves it lacks through <see cref="BinWriter"/>,
    /// (2) the cards it lacks through <see cref="IOpeningCards.OpenAsync"/> (the file's new brands before the first card),
    /// (3) one <see cref="MovementKind.OpeningBalance"/> posting, one line per row, keyed by the import and the part (K9).
    /// A replay of the key (the part was posted) answers "Aynı". A refusal names its row; the other rows of the part say
    /// the part was not written. Shelves and cards opened before a refused posting stay (ADR 0012).
    /// </summary>
    public async Task<IReadOnlyList<ImportOutcome>> ApplyAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken)
    {
        if (context.UserId is not { } userId)
        {
            return Refuse(part, string.Empty, NoUserMessage);
        }

        var plans = part.Select(row => rowPlans.GetValueOrDefault(row.Number)).ToList();
        if (plans.Any(p => p is null))
        {
            return Refuse(part, string.Empty, "Satır denenmeden yazılamaz; dosyayı yeniden deneyin.");
        }

        var branchId = plans[0]!.BranchId;
        var codes = plans.Select(p => p!.ShelfCode).Distinct(StringComparer.Ordinal).ToList();
        var shelves = await binWriter.CreateManyAsync(branchId, [.. codes], ShelfNote, dryRun: false, cancellationToken);
        if (shelves.Error is { } shelfError)
        {
            return Refuse(part, ShelfColumn, shelfError.Message ?? "Raflar açılamadı; yeniden deneyin.");
        }

        if (shelves.Value!.Items.FirstOrDefault(i => i.Outcome == BinBatchOutcome.Invalid) is { } badShelf)
        {
            return Refuse(part, ShelfColumn, badShelf.Message ?? BinCodeRules.FormatMessage);
        }

        openedShelves += shelves.Value.CreatedCount;
        if (shelves.Value.CreatedCount > 0)
        {
            // M-6: what the part opened stays if its posting is refused; the follow-up must run for it.
            context.MarkTouched();
        }

        var binIds = await db.Bins.AsNoTracking()
            .Where(b => b.BranchId == branchId && codes.Contains(b.Code))
            .ToDictionaryAsync(b => b.Code, b => b.Id, StringComparer.Ordinal, cancellationToken);

        var cardsBefore = cards.OpenedCards;
        var opened = await cards.OpenAsync([.. plans.Select(p => p!.Card)], cancellationToken);
        if (cards.OpenedCards > cardsBefore || cards.NewBrands.Count > 0)
        {
            // M-6: new cards (and the file's brands) reach search and equivalence even if this part's posting fails.
            context.MarkTouched();
        }

        if (opened.Any(o => o.ProductId is null))
        {
            return [.. opened.Select(o => o.Problem is not null
                ? ImportOutcome.Invalid(ColumnOf(o.Field), o.Problem)
                : ImportOutcome.Invalid(string.Empty, SamePartMessage))];
        }

        var source = new DocumentRef(DocumentKind.OpeningImport, context.ImportId);
        var lines = plans.Select((p, i) => new PostingLine(
            opened[i].ProductId!.Value,
            p!.Quantity,
            p.UnitId,
            To: new StockTarget(binIds[p.ShelfCode], p.ConditionId),
            Batch: new NewBatch(p.ReceiptDate, SourceDocument: source))).ToList();
        var outcome = await posting.PostAsync(
            new PostingRequest(MovementKind.OpeningBalance, lines, PartKey(context.ImportId, partOf[part[0].Number]), Document: source,
                Note: PartNote(openingDate, partFingerprints[partOf[part[0].Number]])),
            new PostingActor(userId),
            cancellationToken);
        if (outcome.Posted is { } posted)
        {
            postedBranches.Add(branchId);
            return [.. part.Select(_ => posted.AlreadyPosted ? ImportOutcome.Unchanged : ImportOutcome.Create)];
        }

        var failure = outcome.Failure!;
        var column = ColumnOf(failure.Field);
        return [.. part.Select((_, i) => failure.LineIndex is null || failure.LineIndex == i
            ? ImportOutcome.Invalid(column, failure.Message)
            : ImportOutcome.Invalid(string.Empty, SamePartMessage))];
    }

    public async Task WrittenAsync(ImportContext context, int written, CancellationToken cancellationToken)
    {
        await cards.FinishedAsync(cancellationToken);
        if (cards.NewBrands.Count > 0)
        {
            context.AddNote($"{cards.NewBrands.Count} yeni marka açıldı.");
        }

        if (cards.OpenedCards > 0)
        {
            context.AddNote($"{cards.OpenedCards} yeni kart açıldı.");
        }

        if (openedShelves > 0)
        {
            context.AddNote($"{openedShelves} yeni raf açıldı.");
        }

        context.AddNote(EquivalenceNote);

        // The parts were paced as bulk (K8); the last word is one wide signal per import, sent at once.
        if (postedBranches.Count > 0)
        {
            live.Publish(new LiveSignal(LiveTopic.Stock, [], [], [.. postedBranches], Wide: true));
        }
    }

    /// <summary>
    /// The shelves an opening balance of another import (or the seed) put these cards on, earliest first, with the day it
    /// was written: K1 refuses a row on one of them, I-2 warns about a row on another. An opening that was reversed does not
    /// count; this import's own earlier parts do not either.
    /// </summary>
    private async Task<Dictionary<Guid, List<Opening>>> OpeningsAsync(Guid importId, List<Guid> productIds, CancellationToken cancellationToken)
    {
        if (productIds.Count == 0)
        {
            return [];
        }

        var rows = await (
                from line in db.StockMovementLines
                join movement in db.StockMovements on line.MovementId equals movement.Id
                join bin in db.Bins on line.ToBinId equals bin.Id
                where movement.Kind == MovementKind.OpeningBalance
                      && !(movement.DocumentKind == DocumentKind.OpeningImport && movement.DocumentId == importId)
                      && productIds.Contains(line.ProductId)
                      && !db.StockMovements.Any(reversal => reversal.ReversesMovementId == movement.Id)
                select new { line.ProductId, BinId = bin.Id, bin.Code, bin.BranchId, movement.CreatedAt })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        return rows.OrderBy(r => r.CreatedAt)
            .GroupBy(r => r.ProductId)
            .ToDictionary(
                card => card.Key,
                card => card.DistinctBy(r => r.BinId).Select(r => new Opening(r.BinId, r.Code, r.BranchId, IstanbulTime.DayOf(r.CreatedAt))).ToList());
    }

    /// <summary>The code of a location the list knows (for a warning); the id when it does not.</summary>
    private string BranchCodeOf(Guid branchId) =>
        branchList?.FirstOrDefault(b => b.Id == branchId)?.Code ?? branchId.ToString();

    /// <summary>
    /// The parts this import has posted, by part number, read once per run by the whole identity of the opening (company,
    /// kind, document): a movement of another kind that happens to carry a part's key is not this import's (review M3,
    /// M-7). Every one must be a part the file makes now, with as many lines as the part has rows and the fingerprint of
    /// the same row numbers in its note (<see cref="OpeningStockRules.PartFingerprint"/>, review F-1); otherwise the file
    /// was split differently when it was written (I-1) and resuming it would post rows twice or skip them, so the whole
    /// file is refused. A part with no fingerprint (written before F-1) does not match either.
    /// </summary>
    private async Task<Dictionary<int, WrittenPart>> WrittenPartsAsync(ImportContext context, CancellationToken cancellationToken)
    {
        if (writtenParts is not null)
        {
            return writtenParts;
        }

        var importId = context.ImportId;
        var movements = await db.StockMovements.AsNoTracking()
            .Where(m => m.CompanyId == context.CompanyId && m.DocumentKind == DocumentKind.OpeningImport && m.DocumentId == importId
                        && m.Kind == MovementKind.OpeningBalance)
            .Select(m => new { m.IdempotencyKey, m.Note, Lines = m.Lines.Count, Reversed = db.StockMovements.Any(r => r.ReversesMovementId == m.Id) })
            .ToListAsync(cancellationToken);
        var keys = Enumerable.Range(0, partSizes.Count).ToDictionary(n => PartKey(importId, n), StringComparer.Ordinal);
        var parts = new Dictionary<int, WrittenPart>();
        foreach (var movement in movements)
        {
            var written = ReadPartNote(movement.Note);
            if (movement.IdempotencyKey is null || !keys.TryGetValue(movement.IdempotencyKey, out var partNo) || partSizes[partNo] != movement.Lines
                || written.Fingerprint != partFingerprints[partNo])
            {
                throw new ImportFileException(ResumeMismatchMessage);
            }

            parts[partNo] = new WrittenPart(movement.Lines, movement.Reversed, written.OpeningDate);
        }

        // M-5: a resume writes blank dates with the date the written parts got, whatever the screen says now.
        // The note only while a part is left to write (review N-b): a file written to the end has no blank date to fill.
        if (parts.Values.Select(p => p.OpeningDate).FirstOrDefault(d => d is not null) is { } first && first != openingDate)
        {
            if (parts.Count < partSizes.Count)
            {
                resumedDateNote = ResumedDateNote(first, openingDate);
            }

            openingDate = first;
        }

        writtenParts = parts;
        return parts;
    }

    private static List<ImportOutcome> Refuse(IReadOnlyList<ExcelRow> part, string column, string message) =>
        [.. part.Select(_ => ImportOutcome.Invalid(column, message))];

    /// <summary>The file column a catalog refusal is about (review platform M4: the contract's field is language-free).</summary>
    private static string ColumnOf(OpeningCardField? field) => field switch
    {
        OpeningCardField.Brand => BrandColumn,
        OpeningCardField.Category => CategoryColumn,
        OpeningCardField.Unit => UnitColumn,
        _ => DesignationColumn,
    };

    /// <summary>The file column a posting refusal is about (<c>lines[3].quantity</c> is Miktar).</summary>
    private static string ColumnOf(string? field) => field?[(field.LastIndexOf('.') + 1)..] switch
    {
        "productId" => DesignationColumn,
        "quantity" => QuantityColumn,
        "unitId" => UnitColumn,
        "conditionId" => ConditionColumn,
        "receiptDate" => ReceiptDateColumn,
        "to" => ShelfColumn,
        _ => string.Empty,
    };

    /// <summary>What the validation decided for a valid row, for the write of the same request.</summary>
    private sealed record RowPlan(
        Guid BranchId, string ShelfCode, OpeningCardRequest Card, Guid? UnitId, decimal Quantity, Guid? ConditionId, DateOnly ReceiptDate);

    /// <summary>
    /// A part this import posted: its ledger lines (one per row), whether it was reversed since (M-3) and the opening date
    /// it was written with (M-5).
    /// </summary>
    private sealed record WrittenPart(int Lines, bool Reversed, DateOnly? OpeningDate);

    /// <summary>A shelf another opening put a card on (K1, I-2): the bin, its code and location, the day it was written.</summary>
    private sealed record Opening(Guid BinId, string BinCode, Guid BranchId, DateOnly Day);

    private sealed record ShelfRow(Guid Id, string Code, BinKind Kind, bool IsActive, Guid? CountLockId);

    /// <summary>Today in Istanbul (the posting's own clock, K3).</summary>
    private DateOnly Today() => IstanbulTime.DayOf(clock.GetUtcNow());

    /// <summary>
    /// The location a part names (<see cref="ResolveLocation"/>; every row of a part names the same one, M-2). The user
    /// needs İşlem access there, as the posting does.
    /// </summary>
    private async Task<(BranchInfo? Branch, string? Problem)> LocationAsync(string text, CancellationToken cancellationToken)
    {
        branchList ??= await branches.ListAsync(cancellationToken);
        var (branch, problem) = ResolveLocation(text);
        if (branch is null)
        {
            return (null, problem);
        }

        if (!operate.TryGetValue(branch.Id, out var can))
        {
            can = await access.CanOperateAsync(branch.Id, cancellationToken);
            operate[branch.Id] = can;
        }

        return can ? (branch, null) : (null, StockPosting.NoAccessMessage);
    }

    /// <summary>The location a text names (K6): by code, else by name (folded); a name two locations share is refused.</summary>
    private (BranchInfo? Branch, string? Problem) ResolveLocation(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return (null, "Lokasyon gerekli.");
        }

        if (branchList is null)
        {
            return (null, $"Lokasyon bulunamadı: '{text.Trim()}' (Lokasyonlar ekranındaki kodu ya da adı yazın).");
        }

        var code = ExcelValue.Upper(text);
        var branch = branchList.FirstOrDefault(b => string.Equals(b.Code.ToUpperInvariant(), code, StringComparison.Ordinal));
        if (branch is null)
        {
            var named = branchList.Where(b => SearchText.Fold(b.Name) == SearchText.Fold(text)).ToList();
            if (named.Count > 1)
            {
                return (null, $"Bu adda birden çok lokasyon var: '{text.Trim()}'; lokasyon kodunu yazın.");
            }

            branch = named.FirstOrDefault();
        }

        return branch is null
            ? (null, $"Lokasyon bulunamadı: '{text.Trim()}' (Lokasyonlar ekranındaki kodu ya da adı yazın).")
            : (branch, null);
    }
}
