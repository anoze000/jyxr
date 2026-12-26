using Game.Content.Loading;
using Game.Core.Definitions;
using System.Text;
using System.Text.Json;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    // TestScratch may be archived with the regression report. Only the ciphertext
    // and diagnostics belong there; remove exactly the keys made by this case.
    private sealed class TestKeys89 : IDisposable
    {
        private readonly List<string> _files = [];
        public void Add(string directory, string id)
        {
            LanguageBundle.GenerateKey(directory, id);
            _files.Add(LanguageBundle.KeyFile(directory, id));
        }

        public void Dispose()
        {
            foreach (var file in _files) File.Delete(file);
        }
    }

    private static (ModContentInput Source, ModContentInput Translation, string Keys) Setup89()
    {
        var source = Language85();
        var parent = new DirectoryInfo(source.ModDirectoryPath).Parent!.Parent!;
        string keys = Path.Combine(parent.FullName, "launcher", "language-keys");
        var addon = Language85("river89", translation: true) with { LanguageKeyDirectory = keys };
        var target = LanguagePackLoader.ReadPackage(source);
        File.WriteAllText(Path.Combine(addon.ModDirectoryPath, "language", "sources.json"),
            JsonSerializer.Serialize(new { prompt = target.Exact("zh-Hans", "prompt")!.SourceSha256 }));
        return (source with { LanguageKeyDirectory = keys }, addon, keys);
    }

    private static ModContentInput Bundle89(ModContentInput input, LanguagePack? target, string? keys)
    {
        var bytes = LanguagePackLoader.Publish(input, target, keys);
        string output = Path.Combine(CreateTempProjectDataRoot().ModsDirectoryPath, input.ModId);
        Directory.CreateDirectory(Path.Combine(output, "language"));
        File.WriteAllBytes(Path.Combine(output, "language", LanguageBundle.FileName), bytes);
        if (input.Required)
        {
            var data = input.DataDirectoryPath;
            foreach (string file in Directory.EnumerateFiles(data, "*", SearchOption.AllDirectories))
            {
                string path = Path.Combine(output, "data", Path.GetRelativePath(data, file));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.Copy(file, path);
            }
        }
        return input with { ModDirectoryPath = output };
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("packed")]
    [InlineData("encrypted")]
    public void F89_B32_SourceAndAddonShareTheSameResolutionAndFallback(string format)
    {
        using var generated = new TestKeys89();
        var (source, translation, keys) = Setup89();
        if (format != "plain")
        {
            if (format == "encrypted")
            {
                generated.Add(keys, source.ModId);
                generated.Add(keys, translation.ModId);
            }
            var secret = format == "encrypted" ? keys : null;
            source = Bundle89(source, null, secret);
            translation = Bundle89(translation, LanguagePackLoader.ReadPackage(source), secret);
        }
        var loader = new JsonContentLoader();
        var preview = LanguageAvailability.Inspect([source, translation]);
        var coverage = Assert.Single(preview.For("zh-Hant-TW"));
        Assert.Equal((2, 0, 1, 1), (coverage.Total, coverage.Exact, coverage.Parent, coverage.Missing));
        var repo = loader.LoadFromMods([source, translation]);
        var hit = repo.Languages!.Resolve(source.ModId, "prompt", "zh-Hant-TW");
        Assert.Equal("去哪兒", hit.Value);
        Assert.Equal(translation.ModId, hit.Selected!.Provider);
        Assert.Equal("zh-Hant/menu.yml", hit.Selected.File);
        Assert.Equal(1, hit.Selected.Line);
        Assert.Equal(2, hit.Selected.LoadOrder);
        Assert.Equal(LanguageValueSource.Translation, hit.Selected.Source);
        var missing = repo.Languages.Resolve(source.ModId, "road", "zh-Hant");
        Assert.Equal("走山路", missing.Value);
        Assert.Equal(LanguageValueSource.Default, missing.Selected!.Source);
        Assert.Equal("去哪儿", loader.LoadFromMods([source]).Languages!.Resolve(source.ModId, "prompt", "zh-Hant").Value);
        Assert.Equal("去哪兒", repo.Languages.Resolve(source.ModId, "prompt", "zh-Hant").Value);
        Assert.All(repo.LanguagePacks, p => Assert.Equal("language/" +
            (format == "plain" ? "manifest.json" : "book.jyl"), p.SourceFile));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void F89_B33_BadReloadKeepsPublishedBookAndDoesNotExtract(bool encrypted)
    {
        using var generated = new TestKeys89();
        var (source, addon, keys) = Setup89();
        if (encrypted) generated.Add(keys, addon.ModId);
        var copy = Bundle89(addon, LanguagePackLoader.ReadPackage(source), encrypted ? keys : null);
        var loader = new JsonContentLoader();
        var live = loader.LoadFromMods([source, copy]);
        string path = Path.Combine(copy.ModDirectoryPath, "language", LanguageBundle.FileName);
        byte[] raw = File.ReadAllBytes(path);
        raw[^1] ^= 1;
        File.WriteAllBytes(path, raw);
        var error = Assert.Throws<ContentLoadException>(() => loader.LoadFromMods([source, copy]));
        Assert.Contains(encrypted ? "认证失败" : "校验失败", error.Message);
        Assert.Throws<ContentLoadException>(() => LanguageAvailability.Inspect([source, copy]));
        Assert.Equal("去哪兒", live.Languages!.Resolve(source.ModId, "prompt", "zh-Hant").Value);
        Assert.Equal([path], Directory.GetFiles(copy.ModDirectoryPath, "*", SearchOption.AllDirectories));
        raw[^1] ^= 1;
        File.WriteAllBytes(path, raw);
        Assert.Equal("去哪兒", loader.LoadFromMods([source, copy]).Languages!.Resolve(source.ModId, "prompt", "zh-Hant").Value);
    }

    [Fact]
    public void F89_B33_KeyIsSeparatePerProviderAndNeverOverwritten()
    {
        using var generated = new TestKeys89();
        var (source, addon, keys) = Setup89();
        generated.Add(keys, addon.ModId);
        Assert.Throws<IOException>(() => LanguageBundle.GenerateKey(keys, addon.ModId));
        var book = LanguagePackLoader.ReadPackage(source);
        var copy = Bundle89(addon, book, keys);
        var a = File.ReadAllBytes(Path.Combine(copy.ModDirectoryPath, "language", LanguageBundle.FileName));
        var b = LanguagePackLoader.Publish(addon, book, keys);
        Assert.False(a.SequenceEqual(b));
        Assert.True(a.AsSpan().IndexOf(Encoding.UTF8.GetBytes("去哪兒")) < 0);
        Assert.Contains("授权", Assert.Throws<ContentLoadException>(() =>
            LanguageAvailability.Inspect([source, copy with { LanguageKeyDirectory = null }])).Message);
        string other = CreateTempProjectDataRoot().LanguageKeyDirectory;
        generated.Add(other, addon.ModId);
        Assert.Contains("认证失败", Assert.Throws<ContentLoadException>(() =>
            LanguageAvailability.Inspect([source, copy with { LanguageKeyDirectory = other }])).Message);
        Assert.Equal("去哪兒", LanguagePackLoader.ReadPackage(copy, book).Exact("zh-Hant", "prompt")!.Value);
    }

    [Theory]
    [InlineData("version")]
    [InlineData("provider")]
    [InlineData("pin")]
    [InlineData("truncated")]
    [InlineData("extra")]
    [InlineData("oversize")]
    [InlineData("unknown-format")]
    public void F89_B33_BundleScopeAndBoundsAreEnforced(string problem)
    {
        var (source, addon, _) = Setup89();
        var book = LanguagePackLoader.ReadPackage(source);
        var copy = Bundle89(addon, book, null);
        string dir = Path.Combine(copy.ModDirectoryPath, "language");
        string file = Path.Combine(dir, LanguageBundle.FileName);
        var bytes = File.ReadAllBytes(file);
        switch (problem)
        {
            case "version": copy = copy with { ModVersion = "2" }; break;
            case "provider": copy = copy with { ModId = "different" }; break;
            case "pin": copy = copy with { TranslationDependency = (source.ModId, "2") }; break;
            case "truncated": File.WriteAllBytes(file, bytes[..20]); break;
            case "extra": File.WriteAllText(Path.Combine(dir, "manifest.json"), "{}"); break;
            case "oversize": bytes[12] = 127; File.WriteAllBytes(file, bytes); break;
            case "unknown-format": bytes[7] = 99; File.WriteAllBytes(file, bytes); break;
        }
        Assert.Throws<ContentLoadException>(() => LanguagePackLoader.ReadPackage(copy, book));
    }

    [Fact]
    public void F89_B33_ReleaseRejectsUndeclaredFilesAndWrongPlaceholders()
    {
        var (source, addon, _) = Setup89();
        var book = LanguagePackLoader.ReadPackage(source);
        File.WriteAllText(Path.Combine(addon.ModDirectoryPath, "language", "zh-Hant", "menu.yml"),
            "prompt: \"{extra}\"\n");
        Assert.Throws<ContentLoadException>(() => LanguagePackLoader.Publish(addon, book, null));
        File.WriteAllText(Path.Combine(source.ModDirectoryPath, "language", "private.txt"), "工作底稿");
        Assert.Throws<ContentLoadException>(() => LanguagePackLoader.ReadPackage(source));
        Assert.Throws<ContentLoadException>(() => LanguagePackLoader.Publish(source, null, null));
    }
}
