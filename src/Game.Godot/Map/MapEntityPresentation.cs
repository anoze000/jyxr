using Game.Application;
using Game.Application.Formatters;
using Game.Core.Definitions;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.Map;

internal static class MapEntityPresentation
{
	private const string OverflowResourceTag = "map-marker-overflow";

	public static string ResolveLocationName(MapLocationDefinition location) =>
		InfoPanelFormatter.LocationName(Game.State, Game.ContentRepository, Game.Display, location, location.Id);

	public static MapEntityAvatarPresentation ResolveAvatar(
		Texture2D? defaultTexture,
		MapLocationDefinition location,
		MapEventDefinition? mapEvent)
	{
		if (mapEvent is null)
		{
			if (location.NoEventImage is null)
			{
				return new MapEntityAvatarPresentation(defaultTexture, false);
			}

			var texture = AssetResolver.LoadTexture(location.NoEventImage);
			return texture is null
				? new MapEntityAvatarPresentation(defaultTexture, false)
				: new MapEntityAvatarPresentation(texture, HasOverflowTag(location.NoEventImage));
		}

		var image = mapEvent.Image ?? location.Picture;
		if (image is not null)
		{
			var texture = AssetResolver.LoadTexture(image);
			return texture is null
				? new MapEntityAvatarPresentation(defaultTexture, false)
				: new MapEntityAvatarPresentation(texture, HasOverflowTag(image));
		}

		var portraitReference = AssetResolver.ResolveCharacterPortraitReferenceByCharacterId(location.Id);
		return new MapEntityAvatarPresentation(
			AssetResolver.LoadTexture(portraitReference) ?? defaultTexture,
			false);
	}

	private static bool HasOverflowTag(string resourceId)
	{
		var normalizedResourceId = resourceId.Trim();
		return !normalizedResourceId.Contains('/') &&
			Game.ContentRepository.TryGetResource(normalizedResourceId, out var resource) &&
			resource.Tags.Contains(OverflowResourceTag, StringComparer.Ordinal);
	}

	public static string BuildTooltipText(
		MapObjectState location)
	{
		var text = Description(location);
		if (!Game.Session.Reminders.Enabled ||
			Game.Session.Reminders.ForLocation(location, Game.TextLanguage) is not { } notice) return text;
		string message = notice.Text.Replace("[", "[lb]", StringComparison.Ordinal);
		return text + "\n[color=" + (notice.Late ? "#ffb09b" : "#ffe1a3") + "]" + message + "[/color]";
	}

	private static string Description(MapObjectState location)
	{
		if (Game.ContentRepository.Panels.Has(InfoPage.Map))
		{
			if (!location.IsCurrent(Game.State)) return string.Empty;
			var font = UI.LocaleFonts.Live.DefaultFont;
			var formatter = new RuleTextFormatter(Game.ContentRepository.Texts, Game.TextLanguage,
				c => UI.ReadingTypography.Supports(font, c));
			var rows = new InfoPanelFormatter(Game.State, Game.ContentRepository, formatter).Map(
				location, location.Location.Id,
				Game.MapService.PreviewInteractionConsumedTimeSlots(location));
			return string.Join("\n", rows.Select(r => r.Text.Replace("[", "[lb]", StringComparison.Ordinal)));
		}
		var description = Game.Display.Description(location.Location, location.Event);
		var consumedTimeSlots = Game.MapService.PreviewInteractionConsumedTimeSlots(location);
		if (consumedTimeSlots <= 0)
		{
			return description;
		}

		var costLine = $"[color=red]{Game.Display.Ui("hud.travel", InfoPanelFormatter.FormatTravel(consumedTimeSlots, Game.Display))}[/color]";
		return string.IsNullOrWhiteSpace(description)
			? costLine
			: $"{description}\n{costLine}";
	}
}

internal readonly record struct MapEntityAvatarPresentation(Texture2D? Texture, bool UseOverflow);
