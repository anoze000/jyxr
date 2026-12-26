using Game.Application.Mods;
using Game.Godot.Persistence;

namespace Game.Godot.UI;

public static class SaveLoadWarningCoordinator
{
	public static async Task<bool> ConfirmAsync(
		LocalSaveEnvelope envelope,
		CancellationToken cancellationToken = default)
	{
		var comparison = LocalSaveStore.AssessCompatibility(envelope);
		if (!comparison.HasWarning)
		{
			return true;
		}

		var owner = Game.CaptureOwner();
		var differences = FormatDifferences(comparison.Differences);
		if (comparison.WarningImpact == SaveImpact.Gameplay)
		{
			return await UIRoot.Instance.ShowConfirmAsync(
				Game.Ui["save.rules", differences],
				ConfirmDialogTone.Warning,
				cancellationToken) && owner.IsCurrent;
		}

		var firstConfirmed = await UIRoot.Instance.ShowConfirmAsync(
			Game.Ui["save.risk", differences],
			ConfirmDialogTone.Danger,
			cancellationToken);
		if (!firstConfirmed || !owner.IsCurrent)
		{
			return false;
		}

		return await UIRoot.Instance.ShowConfirmAsync(
			Game.Ui["save.backup"],
			ConfirmDialogTone.Danger,
			cancellationToken) && owner.IsCurrent;
	}

	private static string FormatDifferences(IReadOnlyList<ModLoadoutDifference> differences) =>
		string.Join(
			"\n",
			differences
				.GroupBy(static difference => difference.Id, StringComparer.Ordinal)
				.Select(static group =>
					Game.Ui["save.diff", group.Key, string.Join(Game.Ui["list.separator"], group.Select(FormatDifference).Distinct(StringComparer.Ordinal))]));

	private static string FormatDifference(ModLoadoutDifference difference) => difference.Kind switch
	{
		ModLoadoutDifferenceKind.Added => Game.Ui["save.add", difference.CurrentVersion ?? ""],
		ModLoadoutDifferenceKind.Removed => Game.Ui["save.remove", difference.SavedVersion ?? ""],
		ModLoadoutDifferenceKind.VersionChanged => Game.Ui["save.change", difference.SavedVersion ?? "", difference.CurrentVersion ?? ""],
		ModLoadoutDifferenceKind.OrderChanged => Game.Ui["save.order"],
		ModLoadoutDifferenceKind.SaveImpactChanged => Game.Ui["save.impact"],
		_ => throw new ArgumentOutOfRangeException(nameof(difference), difference.Kind, "Unsupported MOD difference kind."),
	};
}
