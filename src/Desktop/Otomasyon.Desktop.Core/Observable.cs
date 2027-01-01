using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Otomasyon.Desktop.Core;

/// <summary>What the window shows of the core: it is told of every change, on the UI thread.</summary>
public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private protected void Set<T>(ref T field, T value, [CallerMemberName] string? property = null)
    {
        if (!EqualityComparer<T>.Default.Equals(field, value))
        {
            field = value;
            Changed(property);
        }
    }

    private protected void Changed([CallerMemberName] string? property = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}
