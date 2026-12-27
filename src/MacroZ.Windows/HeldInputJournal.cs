using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using MacroZ.Core.Models;
using MacroZ.Core.Playback;

namespace MacroZ.Windows;

/// <summary>
/// Basılı tuşları paylaşılan bellekte tutar. İlk oynatmada hafif bir bekçi süreç başlatılır; ana süreç
/// zorla sonlandırılırsa bile bekçi bu kayda bakarak basılı kalan tuşları bırakır.
/// </summary>
public sealed class HeldInputJournal : IHeldInputJournal, IDisposable
{
    public const string WatchdogArgument = "--watchdog";
    private const int KeyCount = 256, ButtonCount = 3, Size = KeyCount + ButtonCount;

    private readonly string _name = $"Local\\MacroZ.Held.{Environment.ProcessId}.{Guid.NewGuid():N}";
    private readonly MemoryMappedFile _map;
    private readonly MemoryMappedViewAccessor _view;
    private int _watchdogStarted;

    public HeldInputJournal()
    {
        _map = MemoryMappedFile.CreateNew(_name, Size);
        _view = _map.CreateViewAccessor(0, Size);
    }

    public void SetKey(int virtualKey, bool held)
    {
        if (virtualKey is >= 0 and < KeyCount) _view.Write(virtualKey, held);
    }

    public void SetButton(MouseButtonKind button, bool held) => _view.Write(KeyCount + (int)button, held);

    /// <summary>Bekçiyi arka planda bir kez başlatır. Başlatılamaması oynatmayı engellemez.</summary>
    public void EnsureWatchdog(string executable)
    {
        if (Interlocked.Exchange(ref _watchdogStarted, 1) != 0) return;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                using var process = Process.Start(new ProcessStartInfo(executable)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    ArgumentList = { WatchdogArgument, Environment.ProcessId.ToString(), _name },
                });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                Interlocked.Exchange(ref _watchdogStarted, 0);
            }
        });
    }

    /// <summary>Bekçi sürecin gövdesi: ana süreç kapanana kadar uyur, sonra basılı kalanları bırakır.</summary>
    public static int RunWatchdog(string[] args)
    {
        if (args.Length != 3 || !int.TryParse(args[1], out var pid)) return 1;
        try
        {
            using var map = MemoryMappedFile.OpenExisting(args[2], MemoryMappedFileRights.Read);
            using var view = map.CreateViewAccessor(0, Size, MemoryMappedFileAccess.Read);
            try
            {
                using var parent = Process.GetProcessById(pid);
                parent.WaitForExit();
            }
            catch (ArgumentException) { } // zaten kapanmış

            var sender = new SendInputSender();
            for (var i = Size - 1; i >= 0; i--)
            {
                if (!view.ReadBoolean(i)) continue;
                try
                {
                    if (i >= KeyCount) sender.MouseUp((MouseButtonKind)(i - KeyCount));
                    else sender.KeyUp(i);
                }
                catch (InputBlockedException) { }
            }
            return 0;
        }
        catch (FileNotFoundException)
        {
            return 0; // ana süreç, bekçi bağlanmadan düzgünce kapandı
        }
    }

    public void Dispose()
    {
        _view.Dispose();
        _map.Dispose();
    }
}
