namespace MacroZ.Core.Models;

/// <summary>Dışarıdan gelen (içe aktarılan veya elle düzenlenmiş) verileri güvenli aralıklara çeker.</summary>
public static class MacroLimits
{
    public const int MaxSteps = 100_000;
    public const int MaxDelayMs = 24 * 60 * 60 * 1000;
    public const int MaxNameLength = 80;
    public const int MaxCount = 1_000_000_000;
    public const int MaxDurationSeconds = 30 * 24 * 60 * 60;
    public const int MaxCoordinate = 100_000;
    public const long MaxFileBytes = 64L * 1024 * 1024;

    public static RepeatSettings Normalize(RepeatSettings? repeat)
    {
        repeat ??= RepeatSettings.Once;
        return repeat with
        {
            Mode = Enum.IsDefined(repeat.Mode) ? repeat.Mode : RepeatMode.Count,
            Count = Math.Clamp(repeat.Count, 1, MaxCount),
            DurationSeconds = Math.Clamp(repeat.DurationSeconds, 1, MaxDurationSeconds),
        };
    }

    public static string NormalizeName(string? name)
    {
        var clean = new string((name ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        return clean.Length > MaxNameLength ? clean[..MaxNameLength].TrimEnd() : clean;
    }

    /// <exception cref="InvalidDataException">Makro onarılamayacak kadar bozuksa.</exception>
    public static Macro Normalize(Macro macro)
    {
        if (macro.Format is not (Macro.FormatId or Macro.LegacyFormatId))
            throw new InvalidDataException("Not a MacroZ macro file.");
        if (macro.Version is < 1 or > Macro.CurrentVersion)
            throw new InvalidDataException($"Unsupported macro version: {macro.Version}.");
        if (!Enum.IsDefined(macro.Kind))
            throw new InvalidDataException("Unknown macro kind.");

        var steps = macro.Steps ?? [];
        if (steps.Count > MaxSteps)
            throw new InvalidDataException($"Too many steps: {steps.Count}.");

        var name = NormalizeName(macro.Name);
        return macro with
        {
            Format = Macro.FormatId,
            Id = macro.Id == Guid.Empty ? Guid.NewGuid() : macro.Id,
            Name = name.Length == 0 ? "Makro" : name,
            Repeat = Normalize(macro.Repeat),
            Steps = steps.Select(Normalize).ToArray(),
        };
    }

    private static MacroStep Normalize(MacroStep? step)
    {
        const KeyModifiers all = KeyModifiers.Alt | KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Windows;

        if (step is null || !Enum.IsDefined(step.Type) || !Enum.IsDefined(step.Action) || !Enum.IsDefined(step.Button))
            throw new InvalidDataException("Invalid macro step.");
        if (step.Type == StepType.Key && !VirtualKeys.IsKeyboardKey(step.Key))
            throw new InvalidDataException($"Invalid key code: {step.Key}.");

        return step with
        {
            Modifiers = step.Modifiers & all,
            X = Math.Clamp(step.X, -MaxCoordinate, MaxCoordinate),
            Y = Math.Clamp(step.Y, -MaxCoordinate, MaxCoordinate),
            WheelDelta = Math.Clamp(step.WheelDelta, -12_000, 12_000),
            HoldMs = Math.Clamp(step.HoldMs, 0, MaxDelayMs),
            DelayMs = Math.Clamp(step.DelayMs, 0, MaxDelayMs),
        };
    }
}
