using System.Text.Json;
using Game.Application.Mods;
using Game.Core.Battle;
using Game.Core.Model;
using Game.Core.Persistence;
using Game.Core.Story;

namespace Game.Application;

public sealed partial class ModStateService : IBattleRuleWindows
{
    private readonly GameSession _session;
    private readonly IReadOnlyDictionary<string, ModStateDeclaration> _definitions;
    private Dictionary<string, ModValueRecord> _slot = new();
    private Dictionary<string, ModValueRecord> _profile;
    private Dictionary<string, ModValueRecord> _preferences = new();
    private readonly Dictionary<string, ModValueRecord> _sessionValues = new();
    private readonly Dictionary<string, Window> _windows = new();
    private Action<IReadOnlyList<ModValueRecord>?>? _savePreferences;

    internal ModStateService(GameSession session)
    {
        _session = session;
        _definitions = session.Capabilities.States;
        _profile = Restore(session.Profile.ModValues, "profile");
    }

    // Fork only battle/action/hit values; the forecast cannot enter real windows or publish changes.
    private ModStateService(ModStateService source)
    {
        _session = source._session;
        _definitions = source._definitions;
        _profile = [];
        foreach (var scope in new[] { "battle", "action", "hit" })
        {
            if (!source._windows.TryGetValue(scope, out var active)) continue;
            var copy = new Window(this, scope, null);
            foreach (var pair in active.Values) copy.Values.Add(pair.Key, pair.Value);
            _windows.Add(scope, copy);
        }
    }

    public void BindPreferences(IReadOnlyList<ModValueRecord>? records, Action<IReadOnlyList<ModValueRecord>?> save)
    {
        ArgumentNullException.ThrowIfNull(save);
        _preferences = Restore(records, "preference");
        _savePreferences = save;
    }

    internal void SetProfile(GameProfile candidate) => _profile = Restore(candidate.ModValues, "profile");

    internal void ReplaceSlot(IReadOnlyList<ModValueRecord>? records, Party roster)
    {
        _slot = Restore(records, "slot", roster);
        RestartPulses();
        _pendingMemories.Clear();
        _windows.Clear();
    }

    internal IReadOnlyList<ModValueRecord>? Snapshot(bool carry = false)
    {
        if (_slot.Count == 0) return null;
        var values = _slot.Values.Where(r => !carry || r.Scope == "save").OrderBy(r => r.Key, StringComparer.Ordinal).ToArray();
        return values.Length == 0 ? null : Array.AsReadOnly(values);
    }

    internal ModValueRecord[] SnapshotChallenge() => _windows.TryGetValue("challenge", out var window)
        ? window.Values.Values.OrderBy(r => r.Key, StringComparer.Ordinal).ToArray() : [];

    internal void RestoreChallenge(IReadOnlyList<ModValueRecord> records, bool apply)
    {
        var values = Restore(records, "challenge");
        if (apply)
            foreach (var pair in values) Values("challenge").Add(pair.Key, pair.Value);
    }

    private Dictionary<string, ModValueRecord> Restore(IReadOnlyList<ModValueRecord>? records, string domain, Party? roster = null)
    {
        var result = new Dictionary<string, ModValueRecord>(StringComparer.Ordinal);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in records ?? [])
        {
            if (r is null || string.IsNullOrWhiteSpace(r.Key) || !keys.Add(r.Key) ||
                (domain == "slot" ? r.Scope is not ("round" or "save") : r.Scope != domain))
                throw new InvalidDataException($"状态记录无效或重复：{domain}/{r?.Key}。");
            if (r.Type == PulseType)
            {
                CheckPulse(r, domain);
                result.Add(r.Key, r);
                continue;
            }
            if (r.Type == MemoryType || _session.Capabilities.Memories.ContainsKey(r.Key))
            {
                ValidateMemoryRecord(r, domain, roster);
                result.Add(r.Key, r);
                continue;
            }
            if (!_definitions.TryGetValue(r.Key, out var d))
            {
                if (domain is "slot" or "challenge") throw new InvalidDataException($"存档缺少对应状态声明：{r.Key}。");
                // Settings and profile may also contain data of currently inactive addons.
                result.Add(r.Key, r);
                continue;
            }
            if (d.Scope != r.Scope || d.Type != r.Type || d.Version != r.Version)
            {
                if (domain != "challenge" && d.Restore == "reset" && r.Version > 0 && r.Version < d.Version) continue;
                throw new InvalidDataException($"状态 {r.Key} 声明不符：{r.Scope}/{r.Type}/v{r.Version} → {d.Scope}/{d.Type}/v{d.Version}。");
            }
            d.Check(r.Value, r.Key);
            result.Add(r.Key, r);
        }
        return result;
    }

    // Capture this particular battle; a later session or battle cannot revive the lease.
    public IBattleRuleWindows? BattleWindows => !_windows.TryGetValue("battle", out var battle) ? null
        : _session.Capabilities.UsesBattleEvents ? new EventLease(this, battle) : new BattleLease(this, battle);

    private class BattleLease(ModStateService service, Window battle) : IBattleRuleWindows
    {
        protected ModStateService? Current => service._windows.GetValueOrDefault("battle") == battle &&
            !service._session.Execution.IsTerminal ? service : null;
        public IDisposable? EnterAction() => Current?.Enter("action");
        public IDisposable? EnterHit() => ((IBattleRuleWindows?)Current)?.EnterHit();
    }

    private sealed class EventLease(ModStateService owner, Window battle) : BattleLease(owner, battle), IBattleEventWindows, IForecastWindows
    {
        public bool IsCurrent => Current != null;
        public IBattleEventWindows? ForkForForecast() => Current is { } active
            ? new ModStateService(active).BattleWindows as IBattleEventWindows : null;

        public bool TryRead(string key, bool requireWriter, out ExpressionValue value)
        {
            value = default;
            if (Current is not { } service || !service._definitions.TryGetValue(key, out var d) ||
                d.Scope is not ("battle" or "action" or "hit") || !service._windows.ContainsKey(d.Scope) ||
                requireWriter && d.Writer != "rule") return false;
            value = service.Read(key);
            return true;
        }

        public bool CanWrite(string key, ExpressionValue value)
        {
            if (!TryRead(key, true, out _) || Current is not { } service || service._session.Execution.IsTerminal)
                return false;
            try { ValidateValue(service.Definition(key), key, value); }
            catch (Exception ex) when (ex is ExpressionEvaluationException or InvalidDataException or ArgumentException)
            {
                return false;
            }
            return true;
        }

        public void Write(string key, ExpressionValue value)
        {
            if (!TryRead(key, true, out _)) throw new InvalidOperationException($"战斗状态 {key} 已失效或不可写。");
            Current!.SetRule(key, value);
        }
    }

    IDisposable? IBattleRuleWindows.EnterAction() => Enter("action");

    IDisposable? IBattleRuleWindows.EnterHit() =>
        _windows.ContainsKey("action") || _session.Capabilities.UsesBattleEvents && _windows.ContainsKey("battle")
            ? Enter("hit") : null;

    public IDisposable? Enter(string scope)
    {
        var index = Array.IndexOf(ModStateDeclaration.Windows, scope);
        if (index < 0) throw new ArgumentException("未知临时域。", nameof(scope));
        if (!_session.Capabilities.UsesBattleEvents &&
            !_definitions.Values.Any(d => ModStateDeclaration.Windows.Contains(d.Scope))) return null;
        if (_session.Execution.IsTerminal ||
            scope != "hit" && _windows.Keys.Any(k => Array.IndexOf(ModStateDeclaration.Windows, k) >= index) ||
            index >= 2 && !_windows.ContainsKey("battle") ||
            scope == "hit" && !_session.Capabilities.UsesBattleEvents && !_windows.ContainsKey("action"))
            throw new InvalidOperationException($"无法进入 {scope}。");
        return _windows[scope] = new Window(this, scope, _windows.GetValueOrDefault(scope));
    }

    private sealed class Window(ModStateService owner, string scope, Window? parent) : IDisposable
    {
        internal Dictionary<string, ModValueRecord> Values { get; } = new();
        public void Dispose()
        {
            if (owner._windows.GetValueOrDefault(scope) != this) return;
            foreach (var key in ModStateDeclaration.Windows.SkipWhile(k => k != scope)) owner._windows.Remove(key);
            if (parent is not null) owner._windows[scope] = parent;
        }
    }

    internal void CloseWindows() => _windows.Clear();

    internal object? WindowIdentity(string scope) => _windows.GetValueOrDefault(scope);

    private Dictionary<string, ModValueRecord> Values(string scope) => scope switch
    {
        "profile" => _profile,
        "preference" => _preferences,
        "round" or "save" => _slot,
        "session" => _sessionValues,
        _ => _windows.TryGetValue(scope, out var w) ? w.Values :
            throw new InvalidOperationException($"不在 {scope} 期间。"),
    };

    private ModStateDeclaration Definition(string key) => _definitions.TryGetValue(key, out var d)
        ? d : throw new InvalidOperationException($"未声明状态 {key}。");

    public ExpressionValue Read(string key)
    {
        var d = Definition(key);
        var v = Values(d.Scope).GetValueOrDefault(key)?.Value ?? d.Initial;
        return d.Type switch
        {
            "text" => ExpressionValue.FromString(v.GetString()!),
            "bool" => ExpressionValue.FromBoolean(v.GetBoolean()),
            _ => ExpressionValue.FromNumber(v.GetDouble()),
        };
    }

    // A default is readable without being a write. Only the live battle's records count.
    internal int? WrittenBattleInt(string key)
    {
        if (Definition(key) is not { Scope: "battle", Type: "int", Writer: "rule" })
            throw new InvalidOperationException($"状态 {key} 不是可写的战斗整数字段。");
        return Values("battle").TryGetValue(key, out var record) ? record.Value.GetInt32() : null;
    }

    private static JsonElement ValidateValue(ModStateDeclaration d, string key, ExpressionValue value)
    {
        var scalar = d.Type switch
        {
            "text" => JsonSerializer.SerializeToElement(value.AsString(key)),
            "bool" => JsonSerializer.SerializeToElement(value.AsBoolean(key)),
            "int" => JsonSerializer.SerializeToElement(value.AsInt32(key)),
            _ => JsonSerializer.SerializeToElement(value.AsNumber(key)),
        };
        d.Check(scalar, key);
        return scalar;
    }

    public void SetRule(string key, ExpressionValue value) => Set(key, value, "rule");

    internal void Set(string key, ExpressionValue value, string writer)
    {
        var d = Definition(key);
        if ((writer == "title" ? !_session.Execution.AllowsTitle : _session.Execution.IsTerminal) || writer != d.Writer)
            throw new InvalidOperationException($"{writer} 无权写入 {key}。");
        var values = Values(d.Scope);
        var scalar = ValidateValue(d, key, value);
        // Preserve the first explicit battle write even if it equals the declared initial value.
        if ((d.Scope != "battle" || values.ContainsKey(key)) && Read(key) == value) return;
        var record = new ModValueRecord(key, d.Scope, d.Version, d.Type, scalar);
        if (d.Scope == "preference")
        {
            var save = _savePreferences ?? throw new InvalidOperationException("未绑定偏好存储。");
            save(values.Values.Where(r => r.Key != key).Append(record).OrderBy(r => r.Key, StringComparer.Ordinal).ToArray());
        }
        values[key] = record;
        if (d.Scope == "profile")
        {
            _session.Profile.SetModValues(values.Values.OrderBy(r => r.Key, StringComparer.Ordinal).ToArray());
            _session.Events.Publish(new ProfileChangedEvent());
        }
    }
}

internal sealed class ModStateCommands(GameSession session)
{
    [ExpressionFunction("state_get")]
    public ExpressionValue Get(string key) => session.ModState.Read(key);

    [StoryCommand("state_number")]
    public void SetNumber(string key, double value) => session.ModState.Set(key, ExpressionValue.FromNumber(value), "story");

    [StoryCommand("state_bool")]
    public void SetBoolean(string key, bool value) => session.ModState.Set(key, ExpressionValue.FromBoolean(value), "story");

    [StoryCommand("state_text")]
    public void SetText(string key, string value) => session.ModState.Set(key, ExpressionValue.FromString(value), "story");
}
