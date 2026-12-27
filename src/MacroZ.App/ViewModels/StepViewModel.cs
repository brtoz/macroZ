using MacroZ.App.Infrastructure;
using MacroZ.Core.Models;

namespace MacroZ.App.ViewModels;

public sealed class StepViewModel(MacroStep step, Action changed) : ObservableObject
{
    private int _number;

    public MacroStep Step { get; private set; } = step;

    public int Number { get => _number; set => Set(ref _number, value); }

    public string Title => Step.Type switch
    {
        StepType.Key when Step.Action != InputAction.Press =>
            $"{VirtualKeys.Format(Step.Key, Step.Modifiers)} ({Loc.T("Action." + Step.Action)})",
        StepType.Key => VirtualKeys.Format(Step.Key, Step.Modifiers),
        StepType.MouseMove => Loc.T("Mouse.Move"),
        StepType.MouseWheel => Loc.T("Mouse.Wheel", Step.WheelDelta > 0 ? "↑" : "↓"),
        _ => Step.Action switch
        {
            InputAction.Down => Loc.T("Mouse.ButtonDown", Loc.T("Button." + Step.Button)),
            InputAction.Up => Loc.T("Mouse.ButtonUp", Loc.T("Button." + Step.Button)),
            _ => Loc.T("Button." + Step.Button),
        },
    };

    public InputAction Action
    {
        get => Step.Action;
        set { Change((Step with { Action = value }).WithDuration(DurationMs)); Raise(nameof(Title)); Raise(nameof(DurationMs)); }
    }

    /// <summary>Klavye adımının tek süre alanı; basma ve bekleme bundan hesaplanır.</summary>
    public int DurationMs { get => Step.DurationMs; set { if (value != Step.DurationMs) Change(Step.WithDuration(value)); } }

    public int DelayMs { get => Step.DelayMs; set => Change(Step with { DelayMs = Clamp(value) }); }
    public int X { get => Step.X; set => Change(Step with { X = Math.Clamp(value, -MacroLimits.MaxCoordinate, MacroLimits.MaxCoordinate) }); }
    public int Y { get => Step.Y; set => Change(Step with { Y = Math.Clamp(value, -MacroLimits.MaxCoordinate, MacroLimits.MaxCoordinate) }); }

    private static int Clamp(int ms) => Math.Clamp(ms, 0, MacroLimits.MaxDelayMs);

    private void Change(MacroStep next, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (next == Step) return;
        Step = next;
        Raise(name);
        changed();
    }
}
