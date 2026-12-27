using MacroZ.Core;
using MacroZ.Core.Hotkeys;
using MacroZ.Core.Models;
using MacroZ.Core.Playback;
using MacroZ.Core.Recording;
using MacroZ.Core.Storage;

namespace MacroZ.Tests;

public sealed class ControllerTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly FakeSender _sender = new();
    private readonly FakeMouse _mouse = new();
    private readonly SettingsService _settings;
    private readonly MacroLibrary _library;
    private readonly PlaybackEngine _engine;
    private readonly MacroController _controller;
    private readonly List<Notice> _notices = [];

    public ControllerTests()
    {
        _settings = new(_temp.File("settings.json"));
        _library = new(_temp.File("macros"));
        _engine = new(new HeldInputGuard(_sender), new WaitHandleWaiter());
        _controller = new(_settings, _library, _engine, _mouse, new FakeGuard(), new DirectDispatcher());
        _controller.NoticeRaised += (n, _) => _notices.Add(n);
    }

    public void Dispose()
    {
        _engine.Dispose();
        _settings.Dispose();
        _library.Dispose();
        _temp.Dispose();
    }

    private Macro Activate(params MacroStep[] steps)
    {
        var macro = _library.Create(MacroKind.Keyboard, "m", steps);
        _settings.Update(s => s with { ActiveMacroId = macro.Id });
        return macro;
    }

    [Fact]
    public void Toggle_starts_loops_stops_and_restarts()
    {
        Activate(new MacroStep { Key = 'A', DelayMs = 1 });
        for (var i = 0; i < 3; i++)
        {
            _controller.HandleHotkey(HotkeyAction.ToggleContinuous);
            Assert.True(_engine.Snapshot.IsContinuous);
            Wait.Until(() => _engine.Snapshot.Count > 5); // makronun kendi ayarı "1 kez" olsa da döner
            _controller.HandleHotkey(HotkeyAction.ToggleContinuous);
            Wait.Until(() => _engine.Snapshot.State == PlaybackState.Stopped);
        }
    }

    [Fact]
    public void Toggle_in_once_mode_plays_a_single_pass()
    {
        Activate(new MacroStep { Key = 'A' });
        _settings.Update(s => s with { ContinuousToggle = new() { Mode = ToggleMode.Once } });
        _controller.HandleHotkey(HotkeyAction.ToggleContinuous);
        Wait.Until(() => !_engine.IsActive);
        Assert.Equal(1, _engine.Snapshot.Count);
    }

    [Fact]
    public void Toggle_keeps_the_auto_clickers_own_repeat_setting()
    {
        _settings.Update(s => s with { AutoClicker = new() { Milliseconds = 1, Repeat = new() { Mode = RepeatMode.Count, Count = 4 } } });
        _controller.HandleHotkey(HotkeyAction.ToggleContinuous);
        Wait.Until(() => !_engine.IsActive);
        Assert.Equal(4, _engine.Snapshot.Count);
    }

    [Fact]
    public void Empty_and_self_triggering_macros_are_refused()
    {
        Activate();
        _controller.Start(false);
        Activate(new MacroStep { Key = 0x76 }); // F7 = durdur
        _controller.Start(false);
        Assert.Equal([Notice.EmptyMacro, Notice.MacroSendsHotkey], _notices);
        Assert.Empty(_sender.Log);
    }

    [Fact]
    public void A_deleted_active_macro_never_falls_back_to_the_auto_clicker()
    {
        _library.Remove(Activate(new MacroStep { Key = 'A' }).Id);
        _controller.HandleHotkey(HotkeyAction.ToggleContinuous);
        Assert.Equal(Notice.NoActiveMacro, Assert.Single(_notices));
        Assert.Empty(_sender.Log);
    }

    [Fact]
    public void Recording_becomes_the_active_macro()
    {
        _controller.HandleHotkey(HotkeyAction.RecordStart);
        Assert.True(_controller.IsRecording);
        _controller.Start(false);
        Assert.Equal(Notice.StopRecordingFirst, Assert.Single(_notices));

        _mouse.Sink!(new(MouseEventKind.Move, 1, 2, 0));
        _mouse.Sink!(new(MouseEventKind.ButtonDown, 1, 2, 50));
        _mouse.Sink!(new(MouseEventKind.ButtonUp, 1, 2, 90));
        _controller.HandleHotkey(HotkeyAction.RecordStop);

        var macro = Assert.Single(_library.All);
        Assert.Equal(macro.Id, _settings.Current.ActiveMacroId);
        Assert.Equal([50, 40, 0], macro.Steps.Select(s => s.DelayMs));

        _controller.Start(false);
        Wait.Until(() => !_engine.IsActive);
        Assert.Equal(["@1,2", "@1,2", "M+Left", "@1,2", "M-Left"], _sender.Log);
        Assert.Equal([macro.Id], _settings.Current.RecentMacroIds);
    }

    [Fact]
    public void Emergency_stop_ends_playback_and_recording()
    {
        _controller.HandleHotkey(HotkeyAction.RecordStart);
        _controller.HandleHotkey(HotkeyAction.EmergencyStop);
        Assert.False(_controller.IsRecording);
        _controller.Start(false);
        _controller.HandleHotkey(HotkeyAction.EmergencyStop);
        Wait.Until(() => _engine.Snapshot.State == PlaybackState.Stopped);
    }

    [Fact]
    public void Recording_limit_stops_and_still_saves_a_valid_macro()
    {
        var r = new MouseRecording(true, maxSteps: 3);
        Assert.True(r.Add(new(MouseEventKind.ButtonDown, 0, 0, 0)));
        Assert.True(r.Add(new(MouseEventKind.Move, 5, 5, 20)));
        Assert.True(r.Add(new(MouseEventKind.Wheel, 5, 5, 30, WheelDelta: 120)));
        Assert.False(r.Add(new(MouseEventKind.Move, 9, 9, 60)));
        var steps = r.Build(false);
        Assert.Equal(InputAction.Up, steps[^1].Action);
        Assert.Equal(StepType.MouseButton, steps[^1].Type);
    }

    [Fact]
    public void Recording_trims_the_stop_button_click_and_thins_moves()
    {
        var r = new MouseRecording(true);
        r.Add(new(MouseEventKind.ButtonUp, 0, 0, 0)); // eşi yok
        for (var i = 0; i <= 20; i++) r.Add(new(MouseEventKind.Move, i, i, i));
        r.Add(new(MouseEventKind.ButtonDown, 20, 20, 30));
        r.Add(new(MouseEventKind.ButtonUp, 20, 20, 40));
        r.Add(new(MouseEventKind.ButtonDown, 99, 99, 500));
        var steps = r.Build(trimLastClick: true);
        Assert.Equal(2, steps.Count(s => s.Type == StepType.MouseButton));
        Assert.Equal(20, steps.Last(s => s.Type == StepType.MouseMove).X);
        Assert.InRange(steps.Count(s => s.Type == StepType.MouseMove), 2, 4);
    }
}
