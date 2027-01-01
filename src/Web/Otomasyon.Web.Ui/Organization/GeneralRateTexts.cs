using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;
using Otomasyon.Web.Ui.Operations;

namespace Otomasyon.Web.Ui.Organization;

/// <summary>How the general rate reads on the screens.</summary>
public static class GeneralRateTexts
{
    public const string Title = "Genel Kur";
    public const string NotToday = "bugünün kuru değil";

    /// <summary>With two decimals at least: "41,20".</summary>
    public static string Rate(decimal rate) => rate.ToString("0.00####", OperationTexts.Turkish);

    /// <summary>"Genel kur: 41,20 (01.01.2027)": the day in Istanbul it was entered.</summary>
    public static string Suggestion(GeneralRateInfo rate) => $"Genel kur: {Rate(rate.Rate)} ({OperationTexts.Date(IstanbulTime.DayOf(rate.EnteredAt))})";

    /// <summary>Whether the rate was entered on the business's day of <paramref name="now"/>.</summary>
    public static bool IsToday(DateTimeOffset enteredAt, DateTimeOffset now) => IstanbulTime.DayOf(enteredAt) == IstanbulTime.DayOf(now);
}
