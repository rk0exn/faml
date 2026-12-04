using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace TaskManager.Core.Mvvm;

/// <summary>Minimal INotifyPropertyChanged base; event args are cached per property name.</summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    private static readonly Dictionary<string, PropertyChangedEventArgs> Args = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }

    protected void OnPropertyChanged([CallerMemberName] string name = "")
    {
        var handler = PropertyChanged;
        if (handler == null) return;
        PropertyChangedEventArgs? args;
        lock (Args)
        {
            if (!Args.TryGetValue(name, out args)) Args[name] = args = new PropertyChangedEventArgs(name);
        }
        handler(this, args);
    }
}
