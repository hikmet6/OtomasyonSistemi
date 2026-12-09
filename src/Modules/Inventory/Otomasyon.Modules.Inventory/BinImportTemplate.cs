using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Inventory;

/// <summary>
/// The "Raflar" Excel template (issue 13): opens shelves from a file through <see cref="BinWriter.CreateManyAsync"/>, the
/// same path as pasting codes on the Bins screen. Natural key (Lokasyon kodu, Raf kodu). Shelves are never updated: a
/// known shelf is "Zaten var" in either mode. A part is one location's rows, at most 1000 (the writer's limit). The
/// caller needs operate access to the location (the check of the Bins screen); a location they cannot reach is an
/// invalid row. A code breaking <see cref="BinCodeRules"/> is invalid as written; nothing is corrected silently.
/// </summary>
internal sealed class BinImportTemplate(IBranchDirectory branches, BinAccess access, BinWriter writer) : IImportTemplate
{
    public const string BranchColumn = "Lokasyon kodu";
    public const string CodeColumn = "Raf kodu";
    public const string NoteColumn = "Not";

    private Dictionary<string, BranchInfo>? branchByCode;
    private readonly Dictionary<Guid, bool> operate = [];

    public string Key => "raflar";

    public string Title => "Raflar";

    public IReadOnlyList<ExcelColumn> Columns { get; } =
    [
        new(BranchColumn, ExcelColumnKind.Code, Required: true, IsKey: true,
            Description: "Rafın açılacağı lokasyonun kodu (Lokasyonlar ekranındaki kod).", Example: "DEPO1"),
        new(CodeColumn, ExcelColumnKind.Code, Required: true, IsKey: true,
            Description: $"Raf kodu: A-Z harf, rakam, tire ve nokta; en çok {BinCodeRules.MaxLength} karakter; Türkçe harf ve boşluk olmaz. Özel alan adları (GELENLER…) raf olamaz.",
            Example: "A01"),
        new(NoteColumn, Description: "İsteğe bağlı not.", Example: "Üst kat"),
    ];

    public string ImportPermission => InventoryPermissions.BinsImport;

    public string? ExportPermission => InventoryPermissions.BinsExport;

    public string? ExportKey => "raflar";

    public bool SupportsUpdate => false;

    public int BatchSize => BinPasteParser.MaxCodes;

    public IReadOnlyList<string> GuideNotes { get; } =
    [
        "Var olan raf değiştirilmez: dosyada yeniden geçen raf \"Zaten var\" olarak atlanır. Kodu ya da notu değiştirmek için Raflar ekranını kullanın.",
    ];

    public string? KeyOf(ExcelRow row) =>
        $"{ExcelValue.Upper(row[BranchColumn])}|{(BinCodeRules.TryNormalize(row[CodeColumn], out var code, out _) ? code : ExcelValue.Upper(row[CodeColumn]))}";

    /// <summary>One location per part, in the order locations first appear, at most 1000 rows each.</summary>
    public IEnumerable<IReadOnlyList<ExcelRow>> Partition(IReadOnlyList<ExcelRow> rows) =>
        rows.GroupBy(row => ExcelValue.Upper(row[BranchColumn]), StringComparer.Ordinal)
            .SelectMany(group => group.Chunk(BatchSize));

    public async Task<IReadOnlyList<ImportOutcome>> ValidateAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken) =>
        await DecideAsync(part, dryRun: true, cancellationToken);

    public async Task<IReadOnlyList<ImportOutcome>> ApplyAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken) =>
        await DecideAsync(part, dryRun: false, cancellationToken);

    private async Task<IReadOnlyList<ImportOutcome>> DecideAsync(IReadOnlyList<ExcelRow> part, bool dryRun, CancellationToken cancellationToken)
    {
        var outcomes = new ImportOutcome?[part.Count];
        var branchCode = ExcelValue.Upper(part[0][BranchColumn]);
        var branch = await BranchAsync(branchCode, cancellationToken);
        if (branch is null || !await CanOperateAsync(branch.Id, cancellationToken))
        {
            var refusal = branchCode.Length == 0 ? "Lokasyon kodu gerekli."
                : branch is null ? $"Lokasyon bulunamadı: '{part[0][BranchColumn]}' (Lokasyonlar ekranındaki kodu yazın)."
                : ApiProblems.NoBranchOperate;
            return [.. part.Select(_ => ImportOutcome.Invalid(BranchColumn, refusal))];
        }

        var codes = new List<string?>();
        var notes = new List<string?>();
        var positions = new List<int>();
        for (var i = 0; i < part.Count; i++)
        {
            if (!BinCodeRules.TryNormalize(part[i][CodeColumn], out var code, out var message))
            {
                outcomes[i] = ImportOutcome.Invalid(CodeColumn, message!);
                continue;
            }

            if (!BinRules.TryNote(part[i][NoteColumn], out _))
            {
                outcomes[i] = ImportOutcome.Invalid(NoteColumn, BinRules.NoteMessage);
                continue;
            }

            codes.Add(code);
            notes.Add(part[i][NoteColumn]);
            positions.Add(i);
        }

        // Nothing invalid may reach a write: the engine validated the file first, so this happens only in a race.
        if (!dryRun && outcomes.Any(o => o is not null))
        {
            return [.. outcomes.Select(o => o ?? ImportOutcome.Invalid(CodeColumn, "Aynı parçadaki başka bir satır geçersiz; yazılmadı."))];
        }

        if (codes.Count > 0)
        {
            var result = await writer.CreateManyAsync(branch.Id, codes, null, dryRun, cancellationToken, notes);
            if (result.Error is { } error)
            {
                var message = error.Message ?? "Raflar yazılamadı; yeniden deneyin.";
                return [.. part.Select(_ => ImportOutcome.Invalid(CodeColumn, message))];
            }

            foreach (var item in result.Value!.Items)
            {
                var at = positions[item.Line - 1];
                outcomes[at] = item.Outcome switch
                {
                    BinBatchOutcome.Create => ImportOutcome.Create,
                    BinBatchOutcome.Exists => ImportOutcome.Unchanged,
                    _ => ImportOutcome.Invalid(item.Message == BinRules.NoteMessage ? NoteColumn : CodeColumn, item.Message ?? BinCodeRules.FormatMessage),
                };
            }
        }

        return [.. outcomes.Select(o => o ?? ImportOutcome.Invalid(CodeColumn, BinCodeRules.FormatMessage))];
    }

    private async Task<BranchInfo?> BranchAsync(string code, CancellationToken cancellationToken)
    {
        branchByCode ??= (await branches.ListAsync(cancellationToken))
            .GroupBy(b => b.Code.ToUpperInvariant(), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        return branchByCode.GetValueOrDefault(code);
    }

    private async Task<bool> CanOperateAsync(Guid branchId, CancellationToken cancellationToken)
    {
        if (!operate.TryGetValue(branchId, out var can))
        {
            can = await access.CanOperateAsync(branchId, cancellationToken);
            operate[branchId] = can;
        }

        return can;
    }
}
