using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Game.Core.Definitions;

namespace Game.Application.Mods;

public enum NoticeSource { Missing, Package, Companion, Invalid, Mismatch }

// Optional metadata, deliberately outside the loadout and save fingerprints.
public sealed record ModLegalNotice(NoticeSource Source, string? Notice = null, string? Copyright = null,
    string? LicenseFile = null, string? CreditsFile = null)
{
    private sealed record Declaration(string Notice, string? Copyright, string? LicenseFile, string? CreditsFile,
        Dictionary<string, string>? Translations, string? ManifestSha256);
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, MaxDepth = 3,
        AllowDuplicateProperties = false, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    private static readonly UTF8Encoding Strict = new(false, true);

    public static ModLegalNotice Read(ModContext mod, string language)
    {
        try
        {
            var dir = Path.TrimEndingDirectorySeparator(mod.ModDirectoryPath);
            if (File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint)) return new(NoticeSource.Invalid);
            var path = Path.Combine(dir, "legal.json");
            bool companion = !File.Exists(path);
            if (companion)
            {
                path = dir + ".legal.json";
                if (!File.Exists(path)) return new(NoticeSource.Missing);
            }
            var data = JsonSerializer.Deserialize<Declaration>(ReadText(path, 32768), Options)
                ?? throw new FormatException();
            if (companion)
            {
                // A frozen distribution's companion cannot follow a replaced manifest.
                if (data.ManifestSha256 is not { Length: 64 } expected || !expected.All(char.IsAsciiHexDigit))
                    return new(NoticeSource.Invalid);
                using var manifest = Open(Path.Combine(dir, ModManifest.FileName));
                if (!expected.Equals(Convert.ToHexString(SHA256.HashData(manifest)), StringComparison.OrdinalIgnoreCase))
                    return new(NoticeSource.Mismatch);
            }
            else if (data.ManifestSha256 != null) return new(NoticeSource.Invalid);

            var notice = Line(data.Notice, 240);
            if (data.Translations != null)
            {
                var map = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var (key, value) in data.Translations)
                    if (!map.TryAdd(LanguageTag.Normalize(key), Line(value, 240)))
                        return new(NoticeSource.Invalid);
                for (var tag = LanguageTag.Normalize(language); tag.Length > 0; tag = LanguageTag.Parent(tag))
                    if (map.TryGetValue(tag, out var text)) { notice = text; break; }
            }
            if (!ValidFile(data.LicenseFile) || !ValidFile(data.CreditsFile)) return new(NoticeSource.Invalid);
            return new(companion ? NoticeSource.Companion : NoticeSource.Package, notice,
                data.Copyright == null ? null : Line(data.Copyright, 512), data.LicenseFile, data.CreditsFile);
        }
        catch (Exception ex) when (ex is JsonException or FormatException || Unreadable(ex))
        {
            return new(NoticeSource.Invalid);
        }
    }

    public string? ReadAttachment(ModContext mod, bool credits)
    {
        var name = credits ? CreditsFile : LicenseFile;
        if (name == null || !ValidFile(name)) return null;
        try
        {
            if (File.GetAttributes(mod.ModDirectoryPath).HasFlag(FileAttributes.ReparsePoint)) return null;
            var text = ReadText(Path.Combine(mod.ModDirectoryPath, name), 512 * 1024);
            return string.IsNullOrWhiteSpace(text) || text.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t'))
                ? null : text;
        }
        catch (Exception ex) when (Unreadable(ex)) { return null; }
    }

    private static bool Unreadable(Exception ex) => ex is IOException or InvalidDataException
        or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    private static string Line(string? text, int limit)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > limit ||
            text.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029' or >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069'))
            throw new FormatException();
        return text.Trim();
    }

    private static bool ValidFile(string? name) => name == null ||
        name.Length is > 4 and <= 96 && name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) &&
        name[..^4].All(c => char.IsLetterOrDigit(c) || c is '-' or '_') &&
        !System.Text.RegularExpressions.Regex.IsMatch(name, @"^(?i:con|prn|aux|nul|com[0-9]|lpt[0-9])\.");

    private static FileStream Open(string path)
    {
        if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new InvalidDataException();
        return File.OpenRead(path);
    }

    private static string ReadText(string path, int limit)
    {
        using var file = Open(path);
        long size = file.Length;
        if (size > limit) throw new InvalidDataException();
        var bytes = new byte[(int)size];
        file.ReadExactly(bytes);
        return Strict.GetString(bytes).TrimStart('\uFEFF');
    }
}
