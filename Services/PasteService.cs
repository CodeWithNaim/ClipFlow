using System;
using System.Collections.Specialized;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using ClipFlow.Models;
using Clipboard = System.Windows.Clipboard;
using DataObject = System.Windows.DataObject;
using TextDataFormat = System.Windows.TextDataFormat;

namespace ClipFlow.Services;

public class PasteService
{
    private readonly ClipboardMonitor _monitor;
    public IntPtr TargetWindow { get; set; }

    public PasteService(ClipboardMonitor monitor)
    {
        _monitor = monitor;
    }

    public void CaptureTargetWindow()
    {
        TargetWindow = Win32Interop.GetForegroundWindow();
    }

    public async Task<bool> CopyToClipboardAsync(ClipItem item, bool plainTextOnly = false)
    {
        for (int attempt = 0; attempt < 15; attempt++)
        {
            try
            {
                _monitor.SuppressNextUpdate = true;

                switch (item.Type)
                {
                    case ClipType.Image:
                        if (!string.IsNullOrEmpty(item.ImageFullPath) && File.Exists(item.ImageFullPath))
                        {
                            return await CopyImageAsync(item.ImageFullPath, plainTextOnly ? null : item.FormatsFullPath);
                        }
                        return false;

                    case ClipType.Files:
                        if (plainTextOnly)
                        {
                            System.Windows.Forms.Clipboard.SetDataObject(item.TextContent, true, 5, 15);
                            return true;
                        }
                        var sc = new StringCollection();
                        foreach (var f in item.FilePaths)
                        {
                            if (File.Exists(f) || Directory.Exists(f))
                                sc.Add(f);
                        }
                        if (sc.Count > 0)
                        {
                            var fileData = new System.Windows.Forms.DataObject();
                            fileData.SetFileDropList(sc);
                            System.Windows.Forms.Clipboard.SetDataObject(fileData, true, 5, 15);
                            return true;
                        }
                        System.Windows.Forms.Clipboard.SetDataObject(item.TextContent, true, 5, 15);
                        return true;

                    default:
                        if (!plainTextOnly && !string.IsNullOrEmpty(item.HtmlContent))
                        {
                            var data = new System.Windows.Forms.DataObject();
                            data.SetText(item.TextContent, System.Windows.Forms.TextDataFormat.UnicodeText);
                            data.SetText(item.HtmlContent, System.Windows.Forms.TextDataFormat.Html);
                            System.Windows.Forms.Clipboard.SetDataObject(data, true, 5, 15);
                        }
                        else
                        {
                            System.Windows.Forms.Clipboard.SetDataObject(item.TextContent, true, 5, 15);
                        }
                        return true;
                }
            }
            catch (Exception ex) when (attempt < 14)
            {
                _ = ex;
                await Task.Delay(20);
            }
            catch
            {
                _monitor.SuppressNextUpdate = false;
                return false;
            }
        }
        return false;
    }

    public bool CopyToClipboard(ClipItem item, bool plainTextOnly = false)
    {
        try
        {
            _monitor.SuppressNextUpdate = true;

            switch (item.Type)
            {
                case ClipType.Image:
                    if (!string.IsNullOrEmpty(item.ImageFullPath) && File.Exists(item.ImageFullPath))
                    {
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.UriSource = new Uri(item.ImageFullPath, UriKind.Absolute);
                        bmp.EndInit();
                        Clipboard.SetImage(bmp);
                        return true;
                    }
                    break;

                case ClipType.Files:
                    if (plainTextOnly)
                    {
                        Clipboard.SetText(item.TextContent);
                        return true;
                    }
                    var sc = new StringCollection();
                    foreach (var f in item.FilePaths)
                    {
                        if (File.Exists(f) || Directory.Exists(f))
                            sc.Add(f);
                    }
                    if (sc.Count > 0)
                    {
                        Clipboard.SetFileDropList(sc);
                        return true;
                    }
                    Clipboard.SetText(item.TextContent);
                    return true;

                default:
                    if (!plainTextOnly && !string.IsNullOrEmpty(item.HtmlContent))
                    {
                        var data = new DataObject();
                        data.SetText(item.TextContent, TextDataFormat.UnicodeText);
                        data.SetText(item.HtmlContent, TextDataFormat.Html);
                        Clipboard.SetDataObject(data, true);
                    }
                    else
                    {
                        Clipboard.SetText(item.TextContent, TextDataFormat.UnicodeText);
                    }
                    return true;
            }
        }
        catch
        {
            _monitor.SuppressNextUpdate = false;
        }
        return false;
    }

    public async Task PasteItemAsync(ClipItem item, bool plainTextOnly = false, Action? hideWindow = null)
    {
        // Hide the popup immediately so there is zero UI lag on click
        hideWindow?.Invoke();

        bool copied = await CopyToClipboardAsync(item, plainTextOnly);
        if (!copied)
            return;

        if (TargetWindow != IntPtr.Zero)
        {
            Win32Interop.ForceForegroundWindow(TargetWindow);
            await Task.Delay(110);
            await Win32Interop.SendCtrlVAsync();
        }
    }

    private async Task<bool> CopyImageAsync(string path, string? formatsPath = null)
    {
        try
        {
            var (bytes, extraFormats) = await Task.Run(() =>
            {
                var imgBytes = File.ReadAllBytes(path);
                var extras = LoadCapturedFormats(formatsPath);
                return (imgBytes, extras);
            });
            using var ms = new MemoryStream(bytes);
            using var img = System.Drawing.Image.FromStream(ms);

            var data = new System.Windows.Forms.DataObject();
            data.SetImage(img);
            foreach (var (name, kind, payload) in extraFormats)
            {
                if (name.StartsWith("Adobe Illustrator", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (kind == 1)
                    data.SetData(name, false, System.Text.Encoding.UTF8.GetString(payload));
                else
                    data.SetData(name, false, new MemoryStream(payload));
            }
            for (int attempt = 0; attempt < 15; attempt++)
            {
                try
                {
                    _monitor.SuppressNextUpdate = true;
                    System.Windows.Forms.Clipboard.SetDataObject(data, true, 5, 15);
                    return true;
                }
                catch when (attempt < 14)
                {
                    await Task.Delay(20);
                }
            }
        }
        catch
        {
            _monitor.SuppressNextUpdate = false;
        }
        return false;
    }

    private static List<(string Name, byte Kind, byte[] Payload)> LoadCapturedFormats(string? path)
    {
        var result = new List<(string, byte, byte[])>();
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return result;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var br = new BinaryReader(fs, System.Text.Encoding.UTF8);
            int count = br.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                string name = br.ReadString();
                byte kind = br.ReadByte();
                int len = br.ReadInt32();
                byte[] payload = br.ReadBytes(len);
                result.Add((name, kind, payload));
            }
        }
        catch { }
        return result;
    }
}
