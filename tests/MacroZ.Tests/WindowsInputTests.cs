using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using MacroZ.Core.Hotkeys;
using MacroZ.Core.Models;
using MacroZ.Core.Playback;
using MacroZ.Core.Recording;
using MacroZ.Windows;
using static MacroZ.Windows.NativeMethods;

namespace MacroZ.Tests;

/// <summary>
/// Gerçek SendInput / RegisterHotKey / kanca yolunu sınar. Kullanıcının masaüstünü etkilememek için yalnızca
/// F13–F24 ve değiştirici tuşlar gönderilir. "Fiziksel" basışlar, uygulama imzası taşımayan SendInput ile taklit edilir.
/// </summary>
[Collection("desktop")]
public sealed class WindowsInputTests : IDisposable
{
    private const int F13 = 0x7C, F20 = 0x83, F21 = 0x84, F22 = 0x85, F23 = 0x86;
    private readonly InputThread _thread = new();
    private readonly PlaybackEngine _engine;
    private readonly HighResolutionWaiter _waiter = new();
    private readonly GlobalHotkeys _hotkeys;
    private readonly ConcurrentQueue<HotkeyAction> _pressed = new();

    private readonly LossySender _sender = new();

    /// <summary>Yönetici yetkili pencere öndeyken olduğu gibi, istenen sayıda bırakmayı hata vermeden yutar.</summary>
    private sealed class LossySender : IInputSender
    {
        private readonly SendInputSender _inner = new();
        public volatile int Lost;
        public void KeyDown(int vk) => _inner.KeyDown(vk);
        public void KeyUp(int vk) { if (Lost > 0) Lost--; else _inner.KeyUp(vk); }
        public void MouseDown(MouseButtonKind b) => _inner.MouseDown(b);
        public void MouseUp(MouseButtonKind b) => _inner.MouseUp(b);
        public void MoveTo(int x, int y) => _inner.MoveTo(x, y);
        public void Wheel(int d) => _inner.Wheel(d);
    }

    private sealed class LateProbe(Func<IKeyStateProbe> source) : IKeyStateProbe
    {
        public bool IsDown(int vk) => source().IsDown(vk);
        public bool IsHeldByUser(int vk) => source().IsHeldByUser(vk);
    }

    public WindowsInputTests()
    {
        _engine = new PlaybackEngine(new HeldInputGuard(_sender, null, new LateProbe(() => _hotkeys!)), _waiter);
        _hotkeys = new GlobalHotkeys(_thread, () => _engine.IsActive) { KeepWatching = () => _engine.IsSettling };
        _engine.Settled += _hotkeys.Refresh;
        _engine.StateChanged += _hotkeys.Refresh;
        _hotkeys.Pressed += a =>
        {
            _pressed.Enqueue(a);
            if (a is HotkeyAction.Stop) _engine.RequestStop();
        };
    }

    public void Dispose()
    {
        _engine.Dispose();
        _hotkeys.Dispose();
        _thread.Dispose();
        _waiter.Dispose();
    }

    private static void Physical(int vk, bool down)
    {
        INPUT[] input = [new() { Type = INPUT_KEYBOARD, Data = { Keyboard = new() { Vk = (ushort)vk, Flags = down ? 0 : KEYEVENTF_KEYUP } } }];
        Assert.Equal(1u, SendInput(1, input, Marshal.SizeOf<INPUT>()));
    }

    /// <summary>
    /// Bilgisayarı kullanan kişi o an Alt+Tab vb. basıyorsa kısayol "Alt+F23" olur ve doğru biçimde yok sayılır; önce bırakılması beklenir.
    /// Makro değiştirici tuşu kendisi tutuyorsa <see cref="PressAndRelease"/> kullanılır.
    /// </summary>
    private static void Tap(int vk)
    {
        Wait.Until(() => !new[] { VirtualKeys.LShift, VirtualKeys.RShift, VirtualKeys.LControl, VirtualKeys.RControl, VirtualKeys.LAlt,
            VirtualKeys.RAlt, VirtualKeys.LWin, VirtualKeys.RWin }.Any(k => GetAsyncKeyState(k) < 0), 10_000);
        PressAndRelease(vk);
    }

    private static void PressAndRelease(int vk)
    {
        Physical(vk, true);
        Physical(vk, false);
    }

    private bool Start(params MacroStep[] steps)
    {
        _hotkeys.Enable();
        return _engine.TryStart(PlaybackPlan.FromMacro(new Macro { Steps = steps, Repeat = RepeatSettings.Infinite }));
    }

    [Fact]
    public void Registered_hotkey_fires_globally_while_idle()
    {
        Assert.Empty(_hotkeys.Apply([new(HotkeyAction.Start, new(F20))]));
        Tap(F20);
        Wait.Until(() => _pressed.Count == 1);
        Thread.Sleep(50);
        Assert.Single(_pressed);
    }

    [Fact]
    public void Hotkey_owned_by_someone_else_is_reported()
    {
        using var other = new InputThread();
        using var owner = new GlobalHotkeys(other, () => false);
        Assert.Empty(owner.Apply([new(HotkeyAction.Start, new(F21))]));
        Assert.Equal(F21, Assert.Single(_hotkeys.Apply([new(HotkeyAction.Start, new(F21))])).Gesture.Key);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void A_key_windows_still_reports_as_down_is_released_after_stopping(int lost)
    {
        _hotkeys.Apply([new(HotkeyAction.Stop, new(F22))]);
        Start(new MacroStep { Key = F13, Action = InputAction.Down, DelayMs = 60_000 });
        Wait.Until(() => GetAsyncKeyState(F13) < 0);
        _sender.Lost = lost;
        PressAndRelease(F22);
        Wait.Until(() => !_engine.IsActive);
        Wait.Until(() => GetAsyncKeyState(F13) >= 0 && !_engine.IsSettling);
        Assert.Equal(0, _sender.Lost);
    }

    [Fact]
    public void A_key_the_user_holds_stays_down_after_stopping()
    {
        Physical(F13, true);
        try
        {
            Start(new MacroStep { Key = F20, DelayMs = 10 });
            Physical(F13, true); // otomatik tekrar
            Thread.Sleep(60);
            _engine.RequestStop();
            Wait.Until(() => !_engine.IsActive && !_engine.IsSettling);
            Assert.True(GetAsyncKeyState(F13) < 0);
        }
        finally { Physical(F13, false); }
    }

    [Fact]
    public void Suspended_hotkeys_do_not_fire()
    {
        _hotkeys.Apply([new(HotkeyAction.Start, new(F20))]);
        _hotkeys.SetSuspended(true);
        Tap(F20);
        Thread.Sleep(100);
        Assert.Empty(_pressed);
        _hotkeys.SetSuspended(false);
        Tap(F20);
        Wait.Until(() => _pressed.Count == 1);
    }

    [Fact]
    public void Stop_works_while_the_macro_itself_holds_ctrl()
    {
        _hotkeys.Apply([new(HotkeyAction.Stop, new(F22))]);
        Assert.True(Start(
            new MacroStep { Key = VirtualKeys.LControl, Action = InputAction.Down },
            new MacroStep { Key = F13, DelayMs = 60_000 }));
        Wait.Until(() => _engine.Snapshot.Count == 2);
        Wait.Until(() => GetAsyncKeyState(VirtualKeys.LControl) < 0);

        var watch = Stopwatch.StartNew();
        PressAndRelease(F22);
        Wait.Until(() => !_engine.IsActive);
        Assert.True(watch.ElapsedMilliseconds < 200, $"{watch.ElapsedMilliseconds} ms");
        Wait.Until(() => GetAsyncKeyState(VirtualKeys.LControl) >= 0);
        Assert.Equal(PlaybackState.Stopped, _engine.Snapshot.State);
    }

    [Fact]
    public void Stop_responds_during_a_tight_infinite_loop()
    {
        _hotkeys.Apply([new(HotkeyAction.Stop, new(F22))]);
        for (var i = 0; i < 5; i++)
        {
            Assert.True(Start(new MacroStep { Key = F13 }));
            Thread.Sleep(100);
            var watch = Stopwatch.StartNew();
            PressAndRelease(F22);
            Wait.Until(() => !_engine.IsActive);
            Assert.True(watch.ElapsedMilliseconds < 200, $"{watch.ElapsedMilliseconds} ms");
        }
    }

    [Fact]
    public void Holding_the_hotkey_triggers_it_only_once()
    {
        _hotkeys.Apply([new(HotkeyAction.ToggleContinuous, new(F23))]);
        _hotkeys.Pressed += _ => { if (_engine.IsActive) _engine.RequestStop(); else Start(new MacroStep { Key = F13, DelayMs = 20 }); };
        Physical(F23, true);
        Wait.Until(() => _engine.IsActive);
        for (var i = 0; i < 10; i++) { Physical(F23, true); Thread.Sleep(20); } // otomatik tekrar
        Assert.True(_engine.IsActive);
        Physical(F23, false);
        Thread.Sleep(30);
        Tap(F23);
        Wait.Until(() => !_engine.IsActive);
        Assert.Equal(2, _pressed.Count);
    }

    [Fact]
    public void Holding_the_hotkey_to_stop_does_not_restart()
    {
        _hotkeys.Apply([new(HotkeyAction.ToggleContinuous, new(F23))]);
        _hotkeys.Pressed += _ => { if (_engine.IsActive) _engine.RequestStop(); else Start(new MacroStep { Key = F13, DelayMs = 20 }); };
        Tap(F23);
        Wait.Until(() => _engine.IsActive);
        Thread.Sleep(50);

        Physical(F23, true);
        Wait.Until(() => !_engine.IsActive);
        for (var i = 0; i < 15; i++) { Thread.Sleep(20); Physical(F23, true); }
        Assert.False(_engine.IsActive);
        Assert.Equal(2, _pressed.Count);
        Physical(F23, false);
        Thread.Sleep(50);

        Tap(F23);
        Wait.Until(() => _engine.IsActive); // bırakıldıktan sonra yeniden başlatılabilir
    }

    [Fact]
    public void Quick_taps_toggle_every_time()
    {
        _hotkeys.Apply([new(HotkeyAction.ToggleContinuous, new(F23))]);
        _hotkeys.Pressed += _ => { if (_engine.IsActive) _engine.RequestStop(); else Start(new MacroStep { Key = F13, DelayMs = 20 }); };
        for (var i = 1; i <= 10; i++)
        {
            Tap(F23); // bırakma, kanca kurulmadan önce gelir
            Wait.Until(() => _pressed.Count == i, 500);
            Wait.Until(() => _engine.IsActive == (i % 2 == 1), 500);
            Thread.Sleep(40);
        }
    }

    [Fact]
    public void Macro_keys_do_not_trigger_hotkeys()
    {
        _hotkeys.Apply([new(HotkeyAction.PauseResume, new(F23))]);
        Start(new MacroStep { Key = F23, DelayMs = 10 });
        Thread.Sleep(200);
        _engine.StopAndWait(TimeSpan.FromSeconds(1));
        Assert.Empty(_pressed);
    }

    [Fact]
    public void Cursor_reaches_the_exact_pixel_and_recorder_ignores_own_events()
    {
        GetCursorPos(out var original);
        var sender = new SendInputSender();
        var events = new ConcurrentQueue<MouseEvent>();
        using var hook = new MouseHookSource(_thread);
        hook.Start(events.Enqueue);
        try
        {
            foreach (var (x, y) in new[] { (0, 0), (1, 1), (333, 217), (801, 599) })
            {
                // Test sırasında kullanıcı fareyi oynatıyor olabilir; bu yüzden konum her denemede yeniden gönderilir.
                Wait.Until(() => { sender.MoveTo(x, y); return GetCursorPos(out var p) && p.X == x && p.Y == y; }, 2000);
            }
        }
        finally
        {
            sender.MoveTo(original.X, original.Y);
            hook.Stop();
        }
        Assert.DoesNotContain(events, e => (e.X, e.Y) == (333, 217));
    }

    [Theory]
    [InlineData(0, 0, 1920), InlineData(1919, 0, 1920), InlineData(-1, -2560, 4480), InlineData(3839, 0, 3840)]
    public void Normalized_coordinates_map_back_to_the_same_pixel(int value, int origin, int size) =>
        Assert.Equal(value, SendInputSender.Normalize(value, origin, size) * (long)size / 65536 + origin);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT point);
}
