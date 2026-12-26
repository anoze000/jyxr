using System.Security.Cryptography;

namespace Game.Application.Mods;

// A Godot mount mutates the process, even if a later content check fails.
public sealed class ResourcePackMount
{
    private sealed record Pack(string ModId, string Path, string Digest);
    private Pack[]? _mounted;
    private bool _incomplete;

    public void Ensure(IEnumerable<(string ModId, string Path)> files, Func<string, bool> mount)
    {
        if (_incomplete)
            throw ModDiagnostic.Attach(new InvalidOperationException("上次资源包挂载未完成，请重启客户端再试。"), "restart");

        // Read all files before the first irreversible mount. Equal names and lengths
        // do not mean that Godot's already imported resources are still valid.
        var candidates = files.Select(file => (file.ModId, Path: Path.GetFullPath(file.Path))).ToArray();
        if (_mounted != null && !_mounted.Select(p => (p.ModId, p.Path)).SequenceEqual(candidates))
            throw ModDiagnostic.Attach(new InvalidOperationException("资源包来源、顺序或路径已改变，请重启客户端载入。"), "restart");

        var packs = candidates.Select(file =>
        {
            var path = file.Path;
            using var stream = File.OpenRead(path);
            return new Pack(file.ModId, path, Convert.ToHexString(SHA256.HashData(stream)));
        }).ToArray();
        if (_mounted != null)
        {
            if (!_mounted.SequenceEqual(packs))
                throw ModDiagnostic.Attach(new InvalidOperationException("资源包内容已改变，请重启客户端载入。"), "restart");
            return;
        }
        if (packs.Length == 0) return;
        _incomplete = true;
        foreach (var pack in packs)
        {
            if (!mount(pack.Path))
                throw ModDiagnostic.Attach(new InvalidOperationException($"资源包挂载失败：{pack.ModId} / {pack.Path}。请修复后重启客户端。"), "restart");
        }
        _mounted = packs;
        _incomplete = false;
    }

    // Even an empty set is final once a running session depends on its namespace.
    public void Seal() => _mounted ??= [];
}
