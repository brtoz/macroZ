using System.Runtime.InteropServices;
using MacroZ.Core.Models;
using MacroZ.Core.Playback;
using static MacroZ.Windows.NativeMethods;

namespace MacroZ.Windows;

public sealed class SendInputSender : IInputSender
{
    /// <summary>Uygulamanın kendi gönderdiği olayları tanımak için dwExtraInfo'ya konan imza.</summary>
    internal const nint Signature = 0x4D58_0001;

    private static readonly int InputSize = Marshal.SizeOf<INPUT>();

    // Tek iş parçacığı kullanır (HeldInputGuard kilidi altında); her olayda dizi ayırmamak için paylaşılır.
    private readonly INPUT[] _buffer = new INPUT[1];

    public void KeyDown(int virtualKey) => SendKey(virtualKey, 0);

    public void KeyUp(int virtualKey) => SendKey(virtualKey, KEYEVENTF_KEYUP);

    public void MouseDown(MouseButtonKind button) => SendMouse(ToPhysical(button) switch
    {
        MouseButtonKind.Left => MOUSEEVENTF_LEFTDOWN,
        MouseButtonKind.Right => MOUSEEVENTF_RIGHTDOWN,
        _ => MOUSEEVENTF_MIDDLEDOWN,
    });

    public void MouseUp(MouseButtonKind button) => SendMouse(ToPhysical(button) switch
    {
        MouseButtonKind.Left => MOUSEEVENTF_LEFTUP,
        MouseButtonKind.Right => MOUSEEVENTF_RIGHTUP,
        _ => MOUSEEVENTF_MIDDLEUP,
    });

    public void Wheel(int delta) => SendMouse(MOUSEEVENTF_WHEEL, data: delta);

    public void MoveTo(int x, int y)
    {
        // Çok monitörlü masaüstünün tamamı 0..65535 aralığına eşlenir; piksel merkezine nişan alınır.
        var nx = Normalize(x, GetSystemMetrics(SM_XVIRTUALSCREEN), GetSystemMetrics(SM_CXVIRTUALSCREEN));
        var ny = Normalize(y, GetSystemMetrics(SM_YVIRTUALSCREEN), GetSystemMetrics(SM_CYVIRTUALSCREEN));
        SendMouse(MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK, nx, ny);
    }

    internal static int Normalize(int value, int origin, int size)
    {
        if (size <= 0) return 0;
        long offset = Math.Clamp(value - origin, 0, size - 1);
        return (int)((offset * 65536 + 32768) / size);
    }

    /// <summary>"Sol tık" her zaman birincil düğmedir; Windows'ta düğmeler takas edilmişse karşılığı gönderilir.</summary>
    private static MouseButtonKind ToPhysical(MouseButtonKind button) =>
        button == MouseButtonKind.Middle || GetSystemMetrics(SM_SWAPBUTTON) == 0 ? button
        : button == MouseButtonKind.Left ? MouseButtonKind.Right : MouseButtonKind.Left;

    private void SendKey(int vk, uint flags)
    {
        // Hem sanal tuş hem tarama kodu gönderilir: klasik uygulamalar ilkini, oyunlar ikincisini okur.
        var scan = MapVirtualKey((uint)vk, 4 /* MAPVK_VK_TO_VSC_EX */);
        if (IsExtended(vk) || (scan & 0xFF00) == 0xE000) flags |= KEYEVENTF_EXTENDEDKEY;
        _buffer[0] = new INPUT
        {
            Type = INPUT_KEYBOARD,
            Data = { Keyboard = new KEYBDINPUT { Vk = (ushort)vk, Scan = (ushort)(scan & 0xFF), Flags = flags, ExtraInfo = Signature } },
        };
        Send();
    }

    private static bool IsExtended(int vk) => vk is
        (>= 0x21 and <= 0x28) or 0x2C or 0x2D or 0x2E or VirtualKeys.LWin or VirtualKeys.RWin or 0x5D or 0x6F or 0x90
        or VirtualKeys.RControl or VirtualKeys.RAlt or (>= 0xA6 and <= 0xB7);

    private void SendMouse(uint flags, int x = 0, int y = 0, int data = 0)
    {
        _buffer[0] = new INPUT
        {
            Type = INPUT_MOUSE,
            Data = { Mouse = new MOUSEINPUT { X = x, Y = y, MouseData = data, Flags = flags, ExtraInfo = Signature } },
        };
        Send();
    }

    private void Send()
    {
        // 0 dönerse giriş engellenmiştir: kilit ekranı veya UAC güvenli masaüstü öndedir.
        if (SendInput(1, _buffer, InputSize) != 1)
            throw new InputBlockedException($"SendInput failed (Win32 error {Marshal.GetLastWin32Error()}).");
    }
}
