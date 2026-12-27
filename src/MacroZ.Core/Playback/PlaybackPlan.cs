using MacroZ.Core.Models;

namespace MacroZ.Core.Playback;

public enum OpKind : byte { KeyDown, KeyUp, MouseDown, MouseUp, MouseMove, Wheel, Wait, Hold }

// Hold: basma ile bırakma arasındaki bekleme. Wait'ten farkı, basma gecikse bile kısaltılmamasıdır.

/// <summary>Motorun çalıştırdığı en küçük birim. <see cref="EndsStep"/> sayaç artışını işaretler.</summary>
public readonly record struct InputOp(OpKind Kind, int A, int B = 0, bool EndsStep = false);

/// <summary>Oynatmaya hazır, değişmez iş planı. Motor makro modelini veya arayüzü tanımaz.</summary>
public sealed record PlaybackPlan(string Name, IReadOnlyList<InputOp> Ops, RepeatSettings Repeat, TimeSpan StartDelay = default)
{
    public bool IsEmpty => Ops.Count == 0;

    public static PlaybackPlan FromAutoClicker(AutoClickerSettings settings, string name, TimeSpan startDelay = default) =>
        new(name,
        [
            new(OpKind.MouseDown, (int)settings.Button),
            new(OpKind.MouseUp, (int)settings.Button, EndsStep: true),
            new(OpKind.Wait, settings.IntervalMs),
        ], settings.Repeat, startDelay);

    public static PlaybackPlan FromMacro(Macro macro, RepeatSettings? repeatOverride = null, TimeSpan startDelay = default)
    {
        var ops = new List<InputOp>(macro.Steps.Count * 3);
        var held = KeyModifiers.None;
        foreach (var step in macro.Steps) Append(ops, step, ref held);
        return new(macro.Name, ops, repeatOverride ?? macro.Repeat, startDelay);
    }

    private static void Append(List<InputOp> ops, MacroStep step, ref KeyModifiers held)
    {
        switch (step.Type)
        {
            case StepType.Key:
                // Önceki bir "basılı tut" adımının tuttuğu Ctrl/Shift, bu adım bitince bırakılmamalı.
                var modifiers = step.Action == InputAction.Press ? step.Modifiers & ~held : step.Modifiers;
                AppendPress(ops, step, OpKind.KeyDown, OpKind.KeyUp, step.Key, GetModifierKeys(modifiers));
                var touched = VirtualKeys.ToModifier(step.Key) | step.Modifiers;
                if (step.Action == InputAction.Down) held |= touched;
                else if (step.Action == InputAction.Up) held &= ~touched;
                break;
            case StepType.MouseButton:
                ops.Add(new(OpKind.MouseMove, step.X, step.Y));
                AppendPress(ops, step, OpKind.MouseDown, OpKind.MouseUp, (int)step.Button, []);
                break;
            case StepType.MouseMove:
                ops.Add(new(OpKind.MouseMove, step.X, step.Y));
                break;
            case StepType.MouseWheel:
                ops.Add(new(OpKind.MouseMove, step.X, step.Y));
                ops.Add(new(OpKind.Wheel, step.WheelDelta));
                break;
        }
        ops[^1] = ops[^1] with { EndsStep = true };
        if (step.DelayMs > 0) ops.Add(new(OpKind.Wait, step.DelayMs));
    }

    private static void AppendPress(List<InputOp> ops, MacroStep step, OpKind down, OpKind up, int code, List<int> modifiers)
    {
        if (step.Action != InputAction.Up)
        {
            foreach (var m in modifiers) ops.Add(new(OpKind.KeyDown, m));
            ops.Add(new(down, code));
        }
        if (step.Action == InputAction.Press && step.HoldMs > 0) ops.Add(new(OpKind.Hold, step.HoldMs));
        if (step.Action != InputAction.Down)
        {
            ops.Add(new(up, code));
            for (var i = modifiers.Count - 1; i >= 0; i--) ops.Add(new(OpKind.KeyUp, modifiers[i]));
        }
    }

    private static List<int> GetModifierKeys(KeyModifiers modifiers)
    {
        var keys = new List<int>(4);
        if (modifiers.HasFlag(KeyModifiers.Control)) keys.Add(VirtualKeys.LControl);
        if (modifiers.HasFlag(KeyModifiers.Alt)) keys.Add(VirtualKeys.LAlt);
        if (modifiers.HasFlag(KeyModifiers.Shift)) keys.Add(VirtualKeys.LShift);
        if (modifiers.HasFlag(KeyModifiers.Windows)) keys.Add(VirtualKeys.LWin);
        return keys;
    }
}
