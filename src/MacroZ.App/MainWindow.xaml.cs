using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using MacroZ.App.ViewModels;
using MacroZ.Core.Models;
using MacroZ.Core.Storage;
using MacroZ.Windows;

namespace MacroZ.App;

public partial class MainWindow
{
    private readonly SettingsService _settings;
    private readonly MainViewModel _viewModel;

    public MainWindow(MainViewModel viewModel, SettingsService settings)
    {
        InitializeComponent();
        DataContext = viewModel;
        _settings = settings;
        _viewModel = viewModel;
        StateChanged += OnWindowStateChanged;
        IsVisibleChanged += (_, _) => UpdateStatusVisibility();
    }

    /// <summary>Kullanıcı uygulamadan çıkmak istediğinde tetiklenir; değer, bunu fareyle yapıp yapmadığıdır.</summary>
    public event Action<bool>? ExitRequested;

    /// <summary>Pencere tepsiye gizlendiğinde tetiklenir.</summary>
    public event Action? HiddenToTray;

    private void OnHideClick(object sender, RoutedEventArgs e) => HideToTray();

    private void HideToTray()
    {
        Hide();
        HiddenToTray?.Invoke();
    }

    public void ApplyTheme()
    {
        var color = (Color)FindResource("C.Window");
        WindowTheme.Apply(new WindowInteropHelper(this).EnsureHandle(),
            _settings.Current.Theme == AppTheme.Dark, color.R | color.G << 8 | color.B << 16);
    }

    public void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        WindowTheme.BringToFront(new WindowInteropHelper(this).Handle);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        e.Cancel = true; // kapanışı App yönetir; önce makro durdurulup tuşlar bırakılır
        if (_settings.Current.CloseToTray) HideToTray();
        else ExitRequested?.Invoke(!Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)); // Alt+F4 bir tıklama değildir
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized && _settings.Current.MinimizeToTray) HideToTray();
        UpdateStatusVisibility();
    }

    private void UpdateStatusVisibility()
    {
        var visible = IsVisible && WindowState != WindowState.Minimized;
        _viewModel.Status.SetVisible(visible);
        _viewModel.Notifier.SetWindowVisible(visible);
    }

    /// <summary>Odak hâlâ bir metin kutusundayken kapatılırsa yazılan değeri kaybetme.</summary>
    public void CommitPendingEdit()
    {
        if (FocusManager.GetFocusedElement(this) is TextBox box)
            box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
    }
}
