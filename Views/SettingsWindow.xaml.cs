using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ClipFlow.Models;
using ClipFlow.Services;

namespace ClipFlow.Views;

public partial class SettingsWindow : Window
{
    private readonly HotkeyService? _hotkeyService;
    private HotkeyModifiers _modifiers;
    private int _keyCode;
    private string _accentHex;
    private bool _isRecording;

    public AppSettings UpdatedSettings { get; private set; }

    public SettingsWindow(AppSettings current, HotkeyService? hotkeyService = null)
    {
        InitializeComponent();
        _hotkeyService = hotkeyService;

        UpdatedSettings = new AppSettings
        {
            Modifiers = current.Modifiers,
            KeyCode = current.KeyCode,
            MaxHistoryItems = current.MaxHistoryItems,
            StartWithWindows = current.StartWithWindows,
            PasteImmediately = current.PasteImmediately,
            ShowNearCursor = current.ShowNearCursor,
            IsPaused = current.IsPaused,
            PinnedAtTop = current.PinnedAtTop,
            ThemeName = current.ThemeName,
            AccentHex = current.AccentHex
        };

        _modifiers = current.Modifiers;
        _keyCode = current.KeyCode;
        _accentHex = current.AccentHex;

        HotkeyText.Text = UpdatedSettings.GetHotkeyDisplay();
        StartWithWinCheck.IsChecked = current.StartWithWindows;
        PasteImmediatelyCheck.IsChecked = current.PasteImmediately;
        ShowNearCursorCheck.IsChecked = current.ShowNearCursor;
        MaxItemsBox.Text = current.MaxHistoryItems.ToString();

        PinTopRadio.IsChecked = current.PinnedAtTop;
        PinBottomRadio.IsChecked = !current.PinnedAtTop;

        switch (current.ThemeName)
        {
            case "Midnight": ThemeMidnight.IsChecked = true; break;
            case "Ocean": ThemeOcean.IsChecked = true; break;
            case "LightGlass": ThemeLightGlass.IsChecked = true; break;
            default: ThemeDarkGlass.IsChecked = true; break;
        }

        UpdateAccentPreview(_accentHex);
        RefreshWinHistoryStatus();
    }

    private void UpdateAccentPreview(string hex)
    {
        _accentHex = hex;
        SelectedAccentLabel.Text = hex;
        try
        {
            var color = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);
            SelectedAccentPreview.Background = new SolidColorBrush(color);
        }
        catch { }
    }

    private void AccentSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string hex)
        {
            UpdateAccentPreview(hex);
        }
    }

    private void RefreshWinHistoryStatus()
    {
        bool enabled = StorageService.IsWindowsClipboardHistoryEnabled();
        if (enabled)
        {
            WinHistoryStatus.Text = "Windows Clipboard History is ON";
            WinHistoryStatus.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(245, 158, 11));
            ToggleWinHistoryBtn.Content = "Disable Win+V";
        }
        else
        {
            WinHistoryStatus.Text = "Windows Clipboard History is OFF";
            WinHistoryStatus.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(16, 185, 129));
            ToggleWinHistoryBtn.Content = "Enable Win+V";
        }
    }

    private void ToggleWinHistoryBtn_Click(object sender, RoutedEventArgs e)
    {
        bool currentlyEnabled = StorageService.IsWindowsClipboardHistoryEnabled();
        StorageService.SetWindowsClipboardHistory(!currentlyEnabled);
        RefreshWinHistoryStatus();
    }

    private void RecordBtn_Click(object sender, RoutedEventArgs e)
    {
        _isRecording = !_isRecording;
        if (_isRecording)
        {
            _hotkeyService?.SetSuspended(true);
            RecordBtn.Content = "Press Keys...";
            HotkeyText.Text = "Waiting for shortcut...";
            HotkeyBox.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(79, 124, 255));
        }
        else
        {
            StopRecording();
        }
    }

    private void StopRecording()
    {
        _isRecording = false;
        _hotkeyService?.SetSuspended(false);
        RecordBtn.Content = "Record Shortcut";
        HotkeyBox.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(54, 60, 78));
        UpdateHotkeyPreview();
    }

    private void UpdateHotkeyPreview()
    {
        var temp = new AppSettings { Modifiers = _modifiers, KeyCode = _keyCode };
        HotkeyText.Text = temp.GetHotkeyDisplay();
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!_isRecording)
        {
            if (e.Key == Key.Escape)
            {
                DialogResult = false;
                Close();
            }
            return;
        }

        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.LeftCtrl || key == Key.RightCtrl ||
            key == Key.LeftAlt || key == Key.RightAlt ||
            key == Key.LeftShift || key == Key.RightShift ||
            key == Key.LWin || key == Key.RWin)
        {
            return;
        }

        var mods = HotkeyModifiers.None;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) mods |= HotkeyModifiers.Control;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= HotkeyModifiers.Alt;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= HotkeyModifiers.Shift;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows) ||
            Win32Interop.IsKeyDown(Win32Interop.VK_LWIN) ||
            Win32Interop.IsKeyDown(Win32Interop.VK_RWIN))
        {
            mods |= HotkeyModifiers.Win;
        }

        if (mods == HotkeyModifiers.None)
        {
            HotkeyText.Text = "Include Win, Ctrl, Alt, or Shift!";
            return;
        }

        _modifiers = mods;
        _keyCode = KeyInterop.VirtualKeyFromKey(key);
        StopRecording();
    }

    private void PresetWinV_Click(object sender, RoutedEventArgs e)
    {
        _modifiers = HotkeyModifiers.Win;
        _keyCode = 0x56;
        StopRecording();
    }

    private void PresetCtrlShiftV_Click(object sender, RoutedEventArgs e)
    {
        _modifiers = HotkeyModifiers.Control | HotkeyModifiers.Shift;
        _keyCode = 0x56;
        StopRecording();
    }

    private void PresetAltV_Click(object sender, RoutedEventArgs e)
    {
        _modifiers = HotkeyModifiers.Alt;
        _keyCode = 0x56;
        StopRecording();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
            DragMove();
    }

    private void SaveBtn_Click(object sender, RoutedEventArgs e)
    {
        UpdatedSettings.Modifiers = _modifiers;
        UpdatedSettings.KeyCode = _keyCode;
        UpdatedSettings.StartWithWindows = StartWithWinCheck.IsChecked == true;
        UpdatedSettings.PasteImmediately = PasteImmediatelyCheck.IsChecked == true;
        UpdatedSettings.ShowNearCursor = ShowNearCursorCheck.IsChecked == true;
        UpdatedSettings.PinnedAtTop = PinTopRadio.IsChecked == true;
        UpdatedSettings.AccentHex = _accentHex;

        if (ThemeMidnight.IsChecked == true) UpdatedSettings.ThemeName = "Midnight";
        else if (ThemeOcean.IsChecked == true) UpdatedSettings.ThemeName = "Ocean";
        else if (ThemeLightGlass.IsChecked == true) UpdatedSettings.ThemeName = "LightGlass";
        else UpdatedSettings.ThemeName = "DarkGlass";

        if (int.TryParse(MaxItemsBox.Text.Trim(), out int maxItems) && maxItems >= 20 && maxItems <= 5000)
        {
            UpdatedSettings.MaxHistoryItems = maxItems;
        }

        DialogResult = true;
        Close();
    }

    private void CancelBtn_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
