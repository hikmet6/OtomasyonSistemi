namespace Otomasyon.Modules.Parties;

/// <summary>
/// The official check-digit rules of Turkish tax numbers: VKN (Vergi Kimlik Numarası, 10 digits, for
/// companies and sole proprietors) and TCKN (T.C. Kimlik Numarası, 11 digits, for individuals).
/// </summary>
internal static class TaxNumber
{
    public const int VknLength = 10;
    public const int TcknLength = 11;

    public static bool IsValidVkn(string? value)
    {
        if (!IsDigits(value, VknLength))
        {
            return false;
        }

        var sum = 0;
        for (var i = 0; i < 9; i++)
        {
            var term = (Digit(value!, i) + (9 - i)) % 10;
            var weighted = term * (1 << (9 - i)) % 9;
            sum += term != 0 && weighted == 0 ? 9 : weighted;
        }

        return (10 - (sum % 10)) % 10 == Digit(value!, 9);
    }

    public static bool IsValidTckn(string? value)
    {
        if (!IsDigits(value, TcknLength) || value![0] == '0')
        {
            return false;
        }

        var odd = Digit(value, 0) + Digit(value, 2) + Digit(value, 4) + Digit(value, 6) + Digit(value, 8);
        var even = Digit(value, 1) + Digit(value, 3) + Digit(value, 5) + Digit(value, 7);

        // The 10th digit comes from the odd and even positions; the 11th is the sum of the first ten.
        var tenth = (((odd * 7) - even) % 10 + 10) % 10;
        var eleventh = (odd + even + tenth) % 10;
        return tenth == Digit(value, 9) && eleventh == Digit(value, 10);
    }

    private static int Digit(string value, int index) => value[index] - '0';

    /// <summary>Only the ASCII digits 0-9 count; <see cref="char.IsDigit(char)"/> would also accept other scripts.</summary>
    private static bool IsDigits(string? value, int length) =>
        value is not null && value.Length == length && value.All(c => c is >= '0' and <= '9');
}
