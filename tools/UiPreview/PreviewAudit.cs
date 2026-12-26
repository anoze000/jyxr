using System.Text;
using Game.Content.Themes;
using Game.Godot.Resources;
using Game.Godot.UI;
using Game.Tools;
using Godot;

// Screen-space observations only. Ambiguous paint order, intentional cropping,
// scrollable regions and display fallbacks are kept out of the error count.
internal sealed class PreviewAudit
{
    public List<PreviewFinding> Findings { get; } = [];
    public List<PreviewFinding> Review { get; } = [];
    public List<PreviewFinding> Allowed { get; } = [];
    public List<object> HitSamples { get; } = [];
    public Dictionary<string, string?> TabNext { get; private set; } = [];
    public bool Matched { get; private set; }
    private Node _root = null!;
    private string PathOf(Node node) => _root.GetPathTo(node).ToString();

    private static PixelBox Box(Control node)
    {
        var viewport = node.GetViewport();
        var transform = viewport.GetFinalTransform() * node.GetGlobalTransformWithCanvas();
        if (viewport is Window window && window.IsEmbedded())
            transform = window.GetParent().GetViewport().GetFinalTransform() *
                new Transform2D(0,(Vector2)window.Position) * transform;
        var r = transform * new Rect2(Vector2.Zero,node.Size);
        int x = Mathf.FloorToInt(r.Position.X), y = Mathf.FloorToInt(r.Position.Y);
        return new(x,y,Mathf.CeilToInt(r.End.X)-x,Mathf.CeilToInt(r.End.Y)-y);
    }

    private static IEnumerable<Control> Parents(Control c)
    {
        for (var p = c.GetParentControl(); p != null; p = p.GetParentControl()) yield return p;
    }

    private static bool Keyboard(BaseButton b) => b.GetFocusModeWithOverride() == Control.FocusModeEnum.All;
    private static bool Active(BaseButton b) => !b.Disabled && b.IsVisibleInTree() && !b.IsQueuedForDeletion();

    private void CheckFocus(Control[] controls)
    {
        var buttons = controls.OfType<BaseButton>().Where(Active).ToArray();
        foreach (var b in buttons.Where(b => !Keyboard(b)))
            Review.Add(new("no-tab", PathOf(b),"不参加 Tab，核对是否有等价键盘入口。"));
        // Disabled buttons may still be intermediate Tab stops in Godot.
        // Only enabled actions are targets, but preserve the full traversal.
        TabNext = controls.Where(c => c.GetFocusModeWithOverride() == Control.FocusModeEnum.All).ToDictionary(PathOf,c =>
                c.FindNextValidFocus() is { } dest ? PathOf(dest) : null);
        foreach(var set in buttons.Where(Keyboard).GroupBy(b=>b.FindParent("SafeArea")))
        {
            var start = PathOf(set.First());
            var missed = PreviewRules.Unreachable(TabNext,start).ToHashSet();
            bool ring = set.Key != null && set.All(x=>!x.FocusNext.IsEmpty);
            foreach (var path in set.Select(PathOf).Where(missed.Contains))
                (ring ? Findings : Review).Add(new("focus-unreachable",path,"从首个按钮按 Tab 无法到达。",start));
        }
    }

    private object? CheckText(Control node)
    {
        string value;
        Font font;
        int px;
        bool wrap;
        float available = node.Size.X;
        switch(node)
        {
            case Label label:
                value=label.Text;
                font=label.LabelSettings?.Font ?? label.GetThemeFont("font");
                px=label.LabelSettings?.FontSize ?? label.GetThemeFontSize("font_size");
                wrap=label.AutowrapMode!=TextServer.AutowrapMode.Off;
                break;
            case Button button:
                value=button.Text;
                font=button.GetThemeFont("font");
                px=button.GetThemeFontSize("font_size");
                wrap=button.AutowrapMode!=TextServer.AutowrapMode.Off;
                available-=button.GetThemeStylebox("normal").GetMinimumSize().X;
                break;
            case RichTextLabel rich:
                value=rich.GetParsedText();
                font=rich.GetThemeFont("normal_font");
                px=rich.GetThemeFontSize("normal_font_size");
                wrap=true;
                if (rich.GetContentHeight()>rich.Size.Y+1 && !rich.ScrollActive && !rich.FitContent &&
                    rich.VisibleCharacters<0)
                    Review.Add(new("rich-overflow",PathOf(node),$"全文高 {rich.GetContentHeight()}，容器高 {rich.Size.Y:0}，核对分页。"));
                break;
            default:return null;
        }
        if (string.IsNullOrWhiteSpace(value)) return null;
        float width=value.Split('\n').Max(s=>font.GetStringSize(s,fontSize:px).X);
        float height=font.GetMultilineStringSize(value,width:wrap ? Math.Max(1,available) : -1,fontSize:px).Y;
        if (node is not RichTextLabel && ((!wrap && PreviewRules.Overflows(width,available)) ||
            PreviewRules.Overflows(height,node.Size.Y)))
        {
            bool shortened = node is Label {TextOverrunBehavior:TextServer.OverrunBehavior.TrimEllipsis} ||
                node is Button {TextOverrunBehavior:TextServer.OverrunBehavior.TrimEllipsis};
            (shortened || wrap ? Review : Findings).Add(new("text-overflow",PathOf(node),
                $"实测宽 {width:0}，排版高 {height:0}，可用 {available:0} × {node.Size.Y:0}；{px}px"));
        }
        var missing = value.EnumerateRunes().Select(r=>r.Value).Distinct()
            .Where(code=> !ReadingTypography.Supports(font,code)).Take(16).Select(code=>$"U+{code:X4}").ToArray();
        if(missing.Length>0)
            (node is RichTextLabel ? Review : Findings).Add(new("missing-glyph",PathOf(node),
                font.GetFontName()+" "+string.Join(" ",missing)));
        return new { text=value.Length<=120 ? value : value[..(char.IsHighSurrogate(value[119])?119:120)]+"…",
            font=font.GetFontName(),px,width,height };
    }

    private static IEnumerable<PagePart> Parts(PagePart root) =>
        root.Children.SelectMany(Parts).Prepend(root);

    private void CheckArt(PageLayout? layout,Control[] controls)
    {
        if(layout==null)return;
        foreach(var part in Parts(layout.Root).Where(p=>p.Slot!=null))
        {
            var parent = controls.FirstOrDefault(c=>c.Name.ToString()==part.Id);
            if(parent==null)continue;
            if(!parent.FindChildren("*","",true,false).Any(n=>n is TextureRect {Texture:not null} or NinePatchRect {Texture:not null}))
                Findings.Add(new("missing-image",PathOf(parent),$"{layout.Theme}:{part.Slot} 无可显示图片。",
                    $"{layout.Owner}/data/{System.IO.Path.GetFileName(layout.Location)}"));
        }
    }

    internal static void Hover(Viewport viewport, Vector2 point)
    {
        // An embedded subwindow receives its motion through the parent viewport.
        if (viewport is Window window && window.IsEmbedded())
        {
            point = window.Position + window.GetFinalTransform() * point;
            viewport = window.GetParent().GetViewport();
        }
        viewport.PushInput(new InputEventMouseMotion { Position=point, GlobalPosition=point },true);
    }

    private void ProbeHit(Control node, PixelBox visible)
    {
        if(!visible.HasArea || node is not (BaseButton or PageHotspot) ||
            node is BaseButton {Disabled:true} || node.MouseFilter==Control.MouseFilterEnum.Ignore) return;
        var viewport = node.GetViewport();
        var transform = node.GetGlobalTransformWithCanvas();
        Vector2? target = null;
        // Do not assume that the centre of a polygon or an alpha mask accepts input.
        foreach(float y in new[]{.5f,.2f,.8f})
        foreach(float x in new[]{.5f,.2f,.8f})
        {
            var at = new Vector2(x,y)*node.Size;
            if (target != null || node is PageHotspot hit && !hit._HasPoint(at)) continue;
            var global = transform * at;
            if (Parents(node).Any(p=>p.ClipContents &&
                !new Rect2(Vector2.Zero,p.Size).HasPoint(p.GetGlobalTransformWithCanvas().AffineInverse()*global)))continue;
            target=global;
        }
        if (target is not { } point)
        {
            Review.Add(new("no-hit-sample",PathOf(node),"九点均在遮罩或可见区外，复核热区和替代按钮。"));
            return;
        }
        if(!viewport.GetVisibleRect().HasPoint(point))return;
        Hover(viewport,point);
        var actual=viewport.GuiGetHoveredControl();
        bool matched=actual==node || actual!=null && node.IsAncestorOf(actual);
        var other = actual==null ? null : PathOf(actual);
        HitSamples.Add(new { path=PathOf(node), x=point.X, y=point.Y, actual=other, matched });
        if(!matched)
        {
            string code = actual!=null && !actual.IsAncestorOf(node) ? "occluded" : "hit-offset";
            Findings.Add(new(code,PathOf(node),$"逻辑点 {point} 未命中所绘控件。",other));
        }
    }

    public List<object> Scan(Node root,ThemeRuntime styles, PageLayout? layout)
    {
        _root = root;
        var rows = new List<object>();
        var nodes = root.FindChildren("*","",true,false).OfType<Control>()
            .Where(c=>c.IsVisibleInTree() && !c.IsQueuedForDeletion() && c.Size.X>0 && c.Size.Y>0).ToArray();
        var view = root.GetTree().Root.Size;
        var screen = new PixelBox(0,0,view.X,view.Y);
        var hits = new List<(Control,PixelBox)>();
        CheckFocus(nodes);
        CheckArt(layout,nodes);
        foreach(var c in nodes)
        {
            var path=PathOf(c);
            var bounds=Box(c);
            var parents=Parents(c).ToArray();
            var visible=parents.Where(x=>x.ClipContents).Aggregate(bounds.Clip(screen),(b,p)=>b.Clip(Box(p)));
            bool scrolled=parents.Any(p=>p is ScrollContainer or VirtualGrid);
            bool active = c is BaseButton btn && Active(btn) || c is PageHotspot;
            if (c is PageHotspot && c.GetParentControl() is { } plane)
            {
                var frame = Box(plane);
                if (!frame.Fits(bounds) || !bounds.Fits(frame))
                    Findings.Add(new("hit-offset",path,$"热区 {bounds} 与布局框 {frame} 不一致。",PathOf(plane)));
            }
            if(active && !bounds.Fits(visible))
            {
                if(!scrolled) Findings.Add(new("clipped-action",path,$"{bounds} → {visible}"));
                else if(!visible.HasArea) Review.Add(new("scroll-target",path,"滚动区外，检查滚动后可达性。"));
            }
            if(c is TextureRect {Texture:null} && visible.HasArea)
                Review.Add(new("empty-image",path,"图框无纹理，检查是否属于可选占位。"));
            if (c is BaseButton button && active)
                foreach(var label in button.GetChildren().OfType<Label>().Where(l=>l.IsVisibleInTree() && l.Text.Length>0))
                    if (!bounds.Clip(Box(label)).HasArea)
                        Findings.Add(new("hit-offset",path,"按钮文字与命中矩形不相交。",PathOf(label)));
            if(c is BaseButton b && active)
            {
                foreach(var overlay in nodes.Where(x=>x.GetParent()==b.GetParent() && x.GetIndex()>b.GetIndex() &&
                    x is ColorRect or TextureRect && x.MouseFilter==Control.MouseFilterEnum.Ignore))
                {
                    var box = Box(overlay);
                    if(!visible.Clip(box).HasArea)continue;
                    if(overlay is ColorRect color && color.Color.A*overlay.Modulate.A>=.98f && visible.Fits(box) &&
                        overlay.ZIndex>=b.ZIndex)
                        Findings.Add(new("opaque-cover",path,"同级实色层完全遮盖，不依赖鼠标命中。",PathOf(overlay)));
                    else if (overlay.ZIndex<b.ZIndex || overlay is ColorRect {Color.A: < .2f})
                        Allowed.Add(new("decoration",path,"底层或低透明度装饰且忽略鼠标。",PathOf(overlay)));
                    else Review.Add(new("overlap",path,"装饰与按钮相交，复核实际透明区域。",PathOf(overlay)));
                }
            }
            var trace = styles.Trace(c);
            if (trace?.Values.Count>0) Matched=true;
            if(active)hits.Add((c,visible));
            var style=trace?.Values.ToDictionary(p=>p.Key,p=>new {p.Value.Value,p.Value.Target,p.Value.State,p.Value.Condition});
            rows.Add(new { path, type=c.GetType().Name, bounds, visible, scrolled, text=CheckText(c),
                disabled=c is BaseButton {Disabled:true}, focus=c.HasFocus(),
                hover=c is BaseButton b1 && b1.IsHovered(), state=trace?.State.ToString(),style });
        }
        // All samples are taken after the screenshot. Mouse motion only; never click.
        foreach(var (button,visible) in hits)
            ProbeHit(button,visible);
        return rows;
    }
}
