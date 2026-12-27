using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using Microsoft.Win32;

namespace MacroZ.Setup;

/// <summary>Yalnızca geçerli kullanıcı için kurar; yönetici hakkı istemez.</summary>
internal static class Installer
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\MacroZ";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ManifestName = "install-files.txt";

    public static string DefaultFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "MacroZ");

    private static string StartMenuShortcut => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Programs), "MacroZ.lnk");

    private static string DesktopShortcut => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "MacroZ.lnk");

    public static bool HasPayload => Assembly.GetExecutingAssembly().GetManifestResourceNames().Contains("payload.zip");

    public static void Install(string folder, bool desktopShortcut)
    {
        folder = Path.GetFullPath(folder);
        CloseRunningApp(folder);
        Directory.CreateDirectory(folder);
        RemoveInstalledFiles(folder); // eski sürümden kalan dosyalar karışmasın

        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip")!)
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
        {
            var files = zip.Entries.Where(e => e.Name.Length > 0).ToList();
            // Kaldırıcı yalnızca bu listedeki dosyaları siler; klasördeki başka hiçbir şeye dokunmaz.
            File.WriteAllLines(Path.Combine(folder, ManifestName), files.Select(e => e.Name));
            foreach (var entry in files)
            {
                using var source = entry.Open();
                using var target = File.Create(Path.Combine(folder, entry.Name));
                source.CopyTo(target);
            }
        }

        var exe = Path.Combine(folder, "MacroZ.exe");
        CreateShortcut(StartMenuShortcut, exe);
        if (desktopShortcut) CreateShortcut(DesktopShortcut, exe);

        var version = FileVersionInfo.GetVersionInfo(exe).FileVersion ?? "";
        var size = new DirectoryInfo(folder).EnumerateFiles().Sum(f => f.Length) / 1024;
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey)!;
        key.SetValue("DisplayName", "MacroZ");
        key.SetValue("DisplayVersion", version);
        key.SetValue("DisplayIcon", exe);
        key.SetValue("Publisher", "MacroZ");
        key.SetValue("InstallLocation", folder);
        key.SetValue("UninstallString", $"\"{Path.Combine(folder, "Uninstall.exe")}\"");
        key.SetValue("QuietUninstallString", $"\"{Path.Combine(folder, "Uninstall.exe")}\" /S");
        key.SetValue("EstimatedSize", (int)size, RegistryValueKind.DWord);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    /// <summary>Kullanıcının makroları ve ayarları (%AppData%\MacroZ) bilerek korunur.</summary>
    public static void Uninstall(string folder)
    {
        CloseRunningApp(folder);
        RemoveInstalledFiles(folder);
        if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        DeleteShortcut(StartMenuShortcut, folder);
        DeleteShortcut(DesktopShortcut, folder);
        using (var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true))
        {
            if (run?.GetValue("MacroZ") is string command && command.IndexOf(folder, StringComparison.OrdinalIgnoreCase) >= 0)
                run.DeleteValue("MacroZ", throwOnMissingValue: false);
        }
        using (var key = Registry.CurrentUser.OpenSubKey(UninstallKey))
        {
            if (!string.Equals(key?.GetValue("InstallLocation") as string, folder, StringComparison.OrdinalIgnoreCase)) return;
        }
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
    }

    private static void RemoveInstalledFiles(string folder)
    {
        var manifest = Path.Combine(folder, ManifestName);
        if (!File.Exists(manifest)) return;
        foreach (var name in File.ReadAllLines(manifest).Where(n => n.Length > 0 && Path.GetFileName(n) == n))
            DeleteWithRetry(Path.Combine(folder, name));
        DeleteWithRetry(manifest);
    }

    private static void DeleteWithRetry(string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                File.Delete(path);
                return;
            }
            catch (Exception ex) when (attempt < 20 && (ex is IOException || ex is UnauthorizedAccessException))
            {
                System.Threading.Thread.Sleep(150);
            }
        }
    }

    /// <summary>Uygulamadan düzgünce kapanmasını ister ki çalışan makro durup basılı tuşlar bırakılsın.</summary>
    private static void CloseRunningApp(string folder)
    {
        var exe = Path.Combine(folder, "MacroZ.exe");
        if (!File.Exists(exe)) return;
        using (var request = Process.Start(new ProcessStartInfo(exe, "--exit") { UseShellExecute = false }))
            request?.WaitForExit(5000);

        for (var i = 0; i < 40; i++)
        {
            if (!IsLocked(exe)) return;
            System.Threading.Thread.Sleep(150);
        }
        throw new IOException("MacroZ hâlâ çalışıyor. Uygulamayı kapatıp yeniden deneyin.");
    }

    private static bool IsLocked(string path)
    {
        try
        {
            using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }

    private static void CreateShortcut(string path, string target)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell")!;
        var shell = Activator.CreateInstance(type)!;
        var shortcut = type.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { path })!;
        void Set(string name, object value) => shortcut.GetType().InvokeMember(name, BindingFlags.SetProperty, null, shortcut, new[] { value });
        Set("TargetPath", target);
        Set("WorkingDirectory", Path.GetDirectoryName(target)!);
        Set("Description", "MacroZ – makro ve otomatik tıklama");
        shortcut.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
    }

    /// <summary>Yalnızca bu kuruluma ait kısayolu siler.</summary>
    private static void DeleteShortcut(string path, string folder)
    {
        if (!File.Exists(path)) return;
        var type = Type.GetTypeFromProgID("WScript.Shell")!;
        var shortcut = type.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, Activator.CreateInstance(type), new object[] { path })!;
        var target = shortcut.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, shortcut, null) as string ?? "";
        if (target.StartsWith(folder, StringComparison.OrdinalIgnoreCase)) File.Delete(path);
    }
}
