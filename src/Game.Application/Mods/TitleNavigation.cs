using System.Text.Json;
using System.Text.Json.Serialization;
using Game.Core.Abstractions;
using Game.Core.Definitions;

namespace Game.Application.Mods;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record TitlePage(string Id, IReadOnlyList<string> Buttons, string Fallback);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record TitleRoute(string Id, string Action, string? Page = null,
    IReadOnlyList<string>? Images = null, string? Story = null, string? Document = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record TitleWrite(string Button, string Command, string State, JsonElement Value);

// Button and flow definitions remain in the shared reading catalog. Only this
// menu's explicit results can transfer control to the title host.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record TitleNavigation(string Root, IReadOnlyList<TitlePage> Pages,
    IReadOnlyList<TitleRoute>? Routes = null, IReadOnlyList<TitleWrite>? Writes = null)
{
    private static bool BuiltIn(string id) =>
        id is "start" or "load" or "settings" or "music" or "mods" or "back" or "completed";

    public TitleRoute Resolve(string result) => BuiltIn(result) ? new(result,result) :
        Routes?.FirstOrDefault(r => r.Id == result) ??
        throw new InvalidOperationException($"未声明标题动作 {result}。");

    internal void Validate(ModManifest mod)
    {
        InvalidOperationException Invalid(string why) => new($"「{mod.Id}」titleNavigation：{why}");
        if (mod.TitleMenu != null || mod.Capabilities?.Any(c => c is { Id: ModCapabilities.TitleMenu, Optional: false }) != true)
            throw Invalid("须必选 ui.title 1.0，不能与旧 titleMenu 同时声明。");
        if (Pages is not { Count: > 0 and <= 64 } || Routes?.Count > 256 || Writes?.Count > 256)
            throw Invalid("需要 1–64 页，目标和写入各最多 256 项。");
        var pages = new HashSet<string>(StringComparer.Ordinal);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var page in Pages)
        {
            if (page == null || !ModCapabilities.IsKey(page.Id) || !pages.Add(page.Id) ||
                page.Buttons is not { Count: > 0 and <= 16 } ||
                page.Fallback != (page.Id == Root ? "mods" : "back"))
                throw Invalid($"页面 {page?.Id} 无效、重复或缺少正确退路（首页 mods，子页 back）。");
            var local = new HashSet<string>(StringComparer.Ordinal);
            foreach (var key in page.Buttons)
            {
                if (key?.Split(':') is not [var package, var name] || !ModCapabilities.IsKey(name) ||
                    !local.Add(key) || package != mod.Id && !mod.ResolvedDependencies.Contains(package))
                    throw Invalid($"页面 {page.Id} 按钮 {key} 需要唯一键和直接依赖。");
                keys.Add(key);
            }
        }
        if (!pages.Contains(Root)) throw Invalid($"缺少首页 {Root}。");
        var routes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var route in Routes ?? [])
        {
            if (route == null || !ModCapabilities.IsKey(route.Id) || BuiltIn(route.Id) || !routes.Add(route.Id) ||
                route.Action is not ("page" or "gallery" or "start" or "document") ||
                (route.Action == "document" ? string.IsNullOrWhiteSpace(route.Document) ||
                    !ModStateDeclaration.ReadingSource(mod).Documents : route.Document != null) ||
                (route.Action == "page" ? route.Page == null || !pages.Contains(route.Page) : route.Page != null) ||
                (route.Action == "gallery" ? route.Images is not { Count: > 0 } ||
                    route.Images.Any(string.IsNullOrWhiteSpace) : route.Images != null) ||
                (route.Action == "start" ? string.IsNullOrWhiteSpace(route.Story) : route.Story != null))
                throw Invalid($"动作 {route?.Id} 重名、未知、缺少目标或带有多余字段。");
        }
        var grants = new HashSet<(string, string)>();
        foreach (var write in Writes ?? [])
        {
            if (write == null || !keys.Contains(write.Button) || !write.Button.StartsWith(mod.Id + ":", StringComparison.Ordinal) ||
                !ModCapabilities.IsKey(write.Command) || !grants.Add((write.Button,write.Command)) ||
                mod.States?.SingleOrDefault(s => s.Key == write.State) is not
                    { Scope: "preference" or "session", Writer: "title" } field)
                throw Invalid($"写入 {write?.Command} 需要本包按钮及本包 title 可写的偏好或会话字段。");
            field.Check(write.Value, mod.Id + ":" + field.Key);
        }
    }

    public void ValidateLinks(string owner, IContentRepository repository, ModManifest manifest)
    {
        InvalidOperationException Invalid(string why) => new($"「{owner}」titleNavigation：{why}");
        foreach (var route in Routes ?? [])
            if (route.Story is { } story && (!repository.TryGetStorySegment(story,out var entry) ||
                !ModStateDeclaration.ReadingSource(manifest).CanRead(owner,entry.ScriptId.Split('/')[0])))
                throw Invalid($"目标 {route.Id} 的开局段 {story} 缺失或无直接依赖。");

        var source = ModStateDeclaration.ReadingSource(manifest);
        foreach (var route in Routes ?? [])
            if (route.Action == "document" && (!source.Documents || route.Document == null ||
                !source.CanRead(owner, route.Document.Split(':')[0]) ||
                !repository.ReadingDocuments.Supports(route.Document, ReadingContext.Title)))
                throw Invalid($"目标 {route.Id} 的说明卷 {route.Document} 无效、缺少直接依赖或不适用于标题。");

        var catalog = repository.ReadingButtons;
        foreach (string key in Pages.SelectMany(p => p.Buttons).Distinct(StringComparer.Ordinal))
        {
            if (!catalog.Entries.TryGetValue(key,out var button) || !button.Contexts.Contains(ReadingContext.Title))
                throw Invalid($"按钮 {key} 未定义或不适用于 title。");
            if (!button.Inspection && button.Hint is not ButtonChoice<ButtonHint?>.Literal { Value: null })
                throw Invalid($"按钮 {key} 定义了标题提示，来源包须必选 ui.inspection。");
            bool Allowed(string command) => Writes?.Any(w => w.Button == key && owner + ":" + w.Command == command) == true;
            IReadOnlySet<string> results;
            try { results = catalog.ResultsFor(key, Allowed); }
            catch (InvalidOperationException e) { throw Invalid(e.Message); }
            foreach (var result in results)
                if (result != "" && !BuiltIn(result) && Routes?.Any(r => r.Id == result) != true)
                    throw Invalid($"按钮 {key} 返回了未声明的目标 {result}。");
        }
    }

    public ReadingButtonPage OpenPage(GameSession session, string pageId, IReadingButtonPrompts prompts)
    {
        var page = Pages.Single(p => p.Id == pageId);
        var grants = (Writes ?? []).Where(w => page.Buttons.Contains(w.Button)).Select(w =>
        {
            var prefix = w.Button.Split(':')[0] + ":";
            return new ButtonCommand(w.Button, prefix + w.Command, ReadingContext.Title, _ =>
            {
                var value = w.Value.ValueKind switch
                {
                    JsonValueKind.String => ExpressionValue.FromString(w.Value.GetString()!),
                    JsonValueKind.Number => ExpressionValue.FromNumber(w.Value.GetDouble()),
                    _ => ExpressionValue.FromBoolean(w.Value.GetBoolean())
                };
                session.ModState.Set(prefix + w.State,value,"title");
                return new("completed");
            });
        });
        return new(session, ReadingContext.Title, page.Buttons, key => new(new(page.Id + "/" + key)), prompts, grants);
    }
}
