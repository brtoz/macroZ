namespace MacroZ.Core.Models;

/// <summary>Değerler RegisterHotKey'in MOD_* bayraklarıyla aynıdır.</summary>
[Flags]
public enum KeyModifiers { None = 0, Alt = 1, Control = 2, Shift = 4, Windows = 8 }

public enum MouseButtonKind { Left, Right, Middle }

public enum InputAction { Press, Down, Up }

public enum StepType { Key, MouseButton, MouseMove, MouseWheel }

public enum RepeatMode { Infinite, Count, Duration }

public enum MacroKind { Keyboard, Mouse }

/// <summary>Bir makronun tek adımı. Değişmezdir; motor ve arayüz aynı örneği güvenle paylaşabilir.</summary>
public sealed record MacroStep
{
    public StepType Type { get; init; }
    public InputAction Action { get; init; }
    public int Key { get; init; }
    public KeyModifiers Modifiers { get; init; }
    public MouseButtonKind Button { get; init; }
    public int X { get; init; }
    public int Y { get; init; }
    public int WheelDelta { get; init; }

    /// <summary>Bas-bırak eylemlerinde tuşun basılı kalacağı süre.</summary>
    public int HoldMs { get; init; }

    /// <summary>Adımdan sonra beklenecek süre.</summary>
    public int DelayMs { get; init; }

    /// <summary>Adımın toplam süresi: kullanıcıya gösterilen tek ms değeri.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int DurationMs => Action == InputAction.Press ? HoldMs + DelayMs : DelayMs;

    /// <summary>
    /// Süreyi basma ve bekleme arasında kendisi paylaştırır. Tuş, oyunların kare aralığında yakalayabileceği kadar
    /// (en çok 30 ms) basılı kalır; geri kalanı beklemedir.
    /// </summary>
    public MacroStep WithDuration(int ms)
    {
        ms = Math.Clamp(ms, Action == InputAction.Press ? 1 : 0, MacroLimits.MaxDelayMs);
        if (Action != InputAction.Press) return this with { HoldMs = 0, DelayMs = ms };
        var hold = Math.Min(30, ms / 2);
        return this with { HoldMs = hold, DelayMs = ms - hold };
    }
}

public sealed record RepeatSettings
{
    public RepeatMode Mode { get; init; } = RepeatMode.Infinite;
    public int Count { get; init; } = 1;
    public int DurationSeconds { get; init; } = 60;

    public static RepeatSettings Infinite { get; } = new();
    public static RepeatSettings Once { get; } = new() { Mode = RepeatMode.Count, Count = 1 };
}

public sealed record Macro
{
    public const string FormatId = "macroz-macro";
    /// <summary>Uygulamanın eski adıyla (MacroX) kaydedilen dosyalar.</summary>
    public const string LegacyFormatId = "macrox-macro";
    public const int CurrentVersion = 1;

    /// <summary>Zorunludur: MacroZ'ye ait olmayan bir JSON dosyası boş makro olarak içe aktarılmasın.</summary>
    [System.Text.Json.Serialization.JsonRequired]
    public string Format { get; init; } = FormatId;
    public int Version { get; init; } = CurrentVersion;
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; init; } = "";
    public MacroKind Kind { get; init; }
    public RepeatSettings Repeat { get; init; } = RepeatSettings.Once;
    public DateTimeOffset ModifiedAt { get; init; } = DateTimeOffset.UtcNow;
    public IReadOnlyList<MacroStep> Steps { get; init; } = [];
}
