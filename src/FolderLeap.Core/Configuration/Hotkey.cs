namespace FolderLeap.Core;

[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 1,        // values are the MOD_* constants of the Windows RegisterHotKey function
    Ctrl = 2,
    Shift = 4,
    Win = 8,
}

/// <summary>
/// A global shortcut written as text, for example "Ctrl+Shift+Space".
/// <see cref="VirtualKey"/> is a Windows virtual-key code.
/// </summary>
public readonly record struct Hotkey(HotkeyModifiers Modifiers, int VirtualKey)
{
    static readonly Dictionary<string, int> NamedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Space"] = 0x20, ["Enter"] = 0x0D, ["Tab"] = 0x09, ["Esc"] = 0x1B, ["Backspace"] = 0x08,
        ["Insert"] = 0x2D, ["Delete"] = 0x2E, ["Home"] = 0x24, ["End"] = 0x23,
        ["PageUp"] = 0x21, ["PageDown"] = 0x22, ["Left"] = 0x25, ["Up"] = 0x26, ["Right"] = 0x27, ["Down"] = 0x28,
        ["Pause"] = 0x13,
    };

    /// <summary>
    /// On keyboards with an AltGr key (the Italian one, among others) Ctrl+Alt is how AltGr is sent:
    /// such a shortcut would fire while typing characters like @ or #.
    /// </summary>
    public bool ClashesWithAltGr =>
        (Modifiers & (HotkeyModifiers.Ctrl | HotkeyModifiers.Alt)) == (HotkeyModifiers.Ctrl | HotkeyModifiers.Alt)
        && (Modifiers & HotkeyModifiers.Win) == 0;

    /// <summary>Parses "Ctrl+Shift+Space", "Alt+F9", "Win+Shift+K". At least one modifier and exactly one key are required.</summary>
    public static bool TryParse(string? text, out Hotkey hotkey)
    {
        hotkey = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var modifiers = HotkeyModifiers.None;
        int key = 0;
        foreach (var raw in text.Split('+'))
        {
            string part = raw.Trim();
            HotkeyModifiers modifier = part.ToUpperInvariant() switch
            {
                "CTRL" or "CONTROL" => HotkeyModifiers.Ctrl,
                "ALT" => HotkeyModifiers.Alt,
                "SHIFT" => HotkeyModifiers.Shift,
                "WIN" or "WINDOWS" => HotkeyModifiers.Win,
                _ => HotkeyModifiers.None,
            };
            if (modifier != HotkeyModifiers.None)
            {
                if ((modifiers & modifier) != 0) return false;
                modifiers |= modifier;
                continue;
            }
            if (key != 0 || !TryParseKey(part, out key)) return false;
        }
        if (key == 0 || modifiers == HotkeyModifiers.None) return false;
        hotkey = new Hotkey(modifiers, key);
        return true;
    }

    static bool TryParseKey(string part, out int key)
    {
        key = 0;
        if (part.Length == 1)
        {
            char c = char.ToUpperInvariant(part[0]);
            if (c is >= 'A' and <= 'Z' or >= '0' and <= '9') { key = c; return true; }
            return false;
        }
        if (part.Length is 2 or 3 && (part[0] is 'F' or 'f')
            && int.TryParse(part.AsSpan(1), System.Globalization.NumberStyles.None, null, out int n) && n is >= 1 and <= 24)
        {
            key = 0x70 + n - 1;
            return true;
        }
        return NamedKeys.TryGetValue(part, out key);
    }

    public override string ToString()
    {
        var parts = new List<string>();
        if ((Modifiers & HotkeyModifiers.Ctrl) != 0) parts.Add("Ctrl");
        if ((Modifiers & HotkeyModifiers.Alt) != 0) parts.Add("Alt");
        if ((Modifiers & HotkeyModifiers.Shift) != 0) parts.Add("Shift");
        if ((Modifiers & HotkeyModifiers.Win) != 0) parts.Add("Win");
        int key = VirtualKey;
        string name = key is >= 'A' and <= 'Z' or >= '0' and <= '9' ? ((char)key).ToString()
            : key is >= 0x70 and <= 0x87 ? $"F{key - 0x70 + 1}"
            : NamedKeys.FirstOrDefault(p => p.Value == key).Key ?? $"0x{key:X2}";
        parts.Add(name);
        return string.Join('+', parts);
    }
}
