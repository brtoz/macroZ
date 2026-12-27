using MacroZ.Core.Hotkeys;

namespace MacroZ.Core.Models;

public enum AppTheme { Dark, Light }

public enum AppLanguage { Turkish, English }

public enum ToggleMode { Continuous, Once }

public sealed record AutoClickerSettings
{
    public MouseButtonKind Button { get; init; } = MouseButtonKind.Left;
    public int Hours { get; init; }
    public int Minutes { get; init; }
    public int Seconds { get; init; }
    public int Milliseconds { get; init; } = 100;
    public RepeatSettings Repeat { get; init; } = new() { Count = 100 };

    /// <summary>Toplam aralık; asla 1 ms'nin altına inmez.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int IntervalMs => (int)Math.Clamp(
        ((Hours * 60L + Minutes) * 60L + Seconds) * 1000L + Milliseconds, 1, MacroLimits.MaxDelayMs);
}

public sealed record ContinuousToggleSettings
{
    public bool Enabled { get; init; } = true;
    public ToggleMode Mode { get; init; } = ToggleMode.Continuous;
}

public sealed record AppSettings
{
    public const int MaxRecent = 5;

    public IReadOnlyDictionary<HotkeyAction, HotkeyGesture> Hotkeys { get; init; } = HotkeyRules.Defaults;
    public AutoClickerSettings AutoClicker { get; init; } = new();
    public ContinuousToggleSettings ContinuousToggle { get; init; } = new();
    public AppTheme Theme { get; init; }
    public AppLanguage Language { get; init; }
    public bool StartWithWindows { get; init; }
    public bool StartMinimized { get; init; }
    public bool MinimizeToTray { get; init; } = true;
    public bool CloseToTray { get; init; }

    /// <summary>"Sağ altta çalışıyor" balonu yalnızca bir kez gösterilir.</summary>
    public bool TrayHintShown { get; init; }

    /// <summary>Arayüzdeki Başlat düğmesinden sonra hedef pencereye geçmek için tanınan süre.</summary>
    public int StartDelaySeconds { get; init; } = 3;

    public bool RecordMouseMoves { get; init; } = true;

    /// <summary>Kısayolun çalıştıracağı makro; <see cref="Guid.Empty"/> = Auto Clicker.</summary>
    public Guid ActiveMacroId { get; init; }

    public IReadOnlyList<Guid> RecentMacroIds { get; init; } = [];

    public AppSettings Normalize()
    {
        var click = AutoClicker ?? new();
        var toggle = ContinuousToggle ?? new();
        return this with
        {
            Hotkeys = HotkeyRules.Normalize(Hotkeys),
            AutoClicker = click with
            {
                Button = Enum.IsDefined(click.Button) ? click.Button : MouseButtonKind.Left,
                Hours = Math.Clamp(click.Hours, 0, 24),
                Minutes = Math.Clamp(click.Minutes, 0, 1440),
                Seconds = Math.Clamp(click.Seconds, 0, 86_400),
                Milliseconds = Math.Clamp(click.Milliseconds, 0, MacroLimits.MaxDelayMs),
                Repeat = MacroLimits.Normalize(click.Repeat),
            },
            ContinuousToggle = toggle with { Mode = Enum.IsDefined(toggle.Mode) ? toggle.Mode : ToggleMode.Continuous },
            Theme = Enum.IsDefined(Theme) ? Theme : AppTheme.Dark,
            Language = Enum.IsDefined(Language) ? Language : AppLanguage.Turkish,
            StartDelaySeconds = Math.Clamp(StartDelaySeconds, 0, 10),
            RecentMacroIds = (RecentMacroIds ?? []).Distinct().Take(MaxRecent).ToArray(),
        };
    }
}
