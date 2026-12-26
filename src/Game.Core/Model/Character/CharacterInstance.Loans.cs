using Game.Core.Model.Skills;

namespace Game.Core.Model.Character;

public sealed partial class CharacterInstance
{
    private Dictionary<(string Actor, string Skill), ExternalSkillInstance>? _loans;
    internal IEnumerable<ExternalSkillInstance> CachedLoans =>
        _loans?.Values.AsEnumerable() ?? Enumerable.Empty<ExternalSkillInstance>();

    internal void RevokeLoan(string actor, string? skill)
    {
        foreach (var loan in CachedLoans)
            if (loan.LenderSkill!.Owner.Id == actor && (skill == null || loan.Id == skill))
                loan.Revoked = true;
    }

    internal bool IsCurrentLoan(ExternalSkillInstance loan) =>
        !loan.Revoked && loan.LenderSkill is { IsActive:true } source &&
        ReferenceEquals(_loans?.GetValueOrDefault((source.Owner.Id,source.Id)),loan) &&
        RuleParty is { } party && party.IsLinked(this,source.Owner) &&
        party.SkillAllowed(source.Owner.Id,source.Id) && source.Owner.ExternalSkills.Contains(source);

    internal IEnumerable<ExternalSkillInstance> BorrowedSkills()
    {
        if (RuleParty is not { } party) yield break;
        foreach (var lender in party.ActiveCompanions(this))
        foreach (var source in lender.ExternalSkills)
        {
            if (!source.IsActive || !party.SkillAllowed(lender.Id,source.Id)) continue;
            _loans ??= [];
            var key = (lender.Id, source.Id);
            if (!_loans.TryGetValue(key,out var loan) || loan.Revoked || !ReferenceEquals(loan.LenderSkill,source))
            {
                // Stale references must stay dead. Keep cooldowns on a new view of the same slot.
                var next = new ExternalSkillInstance(source.Definition,this,true) { LenderSkill = source };
                if (loan != null)
                {
                    next.CurrentCooldown = loan.CurrentCooldown;
                    var prior = loan.GetFormSkills().ToDictionary(x => x.Id);
                    foreach (var form in next.GetFormSkills())
                        form.CurrentCooldown = prior.GetValueOrDefault(form.Id)?.CurrentCooldown ?? 0;
                }
                _loans[key] = loan = next;
            }
            yield return loan;
        }
    }
}
