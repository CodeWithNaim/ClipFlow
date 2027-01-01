namespace ClipFlow.Models;

[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 1,
    Control = 2,
    Shift = 4,
    Win = 8
}

public class AppSettings
{
    // Default to Win + V (user can change to Ctrl+Shift+V, Alt+V, or any shortcut)
    public HotkeyModifiers Modifiers { get; set; } = HotkeyModifiers.Win;
    public int KeyCode { get; set; } = 0x56; // VK_V

    public int MaxHistoryItems { get; set; } = 500;
    public bool StartWithWindows { get; set; } = true;
    public bool PasteImmediately { get; set; } = true;
    public bool ShowNearCursor { get; set; } = true;
    public bool IsPaused { get; set; } = false;
    public bool PinnedAtTop { get; set; } = true;
    public string ThemeName { get; set; } = "DarkGlass";
    public string AccentHex { get; set; } = "#4A5060";

    public string GetHotkeyDisplay()
    {
        var parts = new List<string>();
        if (Modifiers.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");
        if (Modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");

        var keyName = ((System.Windows.Forms.Keys)KeyCode).ToString();
        if (keyName.Length == 2 && keyName.StartsWith("D") && char.IsDigit(keyName[1]))
            keyName = keyName[1].ToString();

        parts.Add(keyName);
        return string.Join(" + ", parts);
    }
}
