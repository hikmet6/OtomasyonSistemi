namespace Otomasyon.Web.Ui.Operations;

/// <summary>
/// Which answers the page of one document may show (SOLID-10 E-bug-3). Its reads and writes are numbered as they are asked, and an
/// answer is shown only over one that was asked before it, so a late one never brings an older state back. Unlike with
/// <see cref="LatestRead"/> a read that fails takes no other's place: the page keeps the last answer that did come.
/// </summary>
public sealed class DocumentAnswers
{
    private int asked;
    private int shown;

    /// <summary>A read or a write begins: its number.</summary>
    public int Ask() => ++asked;

    /// <summary>The answer of a read is in: whether the page shows it. A refusal is shown too, but the answers before it still may follow.</summary>
    public bool Takes(int read, bool succeeded = true)
    {
        if (read < shown)
        {
            return false;
        }

        shown = succeeded ? read : shown;
        return true;
    }

    /// <summary>
    /// The document as a write left it is in: whether the page shows it. Not when a read asked after the write is shown, which may
    /// know more. With <paramref name="readAgain"/> a read was asked during the write: nobody can say on which side of it that one
    /// saw the document, so its answer is dropped and the document is read once more. What the write says has
    /// a number of its own, above every read asked so far.
    /// </summary>
    public bool TakesWritten(int write, out bool readAgain)
    {
        readAgain = asked > write;
        if (shown > write)
        {
            return false;
        }

        shown = ++asked;
        return true;
    }
}
