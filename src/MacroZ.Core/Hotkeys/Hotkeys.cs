using System.Text.Json.Serialization;
using MacroZ.Core.Models;

namespace MacroZ.Core.Hotkeys;

public enum HotkeyAction { Start, Stop, PauseResume, RecordStart, RecordStop, ToggleContinuous, EmergencyStop }

public readonly record struct HotkeyGesture(int Key, KeyModifiers Modifiers = KeyModifiers.None)
{
    [JsonIgnore]
    public bool IsValid => VirtualKeys.IsKeyboardKey(Key) && !VirtualKeys.IsModifier(Key);

    public override string ToString() => VirtualKeys.Format(Key, Modifiers);
}

public readonly record struct HotkeyBinding(HotkeyAction Action, HotkeyGesture Gesture);

/// <summary>Kısayolların varsayılanları, çakışma kuralları ve eşleştirmesi.</summary>
public static class HotkeyRules
{
    private static int F(int n) => VirtualKeys.F1 + n - 1;

    public static IReadOnlyDictionary<HotkeyAction, HotkeyGesture> Defaults { get; } =
        new Dictionary<HotkeyAction, HotkeyGesture>
        {
            [HotkeyAction.Start] = new(F(6)),
            [HotkeyAction.Stop] = new(F(7)),
            [HotkeyAction.PauseResume] = new(F(8)),
            [HotkeyAction.RecordStart] = new(F(9)),
            [HotkeyAction.RecordStop] = new(F(10)),
            [HotkeyAction.ToggleContinuous] = new(F(6)),
            [HotkeyAction.EmergencyStop] = new(F(7), KeyModifiers.Control | KeyModifiers.Alt),
        };

    /// <summary>
    /// Başlat ile Sürekli Oynatma aynı tuşu paylaşabilir: ikisi de boştayken "başlat" demektir.
    /// Paylaşıldığında yalnızca biri etkindir (bkz. <see cref="GetEffective"/>). Diğer tüm tekrarlar yasaktır.
    /// </summary>
    private static bool CanShare(HotkeyAction a, HotkeyAction b) =>
        (a, b) is (HotkeyAction.Start, HotkeyAction.ToggleContinuous) or (HotkeyAction.ToggleContinuous, HotkeyAction.Start);

    public static HotkeyAction? FindConflict(
        IReadOnlyDictionary<HotkeyAction, HotkeyGesture> bindings, HotkeyAction action, HotkeyGesture gesture)
    {
        foreach (var (other, existing) in bindings)
            if (other != action && existing == gesture && !CanShare(action, other))
                return other;
        return null;
    }

    public static IReadOnlyDictionary<HotkeyAction, HotkeyGesture> Normalize(
        IReadOnlyDictionary<HotkeyAction, HotkeyGesture>? bindings)
    {
        if (bindings is null) return Defaults;

        // Acil durdurma her zaman tanımlı olmalı ve çakışmada öncelik almalı.
        var result = new Dictionary<HotkeyAction, HotkeyGesture>();
        var emergency = bindings.TryGetValue(HotkeyAction.EmergencyStop, out var e) && e.IsValid
            ? e : Defaults[HotkeyAction.EmergencyStop];
        result[HotkeyAction.EmergencyStop] = emergency with { Modifiers = Clean(emergency.Modifiers) };

        foreach (var action in Enum.GetValues<HotkeyAction>())
        {
            if (result.ContainsKey(action) || !bindings.TryGetValue(action, out var gesture) || !gesture.IsValid) continue;
            gesture = gesture with { Modifiers = Clean(gesture.Modifiers) };
            if (FindConflict(result, action, gesture) is null) result[action] = gesture;
        }
        return result;

        static KeyModifiers Clean(KeyModifiers m) =>
            m & (KeyModifiers.Alt | KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Windows);
    }

    /// <summary>Gerçekten kaydedilecek kısayollar; her tuş bileşimi en fazla bir eyleme bağlıdır.</summary>
    public static IReadOnlyList<HotkeyBinding> GetEffective(AppSettings settings)
    {
        var bindings = settings.Hotkeys;
        var toggleOn = settings.ContinuousToggle.Enabled;
        var result = new List<HotkeyBinding>();
        foreach (var (action, gesture) in bindings.OrderBy(p => p.Key))
        {
            if (action == HotkeyAction.ToggleContinuous && !toggleOn) continue;
            if (action == HotkeyAction.Start && toggleOn
                && bindings.TryGetValue(HotkeyAction.ToggleContinuous, out var toggle) && toggle == gesture) continue;
            result.Add(new HotkeyBinding(action, gesture));
        }
        return result;
    }

    /// <summary>
    /// Oynatma sırasında basılan fiziksel tuşu bir eyleme eşler. Önce tam eşleşme aranır; bulunamazsa
    /// durdurma eylemleri fazladan basılı değiştiricilere rağmen kabul edilir (ör. Shift basılıyken F7).
    /// </summary>
    public static HotkeyBinding? MatchDuringPlayback(IReadOnlyList<HotkeyBinding> bindings, int key, KeyModifiers held)
    {
        foreach (var b in bindings)
            if (b.Gesture.Key == key && b.Gesture.Modifiers == held) return b;

        HotkeyBinding? best = null;
        foreach (var b in bindings)
        {
            if (b.Action is not (HotkeyAction.Stop or HotkeyAction.ToggleContinuous or HotkeyAction.EmergencyStop)) continue;
            if (b.Gesture.Key != key || (b.Gesture.Modifiers & held) != b.Gesture.Modifiers) continue;
            if (best is null || b.Action == HotkeyAction.EmergencyStop) best = b;
        }
        return best;
    }

    /// <summary>Makronun kendisinin göndereceği bir kısayol varsa onu döndürür (makro kendini tetiklemesin).</summary>
    public static HotkeyBinding? FindSentByMacro(IReadOnlyList<HotkeyBinding> bindings, IEnumerable<MacroStep> steps)
    {
        var held = KeyModifiers.None;
        foreach (var step in steps)
        {
            if (step.Type != StepType.Key) continue;
            var modifier = VirtualKeys.ToModifier(step.Key);
            if (step.Action != InputAction.Up)
                foreach (var b in bindings)
                    if (b.Gesture.Key == step.Key && b.Gesture.Modifiers == (held | step.Modifiers)) return b;

            if (step.Action == InputAction.Down) held |= modifier | step.Modifiers;
            else if (step.Action == InputAction.Up) held &= ~(modifier | step.Modifiers);
        }
        return null;
    }
}
