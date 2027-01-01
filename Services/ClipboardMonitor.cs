using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ClipFlow.Models;
using Clipboard = System.Windows.Clipboard;
using TextDataFormat = System.Windows.TextDataFormat;

namespace ClipFlow.Services;

public partial class ClipboardMonitor : IDisposable
{
    private HwndSource? _hwndSource;
    private uint _lastSequenceNumber;
    private bool _isListening;
    private readonly DispatcherTimer _debounceTimer;

    public bool IsPaused { get; set; }
    private DateTime _suppressUntilUtc = DateTime.MinValue;
    public bool SuppressNextUpdate
    {
        get => DateTime.UtcNow <= _suppressUntilUtc;
        set => _suppressUntilUtc = value ? DateTime.UtcNow.AddMilliseconds(650) : DateTime.MinValue;
    }

    public event Action<ClipItem>? ClipCaptured;

    private readonly string _imagesDir;
    private readonly string _formatsDir;

    public ClipboardMonitor(string imagesDir)
    {
        _imagesDir = imagesDir;
        _formatsDir = Path.Combine(Path.GetDirectoryName(imagesDir) ?? imagesDir, "formats");
        Directory.CreateDirectory(_imagesDir);
        Directory.CreateDirectory(_formatsDir);
        _debounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        _debounceTimer.Tick += (_, _) =>
        {
            _debounceTimer.Stop();
            ProcessClipboardUpdate();
        };
    }

    public void Start()
    {
        if (_isListening) return;

        var parameters = new HwndSourceParameters("ClipFlowClipboardListener")
        {
            Width = 0,
            Height = 0,
            PositionX = 0,
            PositionY = 0,
            WindowStyle = 0
        };

        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);
        Win32Interop.AddClipboardFormatListener(_hwndSource.Handle);
        _lastSequenceNumber = Win32Interop.GetClipboardSequenceNumber();
        _isListening = true;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32Interop.WM_CLIPBOARDUPDATE)
        {
            OnClipboardChanged();
            handled = true;
        }
        return IntPtr.Zero;
    }

    private void OnClipboardChanged()
    {
        if (SuppressNextUpdate)
        {
            _lastSequenceNumber = Win32Interop.GetClipboardSequenceNumber();
            return;
        }

        if (IsPaused) return;

        // Debounce 220ms so transient clipboard swaps (e.g. Kothon voice-typing paste & restore)
        // settle before reading, matching Windows Win+V behavior.
        _debounceTimer.Stop();
        _debounceTimer.Start();
    }

    private void ProcessClipboardUpdate()
    {
        if (IsPaused) return;

        uint seq = Win32Interop.GetClipboardSequenceNumber();
        if (seq == _lastSequenceNumber) return;
        _lastSequenceNumber = seq;

        // Ignore clipboard updates owned by Kothon voice typing
        string ownerProc = Win32Interop.GetClipboardOwnerProcessName();
        if (ownerProc.Contains("kothon", StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            var dataObj = Clipboard.GetDataObject();
            if (dataObj == null) return;

            // Respect password managers & privacy-aware apps
            if (dataObj.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing") ||
                dataObj.GetDataPresent("ClipboardViewerIgnore"))
            {
                return;
            }

            string sourceApp = Win32Interop.GetForegroundProcessName();
            ClipItem? item = null;

            if (Clipboard.ContainsFileDropList())
            {
                var files = Clipboard.GetFileDropList();
                var list = new List<string>();
                foreach (string? f in files)
                {
                    if (!string.IsNullOrEmpty(f)) list.Add(f);
                }

                if (list.Count > 0)
                {
                    var joined = string.Join("|", list);
                    item = new ClipItem
                    {
                        Type = ClipType.Files,
                        FilePaths = list,
                        TextContent = string.Join(Environment.NewLine, list),
                        SourceApp = sourceApp,
                        CreatedAt = DateTime.Now,
                        LastUsedAt = DateTime.Now,
                        ContentHash = ComputeHash("FILES:" + joined)
                    };
                }
            }
            else if (Clipboard.ContainsImage() || dataObj.GetDataPresent("PNG"))
            {
                byte[]? pngBytes = null;
                int pixelWidth = 0;
                int pixelHeight = 0;

                // 1. Prefer native "PNG" stream if the source app provides it (preserves exact transparency)
                if (dataObj.GetDataPresent("PNG") && dataObj.GetData("PNG") is Stream pngStream)
                {
                    using var copyMs = new MemoryStream();
                    pngStream.Position = 0;
                    pngStream.CopyTo(copyMs);
                    pngBytes = copyMs.ToArray();
                    using var checkMs = new MemoryStream(pngBytes);
                    using var bmpInfo = System.Drawing.Image.FromStream(checkMs);
                    pixelWidth = bmpInfo.Width;
                    pixelHeight = bmpInfo.Height;
                }
                else
                {
                    // 2. Use WinForms GDI+ Clipboard.GetImage() instead of WPF Clipboard.GetImage()
                    // to avoid WPF's CF_DIB stride/alpha corruption on Adobe Illustrator vectors.
                    using var gdiImg = System.Windows.Forms.Clipboard.GetImage();
                    if (gdiImg != null)
                    {
                        pixelWidth = gdiImg.Width;
                        pixelHeight = gdiImg.Height;
                        // Windows GDI/Win+V treats CF_BITMAP/CF_DIB without an explicit PNG stream
                        // as opaque RGBX; Illustrator often leaves 0x00 in the alpha byte of drawn
                        // pixels, so SourceCopy into 24bppRgb preserves the exact vector artwork.
                        using var opaque = new System.Drawing.Bitmap(
                            pixelWidth,
                            pixelHeight,
                            System.Drawing.Imaging.PixelFormat.Format24bppRgb);
                        using (var g = System.Drawing.Graphics.FromImage(opaque))
                        {
                            g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                            g.DrawImage(gdiImg, 0, 0, pixelWidth, pixelHeight);
                        }
                        using var ms = new MemoryStream();
                        opaque.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                        pngBytes = ms.ToArray();
                    }
                    else
                    {
                        var wpfImg = Clipboard.GetImage();
                        if (wpfImg != null)
                        {
                            pixelWidth = wpfImg.PixelWidth;
                            pixelHeight = wpfImg.PixelHeight;
                            using var ms = new MemoryStream();
                            var encoder = new PngBitmapEncoder();
                            encoder.Frames.Add(BitmapFrame.Create(wpfImg));
                            encoder.Save(ms);
                            pngBytes = ms.ToArray();
                        }
                    }
                }

                if (pngBytes != null && pngBytes.Length > 0)
                {
                    var id = Guid.NewGuid().ToString("N");
                    var fileName = $"{id}.png";
                    var fullPath = Path.Combine(_imagesDir, fileName);

                    var hash = ComputeHash(pngBytes);
                    File.WriteAllBytes(fullPath, pngBytes);

                    string? formatsFileName = null;
                    string? formatsFullPath = null;
                    try
                    {
                        var captured = CaptureExtraFormats();
                        if (captured.Count > 0)
                        {
                            formatsFileName = $"{id}.bin";
                            formatsFullPath = Path.Combine(_formatsDir, formatsFileName);
                            SaveCapturedFormats(formatsFullPath, captured);
                        }
                    }
                    catch { formatsFileName = null; formatsFullPath = null; }

                    item = new ClipItem
                    {
                        Id = id,
                        Type = ClipType.Image,
                        ImageFileName = fileName,
                        ImageFullPath = fullPath,
                        FormatsFileName = formatsFileName,
                        FormatsFullPath = formatsFullPath,
                        ImageWidth = pixelWidth,
                        ImageHeight = pixelHeight,
                        SourceApp = sourceApp,
                        CreatedAt = DateTime.Now,
                        LastUsedAt = DateTime.Now,
                        ContentHash = hash
                    };
                }
            }
            else if (Clipboard.ContainsText())
            {
                string text = Clipboard.GetText(TextDataFormat.UnicodeText);
                if (!string.IsNullOrEmpty(text))
                {
                    string? html = null;
                    if (Clipboard.ContainsText(TextDataFormat.Html))
                    {
                        html = Clipboard.GetText(TextDataFormat.Html);
                    }

                    var type = DetectTextType(text);
                    item = new ClipItem
                    {
                        Type = type,
                        TextContent = text,
                        HtmlContent = html,
                        SourceApp = sourceApp,
                        CreatedAt = DateTime.Now,
                        LastUsedAt = DateTime.Now,
                        ContentHash = ComputeHash("TEXT:" + text)
                    };
                }
            }

            if (item != null)
            {
                ClipCaptured?.Invoke(item);
            }
        }
        catch
        {
            // Clipboard can occasionally be locked by another process; ignore transient errors
        }
    }

    private static ClipType DetectTextType(string text)
    {
        var trimmed = text.Trim();
        if (HexColorRegex().IsMatch(trimmed))
            return ClipType.Color;

        if (!trimmed.Contains('\n') && !trimmed.Contains(' ') &&
            (trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
             trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) &&
            Uri.TryCreate(trimmed, UriKind.Absolute, out _))
        {
            return ClipType.Link;
        }

        return ClipType.Text;
    }

    private static string ComputeHash(string text) => ComputeHash(Encoding.UTF8.GetBytes(text));

    private static string ComputeHash(byte[] bytes)
    {
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash);
    }

    [GeneratedRegex(@"^#([0-9A-Fa-f]{3}|[0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$")]
    private static partial Regex HexColorRegex();

    public void Dispose()
    {
        if (_hwndSource != null)
        {
            Win32Interop.RemoveClipboardFormatListener(_hwndSource.Handle);
            _hwndSource.RemoveHook(WndProc);
            _hwndSource.Dispose();
            _hwndSource = null;
        }
        _isListening = false;
    }

    private static readonly HashSet<string> SkippedClipboardFormats = new(StringComparer.OrdinalIgnoreCase)
    {
        "Bitmap",
        "System.Drawing.Bitmap",
        "DeviceIndependentBitmap",
        "Format17",
        "EnhancedMetafile",
        "System.Drawing.Imaging.Metafile",
        "MetaFilePict",
        "Object Descriptor",
        "Link Source",
        "Link Source Descriptor",
        "Embed Source",
        "Native",
        "OwnerLink",
        "ObjectLink",
        "DataObject",
        "Ole Private Data"
    };

    private static List<(string Name, byte Kind, byte[] Payload)> CaptureExtraFormats()
    {
        var result = new List<(string, byte, byte[])>();
        var wfData = System.Windows.Forms.Clipboard.GetDataObject();
        if (wfData == null) return result;

        long totalBytes = 0;
        const long maxTotalBytes = 15L * 1024 * 1024;

        foreach (var fmt in wfData.GetFormats(false))
        {
            if (string.IsNullOrEmpty(fmt) ||
                SkippedClipboardFormats.Contains(fmt) ||
                fmt.StartsWith("Adobe Illustrator", StringComparison.OrdinalIgnoreCase))
                continue;

            try
            {
                var raw = wfData.GetData(fmt, false);
                if (raw is MemoryStream ms)
                {
                    var bytes = ms.ToArray();
                    if (bytes.Length == 0 || totalBytes + bytes.Length > maxTotalBytes) continue;
                    totalBytes += bytes.Length;
                    result.Add((fmt, 0, bytes));
                }
                else if (raw is byte[] arr)
                {
                    if (arr.Length == 0 || totalBytes + arr.Length > maxTotalBytes) continue;
                    totalBytes += arr.Length;
                    result.Add((fmt, 0, arr));
                }
                else if (raw is string str && !string.IsNullOrEmpty(str))
                {
                    var strBytes = Encoding.UTF8.GetBytes(str);
                    if (totalBytes + strBytes.Length > maxTotalBytes) continue;
                    totalBytes += strBytes.Length;
                    result.Add((fmt, 1, strBytes));
                }
            }
            catch { }
        }
        return result;
    }

    private static void SaveCapturedFormats(string path, List<(string Name, byte Kind, byte[] Payload)> formats)
    {
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        using var bw = new BinaryWriter(fs, Encoding.UTF8);
        bw.Write(formats.Count);
        foreach (var (name, kind, payload) in formats)
        {
            bw.Write(name);
            bw.Write(kind);
            bw.Write(payload.Length);
            bw.Write(payload);
        }
    }
}
