using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using System.Windows.Media.Imaging;

namespace ClipFlow.Models;

public enum ClipType
{
    Text,
    Link,
    Color,
    Image,
    Files
}

public class ClipItem : INotifyPropertyChanged
{
    private bool _isPinned;
    private string _textContent = string.Empty;
    private DateTime _lastUsedAt;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public ClipType Type { get; set; } = ClipType.Text;

    public string TextContent
    {
        get => _textContent;
        set
        {
            if (_textContent != value)
            {
                _textContent = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(PreviewText));
                OnPropertyChanged(nameof(StatsText));
            }
        }
    }

    public string? HtmlContent { get; set; }
    public string? ImageFileName { get; set; }
    public string? FormatsFileName { get; set; }
    [JsonIgnore]
    public string? FormatsFullPath { get; set; }
    public List<string> FilePaths { get; set; } = new();
    public string SourceApp { get; set; } = "Unknown";
    public DateTime CreatedAt { get; set; } = DateTime.Now;

    public DateTime LastUsedAt
    {
        get => _lastUsedAt;
        set
        {
            if (_lastUsedAt != value)
            {
                _lastUsedAt = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(RelativeTime));
            }
        }
    }

    public bool IsPinned
    {
        get => _isPinned;
        set
        {
            if (_isPinned != value)
            {
                _isPinned = value;
                OnPropertyChanged();
            }
        }
    }

    public string ContentHash { get; set; } = string.Empty;
    public int ImageWidth { get; set; }
    public int ImageHeight { get; set; }

    [JsonIgnore]
    public string? ImageFullPath { get; set; }

    [JsonIgnore]
    private BitmapImage? _cachedThumbnail;

    [JsonIgnore]
    public BitmapImage? Thumbnail
    {
        get
        {
            if (_cachedThumbnail != null) return _cachedThumbnail;
            if (Type != ClipType.Image || string.IsNullOrEmpty(ImageFullPath) || !File.Exists(ImageFullPath))
                return null;
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 180;
                bmp.UriSource = new Uri(ImageFullPath, UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();
                _cachedThumbnail = bmp;
                return _cachedThumbnail;
            }
            catch
            {
                return null;
            }
        }
    }

    [JsonIgnore]
    public BitmapImage? FullImage
    {
        get
        {
            if (Type != ClipType.Image || string.IsNullOrEmpty(ImageFullPath) || !File.Exists(ImageFullPath))
                return null;
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(ImageFullPath, UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch
            {
                return null;
            }
        }
    }

    [JsonIgnore]
    public string PreviewText
    {
        get
        {
            return Type switch
            {
                ClipType.Image => $"Image ({ImageWidth} × {ImageHeight} px)",
                ClipType.Files => FilePaths.Count == 1
                    ? Path.GetFileName(FilePaths[0])
                    : $"{FilePaths.Count} files: {string.Join(", ", FilePaths.ConvertAll(Path.GetFileName))}",
                _ => CollapseWhitespace(TextContent, 140)
            };
        }
    }

    [JsonIgnore]
    public string TypeBadge => Type switch
    {
        ClipType.Link => "LINK",
        ClipType.Color => "COLOR",
        ClipType.Image => "IMAGE",
        ClipType.Files => "FILES",
        _ => "TEXT"
    };

    [JsonIgnore]
    public string RelativeTime
    {
        get
        {
            var span = DateTime.Now - LastUsedAt;
            if (span.TotalSeconds < 60) return "Just now";
            if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes}m ago";
            if (span.TotalHours < 24) return $"{(int)span.TotalHours}h ago";
            if (span.TotalDays < 7) return $"{(int)span.TotalDays}d ago";
            return LastUsedAt.ToString("MMM d");
        }
    }

    [JsonIgnore]
    public string StatsText
    {
        get
        {
            if (Type == ClipType.Image) return $"{ImageWidth} × {ImageHeight} px";
            if (Type == ClipType.Files) return $"{FilePaths.Count} item(s)";
            var chars = TextContent.Length;
            var lines = TextContent.Split('\n').Length;
            var words = string.IsNullOrWhiteSpace(TextContent)
                ? 0
                : TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
            return $"{chars} chars • {words} words • {lines} lines";
        }
    }

    [JsonIgnore]
    public string ColorHex => Type == ClipType.Color ? TextContent.Trim() : "#00000000";

    private static string CollapseWhitespace(string input, int maxLen)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;
        var trimmed = input.Trim().Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' ');
        while (trimmed.Contains("  "))
            trimmed = trimmed.Replace("  ", " ");
        return trimmed.Length <= maxLen ? trimmed : trimmed[..maxLen] + "…";
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
