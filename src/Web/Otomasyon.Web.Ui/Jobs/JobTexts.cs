using System.Globalization;
using MudBlazor;
using Otomasyon.Modules.Jobs.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Web.Ui.Jobs;

/// <summary>The texts of Zamanlanmış İşler (T2-14). Every time is Istanbul time, whatever the clock of the device says.</summary>
public static class JobTexts
{
    public const string Title = "Zamanlanmış İşler";

    public const string ClosedServerRule =
        "Sunucu planlanan saatte kapalıysa iş, sunucu açılınca bir kez çalışır; kaçan her saat için ayrı ayrı çalışmaz.";

    public const string Zone = "Saatler İstanbul saatidir.";

    public const string RunNow = "Şimdi çalıştır";

    public const string Unreadable = "Sayı okunamadı";

    public const string TimeProblem = "Saati saat ve dakika olarak yazın (ör. 03:00).";

    /// <summary>A start that got no answer: the server may have begun.</summary>
    public const string MayHaveStarted = "İş başlamış olabilir; geçmişine bakın.";

    /// <summary>A save that got no answer: the server may have written it.</summary>
    public const string MayHaveSaved = "Ayarlar kaydedilmiş olabilir;";

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    public static IReadOnlyList<DayOfWeek> Weekdays { get; } =
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday];

    public static string FrequencyOf(JobFrequency frequency) => frequency switch
    {
        JobFrequency.Daily => "Her gün",
        JobFrequency.Weekly => "Her hafta",
        _ => "Her ay",
    };

    public static string WeekdayOf(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "Pazartesi",
        DayOfWeek.Tuesday => "Salı",
        DayOfWeek.Wednesday => "Çarşamba",
        DayOfWeek.Thursday => "Perşembe",
        DayOfWeek.Friday => "Cuma",
        DayOfWeek.Saturday => "Cumartesi",
        _ => "Pazar",
    };

    public static string Plan(JobSummary job) => "Plan: " + job.Frequency switch
    {
        JobFrequency.Weekly when job.Weekday is { } day => $"Her hafta {WeekdayOf(day)}",
        JobFrequency.Monthly => $"Her ayın {job.DayOfMonth}. günü",
        _ => FrequencyOf(job.Frequency),
    } + $" {Clock(job.Time)}";

    public static string Next(JobSummary job) => job.NextRunAt is { } next ? $"Sonraki çalışma: {Time(next)}" : "Kapalı: kendiliğinden çalışmaz";

    public static bool IsRunning(JobSummary job) => job.LastRun?.Status == JobRunStatus.Running;

    /// <summary>The one mark of a card: what goes on now comes before what went wrong, and that before on or off.</summary>
    public static (string Text, Color Color) State(JobSummary job) =>
        IsRunning(job) ? ("Çalışıyor", Color.Info)
        : job.Failing ? ("Hata", Color.Error)
        : job.Enabled ? ("Açık", Color.Success)
        : ("Kapalı", Color.Default);

    public static string LastRun(JobRunItem? run) => run is null ? "Henüz çalışmadı"
        : $"Son çalışma: {Time(run.StartedAt)} · {StatusOf(run.Status)}"
            + (run.Status == JobRunStatus.Running ? string.Empty : $" · {Count(run.Count)} kayıt silindi");

    public static string StatusOf(JobRunStatus status) => status switch
    {
        JobRunStatus.Running => "Çalışıyor",
        JobRunStatus.Succeeded => "Başarılı",
        JobRunStatus.Failed => "Hata",
        _ => "Yarıda kaldı",
    };

    /// <summary>Said of a run that began well after its hour; null for the others.</summary>
    public static string? Late(JobRunItem run) => run is { Late: true, PlannedFor: { } planned } ? $"Geç çalıştı: planlanan {Time(planned)}" : null;

    /// <summary>How long a run took; none while it runs, nor when it was cut: the end written then may be that of a repair days later.</summary>
    public static string Duration(JobRunItem run)
    {
        if (run.Status == JobRunStatus.Interrupted || run.FinishedAt is not { } end)
        {
            return "—";
        }

        var took = end - run.StartedAt;
        return took.TotalSeconds < 1 ? "1 sn’den az"
            : took.TotalMinutes < 1 ? $"{took.Seconds} sn"
            : took.TotalHours < 1 ? $"{took.Minutes} dk {took.Seconds} sn"
            : $"{(int)took.TotalHours} sa {took.Minutes} dk";
    }

    public static string SettingOf(JobSetting? setting, int? value) => setting is null || value is not { } number ? "—" : $"{Count(number)} {setting.Unit}";

    /// <summary>The server's own words for a setting it refuses.</summary>
    public static string RangeProblem(JobSetting setting) => $"{setting.Label} {setting.Min} ile {setting.Max} {setting.Unit} arasında olmalı.";

    /// <summary>What a run would delete now, beside the box of the setting.</summary>
    public static string Preview(JobPreview preview) => preview.Count == 0 ? "Şu an silinecek kayıt yok"
        : $"Şu an silinecek: {Count(preview.Count)} kayıt"
            + (preview.Oldest is { } oldest ? $" (en eskisi {IstanbulTime.DayOf(oldest).ToString("dd.MM.yyyy", Turkish)})" : string.Empty);

    /// <summary>The question before a job begins to delete by itself, or more than it did.</summary>
    public static string PlanQuestion(int count) =>
        $"Bugünkü verilere göre {Count(count)} kayıt silinecek. Sayı, iş çalışana kadar değişebilir. Silinen kayıtlar geri gelmez.";

    public static string RunQuestion(string name, int count) => count == 0
        ? "Şu an silinecek kayıt yok. Yine de çalıştırılsın mı?"
        : $"{name}: {Count(count)} kayıt kalıcı olarak silinecek. Devam edilsin mi?";

    /// <summary>Without the count nothing is deleted: <paramref name="undone"/> says what was not done.</summary>
    public static string NoCount(string undone, string why) => $"Silinecek kayıt sayısı okunamadı, {undone}. {why}";

    public static string Count(int count) => count.ToString("N0", Turkish);

    public static string Time(DateTimeOffset moment) => IstanbulTime.Of(moment).ToString("dd.MM.yyyy HH:mm", Turkish);

    public static string Clock(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Reads a typed hour and minute, with a colon or a dot between them; null for a text that is none.</summary>
    public static TimeOnly? ReadClock(string? text) =>
        TimeOnly.TryParseExact(text?.Trim(), ["H:mm", "HH:mm", "H.mm", "HH.mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;
}
