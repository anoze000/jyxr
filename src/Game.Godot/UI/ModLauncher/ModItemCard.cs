using Game.Application.Mods;
using Godot;

namespace Game.Godot.UI.ModLauncher;

public partial class ModItemCard : PanelContainer
{
	private static readonly string[] PosterFileNames =
	[
		"poster.png",
		"poster.jpg",
		"poster.jpeg",
		"poster.webp",
	];

	internal ModContext Package { get; private set; } = null!;

	internal void Configure(LauncherText copy, ModContext context, string category, bool selected, Action onToggle)
	{
		Package = context;
		var manifest = copy.Listing(context);
		var isGame = manifest.Type == ModType.Game;
		AddThemeStyleboxOverride("panel", LibraryStyle.Box(
			Colors.Transparent, 6));
		var tag = GetNode<Label>("%Category");
		tag.Text = $"{category}    /    {manifest.Version}    {manifest.Author}";
		tag.TooltipText = tag.Text;
		tag.MouseFilter = MouseFilterEnum.Stop;
		tag.AddThemeColorOverride("font_color", selected ? LibraryStyle.Gold : LibraryStyle.Muted);
		var title = GetNode<Label>("%NameLabel");
		title.Text = manifest.Name;
		LibraryStyle.Heading(title);
		title.MouseFilter = MouseFilterEnum.Stop;
		title.TooltipText = $"{manifest.Name}  ·  {manifest.Id}";
		title.AddThemeColorOverride("font_color", LibraryStyle.Text);
		var description = GetNode<Label>("%DescriptionLabel");
		description.Text = FormatDescription(copy, manifest);
		description.AddThemeColorOverride("font_color", LibraryStyle.Muted);
		var poster = GetNode<TextureRect>("%Poster");
		var path = FindPosterPath(context.ModDirectoryPath);
		poster.Texture = path is null ? null : LoadPosterTexture(path);
		poster.Visible = poster.Texture != null;
		var toggle = GetNode<Button>("%Toggle");
		LibraryStyle.Link(toggle, 24, selected || !isGame);
		toggle.TooltipText = $"{title.TooltipText}\n{tag.Text}\n{description.Text}";
		toggle.Text = copy.Get(isGame ? (selected ? "code.moditemcard_0003" : "code.moditemcard_0004")
			: (selected ? "code.moditemcard_0005" : "code.moditemcard_0006"));
		toggle.Disabled = isGame && selected;
		toggle.Pressed += onToggle;
	}

	private static string FormatDescription(LauncherText copy, ModManifest manifest)
	{
		var parts = new List<string>();
		if (manifest.Type == ModType.Addon)
			parts.Add(copy.Get("launcher.impact", copy.Get(FormatSaveImpact(manifest.SaveImpact))));
		if (manifest.ResolvedDependencies.Count > 0)
		{
			parts.Add(copy.Get("launcher.requires", string.Join(copy.Get("launcher.separator"), manifest.ResolvedDependencies)));
		}

		if (!string.IsNullOrWhiteSpace(manifest.Description))
		{
			parts.Add(manifest.Description.Trim());
		}

		return string.Join("\n", parts);
	}

	private static string FormatSaveImpact(SaveImpact impact) => impact switch
	{
		SaveImpact.None => "launcher.none",
		SaveImpact.Gameplay => "launcher.rules",
		SaveImpact.Structural => "launcher.structure",
		_ => throw new ArgumentOutOfRangeException(nameof(impact), impact, "Unsupported save impact."),
	};

	private static string? FindPosterPath(string modDirectoryPath)
	{
		foreach (var fileName in PosterFileNames)
		{
			var posterPath = Path.Combine(modDirectoryPath, fileName);
			if (File.Exists(posterPath))
			{
				return posterPath;
			}
		}

		return null;
	}

	private static ImageTexture? LoadPosterTexture(string posterPath)
	{
		using var image = new Image();
		var error = image.Load(posterPath);
		if (error != Error.Ok)
		{
			GD.PushWarning($"Failed to load mod poster '{posterPath}': {error}");
			return null;
		}

		return ImageTexture.CreateFromImage(image);
	}
}
