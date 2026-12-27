using System.IO;
using MacroZ.App.Infrastructure;
using MacroZ.Core.Hotkeys;
using MacroZ.Core.Models;

namespace MacroZ.App.ViewModels;

public abstract class PageViewModel : ObservableObject
{
    private readonly string _titleKey;

    protected PageViewModel(string titleKey, string icon)
    {
        _titleKey = titleKey;
        Icon = icon;
        Loc.Changed += RaiseAll;
    }

    public string Title => Loc.T(_titleKey);
    public string Icon { get; }

    public bool IsShown { get; private set; }

    public void SetShown(bool shown)
    {
        IsShown = shown;
        if (shown) OnShown();
    }

    protected virtual void OnShown() { }

    public override string ToString() => Title;
}

public sealed class DashboardViewModel : PageViewModel
{
    private readonly AppServices _services;

    public DashboardViewModel(AppServices services, CatalogViewModel catalog, StatusViewModel status)
        : base("Nav.Dashboard", "\uE80F")
    {
        _services = services;
        Catalog = catalog;
        Status = status;
        RunRecentCommand = new RelayCommand(p =>
        {
            if (p is not MacroItemViewModel item) return;
            Active = item;
            services.Controller.Start(useDelay: true);
        }, _ => status.CanEdit);
        catalog.Synced += () => Raise(nameof(Active));
        catalog.Recent.CollectionChanged += (_, _) => Raise(nameof(HasRecent));
    }

    public CatalogViewModel Catalog { get; }
    public StatusViewModel Status { get; }
    public RelayCommand RunRecentCommand { get; }
    public bool HasRecent => Catalog.Recent.Count > 0;

    public MacroItemViewModel? Active
    {
        get => Catalog.Targets.FirstOrDefault(t => t.Id == _services.Settings.Current.ActiveMacroId);
        set
        {
            if (value is null) return;
            _services.Settings.Update(s => s with { ActiveMacroId = value.Id });
            Raise();
        }
    }

    protected override void OnShown() => Raise(nameof(Active));
}

public sealed class AutoClickerViewModel : PageViewModel
{
    private readonly AppServices _services;

    public AutoClickerViewModel(AppServices services, StatusViewModel status, HotkeysViewModel hotkeys)
        : base("Nav.AutoClicker", "\uE8B0")
    {
        _services = services;
        Status = status;
        Hotkeys = hotkeys;
        Repeat = new RepeatViewModel(() => Current.Repeat, r => Update(c => c with { Repeat = r }));
    }

    public StatusViewModel Status { get; }
    public HotkeysViewModel Hotkeys { get; }
    public RepeatViewModel Repeat { get; }

    public MouseButtonKind Button { get => Current.Button; set { Update(c => c with { Button = value }); Raise(); } }
    public int Hours { get => Current.Hours; set { Update(c => c with { Hours = value }); Raise(); } }
    public int Minutes { get => Current.Minutes; set { Update(c => c with { Minutes = value }); Raise(); } }
    public int Seconds { get => Current.Seconds; set { Update(c => c with { Seconds = value }); Raise(); } }
    public int Milliseconds { get => Current.Milliseconds; set { Update(c => c with { Milliseconds = value }); Raise(); } }

    protected override void OnShown() => _services.Settings.Update(s => s with { ActiveMacroId = Guid.Empty });

    private AutoClickerSettings Current => _services.Settings.Current.AutoClicker;

    private void Update(Func<AutoClickerSettings, AutoClickerSettings> change) =>
        _services.Settings.Update(s => s with { AutoClicker = change(s.AutoClicker) });
}

public sealed class LibraryViewModel : PageViewModel
{
    private readonly AppServices _services;

    public LibraryViewModel(AppServices services, CatalogViewModel catalog, StatusViewModel status)
        : base("Nav.Library", "\uE8B7")
    {
        _services = services;
        Catalog = catalog;
        Status = status;
        bool CanEdit(object? _) => status.CanEdit;

        RunCommand = new RelayCommand(p => With(p, m =>
        {
            services.Settings.Update(s => s with { ActiveMacroId = m.Id });
            services.Controller.Start(useDelay: true);
        }), CanEdit);
        EditCommand = new RelayCommand(p => With(p, m => EditRequested?.Invoke(m)));
        DuplicateCommand = new RelayCommand(p => With(p, m => services.Library.Duplicate(m.Id)));
        ExportCommand = new RelayCommand(p => With(p, Export));
        DeleteCommand = new RelayCommand(p => With(p, m =>
        {
            if (services.Dialogs.Confirm(Loc.T("Library.DeleteConfirm", m.Name), Loc.T("Common.Delete"))) services.Library.Remove(m.Id);
        }), CanEdit);
        ImportCommand = new RelayCommand(() => Import(services.Dialogs.PickFilesToImport()));
        NewKeyboardCommand = new RelayCommand(() => NewKeyboardRequested?.Invoke(), () => status.CanEdit);
        catalog.Macros.CollectionChanged += (_, _) => Raise(nameof(HasMacros));
    }

    public event Action<MacroItemViewModel>? EditRequested;
    public event Action? NewKeyboardRequested;

    public CatalogViewModel Catalog { get; }
    public StatusViewModel Status { get; }
    public RelayCommand RunCommand { get; }
    public RelayCommand EditCommand { get; }
    public RelayCommand DuplicateCommand { get; }
    public RelayCommand ExportCommand { get; }
    public RelayCommand DeleteCommand { get; }
    public RelayCommand ImportCommand { get; }
    public RelayCommand NewKeyboardCommand { get; }
    public bool HasMacros => Catalog.Macros.Count > 0;

    private static void With(object? parameter, Action<MacroItemViewModel> action)
    {
        if (parameter is MacroItemViewModel item) action(item);
    }

    private void Import(IReadOnlyList<string> paths)
    {
        var imported = 0;
        string? failed = null;
        foreach (var path in paths)
        {
            try
            {
                _services.Library.Import(path);
                imported++;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                failed = Path.GetFileName(path);
            }
        }
        if (failed is not null) _services.Notifier.Notify(Loc.T("Notice.ImportFailed", failed), true);
        else if (imported > 0) _services.Notifier.Notify(Loc.T("Notice.Imported", imported));
    }

    private void Export(MacroItemViewModel item)
    {
        if (_services.Dialogs.PickExportPath(item.Name) is not { } path) return;
        try
        {
            _services.Library.Export(item.Id, path);
            _services.Notifier.Notify(Loc.T("Notice.Exported", item.Name));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _services.Notifier.Notify(Loc.T("Notice.SaveFailed", ex.Message), true);
        }
    }
}

public sealed class SettingsViewModel : PageViewModel
{
    private readonly AppServices _services;

    public SettingsViewModel(AppServices services, StatusViewModel status, HotkeysViewModel hotkeys)
        : base("Nav.Settings", "\uE713")
    {
        _services = services;
        Status = status;
        Hotkeys = hotkeys;
        RestartAsAdminCommand = new RelayCommand(() => RestartAsAdminRequested?.Invoke(), () => status.CanEdit);
        SaveCommand = new RelayCommand(() =>
        {
            if (services.Settings.Flush() && services.Library.Flush()) services.Notifier.Notify(Loc.T("Notice.Saved"));
        });
    }

    public StatusViewModel Status { get; }
    public HotkeysViewModel Hotkeys { get; }
    public RelayCommand SaveCommand { get; }

    public event Action? RestartAsAdminRequested;
    public RelayCommand RestartAsAdminCommand { get; }
    public bool IsElevated => MacroZ.Windows.ForegroundWindow.IsSelfElevated;

    public bool ToggleEnabled
    {
        get => Current.ContinuousToggle.Enabled;
        set
        {
            Update(s => s with { ContinuousToggle = s.ContinuousToggle with { Enabled = value } });
            Hotkeys.Reapply();
            Raise();
        }
    }

    public ToggleMode ToggleMode
    {
        get => Current.ContinuousToggle.Mode;
        set { Update(s => s with { ContinuousToggle = s.ContinuousToggle with { Mode = value } }); Raise(); }
    }

    public AppTheme Theme { get => Current.Theme; set { Update(s => s with { Theme = value }); Raise(); } }
    public AppLanguage Language { get => Current.Language; set { Update(s => s with { Language = value }); Raise(); } }
    public int StartDelaySeconds { get => Current.StartDelaySeconds; set { Update(s => s with { StartDelaySeconds = value }); Raise(); } }
    public bool StartWithWindows { get => Current.StartWithWindows; set { Update(s => s with { StartWithWindows = value }); Raise(); } }
    public bool StartMinimized { get => Current.StartMinimized; set { Update(s => s with { StartMinimized = value }); Raise(); } }
    public bool MinimizeToTray { get => Current.MinimizeToTray; set { Update(s => s with { MinimizeToTray = value }); Raise(); } }
    public bool CloseToTray { get => Current.CloseToTray; set { Update(s => s with { CloseToTray = value }); Raise(); } }

    private AppSettings Current => _services.Settings.Current;

    private void Update(Func<AppSettings, AppSettings> change) => _services.Settings.Update(change);
}
