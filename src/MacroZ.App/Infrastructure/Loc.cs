using System.Windows;
using MacroZ.Core.Models;

namespace MacroZ.App.Infrastructure;

/// <summary>Metinler Strings/*.xaml sözlüklerindedir; XAML DynamicResource, kod <see cref="T"/> kullanır.</summary>
public static class Loc
{
    public static event Action? Changed;

    public static string T(string key) => Application.Current?.TryFindResource("S." + key) as string ?? key;

    public static string T(string key, params object?[] args) => string.Format(T(key), args);

    public static void RaiseChanged() => Changed?.Invoke();

    public static Uri GetDictionary(AppLanguage language) =>
        new($"/MacroZ;component/Strings/{(language == AppLanguage.English ? "en" : "tr")}.xaml", UriKind.Relative);
}

/// <summary>Açılır liste seçeneği; dil değişince etiketini kendisi yeniler. Örnekler uygulama ömrü boyunca yaşar.</summary>
public sealed class Option<T> : ObservableObject
{
    private readonly Func<string> _label;

    public Option(T value, string key) : this(value, () => Loc.T(key)) { }

    public Option(T value, Func<string> label)
    {
        Value = value;
        _label = label;
        Loc.Changed += () => Raise(nameof(Label));
    }

    public T Value { get; }
    public string Label => _label();
    public override string ToString() => Label;
}

public static class Options
{
    public static IReadOnlyList<Option<MouseButtonKind>> MouseButtons { get; } =
        [new(MouseButtonKind.Left, "Button.Left"), new(MouseButtonKind.Right, "Button.Right"), new(MouseButtonKind.Middle, "Button.Middle")];

    public static IReadOnlyList<Option<RepeatMode>> RepeatModes { get; } =
        [new(RepeatMode.Infinite, "Repeat.Infinite"), new(RepeatMode.Count, "Repeat.Count"), new(RepeatMode.Duration, "Repeat.Duration")];

    public static IReadOnlyList<Option<InputAction>> Actions { get; } =
        [new(InputAction.Press, "Action.Press"), new(InputAction.Down, "Action.Down"), new(InputAction.Up, "Action.Up")];

    public static IReadOnlyList<Option<ToggleMode>> ToggleModes { get; } =
        [new(ToggleMode.Continuous, "Toggle.Continuous"), new(ToggleMode.Once, "Toggle.Once")];

    public static IReadOnlyList<Option<AppTheme>> Themes { get; } =
        [new(AppTheme.Dark, "Theme.Dark"), new(AppTheme.Light, "Theme.Light")];

    public static IReadOnlyList<Option<AppLanguage>> Languages { get; } =
        [new(AppLanguage.Turkish, () => "Türkçe"), new(AppLanguage.English, () => "English")];

    public static IReadOnlyList<Option<int>> StartDelays { get; } =
        [.. new[] { 0, 1, 2, 3, 5, 10 }.Select(s => new Option<int>(s, () => s == 0 ? Loc.T("Delay.None") : Loc.T("Delay.Seconds", s)))];

    public static IReadOnlyList<Option<int>> Keys { get; } =
        [.. VirtualKeys.Selectable.Select(vk => new Option<int>(vk, () => VirtualKeys.GetName(vk)))];
}
