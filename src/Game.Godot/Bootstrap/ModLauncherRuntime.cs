using Game.Application;
using Game.Application.Mods;
using Godot;
using GodotFileAccess = global::Godot.FileAccess;

namespace Game.Godot;

internal sealed class ModLauncherRuntime(ProjectDataRoot dataRoot)
{
	private readonly ModRegistry _registry = new(dataRoot);
	private readonly ModArchiveImporter _importer = new(dataRoot);
	public LauncherSettingsStore Settings { get; } = new(dataRoot.LauncherSettingsPath);

	public (IReadOnlyList<ModContext> Mods, LauncherSettingsRecord Settings) Scan(
		Action<string> reportProblem, Action<string> rejectedFolder) =>
		(_registry.DiscoverMods(reportProblem, rejectedFolder), Settings.LoadOrEmpty());

	public IReadOnlyList<string> ImportArchive(string path)
	{
		// Android's system picker returns content:// URIs; System.IO cannot open them.
		using var source = GodotFileAccess.Open(path, GodotFileAccess.ModeFlags.Read)
			?? throw new IOException($"无法读取所选 ZIP：{GodotFileAccess.GetOpenError()}");
		Directory.CreateDirectory(dataRoot.LauncherDirectoryPath);
		var archivePath = Path.Combine(dataRoot.LauncherDirectoryPath, $"archive-{Guid.NewGuid():N}.zip");
		using var archive = new FileStream(archivePath, FileMode.CreateNew, System.IO.FileAccess.ReadWrite,
			FileShare.None, bufferSize: 81920, FileOptions.DeleteOnClose);
		while (true)
		{
			var buffer = source.GetBuffer(1024 * 1024);
			if (buffer.Length == 0) break;
			archive.Write(buffer);
		}
		if (source.GetError() is not (Error.Ok or Error.FileEof))
			throw new IOException("读取 ZIP 文件失败。");
		archive.Position = 0;
		return _importer.Import(archive);
	}

	public void Start(ModLoadout loadout, SceneTree tree, IDiagnosticLogger logger)
	{
		GameRuntimeBootstrap.Initialize(loadout, tree, enterMainMenu: true);
		try { Settings.Save(Settings.LoadForUpdate().WithLoadout(loadout)); }
		catch (Exception error) { logger.Warning($"已启动，未能记住本次 MOD 选择：{error.Message}"); }
	}
}
