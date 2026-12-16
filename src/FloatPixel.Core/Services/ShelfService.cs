using System.Text.Json;
using FloatPixel.Core.Settings;

namespace FloatPixel.Core.Services;

public sealed class ShelfItem
{
    public string FullPath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public DateTimeOffset AddedAt { get; set; } = DateTimeOffset.UtcNow;

    public string SizeLabel => SizeBytes switch
    {
        < 1024 => $"{SizeBytes} B",
        < 1024 * 1024 => $"{SizeBytes / 1024.0:F1} KB",
        _ => $"{SizeBytes / (1024.0 * 1024.0):F1} MB"
    };
}

public sealed class ShelfService
{
    private readonly List<ShelfItem> _items = new();
    private readonly string _storagePath = Path.Combine(SettingsStore.AppDataDirectory, "shelf.json");

    public IReadOnlyList<ShelfItem> Items => _items;

    public void Load()
    {
        _items.Clear();
        if (!File.Exists(_storagePath)) return;

        try
        {
            var json = File.ReadAllText(_storagePath);
            var loaded = JsonSerializer.Deserialize<List<ShelfItem>>(json);
            if (loaded is not null)
            {
                _items.AddRange(loaded.Where(x => File.Exists(x.FullPath) || Directory.Exists(x.FullPath)));
            }
        }
        catch
        {
            // Ignore corrupt shelf file.
        }
    }

    public void AddPaths(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            if (_items.Any(x => string.Equals(x.FullPath, path, StringComparison.OrdinalIgnoreCase))) continue;

            long size = 0;
            if (File.Exists(path))
            {
                size = new FileInfo(path).Length;
            }

            _items.Insert(0, new ShelfItem
            {
                FullPath = path,
                FileName = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
                SizeBytes = size,
                AddedAt = DateTimeOffset.UtcNow
            });
        }
        Save();
    }

    public void Remove(string fullPath)
    {
        _items.RemoveAll(x => string.Equals(x.FullPath, fullPath, StringComparison.OrdinalIgnoreCase));
        Save();
    }

    public void Clear()
    {
        _items.Clear();
        Save();
    }

    private void Save()
    {
        Directory.CreateDirectory(SettingsStore.AppDataDirectory);
        var json = JsonSerializer.Serialize(_items, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(_storagePath, json);
    }
}
