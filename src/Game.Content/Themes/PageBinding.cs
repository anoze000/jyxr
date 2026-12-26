using Game.Content.Loading;
using Game.Core.Definitions;
using System.Text.Json;
using static Game.Content.Loading.ReadingButtonLoader;

namespace Game.Content.Themes;

public sealed record PageBinding(ButtonChoice<bool> Visible, ButtonChoice<bool> Enabled,
    ButtonChoice<string>? Label, ButtonChoice<string>? Reason, ButtonChoice<ButtonHint?>? Hint,
    ButtonChoice<string>? Action, bool Inspection);

// A reference to a previously compiled template does not imply permission to read all its fields.
internal sealed class PageBindingCompiler(ModContentInput input, InMemoryContentRepository repository, string page)
{
    private readonly HashSet<string> _conditions = [], _texts = [];
    private readonly Queue<string> _pending = [];

    internal PageBinding Compile(JsonElement node, string kind, string at)
    {
        if (input.ConditionSource is not { RichText: true, Required: true } source ||
            kind == "button" && !source.Buttons)
            throw new ContentLoadException($"{at} 需要 ui.rich-text、ui.conditions，按钮另需 ui.buttons。");
        try
        {
            var reader = new Compiler(input.ModId, at, source, new HashSet<ReadingContext> { ReadingContext.Game },
                repository, []);
            if (kind == "rich")
            {
                Only(node, at, "visible", "label");
                Require(node, "label", at);
            }
            else Only(node, at, "visible", "enabled", "label", "reason", "hint", "action");
            if (!node.EnumerateObject().Any()) throw new FormatException("绑定为空。");
            ButtonChoice<string>? Text(string field) => node.TryGetProperty(field, out var value)
                ? reader.Choice(value, at + "." + field, reader.Text) : null;
            string Action(JsonElement value, string path)
            {
                string key = Name(value, path);
                if (page == "roster" ? key is not ("previous" or "next" or "equipment" or "skills") : key != "open")
                    throw new FormatException($"{path} 未公开的动作 {key}。");
                return key;
            }
            var binding = new PageBinding(reader.Guard(node, "visible", at), reader.Guard(node, "enabled", at),
                Text("label"), Text("reason"),
                node.TryGetProperty("hint", out var hint) ? reader.Choice(hint, at + ".hint", reader.Hint) : null,
                node.TryGetProperty("action", out var action) ? reader.Choice(action, at + ".action", Action) : null,
                source.Inspection);
            if (binding.Hint != null && !source.Inspection) throw new FormatException("提示需要 ui.inspection。");
            Check(binding.Visible);
            Check(binding.Enabled);
            Check(binding.Action);
            Check(binding.Label, Request);
            Check(binding.Reason, Request);
            Check(binding.Hint, h =>
            {
                if (h == null) return;
                if (h.Trigger == ButtonHintTrigger.Click) throw new FormatException("页面提示使用 hover 或 both。");
                Request(h.Text);
            });
            while (_pending.TryDequeue(out var key))
            {
                var line = repository.ReadingTexts.Entries[key];
                if (line.Reveal != null) Condition(line.Reveal);
                foreach (var field in line.Fields) Field(field);
                foreach (var parts in line.Lines.Values) Parts(parts);
            }
            return binding;
        }
        catch (FormatException e) { throw new ContentLoadException($"{at}：{e.Message}", e); }
    }

    private void Request(string key)
    {
        if (_texts.Add(key)) _pending.Enqueue(key);
    }

    private void Check<T>(ButtonChoice<T>? choice, Action<T>? read = null)
    {
        if (choice is ButtonChoice<T>.Branch branch)
        {
            Condition(branch.Condition);
            Check(branch.Then, read);
            Check(branch.Else, read);
        }
        else if (choice is ButtonChoice<T>.Literal leaf) read?.Invoke(leaf.Value);
    }

    private void Parts(IReadOnlyList<ReadingPart> parts)
    {
        foreach (var part in parts)
            if (part is ReadingBranch branch)
            {
                Condition(branch.Condition);
                Parts(branch.Then);
                Parts(branch.Else);
            }
            else if (part is ReadingLiteral { Term: { } term })
                Request(repository.ReadingTexts.Terms[term].Key);
    }

    private void Condition(string key)
    {
        if (!_conditions.Add(key)) return;
        foreach (var field in repository.ReadingConditions.Entries[key].Bindings.Values) Field(field);
    }

    private void Field(ReadingBinding field)
    {
        if (field.Source == ReadingSource.Condition) { Condition(field.Key); return; }
        if (field.Source == ReadingSource.BuiltIn && field.Key == "is_game") return;
        ExpressionValueKind? expected = (page, field.Key) switch
        {
            ("roster", "name") => ExpressionValueKind.Text,
            ("roster", "level" or "hp" or "mp" or "attack" or "defence") => ExpressionValueKind.Number,
            ("inventory" or "shop", "selected" or "title") => ExpressionValueKind.Text,
            ("inventory" or "shop", "count") or ("inventory", "quantity") => ExpressionValueKind.Number,
            ("inventory" or "shop", "hasSelection") or ("shop", "canBuy") => ExpressionValueKind.Boolean,
            _ => null
        };
        if (field.Source != ReadingSource.Input || expected == null || !field.Exists && expected != field.Kind)
            throw new FormatException($"{page} 未公开此字段或类型不符：{field.Source}.{field.Key}。");
    }
}
