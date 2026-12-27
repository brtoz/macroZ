using System.Windows.Threading;
using MacroZ.App.Infrastructure;
using MacroZ.Core.Hotkeys;
using MacroZ.Core.Models;
using MacroZ.Core.Playback;

namespace MacroZ.App.ViewModels;

/// <summary>Motorun durumunu tüm sayfalara tek yerden sunar.</summary>
public sealed class StatusViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly DispatcherTimer _timer;
    private PlaybackSnapshot _snapshot;
    private bool _isRecording;
    private bool _isVisible;

    public StatusViewModel(AppServices services, Dispatcher dispatcher)
    {
        _services = services;
        _snapshot = services.Engine.Snapshot;
        // Sayaç yalnızca bir şey çalışırken ve pencere görünürken yoklanır; boştayken CPU kullanılmaz.
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) => Refresh(), dispatcher);
        _timer.Stop();

        services.Engine.StateChanged += () => dispatcher.BeginInvoke(() =>
        {
            OnStateChanged();
            PlaybackChanged?.Invoke(_snapshot);
        });
        services.Controller.RecordingChanged += () => dispatcher.BeginInvoke(OnStateChanged);
        services.Settings.Changed += () => dispatcher.BeginInvoke(RaiseSettings);
        services.Library.Changed += () => dispatcher.BeginInvoke(() => Raise(nameof(ActiveName)));
        Loc.Changed += RaiseAll;

        StartCommand = new RelayCommand(() => services.Controller.Start(useDelay: true), () => !IsActive && !IsRecording);
        StopCommand = new RelayCommand(services.Controller.Stop, () => IsActive);
        PauseCommand = new RelayCommand(services.Controller.TogglePause,
            () => State is PlaybackState.Running or PlaybackState.Paused);
    }

    /// <summary>Oynatma durumu değişince, arayüz iş parçacığında tetiklenir (kayıt değişikliklerinde değil).</summary>
    public event Action<PlaybackSnapshot>? PlaybackChanged;

    public RelayCommand StartCommand { get; }
    public RelayCommand StopCommand { get; }
    public RelayCommand PauseCommand { get; }

    public PlaybackState State => _snapshot.State;
    public bool IsActive => _snapshot.IsActive;
    public bool IsPaused => State == PlaybackState.Paused;
    public bool IsRecording => _isRecording;
    public bool CanEdit => !IsActive && !IsRecording;
    public bool IsContinuous => IsActive && _snapshot.IsContinuous;
    public string StateText => Loc.T(IsRecording ? "State.Recording" : "State." + State);
    public string PauseText => Loc.T(IsPaused ? "Common.Resume" : "Common.Pause");
    public string CountText => _snapshot.Count.ToString("N0");
    public string ElapsedText => _snapshot.Elapsed.TotalHours >= 1
        ? $"{(long)_snapshot.Elapsed.TotalHours}:{_snapshot.Elapsed:mm\\:ss}"
        : _snapshot.Elapsed.ToString(@"mm\:ss\.f");
    public int RecordedCount => _services.Controller.RecordedCount;

    /// <summary>Çalışırken çalışan makronun, boştayken kısayolun başlatacağı makronun adı.</summary>
    public string ActiveName => IsActive ? _snapshot.Name
        : _services.Settings.Current.ActiveMacroId == Guid.Empty ? Loc.T("Nav.AutoClicker")
        : _services.Library.Get(_services.Settings.Current.ActiveMacroId)?.Name ?? Loc.T("Common.NoActive");

    public string StartKey => GetHint(HotkeyAction.ToggleContinuous) ?? GetHint(HotkeyAction.Start) ?? "";
    public string StopKey => GetHint(HotkeyAction.Stop) ?? "";
    public string PauseKey => GetHint(HotkeyAction.PauseResume) ?? "";
    public string EmergencyKey => GetHint(HotkeyAction.EmergencyStop) ?? "";
    public string RecordStartKey => GetHint(HotkeyAction.RecordStart) ?? "";
    public string RecordStopKey => GetHint(HotkeyAction.RecordStop) ?? "";

    /// <summary>Pencere gizliyken sayaç yoklaması durdurulur.</summary>
    public void SetVisible(bool visible)
    {
        _isVisible = visible;
        UpdateTimer();
        if (visible) Refresh();
    }

    private string? GetHint(HotkeyAction action)
    {
        var settings = _services.Settings.Current;
        if (action == HotkeyAction.ToggleContinuous && !settings.ContinuousToggle.Enabled) return null;
        return settings.Hotkeys.TryGetValue(action, out var gesture) ? gesture.ToString() : null;
    }

    private void OnStateChanged()
    {
        _snapshot = _services.Engine.Snapshot;
        _isRecording = _services.Controller.IsRecording;
        UpdateTimer();
        RaiseAll();
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    private void Refresh()
    {
        _snapshot = _services.Engine.Snapshot;
        Raise(nameof(CountText));
        Raise(nameof(ElapsedText));
        Raise(nameof(RecordedCount));
    }

    private void UpdateTimer() => _timer.IsEnabled = _isVisible && (IsActive || IsRecording);

    private void RaiseSettings()
    {
        Raise(nameof(ActiveName));
        Raise(nameof(StartKey));
        Raise(nameof(StopKey));
        Raise(nameof(PauseKey));
        Raise(nameof(EmergencyKey));
        Raise(nameof(RecordStartKey));
        Raise(nameof(RecordStopKey));
    }
}
