using System.Collections.ObjectModel;
using MacroZ.App.Infrastructure;
using MacroZ.Core.Hotkeys;
using MacroZ.Core.Models;

namespace MacroZ.App.ViewModels;

/// <summary>Klavye ve fare makrosu sayfalarının ortak davranışı: seçme, adlandırma, adım düzenleme, silme.</summary>
public abstract class MacroPageViewModel : PageViewModel
{
    protected readonly AppServices Services;
    protected readonly CatalogViewModel Catalog;
    private MacroItemViewModel? _selected;
    private IReadOnlyList<MacroStep>? _loadedSteps;
    private bool _committing;
    private ObservableCollection<StepViewModel> _steps = [];

    protected MacroPageViewModel(AppServices services, CatalogViewModel catalog, StatusViewModel status,
        MacroKind kind, string titleKey, string icon) : base(titleKey, icon)
    {
        Services = services;
        Catalog = catalog;
        Status = status;
        Items = kind == MacroKind.Keyboard ? catalog.Keyboard : catalog.Mouse;
        Repeat = new RepeatViewModel(
            () => Selected?.Macro?.Repeat ?? RepeatSettings.Once,
            r => { if (Selected is { } s) { services.Library.Update(s.Id, m => m with { Repeat = r }); catalog.Sync(); } });
        DeleteCommand = new RelayCommand(Delete, () => Selected is not null && status.CanEdit);
        MoveUpCommand = new RelayCommand(p => Move(p as StepViewModel, -1), p => p is StepViewModel { Number: > 1 });
        MoveDownCommand = new RelayCommand(p => Move(p as StepViewModel, 1), p => p is StepViewModel s && s.Number < Steps.Count);
        RemoveStepCommand = new RelayCommand(p => { if (p is StepViewModel s && Steps.Remove(s)) Commit(); });
        SaveCommand = new RelayCommand(() =>
        {
            if (services.Library.Flush()) services.Notifier.Notify(Loc.T("Notice.Saved"));
        }, () => HasMacro);

        var active = services.Settings.Current.ActiveMacroId;
        _selected = Items.FirstOrDefault(i => i.Id == active) ?? Items.FirstOrDefault();
        LoadSteps();
        catalog.Synced += OnSynced;
    }

    public StatusViewModel Status { get; }
    public ObservableCollection<MacroItemViewModel> Items { get; }
    public RepeatViewModel Repeat { get; }
    public RelayCommand DeleteCommand { get; }
    public RelayCommand MoveUpCommand { get; }
    public RelayCommand MoveDownCommand { get; }
    public RelayCommand RemoveStepCommand { get; }
    public RelayCommand SaveCommand { get; }

    public ObservableCollection<StepViewModel> Steps { get => _steps; private set => Set(ref _steps, value); }
    public bool HasMacro => Selected is not null;
    public bool HasSteps => Steps.Count > 0;

    public MacroItemViewModel? Selected
    {
        get => _selected;
        set
        {
            if (!Set(ref _selected, value)) return;
            LoadSteps();
            Repeat.Reload();
            Raise(nameof(HasMacro));
            if (IsShown) Activate();
        }
    }

    /// <summary>Ekranda görünen makro, kısayolun çalıştıracağı makrodur.</summary>
    protected override void OnShown()
    {
        // Başka sayfada seçilmiş etkin makro bu türdense sayfa ona uyar; eski seçimiyle onu ezmez.
        Selected = Items.FirstOrDefault(i => i.Id == Services.Settings.Current.ActiveMacroId) ?? Selected;
        Activate();
    }

    protected void Commit()
    {
        for (var i = 0; i < Steps.Count; i++) Steps[i].Number = i + 1;
        Raise(nameof(HasSteps));
        System.Windows.Input.CommandManager.InvalidateRequerySuggested(); // taşıma düğmeleri adım sayısına bağlı
        if (Selected is null) return;
        IReadOnlyList<MacroStep> steps = [.. Steps.Select(s => s.Step)];
        _committing = true; // kendi değişikliğimiz listeyi yeniden kurup odağı kaybettirmesin
        try
        {
            Services.Library.Update(Selected.Id, m => m with { Steps = steps });
            Catalog.Sync();
        }
        finally { _committing = false; }
        _loadedSteps = Selected?.Macro?.Steps;
    }

    protected StepViewModel CreateStep(MacroStep step) => new(step, Commit);

    public void Select(Guid id)
    {
        Catalog.Sync();
        Selected = Items.FirstOrDefault(i => i.Id == id) ?? Selected;
        Activate();
    }

    private void Activate()
    {
        if (Selected is { } s) Services.Settings.Update(x => x with { ActiveMacroId = s.Id });
    }

    private void OnSynced()
    {
        if (_selected is not null && !Items.Contains(_selected)) Selected = Items.FirstOrDefault();
        else if (_selected is null && Items.Count > 0)
        {
            Selected = Items[0];
        }
        else if (!ReferenceEquals(_selected?.Macro?.Steps, _loadedSteps) && !_committing) LoadSteps();
    }

    private void LoadSteps()
    {
        _loadedSteps = _selected?.Macro?.Steps;
        var number = 0;
        Steps = new((_loadedSteps ?? []).Select(s => new StepViewModel(s, Commit) { Number = ++number }));
        Raise(nameof(HasSteps));
    }

    private void Move(StepViewModel? step, int offset)
    {
        var from = step is null ? -1 : Steps.IndexOf(step);
        var to = from + offset;
        if (from < 0 || to < 0 || to >= Steps.Count) return;
        Steps.Move(from, to);
        Commit();
    }

    private void Delete()
    {
        if (Selected is not { } s || !Services.Dialogs.Confirm(Loc.T("Library.DeleteConfirm", s.Name), Loc.T("Common.Delete"))) return;
        Services.Library.Remove(s.Id);
        Catalog.Sync();
    }
}

public sealed class KeyboardMacroViewModel : MacroPageViewModel
{
    private InputAction _newAction;
    private int _newDurationMs = 100;
    private bool _isAdvanced;
    private int _pickedKey = VirtualKeys.Selectable[0];
    private bool _ctrl, _alt, _shift, _win;

    public KeyboardMacroViewModel(AppServices services, CatalogViewModel catalog, StatusViewModel status)
        : base(services, catalog, status, MacroKind.Keyboard, "Nav.Keyboard", "\uE765")
    {
        NewCommand = new RelayCommand(Create, () => status.CanEdit);
        CaptureCommand = new RelayCommand(p => { if (p is HotkeyGesture g) AddKey(g.Key, g.Modifiers); });
        AddPickedCommand = new RelayCommand(() => AddKey(PickedKey, PickedModifiers));
    }

    public RelayCommand NewCommand { get; }
    public RelayCommand CaptureCommand { get; }
    public RelayCommand AddPickedCommand { get; }

    public InputAction NewAction { get => _newAction; set => Set(ref _newAction, value); }
    public int NewDurationMs { get => _newDurationMs; set => Set(ref _newDurationMs, Math.Clamp(value, 1, MacroLimits.MaxDelayMs)); }

    /// <summary>"Basılı tut / bırak" işlemleri ve listeden ekleme yalnızca istenince gösterilir.</summary>
    public bool IsAdvanced
    {
        get => _isAdvanced;
        set
        {
            if (Set(ref _isAdvanced, value) && !value) NewAction = InputAction.Press; // gizli bir seçim yeni tuşları etkilemesin
        }
    }
    public int PickedKey { get => _pickedKey; set => Set(ref _pickedKey, value); }
    public bool Ctrl { get => _ctrl; set => Set(ref _ctrl, value); }
    public bool Alt { get => _alt; set => Set(ref _alt, value); }
    public bool Shift { get => _shift; set => Set(ref _shift, value); }
    public bool Win { get => _win; set => Set(ref _win, value); }

    private KeyModifiers PickedModifiers =>
        (Ctrl ? KeyModifiers.Control : 0) | (Alt ? KeyModifiers.Alt : 0) | (Shift ? KeyModifiers.Shift : 0) | (Win ? KeyModifiers.Windows : 0);

    public void Create() => Select(Services.Library.Create(MacroKind.Keyboard, Loc.T("Keys.DefaultName")).Id);

    private void AddKey(int key, KeyModifiers modifiers)
    {
        if (!HasMacro || Steps.Count >= MacroLimits.MaxSteps || !VirtualKeys.IsKeyboardKey(key)) return;
        Steps.Add(CreateStep(new MacroStep
        {
            Type = StepType.Key,
            Key = key,
            Modifiers = modifiers & ~VirtualKeys.ToModifier(key),
            Action = NewAction,
        }.WithDuration(NewDurationMs)));
        Commit();
    }
}

public sealed class MouseRecorderViewModel : MacroPageViewModel
{
    public MouseRecorderViewModel(AppServices services, CatalogViewModel catalog, StatusViewModel status)
        : base(services, catalog, status, MacroKind.Mouse, "Nav.Mouse", "\uE962")
    {
        RecordCommand = new RelayCommand(services.Controller.StartRecording, () => status.CanEdit);
        StopRecordCommand = new RelayCommand(() => services.Controller.StopRecording(
            fromButton: System.Windows.Input.InputManager.Current.MostRecentInputDevice is System.Windows.Input.MouseDevice), () => status.IsRecording);
        status.PropertyChanged += (_, _) => Raise(nameof(RecordedText));
    }

    public RelayCommand RecordCommand { get; }
    public RelayCommand StopRecordCommand { get; }
    public string RecordedText => Loc.T("Mouse.Recorded", Status.RecordedCount.ToString("N0"));

    public bool RecordMoves
    {
        get => Services.Settings.Current.RecordMouseMoves;
        set { Services.Settings.Update(s => s with { RecordMouseMoves = value }); Raise(); }
    }

    public void ShowRecorded(Guid id) => Select(id);
}
