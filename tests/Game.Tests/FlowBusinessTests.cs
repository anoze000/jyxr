using Game.Application;
using Game.Content.Loading;
using Game.Core.Model;
using Game.Core.Story;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string OrderTable = """
        [{"id":"forge","recipe":{"material":"healing_potion","product":"iron_blade","mode":"each"},
          "columns":{"cost":{"type":"integer","default":3},"silver":{"type":"integer","default":1000}}}]
        """;
    private const string OrderScript = """
        # order
        flow_exchange('forge',1,'',2,'deal','craft')
        if deal == 'applied'
          made = deal_yield
        """;

    [Theory]
    [InlineData("applied")]
    [InlineData("cancelled")]
    [InlineData("timeout")]
    [InlineData("stale")]
    [InlineData("partial")]
    public async Task QuotedOrderRechecksOriginalStackAndOnlyCommitsAcceptedAmount(string result)
    {
        var host = new FlowHost();
        var s = FlowSession(OrderScript, host, tables: OrderTable);
        var state = s.State;
        var material = s.ContentRepository.GetItem("healing_potion");
        var product = s.ContentRepository.GetItem("iron_blade");
        state.Inventory.AddItem(material, 7);
        state.Currency.AddSilver(result == "partial" ? 1500 : 2500);
        var run = s.StoryService.ExecuteAsync("order");
        var ticket = Assert.IsType<StoryRequestTicket>(s.Execution.Pending);
        Assert.Contains(result == "partial" ? "1/2" : "2/2", host.Current!.PromptText);
        Assert.Equal(7, state.Inventory.GetStack(material).Quantity);
        Assert.Null(state.Story.Exchange("craft"));
        if (result == "stale")
        {
            state.Inventory.RemoveItem(material, 3);
            state.Inventory.AddItem(material, 3);
        }
        if (result == "timeout") Assert.True(s.Execution.CancelRequest(ticket, true));
        else host.Choice.SetResult(result == "cancelled" ? 1 : 0);
        await run;
        Assert.Equal(result, ticket.Result);
        Assert.Equal(result, state.Story.Variables["deal"].Text);
        int count = result == "partial" ? 1 : result == "applied" ? 2 : 0;
        Assert.Equal(count, state.Story.Variables["deal_count"].Number);
        Assert.Equal(count > 0 ? 500 : 2500, state.Currency.Silver);
        Assert.Equal(7 - count * 3, state.Inventory.GetStack(material).Quantity);
        if (count == 0)
        {
            Assert.False(state.Inventory.ContainsStack(product));
            Assert.Null(state.Story.Exchange("craft"));
            return;
        }
        await s.StoryService.ExecuteAsync("order");
        Assert.Equal("replayed", state.Story.Variables["deal"].Text);
        Assert.Equal(1, host.Calls);
        Assert.Equal(count, state.Inventory.GetStack(product).Quantity);
        Assert.Equal(500, state.Currency.Silver);
    }

    [Fact]
    public async Task RejectedQuoteSkipsHostAndZeroAndPartialAreDistinct()
    {
        var host = new FlowHost();
        var s = FlowSession(OrderScript + """

            # funds
            flow_change('silver','',0,'noop')
            flow_change('silver','',-100,'strict')
            flow_change('silver','',-100,'loose',true)
            flow_change('item','healing_potion',-3,'use',true)
            """, host, tables: OrderTable);
        s.State.Currency.AddSilver(30);
        var material = s.ContentRepository.GetItem("healing_potion");
        s.State.Inventory.AddItem(material, 2);
        await s.StoryService.ExecuteAsync("order");
        var v = s.State.Story.Variables;
        Assert.Equal(0, host.Calls);
        Assert.Equal("funds", v["deal"].Text);
        await s.StoryService.ExecuteAsync("funds");
        Assert.Equal("unchanged", v["noop"].Text);
        Assert.Equal("funds", v["strict"].Text);
        Assert.Equal(0, v["strict_actual"].Number);
        Assert.Equal("partial", v["loose"].Text);
        Assert.Equal(-100, v["loose_requested"].Number);
        Assert.Equal(-30, v["loose_actual"].Number);
        Assert.Equal(0, s.State.Currency.Silver);
        Assert.Equal(-2, v["use_actual"].Number);
        Assert.False(s.State.Inventory.ContainsStack(material));
    }

    [Fact]
    public void InvalidFlowCallsFailWithOwnerBeforePlay()
    {
        foreach (var line in new[] { "flow_change('unknown','',1,'v')", "flow_change('item','lost',1,'v')",
            "flow_choose('v','选',['a','a'],['甲','乙'])", "flow_exchange('missing',1,'',2,'v')" })
            Assert.Contains("courtyard", Assert.Throws<ContentLoadException>(() => FlowSession("# test_invalid\n" + line)).Message);
    }

    [Theory]
    [InlineData(0, 1, "material", "applied")]
    [InlineData(1, 0, "product", "applied")]
    [InlineData(1, 1, "product", "stale")]
    [InlineData(1, 1, "silver", "stale")]
    public async Task ConfirmationOnlyRechecksComponentsOfThisQuote(int cost, int yield, string changed, string status)
    {
        var host = new FlowHost();
        var s = FlowSession("""
            # lesson
            flow_exchange('lesson',1,'pupil',1,'paid','lesson.once')
            """, host, tables: $$"""
            [{"id":"lesson","recipe":{"material":"healing_potion","product":"iron_blade","mode":"each"},
              "columns":{"cost":{"type":"integer","default":{{cost}} },
                         "yield":{"type":"integer","default":{{yield}} },
                         "silver":{"type":"integer","default":3},"hp":{"type":"integer","default":5} } }]
            """);
        s.PartyService.Join("pupil", "ally_warrior");
        var actor = s.State.Party.GetMember("pupil");
        var hp = actor.GetBaseStat(StatType.MaxHp);
        var bag = s.State.Inventory;
        var material = s.ContentRepository.GetItem("healing_potion");
        var product = s.ContentRepository.GetItem("iron_blade");
        bag.AddItem(material, 2);
        s.State.Currency.AddSilver(3);
        var run = s.StoryService.ExecuteAsync("lesson");
        Assert.NotNull(host.Current);
        if (changed == "silver") s.State.Currency.SpendSilver(1);
        else bag.AddItem(changed == "product" ? product : material);
        host.Choice.SetResult(0);
        await run;

        var committed = status == "applied";
        Assert.Equal(status, s.State.Story.Variables["paid"].Text);
        Assert.Equal(committed, s.State.Story.Exchange("lesson.once") != null);
        Assert.Equal(hp + (committed ? 5 : 0), actor.GetBaseStat(StatType.MaxHp));
        Assert.Equal(committed ? 0 : changed == "silver" ? 2 : 3, s.State.Currency.Silver);
        Assert.Equal((changed == "material" ? 3 : 2) - (committed ? cost : 0), bag.GetStack(material).Quantity);
        Assert.Equal((changed == "product" ? 1 : 0) + (committed ? yield : 0),
            bag.ContainsStack(product) ? bag.GetStack(product).Quantity : 0);
    }

    [Fact]
    public async Task PartialDebitCannotCollectRemainderAfterRefillOrLoad()
    {
        var s = FlowSession("""
            # debit
            flow_change('silver','',-100,'fee',true,'court.toll')
            # retry_debit
            flow_change('silver','',-100,'retry',true,'court.toll')
            flow_change('silver','',-100,'strict',false,'court.toll')
            flow_change('silver','',5,'credit',true,'court.toll')
            """, flowMinor: 1);
        s.State.Currency.AddSilver(30);
        await s.StoryService.ExecuteAsync("debit");
        Assert.Equal("partial", s.State.Story.Variables["fee"].Text);
        Assert.Equal(-30, s.State.Story.Variables["fee_actual"].Number);
        s.State.Currency.AddSilver(180);
        var save = RoundTripTask(s);
        var plain = new GameSession(new GameState(), s.ContentRepository);
        var previous = plain.State;
        Assert.Throws<InvalidDataException>(() => plain.SaveGameService.LoadSave(save));
        Assert.Same(previous, plain.State);
        s.SaveGameService.LoadSave(save);
        await s.StoryService.ExecuteAsync("retry_debit");
        var v = s.State.Story.Variables;
        Assert.Equal("replayed", v["retry"].Text);
        Assert.Equal(-100, v["retry_requested"].Number);
        Assert.Equal("conflict", v["strict"].Text);
        Assert.Equal("conflict", v["credit"].Text);
        foreach (var name in new[] { "retry", "strict", "credit" })
        {
            Assert.Equal(0, v[name + "_actual"].Number);
            Assert.Equal(180, v[name + "_before"].Number);
            Assert.Equal(180, v[name + "_after"].Number);
        }
        Assert.Equal(180, s.State.Currency.Silver);
    }

    [Theory]
    [InlineData("flow_change('silver','',-1.5,'pay')")]
    [InlineData("flow_change('silver','',-2147483649,'pay')")]
    [InlineData("flow_change('silver','',2,'pay',1)")]
    [InlineData("flow_exchange('forge',1,'',-1,'pay')")]
    [InlineData("flow_exchange('forge',1,'',1,'pay','',-1)")]
    public void InvalidLiteralFailsInItsOwnSegment(string call)
    {
        var error = Assert.Throws<ContentLoadException>(() => FlowSession("# bad_payment\n" + call, tables: OrderTable));
        Assert.Contains("courtyard", error.Message);
        Assert.Contains("bad_payment", error.Message);
    }

    [Fact]
    public async Task EmptyKeysAndUnpaidRequestsNeverReserveAnAward()
    {
        var s = FlowSession("""
            # collect_fee
            flow_change('silver','',-2,'pay',false,'court.entry')
            # top_up
            flow_change('silver','',0,'noop',false,'court.entry')
            flow_change('silver','',1,'a')
            flow_change('silver','',1,'b',false)
            flow_change('silver','',1,'c',false,'')
            # ceiling
            flow_change('silver','',2147483647,'maxed',true,'court.bonus')
            # small
            flow_change('silver','',3,'bonus',false,'court.bonus')
            """, flowMinor: 1);
        await s.StoryService.ExecuteAsync("collect_fee");
        Assert.Equal("funds", s.State.Story.Variables["pay"].Text);
        await s.StoryService.ExecuteAsync("top_up");
        await s.StoryService.ExecuteAsync("top_up");
        await s.StoryService.ExecuteAsync("ceiling");
        Assert.Equal("full", s.State.Story.Variables["maxed"].Text);
        Assert.Equal("unchanged", s.State.Story.Variables["noop"].Text);
        Assert.Equal(6, s.State.Currency.Silver);
        Assert.Null(RoundTripTask(s).StoryState!.ResourceChanges);
        await s.StoryService.ExecuteAsync("collect_fee");
        await s.StoryService.ExecuteAsync("small");
        Assert.Equal("applied", s.State.Story.Variables["pay"].Text);
        Assert.Equal(7, s.State.Currency.Silver);
        Assert.Equal(["court.bonus", "court.entry"], RoundTripTask(s).StoryState!.ResourceChanges!.Select(r => r.Key));
    }

    [Fact]
    public async Task ItemReceiptSurvivesAnEmptyStackAndDoesNotNeedTables()
    {
        var input = new ModContentInput("courtyard", CreateSparseAddonDirectory(), false)
        {
            RequiredStoryFlow = new Version(1, 1)
        };
        WriteStory(input.ModDirectoryPath, "claim.story", """
            # claim
            flow_change('item','healing_potion',2,'gift',false,'court.prize')
            # wrong
            flow_change('item','iron_blade',2,'other',false,'court.prize')
            """);
        var repository = new JsonContentLoader().LoadFromMods([TableBase, input]);
        var s = new GameSession(new GameState(), repository, capabilities: ConfigCapabilities("story.flow"));
        var item = repository.GetItem("healing_potion");
        await s.StoryService.ExecuteAsync("claim");
        s.State.Inventory.RemoveItem(item, 2);
        s.SaveGameService.LoadSave(RoundTripTask(s));
        await s.StoryService.ExecuteAsync("claim");
        await s.StoryService.ExecuteAsync("wrong");
        var v = s.State.Story.Variables;
        Assert.Equal("replayed", v["gift"].Text);
        Assert.Equal(0, v["gift_before"].Number);
        Assert.Equal(0, v["gift_actual"].Number);
        Assert.Equal("conflict", v["other"].Text);
        Assert.False(s.State.Inventory.ContainsStack(item));
        Assert.False(s.State.Inventory.ContainsStack(repository.GetItem("iron_blade")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OneBusinessKeyCannotPayForBothARecipeAndASingleChange(bool orderFirst)
    {
        var host = new FlowHost();
        host.Choice.SetResult(0);
        var s = FlowSession(OrderScript + "\n# fee_only\nflow_change('silver','',-3,'fee',false,'craft')",
            host, tables: OrderTable, flowMinor: 1);
        var material = s.ContentRepository.GetItem("healing_potion");
        s.State.Currency.AddSilver(2500);
        s.State.Inventory.AddItem(material, 7);
        await s.StoryService.ExecuteAsync(orderFirst ? "order" : "fee_only");
        s.SaveGameService.LoadSave(RoundTripTask(s));
        await s.StoryService.ExecuteAsync(orderFirst ? "fee_only" : "order");
        Assert.Equal("conflict", s.State.Story.Variables[orderFirst ? "fee" : "deal"].Text);
        Assert.Equal(orderFirst ? 1 : 0, host.Calls);
        Assert.Equal(orderFirst ? 500 : 2497, s.State.Currency.Silver);
        Assert.Equal(orderFirst ? 1 : 7, s.State.Inventory.GetStack(material).Quantity);
    }

    [Fact]
    public async Task BadResultOrFailedStoryCannotLeaveAPaidKey()
    {
        var s = FlowSession("""
            # bad_output
            pay_after = 'reserved'
            flow_change('silver','',3,'pay',false,'court.once')
            # bad_finish
            flow_change('silver','',3,'pay',false,'court.once')
            change_silver(-4)
            # good
            flow_change('silver','',3,'pay',false,'court.once')
            """, flowMinor: 1);
        foreach (var id in new[] { "bad_output", "bad_finish" })
        {
            await Assert.ThrowsAnyAsync<Exception>(() => s.StoryService.ExecuteAsync(id));
            Assert.Equal(0, s.State.Currency.Silver);
            Assert.Null(s.State.Story.ResourceChange("court.once"));
            Assert.False(s.State.Story.Variables.ContainsKey("pay"));
        }
        await s.StoryService.ExecuteAsync("good");
        Assert.Equal(3, s.State.Currency.Silver);
        Assert.Equal("applied", s.State.Story.Variables["pay"].Text);
    }

    [Fact]
    public async Task CorruptReceiptsFailBeforeSessionReplacement()
    {
        var s = FlowSession("# paid_once\nflow_change('silver','',-2147483648,'pay',true,'court.one')", flowMinor: 1);
        s.State.Currency.AddSilver(4);
        await s.StoryService.ExecuteAsync("paid_once");
        var save = RoundTripTask(s);
        var story = save.StoryState!;
        var row = Assert.Single(story.ResourceChanges!);
        Assert.Equal(-4, row.Actual);
        var previous = s.State;
        foreach (var invalid in new[]
        {
            story with { ResourceChanges = [row, row] },
            story with { ResourceChanges = [row with { Actual = -3 }] },
            story with { ResourceChanges = [row with { AllowPartial = false }] },
            story with { ResourceChanges = [row with { Actual = 0 }] },
            story with { ResourceChanges = [row with { Kind = "item" }] },
            story with { Exchanges = [new(row.Key, "forge", 1, "", 1, 1, 3, 0, 1, 0, 0)] }
        })
        {
            Assert.Throws<InvalidDataException>(() => s.SaveGameService.LoadSave(save with { StoryState = invalid }));
            Assert.Same(previous, s.State);
        }
    }

    [Fact]
    public void OnlyTheOwningPackageMayOptIntoKeyedChanges()
    {
        const string once = "# reward\nflow_change('silver','',7,'gift',false,'court.prize')";
        var addon = TableInput("[]") with { EnableStoryFlow = true };
        WriteStory(addon.ModDirectoryPath, "pay.story", once);
        var error = Assert.Throws<ContentLoadException>(() => new JsonContentLoader().LoadFromMods(
            [TableBase with { RequiredStoryFlow = new Version(1, 1) }, addon]));
        Assert.Contains("courtyard", error.Message);
        Assert.Contains("story.flow 1.1", error.Message);
        Assert.Contains("story.flow", Assert.Throws<ContentLoadException>(() => FlowSession(once, enabled: false)).Message);
        Assert.Contains("参数 6", Assert.Throws<ContentLoadException>(() =>
            FlowSession(once.Replace("court.prize", " court.prize"), flowMinor: 1)).Message);
    }
}
