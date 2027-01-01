using System.Windows.Controls;
using Otomasyon.Desktop.Look;

namespace Otomasyon.Desktop.Shell;

/// <summary>A slim line over a page that stays where it is: what is the matter with it, and the one thing to do about it.</summary>
internal sealed partial class PageLine : UserControl
{
    public PageLine()
    {
        InitializeComponent();
        Button.Click += (_, _) => Pressed?.Invoke();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                Words.SayAloud();
            }
        };
    }

    public event Action? Pressed;

    public string Text
    {
        get => Words.Text;
        set => Words.Text = value;
    }

    /// <summary>What the button says.</summary>
    public string Way
    {
        get => (string)Button.Content;
        set => Button.Content = value;
    }
}
