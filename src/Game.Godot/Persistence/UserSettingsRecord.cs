namespace Game.Godot.Persistence;

using global::Game.Godot.Settings;
using global::Game.Presentation.Reading;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed record UserSettingsRecord(
	int Version,
	bool ShowBattleHp,
	bool AutoSave,
	bool AutoBattle,
	bool BattleSpeedUp,
	int BattleSpeedMultiplier,
	bool MusicEnabled,
	bool SfxEnabled,
	bool DialogueTypewriterEnabled,
	bool ShowBattleBoard,
	bool LargeMapMovementAnimationEnabled,
	ScreenAspectMode ScreenAspectMode,
	WindowDisplayMode WindowDisplayMode,
	float LargeMapZoom)
{
	[System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
	public IReadOnlyList<global::Game.Core.Persistence.ModValueRecord>? ModValues { get; init; }

	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	[JsonConverter(typeof(PreferencesConverter))]
	public ReadingPreferences? Reading { get; init; }

	// A bad optional block must not discard the player's other settings or MOD values.
	private sealed class PreferencesConverter : JsonConverter<ReadingPreferences>
	{
		public override ReadingPreferences Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
		{
			using var block = JsonDocument.ParseValue(ref reader);
			try { return block.RootElement.Deserialize<ReadingPreferences>(options)?.Normalize() ?? ReadingPreferences.Default; }
			catch (JsonException) { return ReadingPreferences.Default; }
		}

		public override void Write(Utf8JsonWriter writer, ReadingPreferences value, JsonSerializerOptions options) =>
			JsonSerializer.Serialize(writer, value, options);
	}

	public const int CurrentVersion = 9;

	public bool HideBattleHudDuringAutomatedTurns { get; init; } = true;

	public static UserSettingsRecord Default { get; } = new(
		CurrentVersion,
		ShowBattleHp: true,
		AutoSave: true,
		AutoBattle: false,
		BattleSpeedUp: false,
		BattleSpeedMultiplier: 2,
		MusicEnabled: true,
		SfxEnabled: true,
		DialogueTypewriterEnabled: true,
		ShowBattleBoard: true,
		LargeMapMovementAnimationEnabled: true,
		ScreenAspectMode: ScreenAspectMode.Unlimited,
		WindowDisplayMode: WindowDisplayMode.Windowed,
		LargeMapZoom: 0f);
}
