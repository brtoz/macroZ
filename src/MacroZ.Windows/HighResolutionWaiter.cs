using System.Runtime.InteropServices;
using MacroZ.Core.Playback;

namespace MacroZ.Windows;

/// <summary>
/// Yüksek çözünürlüklü çekirdek zamanlayıcısı kullanır: sistem genelindeki zamanlayıcı sıklığını
/// yükseltmeden ve boşa döngü kurmadan ~1 ms hassasiyet sağlar (Windows 10 1803+).
/// </summary>
public sealed class HighResolutionWaiter : IPreciseWaiter, IDisposable
{
    private readonly TimerHandle? _timer;
    private readonly WaitHandle[] _handles = new WaitHandle[2];
    private readonly WaitHandleWaiter _fallback = new();

    public HighResolutionWaiter()
    {
        const uint highResolution = 0x2, access = 0x1F0003;
        var handle = NativeMethods.CreateWaitableTimerExW(0, null, highResolution, access);
        if (!handle.IsInvalid) _timer = new TimerHandle { SafeWaitHandle = handle };
    }

    public void Wait(WaitHandle wake, TimeSpan duration)
    {
        if (_timer is null || duration > TimeSpan.FromSeconds(1))
        {
            // Uzun beklemelerde hassasiyet gerekmez; son saniye yeniden hassas zamanlayıcıya düşer.
            _fallback.Wait(wake, _timer is null ? duration : duration - TimeSpan.FromMilliseconds(500));
            return;
        }
        if (!NativeMethods.SetWaitableTimer(_timer.SafeWaitHandle, -Math.Max(1, duration.Ticks), 0, 0, 0, false))
            throw new InvalidOperationException($"SetWaitableTimer failed ({Marshal.GetLastWin32Error()}).");
        _handles[0] = wake;
        _handles[1] = _timer;
        WaitHandle.WaitAny(_handles);
    }

    public void Dispose() => _timer?.Dispose();

    private sealed class TimerHandle : WaitHandle;
}
