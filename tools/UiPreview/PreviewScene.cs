using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Encodings.Web;
using Game.Application.Mods;
using Game.Content.Themes;
using Game.Godot;
using Game.Godot.Persistence;
using Game.Godot.Resources;
using Game.Godot.UI;
using Game.Godot.UI.ModLauncher;
using Game.Godot.UI.Story;
using Game.Tools;
using Godot;
using Runtime = Game.Godot.Game;

// Only staged into a disposable Godot project by render.py. No startup option
// in the shipped game and no user supplied Nodes, callbacks or game actions.
public partial class PreviewScene : Node
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    private static UIRoot Ui => UIRoot.Instance;
    private readonly Dictionary<ThemeScope, SimpleTheme> _good = [];
    private string _out = "";
    private ProjectDataRoot _root = null!;
    private static string Hash(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    public override async void _Ready()
    {
        try
        {
            await Frames(2);
            var args = OS.GetCmdlineUserArgs();
            _root = ProjectDataRootResolver.Resolve();
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_root.Path));
            string guard = Path.Join(Directory.GetParent(root)!.FullName, "preview-private", "token");
            if (!OS.HasFeature("editor") || args.Length < 3 || root != args[0] ||
                args[2].Length != 32 || File.ReadAllText(guard) != args[2])
                throw new InvalidOperationException("请使用 tools/UiPreview/render.py 的私有副本。");
            _out = args[1];
            var shots = PreviewShot.Parse(File.ReadAllText(Path.Join(_out,"plan.json")));
            var mods = new ModRegistry(_root).DiscoverMods(error => throw new InvalidDataException(error));
            var loadout = new ModLoadoutResolver(mods).Resolve("jyx-original", args[3..]);
            if (loadout.ModsInLoadOrder.Any(m => m.PackFilePaths.Count > 0)) throw new InvalidDataException("PCK");
            GameRuntimeBootstrap.Initialize(loadout, GetTree());
            World.Instance.AutoSave.Unbind();
            Runtime.Session.PlayTimeService.Stop();
            Runtime.Settings.DialogueTypewriterEnabled = false;
            Ui.SetToastSuppressed(true);
            Ui.SetHudSuppressed(true);
            await Frames(8);
            for (int i = 0; i < shots.Length; i++) await Capture(shots[i], (i+1).ToString("00"));
            GetTree().Root.GetNode("__GameRuntime").QueueFree();
            await Frames(12);
            GD.Print("PREVIEW COMPLETE");
            GetTree().Quit();
        }
        catch (Exception ex)
        {
            GD.PrintErr("FAIL ", ex.ToString());
            GetTree().Quit(1);
        }
    }

    private async Task Frames(int count)
    {
        while (count-- > 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task Configure(PreviewShot shot)
    {
        var window = GetWindow();
        window.Size = new(shot.Width, shot.Height);
        window.GuiReleaseFocus();
        await Frames(4);
        window.PushInput(new InputEventMouseMotion { Position = new(2, 2), GlobalPosition = new(2, 2) }, true);
        var store = new LauncherSettingsStore(_root.LauncherSettingsPath);
        store.Save(LauncherSettingsRecord.Empty with
        {
            PrimaryModId = "jyx-original", Languages = LauncherLanguages.Empty.Apply(shot.Locale, null, null)
        });
        if (!shot.Front && Runtime.TextLanguage != shot.Locale &&
            !Runtime.ApplyLanguage(Runtime.CaptureOwner(), Runtime.Session.DisplayRevision, shot.Locale))
            throw new InvalidOperationException("样例语言切换失败。");
        if (!shot.Front && Runtime.TextLanguage != shot.Locale) throw new InvalidDataException("样例语言不可用。");
        Ui.SelectPageTheme(shot.Layout);
        await Frames(3);
    }

    private SimpleTheme? Change(PreviewShot shot, string prefix, PreviewAudit audit)
    {
        var scope = shot.Front ? ThemeScope.Launcher : ThemeScope.Game;
        if (shot.Theme == null) return null;
        var slot = Path.Join(Directory.GetParent(_root.Path.TrimEnd(Path.DirectorySeparatorChar))!.FullName,
            "preview-private", "style.json");
        // Deliberately re-use one filename: never key a reload by path/ID alone.
        File.Copy(prefix + ".theme.json", slot, true);
        try
        {
            var importer = new SimpleThemeImporter(scope, shot.Front ? null : AssetResolver.Media);
            var theme = importer.Import(File.ReadAllBytes(slot), shot.Theme);
            _good[scope] = theme;
            return theme;
        }
        catch (InvalidDataException e)
        {
            audit.Findings.Add(new("theme-rejected", shot.Page, e.Message, shot.Theme));
            // In watch mode the previous render was a different process. Revalidate
            // its last good bytes under the same scope, never a player preference.
            if (File.Exists(prefix + ".previous.json"))
            {
                var importer = new SimpleThemeImporter(scope, shot.Front ? null : AssetResolver.Media);
                var cached = importer.Import(File.ReadAllBytes(prefix + ".previous.json"), shot.Theme);
                _good[scope] = cached;
                return cached;
            }
            return _good.GetValueOrDefault(scope);
        }
    }

    private static object Snapshot() => new
    {
        save = Hash(JsonSerializer.Serialize(Runtime.SaveGameService.CreateSave())),
        profile = Hash(ProfilePersistenceCoordinator.Snapshot(Runtime.Session)),
        silver = Runtime.State.Currency.Silver,
        draws = Runtime.Session.Sampling.Consumed,
        running = Runtime.Session.PlayTimeService.IsRunning
    };

    private async Task ControlState(Node page, PreviewShot request)
    {
        if (request.Control == null) return;
        var control = page.FindChildren("*", "", true, false).OfType<BaseButton>()
            .SingleOrDefault(c => c.IsVisibleInTree() && (request.Control.Contains('/') ?
                page.GetPathTo(c).ToString() == request.Control : c.Name.ToString() == request.Control))
            ?? throw new InvalidDataException($"找不到按钮 {request.Control}。");
        switch (request.State)
        {
            case "disabled": control.Disabled = true; break;
            case "focus":
                if (control.Disabled || control.GetFocusModeWithOverride() == Control.FocusModeEnum.None)
                    throw new InvalidDataException($"不可聚焦 {request.Control}。");
                control.GrabFocus();
                break;
            case "hover":
                var pos = control.GetGlobalTransformWithCanvas() * (control.Size / 2);
                PreviewAudit.Hover(control.GetViewport(),pos);
                break;
        }
        await Frames(12);
        if (request.State == "hover" && !control.IsHovered() || request.State == "focus" && !control.HasFocus())
            throw new InvalidDataException($"状态无法到达：{request.Control}/{request.State}");
    }

    // Optional acceptance-only fixture, absent from normal author runs.
    partial void AddWitnesses(PreviewShot shot, Node page);
    partial void AfterScan(PreviewShot shot, Node page);

    private async Task Capture(PreviewShot shot, string index)
    {
        string prefix = Path.Join(_out,index);
        var audit = new PreviewAudit();
        var request = shot;
        if (shot.Layout != null && !AssetResolver.Themes.Pages.Any(p => p.Page == shot.Page && p.Theme == shot.Layout))
        {
            audit.Findings.Add(new("layout-rejected",shot.Page,"未装配该布局，使用原生页；检查 --addon。",shot.Layout));
            shot = shot with { Layout = null };
        }
        await Configure(shot);
        var layout = AssetResolver.Themes.Pages.FirstOrDefault(p => p.Page == shot.Page && p.Theme == shot.Layout);
        var skin = Change(shot, prefix, audit);
        // The same package can pair a palette with its named layout. An explicit
        // theme is a separate author experiment; never silently merge two palettes.
        if (layout != null && shot.Theme == null)
        {
            var key = $"advanced:{layout.Owner}:{layout.Theme}";
            var choices = Ui.ThemeSelection.Choices;
            if (!choices.CanSelect(key))
                audit.Findings.Add(new("theme-rejected", shot.Page,
                    choices.Issues.GetValueOrDefault(key) ?? "主题选择受限或不可用。", key));
            else
                skin = choices.Require(key).Style;
        }
        if (!shot.Front && skin != null) Ui.Themes.Apply(skin);
        Seed(shot);
        var before = Snapshot();
        var page = await Present(shot);
        var styles = Ui.Themes;
        if (page is ModLauncherPanel panel)
        {
            styles = panel.Themes;
            if (skin != null) styles.Apply(skin);
            if (shot.Page == "themes")
                panel.GetNode<Button>("%ThemeButton").EmitSignal(BaseButton.SignalName.Pressed);
        }
        await Frames(16);
        Node target = shot.Page == "themes" ? page.GetNode<Window>("Themes") : page;
        AddWitnesses(shot, target);
        await Frames(4);
        await ControlState(target,shot);
        await Frames(12);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var frame = GetViewport().GetTexture().GetImage();
        if (frame.GetSize() != new Vector2I(shot.Width, shot.Height) || frame.SavePng(prefix+".png") != Error.Ok)
            throw new IOException($"截图尺寸或路径异常：{frame.GetSize()} {prefix}");
        if (shot.Layout != null && !page.FindChildren("*","",true,false).OfType<LayoutPage>().Any(c=>c.IsVisibleInTree()))
            throw new InvalidDataException("未找到当前布局实例。");
        var controls = audit.Scan(target, styles, layout);
        AfterScan(shot, target);
        if (skin != null && !audit.Matched)
            audit.Review.Add(new("no-style-match",shot.Page,"当前样例无命中参数；核对选择器及页面接入状态。"));
        var after = Snapshot();
        if (!before.Equals(after) || Runtime.Session.PlayTimeService.IsRunning)
            throw new InvalidOperationException($"预览改变了游戏数据：{shot.Page} {before} {after}");
        var report = new
        {
            request, effective = skin?.Id ?? "original", source = skin?.Source,
            documentHash = skin == null ? null : Hash(skin.Document.GetRawText()),
            layout = layout == null ? null : new { layout.Owner, layout.Theme,
                location = Path.GetRelativePath(_root.Path,layout.Location).Replace('\\','/') },
            physical = new[] {frame.GetWidth(), frame.GetHeight()},
            logical = new[] {GetViewport().GetVisibleRect().Size.X,GetViewport().GetVisibleRect().Size.Y},
            scene = page.SceneFilePath, fixture = Evidence(shot,page),
            controls, audit.HitSamples, audit.TabNext, audit.Findings, audit.Review, audit.Allowed, before, after
        };
        File.WriteAllText(prefix + ".json",JsonSerializer.Serialize(report,Json));
        GD.Print($"PREVIEW {index} {shot.Page} {shot.Sample} {controls.Count} nodes {audit.Findings.Count} findings");
        await Dismiss(shot,page);
        Ui.Themes.Reset();
        Ui.SelectPageTheme(null);
        await Frames(5);
    }
}
