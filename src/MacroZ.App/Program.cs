using System.IO;
using MacroZ.Windows;

namespace MacroZ.App;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Bekçi süreç WPF'i hiç yüklemez; bellek kullanımı düşük kalır.
        if (args is [HeldInputJournal.WatchdogArgument, ..]) return HeldInputJournal.RunWatchdog(args);

        if (GetValue(args, "--wait-for") is { } previous && int.TryParse(previous, out var pid)) WaitForExit(pid);

        using var instance = new SingleInstance();
        var exitRequested = args.Contains("--exit"); // kurucu, güncellemeden önce düzgün kapanış ister
        if (!instance.IsFirst)
        {
            instance.SignalFirst(exitRequested);
            return 0;
        }
        if (exitRequested) return 0;

        var dataFolder = GetOption(args, "--data-dir");
        var app = new App(new StartupOptions(
            StartInTray: args.Contains(AutoStart.TrayArgument),
            DataFolder: dataFolder ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MacroZ"),
            IsCustomDataFolder: dataFolder is not null), instance);
        app.InitializeComponent();
        return app.Run();
    }

    private static string? GetOption(string[] args, string name) =>
        GetValue(args, name) is { } value ? Path.GetFullPath(value) : null;

    private static string? GetValue(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    /// <summary>Yönetici olarak yeniden başlatılırken eski kopya kısayolları bırakana kadar beklenir.</summary>
    private static void WaitForExit(int pid)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(pid);
            process.WaitForExit(10_000);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }
}

public sealed record StartupOptions(bool StartInTray, string DataFolder, bool IsCustomDataFolder);
