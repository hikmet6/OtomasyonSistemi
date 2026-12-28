namespace Otomasyon.Modules.Inventory.Contracts;

/// <summary>Where a transfer (T2-06) stands. The numbers are stored; never renumber them.</summary>
public enum TransferStatus
{
    /// <summary>Hazırlanıyor: it is picked at the sending location; nothing has left.</summary>
    Preparing = 1,

    /// <summary>Yolda: the vehicle left; what is not taken over yet lies in the sender's Yoldaki.</summary>
    OnTheWay = 2,

    /// <summary>Teslim alındı: nothing of it is on the way any more.</summary>
    Received = 3,

    /// <summary>İptal edildi: given up before anything left.</summary>
    Cancelled = 4,
}

/// <summary>Limits of a transfer's texts and lines.</summary>
public static class TransferLimits
{
    public const int NoteLength = 500;

    public const int ReasonLength = 200;

    public const int MaxLines = 500;
}
