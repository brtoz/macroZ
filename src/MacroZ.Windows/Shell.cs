using System.Runtime.InteropServices;
using Microsoft.Win32;
using static MacroZ.Windows.NativeMethods;

namespace MacroZ.Windows;

/// <summary>Oturum açılışında başlatma (HKCU Run; yönetici hakkı gerektirmez).</summary>
public static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "MacroZ";
    public const string TrayArgument = "--tray";

    /// <returns>Kayıt defterine yazılamazsa <c>false</c>.</returns>
    public static bool Apply(bool enabled, bool minimized, string executable)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled) key.SetValue(ValueName, $"\"{executable}\"{(minimized ? " " + TrayArgument : "")}");
            else key.DeleteValue(ValueName, throwOnMissingValue: false);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return false;
        }
    }
}

public static class KeyNames
{
    /// <summary>OEM tuşları için etkin klavye düzenindeki karakteri döndürür (ör. Türkçe Q'da "Ş").</summary>
    public static string? ResolveFromLayout(int vk)
    {
        var c = (char)(MapVirtualKey((uint)vk, 2 /* MAPVK_VK_TO_CHAR */) & 0x7FFF);
        return c > ' ' ? c.ToString() : null;
    }
}

public static class WindowTheme
{
    /// <summary>Yerel başlık çubuğunu uygulama temasına uydurur. Eski sürümler desteklemediği öznitelikleri yok sayar.</summary>
    public static void Apply(nint hwnd, bool dark, int captionColorRef)
    {
        DwmSetWindowAttribute(hwnd, 20 /* DWMWA_USE_IMMERSIVE_DARK_MODE */, dark ? 1 : 0, sizeof(int));
        DwmSetWindowAttribute(hwnd, 35 /* DWMWA_CAPTION_COLOR */, captionColorRef, sizeof(int));
    }

    public static void AllowOthersToTakeForeground() => AllowSetForegroundWindow(-1 /* ASFW_ANY */);

    public static void BringToFront(nint hwnd) => SetForegroundWindow(hwnd);
}

/// <summary>Bildirim alanı simgesi. Windows Forms bağımlılığından kaçınmak için doğrudan Shell API kullanır.</summary>
public sealed class TrayIcon : IDisposable
{
    private const int CallbackMessage = WM_APP + 1, WM_LBUTTONDBLCLK = 0x0203, WM_CONTEXTMENU = 0x007B;
    private const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2;

    private readonly nint _hwnd;
    private readonly int _taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
    private nint _icon;
    private string _tip = "";
    private bool _visible;

    public event Action? Activated;
    public event Action? MenuRequested;

    public TrayIcon(nint hwnd) => _hwnd = hwnd;

    public void Update(nint icon, string tip)
    {
        tip = tip.Length > 127 ? tip[..127] : tip;
        if (_visible && icon == _icon && tip == _tip) return;
        _icon = icon;
        _tip = tip;
        Show();
    }

    /// <summary>Saatin yanında kısa bir bildirim gösterir; tam ekran oyunları kesintiye uğratmaz.</summary>
    public void ShowMessage(string title, string text)
    {
        if (!_visible) return;
        var data = CreateData();
        data.Flags |= 0x10; // NIF_INFO
        data.InfoTitle = title.Length > 63 ? title[..63] : title;
        data.Info = text.Length > 255 ? text[..255] : text;
        data.InfoFlags = 0x4 | 0x80; // NIIF_USER (uygulama simgesi) | NIIF_RESPECT_QUIET_TIME
        Shell_NotifyIconW(NIM_MODIFY, data);
    }

    /// <summary>Sahibi olan pencerenin yordamından çağrılmalıdır.</summary>
    public void ProcessMessage(int message, nint lParam)
    {
        if (message == _taskbarCreated)
        {
            _visible = false; // Gezgin yeniden başladı, simge kayboldu
            Show();
        }
        else if (message == CallbackMessage)
        {
            switch ((int)lParam)
            {
                case WM_LBUTTONUP or WM_LBUTTONDBLCLK: Activated?.Invoke(); break;
                case WM_RBUTTONUP or WM_CONTEXTMENU: MenuRequested?.Invoke(); break;
            }
        }
    }

    public void Dispose()
    {
        if (_visible) Shell_NotifyIconW(NIM_DELETE, CreateData());
        _visible = false;
    }

    private void Show()
    {
        if (_icon == 0) return;
        var data = CreateData();
        if (_visible && Shell_NotifyIconW(NIM_MODIFY, data)) return;
        _visible = Shell_NotifyIconW(NIM_ADD, data);
    }

    private NOTIFYICONDATA CreateData() => new()
    {
        Size = Marshal.SizeOf<NOTIFYICONDATA>(),
        Hwnd = _hwnd,
        Id = 1,
        Flags = 0x1 | 0x2 | 0x4, // NIF_MESSAGE | NIF_ICON | NIF_TIP
        CallbackMessage = CallbackMessage,
        Icon = _icon,
        Tip = _tip,
        Info = "",
        InfoTitle = "",
    };
}
