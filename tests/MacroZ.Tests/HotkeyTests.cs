using MacroZ.Core.Hotkeys;
using MacroZ.Core.Models;

namespace MacroZ.Tests;

public class HotkeyTests
{
    private static readonly HotkeyGesture F5 = new(0x74), F6 = new(0x75), F7 = new(0x76), F8 = new(0x77);

    [Fact]
    public void Defaults_match_the_specification()
    {
        var d = HotkeyRules.Defaults;
        Assert.Equal(F6, d[HotkeyAction.Start]);
        Assert.Equal(F7, d[HotkeyAction.Stop]);
        Assert.Equal(F8, d[HotkeyAction.PauseResume]);
        Assert.Equal(new(0x78), d[HotkeyAction.RecordStart]);
        Assert.Equal(new(0x79), d[HotkeyAction.RecordStop]);
        Assert.Equal(F6, d[HotkeyAction.ToggleContinuous]);
    }

    [Fact]
    public void Duplicates_are_rejected_except_start_and_toggle()
    {
        Assert.Equal(HotkeyAction.Stop, HotkeyRules.FindConflict(HotkeyRules.Defaults, HotkeyAction.Start, F7));
        Assert.Null(HotkeyRules.FindConflict(HotkeyRules.Defaults, HotkeyAction.Start, F6));
        Assert.Null(HotkeyRules.FindConflict(HotkeyRules.Defaults, HotkeyAction.Stop, F5));
    }

    [Theory]
    [InlineData(true, HotkeyAction.ToggleContinuous)]
    [InlineData(false, HotkeyAction.Start)]
    public void Shared_key_resolves_to_exactly_one_action(bool toggleEnabled, HotkeyAction expected)
    {
        var settings = new AppSettings { ContinuousToggle = new() { Enabled = toggleEnabled } }.Normalize();
        var effective = HotkeyRules.GetEffective(settings);
        Assert.Equal(expected, effective.Single(b => b.Gesture == F6).Action);
        Assert.Equal(effective.Count, effective.Select(b => b.Gesture).Distinct().Count());
    }

    [Fact]
    public void Stop_matches_with_extra_modifiers_but_other_actions_do_not()
    {
        var b = HotkeyRules.GetEffective(new AppSettings());
        Assert.Equal(HotkeyAction.Stop, HotkeyRules.MatchDuringPlayback(b, F7.Key, KeyModifiers.Shift)?.Action);
        Assert.Equal(HotkeyAction.ToggleContinuous, HotkeyRules.MatchDuringPlayback(b, F6.Key, KeyModifiers.Control)?.Action);
        Assert.Equal(HotkeyAction.EmergencyStop, HotkeyRules.MatchDuringPlayback(b, F7.Key, KeyModifiers.Control | KeyModifiers.Alt)?.Action);
        Assert.Null(HotkeyRules.MatchDuringPlayback(b, F8.Key, KeyModifiers.Shift));
        Assert.Null(HotkeyRules.MatchDuringPlayback(b, 'A', KeyModifiers.None));
    }

    [Fact]
    public void Macro_sending_its_own_hotkey_is_detected()
    {
        HotkeyBinding[] bindings = [new(HotkeyAction.Stop, new('S', KeyModifiers.Control))];
        MacroStep K(int key, InputAction a = InputAction.Press, KeyModifiers m = 0) => new() { Key = key, Action = a, Modifiers = m };

        Assert.NotNull(HotkeyRules.FindSentByMacro(bindings, [K('S', m: KeyModifiers.Control)]));
        Assert.NotNull(HotkeyRules.FindSentByMacro(bindings, [K(VirtualKeys.LControl, InputAction.Down), K('S')]));
        Assert.Null(HotkeyRules.FindSentByMacro(bindings, [K(VirtualKeys.LControl, InputAction.Down), K(VirtualKeys.LControl, InputAction.Up), K('S')]));
        Assert.Null(HotkeyRules.FindSentByMacro(bindings, [K('S')]));
    }

    [Fact]
    public void Normalize_repairs_bad_bindings_and_keeps_emergency_stop()
    {
        var fixedUp = HotkeyRules.Normalize(new Dictionary<HotkeyAction, HotkeyGesture>
        {
            [HotkeyAction.Start] = F6, [HotkeyAction.Stop] = F6, [HotkeyAction.PauseResume] = new(VirtualKeys.LShift),
        });
        Assert.Equal(F6, fixedUp[HotkeyAction.Start]);
        Assert.False(fixedUp.ContainsKey(HotkeyAction.Stop));
        Assert.False(fixedUp.ContainsKey(HotkeyAction.PauseResume));
        Assert.True(fixedUp.ContainsKey(HotkeyAction.EmergencyStop));
    }
}
