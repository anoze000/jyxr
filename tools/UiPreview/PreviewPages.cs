using System.IO;
using Game.Application;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Godot;
using Game.Godot.Persistence;
using Game.Godot.UI;
using Game.Godot.UI.ModLauncher;
using Game.Godot.UI.Battle;
using Game.Godot.UI.Story;
using Game.Tools;
using Godot;
using Runtime = Game.Godot.Game;

public partial class PreviewScene
{
    private Task? _dialogue;

    // Seed the detached game model directly before taking the invariant snapshot.
    // No inventory events, campaign script, battle loop or transaction is run.
    private static void Seed(PreviewShot shot)
    {
        if (shot.Sample != "full") return;
        int i = 0;
        foreach (var item in Runtime.ContentRepository.GetItems().OrderBy(x=>x.Id,StringComparer.Ordinal).Take(80))
            Runtime.State.Inventory.AddItem(item, 1 + i++ % 9);
    }

    private T Scene<T>(string path) where T:Node
    {
        var view = GD.Load<PackedScene>(path).Instantiate<T>();
        AddChild(view);
        return view;
    }

    private async Task<Node> Present(PreviewShot shot)
    {
        switch (shot.Page)
        {
            case "title": return Scene<MainMenu>(GameFlow.MainMenuScenePath);
            case "launcher": case "themes":
                return Scene<ModLauncherPanel>("res://scenes/ui/mod_launcher/mod_launcher_panel.tscn");
            case "inventory": return Ui.ShowInventoryPanel();
            case "roster": return Ui.ShowCharacterRosterPanel(Runtime.State.Party.Members[0].Id);
            case "settings": return Scene<SettingsSection>("res://scenes/ui/settings/settings_section.tscn");
            case "battle": return Board(shot);
            case "system": return Ui.ShowSystemPanel();
            case "saves": return Ui.ShowSaveSlotSelectionPanel(shot.Sample switch
            {
                "save" => SaveSlotPanelMode.Save, "delete" => SaveSlotPanelMode.Delete, _ => SaveSlotPanelMode.Load
            });
            case "settlement":
                var panel = GD.Load<PackedScene>("res://scenes/ui/battle/battle_settlement_panel.tscn")
                    .Instantiate<BattleSettlementPanel>();
                var rewards = shot.Sample == "loot" ? Runtime.ContentRepository.GetItems()
                    .OrderBy(i => i.Id, StringComparer.Ordinal).Where(i => i is not EquipmentDefinition)
                    .Take(28).Select((item,i) => (BattleSettlementRewardView)new BattleSettlementInventoryRewardView(
                        new StackInventoryEntry(i+1,item,i%5+1))).ToArray() : [];
                bool won = shot.Sample != "loss";
                panel.Configure(new(Runtime.Display.Ui(won ? "battle.win" : "battle.lose"),
                    won ? Runtime.Display.Ui("battle.payment",32,5) : "",
                    won ? Runtime.Display.Ui("battle.loot") : "",rewards,Runtime.Display.Ui("battle.accept")));
                Ui.ShowModalPanel(panel);
                return panel;
            case "ending": return Ui.ShowGameFinScreen();
            case "defeat": return Ui.ShowGameOverScreen();
            case "confirm":
                _dialogue = Ui.ShowConfirmAsync(Runtime.Ui["save.delete", LocalSaveId.Manual(1).Title],
                    shot.Sample=="danger" ? ConfirmDialogTone.Danger : ConfirmDialogTone.Warning);
                return Ui.GetNode<ConfirmDialog>("%ConfirmDialog");
            case "hint":
                _dialogue = Ui.ShowSuggestionAsync(string.Join("\n",Enumerable.Repeat(Runtime.Ui["save.failed"],12)));
                return Ui.GetNode<HintBox>("%HintBox");
            case "toast":
                Ui.SetToastSuppressed(false);
                Ui.ShowToast(Runtime.Ui["save.normal"]);
                Ui.ShowToast(Runtime.Ui["save.bad_version"],ToastTone.Important);
                Ui.ShowToast(Runtime.Ui["save.failed"],ToastTone.Error);
                return Ui.GetNode<ToastPanel>("%ToastPanel");
            case "dialogue": case "inspector":
                var talk = Ui.GetNode<StoryDialoguePanel>("%StoryDialoguePanel");
                _dialogue = talk.ShowAsync(Runtime.State.Party.Members[0].Id,"",reading:new Passage(shot.Sample=="three"));
                await Frames(10);
                if (shot.Sample == "three")
                {
                    for (int depth = 1; depth <= 3; depth++)
                    {
                        await KeyStroke(Key.Tab);
                        await KeyStroke(Key.Enter);
                        if (Inspector(talk).State.Layers.Count != depth)
                            throw new InvalidDataException($"无法打开词条第 {depth} 层。");
                    }
                }
                return talk;
            default: throw new ArgumentException(shot.Page);
        }
    }

    private static ReadingInspectorView Inspector(Node root) =>
        root.FindChildren("*", "", true, false).OfType<ReadingInspectorView>().Single();

    private static object Evidence(PreviewShot shot, Node page)
    {
        var measures = new Dictionary<string,int>();
        if (shot.Page == "inventory") measures["entries"] = Runtime.State.Inventory.Entries.Count;
        if (shot.Page == "inspector") measures["layers"] = Inspector(page).State.Layers.Count;
        if (page is StoryDialoguePanel talk)
        {
            var label = talk.GetNode<RichTextLabel>("%ContentLabel");
            measures["characters"] = label.GetTotalCharacterCount();
            measures["visible"] = label.VisibleCharacters;
        }
        if (page is BattleBoardView board) measures["units"] = board.PresentedUnitPositions.Count;
        return measures;
    }

    private async Task Dismiss(PreviewShot shot, Node page)
    {
        switch (shot.Page)
        {
            case "system": case "ending": case "defeat": case "inventory": Ui.CloseMainPanel(); break;
            case "saves": Ui.ClosePopupPanel(); break;
            case "toast": Ui.SetToastSuppressed(true); break;
            case "confirm": case "hint":
                Ui.ResetTransientPanels();
                await _dialogue!;
                _dialogue = null;
                break;
            case "roster": Ui.ClosePopupPanel(); break;
            case "dialogue": case "inspector":
                ((StoryDialoguePanel)page).ResetImmediate();
                try { await _dialogue!; } catch (OperationCanceledException) { }
                _dialogue = null;
                break;
            default: page.QueueFree(); break;
        }
        await Frames(8);
        if (shot.Sample == "full")
        {
            var bag = Runtime.State.Inventory;
            foreach (var entry in bag.Entries.OfType<StackInventoryEntry>().ToArray())
                bag.RemoveItem(entry.Definition,entry.Quantity);
        }
    }

    private async Task KeyStroke(Key key)
    {
        foreach (bool down in new[]{true,false})
            GetViewport().PushInput(new InputEventKey {Keycode=key, PhysicalKeycode=key, Pressed=down},true);
        await Frames(4);
    }

    private BattleBoardView Board(PreviewShot shot)
    {
        var board = Scene<BattleBoardView>("res://scenes/ui/battle/battle_board_view.tscn");
        const int w=9, h=5, gap=4;
        bool mixed = shot.Sample=="mixed", tc=shot.Locale=="zh-Hant";
        var cells = new List<BattleBoardCellVisual>();
        for(int y=0;y<h;y++)
            for(int x=0;x<w;x++)
            {
                var color = (x,y) switch
                {
                    (4,2) => "b9804b", (3 or 5,2) or (4,1 or 3) => "48726b",
                    _ => (x+y)%2==0 ? "283532" : "26302f"
                };
                cells.Add(new(new(x,y),"",new Color(color),false,true));
            }
        board.RenderGrid(w,h,156,126,gap,cells);
        board.Position = (GetViewport().GetVisibleRect().Size-board.CustomMinimumSize)/2;
        BattleBoardUnitVisual Unit(string id, string title, int x, int y, bool player, int hp, int rage,
            params BattleBoardBuffVisual[] buffs) =>
            new(id,title,new(x,y),default,null,id=="a",true,player,mixed?hp:100,100,50,80,rage,67,null,mixed?buffs:[]);
        board.RenderUnits([
            Unit("a",tc?"鏢師":"镖师",4,2,true,29,3,new BattleBoardBuffVisual(tc?"護身":"护身",false,2,3)),
            Unit("b",tc?"醫者":"医者",2,3,true,100,0),
            Unit("c",tc?"劍客":"剑客",6,1,false,30,2,new BattleBoardBuffVisual("中毒",true,1,2)),
            Unit("d",tc?"弓手":"弓手",7,3,false,68,1)
        ]);
        return board;
    }

    private sealed class Passage(bool terms) : IInspectableText
    {
        public bool IsCurrent => true;
        private static ReadingRun Link(string id,string caption) =>
            new(caption,Term:new("preview","place",id),Inspection:new(0));
        public ReadingLine Render(ReadingLayout layout,string locale="",Func<int,bool>? hasGlyph=null)
        {
            bool tc = locale=="zh-Hant";
            string text = tc ? "，舟子已收起長篙。隔著水霧，只見遠岸一點燈光，恰在兩山之間。":
                "，舟子已收起长篙。隔着水雾，只见远岸一点灯光，恰在两山之间。";
            string more = tc ? "岸邊有塊石碑，碑上的字已被雨水磨得模糊。沿青石小徑北行，過橋便是驛站。" :
                "岸边有块石碑，碑上的字已被雨水磨得模糊。沿青石小径北行，过桥便是驿站。";
            return new(layout,[new("天色向晚，行至"),terms ? Link("ford","渡口") : new("渡口"),
                new(text+string.Concat(Enumerable.Repeat(more,terms?1:16)))],locale) {Punctuation=true};
        }

        public ReadingLine? Describe(ReadingTerm term,string locale="",Func<int,bool>? hasGlyph=null)
        {
            bool tc = locale=="zh-Hant";
            ReadingRun[] spans = term.Key switch
            {
                "ford" => [new(tc?"每日辰時開船，對岸便是":"每日辰时开船，对岸便是"),Link("bridge",tc?"白鹿橋":"白鹿桥"),new("。")],
                "bridge" => [new(tc?"橋北有一家":"桥北有一家"),Link("inn",tc?"松風客棧":"松风客栈"),new("。")],
                _ => [new(tc?"憑船票可在大堂換一盞熱茶。":"凭船票可在大堂换一盏热茶。")]
            };
            return new(ReadingLayout.Hint,spans,locale);
        }
    }
}
