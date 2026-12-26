using System.Globalization;
using System.Text;
using Game.Core.Definitions;

namespace Game.Application;

public sealed partial class ReadingConditionFrame
{
    public IReadingText BindText(string key)
    {
        if (!_session.ContentRepository.ReadingTexts.Entries.TryGetValue(key, out var template))
            throw new InvalidOperationException($"未声明高级文本 {key}。");
        return new BoundText(this, template);
    }

    private sealed class BoundText(ReadingConditionFrame frame, ReadingTemplate template) : IInspectableText
    {
        public bool IsCurrent => frame.IsCurrent;
        public ReadingLine? Describe(ReadingTerm term, string locale = "", Func<int, bool>? hasGlyph = null) =>
            Describe(term, locale, hasGlyph, null);
        public ReadingLine? Describe(ReadingTerm term, string locale, Func<int, bool>? hasGlyph,
            Func<string, int, bool>? fontHasGlyph) => frame.Describe(term, locale, hasGlyph, fontHasGlyph);

        public ReadingLine Render(ReadingLayout layout, string locale = "", Func<int, bool>? hasGlyph = null) =>
            Render(layout, locale, hasGlyph, null);
        public ReadingLine Render(ReadingLayout layout, string locale, Func<int, bool>? hasGlyph,
            Func<string, int, bool>? fontHasGlyph)
        {
            string Normalize(string text) => layout == ReadingLayout.Label
                ? text.ReplaceLineEndings(" ").Replace('\t', ' ') : text.ReplaceLineEndings("\n");
            bool Readable(string text, ReadingType? type = null) => text.EnumerateRunes().All(r =>
                Rune.IsWhiteSpace(r) || (type?.Font is { } face && fontHasGlyph != null
                    ? fontHasGlyph(face, r.Value) : hasGlyph?.Invoke(r.Value) != false));
            ReadingLine Fallback(string reason)
            {
                var text = Normalize(template.Fallback);
                return new(layout, [new(Readable(text) ? text : "—")], "", $"{template.Key}：{reason}");
            }

            if (template.Reveal != null && !frame.CanReveal(template))
                return new(layout, [new("—")], "", "当前不能公开该说明。");
            if (!frame.IsCurrent || !template.Contexts.Contains(frame.Context))
                return Fallback($"{frame.Context} 上下文不适用或已失效。");
            var maximum = layout switch
            {
                ReadingLayout.Label => 128,
                ReadingLayout.Hint => 2048,
                ReadingLayout.Body => 16384,
                _ => throw new ArgumentOutOfRangeException(nameof(layout))
            };
            var tag = locale.Replace('_', '-');
            var requestedTag = tag;
            while (true)
            {
                if (template.Lines.TryGetValue(tag, out var parts))
                {
                    // Structure fallback selects content; number formats and bound literals
                    // still follow the player's requested language.
                    var result = RenderCandidate(parts, requestedTag);
                    if (result != null) return result;
                }
                if (tag.Length == 0) return Fallback("缺字、空内容或超出排版限制。");
                int split = tag.LastIndexOf('-');
                tag = split < 0 ? "" : tag[..split];
            }

            ReadingLine? RenderCandidate(IReadOnlyList<ReadingPart> parts, string selectedLocale)
            {
                var runs = new List<ReadingRun>();
                int length = 0, breaks = 0;
                bool visible = false;
                bool Append(IReadOnlyList<ReadingPart> sequence)
                {
                    foreach (var part in sequence)
                    {
                        if (part is ReadingBranch branch)
                        {
                            if (!Append(frame.Evaluate(branch.Condition) ? branch.Then : branch.Else)) return false;
                            continue;
                        }
                        ReadingRun run;
                        if (part is ReadingLiteral literal)
                        {
                            string text = literal.Text;
                            if (literal.Language is { } binding)
                            {
                                var resolution = binding.Catalog.Resolve(binding.Target, binding.Key, selectedLocale,
                                    binding.Original, binding.Inline, binding.Slot,
                                    candidate => Normalize(candidate).Length <= maximum && Readable(Normalize(candidate), part.Typography));
                                if (resolution.Value == null) return false;
                                text = resolution.Value;
                            }
                            run = literal.Term != null && !frame.CanReveal(literal.Term)
                                ? new(Normalize(text), literal.Style)
                                : new(Normalize(text), literal.Style, literal.Term, literal.Icon, literal.Inspection);
                        }
                        else if (part is ReadingValue value)
                            run = new(Normalize(Format(frame.ReadValue(value.Field, template.Key), value.Format, selectedLocale)), value.Style);
                        else if (part is ReadingInterpolated translated)
                        {
                            string? formatted = translated.Template.Render(selectedLocale,
                                key => translated.Values.TryGetValue(key, out var field)
                                    ? ToObject(frame.ReadValue(field, template.Key)) : null);
                            if (formatted == null) return false;
                            run = new(Normalize(formatted), translated.Style);
                        }
                        else throw new InvalidOperationException("未知文本片段。");
                        if (run.Text.Length == 0) continue;
                        length += run.Text.Length;
                        if (length > maximum) return false;
                        if (layout == ReadingLayout.Hint && (breaks += run.Text.Count(c => c == '\n')) > 11)
                            return false;
                        visible |= !string.IsNullOrWhiteSpace(run.Text);
                        runs.Add(part.Motion == GlyphMotion.None && part.Typography == null ? run :
                            run with { Motion = part.Motion, Typography = part.Typography });
                    }
                    return true;
                }

                try
                {
                    if (!Append(parts) || !visible) return null;
                    var whole = ReadingLine.WholeClusters(runs.AsReadOnly());
                    if ((hasGlyph != null || fontHasGlyph != null) && whole.Any(r => !Readable(r.Text, r.Typography)))
                        return null;
                    return new ReadingLine(layout, whole, selectedLocale)
                        { Punctuation = layout == ReadingLayout.Body && template.Punctuation };
                }
                catch (Exception e) when (e is ExpressionException or InvalidOperationException)
                {
                    // Never show a partially evaluated label or treat an unavailable condition as false.
                    return Fallback(e.Message);
                }
            }
        }

        private static string Format(ExpressionValue value, string? format, string locale)
        {
            CultureInfo culture;
            try { culture = string.IsNullOrWhiteSpace(locale) ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo(locale.Replace('_', '-')); }
            catch (CultureNotFoundException) { culture = CultureInfo.InvariantCulture; }
            return value.Kind switch
            {
                ExpressionValueKind.Text => value.Text!,
                ExpressionValueKind.Boolean => value.Boolean ? "true" : "false",
                ExpressionValueKind.Number => value.Number.ToString(format switch
                {
                    "percent" => "0.##%",
                    "signed" => "+0.##;-0.##;0",
                    "locale0" => "N0", "locale1" => "N1", "locale2" => "N2", "localePercent" => "P",
                    null => "0.##",
                    _ => format
                }, format is "locale0" or "locale1" or "locale2" or "localePercent" ? culture : CultureInfo.InvariantCulture),
                _ => throw new InvalidOperationException("不能显示列表。")
            };
        }

        private static object? ToObject(ExpressionValue value) => value.Kind switch
        {
            ExpressionValueKind.Text => value.Text,
            ExpressionValueKind.Number => value.Number,
            ExpressionValueKind.Boolean => value.Boolean,
            _ => null
        };
    }
}
