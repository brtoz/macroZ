using MacroZ.Core.Hotkeys;
using MacroZ.Core.Models;
using MacroZ.Core.Playback;
using MacroZ.Core.Recording;
using MacroZ.Core.Storage;

namespace MacroZ.Core;

public enum Notice
{
    NoActiveMacro, EmptyMacro, MacroSendsHotkey, StopRecordingFirst, StopPlaybackFirst, RecordingLimitReached, RecordingEmpty, RecordingFailed,
}

/// <summary>İşleri tek bir giriş iş parçacığında sırayla çalıştırır; başlatma ve kayıt durumu bu sayede kilitsiz tutarlıdır.</summary>
public interface IInputDispatcher
{
    /// <summary>Giriş iş parçacığından çağrılırsa doğrudan, aksi hâlde orada çalıştırıp bitmesini bekler.</summary>
    void Invoke(Action action);
}

/// <summary>Oynatma sırasında kısayolların, makronun bastığı tuşlardan etkilenmeden çalışmasını sağlar.</summary>
public interface IPlaybackHotkeyGuard
{
    /// <summary>Dönmeden önce korumayı etkinleştirir.</summary>
    void Enable();

    /// <summary>Korumanın oynatma durumuna göre yeniden değerlendirilmesini ister; engellemez.</summary>
    void Refresh();
}

/// <summary>
/// Kısayolları, motoru, kaydediciyi ve kitaplığı bir araya getirir. Arayüzden bağımsızdır:
/// kısayollar arayüz iş parçacığı meşgulken bile burada, kısayol iş parçacığında işlenir.
/// </summary>
public sealed class MacroController
{
    private readonly SettingsService _settings;
    private readonly MacroLibrary _library;
    private readonly PlaybackEngine _engine;
    private readonly IMouseEventSource _mouse;
    private readonly IPlaybackHotkeyGuard _guard;
    private readonly IInputDispatcher _dispatcher;
    private volatile MouseRecording? _recording; // yalnızca giriş iş parçacığında yazılır

    public MacroController(SettingsService settings, MacroLibrary library, PlaybackEngine engine,
        IMouseEventSource mouse, IPlaybackHotkeyGuard guard, IInputDispatcher dispatcher)
    {
        _settings = settings;
        _library = library;
        _engine = engine;
        _mouse = mouse;
        _guard = guard;
        _dispatcher = dispatcher;
        _engine.StateChanged += () => _guard.Refresh();
    }

    /// <summary>Kullanıcıya gösterilecek uyarı; ikinci değer varsa ayrıntıdır (ör. kısayol adı).</summary>
    public event Action<Notice, string?>? NoticeRaised;
    public event Action? RecordingChanged;
    public event Action<Macro>? RecordingCompleted;

    /// <summary>Kaydedilen makroya verilecek ad (arayüz dilinde).</summary>
    public Func<string> RecordingName { get; set; } = () => "Fare Kaydı";

    /// <summary>Auto Clicker'ın durum ekranında görünecek adı.</summary>
    public Func<string> AutoClickerName { get; set; } = () => "Auto Clicker";

    public bool IsRecording => _recording is not null;

    public int RecordedCount => _recording?.Count ?? 0;

    public void HandleHotkey(HotkeyAction action)
    {
        switch (action)
        {
            // Durdurma yolları hiçbir kilide veya kuyruğa takılmadan doğrudan motora gider.
            case HotkeyAction.Stop: _engine.RequestStop(); break;
            case HotkeyAction.EmergencyStop:
                _engine.RequestStop();
                StopRecording(fromButton: false);
                break;
            case HotkeyAction.PauseResume: _engine.TogglePause(); break;
            case HotkeyAction.ToggleContinuous: ToggleContinuous(); break;
            case HotkeyAction.Start: Start(useDelay: false); break;
            case HotkeyAction.RecordStart: StartRecording(); break;
            case HotkeyAction.RecordStop: StopRecording(fromButton: false); break;
        }
    }

    public void Stop() => _engine.RequestStop();

    public void TogglePause() => _engine.TogglePause();

    public void ToggleContinuous()
    {
        if (_engine.IsActive)
        {
            _engine.RequestStop();
            return;
        }
        var mode = _settings.Current.ContinuousToggle.Mode;
        Start(useDelay: false, mode == ToggleMode.Continuous ? RepeatSettings.Infinite : RepeatSettings.Once);
    }

    /// <param name="useDelay">Arayüz düğmesinden başlatılınca hedef pencereye geçmek için ayarlı gecikme uygulanır.</param>
    /// <param name="macroRepeat">Kayıtlı makronun tekrar ayarını geçersiz kılar; Auto Clicker kendi ayarını kullanır.</param>
    public void Start(bool useDelay, RepeatSettings? macroRepeat = null) =>
        _dispatcher.Invoke(() => StartCore(useDelay, macroRepeat));

    public void StartRecording() => _dispatcher.Invoke(StartRecordingCore);

    public void StopRecording(bool fromButton) => _dispatcher.Invoke(() => StopRecordingCore(fromButton));

    private void StartCore(bool useDelay, RepeatSettings? macroRepeat)
    {
        if (_engine.IsActive) return;
        if (IsRecording)
        {
            NoticeRaised?.Invoke(Notice.StopRecordingFirst, null);
            return;
        }

        var settings = _settings.Current;
        var delay = useDelay ? TimeSpan.FromSeconds(settings.StartDelaySeconds) : TimeSpan.Zero;
        var macro = settings.ActiveMacroId == Guid.Empty ? null : _library.Get(settings.ActiveMacroId);
        if (macro is null && settings.ActiveMacroId != Guid.Empty)
        {
            // Etkin makro silinmiş: kullanıcının seçmediği Auto Clicker'ı sessizce çalıştırma.
            NoticeRaised?.Invoke(Notice.NoActiveMacro, null);
            return;
        }

        PlaybackPlan plan;
        if (macro is null)
        {
            plan = PlaybackPlan.FromAutoClicker(settings.AutoClicker, AutoClickerName(), delay);
        }
        else
        {
            plan = PlaybackPlan.FromMacro(macro, macroRepeat, delay);
            if (plan.IsEmpty)
            {
                NoticeRaised?.Invoke(Notice.EmptyMacro, macro.Name);
                return;
            }
            // İki tur taranır: bir turda basılı bırakılan Ctrl sonraki turda bileşim oluşturabilir.
            if (HotkeyRules.FindSentByMacro(HotkeyRules.GetEffective(settings), macro.Steps.Concat(macro.Steps)) is { } sent)
            {
                NoticeRaised?.Invoke(Notice.MacroSendsHotkey, sent.Gesture.ToString());
                return;
            }
        }

        _guard.Enable();
        if (!_engine.TryStart(plan))
        {
            _guard.Refresh();
            return;
        }
        if (macro is not null)
            _settings.Update(s => s with
            {
                RecentMacroIds = [macro.Id, .. s.RecentMacroIds.Where(id => id != macro.Id)],
            });
    }

    private void StartRecordingCore()
    {
        if (IsRecording) return;
        if (_engine.IsActive)
        {
            NoticeRaised?.Invoke(Notice.StopPlaybackFirst, null);
            return;
        }

        var recording = new MouseRecording(_settings.Current.RecordMouseMoves);
        try
        {
            _mouse.Start(e =>
            {
                if (!recording.Add(e)) ThreadPool.QueueUserWorkItem(_ => StopAtLimit(recording));
            });
        }
        catch (InvalidOperationException)
        {
            NoticeRaised?.Invoke(Notice.RecordingFailed, null);
            return;
        }
        _recording = recording;
        RecordingChanged?.Invoke();
    }

    private void StopAtLimit(MouseRecording full) => _dispatcher.Invoke(() =>
    {
        if (!ReferenceEquals(_recording, full)) return;
        StopRecordingCore(fromButton: false);
        NoticeRaised?.Invoke(Notice.RecordingLimitReached, null);
    });

    private void StopRecordingCore(bool fromButton)
    {
        if (_recording is not { } recording) return;
        _mouse.Stop();
        _recording = null;
        RecordingChanged?.Invoke();

        var steps = recording.Build(fromButton);
        if (steps.Count == 0)
        {
            NoticeRaised?.Invoke(Notice.RecordingEmpty, null);
            return;
        }
        var macro = _library.Create(MacroKind.Mouse, RecordingName(), steps);
        _settings.Update(s => s with { ActiveMacroId = macro.Id });
        RecordingCompleted?.Invoke(macro);
    }
}
