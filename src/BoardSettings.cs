using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace LolVoice;

internal sealed record SoundButton(Guid Id, string Name, string File, int Volume = 10);
internal sealed record BoardSettings(string AccessCode, string? MicrophoneId, SoundButton[] Buttons,
    bool MonitorSound = false, string? SoundFolder = null, string? AllowedSubnet = null);

internal sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    private readonly object gate = new();
    private readonly string path;
    private (long Size, DateTime LastWrite) fileStamp;
    private BoardSettings current;

    internal SettingsStore(string folder, string? legacyPath = null)
    {
        path = Path.Combine(Path.GetFullPath(folder), "settings.json");
        bool hasLocalSettings = File.Exists(path);
        current = hasLocalSettings ? ReadSettings(path) : File.Exists(legacyPath)
            ? ReadSettings(legacyPath!) : new BoardSettings(NewAccessCode(), null, []);
        if (!IsAccessCode(current.AccessCode))
        {
            current = current with { AccessCode = NewAccessCode() };
            Save(current);
        }
        else if (hasLocalSettings)
            fileStamp = GetFileStamp();
        else
            Save(current);
    }

    internal BoardSettings Current
    {
        get
        {
            lock (gate)
            {
                try
                {
                    var stamp = GetFileStamp();
                    if (stamp != fileStamp)
                    {
                        var next = ReadSettings(path);
                        if (IsAccessCode(next.AccessCode))
                        {
                            current = next;
                            fileStamp = stamp;
                        }
                    }
                }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException)
                {
                    // Keep serving the last valid board while an external editor is writing.
                }
                return current;
            }
        }
    }

    private static bool IsAccessCode(string code) => code.Length == 6 &&
        code.All(character => char.IsAsciiDigit(character) || char.IsAsciiLetterUpper(character));

    private static string NewAccessCode()
    {
        const string alphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";
        string code;
        do { code = RandomNumberGenerator.GetString(alphabet, 6); }
        while (!code.Any(char.IsAsciiDigit) || !code.Any(char.IsAsciiLetterUpper));
        return code;
    }

    private (long Size, DateTime LastWrite) GetFileStamp()
    {
        var info = new FileInfo(path);
        return (info.Length, info.LastWriteTimeUtc);
    }

    private static BoardSettings ReadSettings(string filename)
    {
        var settings = JsonSerializer.Deserialize<BoardSettings>(File.ReadAllText(filename), JsonOptions)
            ?? throw new InvalidDataException("配置文件为空。");
        if (string.IsNullOrWhiteSpace(settings.AccessCode))
            throw new InvalidDataException("配置文件需要有 accessCode 字段。");

        var entries = settings.Buttons ?? [];
        var buttons = new SoundButton[entries.Length];
        var ids = new HashSet<Guid>();
        for (int i = 0; i < buttons.Length; i++)
        {
            var entry = entries[i];
            if (entry is null || string.IsNullOrWhiteSpace(entry.File)
                || entry.Volume is < 1 or > 100)
                throw new InvalidDataException($"第 {i + 1} 条音效配置的路径或音量无效。");

            string file = Path.GetFullPath(entry.File, Path.GetDirectoryName(filename)!);
            Guid id = entry.Id == Guid.Empty ? SoundLibrary.IdForPath(file) : entry.Id;
            if (!ids.Add(id))
                throw new InvalidDataException($"第 {i + 1} 条音效与其他按钮的 ID 重复。");
            buttons[i] = entry with { Id = id, Name = Path.GetFileNameWithoutExtension(file), File = file };
        }
        string? soundFolder = string.IsNullOrWhiteSpace(settings.SoundFolder) ? null :
            Path.GetFullPath(settings.SoundFolder, Path.GetDirectoryName(filename)!);
        string? allowedSubnet = settings.AllowedSubnet?.Trim();
        if (allowedSubnet?.Length == 0)
            allowedSubnet = null;
        if (allowedSubnet is not null)
        {
            if (!IPNetwork.TryParse(allowedSubnet, out var network))
                throw new InvalidDataException("allowedSubnet 需要使用有效的 CIDR 网段，例如 192.168.1.0/24。");
            allowedSubnet = network.ToString();
        }
        return settings with { Buttons = buttons, SoundFolder = soundFolder, AllowedSubnet = allowedSubnet };
    }

    internal void Save(BoardSettings settings, BoardSettings? original = null)
    {
        lock (gate)
        {
            if (original is not null && (!ReferenceEquals(Current, original) || GetFileStamp() != fileStamp))
                throw new InvalidOperationException("配置文件已被更新。请重新打开配置窗口再保存。");

            string folder = Path.GetDirectoryName(path)!;
            Directory.CreateDirectory(folder);
            string appFolder = Path.GetDirectoryName(folder)!;
            string PortablePath(string file) => file.StartsWith(appFolder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                ? Path.GetRelativePath(folder, file) : file;
            var stored = settings with
            {
                SoundFolder = settings.SoundFolder is string root ? PortablePath(root) : null,
                Buttons = settings.Buttons.Select(button => button with { File = PortablePath(button.File) }).ToArray()
            };
            string pending = path + ".tmp";
            File.WriteAllText(pending, JsonSerializer.Serialize(stored, JsonOptions));
            File.Move(pending, path, overwrite: true);
            fileStamp = GetFileStamp();
            current = settings;
        }
    }
}
