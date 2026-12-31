namespace Otomasyon.SharedKernel;

/// <summary>
/// The days a report may be asked for, and what it answers to others. The edges of the calendar have no instant in Istanbul
/// or no day after them, so they are refused before <see cref="IstanbulTime.StartOf"/>.
/// </summary>
public static class ReportDays
{
    public const string BackwardsMessage = "Bitiş tarihi başlangıçtan önce olamaz.";

    public const string RangeMessage = "Tarih 01.01.2000 ile 31.12.2100 arasında olmalı.";

    public static readonly DateOnly First = new(2000, 1, 1);

    public static readonly DateOnly Last = new(2100, 12, 31);

    /// <summary>Whether the day is one a report cannot be asked for; no day is not.</summary>
    public static bool Outside(DateOnly? day) => day < First || day > Last;
}
