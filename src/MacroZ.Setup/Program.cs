using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace MacroZ.Setup;

/// <summary>
/// MacroZ-Setup.exe [/S] [/D=klasör]   kurar (sessiz / özel klasör)
/// Uninstall.exe [/S]                  kaldırır
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        var silent = args.Contains("/S", StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!Installer.HasPayload) return RunUninstall(args, silent);

            var folder = args.FirstOrDefault(a => a.StartsWith("/D=", StringComparison.OrdinalIgnoreCase))?.Substring(3) ?? Installer.DefaultFolder;
            if (silent)
            {
                Installer.Install(folder, desktopShortcut: false);
                return 0;
            }
            using var form = new SetupForm(folder);
            return form.ShowDialog() == DialogResult.OK ? 0 : 1;
        }
        catch (Exception ex)
        {
            if (!silent) MessageBox.Show(ex.Message, "MacroZ", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 2;
        }
    }

    private static int RunUninstall(string[] args, bool silent)
    {
        var self = Assembly.GetExecutingAssembly().Location;
        var target = args.FirstOrDefault(a => a.StartsWith("/T=", StringComparison.OrdinalIgnoreCase))?.Substring(3);
        if (target is not null)
        {
            Installer.Uninstall(target);
            if (!silent) MessageBox.Show("MacroZ kaldırıldı. Makrolarınız ve ayarlarınız korundu.", "MacroZ", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }

        if (!silent && MessageBox.Show("MacroZ kaldırılsın mı?\n\nMakrolarınız ve ayarlarınız korunur.", "MacroZ",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return 1;

        // Çalışan bir exe kendini silemez; geçici klasördeki kopyası işi tamamlar.
        var copy = Path.Combine(Path.GetTempPath(), "MacroZ-Uninstall-" + Guid.NewGuid().ToString("N") + ".exe");
        File.Copy(self, copy);
        var folder = Path.GetDirectoryName(self)!;
        using var process = Process.Start(new ProcessStartInfo(copy, $"\"/T={folder}\"" + (silent ? " /S" : ""))
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetTempPath(),
        });
        return 0;
    }
}

internal sealed class SetupForm : Form
{
    private readonly TextBox _folder;
    private readonly CheckBox _desktop, _launch;
    private readonly Button _install;

    public SetupForm(string folder)
    {
        Text = "MacroZ Kurulumu";
        Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
        Font = new Font("Segoe UI", 9.75f);
        AutoScaleMode = AutoScaleMode.Font;
        BackColor = Color.FromArgb(14, 14, 16);
        ForeColor = Color.FromArgb(242, 242, 244);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(520, 270);

        var title = new Label { Text = "MacroZ", Font = new Font("Segoe UI Semibold", 18f), AutoSize = true, Location = new Point(24, 18) };
        var info = new Label { Text = "Yalnızca sizin hesabınız için kurulur; yönetici izni gerekmez.", AutoSize = true, Location = new Point(26, 58), ForeColor = Color.FromArgb(162, 162, 173) };
        var label = new Label { Text = "Kurulum klasörü", AutoSize = true, Location = new Point(26, 94) };
        _folder = new TextBox { Text = folder, Location = new Point(28, 118), Width = 370, BackColor = Color.FromArgb(34, 34, 40), ForeColor = ForeColor, BorderStyle = BorderStyle.FixedSingle };
        var browse = CreateButton("Gözat…", new Point(406, 114), 88);
        browse.Click += (_, _) =>
        {
            using var dialog = new FolderBrowserDialog();
            if (dialog.ShowDialog(this) == DialogResult.OK) _folder.Text = Path.Combine(dialog.SelectedPath, "MacroZ");
        };
        _desktop = new CheckBox { Text = "Masaüstü kısayolu oluştur", AutoSize = true, Location = new Point(28, 156) };
        _launch = new CheckBox { Text = "Kurulumdan sonra çalıştır", AutoSize = true, Location = new Point(28, 182), Checked = true };
        _install = CreateButton("Kur", new Point(386, 218), 108);
        _install.BackColor = Color.FromArgb(212, 47, 62);
        _install.Click += OnInstall;
        AcceptButton = _install;
        Controls.AddRange(new Control[] { title, info, label, _folder, browse, _desktop, _launch, _install });
    }

    private static Button CreateButton(string text, Point location, int width) => new()
    {
        Text = text, Location = location, Size = new Size(width, 32), FlatStyle = FlatStyle.Flat,
        BackColor = Color.FromArgb(34, 34, 40), ForeColor = Color.White,
    };

    private void OnInstall(object? sender, EventArgs e)
    {
        _install.Enabled = false;
        _install.Text = "Kuruluyor…";
        Refresh();
        try
        {
            Installer.Install(_folder.Text, _desktop.Checked);
            if (_launch.Checked) Process.Start(new ProcessStartInfo(Path.Combine(_folder.Text, "MacroZ.exe")) { UseShellExecute = true })?.Dispose();
            DialogResult = DialogResult.OK;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "MacroZ", MessageBoxButtons.OK, MessageBoxIcon.Error);
            _install.Enabled = true;
            _install.Text = "Kur";
        }
    }
}
