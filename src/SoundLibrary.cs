using System.Security.Cryptography;
using System.Text;

namespace LolVoice;

internal sealed record SoundCategory(string Key, string Name, SoundButton[] Buttons);

internal sealed record LibrarySnapshot(SoundCategory[] Categories, string? Error = null)
{
    internal IEnumerable<SoundButton> Buttons => Categories.SelectMany(category => category.Buttons);
}

internal sealed class SoundLibrary
{
    private readonly object gate = new();
    private BoardSettings? cachedSettings;
    private long lastScan;
    private LibrarySnapshot cached = new([]);

    internal LibrarySnapshot Get(BoardSettings settings, bool force = false)
    {
        lock (gate)
        {
            long now = Environment.TickCount64;
            if (force || !ReferenceEquals(settings, cachedSettings) || now - lastScan >= 2000)
            {
                cached = Scan(settings);
                cachedSettings = settings;
                lastScan = now;
            }
            return cached;
        }
    }

    internal static LibrarySnapshot Scan(BoardSettings settings)
    {
        if (settings.SoundFolder is not string root)
        {
            var previous = settings.Buttons.Where(button => IsSupported(button.File) && File.Exists(button.File))
                .Select(button => button with { Name = Path.GetFileNameWithoutExtension(button.File) }).ToArray();
            return previous.Length == 0 ? new([]) : new([new SoundCategory(".", "现有音效", previous)]);
        }

        if (!Directory.Exists(root))
            return new([], "找不到主音效文件夹，请在电脑端重新选择。");

        try
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint
            };
            var overrides = settings.Buttons
                .DistinctBy(button => button.File, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(button => button.File, StringComparer.OrdinalIgnoreCase);
            var categories = Directory.EnumerateFiles(root, "*", options)
                .Where(IsSupported)
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .GroupBy(path => Path.GetRelativePath(root, Path.GetDirectoryName(path)!), StringComparer.OrdinalIgnoreCase)
                .OrderBy(group => group.Key != ".")
                .ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
                .Select(group => new SoundCategory(group.Key, group.Key == "." ? "主文件夹" : group.Key.Replace('\\', '/'),
                    group.Select(path =>
                    {
                        var name = Path.GetFileNameWithoutExtension(path);
                        return overrides.TryGetValue(path, out var configured)
                            ? configured with { Name = name, File = path }
                            : new SoundButton(IdForPath(path), name, path);
                    }).ToArray()))
                .ToArray();
            return new(categories);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new([], "无法扫描主音效文件夹，请检查文件夹权限。");
        }
    }

    internal static Guid IdForPath(string path) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToUpperInvariant())).AsSpan(0, 16));

    private static bool IsSupported(string path) => Path.GetExtension(path).ToLowerInvariant() is ".wav" or ".mp3";
}
