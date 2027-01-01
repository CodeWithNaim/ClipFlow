using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using ClipFlow.Models;
using ClipFlow.Services;

namespace ClipFlow.Views;

public partial class MainWindow : Window
{
    private readonly StorageService _storage;
    private readonly ClipboardMonitor _monitor;
    private readonly PasteService _pasteService;
    private readonly HotkeyService _hotkeyService;
    private AppSettings _settings;

    private readonly List<ClipItem> _allItems = new();
    private readonly ObservableCollection<ClipItem> _filteredItems = new();
    private readonly List<string> _recentEmojis = new();

    private string _currentMode = "Clipboard";
    private string _currentFilter = "All";
    private ClipItem? _editingItem;
    private bool _isSettingsOpen;

    // Confirmation & Undo/Redo stacks
    private Action? _pendingConfirmAction;
    private readonly Stack<List<ClipItem>> _undoStack = new();
    private readonly Stack<List<ClipItem>> _redoStack = new();

    // Drag-to-reorder state
    private System.Windows.Point _dragStartPoint;
    private ClipItem? _dragItem;
    private ListBoxItem? _dragContainer;
    private bool _isDragging;
    private bool _dragMovedSignificantly;

    // Click-outside hook for WS_EX_NOACTIVATE mode
    private IntPtr _mouseHookId = IntPtr.Zero;
    private Win32Interop.LowLevelMouseProc? _mouseProc;

    // 60-144Hz Smooth Scroll interpolation state
    private readonly Dictionary<ScrollViewer, double> _scrollTargets = new();
    private bool _isSmoothScrollRunning;

    public event Action<AppSettings>? SettingsUpdated;
    public event Action<bool>? PauseToggled;

    public MainWindow(
        StorageService storage,
        ClipboardMonitor monitor,
        PasteService pasteService,
        HotkeyService hotkeyService,
        AppSettings settings)
    {
        InitializeComponent();

        _storage = storage;
        _monitor = monitor;
        _pasteService = pasteService;
        _hotkeyService = hotkeyService;
        _settings = settings;

        ClipsList.ItemsSource = _filteredItems;

        LoadInitialData();
        UpdatePauseUI();
        UpdateUndoRedoButtons();
        System.Threading.Tasks.Task.Run(() => _ = EmojiCatalog.All);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        Win32Interop.EnableAcrylicBlur(hwnd);
        Win32Interop.SetNoActivate(hwnd, true);
        HwndSource.FromHwnd(hwnd)?.AddHook(GlassKeepAliveWndProc);
    }

    private IntPtr GlassKeepAliveWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // Keep DWM Acrylic backdrop active even when WS_EX_NOACTIVATE prevents focus stealing
        const int WM_NCACTIVATE = 0x0086;
        if (msg == WM_NCACTIVATE && wParam == IntPtr.Zero && IsVisible)
        {
            handled = true;
            return Win32Interop.DefWindowProc(hwnd, WM_NCACTIVATE, (IntPtr)1, IntPtr.Zero);
        }
        return IntPtr.Zero;
    }

    private void LoadInitialData()
    {
        _allItems.Clear();
        _allItems.AddRange(_storage.LoadHistory());
        SortPinnedItems();

        _recentEmojis.Clear();
        _recentEmojis.AddRange(_storage.LoadRecentEmojis());

        ApplyFilter();
    }

    public void OnClipCaptured(ClipItem newItem)
    {
        var existing = _allItems.FirstOrDefault(x => x.ContentHash == newItem.ContentHash);
        if (existing != null)
        {
            existing.LastUsedAt = DateTime.Now;
            existing.SourceApp = newItem.SourceApp;
            if (newItem.Type == ClipType.Image && newItem.ImageFullPath != existing.ImageFullPath)
                _storage.DeleteImageFile(newItem);

            _allItems.Remove(existing);
            InsertSorted(existing);
        }
        else
        {
            InsertSorted(newItem);
            TrimHistory();
        }

        _storage.SaveHistory(_allItems);
        ApplyFilter();
    }

    private void InsertSorted(ClipItem item)
    {
        if (item.IsPinned)
        {
            if (_settings.PinnedAtTop)
            {
                _allItems.Insert(0, item);
            }
            else
            {
                int firstPinned = _allItems.FindIndex(x => x.IsPinned);
                if (firstPinned < 0) _allItems.Add(item);
                else _allItems.Insert(firstPinned, item);
            }
        }
        else
        {
            if (_settings.PinnedAtTop)
            {
                int idx = _allItems.FindIndex(x => !x.IsPinned);
                if (idx < 0) _allItems.Add(item);
                else _allItems.Insert(idx, item);
            }
            else
            {
                _allItems.Insert(0, item);
            }
        }
    }

    private void SortPinnedItems()
    {
        var pinned = _allItems.Where(x => x.IsPinned).ToList();
        var unpinned = _allItems.Where(x => !x.IsPinned).ToList();
        _allItems.Clear();
        if (_settings.PinnedAtTop)
        {
            _allItems.AddRange(pinned);
            _allItems.AddRange(unpinned);
        }
        else
        {
            _allItems.AddRange(unpinned);
            _allItems.AddRange(pinned);
        }
    }

    private void TrimHistory()
    {
        var unpinned = _allItems.Where(x => !x.IsPinned).ToList();
        if (unpinned.Count <= _settings.MaxHistoryItems) return;

        int toRemove = unpinned.Count - _settings.MaxHistoryItems;
        for (int i = unpinned.Count - 1; i >= 0 && toRemove > 0; i--)
        {
            var victim = unpinned[i];
            _allItems.Remove(victim);
            _storage.DeleteImageFile(victim);
            toRemove--;
        }
    }

    public void ShowPopup()
    {
        _pasteService.CaptureTargetWindow();

        if (_settings.ShowNearCursor &&
            Win32Interop.TryGetCaretOrCursorAnchor(_pasteService.TargetWindow, out var pt))
        {
            var screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(pt.X, pt.Y));
            var workArea = screen.WorkingArea;

            var source = PresentationSource.FromVisual(this);
            double dpiX = source?.CompositionTarget?.TransformFromDevice.M11 ?? 1.0;
            double dpiY = source?.CompositionTarget?.TransformFromDevice.M22 ?? 1.0;

            double anchorX = pt.X * dpiX;
            double anchorY = pt.Y * dpiY;
            double waLeft = workArea.Left * dpiX;
            double waTop = workArea.Top * dpiY;
            double waRight = workArea.Right * dpiX;
            double waBottom = workArea.Bottom * dpiY;

            // Diagonal offset from cursor/caret so it never covers the text field
            double left = anchorX + 28;
            if (left + Width > waRight - 10)
                left = anchorX - Width - 28;
            if (left < waLeft + 10)
                left = Math.Max(waLeft + 10, Math.Min(anchorX - Width / 2, waRight - Width - 10));

            double top = anchorY - Height - 24;
            if (top < waTop + 10)
                top = anchorY + 28;
            if (top + Height > waBottom - 10)
                top = Math.Max(waTop + 10, waBottom - Height - 10);

            Left = left;
            Top = top;
        }
        else
        {
            var workArea = SystemParameters.WorkArea;
            Left = workArea.Left + (workArea.Width - Width) / 2;
            Top = workArea.Top + (workArea.Height - Height) / 2;
        }

        _editingItem = null;
        EditOverlay.Visibility = Visibility.Collapsed;
        HideConfirm();

        WindowState = WindowState.Normal;
        var hwnd = new WindowInteropHelper(this).Handle;
        Win32Interop.SetNoActivate(hwnd, true);

        Show();
        Win32Interop.SendMessage(hwnd, 0x0086, (IntPtr)1, IntPtr.Zero);
        StartOutsideClickHook();

        SearchBox.Clear();
        RefreshCurrentView();

        if (_currentMode == "Clipboard" && _filteredItems.Count > 0)
            ClipsList.SelectedIndex = 0;
    }

    public void HidePopup()
    {
        StopOutsideClickHook();
        Hide();
    }

    private void StartOutsideClickHook()
    {
        if (_mouseHookId != IntPtr.Zero) return;
        _mouseProc = OutsideMouseHookCallback;
        using var curProc = System.Diagnostics.Process.GetCurrentProcess();
        using var curMod = curProc.MainModule;
        var hMod = Win32Interop.GetModuleHandle(curMod?.ModuleName);
        _mouseHookId = Win32Interop.SetWindowsHookEx(Win32Interop.WH_MOUSE_LL, _mouseProc, hMod, 0);
    }

    private void StopOutsideClickHook()
    {
        if (_mouseHookId != IntPtr.Zero)
        {
            Win32Interop.UnhookWindowsHookEx(_mouseHookId);
            _mouseHookId = IntPtr.Zero;
        }
    }

    private IntPtr OutsideMouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && IsVisible && !_isSettingsOpen)
        {
            int msg = wParam.ToInt32();
            if (msg == Win32Interop.WM_LBUTTONDOWN || msg == Win32Interop.WM_RBUTTONDOWN)
            {
                var info = System.Runtime.InteropServices.Marshal.PtrToStructure<Win32Interop.MSLLHOOKSTRUCT>(lParam);
                Dispatcher.BeginInvoke(() =>
                {
                    if (!IsVisible || _isSettingsOpen) return;
                    var source = PresentationSource.FromVisual(this);
                    double dpiX = source?.CompositionTarget?.TransformFromDevice.M11 ?? 1.0;
                    double dpiY = source?.CompositionTarget?.TransformFromDevice.M22 ?? 1.0;
                    double x = info.pt.X * dpiX;
                    double y = info.pt.Y * dpiY;

                    if (x < Left || x > Left + Width || y < Top || y > Top + Height)
                    {
                        HidePopup();
                    }
                });
            }
        }
        return Win32Interop.CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
    }

    private void SearchBox_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        Win32Interop.SetNoActivate(hwnd, false);
        Activate();
        SearchBox.Focus();
    }

    private void RefreshCurrentView()
    {
        if (_currentMode == "Emoji")
            ApplyEmojiFilter();
        else
            ApplyFilter();
    }

    private void ApplyFilter()
    {
        var query = SearchBox?.Text?.Trim() ?? string.Empty;

        IEnumerable<ClipItem> items = _allItems;

        items = _currentFilter switch
        {
            "Pinned" => items.Where(x => x.IsPinned),
            "Text" => items.Where(x => x.Type == ClipType.Text),
            "Image" => items.Where(x => x.Type == ClipType.Image),
            "Link" => items.Where(x => x.Type == ClipType.Link),
            "Files" => items.Where(x => x.Type == ClipType.Files),
            "Color" => items.Where(x => x.Type == ClipType.Color),
            _ => items
        };

        if (!string.IsNullOrEmpty(query))
        {
            items = items.Where(x =>
                x.TextContent.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                x.SourceApp.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                x.TypeBadge.Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        _filteredItems.Clear();
        foreach (var item in items)
            _filteredItems.Add(item);

        CountBadge.Text = _allItems.Count.ToString();
        if (_currentMode == "Clipboard")
            EmptyState.Visibility = _filteredItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        if (_filteredItems.Count > 0 && ClipsList.SelectedIndex < 0)
            ClipsList.SelectedIndex = 0;
    }

    private void ApplyEmojiFilter()
    {
        var query = SearchBox?.Text?.Trim() ?? string.Empty;
        var rows = EmojiCatalog.GetVirtualizedRows(query, _recentEmojis);
        EmojiListBox.ItemsSource = rows;
        if (_currentMode == "Emoji")
            EmptyState.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void EmojiJump_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string sectionTitle)
        {
            if (!string.IsNullOrEmpty(SearchBox.Text))
                SearchBox.Clear();

            if (EmojiListBox.ItemsSource is IEnumerable<EmojiRow> rows)
            {
                var rowList = rows.ToList();
                var target = rowList.FirstOrDefault(r => r.IsHeader && r.HeaderTitle == sectionTitle);
                if (target != null && rowList.Count > 0)
                {
                    // Scrolling to the end first forces ScrollIntoView(target) to align target at the TOP
                    EmojiListBox.ScrollIntoView(rowList[^1]);
                    EmojiListBox.UpdateLayout();
                    EmojiListBox.ScrollIntoView(target);
                }
            }
        }
    }

    private async void ExecutePaste(ClipItem? item, bool plainTextOnly = false)
    {
        if (item == null) return;

        item.LastUsedAt = DateTime.Now;
        var snapshot = _allItems.ToList();
        _ = Task.Run(() => _storage.SaveHistory(snapshot));

        if (_settings.PasteImmediately)
        {
            await _pasteService.PasteItemAsync(item, plainTextOnly, HidePopup);
        }
        else
        {
            HidePopup();
            _pasteService.CopyToClipboard(item, plainTextOnly);
        }
    }

    private async void EmojiBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is EmojiEntry entry)
        {
            _recentEmojis.Remove(entry.Glyph);
            _recentEmojis.Insert(0, entry.Glyph);
            if (_recentEmojis.Count > 24)
                _recentEmojis.RemoveRange(24, _recentEmojis.Count - 24);
            _storage.SaveRecentEmojis(_recentEmojis);

            var tempClip = new ClipItem
            {
                Type = ClipType.Text,
                TextContent = entry.Glyph
            };
            await _pasteService.PasteItemAsync(tempClip, plainTextOnly: true, HidePopup);
        }
    }

    private void Mode_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        if (sender is System.Windows.Controls.RadioButton rb && rb.Tag is string mode)
        {
            _currentMode = mode;
            bool isEmoji = mode == "Emoji";

            ClipFilterStrip.Visibility = isEmoji ? Visibility.Collapsed : Visibility.Visible;
            ClipsList.Visibility = isEmoji ? Visibility.Collapsed : Visibility.Visible;
            EmojiPanel.Visibility = isEmoji ? Visibility.Visible : Visibility.Collapsed;
            SearchPlaceholder.Text = isEmoji ? "Search all emojis (e.g. heart, fire, laugh)..." : "Search clipboard...";

            RefreshCurrentView();
            SearchBox.Focus();
        }
    }

    // Safe ancestor lookup that handles non-Visual ContentElements (e.g. TextBlock Run)
    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current != null)
        {
            if (current is T target)
                return target;

            if (current is Visual || current is System.Windows.Media.Media3D.Visual3D)
                current = VisualTreeHelper.GetParent(current);
            else
                current = LogicalTreeHelper.GetParent(current);
        }
        return null;
    }

    // Live Animated Drag-to-Reorder
    private void ClipsList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragItem = null;
        _dragContainer = null;
        _isDragging = false;
        _dragMovedSignificantly = false;

        if (e.OriginalSource is DependencyObject dep)
        {
            if (FindAncestor<System.Windows.Controls.Button>(dep) != null)
                return;

            var lbi = FindAncestor<ListBoxItem>(dep);
            if (lbi != null)
            {
                _dragContainer = lbi;
                _dragItem = lbi.DataContext as ClipItem;
                _dragStartPoint = e.GetPosition(ClipsList);
            }
        }
    }

    private void ClipsList_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragItem == null)
            return;

        var currentPos = e.GetPosition(ClipsList);
        double deltaY = currentPos.Y - _dragStartPoint.Y;

        if (!_isDragging)
        {
            if (Math.Abs(deltaY) < SystemParameters.MinimumVerticalDragDistance)
                return;

            _isDragging = true;
            _dragMovedSignificantly = true;
            ClipsList.CaptureMouse();
            PushUndoSnapshot();

            _dragContainer = ClipsList.ItemContainerGenerator.ContainerFromItem(_dragItem) as ListBoxItem;
            if (_dragContainer != null)
                SetDraggedVisualState(_dragContainer, true);
        }

        _dragContainer = ClipsList.ItemContainerGenerator.ContainerFromItem(_dragItem) as ListBoxItem;
        if (_dragContainer != null)
            SetContainerTranslateY(_dragContainer, deltaY);

        e.Handled = true;

        int currentIndex = _filteredItems.IndexOf(_dragItem);
        if (currentIndex < 0) return;

        for (int i = 0; i < _filteredItems.Count; i++)
        {
            if (i == currentIndex) continue;
            if (ClipsList.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem targetContainer)
                continue;
            if (!targetContainer.IsLoaded || !ClipsList.IsAncestorOf(targetContainer))
                continue;

            var topLeft = targetContainer.TransformToAncestor(ClipsList).Transform(new System.Windows.Point(0, 0));
            double midY = topLeft.Y + targetContainer.ActualHeight / 2;

            bool shouldSwapDown = i > currentIndex && currentPos.Y > midY;
            bool shouldSwapUp = i < currentIndex && currentPos.Y < midY;

            if (shouldSwapDown || shouldSwapUp)
            {
                var targetItem = _filteredItems[i];
                double dragHeight = (_dragContainer?.ActualHeight ?? 60) + 7;
                double targetHeight = targetContainer.ActualHeight + 7;

                // Displaced item moves by the dragged item's height;
                // dragged item's slot anchor shifts by the target item's height.
                double displacedSlideFrom = shouldSwapDown ? dragHeight : -dragHeight;
                double anchorShift = shouldSwapDown ? targetHeight : -targetHeight;

                if (_dragContainer != null)
                {
                    SetDraggedVisualState(_dragContainer, false);
                    SetContainerTranslateY(_dragContainer, 0);
                }

                _filteredItems.Move(currentIndex, i);
                int allOld = _allItems.IndexOf(_dragItem);
                int allNew = _allItems.IndexOf(targetItem);
                if (allOld >= 0 && allNew >= 0)
                {
                    _allItems.RemoveAt(allOld);
                    _allItems.Insert(allNew, _dragItem);
                }

                _dragStartPoint = new System.Windows.Point(_dragStartPoint.X, _dragStartPoint.Y + anchorShift);

                var movedItem = _dragItem;
                var displacedItem = targetItem;
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render, () =>
                {
                    if (ClipsList.ItemContainerGenerator.ContainerFromItem(displacedItem) is ListBoxItem displaced)
                    {
                        AnimateSlideY(displaced, displacedSlideFrom, 0);
                    }

                    if (_isDragging && movedItem != null &&
                        ClipsList.ItemContainerGenerator.ContainerFromItem(movedItem) is ListBoxItem newDragContainer)
                    {
                        _dragContainer = newDragContainer;
                        SetDraggedVisualState(_dragContainer, true);
                        var posNow = Mouse.GetPosition(ClipsList);
                        SetContainerTranslateY(_dragContainer, posNow.Y - _dragStartPoint.Y);
                    }
                });
                break;
            }
        }
    }

    private void ClipsList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDragging)
        {
            ClipsList.ReleaseMouseCapture();
            for (int idx = 0; idx < _filteredItems.Count; idx++)
            {
                if (ClipsList.ItemContainerGenerator.ContainerFromIndex(idx) is ListBoxItem lbi)
                {
                    SetDraggedVisualState(lbi, false);
                    if (ReferenceEquals(lbi.DataContext, _dragItem))
                        AnimateSlideY(lbi, GetContainerTranslateY(lbi), 0);
                    else
                        SetContainerTranslateY(lbi, 0);
                }
            }
            _isDragging = false;
            _dragItem = null;
            _dragContainer = null;
            _storage.SaveHistory(_allItems);
            e.Handled = true;
            return;
        }

        if (!_dragMovedSignificantly && _dragItem != null)
        {
            var clicked = _dragItem;
            _dragItem = null;
            _dragContainer = null;
            ExecutePaste(clicked);
        }
        else
        {
            _dragItem = null;
            _dragContainer = null;
        }
    }

    private static TransformGroup EnsureTransformGroup(ListBoxItem item)
    {
        if (item.RenderTransform is TransformGroup tg &&
            !tg.IsFrozen &&
            tg.Children.Count == 2 &&
            tg.Children[0] is ScaleTransform &&
            tg.Children[1] is TranslateTransform)
        {
            return tg;
        }

        var group = new TransformGroup();
        group.Children.Add(new ScaleTransform(1, 1));
        group.Children.Add(new TranslateTransform(0, 0));
        item.RenderTransform = group;
        return group;
    }

    private static void SetDraggedVisualState(ListBoxItem item, bool active)
    {
        System.Windows.Controls.Panel.SetZIndex(item, active ? 999 : 0);
        item.Opacity = active ? 0.92 : 1.0;
        var tg = EnsureTransformGroup(item);
        if (tg.Children[0] is ScaleTransform st)
        {
            st.ScaleX = active ? 1.02 : 1.0;
            st.ScaleY = active ? 1.02 : 1.0;
        }
    }

    private static void SetContainerTranslateY(ListBoxItem item, double y)
    {
        var tg = EnsureTransformGroup(item);
        if (tg.Children[1] is TranslateTransform tt)
        {
            tt.BeginAnimation(TranslateTransform.YProperty, null);
            tt.Y = y;
        }
    }

    private static double GetContainerTranslateY(ListBoxItem item)
    {
        if (item.RenderTransform is TransformGroup tg && tg.Children.Count >= 2 && tg.Children[1] is TranslateTransform tt)
            return tt.Y;
        return 0;
    }

    private static void AnimateSlideY(ListBoxItem item, double fromY, double toY)
    {
        var tg = EnsureTransformGroup(item);
        if (tg.Children[1] is TranslateTransform tt)
        {
            var anim = new DoubleAnimation(fromY, toY, TimeSpan.FromMilliseconds(160))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            tt.BeginAnimation(TranslateTransform.YProperty, anim);
        }
    }

    private void CardPin_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement fe && fe.Tag is ClipItem item)
            TogglePin(item);
    }

    private void CardPlain_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement fe && fe.Tag is ClipItem item)
            ExecutePaste(item, plainTextOnly: true);
    }

    private void CardEdit_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement fe && fe.Tag is ClipItem item)
        {
            _editingItem = item;
            EditTextBox.Text = item.TextContent;
            EditOverlay.Visibility = Visibility.Visible;
            EditTextBox.Focus();
        }
    }

    private void CardDelete_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement fe && fe.Tag is ClipItem item)
            RequestDelete(item);
    }

    private void RequestDelete(ClipItem item)
    {
        if (item.IsPinned)
            ShowConfirm("Delete this pinned item?", "Delete", () => PerformDelete(new[] { item }));
        else
            PerformDelete(new[] { item });
    }

    private void ClearUnpinnedBtn_Click(object sender, RoutedEventArgs e)
    {
        var unpinned = _allItems.Where(x => !x.IsPinned).ToList();
        if (unpinned.Count == 0) return;
        ShowConfirm($"Clear {unpinned.Count} unpinned item(s)?", "Clear All", () => PerformDelete(unpinned));
    }

    private void PushUndoSnapshot()
    {
        _undoStack.Push(new List<ClipItem>(_allItems));
        _redoStack.Clear();
        UpdateUndoRedoButtons();
    }

    private void PerformDelete(IEnumerable<ClipItem> targets)
    {
        PushUndoSnapshot();
        foreach (var item in targets.ToList())
            _allItems.Remove(item);

        _storage.SaveHistory(_allItems);
        ApplyFilter();
    }

    private void UndoBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_undoStack.Count == 0) return;
        _redoStack.Push(new List<ClipItem>(_allItems));
        var prev = _undoStack.Pop();
        _allItems.Clear();
        _allItems.AddRange(prev);
        _storage.SaveHistory(_allItems);
        ApplyFilter();
        UpdateUndoRedoButtons();
    }

    private void RedoBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_redoStack.Count == 0) return;
        _undoStack.Push(new List<ClipItem>(_allItems));
        var next = _redoStack.Pop();
        _allItems.Clear();
        _allItems.AddRange(next);
        _storage.SaveHistory(_allItems);
        ApplyFilter();
        UpdateUndoRedoButtons();
    }

    private void UpdateUndoRedoButtons()
    {
        UndoHeaderBtn.IsEnabled = _undoStack.Count > 0;
        RedoHeaderBtn.IsEnabled = _redoStack.Count > 0;
    }

    private void ShowConfirm(string message, string yesLabel, Action onConfirm)
    {
        _pendingConfirmAction = onConfirm;
        ConfirmText.Text = message;
        ConfirmYesBtn.Content = yesLabel;
        ConfirmBanner.Visibility = Visibility.Visible;
    }

    private void HideConfirm()
    {
        _pendingConfirmAction = null;
        ConfirmBanner.Visibility = Visibility.Collapsed;
    }

    private void ConfirmYes_Click(object sender, RoutedEventArgs e)
    {
        var action = _pendingConfirmAction;
        HideConfirm();
        action?.Invoke();
    }

    private void ConfirmCancel_Click(object sender, RoutedEventArgs e) => HideConfirm();

    private void CancelEdit_Click(object sender, RoutedEventArgs e)
    {
        _editingItem = null;
        EditOverlay.Visibility = Visibility.Collapsed;
    }

    private void SaveAndPasteEdit_Click(object sender, RoutedEventArgs e)
    {
        if (_editingItem != null)
        {
            _editingItem.TextContent = EditTextBox.Text;
            _storage.SaveHistory(_allItems);
            var item = _editingItem;
            _editingItem = null;
            EditOverlay.Visibility = Visibility.Collapsed;
            ExecutePaste(item, plainTextOnly: true);
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        bool empty = string.IsNullOrEmpty(SearchBox.Text);
        SearchPlaceholder.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        ClearSearchBtn.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        RefreshCurrentView();
    }

    private void ListBox_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is DependencyObject obj)
        {
            var sv = FindVisualChild<ScrollViewer>(obj);
            if (sv != null)
            {
                if (!_scrollTargets.TryGetValue(sv, out double target))
                    target = sv.VerticalOffset;

                // Determine whether this ScrollViewer is in pixel units or logical item units
                bool isLogicalUnits = sv.CanContentScroll && sv.ExtentHeight < 2000 &&
                                      sender is System.Windows.Controls.ListBox lb &&
                                      lb.Items.Count > 20 &&
                                      sv.ExtentHeight <= lb.Items.Count * 2;

                double stepSize = isLogicalUnits ? 1.15 : 44.0;
                double syncThreshold = isLogicalUnits ? 4.0 : 120.0;

                if (Math.Abs(sv.VerticalOffset - target) > syncThreshold)
                    target = sv.VerticalOffset;

                target = Math.Max(0, Math.Min(sv.ScrollableHeight, target - (e.Delta / 120.0) * stepSize));
                _scrollTargets[sv] = target;

                if (!_isSmoothScrollRunning)
                {
                    _isSmoothScrollRunning = true;
                    CompositionTarget.Rendering += OnSmoothScrollFrame;
                }

                e.Handled = true;
            }
        }
    }

    private void OnSmoothScrollFrame(object? sender, EventArgs e)
    {
        bool anyActive = false;
        foreach (var sv in _scrollTargets.Keys.ToList())
        {
            double target = Math.Max(0, Math.Min(sv.ScrollableHeight, _scrollTargets[sv]));
            double current = sv.VerticalOffset;
            double diff = target - current;

            if (Math.Abs(diff) < 0.02)
            {
                sv.ScrollToVerticalOffset(target);
                _scrollTargets.Remove(sv);
            }
            else
            {
                sv.ScrollToVerticalOffset(current + diff * 0.20);
                anyActive = true;
            }
        }

        if (!anyActive)
        {
            _isSmoothScrollRunning = false;
            CompositionTarget.Rendering -= OnSmoothScrollFrame;
        }
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T t) return t;
            var res = FindVisualChild<T>(child);
            if (res != null) return res;
        }
        return null;
    }

    private void ClearSearchBtn_Click(object sender, RoutedEventArgs e)
    {
        SearchBox.Clear();
        SearchBox.Focus();
    }

    private void Filter_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.RadioButton rb && rb.Tag is string tag && IsLoaded)
        {
            _currentFilter = tag;
            ApplyFilter();
        }
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (EditOverlay.Visibility == Visibility.Visible)
            {
                _editingItem = null;
                EditOverlay.Visibility = Visibility.Collapsed;
                e.Handled = true;
                return;
            }
            if (ConfirmBanner.Visibility == Visibility.Visible)
            {
                HideConfirm();
                e.Handled = true;
                return;
            }
            Hide();
            e.Handled = true;
            return;
        }

        if (EditOverlay.Visibility == Visibility.Visible) return;

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Z)
        {
            UndoBtn_Click(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Y)
        {
            RedoBtn_Click(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }

        if (_currentMode != "Clipboard") return;

        if (e.Key == Key.Enter)
        {
            bool plain = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            ExecutePaste(ClipsList.SelectedItem as ClipItem, plain);
            e.Handled = true;
        }
        else if (e.Key == Key.Down)
        {
            if (_filteredItems.Count > 0)
            {
                int next = Math.Min(ClipsList.SelectedIndex + 1, _filteredItems.Count - 1);
                ClipsList.SelectedIndex = next;
                ClipsList.ScrollIntoView(ClipsList.SelectedItem);
            }
            e.Handled = true;
        }
        else if (e.Key == Key.Up)
        {
            if (_filteredItems.Count > 0)
            {
                int prev = Math.Max(ClipsList.SelectedIndex - 1, 0);
                ClipsList.SelectedIndex = prev;
                ClipsList.ScrollIntoView(ClipsList.SelectedItem);
            }
            e.Handled = true;
        }
        else if (e.Key == Key.Delete && !SearchBox.IsFocused)
        {
            if (ClipsList.SelectedItem is ClipItem item) RequestDelete(item);
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.P)
        {
            if (ClipsList.SelectedItem is ClipItem item) TogglePin(item);
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Alt && e.SystemKey >= Key.D1 && e.SystemKey <= Key.D9)
        {
            int idx = e.SystemKey - Key.D1;
            if (idx >= 0 && idx < _filteredItems.Count)
            {
                ExecutePaste(_filteredItems[idx]);
                e.Handled = true;
            }
        }
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        if (!_isSettingsOpen && IsVisible)
        {
            HidePopup();
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 1 && e.ChangedButton == MouseButton.Left)
            DragMove();
    }

    private void TogglePin(ClipItem item)
    {
        PushUndoSnapshot();
        item.IsPinned = !item.IsPinned;
        SortPinnedItems();
        _storage.SaveHistory(_allItems);
        ApplyFilter();
    }

    private void PauseBtn_Click(object sender, RoutedEventArgs e)
    {
        _settings.IsPaused = !_settings.IsPaused;
        _monitor.IsPaused = _settings.IsPaused;
        _storage.SaveSettings(_settings);
        UpdatePauseUI();
        PauseToggled?.Invoke(_settings.IsPaused);
    }

    public void UpdatePauseUI()
    {
        if (_settings.IsPaused)
        {
            PausePath.Data = Geometry.Parse("M8,5.14V19.14L19,12.14L8,5.14Z");
            PausePath.Fill = (System.Windows.Media.Brush)FindResource("PinBrush");
        }
        else
        {
            PausePath.Data = Geometry.Parse("M6,19H10V5H6V19M14,5V19H18V5H14Z");
            PausePath.SetResourceReference(System.Windows.Shapes.Path.FillProperty, "TextSecondary");
        }
    }

    private void SettingsBtn_Click(object sender, RoutedEventArgs e) => OpenSettings();

    public void OpenSettings()
    {
        _isSettingsOpen = true;

        var win = new SettingsWindow(_settings, _hotkeyService)
        {
            Owner = IsVisible ? this : null
        };

        if (win.ShowDialog() == true)
        {
            _settings = win.UpdatedSettings;
            ThemeService.ApplyTheme(_settings);
            _storage.SaveSettings(_settings);
            _hotkeyService.UpdateHotkey(_settings.Modifiers, _settings.KeyCode);
            SortPinnedItems();
            TrimHistory();
            _storage.SaveHistory(_allItems);
            ApplyFilter();
            SettingsUpdated?.Invoke(_settings);
        }

        _isSettingsOpen = false;
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => HidePopup();
}
