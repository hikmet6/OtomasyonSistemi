using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Core.Tabs;
using Otomasyon.Desktop.Files;
using Otomasyon.Web.Ui.Excel;

namespace Otomasyon.Desktop.Tabs;

/// <summary>The inside of a tab that shows a file: a thin bar of ours, and below it the browser's own viewer.</summary>
internal sealed partial class DocumentView : Decorator, ITabView
{
    private readonly WebEnvironment environment;
    private readonly WorkspaceTab tab;
    private readonly IFileDownloader files;
    private readonly IOutsidePrograms outside;
    private readonly ILogger log;
    private DocumentHost? host;
    private bool begun;
    private bool saving;
    private bool closed;

    /// <param name="tab">One with a file. Its bytes are not kept here.</param>
    public DocumentView(WebEnvironment environment, IServiceProvider services, WorkspaceTab tab)
    {
        this.environment = environment;
        this.tab = tab;
        files = services.GetRequiredService<IFileDownloader>();
        outside = services.GetRequiredService<IOutsidePrograms>();
        log = services.GetRequiredService<ILogger<DocumentView>>();
        InitializeComponent();
        IsVisibleChanged += (_, _) => Follow();
    }

    public event Action? ProblemChanged;

    public event Action? StartingChanged;

    /// <summary>Never: the tab is called as the file is.</summary>
    event Action<string>? ITabView.TitleChanged
    {
        add { }
        remove { }
    }

    /// <summary>Never: no link of a file leads to a screen.</summary>
    event Action<TabLink>? ITabView.OpenRequested
    {
        add { }
        remove { }
    }

    public FrameworkElement Element => this;

    public TabProblem? Problem { get; private set; }

    /// <summary>Not before it is seen for the first time.</summary>
    public bool IsStarting { get; private set; }

    public void TakeFocus() => host?.View.Focus();

    public void StandOver() => host?.View.StandOver();

    public Task SeenAsync() => host?.View.SeenAsync() ?? Task.CompletedTask;

    protected override AutomationPeer OnCreateAutomationPeer() => new PagePeer(this);

    public async Task ReloadAsync()
    {
        // Never seen yet, it is loaded when it is.
        if (closed || !begun)
        {
            return;
        }

        tab.StartsAnew();
        Print.IsEnabled = false;
        Starts(true);
        // Told anew when it is wrong again: nothing attaches itself here that would mend the tab.
        Become(null);
        End();
        await StartAsync();
    }

    public Task CloseAsync()
    {
        closed = true;
        End();
        return Task.CompletedTask;
    }

    private Task StartAsync()
    {
        host = new DocumentHost(environment, tab.Document!, outside, Stand, () => _ = ReloadAsync(), log);
        host.View.Show(IsVisible);
        Page.Child = host.View;
        return host.StartAsync();
    }

    private void End()
    {
        // Out of the window first: WPF holds on to a control that is disposed in it.
        Page.Child = null;
        host?.Close();
        host = null;
    }

    /// <summary>What was opened behind is loaded when it is seen: nobody may ever look at it.</summary>
    private void Follow()
    {
        if (IsVisible && !begun && !closed)
        {
            begun = true;
            Starts(true);
            _ = StartAsync();
        }

        host?.View.Show(IsVisible);
        PagePeer.Follow(this);
    }

    private void Stand(TabProblem? problem)
    {
        Print.IsEnabled = problem is null;
        Become(problem);
        Starts(false);
    }

    private void Become(TabProblem? problem)
    {
        if (Problem != problem)
        {
            Problem = problem;
            ProblemChanged?.Invoke();
        }
    }

    private void Starts(bool starting)
    {
        if (IsStarting != starting)
        {
            IsStarting = starting;
            StartingChanged?.Invoke();
        }
    }

    private void OnPrint(object sender, RoutedEventArgs e) => host?.Print();

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        if (saving || tab.Document is not { } document)
        {
            return;
        }

        saving = true;
        try
        {
            await files.DownloadAsync(document.FileName, document.Content, FileKind.PdfType);
        }
        finally
        {
            saving = false;
        }
    }
}
