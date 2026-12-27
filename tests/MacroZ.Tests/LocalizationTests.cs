using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace MacroZ.Tests;

public partial class LocalizationTests
{
    private static string AppFolder([CallerFilePath] string file = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", "..", "src", "MacroZ.App"));

    private static Dictionary<string, string> Load(string language)
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        return XDocument.Load(Path.Combine(AppFolder(), "Strings", language + ".xaml")).Root!.Elements()
            .ToDictionary(e => e.Attribute(x + "Key")!.Value, e => e.Value);
    }

    [Fact]
    public void Languages_have_the_same_keys_and_placeholders()
    {
        Dictionary<string, string> tr = Load("tr"), en = Load("en");
        Assert.Equal(tr.Keys.Order(), en.Keys.Order());
        foreach (var (key, value) in tr)
            Assert.Equal(Placeholder().Matches(value).Select(m => m.Value).Order(), Placeholder().Matches(en[key]).Select(m => m.Value).Order());
    }

    [Theory]
    [InlineData("tr")]
    [InlineData("en")]
    public void File_dialog_filter_is_accepted_by_windows(string language) =>
        _ = new Microsoft.Win32.OpenFileDialog { Filter = Load(language)["S.Library.Filter"] };

    [Fact]
    public void Every_string_used_by_the_views_exists()
    {
        var keys = Load("tr").Keys.ToHashSet();
        var files = Directory.EnumerateFiles(AppFolder(), "*.*", SearchOption.AllDirectories)
            .Where(f => !f.Contains(@"\obj\") && !f.Contains(@"\bin\")).ToList();
        var used = files.Where(f => f.EndsWith(".xaml")).SelectMany(f => XamlKey().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value))
            .Concat(files.Where(f => f.EndsWith(".cs")).SelectMany(f => CodeKey().Matches(File.ReadAllText(f)).Select(m => "S." + m.Groups[1].Value)))
            .Where(k => !k.EndsWith('.')).ToHashSet();
        Assert.NotEmpty(used);
        Assert.Empty(used.Except(keys));

        foreach (var n in Enum.GetNames<MacroZ.Core.Notice>()) Assert.Contains("S.Notice." + n, keys);
        foreach (var n in Enum.GetNames<MacroZ.Core.Hotkeys.HotkeyAction>()) Assert.Contains("S.Hotkey." + n, keys);
        foreach (var n in Enum.GetNames<MacroZ.Core.Playback.PlaybackState>()) Assert.Contains("S.State." + n, keys);
    }

    [GeneratedRegex(@"\{\d+\}")] private static partial Regex Placeholder();
    [GeneratedRegex(@"DynamicResource (S\.[\w.]+)")] private static partial Regex XamlKey();
    [GeneratedRegex(@"Loc\.T\(""([\w.]+)""")] private static partial Regex CodeKey();
}
