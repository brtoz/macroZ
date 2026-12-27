using MacroZ.Core.Hotkeys;
using MacroZ.Core.Models;
using MacroZ.Core.Storage;

namespace MacroZ.Tests;

public sealed class StorageTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private static readonly MacroStep[] Steps =
    [
        new() { Type = StepType.Key, Key = 'C', Modifiers = KeyModifiers.Control | KeyModifiers.Shift, HoldMs = 20, DelayMs = 100 },
        new() { Type = StepType.MouseButton, Button = MouseButtonKind.Right, Action = InputAction.Down, X = -1200, Y = 40, DelayMs = 7 },
        new() { Type = StepType.MouseWheel, WheelDelta = -120 },
    ];

    [Fact]
    public void Macros_survive_a_restart()
    {
        Macro saved;
        using (var library = new MacroLibrary(_temp.Path))
        {
            saved = library.Create(MacroKind.Mouse, "Günlük İş – ğüşıöç", Steps);
            library.Update(saved.Id, m => m with { Repeat = new() { Mode = RepeatMode.Duration, DurationSeconds = 90 } });
        }
        using var reloaded = new MacroLibrary(_temp.Path);
        var macro = Assert.Single(reloaded.All);
        Assert.Equal(saved.Id, macro.Id);
        Assert.Equal(saved.Name, macro.Name);
        Assert.Equal(90, macro.Repeat.DurationSeconds);
        Assert.Equal(Steps, macro.Steps);
    }

    [Fact]
    public void Deleted_macros_stay_deleted()
    {
        using (var library = new MacroLibrary(_temp.Path))
        {
            var m = library.Create(MacroKind.Keyboard, "x");
            library.Flush();
            library.Remove(m.Id);
        }
        Assert.Empty(new MacroLibrary(_temp.Path).All);
    }

    [Fact]
    public void Export_then_import_creates_an_independent_copy()
    {
        using var library = new MacroLibrary(_temp.File("lib"));
        var original = library.Create(MacroKind.Mouse, "Kayıt", Steps);
        library.Export(original.Id, _temp.File("out.json"));
        var copy = library.Import(_temp.File("out.json"));
        Assert.NotEqual(original.Id, copy.Id);
        Assert.Equal("Kayıt (2)", copy.Name);
        Assert.Equal(original.Steps, copy.Steps);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{}  trailing")]
    [InlineData("""{"format":"other"}""")]
    [InlineData("""{"hotkeys":{},"theme":"Dark"}""")]
    [InlineData("""{"format":"macroz-macro","version":99}""")]
    [InlineData("""{"format":"macroz-macro","steps":[null]}""")]
    [InlineData("""{"format":"macroz-macro","steps":[{"type":"key","key":0}]}""")]
    [InlineData("""{"format":"macroz-macro","steps":[{"type":"key","key":70000}]}""")]
    [InlineData("""{"format":"macroz-macro","kind":"unknown"}""")]
    public void Invalid_imports_are_rejected(string json)
    {
        File.WriteAllText(_temp.File("bad.json"), json);
        using var library = new MacroLibrary(_temp.File("lib"));
        Assert.Throws<InvalidDataException>(() => library.Import(_temp.File("bad.json")));
        Assert.Empty(library.All);
    }

    [Fact]
    public void Out_of_range_values_are_clamped()
    {
        File.WriteAllText(_temp.File("m.json"), """{"format":"macroz-macro","name":"  ","repeat":{"count":-5},"steps":[{"type":"key","key":65,"delayMs":-1,"holdMs":2000000000}]}""");
        using var library = new MacroLibrary(_temp.File("lib"));
        var m = library.Import(_temp.File("m.json"));
        Assert.Equal("Makro", m.Name);
        Assert.Equal(1, m.Repeat.Count);
        Assert.Equal(0, m.Steps[0].DelayMs);
        Assert.Equal(MacroLimits.MaxDelayMs, m.Steps[0].HoldMs);
    }

    [Fact]
    public void Corrupt_settings_fall_back_to_defaults_and_are_kept_aside()
    {
        var path = _temp.File("settings.json");
        File.WriteAllText(path, "{ broken");
        using var settings = new SettingsService(path);
        Assert.Equal(100, settings.Current.AutoClicker.Milliseconds);
        Assert.True(File.Exists(path + ".bad"));
    }

    [Fact]
    public void Settings_locked_at_startup_are_not_lost()
    {
        var path = _temp.File("settings.json");
        File.WriteAllText(path, """{"language":"English"}""");
        SettingsService settings;
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) settings = new SettingsService(path);
        settings.Update(s => s with { CloseToTray = true });
        settings.Dispose();
        Assert.Contains("English", File.ReadAllText(path + ".bad"));

        // Kısa süreli kilit ise hiç fark edilmemeli
        File.WriteAllText(path, """{"language":"English"}""");
        var locked = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Task.Run(() => { Thread.Sleep(250); locked.Dispose(); });
        using var retried = new SettingsService(path);
        Assert.Equal(AppLanguage.English, retried.Current.Language);
    }

    [Fact]
    public void One_unwritable_file_does_not_block_the_others()
    {
        using var library = new MacroLibrary(_temp.Path);
        var one = library.Create(MacroKind.Keyboard, "one");
        var two = library.Create(MacroKind.Keyboard, "two");
        library.Flush();
        var path = _temp.File($"{one.Id:N}.json");
        File.SetAttributes(path, FileAttributes.ReadOnly);
        library.Update(one.Id, m => m with { Name = "one!" });
        library.Remove(two.Id);
        library.Create(MacroKind.Keyboard, "three");
        Assert.False(library.Flush());
        Assert.Equal(["one", "three"], new MacroLibrary(_temp.Path).All.Select(m => m.Name).Order());

        File.SetAttributes(path, FileAttributes.Normal);
        Assert.True(library.Flush());
        Assert.Contains("one!", new MacroLibrary(_temp.Path).All.Select(m => m.Name));
    }

    [Fact]
    public void Data_saved_under_the_old_name_is_adopted_once()
    {
        string oldFolder = _temp.File("MacroX"), newFolder = _temp.File("MacroZ");
        Assert.False(LegacyData.Adopt(oldFolder, newFolder));
        Directory.CreateDirectory(Path.Combine(oldFolder, "macros"));
        File.WriteAllText(Path.Combine(oldFolder, "settings.json"), """{"language":"English"}""");
        File.WriteAllText(Path.Combine(oldFolder, "macros", "a.json"), """{"format":"macrox-macro","name":"Farm","steps":[{"type":"Key","key":82}]}""");

        Assert.True(LegacyData.Adopt(oldFolder, newFolder));
        using var settings = new SettingsService(Path.Combine(newFolder, "settings.json"));
        Assert.Equal(AppLanguage.English, settings.Current.Language);
        using var library = new MacroLibrary(Path.Combine(newFolder, "macros"));
        var macro = Assert.Single(library.All);
        Assert.Equal(("Farm", Macro.FormatId, 82), (macro.Name, macro.Format, macro.Steps[0].Key));
        Assert.True(File.Exists(Path.Combine(oldFolder, "macros", "a.json")));
        Assert.False(LegacyData.Adopt(oldFolder, newFolder)); // kullanıcının yeni verisinin üzerine yazılmaz
    }

    [Fact]
    public void Hand_copied_files_can_be_edited_and_deleted()
    {
        File.WriteAllText(_temp.File("Farm.json"), """{"format":"macroz-macro","name":"Farm"}""");
        Guid id;
        using (var library = new MacroLibrary(_temp.Path)) id = Assert.Single(library.All).Id;
        using (var library = new MacroLibrary(_temp.Path))
        {
            Assert.Equal(id, Assert.Single(library.All).Id);
            library.Remove(id);
        }
        Assert.Empty(Directory.GetFiles(_temp.Path));
    }

    [Fact]
    public void Settings_are_saved_automatically()
    {
        var path = _temp.File("settings.json");
        using (var settings = new SettingsService(path))
        {
            settings.Update(s => s with
            {
                Language = AppLanguage.English,
                Hotkeys = new Dictionary<HotkeyAction, HotkeyGesture>(s.Hotkeys) { [HotkeyAction.Start] = new('K', KeyModifiers.Alt) },
            });
            Wait.Until(() => File.Exists(path));
        }
        using var again = new SettingsService(path);
        Assert.Equal(AppLanguage.English, again.Current.Language);
        Assert.Equal(new('K', KeyModifiers.Alt), again.Current.Hotkeys[HotkeyAction.Start]);
        Assert.Equal(HotkeyRules.Defaults[HotkeyAction.Stop], again.Current.Hotkeys[HotkeyAction.Stop]);
    }

    [Fact]
    public void Interval_combines_units_and_never_reaches_zero()
    {
        Assert.Equal(3_723_004, new AutoClickerSettings { Hours = 1, Minutes = 2, Seconds = 3, Milliseconds = 4 }.IntervalMs);
        Assert.Equal(1, new AutoClickerSettings { Milliseconds = 0 }.IntervalMs);
    }
}
