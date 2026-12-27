namespace MacroZ.Core.Models;

/// <summary>Windows sanal tuş kodları ve görünen adları.</summary>
public static class VirtualKeys
{
    public const int Shift = 0x10, Control = 0x11, Alt = 0x12;
    public const int LWin = 0x5B, RWin = 0x5C;
    public const int LShift = 0xA0, RShift = 0xA1, LControl = 0xA2, RControl = 0xA3, LAlt = 0xA4, RAlt = 0xA5;
    public const int F1 = 0x70;

    /// <summary>Klavye düzenine bağlı (OEM) tuşların adını çözer; Windows katmanı tarafından atanır.</summary>
    public static Func<int, string?>? LayoutNameResolver { get; set; }

    private static readonly Dictionary<int, string> Names = BuildNames();

    /// <summary>Arayüzdeki "listeden seç" kutusunda sunulan tuşlar.</summary>
    public static IReadOnlyList<int> Selectable { get; } = BuildSelectable();

    public static bool IsKeyboardKey(int vk) => vk is >= 0x08 and <= 0xFE;

    public static bool IsModifier(int vk) => ToModifier(vk) != KeyModifiers.None;

    public static KeyModifiers ToModifier(int vk) => vk switch
    {
        Shift or LShift or RShift => KeyModifiers.Shift,
        Control or LControl or RControl => KeyModifiers.Control,
        Alt or LAlt or RAlt => KeyModifiers.Alt,
        LWin or RWin => KeyModifiers.Windows,
        _ => KeyModifiers.None,
    };

    public static string GetName(int vk)
    {
        if (Names.TryGetValue(vk, out var name)) return name;
        var resolved = LayoutNameResolver?.Invoke(vk);
        return string.IsNullOrWhiteSpace(resolved) ? $"VK {vk:X2}" : resolved;
    }

    public static string Format(int vk, KeyModifiers modifiers)
    {
        var parts = new List<string>(5);
        if (modifiers.HasFlag(KeyModifiers.Control)) parts.Add("Ctrl");
        if (modifiers.HasFlag(KeyModifiers.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(KeyModifiers.Shift)) parts.Add("Shift");
        if (modifiers.HasFlag(KeyModifiers.Windows)) parts.Add("Win");
        parts.Add(GetName(vk));
        return string.Join(" + ", parts);
    }

    private static Dictionary<int, string> BuildNames()
    {
        var names = new Dictionary<int, string>
        {
            [0x08] = "Backspace", [0x09] = "Tab", [0x0D] = "Enter", [Shift] = "Shift", [Control] = "Ctrl",
            [Alt] = "Alt", [0x13] = "Pause", [0x14] = "Caps Lock", [0x1B] = "Esc", [0x20] = "Space",
            [0x21] = "Page Up", [0x22] = "Page Down", [0x23] = "End", [0x24] = "Home",
            [0x25] = "←", [0x26] = "↑", [0x27] = "→", [0x28] = "↓",
            [0x2C] = "Print Screen", [0x2D] = "Insert", [0x2E] = "Delete",
            [LWin] = "Win", [RWin] = "Right Win", [0x5D] = "Menu",
            [0x6A] = "Num *", [0x6B] = "Num +", [0x6C] = "Num Sep", [0x6D] = "Num -", [0x6E] = "Num .", [0x6F] = "Num /",
            [0x90] = "Num Lock", [0x91] = "Scroll Lock",
            [LShift] = "Left Shift", [RShift] = "Right Shift", [LControl] = "Left Ctrl", [RControl] = "Right Ctrl",
            [LAlt] = "Left Alt", [RAlt] = "Right Alt",
            [0xAD] = "Volume Mute", [0xAE] = "Volume Down", [0xAF] = "Volume Up",
            [0xB0] = "Next Track", [0xB1] = "Previous Track", [0xB2] = "Media Stop", [0xB3] = "Play/Pause",
        };
        for (var c = '0'; c <= '9'; c++) names[c] = c.ToString();
        for (var c = 'A'; c <= 'Z'; c++) names[c] = c.ToString();
        for (var i = 0; i <= 9; i++) names[0x60 + i] = $"Num {i}";
        for (var i = 0; i < 24; i++) names[F1 + i] = $"F{i + 1}";
        return names;
    }

    private static int[] BuildSelectable()
    {
        int[] oem = [0xBA, 0xBB, 0xBC, 0xBD, 0xBE, 0xBF, 0xC0, 0xDB, 0xDC, 0xDD, 0xDE, 0xDF, 0xE2];
        IEnumerable<int> letters = Enumerable.Range('A', 26), digits = Enumerable.Range('0', 10);
        var functions = Enumerable.Range(F1, 24);
        int[] first = [0x20, 0x0D, 0x09, 0x08, 0x1B, 0x25, 0x26, 0x27, 0x28];
        return first.Concat(letters).Concat(digits).Concat(functions).Concat(oem)
            .Concat(Names.Keys.Order()).Distinct()
            .Where(vk => vk is not (Shift or Control or Alt)) // sol/sağ sürümleri listede var
            .ToArray();
    }
}
