using System.Runtime.InteropServices;
using static MacroZ.Windows.NativeMethods;

namespace MacroZ.Windows;

/// <summary>
/// Windows, normal yetkili bir uygulamanın yönetici olarak çalışan pencereye gönderdiği tuşları sessizce atar.
/// Kullanıcıya nedenini söyleyebilmek için öndeki pencerenin yetkisi denetlenir.
/// </summary>
public static class ForegroundWindow
{
    /// <summary>Bu uygulama yönetici olarak mı çalışıyor?</summary>
    public static bool IsSelfElevated { get; } = Environment.IsPrivilegedProcess;

    /// <summary>Öndeki pencere bu uygulamadan gelen girişi reddediyorsa <c>true</c>.</summary>
    public static bool RejectsInput()
    {
        if (IsSelfElevated) return false;
        GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
        if (pid == 0) return false;
        var process = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (process == 0) return false; // korumalı süreç; kesin bilgi yoksa kullanıcıyı yanlış yönlendirme
        try
        {
            // Yükseltilmiş bir sürecin belirteci, yükseltilmemiş bir süreçten açılamaz veya "elevated" bildirir.
            if (!OpenProcessToken(process, 0x8 /* TOKEN_QUERY */, out var token))
                return Marshal.GetLastWin32Error() == 5 /* ERROR_ACCESS_DENIED */;
            try { return GetTokenInformation(token, 20 /* TokenElevation */, out var elevated, sizeof(int), out _) && elevated != 0; }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(process); }
    }
}
