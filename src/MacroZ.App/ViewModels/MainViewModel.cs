using System.Windows.Threading;
using MacroZ.App.Infrastructure;
using MacroZ.Core;
using MacroZ.Core.Playback;

namespace MacroZ.App.ViewModels;

/// <summary>Kısa süreli bildirim şeridi.</summary>
public sealed class NotifierViewModel : ObservableObject, INotifier
{
    private readonly DispatcherTimer _timer;
    private string _message = "";
    private bool _isError, _isVisible, _isWindowVisible;

    public NotifierViewModel(Dispatcher dispatcher)
    {
        _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher);
        _timer.Tick += (_, _) => Dismiss();
        DismissCommand = new RelayCommand(Dismiss);
    }

    public RelayCommand DismissCommand { get; }
    public string Message { get => _message; private set => Set(ref _message, value); }
    public bool IsError { get => _isError; private set => Set(ref _isError, value); }
    public bool IsVisible { get => _isVisible; private set => Set(ref _isVisible, value); }

    public void Notify(string message, bool isError = false)
    {
        Message = message;
        IsError = isError;
        IsVisible = true;
        RestartTimer();
    }

    /// <summary>Pencere gizliyken gelen bildirim, kullanıcı pencereyi açana kadar bekletilir.</summary>
    public void SetWindowVisible(bool visible)
    {
        if (_isWindowVisible == visible) return;
        _isWindowVisible = visible;
        RestartTimer();
    }

    private void RestartTimer()
    {
        _timer.Stop();
        if (!_isWindowVisible || !IsVisible) return;
        _timer.Interval = TimeSpan.FromSeconds(IsError ? 8 : 3);
        _timer.Start();
    }

    private void Dismiss()
    {
        _timer.Stop();
        IsVisible = false;
    }
}

public sealed class MainViewModel : ObservableObject
{
    private readonly KeyboardMacroViewModel _keyboard;
    private readonly MouseRecorderViewModel _mouse;
    private PageViewModel _currentPage;

    public MainViewModel(AppServices services, NotifierViewModel notifier, Dispatcher dispatcher)
    {
        Notifier = notifier;
        Status = new StatusViewModel(services, dispatcher);
        Hotkeys = new HotkeysViewModel(services);
        var catalog = new CatalogViewModel(services, dispatcher);
        _keyboard = new KeyboardMacroViewModel(services, catalog, Status);
        _mouse = new MouseRecorderViewModel(services, catalog, Status);
        var library = new LibraryViewModel(services, catalog, Status);
        library.EditRequested += item => Open(item.IsKeyboard ? _keyboard : _mouse, item);
        library.NewKeyboardRequested += () =>
        {
            _keyboard.Create();
            CurrentPage = _keyboard;
        };
        Settings = new SettingsViewModel(services, Status, Hotkeys);
        Pages =
        [
            new DashboardViewModel(services, catalog, Status),
            new AutoClickerViewModel(services, Status, Hotkeys),
            _keyboard, _mouse, library,
            Settings,
        ];
        _currentPage = Pages[0];
        _currentPage.SetShown(true);

        services.Controller.NoticeRaised += (notice, detail) => dispatcher.BeginInvoke(() =>
            notifier.Notify(Loc.T("Notice." + notice, detail), notice != Notice.RecordingLimitReached));
        services.Controller.RecordingCompleted += macro => dispatcher.BeginInvoke(() =>
        {
            _mouse.ShowRecorded(macro.Id);
            CurrentPage = _mouse;
        });
        Status.PlaybackChanged += snapshot =>
        {
            if (snapshot is { State: PlaybackState.Stopped, Error: not null }) notifier.Notify(Loc.T("Notice.PlaybackError"), true);
        };
    }

    public NotifierViewModel Notifier { get; }
    public StatusViewModel Status { get; }
    public HotkeysViewModel Hotkeys { get; }
    public SettingsViewModel Settings { get; }
    public IReadOnlyList<PageViewModel> Pages { get; }

    public PageViewModel CurrentPage
    {
        get => _currentPage;
        set
        {
            var previous = _currentPage;
            if (value is null || !Set(ref _currentPage, value)) return;
            previous.SetShown(false);
            value.SetShown(true);
        }
    }

    private void Open(MacroPageViewModel page, MacroItemViewModel item)
    {
        page.Select(item.Id);
        CurrentPage = page;
    }
}
