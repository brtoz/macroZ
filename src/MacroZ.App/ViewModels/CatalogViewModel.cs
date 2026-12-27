using System.Collections.ObjectModel;
using System.Windows.Threading;
using MacroZ.App.Infrastructure;
using MacroZ.Core.Models;

namespace MacroZ.App.ViewModels;

/// <summary>Listelerde görünen makro. <see cref="Macro"/> boşsa Auto Clicker'ı temsil eder.</summary>
public sealed class MacroItemViewModel : ObservableObject
{
    private readonly AppServices _services;

    internal MacroItemViewModel(AppServices services, Macro? macro)
    {
        _services = services;
        Macro = macro;
        Id = macro?.Id ?? Guid.Empty;
    }

    public Guid Id { get; }
    public Macro? Macro { get; private set; }
    public bool IsKeyboard => Macro?.Kind == MacroKind.Keyboard;

    public string Name
    {
        get => Macro?.Name ?? Loc.T("Nav.AutoClicker");
        set
        {
            // Yazarken boş bırakılan ad kaydedilmez; eski ad korunur.
            if (Macro is null || MacroLimits.NormalizeName(value).Length == 0 || value == Macro.Name) return;
            _services.Library.Update(Id, m => m with { Name = value });
        }
    }

    public string Info => Macro is null ? "" : Loc.T("Library.Info", Loc.T("Kind." + Macro.Kind),
        Macro.Steps.Count.ToString("N0"), Macro.ModifiedAt.LocalDateTime.ToString("g"));

    internal void Update(Macro macro)
    {
        if (ReferenceEquals(Macro, macro)) return;
        Macro = macro;
        RaiseAll();
    }

    internal void Refresh() => RaiseAll();

    public override string ToString() => Name;
}

/// <summary>
/// Kitaplığın arayüzdeki yansıması. Öğeler kimliğe göre güncellenir, yeniden yaratılmaz;
/// böylece seçimler ve odak korunur.
/// </summary>
public sealed class CatalogViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly MacroItemViewModel _autoClicker;

    public CatalogViewModel(AppServices services, Dispatcher dispatcher)
    {
        _services = services;
        _autoClicker = new MacroItemViewModel(services, null);
        Targets.Add(_autoClicker);
        services.Library.Changed += () => dispatcher.BeginInvoke(Sync);
        services.Settings.Changed += () => dispatcher.BeginInvoke(SyncRecent);
        Loc.Changed += () => { foreach (var item in Targets) item.Refresh(); };
        Sync();
    }

    /// <summary>Kısayolla çalıştırılabilecek her şey: Auto Clicker ve tüm makrolar.</summary>
    public ObservableCollection<MacroItemViewModel> Targets { get; } = [];
    public ObservableCollection<MacroItemViewModel> Macros { get; } = [];
    public ObservableCollection<MacroItemViewModel> Keyboard { get; } = [];
    public ObservableCollection<MacroItemViewModel> Mouse { get; } = [];
    public ObservableCollection<MacroItemViewModel> Recent { get; } = [];

    /// <summary>Eşitleme bitince tetiklenir.</summary>
    public event Action? Synced;

    /// <summary>Arayüzün kendi yaptığı değişiklikten hemen sonra, kuyruğu beklemeden çağrılabilir.</summary>
    public void Sync()
    {
        var macros = _services.Library.All.ToDictionary(m => m.Id);
        for (var i = Macros.Count - 1; i >= 0; i--)
        {
            var item = Macros[i];
            if (macros.Remove(item.Id, out var macro))
            {
                item.Update(macro);
                continue;
            }
            Macros.RemoveAt(i);
            Targets.Remove(item);
            Keyboard.Remove(item);
            Mouse.Remove(item);
        }
        foreach (var macro in macros.Values.OrderBy(m => m.ModifiedAt))
        {
            var item = new MacroItemViewModel(_services, macro);
            Macros.Insert(0, item);
            Targets.Insert(1, item);
            (macro.Kind == MacroKind.Keyboard ? Keyboard : Mouse).Insert(0, item);
        }
        SyncRecent();
        Synced?.Invoke();
    }

    private void SyncRecent()
    {
        var recent = _services.Settings.Current.RecentMacroIds
            .Select(id => Macros.FirstOrDefault(m => m.Id == id)).OfType<MacroItemViewModel>().ToList();
        if (recent.SequenceEqual(Recent)) return;
        Recent.Clear();
        foreach (var item in recent) Recent.Add(item);
    }
}
