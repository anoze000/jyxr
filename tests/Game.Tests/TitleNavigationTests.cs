using System.Text.Json;
using Game.Application;
using Game.Application.Mods;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Story;
using Game.Expressions;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private static ModManifest Menu66() => new("leaf","Leaf","1",ModType.Addon,SaveImpact.Gameplay,Dependencies:[])
    {
        Capabilities = [new("ui.title","1.0"), new("ui.conditions","1.0"),new("ui.buttons","1.0"),
            new("ui.rich-text","1.0"),new("state.scoped","1.0")],
        States = [
            new("public","profile","int",JsonSerializer.SerializeToElement(1),"rule"),
            new("read","preference","bool",JsonSerializer.SerializeToElement(false),"title")],
        TitleNavigation = new("home",[new("home",["leaf:go"],"mods")],
            [new("art","gallery",Images:["lake"])],
            [new("leaf:go","accept","read",JsonSerializer.SerializeToElement(true))])
    };

    private sealed class Question66 : IReadingButtonPrompts
    {
        public TaskCompletionSource<ButtonAnswer> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ValueTask<ButtonAnswer> AskAsync(IReadingText prompt,CancellationToken token) => new(Answer.Task.WaitAsync(token));
        public ValueTask ShowAsync(IReadingText text,CancellationToken token) => throw new NotSupportedException();
    }

    private static GameSession Session66(ModManifest manifest, string action = """
        {"ask":"leaf:title","yes":[{"submit":"accept","on":{"completed":[{"return":"art"}]}}],
        "no":[{"return":"back"}]}
        """)
    {
        var pack = RichPack("""
            {"id":"title","contexts":["title"],"parts":["卷",{"value":"state_get('leaf:public')"},{"value":"auto_save"}],"fallback":"卷"}
            ""","""{"id":"ready","contexts":["title"],"when":"state_get('leaf:public') > 0"}""",manifest);
        File.WriteAllText(Path.Combine(pack.DataDirectoryPath,"reading-buttons.json"),$$"""
            [{"id":"go","contexts":["title"],"label":"leaf:title","enabled":"leaf:ready","action":[{{action}}]}]
            """);
        var root = new ProjectDataRoot(AppContext.BaseDirectory);
        var main = new ModContext(root,"main",new("main","main","1",ModType.Game,SaveImpact.Structural,Dependencies:[]));
        var selection = new ModLoadout(main,[new(root,pack.ModDirectoryPath,manifest)]);
        var content = MediaContent(pack).Repository;
        manifest.TitleNavigation!.ValidateLinks("leaf",content,manifest);
        return new(new GameState(),content,randomService:new NoReadingDraw(),capabilities:selection.Capabilities);
    }

    [Theory]
    [InlineData("changed",ButtonStatus.Stale,0)]
    [InlineData("decline",ButtonStatus.Completed,0)]
    [InlineData("closed",ButtonStatus.Cancelled,0)]
    [InlineData("switched",ButtonStatus.Stale,0)]
    [InlineData("saveFailure",ButtonStatus.Failed,0)]
    [InlineData("accepted",ButtonStatus.Completed,1)]
    public async Task Title66_ConfirmRevalidatesAfterReturningFromGameplay(string scenario,ButtonStatus expected,int writes)
    {
        var manifest = Menu66();
        manifest.Validate();
        var session = Session66(manifest);
        int saves=0;
        session.ModState.BindPreferences(null,_ =>
        {
            if (scenario=="saveFailure") throw new IOException("unavailable");
            saves++;
        });
        session.Execution.End(StoryOutcome.MainMenu);
        var prompts=new Question66();
        using var page=manifest.TitleNavigation!.OpenPage(session,"home",prompts);
        var item=page.Refresh("leaf:go");
        Assert.True(page.Press(item));
        var pending=page.ReleaseAsync(item.Key).AsTask();
        Assert.True(page.Busy);
        Assert.False(page.Press(item));
        if (scenario=="changed") session.Settings.AutoSave = !session.Settings.AutoSave;
        if (scenario=="switched") session.Retire();
        prompts.Answer.SetResult(scenario switch
        {
            "decline" => ButtonAnswer.No,
            "closed" => ButtonAnswer.Cancel,
            _ => ButtonAnswer.Yes
        });
        var result=await pending;
        Assert.Equal(expected,result.Status);
        if (scenario=="accepted") Assert.Equal("art",result.Result);
        if (scenario=="decline") Assert.Equal("back",result.Result);
        Assert.Equal(writes,saves);
        if (!session.IsRetired) Assert.Equal(writes==1,session.ModState.Read("leaf:read").Boolean);
        Assert.Null(session.Execution.Pending);
        Assert.False(session.Execution.CanSave);
    }

    [Theory]
    [InlineData("capability")]
    [InlineData("bothMenus")]
    [InlineData("sameKey")]
    [InlineData("missingOwner")]
    [InlineData("foreignWrite")]
    [InlineData("slotWrite")]
    [InlineData("wrongWriter")]
    [InlineData("missingEscape")]
    [InlineData("badGallery")]
    [InlineData("badPage")]
    [InlineData("reserved")]
    public void Title66_RejectsInvalidDeclarationBeforePublishing(string scenario)
    {
        var m=Menu66();
        var book=m.TitleNavigation!;
        var candidate=scenario switch
        {
            "capability" => m with { Capabilities=[new("state.scoped","1.0"),new("ui.title","1.0",true)] },
            "bothMenus" => m with { TitleMenu=[new("load","读档"),new("start","开始")] },
            "slotWrite" => m with { States=[m.States![1] with { Scope="save" }] },
            "wrongWriter" => m with { States=[m.States![1] with { Writer="story" }] },
            "foreignWrite" => m with { Dependencies=["foreign"],TitleNavigation=book with
            {
                Pages=[new("home",["foreign:go"],"mods")],
                Writes=[book.Writes![0] with { Button="foreign:go" }]
            }},
            _ => m with { TitleNavigation=scenario switch
            {
                "sameKey" => book with { Pages=[new("home",["leaf:go","leaf:go"],"mods")] },
                "missingOwner" => book with { Pages=[new("home",["leaf:go","missing:go"],"mods")] },
                "missingEscape" => book with { Pages=[new("home",["leaf:go"],"back")] },
                "badGallery" => book with { Routes=[new("art","gallery",Images:[])] },
                "badPage" => book with { Routes=[new("art","page","missing")] },
                _ => book with { Routes=[new("start","gallery",Images:["lake"])] }
            }}
        };
        Assert.Throws<InvalidOperationException>(candidate.Validate);
    }

    [Theory]
    [InlineData("""{"if":"leaf:ready","then":[{"return":"start"}],"else":[{"return":"missing"}]}""")]
    [InlineData("""{"submit":"ungranted"}""")]
    public void Title66_ValidatesInactiveResultsAndWritePermissions(string step)
    {
        Assert.Contains("leaf:go",Assert.Throws<InvalidOperationException>(()=>Session66(Menu66(),step)).Message);
    }

    [Fact]
    public void Title66_PrimaryAndAddonsComposeWholeMenusSeparatelyFromSkins()
    {
        var root=new ProjectDataRoot(AppContext.BaseDirectory);
        var main=Menu66() with { Type=ModType.Game, SaveImpact=SaveImpact.Structural };
        main.Validate();
        var legacy=new ModManifest("old","Old","1",ModType.Addon,SaveImpact.None,Dependencies:[])
            { TitleMenu=[new("start","启程"),new("load","追忆")] };
        var skin=new ModManifest("skin","Skin","1",ModType.Addon,SaveImpact.None,Dependencies:[])
            { TitleStyle=new() { Background="test" } };
        ModContext Context(ModManifest m) => new(root,m.Id,m);
        var a=new ModLoadout(Context(main),[Context(skin)]);
        Assert.Same(main.TitleNavigation,a.TitleNavigation);
        var b=new ModLoadout(Context(main),[Context(legacy),Context(skin)]);
        Assert.Same(legacy.TitleMenu,b.TitleMenu);
        Assert.Null(b.TitleNavigation);
        Assert.Equal(a.TitleStyle,b.TitleStyle);
        Assert.Equal("old",b.TitleMenuOwner);
    }

    [Fact]
    public void Title66_RejectsSkinTooSmallForSubpageIncludingHiddenRows()
    {
        var m=Menu66();
        var main=m with
        {
            Type=ModType.Game,SaveImpact=SaveImpact.Structural,
            TitleStyle=new() { MenuTop=900,ButtonHeight=120 },
            TitleNavigation=m.TitleNavigation! with
            { Pages=[new("home",["leaf:go"],"mods"),new("sub",["leaf:x","leaf:y"],"back")] }
        };
        main.Validate();
        var root=new ProjectDataRoot(AppContext.BaseDirectory);
        Assert.Throws<InvalidOperationException>(()=>new ModLoadout(new(root,"main",main),[]));
    }
}
