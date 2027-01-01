# ClipFlow — Modern Windows Clipboard Manager

A fast, native .NET 8 WPF clipboard manager designed to be a major upgrade over Windows' built-in `Win + V` history.

## Features
- **Custom Global Shortcut**: Defaults to `Win + V` (with a built-in one-click toggle to disable Windows' built-in `Win + V` popup), or record any custom shortcut (`Ctrl + Shift + V`, `Alt + V`, etc.) in **Settings**.
- **Instant Search & Type Filters**: Filter by `All`, `Pinned`, `Text`, `Images`, `Links`, `Files`, or `Colors`.
- **Rich Previews**:
  - **Images**: Thumbnail in list + full preview with resolution.
  - **Hex Colors**: Live color swatch in list + color banner in preview.
  - **Links**: One-click `Open URL`.
  - **Text/Code**: Monospace preview with character/word/line counts and **inline Edit** before pasting.
- **Keyboard-First Workflow**:
  - `Enter` — Paste into your previous active window
  - `Shift + Enter` — Paste as Plain Text (strips HTML formatting)
  - `Alt + 1..9` — Quick-paste top 9 items
  - `Ctrl + P` — Pin / Unpin item
  - `Ctrl + F` — Focus search
  - `Del` — Delete selected item
  - `Esc` — Hide popup
- **Privacy & Incognito**:
  - Automatically ignores password-manager clips (`ExcludeClipboardContentFromMonitorProcessing` / `ClipboardViewerIgnore`).
  - **Pause / Active** toggle in header and system tray.
- **Persistent History & Startup**: Saves history and images locally in `%LocalAppData%\ClipFlow` and supports **Start with Windows**.

## Build & Run
```powershell
dotnet build -c Release
```
Run `Launch_ClipFlow.bat` or `bin\Release\net8.0-windows\ClipFlow.exe`.
