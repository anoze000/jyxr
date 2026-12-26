using Game.Core.Abstractions;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

public sealed record BattleExchangeReceipt(long Action, string Rule, string Source, string Target,
    int Requested, int Actual, string? Equipment, string? Stored, string Result);

public sealed partial class BattleState
{
    private GameState? _economy;
    private Func<bool>? _ownsEconomy;
    private List<BattleExchangeReceipt>? _exchanges;
    private HashSet<(string, string, string)>? _exchangeAttempts;
    private long _exchangeAction = -1;
    public IReadOnlyList<BattleExchangeReceipt> ExchangeReceipts => _exchanges?.AsReadOnly() ?? (IReadOnlyList<BattleExchangeReceipt>)[];
    internal int? QuotedSilver => !CommandsClosed && _ownsEconomy?.Invoke() == true ? _economy!.Currency.Silver : null;

    public void BindEconomy(GameState owner, Func<bool> current)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(current);
        if (_economy != null || IsForecast || CommandsClosed || HasStarted)
            throw new InvalidOperationException("战场只在开始前绑定一次本会话。");
        _economy = owner;
        _ownsEconomy = current;
    }

    internal void ResolveExchanges(BattleUnit source, BattleUnit target, SkillInstance skill, IRandomService random)
    {
        if (RuleSettings.Instance?.Entry.Parameters.Exchange is not { } rows || CommandsClosed ||
            !source.IsAlive || !AreEnemies(source, target) || CurrentAction?.ActingUnitId != source.Id) return;
        if (IsForecast) throw new ForecastBoundary("external");
        if (_ownsEconomy?.Invoke() != true) return;
        if (_exchangeAction != ActionSerial)
        {
            _exchangeAttempts = [];
            _exchangeAction = ActionSerial;
        }
        foreach (var row in rows)
        {
            if (!MatchesCombatant(source, row.Actor) || !MatchesCombatant(target, row.Target) ||
                row.Exclude != null && MatchesCombatant(target, row.Exclude) ||
                row.Skill != null && skill.Id != row.Skill ||
                row.Talent != null && !source.Character.HasTalent(row.Talent)) continue;
            // An eligible rule owns its group even on a miss or an empty slot.
            string key = row.Group == null ? "rule:" + row.Id : "group:" + row.Group;
            if (!_exchangeAttempts!.Add((source.Id, target.Id, key))) continue;
            if (row.Chance <= 0 || row.Chance < 1 && random.NextDouble() >= row.Chance)
            {
                Record("miss");
                continue;
            }
            if (row.Silver is int amount)
            {
                if (row.Until is int end && end > amount) amount = random.NextInt(amount, end + 1);
                var wallet = _economy!.Currency;
                int actual = Math.Clamp(amount, -wallet.Silver, int.MaxValue - wallet.Silver);
                wallet.ChangeSilver(actual);
                Record("silver", amount, actual);
                continue;
            }
            var slot = Enum.Parse<EquipmentSlotType>(row.Slot!, true);
            if (InTemporaryForm(target))
            {
                Record("temporary");
                continue;
            }
            var owner = target.Character;
            if (owner.GetEquipment(slot) is not { } worn)
            {
                Record("empty");
                continue;
            }
            bool persistent = _economy!.Party.GetAllCharacters().Any(c => ReferenceEquals(owner, c));
            EquipmentInstance? saved = null;
            if (row.ToBag)
            {
                // Temporary NPC numbering is local to the field. Preflight without reserving a permanent ID.
                var factory = _economy.EquipmentInstanceFactory;
                try
                {
                    var candidate = persistent ? worn : EquipmentInstanceFactory.Restore(factory.NextNumber).Copy(worn);
                    _economy.Inventory.EnsureCanReceiveEquipment([candidate]);
                }
                catch (Exception e) when (e is OverflowException or InvalidOperationException)
                {
                    Record("full", equipment: worn.Id);
                    continue;
                }
                saved = persistent ? worn : factory.Copy(worn);
                saved.PracticeExperience = worn.PracticeExperience;
                _economy.Inventory.AddEquipmentInstance(saved);
            }
            owner.RemoveEquipment(slot);
            owner.RebuildSnapshot();
            owner.ClampBattleResources();
            target.ClampResourcesToLimits();
            Record(saved == null ? "removed" : "bag", equipment: worn.Id, stored:
                saved?.HasInstanceLevelDifferences == true ? saved.Id : saved?.Definition.Id);

            void Record(string result, int requested = 0, int actual = 0, string? equipment = null, string? stored = null) =>
                (_exchanges ??= []).Add(new(ActionSerial, row.Id, source.Id, target.Id,
                    requested, actual, equipment, stored, result));
        }
    }
}
