using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Desktop.Core;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Desktop.Core.Tabs;
using Otomasyon.Desktop.Files;
using Otomasyon.Desktop.Shell;
using Otomasyon.Web.Ui.Excel;

namespace Otomasyon.Desktop.Tests.Files;

/// <summary>What the person gets when a page hands them a file: to keep it where they choose, or to read it in a tab. No window of Windows is opened.</summary>
public sealed class FileHandoverTests
{
    private static readonly byte[] Content = [1, 2, 3];
    private static readonly byte[] Pdf = [.. "%PDF-1.7"u8];

    [Fact]
    public Task A_file_is_saved_where_the_person_wants_it_and_the_status_line_leads_there() => ProgramStage.RunAsync(async stage =>
    {
        var ayse = await stage.SignInAsync("ayse");
        var said = Said(ayse);
        stage.Place = request => stage.Folder.Of("benim adım " + request.FileName);

        await Files(ayse).DownloadAsync("Stok: 2027/01.xlsx", Content, ExcelFile.ContentType);

        var asked = Assert.Single(stage.PlacesAsked);
        Assert.Equal(("Stok_ 2027_01.xlsx", new FileKind("Excel dosyası", ".xlsx")), (asked.FileName, asked.Kind));
        Assert.Equal(Content, File.ReadAllBytes(stage.Folder.Of("benim adım Stok_ 2027_01.xlsx")));
        var (text, warning, way) = Assert.Single(said);
        Assert.Equal(("Kaydedildi: benim adım Stok_ 2027_01.xlsx", false, "Klasörü aç"), (text, warning, way?.Words));
        Assert.Empty(stage.Asked);

        // The slash belongs to it: without one Windows would rather start a program of that name.
        way!.Go();
        Assert.Equal(stage.Folder.Path + @"\", Assert.Single(stage.OpenedOutside));
    });

    /// <summary>The message about it stands there for hours, with its button.</summary>
    [Fact]
    public Task The_bytes_of_a_saved_file_are_not_kept() => ProgramStage.RunAsync(async stage =>
    {
        var ayse = await stage.SignInAsync("ayse");
        var seen = new Seen(stage.MakeView(ayse));
        stage.Place = request => stage.Folder.Of(request.FileName);

        var bytes = await SaveAsync(ayse);
        // The stage keeps what the window was opened with, which the program does not.
        stage.PlacesAsked.Clear();
        for (var turn = 0; turn < 20 && bytes.IsAlive; turn++)
        {
            await Task.Delay(10);
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.Contains("Kaydedildi: liste.xlsx", seen.Texts);
        Assert.False(bytes.IsAlive, "The bytes of the file are still held.");
    });

    [Fact]
    public Task Cancelled_it_does_nothing_and_says_nothing() => ProgramStage.RunAsync(async stage =>
    {
        var ayse = await stage.SignInAsync("ayse");
        var said = Said(ayse);
        var before = stage.Folder.Files();

        await Files(ayse).DownloadAsync("liste.xlsx", Content, ExcelFile.ContentType);

        Assert.Single(stage.PlacesAsked);
        Assert.Empty(said);
        Assert.Equal(before, stage.Folder.Files());
    });

    /// <summary>The program asks that itself: the question of Windows could not be closed when the workspace is locked.</summary>
    [Fact]
    public Task A_file_that_is_there_is_only_replaced_when_the_person_wants_that() => ProgramStage.RunAsync(async stage =>
    {
        var ayse = await stage.SignInAsync("ayse");
        var said = Said(ayse);
        var (old, other) = (stage.Folder.Of("liste.xlsx"), stage.Folder.Of("liste 2.xlsx"));
        File.WriteAllText(old, "eski");

        // "Vazgeç" leads back to the window, with the name the person had there; now they choose another.
        stage.Reply = "Vazgeç";
        stage.Place = _ => stage.PlacesAsked.Count == 1 ? old : other;
        await Files(ayse).DownloadAsync("server.xlsx", Content, ExcelFile.ContentType);
        Assert.Equal(["server.xlsx", "liste.xlsx"], stage.PlacesAsked.Select(request => request.FileName));
        Assert.Equal(["Dosyanın üzerine yazılsın mı?", "Seçtiğiniz klasörde bu adda bir dosya var. Üzerine yazarsanız eskisi kaybolur.", "liste.xlsx", "Vazgeç", "Üzerine yaz"],
            Assert.Single(stage.Asked));
        Assert.Equal("eski", File.ReadAllText(old));
        Assert.Equal(Content, File.ReadAllBytes(other));

        stage.Reply = "Üzerine yaz";
        stage.Place = _ => old;
        await Files(ayse).DownloadAsync("server.xlsx", Content, ExcelFile.ContentType);
        Assert.Equal(Content, File.ReadAllBytes(old));
        Assert.Equal(["Kaydedildi: liste 2.xlsx", "Kaydedildi: liste.xlsx"], said.Select(each => each.Text));
    });

    [Fact]
    public Task What_Windows_refuses_is_said_as_a_warning_and_to_nobody_else() => ProgramStage.RunAsync(async stage =>
    {
        var (ayse, mehmet) = (await stage.SignInAsync("ayse"), await stage.SignInAsync("mehmet"));
        var (hers, his) = (Said(ayse), Said(mehmet));
        stage.Place = _ => stage.Folder.Of("yok", "liste.xlsx");

        await Files(mehmet).DownloadAsync("liste.xlsx", Content, ExcelFile.ContentType);

        var (text, warning, way) = Assert.Single(his);
        Assert.StartsWith("Kaydedilemedi: liste.xlsx. ", text, StringComparison.Ordinal);
        Assert.True(warning);
        Assert.Null(way);
        Assert.Empty(hers);
    });

    /// <summary>A web view does not bear a window that waits inside an event of its own, and two of them over each other nobody understands.</summary>
    [Fact]
    public Task It_is_asked_when_the_event_is_over_and_one_file_after_the_other() => ProgramStage.RunAsync(async stage =>
    {
        var ayse = await stage.SignInAsync("ayse");
        var open = 0;
        Task? second = null;
        stage.Place = request =>
        {
            Assert.Equal(1, ++open);
            if (request.FileName == "bir.xlsx")
            {
                second = Files(ayse).DownloadAsync("iki.xlsx", Content, ExcelFile.ContentType);
                // While the window stands the program goes on.
                Look.LookThread.DoEvents();
            }

            open--;
            return request.FileName == "bir.xlsx" ? throw new InvalidOperationException("The window broke.") : null;
        };

        var first = Files(ayse).DownloadAsync("bir.xlsx", Content, ExcelFile.ContentType);
        Assert.Empty(stage.PlacesAsked);
        await Assert.ThrowsAsync<InvalidOperationException>(() => first);
        // One that failed does not keep the next from its turn.
        await second!;
        Assert.Equal(["bir.xlsx", "iki.xlsx"], stage.PlacesAsked.Select(request => request.FileName));
    });

    [Fact]
    public Task Nobody_is_asked_for_the_file_of_a_person_who_is_not_at_work_any_more() => ProgramStage.RunAsync(async stage =>
    {
        var ayse = await stage.SignInAsync("ayse");
        var said = Said(ayse);
        stage.Workspaces.SwitchUser();

        await Files(ayse).DownloadAsync("liste.xlsx", Content, ExcelFile.ContentType);

        Assert.Empty(stage.PlacesAsked);
        Assert.Equal(("Kaydedilmedi: liste.xlsx. Yer seçilmeden çalışma alanı kilitlendi; dosyayı yeniden indirin.", true, null), Assert.Single(said));
    });

    /// <summary>The window closes by itself then (<see cref="SaveRequest.IsWanted"/>); even a path that came at the last moment is not used.</summary>
    [Fact]
    public Task Locked_while_the_window_stands_nothing_is_saved() => ProgramStage.RunAsync(async stage =>
    {
        var ayse = await stage.SignInAsync("ayse");
        var said = Said(ayse);
        List<bool> wanted = [];
        stage.Place = request =>
        {
            wanted.Add(request.IsWanted());
            stage.Workspaces.SwitchUser();
            wanted.Add(request.IsWanted());
            return stage.Folder.Of("liste.xlsx");
        };

        await Files(ayse).DownloadAsync("liste.xlsx", Content, ExcelFile.ContentType);

        Assert.Equal([true, false], wanted);
        Assert.False(File.Exists(stage.Folder.Of("liste.xlsx")));
        Assert.True(Assert.Single(said).Warning);
    });

    [Fact]
    public Task Locked_while_the_question_stands_the_old_file_stays() => ProgramStage.RunAsync(async stage =>
    {
        var ayse = await stage.SignInAsync("ayse");
        File.WriteAllText(stage.Folder.Of("liste.xlsx"), "eski");
        stage.Place = _ => stage.Folder.Of("liste.xlsx");
        // The main window closes the question then, which is a no.
        stage.InOver = _ => stage.Workspaces.SwitchUser();

        await Files(ayse).DownloadAsync("liste.xlsx", Content, ExcelFile.ContentType);

        Assert.Single(stage.PlacesAsked);
        Assert.Equal("eski", File.ReadAllText(stage.Folder.Of("liste.xlsx")));
    });

    [Fact]
    public Task A_pdf_is_read_in_a_tab_of_the_same_workspace() => ProgramStage.RunAsync(async stage =>
    {
        var (ayse, mehmet) = (await stage.SignInAsync("ayse"), await stage.SignInAsync("mehmet"));
        var said = Said(mehmet);
        var file = new ExcelFile("TK-000002-R1.pdf", Pdf);

        await Files(mehmet).OpenAsync("application/pdf", () => Task.FromResult<ExcelFile?>(file));

        Assert.Same(file, mehmet.Tabs.Active.Document);
        Assert.Empty(said);
        Assert.Single(ayse.Tabs.All);
        Assert.Empty(stage.PlacesAsked);
    });

    /// <summary>The server takes its time, and somebody types in an order by then.</summary>
    [Fact]
    public Task A_pdf_that_comes_late_stays_behind_the_tab_the_person_has_gone_to() => ProgramStage.RunAsync(async stage =>
    {
        var ayse = await stage.SignInAsync("ayse", tabs: 2);
        var said = Said(ayse);
        var file = new TaskCompletionSource<ExcelFile?>();

        var opening = Files(ayse).OpenAsync("application/pdf", () => file.Task);
        ayse.Tabs.Activate(ayse.Tabs.Home);
        file.SetResult(new("teklif.pdf", Pdf));
        await opening;

        Assert.Same(ayse.Tabs.Home, ayse.Tabs.Active);
        Assert.Equal("teklif.pdf", ayse.Tabs.All[^1].Title);
        Assert.Equal(("PDF arkadaki bir sekmede açıldı: teklif.pdf", false, null), Assert.Single(said));
    });

    [Fact]
    public Task A_file_that_did_not_come_opens_nothing() => ProgramStage.RunAsync(async stage =>
    {
        var ayse = await stage.SignInAsync("ayse");

        await Files(ayse).OpenAsync("application/pdf", () => Task.FromResult<ExcelFile?>(null));

        Assert.Single(ayse.Tabs.All);
        Assert.Empty(stage.PlacesAsked);
    });

    /// <summary>What takes a file from the server takes any answer that is a success.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("%PD")]
    [InlineData("<html></html>")]
    public Task What_is_no_pdf_opens_nothing_and_says_so(string answer) => ProgramStage.RunAsync(async stage =>
    {
        var ayse = await stage.SignInAsync("ayse");
        var said = Said(ayse);

        await Files(ayse).OpenAsync("application/pdf", () => Task.FromResult<ExcelFile?>(new("teklif.pdf", System.Text.Encoding.UTF8.GetBytes(answer))));

        Assert.Single(ayse.Tabs.All);
        Assert.Empty(stage.PlacesAsked);
        Assert.Equal(("Açılamadı: teklif.pdf. Sunucudan gelen dosya PDF değil; yeniden deneyin.", true, null), Assert.Single(said));
    });

    [Fact]
    public Task Without_room_for_a_tab_it_says_so_and_offers_to_save() => ProgramStage.RunAsync(async stage =>
    {
        var ayse = await stage.SignInAsync("ayse", WorkspaceTabs.Most);
        var seen = new Seen(stage.MakeView(ayse));
        stage.Place = request =>
        {
            Assert.Contains(DesktopTexts.TooManyTabs, seen.Texts);
            return stage.Folder.Of(request.FileName);
        };

        await Files(ayse).OpenAsync("application/pdf", () => Task.FromResult<ExcelFile?>(new("teklif.pdf", Pdf)));

        Assert.Equal(WorkspaceTabs.Most, ayse.Tabs.All.Count);
        Assert.Equal(Pdf, File.ReadAllBytes(stage.Folder.Of("teklif.pdf")));
        Assert.Contains("Kaydedildi: teklif.pdf", seen.Texts);
    });

    [Fact]
    public Task What_the_viewer_cannot_show_is_saved() => ProgramStage.RunAsync(async stage =>
    {
        var ayse = await stage.SignInAsync("ayse");

        await Files(ayse).OpenAsync(ExcelFile.ContentType, () => Task.FromResult<ExcelFile?>(new("liste.xlsx", Content)));

        Assert.Single(ayse.Tabs.All);
        Assert.Equal("liste.xlsx", Assert.Single(stage.PlacesAsked).FileName);
    });

    /// <summary>The server took its time, and its answer comes when the workspace is closed: nothing is left of the file.</summary>
    [Fact]
    public Task A_file_for_a_closed_workspace_goes_nowhere() => ProgramStage.RunAsync(async stage =>
    {
        var ayse = await stage.SignInAsync("ayse");
        var files = Files(ayse);
        await stage.Workspaces.CloseAllAsync();

        await files.OpenAsync("application/pdf", () => Task.FromResult<ExcelFile?>(new("teklif.pdf", Pdf)));

        Assert.Empty(ayse.Tabs.All);
        Assert.Empty(stage.PlacesAsked);
    });

    /// <summary>In a method of its own, so that no variable of the test holds the bytes.</summary>
    private static async Task<WeakReference> SaveAsync(Workspace workspace)
    {
        var content = new byte[1_000_000];
        await Files(workspace).DownloadAsync("liste.xlsx", content, ExcelFile.ContentType);
        return new(content);
    }

    private static IFileDownloader Files(Workspace workspace) => workspace.TabServices.GetRequiredService<IFileDownloader>();

    private static List<(string Text, bool Warning, StatusWay? Way)> Said(Workspace workspace)
    {
        List<(string, bool, StatusWay?)> said = [];
        workspace.TabServices.GetRequiredService<StatusLine>().Said += (text, warning, way) => said.Add((text, warning, way));
        return said;
    }
}
