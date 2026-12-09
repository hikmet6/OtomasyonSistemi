using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Modules.Parties.Persistence;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Parties;

/// <summary>
/// The "Cariler" Excel template (issue 13). Natural key: the party code. A row with a blank code is a new card and takes
/// the next code when written (a dry run takes none); a filled code must name an existing card (codes are given by the
/// system, never by a file). In "Var olanı da güncelle" mode a known card takes the row's filled cells only. The personal
/// columns (tax number, tax office, phone, e-mail, address; KVKK) are ignored with a warning for a user who may not see
/// them, and a card's stored values for them are kept.
/// </summary>
internal sealed class PartyImportTemplate(PartiesDbContext db, PartyWriter writer) : IImportTemplate
{
    public const string CodeColumn = "Kod";
    public const string TitleColumn = "Unvan";
    public const string KindColumn = "Tür";
    public const string CustomerColumn = "Müşteri mi";
    public const string SupplierColumn = "Tedarikçi mi";
    public const string TaxNumberColumn = "Vergi no";
    public const string TaxOfficeColumn = "Vergi dairesi";
    public const string PhoneColumn = "Telefon";
    public const string EmailColumn = "E-posta";
    public const string AddressColumn = "Adres";
    public const string ActiveColumn = "Aktif";

    public const string PersonalIgnored =
        "Vergi no, vergi dairesi, telefon, e-posta ve adres sütunları yok sayıldı: cari detaylarını görme izniniz yok (KVKK). Kayıtlı değerler korunur.";

    private static readonly string[] PersonalColumns = [TaxNumberColumn, TaxOfficeColumn, PhoneColumn, EmailColumn, AddressColumn];

    private bool? personal;

    public string Key => "cariler";

    public string Title => "Cariler";

    public IReadOnlyList<ExcelColumn> Columns { get; } =
    [
        new(CodeColumn, ExcelColumnKind.Code, IsKey: true,
            Description: "Var olan carinin kodu (C-000001). Yeni cari için boş bırakın; kodu sistem verir.", Example: "C-000001"),
        new(TitleColumn, Required: true, Description: $"Cari unvanı; yeni caride zorunlu, en çok {PartyRules.TitleLength} karakter.", Example: "ÖRNEK RULMAN LTD. ŞTİ."),
        new(KindColumn, Description: "Firma ya da Şahıs (boşsa yeni caride Firma).", Example: "Firma"),
        new(CustomerColumn, ExcelColumnKind.Boolean, Description: "Evet / Hayır.", Example: "Evet"),
        new(SupplierColumn, ExcelColumnKind.Boolean, Description: "Evet / Hayır.", Example: "Hayır"),
        new(TaxNumberColumn, ExcelColumnKind.Code, Description: "VKN (10 hane) ya da şahıs için TCKN (11 hane); kontrol hanesi denetlenir.", Example: "1234567890"),
        new(TaxOfficeColumn, Description: "Vergi dairesi.", Example: "Kadıköy"),
        new(PhoneColumn, ExcelColumnKind.Code, Description: "Telefon.", Example: "0216 555 00 00"),
        new(EmailColumn, Description: "E-posta adresi.", Example: "satis@ornek.com"),
        new(AddressColumn, Description: "Adres.", Example: "İstanbul"),
        new(ActiveColumn, ExcelColumnKind.Boolean, Description: "Evet / Hayır (boşsa yeni caride Evet).", Example: "Evet"),
    ];

    public string ImportPermission => PartiesPermissions.PartiesImport;

    public string? ExportPermission => PartiesPermissions.PartiesExport;

    public string? ExportKey => "cariler";

    public IReadOnlyList<string> GuideNotes { get; } =
    [
        "Boş hücre bir değeri silmez: güncellemede yalnız dolu hücreler yazılır. Bir alanı boşaltmak için Cariler ekranını kullanın.",
    ];

    public string? KeyOf(ExcelRow row) => row.Has(CodeColumn) ? ExcelValue.Upper(row[CodeColumn]) : null;

    public async Task<IReadOnlyList<ImportOutcome>> ValidateAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken)
    {
        var known = await KnownAsync(part, tracked: false, cancellationToken);
        var personalAllowed = await PersonalAsync(context, cancellationToken);
        return [.. part.Select(row => Decide(row, known, personalAllowed, context).Outcome)];
    }

    public async Task<IReadOnlyList<ImportOutcome>> ApplyAsync(IReadOnlyList<ExcelRow> part, ImportContext context, CancellationToken cancellationToken)
    {
        var known = await KnownAsync(part, tracked: true, cancellationToken);
        var personalAllowed = await PersonalAsync(context, cancellationToken);
        var outcomes = new List<ImportOutcome>();
        foreach (var row in part)
        {
            var (outcome, request, party) = Decide(row, known, personalAllowed, context);
            if (outcome.Kind == ImportOutcomeKind.Create)
            {
                var (_, problem) = await writer.CreateAsync(request!, save: false, cancellationToken);
                outcome = problem is null ? outcome : ImportOutcome.Invalid(ColumnOf(problem.Field), problem.Message);
            }
            else if (outcome.Kind == ImportOutcomeKind.Update && PartyWriter.Update(request!, party!) is { } problem)
            {
                outcome = ImportOutcome.Invalid(ColumnOf(problem.Field), problem.Message);
            }

            outcomes.Add(outcome);
        }

        if (outcomes.Any(o => o.IsInvalid))
        {
            db.ChangeTracker.Clear();
            return outcomes;
        }

        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return outcomes;
    }

    private (ImportOutcome Outcome, SavePartyRequest? Request, Party? Party) Decide(
        ExcelRow row, Dictionary<string, Party> known, bool personalAllowed, ImportContext context)
    {
        Party? party = null;
        if (row.Has(CodeColumn))
        {
            var code = ExcelValue.Upper(row[CodeColumn]);
            if (!known.TryGetValue(code, out party))
            {
                return (ImportOutcome.Invalid(CodeColumn,
                    $"Cari bulunamadı: '{row[CodeColumn]}'. Yeni cari için Kod sütununu boş bırakın; kodu sistem verir."), null, null);
            }

            if (!context.Updates)
            {
                return (ImportOutcome.Unchanged, null, party);
            }
        }

        var start = party is null
            ? new SavePartyRequest(string.Empty, PartyKind.Company, IsActive: true)
            : PartyWriter.RequestOf(party);
        var issues = new List<ExcelCellIssue>();
        var request = start;
        if (row.Has(TitleColumn))
        {
            request = request with { Title = row[TitleColumn] };
        }

        if (row.Has(KindColumn))
        {
            switch (SearchText.Fold(row[KindColumn]))
            {
                case "FIRMA":
                    request = request with { Kind = PartyKind.Company };
                    break;
                case "SAHIS":
                    request = request with { Kind = PartyKind.Individual };
                    break;
                default:
                    issues.Add(new(KindColumn, $"Tür Firma ya da Şahıs olmalı: '{row[KindColumn]}'."));
                    break;
            }
        }

        request = Flag(row, CustomerColumn, request, (r, v) => r with { IsCustomer = v }, issues);
        request = Flag(row, SupplierColumn, request, (r, v) => r with { IsSupplier = v }, issues);
        request = Flag(row, ActiveColumn, request, (r, v) => r with { IsActive = v }, issues);
        if (personalAllowed)
        {
            request = request with
            {
                TaxNumber = row.Has(TaxNumberColumn) ? row[TaxNumberColumn].Replace(" ", string.Empty, StringComparison.Ordinal) : request.TaxNumber,
                TaxOffice = row.Has(TaxOfficeColumn) ? row[TaxOfficeColumn] : request.TaxOffice,
                Phone = row.Has(PhoneColumn) ? row[PhoneColumn] : request.Phone,
                Email = row.Has(EmailColumn) ? row[EmailColumn] : request.Email,
                Address = row.Has(AddressColumn) ? row[AddressColumn] : request.Address,
            };
        }

        if (issues.Count > 0)
        {
            return (ImportOutcome.Invalid(issues), null, party);
        }

        if (PartyWriter.Check(request) is { } problem)
        {
            return (ImportOutcome.Invalid(ColumnOf(problem.Field), problem.Message), null, party);
        }

        if (party is null)
        {
            return (ImportOutcome.Create, request, null);
        }

        return (request == start ? ImportOutcome.Unchanged : ImportOutcome.Update, request, party);
    }

    private static SavePartyRequest Flag(
        ExcelRow row, string column, SavePartyRequest request, Func<SavePartyRequest, bool, SavePartyRequest> set, List<ExcelCellIssue> issues)
    {
        if (!row.Has(column))
        {
            return request;
        }

        if (ExcelValue.TryBoolean(row[column], out var value, out var error))
        {
            return set(request, value);
        }

        issues.Add(new(column, error));
        return request;
    }

    private async Task<bool> PersonalAsync(ImportContext context, CancellationToken cancellationToken)
    {
        personal ??= await context.Permissions.HasAsync(PartiesPermissions.PartiesDetails, cancellationToken)
            || await context.Permissions.HasAsync(PartiesPermissions.PartiesManage, cancellationToken);
        if (personal == false && PersonalColumns.Any(context.Sheet.HasColumn))
        {
            context.AddWarning(PersonalIgnored);
        }

        return personal.Value;
    }

    private async Task<Dictionary<string, Party>> KnownAsync(IReadOnlyList<ExcelRow> part, bool tracked, CancellationToken cancellationToken)
    {
        var codes = part.Where(row => row.Has(CodeColumn)).Select(row => ExcelValue.Upper(row[CodeColumn])).Distinct().ToList();
        if (codes.Count == 0)
        {
            return new Dictionary<string, Party>(StringComparer.Ordinal);
        }

        var query = tracked ? db.Parties : db.Parties.AsNoTracking();
        return (await query.Where(p => codes.Contains(p.Code)).ToListAsync(cancellationToken))
            .ToDictionary(p => p.Code.ToUpperInvariant(), StringComparer.Ordinal);
    }

    private static string ColumnOf(string field) => field switch
    {
        "title" => TitleColumn,
        "kind" => KindColumn,
        "taxNumber" => TaxNumberColumn,
        "taxOffice" => TaxOfficeColumn,
        "phone" => PhoneColumn,
        "email" => EmailColumn,
        "address" => AddressColumn,
        _ => CodeColumn,
    };
}
