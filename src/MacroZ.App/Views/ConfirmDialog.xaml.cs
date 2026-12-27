using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using MacroZ.App.ViewModels;
using MacroZ.App.Infrastructure;
using MacroZ.Windows;
using Microsoft.Win32;

namespace MacroZ.App.Views;

public partial class ConfirmDialog
{
    public ConfirmDialog(string message, string confirmLabel)
    {
        InitializeComponent();
        Message.Text = message;
        Confirm.Content = confirmLabel;
        SourceInitialized += (_, _) =>
        {
            var color = (Color)FindResource("C.Window");
            WindowTheme.Apply(new WindowInteropHelper(this).Handle, color.R < 128, color.R | color.G << 8 | color.B << 16);
        };
    }

    private void OnConfirm(object sender, RoutedEventArgs e) => DialogResult = true;
}

public sealed class DialogService(Func<Window> owner) : IDialogService
{
    public bool Confirm(string message, string confirmLabel) =>
        new ConfirmDialog(message, confirmLabel) { Owner = owner() }.ShowDialog() == true;

    public IReadOnlyList<string> PickFilesToImport()
    {
        var dialog = new OpenFileDialog { Filter = Loc.T("Library.Filter"), Multiselect = true };
        return dialog.ShowDialog(owner()) == true ? dialog.FileNames : [];
    }

    public string? PickExportPath(string suggestedName)
    {
        var invalid = System.IO.Path.GetInvalidFileNameChars();
        var dialog = new SaveFileDialog
        {
            Filter = Loc.T("Library.Filter"),
            DefaultExt = ".json",
            FileName = new string([.. suggestedName.Select(c => invalid.Contains(c) ? '_' : c)]),
        };
        return dialog.ShowDialog(owner()) == true ? dialog.FileName : null;
    }
}
