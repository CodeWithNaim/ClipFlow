using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using ClipFlow.Models;
using Application = System.Windows.Application;

namespace ClipFlow.Services;

public class HotkeyService : IDisposable
{
    private IntPtr _hookId = IntPtr.Zero;
    private Win32Interop.LowLevelKeyboardProc? _proc;
    private HotkeyModifiers _modifiers = HotkeyModifiers.Win;
    private int _keyCode = 0x56; // V
    private bool _isSuspended;
    private bool _lWinDown;
    private bool _rWinDown;

    public event Action? HotkeyPressed;

    public void Start(HotkeyModifiers modifiers, int keyCode)
    {
        _modifiers = modifiers;
        _keyCode = keyCode;

        if (_hookId != IntPtr.Zero) return;

        _proc = HookCallback;
        using var curProcess = Process.GetCurrentProcess();
        using var curModule = curProcess.MainModule;
        var hMod = Win32Interop.GetModuleHandle(curModule?.ModuleName);
        _hookId = Win32Interop.SetWindowsHookEx(Win32Interop.WH_KEYBOARD_LL, _proc, hMod, 0);
    }

    public void UpdateHotkey(HotkeyModifiers modifiers, int keyCode)
    {
        _modifiers = modifiers;
        _keyCode = keyCode;
    }

    public void SetSuspended(bool suspended)
    {
        _isSuspended = suspended;
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = wParam.ToInt32();
            var kb = Marshal.PtrToStructure<Win32Interop.KBDLLHOOKSTRUCT>(lParam);
            bool isDown = msg == Win32Interop.WM_KEYDOWN || msg == Win32Interop.WM_SYSKEYDOWN;
            bool isUp = msg == Win32Interop.WM_KEYUP || msg == Win32Interop.WM_SYSKEYUP;

            if (kb.vkCode == Win32Interop.VK_LWIN) _lWinDown = isDown && !isUp;
            if (kb.vkCode == Win32Interop.VK_RWIN) _rWinDown = isDown && !isUp;

            if (!_isSuspended && isDown && (int)kb.vkCode == _keyCode)
            {
                bool winDown = _lWinDown || _rWinDown ||
                               Win32Interop.IsKeyDown(Win32Interop.VK_LWIN) ||
                               Win32Interop.IsKeyDown(Win32Interop.VK_RWIN);
                bool ctrlDown = Win32Interop.IsKeyDown(Win32Interop.VK_CONTROL);
                bool altDown = Win32Interop.IsKeyDown(Win32Interop.VK_MENU);
                bool shiftDown = Win32Interop.IsKeyDown(Win32Interop.VK_SHIFT);

                bool needWin = _modifiers.HasFlag(HotkeyModifiers.Win);
                bool needCtrl = _modifiers.HasFlag(HotkeyModifiers.Control);
                bool needAlt = _modifiers.HasFlag(HotkeyModifiers.Alt);
                bool needShift = _modifiers.HasFlag(HotkeyModifiers.Shift);

                if (winDown == needWin && ctrlDown == needCtrl && altDown == needAlt && shiftDown == needShift)
                {
                    if (needWin)
                    {
                        Win32Interop.SuppressWinStartMenu();
                    }

                    Application.Current?.Dispatcher.BeginInvoke(() => HotkeyPressed?.Invoke());
                    return (IntPtr)1;
                }
            }
        }

        return Win32Interop.CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (_hookId != IntPtr.Zero)
        {
            Win32Interop.UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }
    }
}
