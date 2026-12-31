using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Jobs.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Jobs;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Pages.Jobs;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Zamanlanmış İşler (T2-14, R9, R11, R15): a job deletes for good, so the count of exactly what will be used is read before every
/// question, a count that cannot be read stops the action and is never a zero, and a refusal stands where the button was pressed.
/// </summary>
public sealed class JobScreenTests
{
    private const string Lists = "Eski dağıtım listelerini sil";
    private const string Notes = "Eski bildirimleri sil";
    private const string RunNow = "Şimdi çalıştır";
    private const string Months = "Kapanışından bu yana";
    private const string Changed = "Ayarlar bu arada değişti. Güncel ayarlara bakıp yeniden deneyin.";
    private const string Lost = "Sunucuya ulaşılamadı.";
    private const string Running = "Bu iş şu anda çalışıyor. Bitmesini bekleyin.";
    private const string Range = "Kapanışından bu yana 1 ile 120 ay arasında olmalı.";

    /// <summary>03:00 in Istanbul on the first of January.</summary>
    private static readonly DateTimeOffset Night = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static JobSummary Job(
        bool enabled = false, int? setting = 12, byte version = 1, JobRunItem? last = null, bool failing = false, JobFrequency frequency = JobFrequency.Daily,
        DayOfWeek? weekday = null, int? day = null) =>
        new("lists", Lists, "Kapanmış listeleri siler.", new(Months, "ay", 1, 120, 12), enabled, frequency, weekday, day, new TimeOnly(3, 0), setting,
            enabled ? Night : null, [version], last, failing);

    private static JobSummary Other() => Job() with { Key = "notes", Name = Notes, Setting = new("Bildirimin yaşı", "gün", 30, 3650, 90), SettingValue = 90, RowVersion = null };

    private static JobRunItem Run(
        long id = 1, JobRunStatus status = JobRunStatus.Succeeded, int count = 1250, string? error = null, bool late = false, string? by = null) =>
        new(id, by is null ? JobRunTrigger.Scheduled : JobRunTrigger.Manual, by, by is null ? Night : null, Night.AddMinutes(late ? 90 : 0),
            status == JobRunStatus.Running ? null : Night.AddMinutes(late ? 90 : 0).AddSeconds(75), status, count, 12, error, late);

    [Fact]
    public async Task The_cards_show_state_plan_and_last_run()
    {
        await using var place = new Place(Job(), Other());
        var html = await place.ShowAsync();
        Says(html, Lists, Notes, "Kapalı", "Plan: Her gün 03:00", "Kapanışından bu yana: 12 ay", "Bildirimin yaşı: 90 gün", "Kapalı: kendiliğinden çalışmaz", "Henüz çalışmadı");

        place.Desk.Jobs = [Job(enabled: true, last: Run(), frequency: JobFrequency.Weekly, weekday: DayOfWeek.Monday)];
        Says(await place.SignalAsync(), "Açık", "Plan: Her hafta Pazartesi 03:00", "Sonraki çalışma: 01.01.2027 03:00", "Son çalışma: 01.01.2027 03:00 · Başarılı · 1.250 kayıt silindi");

        place.Desk.Jobs = [Job(enabled: true, last: Run(status: JobRunStatus.Failed, count: 30, error: "İş tamamlanamadı.", late: true), failing: true, frequency: JobFrequency.Monthly, day: 1)];
        Says(await place.SignalAsync(), "Hata", "Plan: Her ayın 1. günü 03:00", "Son çalışma: 01.01.2027 04:30 · Hata · 30 kayıt silindi", "İş tamamlanamadı.", "Geç çalıştı: planlanan 01.01.2027 03:00");

        place.Desk.Jobs = [Job(last: Run(status: JobRunStatus.Interrupted, count: 0))];
        Says(await place.SignalAsync(), "Kapalı", "Yarıda kaldı · 0 kayıt silindi");

        // While it runs its count is not known yet, and nobody starts it a second time.
        place.Desk.Jobs = [Job(last: Run(status: JobRunStatus.Running, count: 0))];
        html = await place.SignalAsync();
        Says(html, "Çalışıyor");
        Assert.DoesNotContain("0 kayıt", html, StringComparison.Ordinal);
        Assert.True(place.Screen.Button(RunNow).Disabled);
    }

    [Fact]
    public async Task The_rule_about_a_closed_server_is_written()
    {
        await using var place = new Place(Job());

        Says(await place.ShowAsync(),
            "Sunucu planlanan saatte kapalıysa iş, sunucu açılınca bir kez çalışır; kaçan her saat için ayrı ayrı çalışmaz.", "Saatler İstanbul saatidir.");
    }

    /// <summary>Two cards have the same buttons: a screen reader hears which job each one is for.</summary>
    [Fact]
    public async Task Every_button_of_a_card_names_its_job()
    {
        await using var place = new Place(Job(), Other());
        var html = await place.ShowAsync();

        foreach (var name in new[] { Lists, Notes })
        {
            Says(html, $"aria-label=\"{name}: Düzenle\"", $"aria-label=\"{name}: {RunNow}\"", $"aria-label=\"{name}: Geçmiş\"");
        }

        Assert.Equal(2, Regex.Count(html, "aria-expanded=\"false\""));
    }

    [Fact]
    public async Task A_list_that_cannot_be_read_says_so_and_is_tried_again()
    {
        await using var place = new Place(Job()) { Desk = { ListFails = true } };
        var html = await place.ShowAsync();
        Says(html, Lost);
        Assert.DoesNotContain("Zamanlanmış iş yok", html, StringComparison.Ordinal);

        place.Desk.ListFails = false;
        await place.Screen.ClickAsync("Yeniden dene");
        html = await place.HtmlAsync();
        Says(html, Lists);
        Assert.DoesNotContain(Lost, html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_jobs_signal_reloads_the_cards()
    {
        await using var place = new Place(Job());
        await place.ShowAsync();

        place.Desk.Jobs = [Job(enabled: true)];
        Says(await place.SignalAsync(), "Sonraki çalışma");

        // A quiet reading that fails keeps what is shown.
        place.Desk.ListFails = true;
        var html = await place.SignalAsync();
        Says(html, Lists, "Sonraki çalışma");
        Assert.DoesNotContain(Lost, html, StringComparison.Ordinal);
    }

    /// <summary>The first reading is still on its way when a later one is answered: what it brings then is older.</summary>
    [Fact]
    public async Task An_older_reading_of_the_cards_does_not_replace_a_newer_one()
    {
        await using var place = new Place(Job());
        var slow = new TaskCompletionSource<ApiResult<IReadOnlyList<JobSummary>>>();
        place.Desk.ListAnswers.Enqueue(slow.Task);
        var root = await place.BeginAsync();

        place.Desk.Jobs = [Job(enabled: true)];
        Says(await place.SignalAsync(), "Sonraki çalışma");
        slow.SetResult(ApiResult<IReadOnlyList<JobSummary>>.Success([Job()]));
        await root.QuiescenceTask;
        await place.SettleAsync();

        Says(await place.HtmlAsync(), "Sonraki çalışma");
        Assert.Empty(place.Screen.Parts<MudProgressLinear>());
    }

    // ---- Settings

    [Fact]
    public async Task The_preview_follows_the_typed_value()
    {
        await using var place = new Place(Job());
        place.Desk.Preview = (_, setting) => Task.FromResult(ApiResult<JobPreview>.Success(
            setting == 24 ? new(0, null) : new(1000 + setting!.Value, new DateTimeOffset(2025, 2, 4, 22, 0, 0, TimeSpan.Zero))));
        await place.EditAsync();
        Says(await place.WindowAsync(), $"{Lists}: ayarlar", "Şu an silinecek: 1.012 kayıt (en eskisi 05.02.2025)");

        // The old count goes with the old value, and what is typed on the way is not asked for.
        await place.Screen.KeyAsync(Months, "2");
        await place.Screen.KeyAsync(Months, "24");
        Assert.DoesNotContain("1.012", await place.WindowAsync(), StringComparison.Ordinal);
        place.Clock.Advance(TimeSpan.FromMilliseconds(399));
        Assert.Equal([12], place.Desk.Previewed);
        place.Clock.Advance(TimeSpan.FromMilliseconds(1));
        await place.UntilSaidAsync("Şu an silinecek kayıt yok");
        Assert.Equal([12, 24], place.Desk.Previewed);
    }

    [Fact]
    public async Task A_late_count_does_not_replace_that_of_a_newer_value()
    {
        await using var place = new Place(Job());
        var slow = new TaskCompletionSource<ApiResult<JobPreview>>();
        place.Desk.Preview = (_, setting) => setting == 5 ? slow.Task : Task.FromResult(Count(setting!.Value * 100));
        await place.EditAsync();
        await place.TypeAsync("5");
        await place.TypeAsync("6");
        await place.UntilSaidAsync("600 kayıt");

        slow.SetResult(Count(500));
        await place.SettleAsync();

        Says(await place.WindowAsync(), "Şu an silinecek: 600 kayıt");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("121")]
    [InlineData("")]
    [InlineData("1,5")]
    [InlineData("çok")]
    public async Task A_setting_out_of_range_has_no_preview_and_is_not_saved(string typed)
    {
        await using var place = new Place(Job(enabled: true));
        await place.EditAsync();
        await place.TypeAsync(typed);
        await place.SettleAsync();

        Assert.Equal([12], place.Desk.Previewed);
        Assert.DoesNotContain("Şu an silinecek", await place.WindowAsync(), StringComparison.Ordinal);

        await place.Screen.ClickAsync("Kaydet");
        Assert.Empty(place.Desk.Saved);
        Assert.Equal([12], place.Desk.Previewed);
        Says(await place.WindowAsync(), typed is "çok" or "1,5" ? "Sayı anlaşılmadı; tam sayı yazın" : Range);
    }

    [Fact]
    public async Task A_count_that_cannot_be_read_is_said_and_is_no_zero()
    {
        await using var place = new Place(Job()) { Desk = { Preview = (_, _) => Task.FromResult(ApiResult<JobPreview>.Failed([Lost])) } };
        await place.EditAsync();
        var html = await place.WindowAsync();
        Says(html, "Sayı okunamadı");
        Assert.DoesNotContain("Şu an silinecek", html, StringComparison.Ordinal);

        // Switching it on needs the count: without it nothing is asked and nothing saved.
        await place.SwitchAsync(true);
        await place.Screen.ClickAsync("Kaydet");

        Says(await place.WindowAsync(), "Silinecek kayıt sayısı okunamadı, ayarlar kaydedilmedi", Lost);
        Assert.Single(place.Windows);
        Assert.Empty(place.Desk.Saved);
        Assert.False(place.Screen.Button("Kaydet").Disabled);
    }

    /// <summary>The count in the question is read when it is asked, for the value that is then saved; the one beside the box may be old.</summary>
    [Theory]
    [InlineData(false, "12", "İşi açmayı onaylayın", 12)]
    [InlineData(true, "6", "Süreyi kısaltmayı onaylayın", 6)]
    public async Task Switching_on_or_shortening_asks_with_the_count(bool enabled, string typed, string title, int saved)
    {
        await using var place = new Place(Job(enabled, version: 7));
        await place.EditAsync();
        await place.SwitchAsync(true);
        await place.TypeAsync(typed);
        await place.SettleAsync();
        place.Desk.Preview = (_, setting) => Task.FromResult(Count(setting == saved ? 4321 : 1));

        // "Vazgeç" of the question keeps the window with what was typed.
        await place.AskAsync("Kaydet", 2);
        Says(await place.WindowAsync(), title, "Bugünkü verilere göre 4.321 kayıt silinecek. Sayı, iş çalışana kadar değişebilir. Silinen kayıtlar geri gelmez.");
        await place.AnswerAsync("Vazgeç");
        Assert.Empty(place.Desk.Saved);
        Assert.Single(place.Windows);

        await place.AskAsync("Kaydet", 2);
        await place.AnswerAsync("Onayla");
        await place.UntilAsync(() => place.Windows.Count == 0);

        var (key, request) = Assert.Single(place.Desk.Saved);
        Assert.Equal("lists", key);
        Assert.Equal((true, JobFrequency.Daily, (DayOfWeek?)null, (int?)null, new TimeOnly(3, 0), saved), (request.Enabled, request.Frequency, request.Weekday, request.DayOfMonth, request.Time!.Value, request.Setting!.Value));
        Assert.Equal([7], request.RowVersion!);
        Assert.Contains("Ayarlar kaydedildi.", place.Said);
    }

    /// <summary>The value typed is the value asked for, also when "Kaydet" comes before the preview had its turn.</summary>
    [Fact]
    public async Task The_question_does_not_take_the_count_of_the_value_before()
    {
        await using var place = new Place(Job(enabled: true));
        place.Desk.Preview = (_, setting) => Task.FromResult(Count(setting!.Value * 100));
        await place.EditAsync();
        await place.Screen.KeyAsync(Months, "3");

        await place.AskAsync("Kaydet", 2);

        Says(await place.WindowAsync(), "Bugünkü verilere göre 300 kayıt silinecek.");
        Assert.Equal([12, 3], place.Desk.Previewed);
    }

    [Theory]
    [InlineData(true, true, "24")]
    [InlineData(true, false, "6")]
    [InlineData(false, false, "6")]
    public async Task What_deletes_no_more_than_before_is_saved_without_a_question(bool was, bool enabled, string typed)
    {
        await using var place = new Place(Job(was));
        await place.EditAsync();
        await place.SwitchAsync(enabled);
        await place.TypeAsync(typed);

        await place.Screen.ClickAsync("Kaydet");
        await place.UntilAsync(() => place.Windows.Count == 0);

        Assert.Equal((enabled, int.Parse(typed, System.Globalization.CultureInfo.InvariantCulture)), Assert.Single(place.Desk.Saved) is var (_, r) ? (r.Enabled, r.Setting!.Value) : default);
    }

    [Theory]
    [InlineData(JobFrequency.Weekly, DayOfWeek.Friday, null)]
    [InlineData(JobFrequency.Monthly, null, 28)]
    [InlineData(JobFrequency.Daily, null, null)]
    public async Task Only_the_day_of_the_chosen_frequency_is_sent(JobFrequency frequency, DayOfWeek? weekday, int? day)
    {
        await using var place = new Place(Job(frequency: JobFrequency.Weekly, weekday: DayOfWeek.Monday));
        await place.EditAsync();

        // Both are chosen on the way; the last frequency decides.
        await place.ChooseAsync(JobFrequency.Weekly);
        await place.ChooseAsync(DayOfWeek.Friday);
        await place.ChooseAsync(JobFrequency.Monthly);
        await place.ChooseAsync(28);
        await place.ChooseAsync(frequency);
        await place.Screen.TypeAsync("Saat", "4:30");
        await place.Screen.ClickAsync("Kaydet");

        var request = Assert.Single(place.Desk.Saved).Request;
        Assert.Equal((frequency, weekday, day, new TimeOnly(4, 30)), (request.Frequency, request.Weekday, request.DayOfMonth, request.Time!.Value));
    }

    [Theory]
    [InlineData("")]
    [InlineData("25:00")]
    [InlineData("3")]
    [InlineData("03:00:30")]
    public async Task A_time_that_is_none_is_not_sent(string typed)
    {
        await using var place = new Place(Job());
        await place.EditAsync();
        await place.Screen.TypeAsync("Saat", typed);
        await place.Screen.ClickAsync("Kaydet");

        Assert.Empty(place.Desk.Saved);
        Says(await place.WindowAsync(), "Saati saat ve dakika olarak yazın");
    }

    [Fact]
    public async Task A_refused_save_is_said_in_its_window_and_a_second_press_sends_nothing()
    {
        await using var place = new Place(Job());
        var gate = new TaskCompletionSource<ApiResult<JobSummary>>();
        place.Desk.Save = gate.Task;
        await place.EditAsync();
        var button = place.Screen.Button("Kaydet");
        var presses = place.Screen.RunAsync(() => Task.WhenAll(button.OnClick.InvokeAsync(null), button.OnClick.InvokeAsync(null)));
        Assert.True(place.Screen.Button("Kaydet").Disabled);
        Assert.True(place.Screen.Button("Vazgeç").Disabled);

        gate.SetResult(ApiResult<JobSummary>.Failed([Changed]));
        await presses;

        Assert.Single(place.Desk.Saved);
        Says(await place.WindowAsync(), Changed);
        Assert.DoesNotContain(Changed, await place.HtmlAsync(), StringComparison.Ordinal);
        Assert.False(place.Screen.Button("Kaydet").Disabled);

        // Whoever goes back to the card finds the settings as they are now.
        place.Desk.Jobs = [Job(setting: 36, version: 2)];
        await place.Screen.ClickAsync("Vazgeç");
        await place.UntilAsync(() => place.Windows.Count == 0);
        await place.UntilAsync(() => place.HtmlAsync().GetAwaiter().GetResult().Contains(": 36 ay", StringComparison.Ordinal));
        Says(await place.HtmlAsync(), ": 36 ay");
    }

    /// <summary>The server may have saved: neither the window nor the card pretends to know.</summary>
    [Fact]
    public async Task A_save_without_an_answer_may_have_worked()
    {
        await using var place = new Place(Job()) { Desk = { Save = Task.FromResult(NoAnswer) } };
        await place.EditAsync();
        await place.Screen.ClickAsync("Kaydet");
        Says(await place.WindowAsync(), $"{Lost} Ayarlar kaydedilmiş olabilir; pencereyi kapatıp karta bakın.");

        // The card may be an old one now, so a reading that fails is said.
        place.Desk.ListFails = true;
        await place.Screen.ClickAsync("Vazgeç");
        await place.UntilAsync(() => place.HtmlAsync().GetAwaiter().GetResult().Contains(Lost, StringComparison.Ordinal));
        Says(await place.HtmlAsync(), Lists, "Yeniden dene");
    }

    [Fact]
    public async Task A_window_left_without_an_answer_does_not_say_that_nothing_was_saved()
    {
        await using var place = new Place(Job(enabled: true));
        await place.EditAsync();
        var save = new TaskCompletionSource<ApiResult<JobSummary>>();
        place.Desk.Save = save.Task;
        var press = place.Screen.ClickAsync("Kaydet");

        await place.Screen.LeaveAsync<MudDialogProvider>();
        save.SetResult(NoAnswer);
        await press;

        Assert.Equal([$"{Lists}: {Lost} Ayarlar kaydedilmiş olabilir; işin kartına bakın."], place.Said);
    }

    [Theory]
    [InlineData("setting")]
    [InlineData("time")]
    [InlineData("frequency")]
    public async Task The_message_in_the_window_goes_when_a_box_is_changed(string changed)
    {
        await using var place = new Place(Job()) { Desk = { Save = Task.FromResult(ApiResult<JobSummary>.Failed([Changed])) } };
        await place.EditAsync();
        await place.Screen.ClickAsync("Kaydet");
        Says(await place.WindowAsync(), Changed);

        await (changed switch
        {
            "setting" => place.TypeAsync("24"),
            "time" => place.Screen.TypeAsync("Saat", "04:30"),
            _ => place.ChooseAsync(JobFrequency.Weekly),
        });

        Assert.DoesNotContain(Changed, await place.WindowAsync(), StringComparison.Ordinal);
    }

    // ---- Şimdi çalıştır

    [Fact]
    public async Task Run_now_asks_with_the_saved_count_and_sends_the_row_version()
    {
        await using var place = new Place(Job(version: 5)) { Desk = { Preview = (_, setting) => Task.FromResult(Count(setting == 12 ? 1234 : 1)) } };
        await place.ShowAsync();

        await place.AskAsync(RunNow, 1);
        Says(await place.WindowAsync(), $"{Lists}: 1.234 kayıt kalıcı olarak silinecek. Devam edilsin mi?");
        await place.AnswerAsync("Vazgeç");
        Assert.Empty(place.Desk.Started);

        await place.AskAsync(RunNow, 1);

        // Somebody shortens the period while the question stands: what was asked is what is sent, so the server refuses it.
        place.Desk.Jobs = [Job(setting: 1, version: 6)];
        Says(await place.SignalAsync(), ": 1 ay");
        await place.AnswerAsync("Çalıştır");
        await place.UntilAsync(() => !place.Screen.Button(RunNow).Disabled);

        var (key, request) = Assert.Single(place.Desk.Started);
        Assert.Equal("lists", key);
        Assert.Equal([5], request.RowVersion!);
        Assert.Equal([12, 12], place.Desk.Previewed);
        Assert.Contains("İş başlatıldı.", place.Said);
    }

    [Fact]
    public async Task Run_now_says_when_there_is_nothing_to_delete()
    {
        await using var place = new Place(Job()) { Desk = { Preview = (_, _) => Task.FromResult(Count(0)) } };
        await place.ShowAsync();

        await place.AskAsync(RunNow, 1);

        Says(await place.WindowAsync(), "Şu an silinecek kayıt yok. Yine de çalıştırılsın mı?");
    }

    [Fact]
    public async Task Without_the_count_nothing_is_asked_and_nothing_runs()
    {
        await using var place = new Place(Job()) { Desk = { Preview = (_, _) => Task.FromResult(ApiResult<JobPreview>.Failed([Lost])) } };
        await place.ShowAsync();

        await place.Screen.ClickAsync(RunNow);

        Assert.Empty(place.Windows);
        Assert.Empty(place.Desk.Started);
        Says(await place.HtmlAsync(), "Silinecek kayıt sayısı okunamadı, iş başlatılmadı", Lost);
    }

    [Fact]
    public async Task A_refusal_shows_where_the_button_was()
    {
        await using var place = new Place(Other(), Job()) { Desk = { Start = Task.FromResult(ApiResult<JobRunItem>.Failed([Changed])) } };
        await place.ShowAsync();

        await place.AskAsync(RunNow, 1, first: false);
        place.Desk.Jobs = [Other(), Job(setting: 36)];
        await place.AnswerAsync("Çalıştır");
        await place.UntilAsync(() => !place.Screen.Button(RunNow, first: false).Disabled);

        // On the second card, which by now shows the settings of the other person.
        var html = await place.HtmlAsync();
        Assert.True(html.IndexOf(Lists, StringComparison.Ordinal) < html.IndexOf(Changed, StringComparison.Ordinal));
        Says(html, ": 36 ay");
        Assert.DoesNotContain("İş başlatıldı.", place.Said);
    }

    [Fact]
    public async Task A_refusal_goes_when_the_run_has_ended()
    {
        await using var place = new Place(Job()) { Desk = { Start = Task.FromResult(ApiResult<JobRunItem>.Failed([Running])) } };
        await RefusedAsync(place, Running, Job(last: Run(status: JobRunStatus.Running)));

        // Still going, and a reading that fails says nothing about it.
        Says(await place.SignalAsync(), Running);
        place.Desk.ListFails = true;
        Says(await place.SignalAsync(), Running);

        (place.Desk.ListFails, place.Desk.Jobs) = (false, [Job(last: Run())]);
        Assert.DoesNotContain(Running, await place.SignalAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refusal_goes_when_the_settings_are_saved()
    {
        await using var place = new Place(Job()) { Desk = { Start = Task.FromResult(ApiResult<JobRunItem>.Failed([Changed])) } };
        await RefusedAsync(place, Changed, Job(setting: 36));

        await place.AskAsync("Düzenle", 1);
        await place.AnswerAsync("Vazgeç");
        await place.SettleAsync();
        Says(await place.HtmlAsync(), Changed);

        await place.AskAsync("Düzenle", 1);
        await place.AnswerAsync("Kaydet");
        await place.UntilAsync(() => place.Said.Contains("Ayarlar kaydedildi."));
        await place.SettleAsync();
        Assert.DoesNotContain(Changed, await place.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>A start by hand that is refused; <paramref name="after"/> is the card as the reading behind it brings it.</summary>
    private static async Task RefusedAsync(Place place, string refusal, JobSummary after)
    {
        await place.ShowAsync();
        await place.AskAsync(RunNow, 1);
        place.Desk.Jobs = [after];
        await place.AnswerAsync("Çalıştır");
        await place.UntilAsync(() => place.HtmlAsync().GetAwaiter().GetResult().Contains(refusal, StringComparison.Ordinal));
        await place.SettleAsync();
    }

    /// <summary>Esc closes a question like "Vazgeç".</summary>
    [Fact]
    public async Task Esc_closes_both_questions()
    {
        await using var place = new Place(Job());
        await place.ShowAsync();
        await place.AskAsync(RunNow, 1);
        Assert.True(Assert.Single(place.Windows).Options.CloseOnEscapeKey);
        await place.AnswerAsync("Vazgeç");

        await place.AskAsync("Düzenle", 1);
        await place.SwitchAsync(true);
        await place.AskAsync("Kaydet", 2);
        Assert.Single(place.Windows, window => window.Options.CloseOnEscapeKey == true);
    }

    [Fact]
    public async Task A_start_without_an_answer_may_have_worked()
    {
        await using var place = new Place(Job()) { Desk = { Start = Task.FromResult(ApiResult<JobRunItem>.Failed(new ApiResult { Errors = [Lost], NoAnswer = true })) } };
        await place.ShowAsync();
        await place.AskAsync(RunNow, 1);
        await place.AnswerAsync("Çalıştır");
        await place.UntilAsync(() => !place.Screen.Button(RunNow).Disabled);

        Says(await place.HtmlAsync(), Lost, "İş başlamış olabilir; geçmişine bakın.");
    }

    [Fact]
    public async Task Two_presses_ask_and_start_once()
    {
        await using var place = new Place(Job());
        var count = new TaskCompletionSource<ApiResult<JobPreview>>();
        var start = new TaskCompletionSource<ApiResult<JobRunItem>>();
        (place.Desk.Preview, place.Desk.Start) = ((_, _) => count.Task, start.Task);
        await place.ShowAsync();

        var run = place.Screen.Button(RunNow);
        _ = place.Screen.RunAsync(() => Task.WhenAll(run.OnClick.InvokeAsync(null), run.OnClick.InvokeAsync(null)));
        Assert.True(place.Screen.Button(RunNow).Disabled);
        count.SetResult(Count(3));
        await place.UntilAsync(() => place.Windows.Count == 1);
        Assert.Single(place.Desk.Previewed);

        var sure = place.Screen.Button("Çalıştır");
        await place.Screen.RunAsync(() => Task.WhenAll(sure.OnClick.InvokeAsync(null), sure.OnClick.InvokeAsync(null)));
        await place.UntilAsync(() => place.Desk.Started.Count > 0);
        await place.SettleAsync();
        Assert.True(place.Screen.Button(RunNow).Disabled);
        start.SetResult(ApiResult<JobRunItem>.Success(Run(status: JobRunStatus.Running)));
        await place.UntilAsync(() => !place.Screen.Button(RunNow).Disabled);

        Assert.Single(place.Desk.Started);
    }

    /// <summary>The count comes when the person is on another page: no question of a page that is gone.</summary>
    [Fact]
    public async Task A_page_that_was_left_asks_nothing()
    {
        await using var place = new Place(Job());
        var count = new TaskCompletionSource<ApiResult<JobPreview>>();
        place.Desk.Preview = (_, _) => count.Task;
        await place.ShowAsync();
        var press = place.Screen.ClickAsync(RunNow);

        await place.Screen.LeaveAsync<JobsPage>();
        count.SetResult(Count(3));
        await press;

        Assert.Empty(place.Windows);
        Assert.Empty(place.Desk.Started);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_window_that_was_left_asks_nothing_and_says_what_was_not_saved(bool counting)
    {
        await using var place = new Place(Job(enabled: true));
        await place.EditAsync();
        await place.TypeAsync(counting ? "6" : "24");
        var count = new TaskCompletionSource<ApiResult<JobPreview>>();
        var save = new TaskCompletionSource<ApiResult<JobSummary>>();
        (place.Desk.Preview, place.Desk.Save) = ((_, _) => count.Task, save.Task);
        var press = place.Screen.ClickAsync("Kaydet");

        await place.Screen.LeaveAsync<MudDialogProvider>();
        count.SetResult(Count(3));
        save.SetResult(ApiResult<JobSummary>.Failed([Changed]));
        await press;

        Assert.Equal(counting ? 0 : 1, place.Desk.Saved.Count);
        Assert.Equal(counting ? [] : [$"{Lists}: ayarlar kaydedilmedi. {Changed}"], place.Said);
    }

    // ---- Geçmiş

    /// <summary>A run that died gets its end from the repair, perhaps days later: how long it took is not known.</summary>
    [Fact]
    public void An_interrupted_run_has_no_duration()
    {
        Assert.Equal("—", JobTexts.Duration(Run(status: JobRunStatus.Interrupted)));
        Assert.Equal("1 dk 15 sn", JobTexts.Duration(Run(status: JobRunStatus.Failed)));
    }

    [Fact]
    public async Task The_history_names_who_when_and_how_it_ended()
    {
        await using var place = new Place(Job()) { Desk = { Runs = [
            Run(4, JobRunStatus.Running, by: "Ayşe Yılmaz"), Run(3, late: true), Run(2, JobRunStatus.Interrupted, 40, "Sunucu kapanırken yarıda kaldı."), Run(1, JobRunStatus.Failed, 0, "İş tamamlanamadı.")] } };
        await place.ShowAsync();
        await place.Screen.ClickAsync("Geçmiş");

        var html = await place.HtmlAsync();
        Says(html, "Başlangıç", "Tür", "Kim", "Süre", "Silinen", "Süre ayarı", "Sonuç", "Elle", "Ayşe Yılmaz", "Planlı", "1.250", "1 dk 15 sn", "12 ay", "Geç çalıştı: planlanan 01.01.2027 03:00",
            "Yarıda kaldı", "Sunucu kapanırken yarıda kaldı.", "Hata", "İş tamamlanamadı.", "aria-expanded=\"true\"", "data-label=\"Başlangıç\"");
        Assert.DoesNotContain("Daha fazla göster", html, StringComparison.Ordinal);

        await place.Screen.ClickAsync("Geçmiş");
        Assert.Empty(place.Screen.Parts<JobHistory>());
    }

    [Fact]
    public async Task The_history_goes_on_page_by_page_and_says_when_it_changed()
    {
        await using var place = new Place(Job()) { Desk = { Runs = [.. Enumerable.Range(1, 25).Reverse().Select(id => Run(id, by: $"Kişi {id}."))] } };
        await place.ShowAsync();
        await place.Screen.ClickAsync("Geçmiş");
        Assert.DoesNotContain("Kişi 5.", await place.HtmlAsync(), StringComparison.Ordinal);

        // On the first page a signal reads it again.
        place.Desk.Runs = [Run(26, by: "Kişi 26."), .. place.Desk.Runs];
        Says(await place.SignalAsync(), "Kişi 26.");

        await place.Screen.ClickAsync("Daha fazla göster");
        Says(await place.HtmlAsync(), "Kişi 26.", "Kişi 1.");
        Assert.Equal(["lists  20", "lists  20", "lists 7 20"], place.Desk.HistoryCalls);

        // Past it the rows stay where they are.
        place.Desk.Runs = [Run(27, by: "Kişi 27."), .. place.Desk.Runs];
        var html = await place.SignalAsync();
        Says(html, LiveTexts.ListChanged, "Kişi 1.");
        Assert.DoesNotContain("Kişi 27.", html, StringComparison.Ordinal);
        await place.Screen.ClickAsync(LiveTexts.Refresh);
        Says(await place.HtmlAsync(), "Kişi 27.");
    }

    [Fact]
    public async Task An_empty_history_and_one_that_cannot_be_read_are_not_the_same()
    {
        await using var place = new Place(Job()) { Desk = { HistoryFails = true } };
        await place.ShowAsync();
        await place.Screen.ClickAsync("Geçmiş");
        var html = await place.HtmlAsync();
        Says(html, "Geçmiş okunamadı", Lost);
        Assert.DoesNotContain("Henüz çalışmadı.", html, StringComparison.Ordinal);

        place.Desk.HistoryFails = false;
        await place.Screen.ClickAsync("Yeniden dene");
        Says(await place.HtmlAsync(), "Henüz çalışmadı.");
    }

    private static ApiResult<JobSummary> NoAnswer => ApiResult<JobSummary>.Failed(new ApiResult { Errors = [Lost], NoAnswer = true });

    private static ApiResult<JobPreview> Count(int count) => ApiResult<JobPreview>.Success(new(count, null));

    private static void Says(string html, params string[] texts) => Assert.All(texts, text => Assert.Contains(text, html, StringComparison.Ordinal));

    /// <summary>The server's side of the jobs, as the test wants it.</summary>
    private sealed class Desk : IJobsClient
    {
        public IReadOnlyList<JobSummary> Jobs { get; set; } = [];

        public bool ListFails { get; set; }

        /// <summary>What the next readings of the list are answered with instead.</summary>
        public Queue<Task<ApiResult<IReadOnlyList<JobSummary>>>> ListAnswers { get; } = [];

        public Func<string, int?, Task<ApiResult<JobPreview>>> Preview { get; set; } = (_, _) => Task.FromResult(Count(10));

        public Task<ApiResult<JobSummary>>? Save { get; set; }

        public Task<ApiResult<JobRunItem>> Start { get; set; } = Task.FromResult(ApiResult<JobRunItem>.Success(Run(status: JobRunStatus.Running)));

        public IReadOnlyList<JobRunItem> Runs { get; set; } = [];

        public bool HistoryFails { get; set; }

        public List<int?> Previewed { get; } = [];

        public List<(string Key, SaveJobRequest Request)> Saved { get; } = [];

        public List<(string Key, RunJobRequest Request)> Started { get; } = [];

        public List<string> HistoryCalls { get; } = [];

        public Task<ApiResult<IReadOnlyList<JobSummary>>> GetJobsAsync() => ListAnswers.TryDequeue(out var answer) ? answer
            : Task.FromResult(ListFails ? ApiResult<IReadOnlyList<JobSummary>>.Failed([Lost]) : ApiResult<IReadOnlyList<JobSummary>>.Success(Jobs));

        public Task<ApiResult<JobSummary>> SaveAsync(string key, SaveJobRequest request)
        {
            Saved.Add((key, request));
            return Save ?? Task.FromResult(ApiResult<JobSummary>.Success(Jobs[0]));
        }

        public Task<ApiResult<JobPreview>> GetPreviewAsync(string key, int? setting)
        {
            Previewed.Add(setting);
            return Preview(key, setting);
        }

        public Task<ApiResult<JobRunItem>> RunAsync(string key, RunJobRequest request)
        {
            Started.Add((key, request));
            return Start;
        }

        public Task<ApiResult<JobRunPage>> GetRunsAsync(string key, long? before, int take)
        {
            HistoryCalls.Add($"{key} {before} {take}");
            var rows = Runs.Where(r => before is null || r.Id < before).ToList();
            return Task.FromResult(HistoryFails ? ApiResult<JobRunPage>.Failed([Lost])
                : ApiResult<JobRunPage>.Success(new([.. rows.Take(take)], rows.Count > take ? rows[take - 1].Id : null)));
        }
    }

    /// <summary>The page of who manages the jobs, with the place its windows are drawn in.</summary>
    private sealed class Place : IAsyncDisposable
    {
        private readonly FakeLiveTransport transport = new();
        private HtmlRootComponent windows;
        private HtmlRootComponent page;

        public Place(params JobSummary[] jobs)
        {
            Desk.Jobs = jobs;
            Screen = ComponentRenderer.CreateFor([JobsPermissions.Manage], services =>
            {
                services.AddSingleton<IJobsClient>(Desk);
                services.AddSingleton<ILiveTransport>(transport);
                services.AddSingleton<TimeProvider>(Clock);
            });
        }

        public Desk Desk { get; } = new();

        public ManualTimeProvider Clock { get; } = new();

        public ComponentRenderer Screen { get; }

        public IReadOnlyList<IMudDialogInstance> Windows => Screen.Parts<MudDialogContainer>();

        public IReadOnlyList<string> Said => [.. Screen.Service<ISnackbar>().ShownSnackbars.Select(s => s.Message!)];

        public async Task<string> ShowAsync()
        {
            await (await BeginAsync()).QuiescenceTask;
            return await HtmlAsync();
        }

        public async Task<HtmlRootComponent> BeginAsync()
        {
            windows = await Screen.ShowAsync<MudDialogProvider>([]);
            return page = await Screen.BeginAsync<JobsPage>();
        }

        public Task<string> HtmlAsync() => Screen.HtmlAsync(page);

        public Task<string> WindowAsync() => Screen.HtmlAsync(windows);

        public async Task<string> SignalAsync()
        {
            transport.Send(LiveSignal.Everything(LiveTopic.Jobs));
            Clock.Advance(TimeSpan.FromSeconds(1));
            await Screen.RunAsync(() => Task.CompletedTask);
            return await HtmlAsync();
        }

        /// <summary>"Düzenle" of the first card; the button is done only when its window closes, so it is not waited for.</summary>
        public async Task EditAsync()
        {
            await ShowAsync();
            await AskAsync("Düzenle", 1);
        }

        /// <summary>Presses a button that opens a window and waits for that.</summary>
        public async Task AskAsync(string button, int open, bool first = true)
        {
            _ = Screen.ClickAsync(button, first);
            await UntilAsync(() => Windows.Count == open);
        }

        /// <summary>Answers the question that stands on top.</summary>
        public async Task AnswerAsync(string button)
        {
            var open = Windows.Count;
            await Screen.ClickAsync(button, first: false);
            await UntilAsync(() => Windows.Count < open);
        }

        /// <summary>Types a setting and waits as long as the preview does.</summary>
        public async Task TypeAsync(string setting)
        {
            await Screen.TypeAsync(Months, setting);
            Clock.Advance(TimeSpan.FromMilliseconds(400));
            await SettleAsync();
        }

        public Task SwitchAsync(bool on) => Screen.RunAsync(() => Screen.Parts<MudSwitch<bool>>().Single().ValueChanged.InvokeAsync(on));

        public Task ChooseAsync<T>(T value) where T : struct => Screen.Parts<MudSelect<T>>().SingleOrDefault() is { } box
            ? Screen.RunAsync(() => box.ValueChanged.InvokeAsync(value))
            : throw new InvalidOperationException($"Nothing offers {typeof(T).Name}.");

        /// <summary>What was set off is drawn: the renderer's thread took its turns.</summary>
        public async Task SettleAsync()
        {
            for (var i = 0; i < 20; i++)
            {
                await Screen.RunAsync(async () => await Task.Yield());
            }
        }

        public Task UntilSaidAsync(string text) => UntilAsync(() => WindowAsync().GetAwaiter().GetResult().Contains(text, StringComparison.Ordinal));

        /// <summary>Waits for what the page does on its own, on a busy computer too; the test fails when it does not come.</summary>
        public async Task UntilAsync(Func<bool> seen)
        {
            for (var i = 0; !seen(); i++)
            {
                Assert.True(i < 500, "What the test waits for did not come.");
                await Task.Delay(20, TestContext.Current.CancellationToken);
            }
        }

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
