using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using MacroZ.App.Controls;
using MacroZ.App.Infrastructure;
using MacroZ.App.ViewModels;
using MacroZ.App.Views;
using MacroZ.Core;
using MacroZ.Core.Models;
using MacroZ.Core.Playback;
using MacroZ.Core.Storage;
using MacroZ.Windows;

namespace MacroZ.App;

/// <summary>Bileşenleri kurar, birbirine bağlar ve güvenli kapanışı yönetir.</summary>
public partial class App(StartupOptions options, SingleInstance instance)
{
    private HeldInputJournal _journal = null!;
    private HeldInputGuard _input = null!;
    private HighResolutionWaiter _waiter = null!;
    private PlaybackEngine _engine = null!;
    private InputThread _inputThread = null!;
    private GlobalHotkeys _hotkeys = null!;
    private SettingsService _settings = null!;
    private MacroLibrary _library = null!;
    private MacroController _controller = null!;
    private NotifierViewModel _notifier = null!;
    private MainViewModel _main = null!;
    private MainWindow _window = null!;
    private TrayIcon _tray = null!;
    private System.Drawing.Icon? _iconIdle, _iconActive;
    private AppSettings _applied = null!;
    private bool _exiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Arayüz sade ve durağan: yazılımla çizmek ekran kartı sürücüsünü sürece yüklemez, belleği belirgin düşürür
        // ve makro bir oyunla birlikte çalışırken GPU kullanmaz.
        System.Windows.Media.RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        InstallCrashHandlers();
        VirtualKeys.LayoutNameResolver = KeyNames.ResolveFromLayout;

        if (!options.IsCustomDataFolder)
            LegacyData.Adopt(Path.Combine(Path.GetDirectoryName(options.DataFolder)!, LegacyData.FolderName), options.DataFolder);
        _settings = new SettingsService(Path.Combine(options.DataFolder, "settings.json"));
        _library = new MacroLibrary(Path.Combine(options.DataFolder, "macros"));
        _applied = _settings.Current;
        ApplyTheme();
        ApplyLanguage();

        _journal = new HeldInputJournal();
        _input = new HeldInputGuard(new SendInputSender(), _journal, new KeyStateProbe(() => _hotkeys));
        _waiter = new HighResolutionWaiter();
        _engine = new PlaybackEngine(_input, _waiter);
        _inputThread = new InputThread();
        _inputThread.UnhandledError += OnInputThreadError;
        _hotkeys = new GlobalHotkeys(_inputThread, () => _engine.IsActive) { KeepWatching = () => _engine.IsSettling };
        _engine.Settled += _hotkeys.Refresh;
        _controller = new MacroController(_settings, _library, _engine, new MouseHookSource(_inputThread), _hotkeys, _inputThread);
        _hotkeys.Pressed += _controller.HandleHotkey;
        _engine.StateChanged += EnsureWatchdog;
        _engine.StateChanged += WatchForeground;
        KeyCaptureButton.CapturingChanged += _hotkeys.SetSuspended;

        _notifier = new NotifierViewModel(Dispatcher);
        var services = new AppServices(_settings, _library, _engine, _controller, _hotkeys, new DialogService(() => _window), _notifier);
        _main = new MainViewModel(services, _notifier, Dispatcher);
        _window = new MainWindow(_main, _settings);
        MainWindow = _window;
        _window.ExitRequested += byMouse => Exit(byMouse);
        _window.HiddenToTray += OnHiddenToTray;
        _window.ApplyTheme();
        CreateTray();
        _main.Settings.RestartAsAdminRequested += RestartAsAdmin;

        _settings.Changed += () => Dispatcher.BeginInvoke(OnSettingsChanged);
        _settings.SaveFailed += OnSaveFailed;
        _library.SaveFailed += OnSaveFailed;
        _main.Status.PropertyChanged += (_, e) =>
        {
            if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(StatusViewModel.ActiveName)) UpdateTray();
        };
        SessionEnding += (_, _) => Shutdown(disposeOnly: true, trimLastClick: false);
        instance.Listen(
            show: () => Dispatcher.BeginInvoke(_window.ShowFromTray),
            exit: () => Dispatcher.BeginInvoke(() => Exit(byMouse: false)));

        if (!options.StartInTray && !_settings.Current.StartMinimized) _window.Show();
        _main.Hotkeys.ApplyAtStartup();

        // Uygulama taşındıysa başlangıç kaydı eski yolu göstermeye devam eder; her açılışta onarılır.
        if (_settings.Current.StartWithWindows && !options.IsCustomDataFolder && GetOwnExecutable() is { } path)
            AutoStart.Apply(true, _settings.Current.StartMinimized, path);
    }

    /// <param name="byMouse">Kayıt sürüyorsa, çıkış için yapılan son tıklamanın kayıttan atılıp atılmayacağı.</param>
    private new void Exit(bool byMouse)
    {
        if (_exiting) return;
        Shutdown(disposeOnly: false, trimLastClick: byMouse);
    }

    private void Shutdown(bool disposeOnly, bool trimLastClick)
    {
        if (!_exiting)
        {
            _exiting = true;
            // Önce makro durur ve basılı tuşlar bırakılır; sonra gerisi.
            _engine.Dispose();
            _window.CommitPendingEdit();
            _foregroundTimer?.Dispose();
            _controller.StopRecording(trimLastClick);
            _hotkeys.Dispose();
            _inputThread.Dispose();
            _settings.Dispose();
            _library.Dispose();
            _tray.Dispose();
            _waiter.Dispose();
            _journal.Dispose();
        }
        if (!disposeOnly) base.Shutdown();
    }

    // --- Görünüm ---------------------------------------------------------

    private void OnSettingsChanged()
    {
        if (_exiting) return;
        var previous = _applied;
        var current = _applied = _settings.Current;
        if (current.Theme != previous.Theme)
        {
            ApplyTheme();
            _window.ApplyTheme();
        }
        if (current.Language != previous.Language)
        {
            ApplyLanguage();
        }
        if ((current.StartWithWindows, current.StartMinimized) != (previous.StartWithWindows, previous.StartMinimized)
            && GetOwnExecutable() is { } path
            && !AutoStart.Apply(current.StartWithWindows, current.StartMinimized, path))
            _notifier.Notify(Loc.T("Notice.AutoStartFailed"), true);
    }

    private void ApplyTheme() => Resources.MergedDictionaries[0] =
        new ResourceDictionary { Source = new Uri($"/MacroZ;component/Themes/{_applied.Theme}.xaml", UriKind.Relative) };

    private void ApplyLanguage()
    {
        Resources.MergedDictionaries[1] = new ResourceDictionary { Source = Loc.GetDictionary(_applied.Language) };
        // Denetleyici bu adları giriş iş parçacığında okur; kaynaklara oradan erişilemeyeceği için şimdiden çözülür.
        _names = (Loc.T("Nav.AutoClicker"), Loc.T("Mouse.DefaultName"));
        if (_controller is not null) ApplyNames();
        Loc.RaiseChanged();
    }

    private (string AutoClicker, string Recording) _names;

    private void ApplyNames()
    {
        var names = _names;
        _controller.AutoClickerName = () => names.AutoClicker;
        _controller.RecordingName = () => names.Recording;
    }

    // --- Tepsi -----------------------------------------------------------

    private void CreateTray()
    {
        ApplyNames();
        var hwnd = new WindowInteropHelper(_window).EnsureHandle();
        _iconIdle = LoadIcon("MacroZ.ico");
        _iconActive = LoadIcon("MacroZ.Active.ico");
        _tray = new TrayIcon(hwnd);
        _tray.Activated += _window.ShowFromTray;
        _tray.MenuRequested += ShowTrayMenu;
        HwndSource.FromHwnd(hwnd)!.AddHook((nint _, int message, nint _, nint lParam, ref bool _) =>
        {
            _tray.ProcessMessage(message, lParam);
            return 0;
        });
        UpdateTray();
    }

    private static System.Drawing.Icon LoadIcon(string name)
    {
        using var stream = GetResourceStream(new Uri($"/MacroZ;component/Assets/{name}", UriKind.Relative)).Stream;
        return new System.Drawing.Icon(stream, 32, 32);
    }

    private void UpdateTray()
    {
        if (_exiting) return;
        var active = _main.Status.IsActive || _main.Status.IsRecording;
        _tray.Update((active ? _iconActive : _iconIdle)!.Handle, $"MacroZ – {_main.Status.StateText}\n{_main.Status.ActiveName}");
    }

    private void OnHiddenToTray()
    {
        if (_settings.Current.TrayHintShown) return;
        _settings.Update(s => s with { TrayHintShown = true });
        _tray.ShowMessage(Loc.T("Tray.HiddenTitle"), Loc.T("Tray.HiddenText"));
    }

    // --- Yönetici yetkili pencereler ---------------------------------------

    private Timer? _foregroundTimer;
    private int _isWatchingForeground;

    /// <summary>Oynatma sırasında saniyede bir, öndeki pencerenin girişi reddedip reddetmediğine bakar; oynatma başına bir kez uyarır.</summary>
    private void WatchForeground()
    {
        if (ForegroundWindow.IsSelfElevated) return;
        if (!_engine.IsActive)
        {
            Interlocked.Exchange(ref _isWatchingForeground, 0);
            _foregroundTimer?.Change(Timeout.Infinite, Timeout.Infinite);
            return;
        }
        if (Interlocked.Exchange(ref _isWatchingForeground, 1) == 1) return;
        _foregroundTimer ??= new Timer(_ =>
        {
            if (!_engine.IsActive || !ForegroundWindow.RejectsInput()) return;
            _foregroundTimer?.Change(Timeout.Infinite, Timeout.Infinite);
            Dispatcher.BeginInvoke(() =>
            {
                if (_exiting) return;
                _tray.ShowMessage(Loc.T("Admin.BlockedTitle"), Loc.T("Admin.BlockedText"));
                _notifier.Notify(Loc.T("Admin.BlockedText"), true);
            });
        });
        _foregroundTimer.Change(300, 1000);
    }

    private void RestartAsAdmin()
    {
        if (GetOwnExecutable() is not { } path) return;
        var start = new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true, Verb = "runas" };
        start.ArgumentList.Add("--wait-for");
        start.ArgumentList.Add(Environment.ProcessId.ToString());
        if (options.IsCustomDataFolder)
        {
            start.ArgumentList.Add("--data-dir");
            start.ArgumentList.Add(options.DataFolder);
        }
        try { System.Diagnostics.Process.Start(start)?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { return; } // kullanıcı Windows iznini vermedi
        Exit(byMouse: true);
    }

    private sealed class KeyStateProbe(Func<IKeyStateProbe> source) : IKeyStateProbe
    {
        public bool IsDown(int virtualKey) => source().IsDown(virtualKey);
        public bool IsHeldByUser(int virtualKey) => source().IsHeldByUser(virtualKey);
    }

    private void ShowTrayMenu()
    {
        var status = _main.Status;
        var menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        Add("Tray.Open", _window.ShowFromTray, true);
        Add("Common.Start", () => _controller.Start(useDelay: true), status.CanEdit);
        Add("Common.Stop", _controller.Stop, status.IsActive);
        Add("Tray.Exit", () => Exit(byMouse: true), true);
        // Menünün dışarı tıklanınca kapanması için sahibi olan pencere ön planda olmalıdır.
        WindowTheme.BringToFront(new WindowInteropHelper(_window).Handle);
        menu.IsOpen = true;

        void Add(string key, Action action, bool enabled)
        {
            var item = new MenuItem { Header = Loc.T(key), IsEnabled = enabled };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
    }

    // --- Hata yönetimi ---------------------------------------------------

    private void EnsureWatchdog()
    {
        if (_engine.IsActive && GetOwnExecutable() is { } path) _journal.EnsureWatchdog(path);
    }

    /// <summary>"dotnet MacroZ.dll" ile çalışırken ProcessPath dotnet.exe'dir; o durumda <c>null</c> döner.</summary>
    private static string? GetOwnExecutable() =>
        Environment.ProcessPath is { } path && !Path.GetFileName(path).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase) ? path : null;

    private void OnSaveFailed(Exception ex) => Dispatcher.BeginInvoke(() =>
        _notifier.Notify(Loc.T("Notice.SaveFailed", ex.Message), true));

    private void OnInputThreadError(Exception ex)
    {
        _engine.RequestStop();
        Dispatcher.BeginInvoke(() => _notifier.Notify(Loc.T("Notice.Error", ex.Message), true));
    }

    private void InstallCrashHandlers()
    {
        DispatcherUnhandledException += (_, e) =>
        {
            if (_window is not { IsLoaded: true }) return; // açılış hatası: normal çökme akışı
            _engine.RequestStop();
            LogError(e.Exception);
            _notifier.Notify(Loc.T("Notice.Error", e.Exception.Message), true);
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            _engine?.RequestStop();
            _input?.ReleaseAll();
            if (e.ExceptionObject is Exception ex) LogError(ex);
        };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => _input?.ReleaseAll();
    }

    private void LogError(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(options.DataFolder);
            File.WriteAllText(Path.Combine(options.DataFolder, "last-error.txt"), $"{DateTimeOffset.Now:u}\n{ex}");
        }
        catch (Exception io) when (io is IOException or UnauthorizedAccessException) { }
    }
}
