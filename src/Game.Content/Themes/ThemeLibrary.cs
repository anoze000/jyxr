using System.Text;
using System.Text.Json;

namespace Game.Content.Themes;

public enum ThemeImportStatus { Installed, Duplicate, WrongScope, RequiresMod, Invalid, StorageError }

public sealed record ThemeImportResult(ThemeImportStatus Status, string? Key = null, string? Detail = null);

// Installation never changes a user's choice. Only already validated parameters
// enter the library; the source filename is not trusted as a destination.
public static class ThemeLibrary
{
    internal static bool IsFileId(string id)
    {
        if (!ThemeCatalog.ValidId(id)) return false;
        var first = id.Split('.')[0].ToUpperInvariant();
        return first is not ("CON" or "PRN" or "AUX" or "NUL") &&
            !(first.Length == 4 && first[..3] is "COM" or "LPT" && char.IsAsciiDigit(first[3]));
    }

    public static ThemeImportResult Install(ThemeChoices choices, string directory, string source)
    {
        string extension = Path.GetExtension(source).ToLowerInvariant();
        if (extension != ".json")
            return new(extension is ".zip" or ".pck" ? ThemeImportStatus.RequiresMod : ThemeImportStatus.Invalid);
        try
        {
            var reader = new SimpleThemeImporter(choices.Scope, choices.Media);
            SimpleTheme item;
            try { item = reader.ImportFile(source); }
            catch (InvalidDataException ex)
            {
                return new(ClassifyFailure(source, choices.Scope), Detail: ex.Message);
            }
            if (!IsFileId(item.Id)) return new(ThemeImportStatus.Invalid);
            string key = "local:" + item.Id;
            string name = item.Id + ".json";
            var root = Directory.CreateDirectory(directory);
            if (root.Attributes.HasFlag(FileAttributes.ReparsePoint)) return new(ThemeImportStatus.StorageError);
            string final = Path.Combine(root.FullName, name);
            if (root.EnumerateFileSystemInfos().Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                return new(ThemeImportStatus.Duplicate, key);

            string temp = Path.Combine(root.FullName, $".{Guid.NewGuid():N}.tmp");
            bool created = false;
            try
            {
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    created = true;
                    output.Write(Encoding.UTF8.GetBytes(item.Document.GetRawText()));
                    output.Flush(true);
                }
                try { File.Move(temp, final, overwrite: false); }
                catch (IOException) when (File.Exists(final)) { return new(ThemeImportStatus.Duplicate, key); }
                created = false;
                return new(ThemeImportStatus.Installed, key);
            }
            finally { if (created) File.Delete(temp); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new(ThemeImportStatus.StorageError, Detail: ex.Message);
        }
    }

    // Diagnostics only; a failure can never be retried as another document type.
    private static ThemeImportStatus ClassifyFailure(string source, ThemeScope scope)
    {
        using var file = File.OpenRead(source);
        if (file.Length > ThemeCatalog.Document.GetProperty("document").GetProperty("maxBytes").GetInt32())
            return ThemeImportStatus.Invalid;
        try
        {
            using var json = JsonDocument.Parse(file);
            var root = json.RootElement;
            if (root.ValueKind == JsonValueKind.Array) return ThemeImportStatus.RequiresMod;
            if (root.ValueKind != JsonValueKind.Object) return ThemeImportStatus.Invalid;
            if (root.TryGetProperty("kind", out var kind) && kind.ValueKind == JsonValueKind.String && kind.ValueEquals("advanced") ||
                root.EnumerateObject().Any(p => p.Name is "resources" or "pages" or "nodes" or "themes" or "packs"))
                return ThemeImportStatus.RequiresMod;
            return root.TryGetProperty("scope", out var target) && target.ValueKind == JsonValueKind.String &&
                target.GetString() is "launcher" or "game" && !target.ValueEquals(ThemeCatalog.ScopeName(scope))
                ? ThemeImportStatus.WrongScope : ThemeImportStatus.Invalid;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return ThemeImportStatus.Invalid; }
    }
}
