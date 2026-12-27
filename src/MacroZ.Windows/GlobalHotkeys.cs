using System.Runtime.InteropServices;
using MacroZ.Core;
using MacroZ.Core.Hotkeys;
using MacroZ.Core.Models;
using MacroZ.Core.Playback;
using static MacroZ.Windows.NativeMethods;

namespace MacroZ.Windows;

/// <summary>
/// Sistem genelindeki kısayollar. İki tamamlayıcı yol kullanır:
/// <list type="bullet">
/// <item>RegisterHotKey: her zaman etkindir ve boştayken hiçbir maliyeti yoktur.</item>
/// <item>Düşük seviyeli klavye kancası: yalnızca oynatma sırasında kuruludur. RegisterHotKey, makro Ctrl'yi basılı
/// tutarken F7'yi "Ctrl+F7" sanıp kaçırır; kanca makronun gönderdiği tuşları ayırt ettiği için kaçırmaz.</item>
/// </list>
/// Tüm durum giriş iş parçacığına aittir.
/// </summary>
public sealed class GlobalHotkeys : IPlaybackHotkeyGuard, IKeyStateProbe, IDisposable
{
    /// <summary>Bırakma olayı kaçırılmış bir tuşun yeni basış sayılması için gereken sessizlik (otomatik tekrar en çok ~1 sn'dir).</summary>
    private const long StalePressMs = 1100;
    private const long OwnEchoMs = 50;

    private readonly InputThread _thread;
    private readonly Func<bool> _isPlaying;
    private readonly HookProc _hookProc; // çöp toplayıcıya karşı canlı tutulur
    private readonly Dictionary<int, HotkeyAction> _registered = [];
    private readonly Dictionary<int, long> _ownKeyDown = [];
    private readonly Dictionary<int, long> _swallowed = []; // basışı kancada tüketilen tuşlar ve son görülme zamanı
    private readonly HashSet<int> _modifiersDown = [];
    private readonly bool[] _userHeld = new bool[256]; // kanca kuruluyken izlenir; motor iş parçacığı da okur
    private IReadOnlyList<HotkeyBinding> _bindings = [];
    private bool _suspended;
    private nint _hook;

    /// <summary>Oynatma bittikten sonra da kancanın kalması gerekiyorsa <c>true</c> döner (tuşların bırakıldığı doğrulanırken).</summary>
    public Func<bool> KeepWatching { get; init; } = () => false;

    bool IKeyStateProbe.IsDown(int virtualKey) => GetAsyncKeyState(virtualKey) < 0;

    bool IKeyStateProbe.IsHeldByUser(int virtualKey) => Volatile.Read(ref _userHeld[virtualKey & 0xFF]);

    /// <summary>Giriş iş parçacığında tetiklenir.</summary>
    public event Action<HotkeyAction>? Pressed;

    public GlobalHotkeys(InputThread thread, Func<bool> isPlaying)
    {
        _thread = thread;
        _isPlaying = isPlaying;
        _hookProc = OnKeyboardHook;
        _thread.HotkeyMessage += OnHotkeyMessage;
    }

    /// <summary>Kısayolları değiştirir ve başka bir uygulamanın elinde olduğu için kaydedilemeyenleri döndürür.</summary>
    public IReadOnlyList<HotkeyBinding> Apply(IReadOnlyList<HotkeyBinding> bindings)
    {
        List<HotkeyBinding> failed = [];
        _thread.Invoke(() =>
        {
            _bindings = bindings;
            failed = Register();
        });
        return failed;
    }

    /// <summary>Kullanıcı yeni bir tuş atarken mevcut kısayolların tetiklenmesini önler.</summary>
    public void SetSuspended(bool suspended) => _thread.Invoke(() =>
    {
        if (_suspended == suspended) return;
        _suspended = suspended;
        Register();
    });

    public void Enable() => _thread.Invoke(InstallHook);

    public void Refresh() => _thread.Post(() =>
    {
        if (_isPlaying()) InstallHook();
        // Durduran tuş hâlâ basılıysa kanca kalır: otomatik tekrarı RegisterHotKey'e ulaşıp makroyu yeniden başlatmasın.
        else if (_swallowed.Count == 0 && !KeepWatching()) RemoveHook();
    });

    public void Dispose()
    {
        _thread.HotkeyMessage -= OnHotkeyMessage;
        _thread.Invoke(() =>
        {
            RemoveHook();
            UnregisterAll();
        });
    }

    private List<HotkeyBinding> Register()
    {
        UnregisterAll();
        var failed = new List<HotkeyBinding>();
        if (_suspended) return failed;
        foreach (var binding in _bindings)
        {
            var id = (int)binding.Action + 1;
            if (RegisterHotKey(0, id, (uint)binding.Gesture.Modifiers | MOD_NOREPEAT, (uint)binding.Gesture.Key))
                _registered[id] = binding.Action;
            else
                failed.Add(binding);
        }
        return failed;
    }

    private void UnregisterAll()
    {
        foreach (var id in _registered.Keys) UnregisterHotKey(0, id);
        _registered.Clear();
    }

    private void OnHotkeyMessage(int id)
    {
        if (_suspended || !_registered.TryGetValue(id, out var action)) return;
        var key = _bindings.First(b => b.Action == action).Gesture.Key;
        var now = Environment.TickCount64;
        if (_ownKeyDown.TryGetValue(key, out var own) && now - own < OwnEchoMs) return; // makronun kendi tuşu
        Pressed?.Invoke(action);
    }

    private void InstallHook()
    {
        if (_hook != 0) return;

        _modifiersDown.Clear();
        _ownKeyDown.Clear();
        for (var vk = 8; vk < _userHeld.Length; vk++) Volatile.Write(ref _userHeld[vk], GetAsyncKeyState(vk) < 0);
        int[] modifiers = [VirtualKeys.LShift, VirtualKeys.RShift, VirtualKeys.LControl, VirtualKeys.RControl,
            VirtualKeys.LAlt, VirtualKeys.RAlt, VirtualKeys.LWin, VirtualKeys.RWin];
        foreach (var vk in modifiers)
            if (GetAsyncKeyState(vk) < 0) _modifiersDown.Add(vk);

        // Kurulamazsa RegisterHotKey yolu çalışmaya devam eder.
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _hookProc, GetModuleHandleW(null), 0);
    }

    private void RemoveHook()
    {
        if (_hook == 0) return;
        UnhookWindowsHookEx(_hook);
        _hook = 0;
        _swallowed.Clear();
    }

    private nint OnKeyboardHook(int code, nint wParam, nint lParam)
    {
        if (code == 0)
        {
            try
            {
                var data = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                if (OnKey(data.VkCode, (int)wParam is WM_KEYDOWN or WM_SYSKEYDOWN, data.ExtraInfo == SendInputSender.Signature))
                    return 1;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Yönetilmeyen koda istisna sızdırmak süreci çökertir; tuş normal yoluna devam etsin.
            }
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    /// <returns>Tuş kısayol olarak tüketildiyse <c>true</c>.</returns>
    private bool OnKey(int vk, bool down, bool own)
    {
        var now = Environment.TickCount64;
        if (own)
        {
            if (down) _ownKeyDown[vk] = now;
            return false;
        }
        Volatile.Write(ref _userHeld[vk & 0xFF], down);

        if (VirtualKeys.IsModifier(vk))
        {
            if (down) _modifiersDown.Add(vk);
            else _modifiersDown.Remove(vk);
            return false;
        }

        if (!down)
        {
            if (!_swallowed.Remove(vk)) return false; // yalnızca basışı tüketilen tuşun bırakması da tüketilir
            if (!_isPlaying()) Refresh();
            return true;
        }

        // Otomatik tekrar yeni basış sayılmaz. Kancada tüketilen tuşlar sisteme basılı görünmediğinden ayrıca izlenir;
        // diğerleri (ör. RegisterHotKey ile oynatmayı başlatan tuş) için sistemin bu olaydan önceki durumu yeterlidir.
        if (_swallowed.TryGetValue(vk, out var last) && now - last < StalePressMs)
        {
            _swallowed[vk] = now;
            return true;
        }
        if (!_isPlaying())
        {
            // Oynatma bitti, kanca yalnızca bir bırakma bekliyordu. Boştayken kısayollar RegisterHotKey'e aittir.
            foreach (var (key, seen) in _swallowed.ToArray())
                if (key == vk || now - seen >= StalePressMs) _swallowed.Remove(key);
            Refresh();
            return false;
        }
        var held = KeyModifiers.None;
        foreach (var modifier in _modifiersDown) held |= VirtualKeys.ToModifier(modifier);
        if (HotkeyRules.MatchDuringPlayback(_bindings, vk, held) is not { } match) return false;
        if (GetAsyncKeyState(vk) < 0) return true; // iletilirse RegisterHotKey tekrarı ikinci kez tetikleyebilir

        _swallowed[vk] = now;
        // Kancadan hızlı dönmek için asıl iş, bu iş parçacığının kuyruğunda hemen ardından çalışır.
        if (match.Action is HotkeyAction.Stop or HotkeyAction.EmergencyStop or HotkeyAction.ToggleContinuous or HotkeyAction.PauseResume)
            Pressed?.Invoke(match.Action);
        else
            _thread.Post(() => Pressed?.Invoke(match.Action));
        return true;
    }
}
