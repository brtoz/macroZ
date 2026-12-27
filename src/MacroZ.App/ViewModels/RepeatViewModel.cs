using MacroZ.App.Infrastructure;
using MacroZ.Core.Models;

namespace MacroZ.App.ViewModels;

/// <summary>Auto Clicker ve makro sayfalarının ortak tekrar ayarı.</summary>
public sealed class RepeatViewModel(Func<RepeatSettings> get, Action<RepeatSettings> set) : ObservableObject
{
    public RepeatMode Mode
    {
        get => get().Mode;
        set { set(get() with { Mode = value }); Reload(); }
    }

    public int Count
    {
        get => get().Count;
        set { set(get() with { Count = value }); Raise(); }
    }

    public int DurationSeconds
    {
        get => get().DurationSeconds;
        set { set(get() with { DurationSeconds = value }); Raise(); }
    }

    public bool IsCount => Mode == RepeatMode.Count;
    public bool IsDuration => Mode == RepeatMode.Duration;

    public void Reload() => RaiseAll();
}
