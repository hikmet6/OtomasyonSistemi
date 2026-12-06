namespace Otomasyon.Modules.Inventory.Tests;

public sealed class BinPasteParserTests
{
    [Fact]
    public void Splits_lines_on_commas_semicolons_and_tabs_and_trims_each_code()
    {
        var paste = BinPasteParser.Parse(["AA1, AA2;AA3", " AB01\tAB02 ", "B5"]);

        Assert.Equal(
            [new BinPasteEntry(1, "AA1", 1), new(1, "AA2", 1), new(1, "AA3", 1), new(2, "AB01", 1), new(2, "AB02", 1), new(3, "B5", 1)],
            paste.Entries);
        Assert.Equal(6, paste.Count);
    }

    [Fact]
    public void Blank_lines_and_empty_pieces_are_skipped_but_keep_the_line_numbers()
    {
        var paste = BinPasteParser.Parse(["", "  ", "AA1,,", "\r", "AA2"]);

        Assert.Equal([new BinPasteEntry(3, "AA1", 1), new(5, "AA2", 1)], paste.Entries);
    }

    [Fact]
    public void A_code_written_twice_counts_once_at_its_first_line()
    {
        var paste = BinPasteParser.Parse(["AA1", "aa1 ", "AA2", "AA1"]);

        Assert.Equal([new BinPasteEntry(1, "AA1", 3), new(3, "AA2", 1)], paste.Entries);
        Assert.Equal(4, paste.Count);
    }

    [Fact]
    public void Lines_inside_one_entry_are_split_too()
    {
        var paste = BinPasteParser.Parse(["AA1\nAA2\r\nAA3"]);

        Assert.Equal(["AA1", "AA2", "AA3"], paste.Entries.Select(e => e.Text));
        Assert.Equal([1, 2, 3], paste.Entries.Select(e => e.Line));
    }

    [Fact]
    public void Counts_every_code_so_more_than_a_thousand_can_be_refused()
    {
        var paste = BinPasteParser.Parse([.. Enumerable.Range(1, 1001).Select(i => $"R{i}")]);

        Assert.Equal(1001, paste.Count);
        Assert.True(paste.Count > BinPasteParser.MaxCodes);
    }
}
