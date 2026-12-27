using MacroZ.App.Infrastructure;
using MacroZ.Core.Hotkeys;

namespace MacroZ.App.ViewModels;

public sealed class HotkeyViewModel : ObservableObject
{
    private readonly HotkeysViewModel _owner;

    internal HotkeyViewModel(HotkeysViewModel owner, HotkeyAction action)
    {
        _owner = owner;
        Action = action;
        AssignCommand = new RelayCommand(p => { if (p is HotkeyGesture g) _owner.Assign(Action, g); });
        ClearCommand = new RelayCommand(() => _owner.Clear(Action), () => CanClear);
        Loc.Changed += RaiseAll;
    }

    public HotkeyAction Action { get; }
    public RelayCommand AssignCommand { get; }
    public RelayCommand ClearCommand { get; }
    public string Label => Loc.T("Hotkey." + Action);
    public string Text => _owner.Get(Action)?.ToString() ?? Loc.T("Hotkey.None");

    /// <summary>Acil durdurma güvenlik gereği hiçbir zaman boş bırakılamaz.</summary>
    public bool CanClear => Action != HotkeyAction.EmergencyStop && _owner.Get(Action) is not null;

    internal void Refresh() => RaiseAll();
}

/// <summary>Kısayolları atar, çakışmaları reddeder ve sisteme kaydeder.</summary>
public sealed class HotkeysViewModel
{
    private readonly AppServices _services;

    public HotkeysViewModel(AppServices services)
    {
        _services = services;
        All = [.. Enum.GetValues<HotkeyAction>().Select(a => new HotkeyViewModel(this, a))];
    }

    public IReadOnlyList<HotkeyViewModel> All { get; }
    public HotkeyViewModel Start => Find(HotkeyAction.Start);
    public HotkeyViewModel Stop => Find(HotkeyAction.Stop);
    public HotkeyViewModel Toggle => Find(HotkeyAction.ToggleContinuous);
    public IEnumerable<HotkeyViewModel> General => All.Where(h => h.Action != HotkeyAction.ToggleContinuous);

    internal HotkeyGesture? Get(HotkeyAction action) =>
        _services.Settings.Current.Hotkeys.TryGetValue(action, out var gesture) ? gesture : null;

    /// <summary>Etkin kısayolları sisteme kaydeder; kaydedilemeyenleri bildirir.</summary>
    public void ApplyAtStartup()
    {
        var failed = _services.Hotkeys.Apply(HotkeyRules.GetEffective(_services.Settings.Current));
        if (failed.Count > 0)
            _services.Notifier.Notify(Loc.T("Hotkey.InUseStartup", string.Join(", ", failed.Select(f => f.Gesture))), true);
    }

    /// <summary>Sürekli oynatma açılıp kapatılınca etkin kısayol kümesi değişir.</summary>
    public void Reapply() => ApplyAtStartup();

    internal void Assign(HotkeyAction action, HotkeyGesture gesture)
    {
        var before = _services.Settings.Current.Hotkeys;
        if (!gesture.IsValid || (before.TryGetValue(action, out var old) && old == gesture)) return;

        if (HotkeyRules.FindConflict(before, action, gesture) is { } other)
        {
            _services.Notifier.Notify(Loc.T("Hotkey.Conflict", gesture, Loc.T("Hotkey." + other)), true);
            return;
        }

        Replace(new Dictionary<HotkeyAction, HotkeyGesture>(before) { [action] = gesture });
        var failed = _services.Hotkeys.Apply(HotkeyRules.GetEffective(_services.Settings.Current));
        if (failed.Any(f => f.Gesture == gesture))
        {
            Replace(before);
            _services.Hotkeys.Apply(HotkeyRules.GetEffective(_services.Settings.Current));
            _services.Notifier.Notify(Loc.T("Hotkey.InUse", gesture), true);
        }
    }

    internal void Clear(HotkeyAction action)
    {
        var next = new Dictionary<HotkeyAction, HotkeyGesture>(_services.Settings.Current.Hotkeys);
        if (action == HotkeyAction.EmergencyStop || !next.Remove(action)) return;
        Replace(next);
        _services.Hotkeys.Apply(HotkeyRules.GetEffective(_services.Settings.Current));
    }

    private void Replace(IReadOnlyDictionary<HotkeyAction, HotkeyGesture> bindings)
    {
        _services.Settings.Update(s => s with { Hotkeys = bindings });
        foreach (var hotkey in All) hotkey.Refresh();
    }

    private HotkeyViewModel Find(HotkeyAction action) => All.First(h => h.Action == action);
}
