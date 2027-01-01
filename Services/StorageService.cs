using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Win32;
using ClipFlow.Models;

namespace ClipFlow.Services;

public class StorageService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public string DataDir { get; }
    public string ImagesDir { get; }
    public string FormatsDir { get; }
    private string HistoryPath => Path.Combine(DataDir, "history.json");
    private string SettingsPath => Path.Combine(DataDir, "settings.json");
    private string RecentEmojisPath => Path.Combine(DataDir, "recent_emojis.json");

    private const string StartupRegKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupAppName = "ClipFlow";
    private const string WindowsClipboardRegKey = @"Software\Microsoft\Clipboard";

    public StorageService()
    {
        DataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ClipFlow");
        ImagesDir = Path.Combine(DataDir, "images");
        FormatsDir = Path.Combine(DataDir, "formats");
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(ImagesDir);
        Directory.CreateDirectory(FormatsDir);
    }

    public AppSettings LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (settings != null) return settings;
            }
        }
        catch { }
        return new AppSettings();
    }

    public void SaveSettings(AppSettings settings)
    {
        try
        {
            var json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(SettingsPath, json);
            SetStartWithWindows(settings.StartWithWindows);
        }
        catch { }
    }

    public List<ClipItem> LoadHistory()
    {
        try
        {
            if (File.Exists(HistoryPath))
            {
                var json = File.ReadAllText(HistoryPath);
                var items = JsonSerializer.Deserialize<List<ClipItem>>(json, JsonOptions);
                if (items != null)
                {
                    foreach (var item in items)
                    {
                        if (item.Type == ClipType.Image && !string.IsNullOrEmpty(item.ImageFileName))
                        {
                            item.ImageFullPath = Path.Combine(ImagesDir, item.ImageFileName);
                        }
                        if (!string.IsNullOrEmpty(item.FormatsFileName))
                        {
                            item.FormatsFullPath = Path.Combine(FormatsDir, item.FormatsFileName);
                        }
                    }
                    return items;
                }
            }
        }
        catch { }
        return new List<ClipItem>();
    }

    public void SaveHistory(IEnumerable<ClipItem> items)
    {
        try
        {
            var list = items.ToList();
            var json = JsonSerializer.Serialize(list, JsonOptions);
            File.WriteAllText(HistoryPath, json);
        }
        catch { }
    }

    public List<string> LoadRecentEmojis()
    {
        try
        {
            if (File.Exists(RecentEmojisPath))
            {
                var json = File.ReadAllText(RecentEmojisPath);
                var list = JsonSerializer.Deserialize<List<string>>(json, JsonOptions);
                if (list != null) return list;
            }
        }
        catch { }
        return new List<string>();
    }

    public void SaveRecentEmojis(IEnumerable<string> emojis)
    {
        try
        {
            var json = JsonSerializer.Serialize(emojis.Take(24).ToList(), JsonOptions);
            File.WriteAllText(RecentEmojisPath, json);
        }
        catch { }
    }

    public void DeleteImageFile(ClipItem item)
    {
        if (item.Type == ClipType.Image && !string.IsNullOrEmpty(item.ImageFullPath))
        {
            try
            {
                if (File.Exists(item.ImageFullPath))
                    File.Delete(item.ImageFullPath);
            }
            catch { }
        }
        if (!string.IsNullOrEmpty(item.FormatsFullPath))
        {
            try
            {
                if (File.Exists(item.FormatsFullPath))
                    File.Delete(item.FormatsFullPath);
            }
            catch { }
        }
    }

    public static void SetStartWithWindows(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(StartupRegKey, writable: true);
            if (key == null) return;

            if (enable)
            {
                var exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
                if (!string.IsNullOrEmpty(exePath))
                {
                    key.SetValue(StartupAppName, $"\"{exePath}\" --minimized");
                }

                // Ensure Windows 11 StartupApproved\Run marks ClipFlow as Enabled
                using var approvedKey = Registry.CurrentUser.CreateSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", writable: true);
                approvedKey?.SetValue(StartupAppName, new byte[] { 0x02, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
            }
            else
            {
                key.DeleteValue(StartupAppName, throwOnMissingValue: false);
            }
        }
        catch { }
    }

    public static bool IsWindowsClipboardHistoryEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(WindowsClipboardRegKey, writable: false);
            var val = key?.GetValue("EnableClipboardHistory");
            if (val is int intVal) return intVal != 0;
        }
        catch { }
        return false;
    }

    public static void SetWindowsClipboardHistory(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(WindowsClipboardRegKey, writable: true);
            key?.SetValue("EnableClipboardHistory", enabled ? 1 : 0, RegistryValueKind.DWord);

            using var advKey = Registry.CurrentUser.CreateSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", writable: true);
            if (advKey != null)
            {
                var current = advKey.GetValue("DisabledHotkeys") as string ?? string.Empty;
                if (!enabled)
                {
                    if (!current.Contains('V', StringComparison.OrdinalIgnoreCase))
                        advKey.SetValue("DisabledHotkeys", current + "V", RegistryValueKind.String);
                }
                else
                {
                    var cleaned = current.Replace("V", "", StringComparison.OrdinalIgnoreCase);
                    if (string.IsNullOrEmpty(cleaned))
                        advKey.DeleteValue("DisabledHotkeys", throwOnMissingValue: false);
                    else
                        advKey.SetValue("DisabledHotkeys", cleaned, RegistryValueKind.String);
                }
            }
        }
        catch { }
    }
}
