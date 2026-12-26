using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Game.Application;
using Game.Application.Mods;
using Game.Core.Model;
using Game.Core.Persistence;
using Game.Core.Serialization;

namespace Game.Godot.Persistence;

public enum LocalSaveReadFailureReason
{
	None = 0,
	MissingFile,
	InvalidFormat,
	EnvelopeVersionMismatch,
	SaveVersionMismatch,
	PrimaryGameMismatch,
}

public enum LocalSaveKind
{
	Auto,
	Quick,
	Manual,
}

public sealed record LocalSaveId
{
	private LocalSaveId(LocalSaveKind kind, int slotIndex)
	{
		Kind = kind;
		SlotIndex = slotIndex;
	}

	public static LocalSaveId Auto { get; } = new(LocalSaveKind.Auto, 0);
	public static LocalSaveId Quick { get; } = new(LocalSaveKind.Quick, 0);

	public LocalSaveKind Kind { get; }
	public int SlotIndex { get; }
	public string Title => Kind switch
	{
		LocalSaveKind.Auto => Game.Ui["code.localsavestore_0001"],
		LocalSaveKind.Quick => Game.Ui["code.localsavestore_0002"],
		LocalSaveKind.Manual => Game.Ui["code.localsavestore_0003", SlotIndex],
		_ => throw new ArgumentOutOfRangeException(nameof(Kind), Kind, "Unsupported save kind."),
	};

	public static LocalSaveId Manual(int slotIndex)
	{
		LocalSaveStore.ValidateSlotIndex(slotIndex);
		return new LocalSaveId(LocalSaveKind.Manual, slotIndex);
	}
}

public sealed class LocalSaveStore
{
	public static int SlotCount => Game.IsInitialized
		? Game.ActiveModLoadout.StoragePaths.ManualSlots : SavePolicy.DefaultSlots;
	private readonly ModStoragePaths? _storagePaths;

	public LocalSaveStore(ModStoragePaths? storagePaths = null)
	{
		_storagePaths = storagePaths;
	}

	public string SaveCurrentSession(LocalSaveId saveId) => SaveCurrentSession(saveId, null);

	public string SaveCurrentSession(LocalSaveId saveId, string? note)
	{
		if (!CanWriteCurrentSession(saveId))
		{
			throw new InvalidOperationException("无悔周目只允许自动存档。");
		}

		var manualNote = saveId.Kind == LocalSaveKind.Manual ? SaveMetadata.NormalizeNote(note) : null;
		var absolutePath = SaveSnapshot(saveId, Game.SaveGameService.CreateSave(), manualNote);
		if (saveId.Kind is LocalSaveKind.Quick or LocalSaveKind.Manual)
		{
			Game.ProfileService.AddSaves();
		}

		return absolutePath;
	}

	private static bool CanWriteCurrentSession(LocalSaveId saveId) =>
		!Game.State.Adventure.NoRegret || saveId.Kind == LocalSaveKind.Auto;

	public string SaveAutoSave(AutoSaveRequestedEvent request)
	{
		if (!Game.Session.Execution.IsCurrentCheckpoint(request))
		{
			throw new InvalidOperationException("自动存档检查点已失效。");
		}
		return SaveSnapshot(LocalSaveId.Auto, request.Save);
	}

	public void BindPayments(GameSession session, ModLoadout loadout)
	{
		session.Payments.BindPersistence((save,profile) =>
		{
			var metadata = SaveMetadata.FromSave(save);
			metadata.Validate();
			if (string.IsNullOrWhiteSpace(save.Location.CurrentMapId))
				throw new InvalidOperationException("需要可恢复的地图检查点才能完成联合结算。");
			var envelope = new LocalSaveEnvelope(LocalSaveEnvelope.CurrentVersion, save, DateTimeOffset.UtcNow,
				loadout.CreateVersionReferences(), metadata);
			PaymentJournal.Write(loadout.StoragePaths, JsonSerializer.Serialize(envelope,GameJson.Default), profile);
		});
	}

	private string SaveSnapshot(LocalSaveId saveId, SaveGame save, string? note = null)
	{
		PaymentJournal.Recover(StoragePaths);
		var metadata = SaveMetadata.FromSave(save) with { Note = note };
		metadata.Validate();
		var envelope = new LocalSaveEnvelope(
			LocalSaveEnvelope.CurrentVersion,
			save,
			DateTimeOffset.UtcNow,
			Game.ActiveModLoadout.CreateVersionReferences(),
			metadata);

		var absolutePath = ResolveSavePath(saveId);
		var directoryPath = Path.GetDirectoryName(absolutePath);
		if (string.IsNullOrWhiteSpace(directoryPath))
		{
			throw new InvalidOperationException($"Invalid save path: {absolutePath}");
		}

		Directory.CreateDirectory(directoryPath);
		var json = JsonSerializer.Serialize(envelope, GameJson.Default);
		AtomicTextFile.Write(absolutePath, json, saveId.Kind == LocalSaveKind.Auto ? absolutePath + ".bak" : null);
		Game.Logger.Info($"Saved {GetLogName(saveId)} to '{absolutePath}'.");
		return absolutePath;
	}

	public bool TryLoad(LocalSaveId saveId, out LocalSaveEnvelope? envelope, out LocalSaveReadFailureReason failureReason)
	{
		PaymentJournal.Recover(StoragePaths);
		var absolutePath = ResolveSavePath(saveId);
		if (!TryReadEnvelope(absolutePath, out envelope, out failureReason))
		{
			return false;
		}

		Game.Logger.Info($"Loaded {GetLogName(saveId)} from '{absolutePath}'.");
		return true;
	}

	public bool Delete(LocalSaveId saveId)
	{
		PaymentJournal.Recover(StoragePaths);
		var absolutePath = ResolveSavePath(saveId);
		if (!File.Exists(absolutePath))
		{
			return false;
		}

		File.Delete(absolutePath);
		if (saveId.Kind == LocalSaveKind.Auto) File.Delete(absolutePath + ".bak");
		Game.Logger.Info($"Deleted {GetLogName(saveId)} at '{absolutePath}'.");
		return true;
	}

	// A prompt describes one revision of one local slot. In particular an
	// automatic save may have replaced that slot while the prompt was open.
	internal (long Bytes, long Written)? Revision(LocalSaveId saveId)
	{
		var file = new FileInfo(ResolveSavePath(saveId));
		return file.Exists ? (file.Length, file.LastWriteTimeUtc.Ticks) : null;
	}

	public bool Exists(LocalSaveId saveId)
	{
		return File.Exists(ResolveSavePath(saveId));
	}

	public LocalSaveSummary GetSummary(LocalSaveId saveId)
	{
		var path = ResolveSavePath(saveId);
		if (!File.Exists(path)) return new LocalSaveSummary(saveId);
		try
		{
			// Skip the SaveGame subtree. Old envelopes have no metadata and need a full read.
			using var stream = File.OpenRead(path);
			var header = JsonSerializer.Deserialize<SaveHeader>(stream, GameJson.Default)
				?? throw new InvalidDataException("存档为空。");
			if (header.Version is < 1 or > LocalSaveEnvelope.CurrentVersion)
				return Invalid(LocalSaveReadFailureReason.EnvelopeVersionMismatch);
			if (ForeignPrimary(header.Mods))
				return Invalid(LocalSaveReadFailureReason.PrimaryGameMismatch);

			var metadata = header.Metadata;
			if (metadata is null)
			{
				stream.Position = 0;
				var envelope = JsonSerializer.Deserialize<LocalSaveEnvelope>(stream, GameJson.Default)
					?? throw new InvalidDataException("缺少存档正文。");
				metadata = SaveMetadata.FromSave(envelope.SaveGame);
			}
			if (metadata.SaveVersion is < SaveGame.MinSupportedVersion or > SaveGame.CurrentVersion)
				return Invalid(LocalSaveReadFailureReason.SaveVersionMismatch);

			metadata.Validate();
			var comparison = Game.ActiveModLoadout.Compare(header.Mods);
			return new LocalSaveSummary(
				saveId, true, metadata.LeaderName, metadata.LeaderPortrait, metadata.PartyMemberCount,
				metadata.Round, metadata.Difficulty, metadata.Clock, metadata.CurrentMapId,
				header.SavedAtUtc, metadata.NoRegret, metadata.PlayTimeSeconds,
				comparison.WarningImpact, comparison.Differences,
				Note: saveId.Kind == LocalSaveKind.Manual ? metadata.Note : null);
		}
		catch (Exception exception)
		{
			Game.Logger.Warning($"Save metadata read failed: {path}. {exception.Message}");
			return Invalid(LocalSaveReadFailureReason.InvalidFormat);
		}

		LocalSaveSummary Invalid(LocalSaveReadFailureReason reason) =>
			new(saveId, HasSave: true, FailureReason: reason);
	}

	private sealed record SaveHeader(
		int Version, DateTimeOffset SavedAtUtc, IReadOnlyList<ModVersionReference>? Mods, SaveMetadata? Metadata);

	internal static void ValidateSlotIndex(int slotIndex)
	{
		SavePolicy.CheckSlot(slotIndex, SlotCount);
	}

	internal void WriteUpgrade(LocalSaveId source, LocalSaveId target, LocalSaveEnvelope expected)
	{
		if (source == target || target.Kind != LocalSaveKind.Manual || Game.State.Adventure.NoRegret ||
			StoragePaths != Game.ActiveModLoadout.StoragePaths)
			throw new InvalidOperationException("本次不能另存升级副本。");
		using var stream = new FileStream(ResolveSavePath(source),FileMode.Open,FileAccess.Read,FileShare.Read);
		using var reader = new StreamReader(stream);
		var raw = reader.ReadToEnd();
		SavePolicy.CheckPayload(raw);
		var actual = JsonSerializer.Deserialize<LocalSaveEnvelope>(raw,GameJson.Default);
		if (actual == null || JsonSerializer.Serialize(actual,GameJson.Default) != JsonSerializer.Serialize(expected,GameJson.Default))
			throw new InvalidDataException("待升级的存档已变化。");
		var loadout = Game.ActiveModLoadout;
		var copy = SavePolicy.Prepare(Game.Session,loadout,actual.Mods,actual.SaveGame);
		var metadata = SaveMetadata.FromSave(copy.Save) with { Note = actual.Metadata?.Note };
		metadata.Validate();
		var envelope = new LocalSaveEnvelope(LocalSaveEnvelope.CurrentVersion,copy.Save,DateTimeOffset.UtcNow,
			loadout.CreateVersionReferences(),metadata);
		AtomicTextFile.Create(ResolveSavePath(target),JsonSerializer.Serialize(envelope,GameJson.Default));
		Game.Logger.Info($"Save upgrade {GetLogName(source)} → {GetLogName(target)}: {string.Join("; ", copy.Changes)}");
	}

	private string ResolveSavePath(LocalSaveId saveId) => saveId.Kind switch
	{
		LocalSaveKind.Auto => StoragePaths.AutoSavePath,
		LocalSaveKind.Quick => StoragePaths.QuickSavePath,
		LocalSaveKind.Manual => StoragePaths.GetSaveSlotPath(saveId.SlotIndex),
		_ => throw new ArgumentOutOfRangeException(nameof(saveId), saveId, "Unsupported save kind."),
	};

	private static string GetLogName(LocalSaveId saveId) => saveId.Kind switch
	{
		LocalSaveKind.Auto => "autosave",
		LocalSaveKind.Quick => "quicksave",
		LocalSaveKind.Manual => $"slot {saveId.SlotIndex}",
		_ => throw new ArgumentOutOfRangeException(nameof(saveId), saveId, "Unsupported save kind."),
	};

	private ModStoragePaths StoragePaths => _storagePaths ?? Game.ActiveModLoadout.StoragePaths;

	// The primary always comes first. Legacy saves without a manifest keep their compatibility warning.
	private static bool ForeignPrimary(IReadOnlyList<ModVersionReference>? mods) =>
		mods is [var primary, ..] && primary.Id != Game.ActiveModLoadout.PrimaryMod.ModId;

	private static bool TryReadEnvelope(string savePath, out LocalSaveEnvelope? envelope, out LocalSaveReadFailureReason failureReason)
	{
		var absolutePath = savePath;
		if (!File.Exists(absolutePath))
		{
			return Fail(out envelope, out failureReason, LocalSaveReadFailureReason.MissingFile);
		}

		try
		{
			using var stream = File.OpenRead(absolutePath);
			var rawEnvelope = JsonSerializer.Deserialize<LocalSaveEnvelope>(stream, GameJson.Default);
			if (rawEnvelope is null)
			{
				Game.Logger.Warning($"Save file could not be deserialized: {absolutePath}");
				return Fail(out envelope, out failureReason, LocalSaveReadFailureReason.InvalidFormat);
			}

			if (rawEnvelope.Version is < 1 or > LocalSaveEnvelope.CurrentVersion)
			{
				Game.Logger.Warning(
					$"Save file envelope version mismatch: {rawEnvelope.Version}, supported 1..{LocalSaveEnvelope.CurrentVersion}. Path: {absolutePath}");
				return Fail(out envelope, out failureReason, LocalSaveReadFailureReason.EnvelopeVersionMismatch);
			}

			if (ForeignPrimary(rawEnvelope.Mods))
				return Fail(out envelope, out failureReason, LocalSaveReadFailureReason.PrimaryGameMismatch);

			if (rawEnvelope.SaveGame.Version is < SaveGame.MinSupportedVersion or > SaveGame.CurrentVersion)
			{
				Game.Logger.Warning(
					$"Save file save version mismatch: {rawEnvelope.SaveGame.Version}, supported {SaveGame.MinSupportedVersion}..{SaveGame.CurrentVersion}. Path: {absolutePath}");
				return Fail(out envelope, out failureReason, LocalSaveReadFailureReason.SaveVersionMismatch);
			}

			SaveMetadata.FromSave(rawEnvelope.SaveGame).Validate();
			var modComparison = AssessCompatibility(rawEnvelope);
			if (modComparison.HasWarning)
			{
				Game.Logger.Warning(
					$"Save file mod loadout differs from the active loadout with {modComparison.WarningImpact} impact: {absolutePath}");
			}

			envelope = rawEnvelope;
			failureReason = LocalSaveReadFailureReason.None;
			return true;
		}
		catch (Exception exception)
		{
			Game.Logger.Warning($"Save file read failed: {absolutePath}. {exception.Message}");
			return Fail(out envelope, out failureReason, LocalSaveReadFailureReason.InvalidFormat);
		}
	}

	public static ModLoadoutComparison AssessCompatibility(LocalSaveEnvelope envelope)
	{
		ArgumentNullException.ThrowIfNull(envelope);
		return Game.ActiveModLoadout.Compare(envelope.Mods);
	}

	private static bool Fail(
		out LocalSaveEnvelope? envelope,
		out LocalSaveReadFailureReason failureReason,
		LocalSaveReadFailureReason reason)
	{
		envelope = null;
		failureReason = reason;
		return false;
	}
}

public sealed record LocalSaveSummary(
	LocalSaveId SaveId,
	bool HasSave = false,
	string? LeaderName = null,
	string? LeaderPortrait = null,
	int PartyMemberCount = 0,
	int Round = 1,
	GameDifficulty Difficulty = GameDifficulty.Normal,
	ClockRecord? Clock = null,
	string? CurrentMapId = null,
	DateTimeOffset? SavedAtUtc = null,
	bool NoRegret = false,
	long PlayTimeSeconds = 0,
	SaveImpact ModWarningImpact = SaveImpact.None,
	IReadOnlyList<ModLoadoutDifference>? ModDifferences = null,
	LocalSaveReadFailureReason FailureReason = LocalSaveReadFailureReason.None,
	string? Note = null)
{
	public bool CanLoad => HasSave && FailureReason == LocalSaveReadFailureReason.None;

	public bool MatchesSearch(string? query, string? mapName = null)
	{
		if (string.IsNullOrWhiteSpace(query)) return true;
		if (!CanLoad) return false;
		var term = query.Trim();
		return Matches(Note) || Matches(LeaderName) || Matches(CurrentMapId) || Matches(mapName);

		bool Matches(string? text) => text?.Contains(term, StringComparison.InvariantCultureIgnoreCase) == true;
	}
}

public sealed record LocalSaveEnvelope(
	int Version,
	SaveGame SaveGame,
	DateTimeOffset SavedAtUtc,
	IReadOnlyList<ModVersionReference>? Mods = null,
	SaveMetadata? Metadata = null)
{
	public const int CurrentVersion = 3;
}

public sealed record SaveMetadata(
	int SaveVersion, string? LeaderName, string? LeaderPortrait, int PartyMemberCount,
	int Round, GameDifficulty Difficulty, ClockRecord Clock, string CurrentMapId,
	bool NoRegret, long PlayTimeSeconds,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Note = null)
{
	public const int MaxNoteLength = 32;

	public static string? NormalizeNote(string? note)
	{
		if (string.IsNullOrWhiteSpace(note)) return null;
		var text = note.Trim().ReplaceLineEndings(" ").Replace('\t', ' ');
		if (new StringInfo(text).LengthInTextElements > MaxNoteLength)
			throw new ArgumentException($"存档备注最多 {MaxNoteLength} 个字，请缩短后再保存。");
		return text;
	}

	public static SaveMetadata FromSave(SaveGame save)
	{
		var leader = save.Party.MemberIds is [var leaderId, ..]
			? save.Characters.FirstOrDefault(character => character.Id == leaderId)
			: null;
		if (leader is null) throw new InvalidDataException("存档缺少队长。");
		return new(save.Version, leader.Name, leader.Portrait, save.Party.MemberIds.Count,
			save.Adventure.Round, save.Adventure.Difficulty, save.Clock, save.Location.CurrentMapId,
			save.Adventure.NoRegret, save.PlayTimeSeconds);
	}

	public void Validate()
	{
		if (Round < 1 || PartyMemberCount < 1 || !Enum.IsDefined(Difficulty)
			|| PlayTimeSeconds < 0 || string.IsNullOrWhiteSpace(CurrentMapId))
			throw new InvalidDataException("存档概要不完整。");
		ClockState.Restore(Clock);
	}
}
