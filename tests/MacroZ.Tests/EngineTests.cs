using System.Diagnostics;
using MacroZ.Core.Models;
using MacroZ.Core.Playback;

namespace MacroZ.Tests;

public sealed class EngineTests : IDisposable
{
    private readonly FakeSender _sender = new();
    private readonly FakeJournal _journal = new();
    private readonly PlaybackEngine _engine;

    public EngineTests() => _engine = new PlaybackEngine(new HeldInputGuard(_sender, _journal), new WaitHandleWaiter());

    public void Dispose() => _engine.Dispose();

    private static MacroStep Key(char key, InputAction action = InputAction.Press, int delay = 0, KeyModifiers mods = 0) =>
        new() { Type = StepType.Key, Key = key, Action = action, DelayMs = delay, Modifiers = mods };

    private static PlaybackPlan Plan(RepeatSettings repeat, params MacroStep[] steps) =>
        PlaybackPlan.FromMacro(new Macro { Name = "t", Steps = steps, Repeat = repeat });

    private void WaitEnd() => Wait.Until(() => !_engine.IsActive);

    [Fact]
    public void Press_with_modifiers_is_ordered_and_balanced()
    {
        _engine.TryStart(Plan(RepeatSettings.Once, Key('C', mods: KeyModifiers.Control | KeyModifiers.Shift)));
        WaitEnd();
        Assert.Equal(["K+162", "K+160", "K+67", "K-67", "K-160", "K-162"], _sender.Log);
        Assert.Equal(PlaybackState.Idle, _engine.Snapshot.State);
        Assert.Equal(1, _engine.Snapshot.Count);
    }

    [Fact]
    public void Fixed_count_clicks_exactly_that_many_and_skips_the_last_wait()
    {
        var watch = Stopwatch.StartNew();
        _engine.TryStart(PlaybackPlan.FromAutoClicker(new() { Hours = 1, Repeat = RepeatSettings.Once }, "a"));
        WaitEnd();
        Assert.True(watch.ElapsedMilliseconds < 1000);

        _engine.TryStart(PlaybackPlan.FromAutoClicker(new() { Milliseconds = 1, Repeat = new() { Mode = RepeatMode.Count, Count = 25 } }, "a"));
        WaitEnd();
        Assert.Equal(25, _engine.Snapshot.Count);
        Assert.Equal(26, _sender.Log.Count(x => x == "M+Left"));
    }

    [Fact]
    public void Duration_ends_on_time_even_during_a_long_wait()
    {
        var watch = Stopwatch.StartNew();
        _engine.TryStart(Plan(new() { Mode = RepeatMode.Duration, DurationSeconds = 1 }, Key('A', InputAction.Down, 60_000)));
        WaitEnd();
        Assert.InRange(watch.ElapsedMilliseconds, 950, 1500);
        Assert.Empty(_sender.Held);
        Assert.Equal(PlaybackState.Idle, _engine.Snapshot.State);
    }

    [Fact]
    public void Stop_interrupts_a_long_delay_immediately_and_releases_keys()
    {
        _engine.TryStart(Plan(RepeatSettings.Infinite, Key('W', InputAction.Down), Key('A', delay: 3_600_000)));
        Wait.Until(() => _engine.Snapshot.Count == 2);
        Assert.Contains("K87", _sender.Held);

        var watch = Stopwatch.StartNew();
        Assert.True(_engine.StopAndWait(TimeSpan.FromSeconds(2)));
        Assert.True(watch.ElapsedMilliseconds < 100, $"{watch.ElapsedMilliseconds} ms");
        Assert.Empty(_sender.Held);
        Assert.Empty(_journal.Held);
        Assert.Equal(PlaybackState.Stopped, _engine.Snapshot.State);
    }

    [Fact]
    public void Stop_does_not_wait_for_the_current_loop()
    {
        var steps = Enumerable.Range(0, 1000).Select(_ => Key('A', delay: 5)).ToArray();
        _engine.TryStart(Plan(RepeatSettings.Infinite, steps));
        Wait.Until(() => _engine.Snapshot.Count >= 3);
        _engine.StopAndWait(TimeSpan.FromSeconds(1));
        var after = _sender.Log.Count;
        Assert.True(_engine.Snapshot.Count < 1000);
        Thread.Sleep(60);
        Assert.Equal(after, _sender.Log.Count);
    }

    [Fact]
    public void Infinite_loop_without_delays_stays_stoppable_and_throttled()
    {
        _engine.TryStart(Plan(RepeatSettings.Infinite, Key('A')));
        Thread.Sleep(300);
        Assert.True(_engine.StopAndWait(TimeSpan.FromMilliseconds(200)));
        Assert.InRange(_sender.Log.Count, 100, 32 * 400);
    }

    [Fact]
    public void Only_one_instance_runs_even_when_started_concurrently()
    {
        var plan = Plan(RepeatSettings.Infinite, Key('A', delay: 50));
        var started = 0;
        Parallel.For(0, 32, _ => { if (_engine.TryStart(plan)) Interlocked.Increment(ref started); });
        Assert.Equal(1, started);
    }

    [Fact]
    public void Restart_begins_from_the_first_step()
    {
        var plan = Plan(RepeatSettings.Infinite, Key('A', delay: 1), Key('B', delay: 60_000));
        for (var i = 0; i < 20; i++)
        {
            Assert.True(_engine.TryStart(plan));
            Wait.Until(() => _engine.Snapshot.Count == 2);
            _engine.StopAndWait(TimeSpan.FromSeconds(1));
        }
        Assert.Equal(string.Concat(Enumerable.Repeat("K+65K-65K+66K-66", 20)), string.Concat(_sender.Log));
    }

    [Fact]
    public void Pause_releases_held_keys_and_resume_presses_them_again()
    {
        _engine.TryStart(Plan(RepeatSettings.Infinite, Key('W', InputAction.Down), Key('A', delay: 60_000)));
        Wait.Until(() => _engine.Snapshot.Count == 2);
        _engine.TogglePause();
        Wait.Until(() => _engine.Snapshot.State == PlaybackState.Paused);
        Assert.Empty(_sender.Held);
        var elapsed = _engine.Snapshot.Elapsed;
        Thread.Sleep(50);
        Assert.Equal(elapsed, _engine.Snapshot.Elapsed);

        _engine.TogglePause();
        Wait.Until(() => _engine.Snapshot.State == PlaybackState.Running);
        Assert.Contains("K87", _sender.Held);

        _engine.TogglePause();
        Wait.Until(() => _engine.Snapshot.State == PlaybackState.Paused);
        Assert.True(_engine.StopAndWait(TimeSpan.FromSeconds(1)));
        Assert.Empty(_sender.Held);
    }

    [Fact]
    public void Start_delay_can_be_cancelled_without_sending_anything()
    {
        _engine.TryStart(Plan(RepeatSettings.Once, Key('A')) with { StartDelay = TimeSpan.FromSeconds(30) });
        Assert.Equal(PlaybackState.Starting, _engine.Snapshot.State);
        _engine.StopAndWait(TimeSpan.FromSeconds(1));
        Assert.Empty(_sender.Log);
        Assert.Equal(PlaybackState.Stopped, _engine.Snapshot.State);
    }

    [Fact]
    public void Blocked_input_stops_the_macro_and_reports_an_error()
    {
        _engine.TryStart(Plan(RepeatSettings.Infinite, Key('W', InputAction.Down), Key('A', delay: 10)));
        Wait.Until(() => _engine.Snapshot.Count > 4);
        _sender.Blocked = true;
        WaitEnd();
        Assert.Equal(PlaybackState.Stopped, _engine.Snapshot.State);
        Assert.NotNull(_engine.Snapshot.Error);
        Assert.Contains("K87", _journal.Held); // bekçi süreç hâlâ biliyor

        _sender.Blocked = false; // UAC penceresi kapandı: yeni bir işlem gerekmeden bırakılmalı
        Wait.Until(() => _sender.Held.Count == 0);
        Assert.Empty(_journal.Held);
    }

    private sealed class FakeProbe(FakeSender sender) : IKeyStateProbe
    {
        public readonly HashSet<int> UserHeld = [];
        public bool IsDown(int vk) { lock (sender.Held) return sender.Held.Contains($"K{vk}"); }
        public bool IsHeldByUser(int vk) => UserHeld.Contains(vk);
    }

    private sealed class LossySender(FakeSender inner, int lost) : IInputSender
    {
        private int _lost = lost;
        public void KeyDown(int vk) => inner.KeyDown(vk);
        public void KeyUp(int vk) { if (Interlocked.Decrement(ref _lost) < 0) inner.KeyUp(vk); }
        public void MouseDown(MouseButtonKind b) => inner.MouseDown(b);
        public void MouseUp(MouseButtonKind b) => inner.MouseUp(b);
        public void MoveTo(int x, int y) => inner.MoveTo(x, y);
        public void Wheel(int d) => inner.Wheel(d);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)] // engel, yeniden göndermelerden uzun sürüyor
    public void A_silently_lost_release_is_noticed_and_repeated(int lost)
    {
        var guard = new HeldInputGuard(new LossySender(_sender, lost), null, new FakeProbe(_sender));
        using var engine = new PlaybackEngine(guard, new WaitHandleWaiter());
        engine.TryStart(Plan(RepeatSettings.Infinite, Key('W', InputAction.Down), Key('A', delay: 60_000, mods: KeyModifiers.Shift)));
        Wait.Until(() => _sender.Held.Contains("K87"));
        engine.RequestStop();
        Wait.Until(() => !engine.IsActive);
        Wait.Until(() => _sender.Held.Count == 0 && !engine.IsSettling, 5000);
    }

    [Fact]
    public void Releases_are_sent_again_after_a_window_switch_but_not_for_keys_the_user_holds()
    {
        var probe = new FakeProbe(_sender);
        probe.UserHeld.Add('D');
        using var engine = new PlaybackEngine(new HeldInputGuard(_sender, null, probe), new WaitHandleWaiter());
        engine.TryStart(Plan(RepeatSettings.Once, Key('R'), Key('D')));
        Wait.Until(() => !engine.IsActive && !engine.IsSettling);
        Assert.Equal(3, _sender.Log.Count(x => x == "K-82"));
        Assert.Equal(1, _sender.Log.Count(x => x == "K-68"));
    }

    [Theory]
    [InlineData(100, 30, 70), InlineData(10, 5, 5), InlineData(1, 0, 1), InlineData(0, 0, 1)]
    public void One_duration_is_split_into_hold_and_delay(int ms, int hold, int delay)
    {
        var step = Key('R').WithDuration(ms);
        Assert.Equal((hold, delay, hold + delay), (step.HoldMs, step.DelayMs, step.DurationMs));
        var held = Key('R', InputAction.Down).WithDuration(ms);
        Assert.Equal((0, ms), (held.HoldMs, held.DelayMs));
    }

    [Fact]
    public void Leftover_release_never_touches_the_next_playback()
    {
        _engine.TryStart(Plan(RepeatSettings.Infinite, Key('W', InputAction.Down), Key('A', delay: 10)));
        Wait.Until(() => _engine.Snapshot.Count > 4);
        _sender.Blocked = true;
        WaitEnd();
        _sender.Blocked = false;
        _engine.TryStart(Plan(RepeatSettings.Infinite, Key('W', InputAction.Down), Key('B', delay: 60_000)));
        Thread.Sleep(600);
        Assert.Contains("K87", _sender.Held);
    }

    [Fact]
    public void Trailing_delay_of_a_held_key_is_honoured()
    {
        var watch = Stopwatch.StartNew();
        _engine.TryStart(Plan(RepeatSettings.Once, Key('W', InputAction.Down, 300)));
        WaitEnd();
        Assert.InRange(watch.ElapsedMilliseconds, 290, 600);
        Assert.Empty(_sender.Held);
    }

    [Fact]
    public void Press_keeps_a_modifier_held_by_an_earlier_step()
    {
        _engine.TryStart(Plan(RepeatSettings.Once,
            Key((char)VirtualKeys.LShift, InputAction.Down), Key('A', mods: KeyModifiers.Shift), Key('B'), Key((char)VirtualKeys.LShift, InputAction.Up)));
        WaitEnd();
        Assert.Equal(["K+160", "K+65", "K-65", "K+66", "K-66", "K-160"], _sender.Log);
    }

    [Fact]
    public void Resuming_a_drag_returns_to_where_it_was_paused()
    {
        _engine.TryStart(Plan(RepeatSettings.Once,
            new MacroStep { Type = StepType.MouseButton, Action = InputAction.Down, X = 10, Y = 20 },
            new MacroStep { Type = StepType.MouseMove, X = 30, Y = 40, DelayMs = 60_000 }));
        Wait.Until(() => _engine.Snapshot.Count == 2);
        _engine.TogglePause();
        Wait.Until(() => _engine.Snapshot.State == PlaybackState.Paused);
        _engine.TogglePause();
        Wait.Until(() => _engine.Snapshot.State == PlaybackState.Running);
        Assert.Equal(["M-Left", "@30,40", "M+Left"], _sender.Log.TakeLast(3));
    }

    [Fact]
    public void Interval_does_not_drift()
    {
        var watch = Stopwatch.StartNew();
        using var waiter = new MacroZ.Windows.HighResolutionWaiter();
        using var engine = new PlaybackEngine(new HeldInputGuard(_sender), waiter);
        engine.TryStart(PlaybackPlan.FromAutoClicker(new() { Milliseconds = 5, Repeat = new() { Mode = RepeatMode.Count, Count = 201 } }, "a"));
        Wait.Until(() => !engine.IsActive);
        Assert.InRange(watch.ElapsedMilliseconds, 990, 1150);
    }

    [Fact]
    public void Dispose_prevents_new_playback()
    {
        _engine.Dispose();
        Assert.False(_engine.TryStart(Plan(RepeatSettings.Once, Key('A'))));
    }
}
