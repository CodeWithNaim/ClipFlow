using System;
using System.Windows;
using System.Windows.Media;
using ClipFlow.Models;
using Application = System.Windows.Application;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;

namespace ClipFlow.Services;

public static class ThemeService
{
    public static void ApplyTheme(AppSettings settings)
    {
        var res = Application.Current?.Resources;
        if (res == null) return;

        // Accent color
        var accent = ParseColor(settings.AccentHex, Color.FromRgb(74, 80, 96));
        var accentHover = Color.FromRgb(
            (byte)Math.Min(255, accent.R + 20),
            (byte)Math.Min(255, accent.G + 20),
            (byte)Math.Min(255, accent.B + 20));

        res["AccentBrush"] = new SolidColorBrush(accent);
        res["AccentHoverBrush"] = new SolidColorBrush(accentHover);

        // Theme palette
        switch (settings.ThemeName)
        {
            case "Midnight":
                res["GlassTintBrush"] = new SolidColorBrush(Color.FromArgb(0xB8, 0x0A, 0x0B, 0x10));
                res["HeaderTintBrush"] = new SolidColorBrush(Color.FromArgb(0x50, 0x00, 0x00, 0x00));
                res["CardBgBrush"] = new SolidColorBrush(Color.FromArgb(0x55, 0x16, 0x18, 0x22));
                res["CardHoverBrush"] = new SolidColorBrush(Color.FromArgb(0x80, 0x22, 0x26, 0x36));
                res["CardSelectedBrush"] = new SolidColorBrush(Color.FromArgb(0x88, 0x22, 0x2E, 0x4A));
                res["TextPrimary"] = new SolidColorBrush(Color.FromRgb(0xF3, 0xF4, 0xF6));
                res["TextSecondary"] = new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF));
                res["TextMuted"] = new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80));
                break;

            case "Ocean":
                res["GlassTintBrush"] = new SolidColorBrush(Color.FromArgb(0x8C, 0x0F, 0x1B, 0x2D));
                res["HeaderTintBrush"] = new SolidColorBrush(Color.FromArgb(0x40, 0x08, 0x10, 0x1C));
                res["CardBgBrush"] = new SolidColorBrush(Color.FromArgb(0x50, 0x1A, 0x2A, 0x42));
                res["CardHoverBrush"] = new SolidColorBrush(Color.FromArgb(0x75, 0x24, 0x38, 0x56));
                res["CardSelectedBrush"] = new SolidColorBrush(Color.FromArgb(0x85, 0x28, 0x42, 0x6A));
                res["TextPrimary"] = new SolidColorBrush(Color.FromRgb(0xF0, 0xF6, 0xFF));
                res["TextSecondary"] = new SolidColorBrush(Color.FromRgb(0x9D, 0xB4, 0xCE));
                res["TextMuted"] = new SolidColorBrush(Color.FromRgb(0x6E, 0x85, 0xA3));
                break;

            case "LightGlass":
                res["GlassTintBrush"] = new SolidColorBrush(Color.FromArgb(0xA8, 0xF1, 0xF4, 0xF9));
                res["HeaderTintBrush"] = new SolidColorBrush(Color.FromArgb(0x35, 0xFF, 0xFF, 0xFF));
                res["CardBgBrush"] = new SolidColorBrush(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF));
                res["CardHoverBrush"] = new SolidColorBrush(Color.FromArgb(0xC5, 0xFF, 0xFF, 0xFF));
                res["CardSelectedBrush"] = new SolidColorBrush(Color.FromArgb(0xDC, 0xE8, 0xEF, 0xFF));
                res["TextPrimary"] = new SolidColorBrush(Color.FromRgb(0x11, 0x18, 0x27));
                res["TextSecondary"] = new SolidColorBrush(Color.FromRgb(0x4B, 0x55, 0x63));
                res["TextMuted"] = new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80));
                break;

            default: // DarkGlass
                res["GlassTintBrush"] = new SolidColorBrush(Color.FromArgb(0x7A, 0x14, 0x17, 0x20));
                res["HeaderTintBrush"] = new SolidColorBrush(Color.FromArgb(0x30, 0x00, 0x00, 0x00));
                res["CardBgBrush"] = new SolidColorBrush(Color.FromArgb(0x48, 0x25, 0x29, 0x36));
                res["CardHoverBrush"] = new SolidColorBrush(Color.FromArgb(0x68, 0x30, 0x36, 0x48));
                res["CardSelectedBrush"] = new SolidColorBrush(Color.FromArgb(0x68, 0x2E, 0x3A, 0x59));
                res["TextPrimary"] = new SolidColorBrush(Color.FromRgb(0xF3, 0xF4, 0xF6));
                res["TextSecondary"] = new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF));
                res["TextMuted"] = new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80));
                break;
        }
    }

    private static Color ParseColor(string hex, Color fallback)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(hex))
                return (Color)ColorConverter.ConvertFromString(hex);
        }
        catch { }
        return fallback;
    }
}
