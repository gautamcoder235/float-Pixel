using System.Security.Cryptography;
using System.Text.Json;
using FloatPixel.Core.Scene;
using FloatPixel.Core.Settings;

namespace FloatPixel.Core.Services;

public enum ClipboardItemKind
{
    Text,
    Image,
    Snippet,
    File
}

public sealed class ClipboardItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public ClipboardItemKind Kind { get; set; } = ClipboardItemKind.Text;
    public string Text { get; set; } = string.Empty;
    public string? ImagePath { get; set; }
    public string? ImageHash { get; set; }
    public int ImageWidth { get; set; }
    public int ImageHeight { get; set; }
    public List<string>? FilePaths { get; set; }
    public bool IsPinned { get; set; }
    public DateTimeOffset CopiedAt { get; set; } = DateTimeOffset.UtcNow;

    public bool IsImage => Kind == ClipboardItemKind.Image;
    public bool IsFile => Kind == ClipboardItemKind.File;
    public bool IsSnippet => Kind == ClipboardItemKind.Snippet;

    public bool IsLink =>
        !IsImage &&
        !IsFile &&
        Uri.TryCreate(Text.Trim(), UriKind.Absolute, out var uri) &&
        (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
         string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase));

    public string KindLabel => Kind switch
    {
        ClipboardItemKind.Image => "Image",
        ClipboardItemKind.Snippet => "Snippet",
        ClipboardItemKind.File => "File",
        _ => IsLink ? "Link" : "Text"
    };

    public string AgeLabel
    {
        get
        {
            var diff = DateTimeOffset.UtcNow - CopiedAt;
            if (diff.TotalMinutes < 1) return "now";
            if (diff.TotalHours < 1) return $"{(int)diff.TotalMinutes}m";
            if (diff.TotalDays < 1) return $"{(int)diff.TotalHours}h";
            return $"{(int)diff.TotalDays}d";
        }
    }

    public string Preview => Text.Replace("\r", " ").Replace("\n", " ").Trim();

    public string FooterLabel
    {
        get
        {
            if (IsImage) return $"{ImageWidth} × {ImageHeight}";
            if (IsFile)
            {
                int count = FilePaths?.Count ?? 0;
                return count == 1 ? Path.GetFileName(FilePaths![0]) : $"{count} files";
            }
            return $"{Text.Length} chars";
        }
    }
}

public sealed class ClipboardHistoryService
{
    private readonly List<ClipboardItem> _items = new();
    private readonly List<string> _snippets = new();
    private readonly Dictionary<string, ClipboardItem> _snippetItems = new(StringComparer.Ordinal);
    private readonly string _storagePath = Path.Combine(SettingsStore.AppDataDirectory, "clipboard.json");
    private readonly string _imagesDir = Path.Combine(SettingsStore.AppDataDirectory, "clipboard-images");

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public IReadOnlyList<ClipboardItem> Items => _items;
    public IReadOnlyList<string> Snippets => _snippets;

    public void Load(int keepHours, int maxSize)
    {
        _items.Clear();
        Directory.CreateDirectory(_imagesDir);
        if (!File.Exists(_storagePath)) return;

        try
        {
            var json = File.ReadAllText(_storagePath);
            var loaded = JsonSerializer.Deserialize<List<ClipboardItem>>(json);
            if (loaded is null) return;

            var cutoff = DateTimeOffset.UtcNow.AddHours(-Math.Max(1, keepHours));
            int limit = Math.Max(1, maxSize);
            int unpinnedCount = 0;

            foreach (var item in loaded)
            {
                bool validContent = item.Kind switch
                {
                    ClipboardItemKind.Image => !string.IsNullOrEmpty(item.ImagePath) && File.Exists(item.ImagePath),
                    ClipboardItemKind.File => item.FilePaths is { Count: > 0 } || !string.IsNullOrWhiteSpace(item.Text),
                    _ => !string.IsNullOrWhiteSpace(item.Text)
                };

                if (!validContent) continue;

                if (item.IsPinned)
                {
                    _items.Add(item);
                }
                else if (item.CopiedAt >= cutoff && unpinnedCount < limit)
                {
                    _items.Add(item);
                    unpinnedCount++;
                }
            }
        }
        catch
        {
            // Ignore corrupt history file and start clean.
        }
    }

    public void SyncSnippets(NotchSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        SyncSnippets(settings.Snippets);
    }

    public void SyncSnippets(IEnumerable<string>? snippets)
    {
        _snippets.Clear();
        if (snippets is null) return;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in snippets)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var trimmed = raw.Trim();
            if (seen.Add(trimmed))
            {
                _snippets.Add(trimmed);
                if (!_snippetItems.ContainsKey(trimmed))
                {
                    _snippetItems[trimmed] = new ClipboardItem
                    {
                        Id = $"snippet_{Guid.NewGuid():N}",
                        Kind = ClipboardItemKind.Snippet,
                        Text = trimmed,
                        IsPinned = true,
                        CopiedAt = DateTimeOffset.UtcNow
                    };
                }
            }
        }

        foreach (var staleKey in _snippetItems.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            _snippetItems.Remove(staleKey);
        }
    }

    public bool AddSnippet(string text, NotchSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (string.IsNullOrWhiteSpace(text)) return false;

        var normalized = text.Trim();
        if (settings.Snippets.Any(s => string.Equals(s?.Trim(), normalized, StringComparison.Ordinal)))
        {
            SyncSnippets(settings);
            return false;
        }

        settings.Snippets.Add(normalized);
        SettingsStore.Save(settings);
        SyncSnippets(settings);
        return true;
    }

    public bool RemoveSnippet(string textOrId, NotchSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (string.IsNullOrWhiteSpace(textOrId)) return false;

        string? targetText = _snippetItems.Values
            .FirstOrDefault(x => string.Equals(x.Id, textOrId, StringComparison.Ordinal))?.Text
            ?? textOrId.Trim();

        int removed = settings.Snippets.RemoveAll(s => string.Equals(s?.Trim(), targetText, StringComparison.Ordinal));
        if (removed > 0)
        {
            SettingsStore.Save(settings);
            SyncSnippets(settings);
            return true;
        }
        return false;
    }

    public bool AddText(string text, int maxSize, int keepHours, ClipboardItemKind kind = ClipboardItemKind.Text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;

        bool wasPinned = false;
        var existing = _items.FirstOrDefault(x => !x.IsImage && !x.IsFile && string.Equals(x.Text, text, StringComparison.Ordinal));
        if (existing is not null)
        {
            wasPinned = existing.IsPinned;
            _items.Remove(existing);
        }

        _items.Insert(0, new ClipboardItem
        {
            Id = existing?.Id ?? Guid.NewGuid().ToString("N"),
            Kind = kind,
            Text = text,
            IsPinned = wasPinned,
            CopiedAt = DateTimeOffset.UtcNow
        });

        Prune(maxSize, keepHours);
        Save();
        return true;
    }

    public bool AddImage(byte[] pngBytes, int width, int height, int maxSize, int keepHours)
    {
        if (pngBytes.Length == 0) return false;
        string hash = Convert.ToHexString(SHA256.HashData(pngBytes));

        bool wasPinned = false;
        var existing = _items.FirstOrDefault(x => x.IsImage && string.Equals(x.ImageHash, hash, StringComparison.Ordinal));
        if (existing is not null && !string.IsNullOrEmpty(existing.ImagePath) && File.Exists(existing.ImagePath))
        {
            wasPinned = existing.IsPinned;
            _items.Remove(existing);
            existing.IsPinned = wasPinned;
            existing.CopiedAt = DateTimeOffset.UtcNow;
            _items.Insert(0, existing);
            Prune(maxSize, keepHours);
            Save();
            return true;
        }

        Directory.CreateDirectory(_imagesDir);
        var fileName = $"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}_{Guid.NewGuid().ToString("N")[..6]}.png";
        var fullPath = Path.Combine(_imagesDir, fileName);
        File.WriteAllBytes(fullPath, pngBytes);

        _items.Insert(0, new ClipboardItem
        {
            Kind = ClipboardItemKind.Image,
            ImagePath = fullPath,
            ImageHash = hash,
            ImageWidth = width,
            ImageHeight = height,
            CopiedAt = DateTimeOffset.UtcNow
        });

        Prune(maxSize, keepHours);
        Save();
        return true;
    }

    public bool AddFiles(IReadOnlyList<string> filePaths, int maxSize, int keepHours)
    {
        var validPaths = filePaths
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (validPaths.Count == 0) return false;

        string joined = string.Join(Environment.NewLine, validPaths);
        bool wasPinned = false;
        var existing = _items.FirstOrDefault(x => x.IsFile && string.Equals(x.Text, joined, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            wasPinned = existing.IsPinned;
            _items.Remove(existing);
        }

        _items.Insert(0, new ClipboardItem
        {
            Id = existing?.Id ?? Guid.NewGuid().ToString("N"),
            Kind = ClipboardItemKind.File,
            Text = joined,
            FilePaths = validPaths,
            IsPinned = wasPinned,
            CopiedAt = DateTimeOffset.UtcNow
        });

        Prune(maxSize, keepHours);
        Save();
        return true;
    }

    public bool TogglePin(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        var item = _items.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.Ordinal));
        if (item is null) return false;

        item.IsPinned = !item.IsPinned;
        Save();
        return true;
    }

    public bool SetPinned(string id, bool pinned)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        var item = _items.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.Ordinal));
        if (item is null) return false;

        if (item.IsPinned != pinned)
        {
            item.IsPinned = pinned;
            Save();
        }
        return true;
    }

    public bool Remove(string id, NotchSettings? settings = null)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;

        var item = _items.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.Ordinal));
        if (item is not null)
        {
            _items.Remove(item);
            if (item.IsImage && !string.IsNullOrEmpty(item.ImagePath))
            {
                TryDeleteImageFile(item.ImagePath);
            }
            Save();
            return true;
        }

        if (settings is not null && RemoveSnippet(id, settings))
        {
            return true;
        }

        return false;
    }

    public IEnumerable<ClipboardItem> Filter(ClipFilter filter) => Filter(filter.ToString());

    public IEnumerable<ClipboardItem> Filter(string filter) => filter switch
    {
        "Text" => _items.Where(x => x.Kind == ClipboardItemKind.Text && !x.IsLink).OrderByDescending(x => x.IsPinned),
        "Images" => _items.Where(x => x.Kind == ClipboardItemKind.Image).OrderByDescending(x => x.IsPinned),
        "Links" => _items.Where(x => x.IsLink).OrderByDescending(x => x.IsPinned),
        "Files" => _items.Where(x => x.Kind == ClipboardItemKind.File).OrderByDescending(x => x.IsPinned),
        "Pinned" => _items.Where(x => x.IsPinned),
        "Snippets" => GetAllSnippetItems(),
        _ => _items.OrderByDescending(x => x.IsPinned)
    };

    public void Clear(bool includePinned = false)
    {
        if (includePinned)
        {
            foreach (var img in _items.Where(x => x.IsImage && !string.IsNullOrEmpty(x.ImagePath)))
            {
                TryDeleteImageFile(img.ImagePath!);
            }
            _items.Clear();
        }
        else
        {
            var removed = _items.Where(x => !x.IsPinned).ToList();
            foreach (var item in removed)
            {
                if (item.IsImage && !string.IsNullOrEmpty(item.ImagePath))
                {
                    TryDeleteImageFile(item.ImagePath);
                }
                _items.Remove(item);
            }
        }
        Save();
    }

    private IEnumerable<ClipboardItem> GetAllSnippetItems()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var text in _snippets)
        {
            if (_snippetItems.TryGetValue(text, out var item) && seen.Add(text))
            {
                yield return item;
            }
        }
        foreach (var item in _items.Where(x => x.Kind == ClipboardItemKind.Snippet))
        {
            if (seen.Add(item.Text))
            {
                yield return item;
            }
        }
    }

    private void Prune(int maxSize, int keepHours)
    {
        var cutoff = DateTimeOffset.UtcNow.AddHours(-Math.Max(1, keepHours));
        var expired = _items.Where(x => !x.IsPinned && x.CopiedAt < cutoff).ToList();
        foreach (var item in expired)
        {
            if (item.IsImage && !string.IsNullOrEmpty(item.ImagePath))
            {
                TryDeleteImageFile(item.ImagePath);
            }
            _items.Remove(item);
        }

        int limit = Math.Max(1, maxSize);
        var unpinned = _items.Where(x => !x.IsPinned).ToList();
        if (unpinned.Count > limit)
        {
            foreach (var excess in unpinned.Skip(limit))
            {
                if (excess.IsImage && !string.IsNullOrEmpty(excess.ImagePath))
                {
                    TryDeleteImageFile(excess.ImagePath);
                }
                _items.Remove(excess);
            }
        }
    }

    private static void TryDeleteImageFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch { }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(SettingsStore.AppDataDirectory);
            var json = JsonSerializer.Serialize(_items, JsonOptions);
            var tmp = _storagePath + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, _storagePath, overwrite: true);
        }
        catch { }
    }
}
