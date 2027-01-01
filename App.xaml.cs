using System;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows;
using ClipFlow.Models;
using ClipFlow.Services;
using ClipFlow.Views;
using Forms = System.Windows.Forms;

namespace ClipFlow;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private Forms.NotifyIcon? _trayIcon;
    private StorageService? _storage;
    private ClipboardMonitor? _monitor;
    private HotkeyService? _hotkeyService;
    private PasteService? _pasteService;
    private MainWindow? _mainWindow;
    private AppSettings? _settings;
    private Forms.ToolStripMenuItem? _pauseMenuItem;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
        };
        Forms.Application.ThreadException += (_, _) => { };

        _singleInstanceMutex = new Mutex(true, "ClipFlow_SingleInstance_Mutex", out bool createdNew);
        if (!createdNew)
        {
            System.Windows.MessageBox.Show(
                "ClipFlow is already running in the system tray.",
                "ClipFlow",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        _storage = new StorageService();
        _settings = _storage.LoadSettings();
        StorageService.SetStartWithWindows(_settings.StartWithWindows);
        ThemeService.ApplyTheme(_settings);

        _monitor = new ClipboardMonitor(_storage.ImagesDir)
        {
            IsPaused = _settings.IsPaused
        };

        _pasteService = new PasteService(_monitor);
        _hotkeyService = new HotkeyService();

        _mainWindow = new MainWindow(_storage, _monitor, _pasteService, _hotkeyService, _settings);

        _monitor.ClipCaptured += item => Dispatcher.Invoke(() => _mainWindow.OnClipCaptured(item));
        _hotkeyService.HotkeyPressed += ToggleMainWindow;
        _mainWindow.SettingsUpdated += OnSettingsUpdated;
        _mainWindow.PauseToggled += paused => UpdateTrayPauseText(paused);

        _monitor.Start();
        _hotkeyService.Start(_settings.Modifiers, _settings.KeyCode);

        SetupTrayIcon();

        bool startMinimized = e.Args.Contains("--minimized", StringComparer.OrdinalIgnoreCase);
        if (!startMinimized)
        {
            _mainWindow.ShowPopup();
        }
    }

    private void ToggleMainWindow()
    {
        if (_mainWindow == null) return;
        if (_mainWindow.IsVisible)
            _mainWindow.HidePopup();
        else
            _mainWindow.ShowPopup();
    }

    private void SetupTrayIcon()
    {
        _trayIcon = new Forms.NotifyIcon
        {
            Icon = CreateAppIcon(),
            Text = $"ClipFlow ({_settings?.GetHotkeyDisplay()})",
            Visible = true
        };

        _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(() => _mainWindow?.ShowPopup());

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open ClipFlow", null, (_, _) => Dispatcher.Invoke(() => _mainWindow?.ShowPopup()));

        _pauseMenuItem = new Forms.ToolStripMenuItem(_settings?.IsPaused == true ? "Resume Monitoring" : "Pause Monitoring");
        _pauseMenuItem.Click += (_, _) => Dispatcher.Invoke(TogglePauseFromTray);
        menu.Items.Add(_pauseMenuItem);

        menu.Items.Add("Settings...", null, (_, _) => Dispatcher.Invoke(() => _mainWindow?.OpenSettings()));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit ClipFlow", null, (_, _) => ShutdownApp());

        _trayIcon.ContextMenuStrip = menu;
    }

    private void TogglePauseFromTray()
    {
        if (_settings == null || _monitor == null || _storage == null || _mainWindow == null) return;
        _settings.IsPaused = !_settings.IsPaused;
        _monitor.IsPaused = _settings.IsPaused;
        _storage.SaveSettings(_settings);
        _mainWindow.UpdatePauseUI();
        UpdateTrayPauseText(_settings.IsPaused);
    }

    private void UpdateTrayPauseText(bool paused)
    {
        if (_pauseMenuItem != null)
            _pauseMenuItem.Text = paused ? "Resume Monitoring" : "Pause Monitoring";
    }

    private void OnSettingsUpdated(AppSettings settings)
    {
        _settings = settings;
        if (_trayIcon != null)
            _trayIcon.Text = $"ClipFlow ({settings.GetHotkeyDisplay()})";
    }

    private static Icon CreateAppIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var bgBrush = new SolidBrush(Color.FromArgb(79, 124, 255));
        g.FillEllipse(bgBrush, 2, 2, 28, 28);
        using var pen = new Pen(Color.White, 2.5f);
        g.DrawRectangle(pen, 10, 9, 12, 15);
        g.DrawLine(pen, 13, 7, 19, 7);
        return Icon.FromHandle(bmp.GetHicon());
    }

    private void ShutdownApp()
    {
        _hotkeyService?.Dispose();
        _monitor?.Dispose();
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        Shutdown();
    }
}
