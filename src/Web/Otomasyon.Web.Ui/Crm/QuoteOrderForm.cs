using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.Web.Ui.Crm;

/// <summary>A line of the window "Siparişe çevir": a main line or one of its alternatives, and how much of it.</summary>
public sealed class QuoteOrderRow
{
    private Guid chosenId;
    private decimal? quantity;

    public QuoteOrderRow(QuoteLineInfo line, int number)
    {
        (Line, Number, chosenId, quantity, Taken) = (line, number, line.Id, Default(line), line.OpenQuantity > 0m);
    }

    /// <summary>The main line with its alternatives as the quote was last read.</summary>
    public QuoteLineInfo Line { get; private set; }

    /// <summary>Its place on the quote, counted from one.</summary>
    public int Number { get; }

    public bool Taken { get; set; }

    public decimal Open => Line.OpenQuantity ?? 0m;

    public IReadOnlyList<QuoteLineInfo> Choices => [Line, .. Line.Alternatives];

    public QuoteLineInfo Chosen => Choices.FirstOrDefault(c => c.Id == chosenId) ?? Line;

    /// <summary>In the unit of the line.</summary>
    public decimal? Quantity
    {
        get => quantity;
        set => (quantity, QuantityError) = (value, null);
    }

    /// <summary>A free-text line has a card already and another one is looked for.</summary>
    public bool ChangesCard { get; set; }

    /// <summary>A free-text line that says nothing yet of the card it is ordered as.</summary>
    public bool NeedsCard => Chosen is { ProductId: null, OrderProductId: null };

    public string? QuantityError { get; private set; }

    public string? CardError { get; set; }

    /// <summary>What was refused of the line and belongs to no box of it.</summary>
    public string? LineError { get; private set; }

    /// <summary>Something of the line has to be put right before it is ordered.</summary>
    public bool IsWrong => Taken && (QuantityError ?? CardError ?? LineError) is not null;

    public void Choose(Guid line)
    {
        chosenId = line;
        ChangesCard = false;
        Forget();
    }

    /// <summary>The line as it is now. What was typed stays; a quantity nobody touched goes on naming all that is open.</summary>
    internal void Follow(QuoteLineInfo line)
    {
        var untouched = quantity == Default(Line);
        Line = line;
        quantity = untouched ? Default(line) : quantity;
    }

    /// <summary>Nothing of the line is chosen any more, and it names all that is open.</summary>
    internal void BeginAnew()
    {
        Forget();
        (Taken, quantity) = (false, Default(Line));
    }

    internal bool Check()
    {
        Forget();
        QuantityError = quantity is not { } wanted || wanted <= 0m ? "Miktar yazın."
            : wanted > Open ? $"En çok {SearchNames.Number(Open)} {Line.UnitName} sipariş edilebilir."
            : null;
        CardError = NeedsCard ? "Sipariş için önce stok kartını seçin." : null;
        return QuantityError is null && CardError is null;
    }

    internal void Refuse(string field, string message)
    {
        switch (field)
        {
            case "quantity": QuantityError = message; break;
            case "productId" when Chosen.ProductId is null: CardError = message; break;
            default: LineError = message; break;
        }
    }

    private void Forget() => (QuantityError, CardError, LineError) = (null, null, null);

    private static decimal? Default(QuoteLineInfo line) => OperationTexts.Plain(line.OpenQuantity ?? 0m);
}

/// <summary>
/// The form of "Siparişe çevir" (CRM-07), without its boxes: what is open of the valid revision, what of it is ordered, and where and when.
/// Only the user changes it while nobody knows whether it was written; otherwise it follows the quote with <see cref="Follow"/>.
/// </summary>
public sealed class QuoteOrderForm
{
    /// <summary>An order is told with this many of its lines.</summary>
    private const int NamedLines = 5;

    private List<QuoteOrderRow> rows = [];
    private IReadOnlyList<QuoteOrderRow> sent = [];

    public QuoteOrderForm(QuoteDetail quote)
    {
        Quote = quote;
        rows = RowsOf(quote);
    }

    /// <summary>The quote the form shows. What is sent goes with its version, so that nothing is ordered the user did not see.</summary>
    public QuoteDetail Quote { get; private set; }

    /// <summary>The lines something is open of.</summary>
    public IReadOnlyList<QuoteOrderRow> Rows => [.. rows.Where(r => r.Open > 0m)];

    public DateTime? DeliveryDate { get; set; }

    public bool Urgent { get; set; }

    public string? Note { get; set; }

    /// <summary>Why nothing can be ordered of the quote as it stands; null when it can.</summary>
    public string? Blocked =>
        Quote.CloseKind is not null ? "Teklif kapatılmış; siparişe çevrilemez."
        : Quote.PendingOrder is not null ? "Yarım kalan bir sipariş var. Bu pencereyi kapatıp teklifte “Tamamla”ya basın."
        : Quote.Current.SentAt is null ? "Açık bir revizyon taslağı var; önce gönderin ya da silin."
        : Rows.Count == 0 ? "Teklifin açık miktarı kalmadı."
        : null;

    /// <summary>What goes into the order, per currency and without VAT: an order carries none.</summary>
    public IReadOnlyList<QuoteCurrencyTotal> Totals => QuoteMath.TotalsOf(
        Rows.Where(r => r is { Taken: true, Quantity: > 0m } && r.Quantity <= r.Open).Select(r => r.Chosen with { Quantity = r.Quantity!.Value, Alternatives = [] }));

    /// <summary>The lines whose card or open quantity the last <see cref="Follow"/> changed: "Satır 2", "Satır 3: açığı kalmadı".</summary>
    public IReadOnlyList<string> Changes { get; private set; } = [];

    /// <summary>Shows the quote as it is now and keeps what was typed.</summary>
    /// <returns>Whether that was possible: a revision sent meanwhile has other lines, and the form begins anew with them.</returns>
    public bool Follow(QuoteDetail quote)
    {
        var same = quote.Current.No == Quote.Current.No;
        (Quote, Changes) = (quote, []);
        if (!same)
        {
            (rows, sent) = (RowsOf(quote), []);
            return false;
        }

        var lines = quote.Current.Lines.ToDictionary(l => l.Id);
        var changes = new List<string>();
        foreach (var row in rows)
        {
            if (lines.TryGetValue(row.Line.Id, out var line))
            {
                var (open, cards) = (row.Open, CardsOf(row));
                row.Follow(line);
                if (open != row.Open || (row.Open > 0m && !cards.SequenceEqual(CardsOf(row))))
                {
                    changes.Add($"Satır {row.Number}{(row.Open > 0m ? null : ": açığı kalmadı")}");
                }
            }
        }

        Changes = changes;
        return true;

        static List<Guid?> CardsOf(QuoteOrderRow row) => [.. row.Choices.Select(c => c.OrderProductId)];
    }

    /// <summary>Takes back every choice: another order of the rest is then one the user makes, and no press that was still meant for the first.</summary>
    public void BeginAnew() => rows.ForEach(r => r.BeginAnew());

    /// <summary>Marks what is missing. False when there is something, or nothing is chosen.</summary>
    public bool Check() => Rows.Where(r => r.Taken).ToList() is { Count: > 0 } taken && taken.Count(r => r.Check()) == taken.Count;

    /// <summary>The form as it is sent, without its key and version: neither makes it another form.</summary>
    public OrderQuoteRequest ToRequest(Guid branchId)
    {
        sent = [.. Rows.Where(r => r.Taken)];
        return new(
            null, null, branchId, [.. sent.Select(r => new OrderQuoteLine(r.Chosen.Id, r.Quantity ?? 0m))],
            DeliveryDate is { } day ? DateOnly.FromDateTime(day) : null, Urgent, string.IsNullOrWhiteSpace(Note) ? null : Note.Trim());
    }

    /// <summary>Puts each message of a refusal at its line; what is about no line of the form comes back.</summary>
    /// <param name="boxes">The fields of the head that have a box of their own.</param>
    public IReadOnlyList<string> Place(ApiResult result, IReadOnlyCollection<string> boxes)
    {
        if (result.Fields.Count == 0)
        {
            return result.Errors;
        }

        var others = new List<string>();
        foreach (var (field, messages) in result.Fields)
        {
            if (QuoteLinePath.Read(field) is { } path && path.Line < sent.Count && Rows.Contains(sent[path.Line]))
            {
                sent[path.Line].Refuse(path.Field, string.Join(' ', messages));
            }
            else if (!boxes.Contains(field))
            {
                others.AddRange(messages);
            }
        }

        return others;
    }

    /// <summary>
    /// The order this form made, looked for in the quote as it was read after the form was sent: one that was not there before and says the
    /// same. Of two orders on one version of the quote only the first is taken, so an order of somebody else that says exactly the same passes for it
    /// too: nothing is ordered twice by that, and the quote stands as the user wanted it.
    /// </summary>
    public QuoteOrderInfo? MadeBy(OrderQuoteRequest request, QuoteDetail now) => now.Orders.LastOrDefault(o =>
        Quote.Orders.All(before => before.Id != o.Id)
        && (o.BranchId, o.DeliveryDate, o.Urgent) == (request.BranchId, request.DeliveryDate, request.Urgent)
        && (request.Note is null || o.Note?.EndsWith(request.Note, StringComparison.Ordinal) == true)
        && o.Lines.Select(l => new OrderQuoteLine(l.LineId, l.Quantity)).SequenceEqual(request.Lines!));

    /// <summary>The orders that came to the quote since it was read before, whoever made them; one that was cut counts when it is completed.</summary>
    public static IReadOnlyList<QuoteOrderInfo> NewOrders(QuoteDetail before, QuoteDetail now) =>
        [.. now.Orders.Where(o => o.OrderCode is not null && !before.Orders.Any(b => b.Id == o.Id && b.OrderCode is not null))];

    /// <summary>"bu tekliften MS-000001 siparişi açıldı (Ayşe Kaya): 4 Adet RLM-1 6204 2RS".</summary>
    public static string Opened(IEnumerable<QuoteOrderInfo> orders) => "bu tekliften "
        + string.Join("; ", orders.Select(o => $"{o.OrderCode} siparişi açıldı{(o.CreatedByName is { } maker ? $" ({maker})" : null)}: {WhatOf(o)}"));

    /// <summary>"4 Adet RLM-1 6204 2RS, 2 Adet Özel burç".</summary>
    public static string WhatOf(QuoteOrderInfo order) =>
        string.Join(", ", order.Lines.Take(NamedLines).Select(l => $"{SearchNames.Number(l.Quantity)} {l.UnitName} {(l.Code is { } code ? $"{code} " : null)}{l.Description}"))
            + (order.Lines.Count > NamedLines ? $" ve {order.Lines.Count - NamedLines} kalem daha" : null);

    private static List<QuoteOrderRow> RowsOf(QuoteDetail quote) => [.. quote.Current.Lines.Select((l, i) => new QuoteOrderRow(l, i + 1))];
}
