using System.Windows.Controls;
using Otomasyon.Desktop.Look;

namespace Otomasyon.Desktop.Shell;

/// <summary>"Yeni sürüm hazır", between the strip and the pages: it takes room from them and never lies over one.</summary>
internal sealed partial class UpdateLine : UserControl
{
    public UpdateLine()
    {
        InitializeComponent();
        Restart.Click += (_, _) => RestartRequested?.Invoke();
        Later.Click += (_, _) => LaterRequested?.Invoke();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                Words.SayAloud();
            }
        };
    }

    public event Action? RestartRequested;

    public event Action? LaterRequested;
}
