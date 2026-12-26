using System.Text.Json.Nodes;

namespace Game.Content.Loading;

internal static partial class ModContentLoader
{
    // Per definition. The load report keeps history; only effective writers participate in conflicts.
    private sealed class PatchWrites
    {
        private enum Kind { Value, Addition, Order }
        private sealed record Write(string Path, PatchSource Source, Kind Kind);
        private readonly List<Write> _active = [];
        private readonly List<Write> _locks = [];
        private readonly Dictionary<(string ModId, string Path, Kind Kind), Write> _claims = [];

        public void CheckReintroduction(string address, string modId, string file, List<ContentLoadWarning> warnings)
        {
            var reserved = _locks.FirstOrDefault(w => w.Source.ModId != modId);
            if (reserved != null)
                throw new ContentLoadException($"独占写入冲突：{address}{reserved.Path} ({reserved.Source.Description}) ↔ mod '{modId}', file '{file}'。");
            var removed = _active.Single().Source;
            if (removed.ModId != modId)
                warnings.Add(new ContentLoadWarning(address, removed.ModId, modId,
                    $"'{address}' 由 mod '{modId}', file '{file}' 重建，先前由 {removed.Description} 删除。"));
        }

        private static bool Covers(string parent, string child) =>
            parent == child || (child.Length > parent.Length && child[parent.Length] == '/' &&
                                child.StartsWith(parent, StringComparison.Ordinal));

        public void Record(RawTarget target, string path, JsonNode? previous, JsonNode? current,
            PatchSource source, List<ContentLoadWarning> warnings, bool addition = false, bool existed = true)
        {
            var kind = source.Operation switch
            {
                "moveBefore" or "moveAfter" => Kind.Order,
                _ => addition ? Kind.Addition : Kind.Value,
            };
            var write = new Write(path, source, kind);
            // An exclusive field stays reserved even after another operation by the same author.
            IEnumerable<Write> claims = source.Exclusive ? _claims.Values : _locks;
            foreach (var prior in claims)
            {
                if (prior.Source.ModId == source.ModId) continue;
                // Reordering doesn't change the value of a selected item's fields.
                if (kind == Kind.Order && !Covers(prior.Path, path)) continue;
                if (prior.Kind == Kind.Order && !Covers(path, prior.Path)) continue;
                if (!Covers(prior.Path, path) && !Covers(path, prior.Path)) continue;
                throw new ContentLoadException(
                    $"独占写入冲突：{target.Address}{prior.Path} ({prior.Source.Description}) ↔ " +
                    $"{target.Address}{path} ({source.Description})。");
            }
            _claims[(source.ModId, path, kind)] = write;
            if (source.Exclusive) _locks.Add(write);

            var conflicts = new HashSet<Write>();
            if (kind == Kind.Value)
            {
                // Compare actual values at the time of the write. A newer child masks its parent.
                var changed = !existed || source.Operation == "remove" || !JsonNode.DeepEquals(previous, current);
                if (changed && _active.Count != 0)
                {
                    foreach (var leaf in Differences(path, previous, current))
                    {
                        Write? nearest = null;
                        foreach (var prior in _active)
                        {
                            if (prior.Kind != Kind.Value || !Covers(prior.Path, leaf)) continue;
                            if (nearest == null || prior.Path.Length > nearest.Path.Length) nearest = prior;
                        }
                        if (nearest != null) conflicts.Add(nearest);
                        foreach (var prior in _active)
                            if (prior.Kind == Kind.Value && Covers(leaf, prior.Path)) conflicts.Add(prior);
                    }
                    foreach (var prior in _active)
                        if (prior.Kind != Kind.Value && Covers(path, prior.Path) &&
                            !JsonNode.DeepEquals(At(previous, path, prior.Path), At(current, path, prior.Path)))
                            conflicts.Add(prior);
                }
                _active.RemoveAll(prior => Covers(path, prior.Path));
            }
            else if (kind == Kind.Order)
            {
                if (!JsonNode.DeepEquals(previous, current))
                    foreach (var prior in _active)
                        if (prior.Kind == Kind.Order && prior.Path == path) conflicts.Add(prior);
                _active.RemoveAll(prior => prior.Path == path && prior.Kind == Kind.Order);
            }
            _active.Add(write);
            foreach (var prior in conflicts)
            {
                if (prior.Source.ModId == source.ModId) continue;
                var address = target.Address + (prior.Path.Length > path.Length ? prior.Path : path);
                warnings.Add(new ContentLoadWarning(address, prior.Source.ModId, source.ModId,
                    $"Mod '{source.ModId}' overrides a value previously written by mod '{prior.Source.ModId}' at '{address}'. " +
                    $"{prior.Source.Description} → {source.Description}."));
            }
        }

        private static JsonNode? At(JsonNode? value, string root, string path)
        {
            if (root == path) return value;
            foreach (var part in path[(root.Length + 1)..].Split('/'))
            {
                var key = part.Replace("~1", "/").Replace("~0", "~");
                value = value switch
                {
                    JsonObject obj => obj[key],
                    JsonArray array when key.StartsWith('@') => ById(array)?.GetValueOrDefault(key[1..]),
                    _ => null,
                };
            }
            return value;
        }

        // Json null is a value. Removal and creation reach this method even when both values are null.
        private static IEnumerable<string> Differences(string path, JsonNode? before, JsonNode? after)
        {
            if (before is JsonObject a && after is JsonObject b)
            {
                foreach (var key in a.Select(p => p.Key).Union(b.Select(p => p.Key), StringComparer.Ordinal))
                {
                    var left = a.TryGetPropertyValue(key, out var old);
                    var right = b.TryGetPropertyValue(key, out var value);
                    if (left == right && JsonNode.DeepEquals(old, value)) continue;
                    foreach (var leaf in Differences(path + "/" + EscapePointer(key), old, value))
                        yield return leaf;
                }
                yield break;
            }
            if (before is JsonArray list && after is JsonArray next &&
                ById(list) is { } first && ById(next) is { } second)
            {
                foreach (var id in first.Keys.Union(second.Keys, StringComparer.Ordinal))
                {
                    var old = first.GetValueOrDefault(id);
                    var value = second.GetValueOrDefault(id);
                    if (JsonNode.DeepEquals(old, value)) continue;
                    foreach (var leaf in Differences(path + "/@" + EscapePointer(id), old, value))
                        yield return leaf;
                }
                // Pure order changes are separate from the values of individual items.
                yield break;
            }
            yield return path;
        }

        private static Dictionary<string, JsonNode>? ById(JsonArray list)
        {
            var result = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
            foreach (var node in list)
                if (node is not JsonObject obj || obj["id"] is not JsonValue id ||
                    !id.TryGetValue<string>(out var key) || !result.TryAdd(key, obj)) return null;
            return result;
        }
    }
}
