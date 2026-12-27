using System.Diagnostics;
using System.Runtime.InteropServices;
using MacroZ.Core.Models;
using MacroZ.Core.Recording;
using static MacroZ.Windows.NativeMethods;

namespace MacroZ.Windows;

/// <summary>Fare olaylarını düşük seviyeli kancayla okur. Yalnızca kayıt sırasında kuruludur.</summary>
public sealed class MouseHookSource : IMouseEventSource, IDisposable
{
    private readonly InputThread _thread;
    private readonly HookProc _hookProc;
    private Action<MouseEvent>? _sink;
    private nint _hook;

    public MouseHookSource(InputThread thread)
    {
        _thread = thread;
        _hookProc = OnMouseHook;
    }

    public void Start(Action<MouseEvent> sink) => _thread.Invoke(() =>
    {
        if (_hook != 0) throw new InvalidOperationException("Mouse hook is already active.");
        _sink = sink;
        _hook = SetWindowsHookEx(WH_MOUSE_LL, _hookProc, GetModuleHandleW(null), 0);
        if (_hook == 0) throw new InvalidOperationException($"SetWindowsHookEx failed ({Marshal.GetLastWin32Error()}).");
    });

    public void Stop() => _thread.Invoke(() =>
    {
        if (_hook != 0) UnhookWindowsHookEx(_hook);
        _hook = 0;
        _sink = null;
    });

    public void Dispose() => Stop();

    private nint OnMouseHook(int code, nint wParam, nint lParam)
    {
        if (code == 0 && _sink is { } sink)
        {
            try
            {
                var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                if (data.ExtraInfo != SendInputSender.Signature && Translate((int)wParam, data) is { } e) sink(e);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { }
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    private static MouseEvent? Translate(int message, in MSLLHOOKSTRUCT data)
    {
        var (kind, button) = message switch
        {
            WM_MOUSEMOVE => (MouseEventKind.Move, MouseButtonKind.Left),
            WM_LBUTTONDOWN => (MouseEventKind.ButtonDown, MouseButtonKind.Left),
            WM_LBUTTONUP => (MouseEventKind.ButtonUp, MouseButtonKind.Left),
            WM_RBUTTONDOWN => (MouseEventKind.ButtonDown, MouseButtonKind.Right),
            WM_RBUTTONUP => (MouseEventKind.ButtonUp, MouseButtonKind.Right),
            WM_MBUTTONDOWN => (MouseEventKind.ButtonDown, MouseButtonKind.Middle),
            WM_MBUTTONUP => (MouseEventKind.ButtonUp, MouseButtonKind.Middle),
            WM_MOUSEWHEEL => (MouseEventKind.Wheel, MouseButtonKind.Middle),
            _ => ((MouseEventKind)255, default),
        };
        if ((byte)kind == 255) return null;
        var time = Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;
        return new MouseEvent(kind, data.Point.X, data.Point.Y, time, button, kind == MouseEventKind.Wheel ? data.MouseData >> 16 : 0);
    }
}
