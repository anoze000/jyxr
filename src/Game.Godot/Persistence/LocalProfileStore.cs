using System.Text.Json;
using Game.Application;
using Game.Core.Model;
using Game.Core.Persistence;
using Game.Core.Serialization;

namespace Game.Godot.Persistence;

public sealed class LocalProfileStore
{
	private readonly string? _profilePath;
	private readonly IDiagnosticLogger? _logger;

	public LocalProfileStore(string? profilePath = null, IDiagnosticLogger? logger = null)
	{
		_profilePath = string.IsNullOrWhiteSpace(profilePath) ? null : Path.GetFullPath(profilePath.Trim());
		_logger = logger;
	}

	public string Save(string json)
	{
		var absolutePath = ResolveAbsolutePath();
		var directoryPath = Path.GetDirectoryName(absolutePath);
		if (string.IsNullOrWhiteSpace(directoryPath))
		{
			throw new InvalidOperationException($"Invalid profile path: {_profilePath}");
		}

		Directory.CreateDirectory(directoryPath);
		PaymentJournal.RecoverProfile(absolutePath);
		var previous = File.Exists(absolutePath) ? File.ReadAllText(absolutePath) : "";
		if (previous.Contains("\"Payments\"", StringComparison.Ordinal) || previous.Contains("\"Rewards\"", StringComparison.Ordinal))
			PaymentJournal.CheckPriorReceipts(absolutePath,
				JsonSerializer.Deserialize<GameProfileRecord>(json, GameJson.Default)
				?? throw new InvalidDataException("档案写入内容为空。"));
		AtomicTextFile.Write(absolutePath, json, absolutePath + ".bak");
		Logger.Info($"Saved global profile to '{absolutePath}'.");
		return absolutePath;
	}

	public bool TryLoad(out GameProfileRecord? profile)
	{
		var absolutePath = ResolveAbsolutePath();
		PaymentJournal.RecoverProfile(absolutePath);
		if (!File.Exists(absolutePath))
		{
			profile = null;
			return false;
		}

		try
		{
			var json = File.ReadAllText(absolutePath);
			var loadedProfile = JsonSerializer.Deserialize<GameProfileRecord>(json, GameJson.Default);
			if (loadedProfile is null)
			{
				Logger.Warning($"Global profile could not be deserialized: {absolutePath}");
				profile = null;
				return false;
			}

			if (loadedProfile.Version is < 1 or > GameProfileRecord.CurrentVersion)
			{
				Logger.Warning(
					$"Global profile version mismatch: {loadedProfile.Version}, supported 1..{GameProfileRecord.CurrentVersion}.");
				profile = null;
				return false;
			}

			Logger.Info($"Loaded global profile from '{absolutePath}'.");
			profile = loadedProfile;
			return true;
		}
		catch (Exception exception)
		{
			Logger.Warning($"Global profile read failed: {absolutePath}. {exception.Message}");
			profile = null;
			return false;
		}
	}

	public bool HasProfile() => File.Exists(ResolveAbsolutePath());

	public GameProfileRecord LoadOrEmpty()
	{
		if (TryLoad(out var profile) && profile is not null) return profile;
		if (!HasProfile()) return GameProfileRecord.Create(new GameProfile());

		var path = ResolveAbsolutePath();
		throw new InvalidDataException($"全局档案损坏、不可读或版本不兼容，已保留原文件。请检查 {path} 及其 .bak 备份。");
	}

	private string ResolveAbsolutePath() => _profilePath ?? Game.ActiveModLoadout.StoragePaths.ProfilePath;

	private IDiagnosticLogger Logger => _logger ?? Game.Logger;
}
