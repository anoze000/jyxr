using System.Text.Json;
using Game.Application;
using Game.Application.Mods;
using Game.Core.Abstractions;
using Game.Core.Affix;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Persistence;
using Game.Core.Serialization;
using Game.Core.Story;
using Game.Expressions;
using Game.StoryDsl;

namespace Game.Tests;

public sealed class ModGameplayTests
{
    [Fact]
    public async Task TwoSlots_PreserveInstanceOwnershipAndResumeStoryExactlyOnce()
    {
        var host = new Host(0, 0);
        var (session, gear, random) = Create(host, """
            # depart
            if has_capability('party.transfer')
              party_transfer('reserve', 'north', 'move_result', 'a')
              party_transfer('reserve', 'south', 'move_result', 'b')
            # capped
            party_transfer('recall', '*', 'move_result', '*', 1)
            # work
            party_transfer('recall', 'south', 'move_result', '*', 2)
            if move_result == 'moved'
              augment_equipment('work_result', 6, 1, 2)
              if work_result == 'changed'
                change_silver(1)
            # again
            party_transfer('recall', 'south', 'move_result', '*')
            """);
        session.PartyService.Join(Party.HeroCharacterId, "actor");
        var party = session.State.Party;
        var ids = new List<string>();
        foreach (var id in new[] { "a", "b", "ordinary" })
        {
            session.PartyService.Join(id, "actor");
            var member = party.GetMember(id);
            member.Name = "同名旅人";
            var item = session.State.EquipmentInstanceFactory.Create(gear, [Speed(ids.Count + 1)]);
            member.AddEquipmentInstance(item);
            ids.Add(item.Id);
        }
        session.PartyService.Leave("ordinary");
        Assert.Single(session.State.Inventory.Entries);
        session.State.Inventory.AddItem(gear, 2);
        host.ItemIndex = 1;
        session.State.Currency.AddSilver(20);
        var root = Path.Combine(AppContext.BaseDirectory, "TestScratch", Guid.NewGuid().ToString("N"));
        var paths = new ModStoragePaths(root, "test");
        Directory.CreateDirectory(paths.SaveDirectoryPath);
        void Save(int slot) => File.WriteAllText(paths.GetSaveSlotPath(slot),
            JsonSerializer.Serialize(session.SaveGameService.CreateSave(), GameJson.Default));
        SaveGame Read(int slot) => JsonSerializer.Deserialize<SaveGame>(
            File.ReadAllText(paths.GetSaveSlotPath(slot)), GameJson.Default)!;

        Save(1);
        Assert.DoesNotContain("ReserveGroups", File.ReadAllText(paths.GetSaveSlotPath(1)));
        await session.StoryService.ExecuteAsync("depart");
        Assert.Equal("moved", Result(session, "move_result"));
        Assert.Equal("north", party.GetReserveGroup("a"));
        Assert.Equal("south", party.GetReserveGroup("b"));
        Assert.Null(party.GetReserveGroup("ordinary"));
        Save(2);

        session.SaveGameService.LoadSave(Read(1));
        Assert.Equal(3, session.State.Party.Members.Count);
        Assert.Null(session.State.Party.GetReserveGroup("a"));
        var reserved = Read(2);
        Assert.Equal(24, reserved.Version);
        var old = new GameSession(new GameState(), session.ContentRepository);
        old.SaveGameService.LoadSave(Read(1));
        var before = old.State;
        Assert.Throws<InvalidDataException>(() => old.SaveGameService.LoadSave(reserved));
        Assert.Same(before, old.State);
        session.SaveGameService.LoadSave(reserved);
        await session.StoryService.ExecuteAsync("capped");
        Assert.Equal("full", Result(session, "move_result"));
        Assert.Empty(host.Choices);
        Assert.Equal(0, random.Calls);

        await session.StoryService.ExecuteAsync("work");
        Assert.Equal("changed", Result(session, "work_result"));
        Assert.Equal(15, session.State.Currency.Silver);
        Assert.Equal(2, host.Choices.Count);
        Assert.Equal(["同名旅人（b）", "取消"], host.Choices[0].Options.Select(o => o.Text));
        Assert.Equal(1, host.Selections);
        await session.StoryService.ExecuteAsync("again");
        Assert.Equal("empty", Result(session, "move_result"));
        Save(1);
        session.SaveGameService.LoadSave(Read(1));

        var restored = session.State.Party;
        Assert.Null(restored.GetReserveGroup("b"));
        Assert.Equal(ids[1], restored.GetMember("b").GetEquipment(gear.SlotType)!.Id);
        Assert.True(restored.TryGetReserve("a", out var a));
        Assert.Equal(ids[0], a.GetEquipment(gear.SlotType)!.Id);
        Assert.Equal("north", restored.GetReserveGroup("a"));
        var inventory = session.State.Inventory;
        Assert.Equal(1, inventory.GetStack(gear).Quantity);
        var unchanged = inventory.GetEquipmentInstanceEntry(ids[2]).Equipment;
        Assert.Equal(Speed(3), Assert.Single(unchanged.ExtraAffixes));
        var added = Assert.Single(inventory.Entries.OfType<EquipmentInstanceInventoryEntry>(),
            e => e.Equipment.Id != ids[2]).Equipment;
        Assert.DoesNotContain(added.Id, ids);
        Assert.Equal(1, EquipmentAffixGroups.Count(added.ExtraAffixes));
        Assert.Equal(2, added.ExtraAffixes.Count);
        Assert.Equal(20, Read(2).RestoreCurrency().Silver);
    }

    [Theory]
    [InlineData("empty", 0, 0, 20)]
    [InlineData("insufficient", 0, 0, 2)]
    [InlineData("cancelled", 1, 0, 20)]
    [InlineData("failed", 0, 1, 20)]
    [InlineData("failed_paid", 0, 1, 14)]
    public async Task Augment_DistinguishesRejectionCancellationAndPaidFailure(
        string expected, int answer, int calls, int remaining)
    {
        var host = new Host(answer);
        var payment = expected == "failed_paid" ? "true" : "false";
        var (session, gear, random) = Create(host,
            $"# work\naugment_equipment('result', 6, 0.5, 2, {payment})\ncontinued = true");
        var state = session.State;
        state.Currency.AddSilver(expected == "insufficient" ? 2 : 20);
        if (expected != "empty") state.Inventory.AddItem(gear, 2);
        var nextId = state.EquipmentInstanceFactory.NextNumber;
        await session.StoryService.ExecuteAsync("work");
        Assert.Equal(expected, Result(session));
        Assert.True(state.Story.Variables["continued"].AsBoolean("test"));
        Assert.Equal(remaining, state.Currency.Silver);
        Assert.Equal(calls, random.Calls);
        Assert.Equal(nextId, state.EquipmentInstanceFactory.NextNumber);
        if (expected != "empty") Assert.Equal(2, state.Inventory.GetStack(gear).Quantity);
        if (expected is "insufficient" or "empty") Assert.Empty(host.Choices);
        else Assert.Single(host.Choices);
    }

    [Fact]
    public async Task IdenticalGear_ChangesOnlySelectedInstanceAndStopsWhenPoolOrCapacityExhausted()
    {
        var host = new Host(0) { ItemIndex = 1 };
        var (session, gear, random) = Create(host, """
            # work
            augment_equipment('result', 4, 1, 2)
            # more
            augment_equipment('result', 4, 1, 3)
            """);
        var state = session.State;
        state.Currency.AddSilver(20);
        var first = state.EquipmentInstanceFactory.Create(gear, [Speed(1)]);
        var second = state.EquipmentInstanceFactory.Create(gear, [Speed(2)]);
        state.Inventory.AddEquipmentInstance(first);
        state.Inventory.AddEquipmentInstance(second);
        await session.StoryService.ExecuteAsync("work");
        Assert.Equal("changed", Result(session));
        Assert.Equal(Speed(1), Assert.Single(first.ExtraAffixes));
        Assert.Equal(Speed(2), second.ExtraAffixes[0]);
        Assert.Equal(2, EquipmentAffixGroups.Count(second.ExtraAffixes));
        var committedCalls = random.Calls;
        await session.StoryService.ExecuteAsync("work");
        Assert.Equal("full", Result(session));
        await session.StoryService.ExecuteAsync("more");
        Assert.Equal("no_pool", Result(session));
        Assert.Equal(16, state.Currency.Silver);
        Assert.Single(host.Choices);
        Assert.Equal(committedCalls, random.Calls);
    }

    [Theory]
    [InlineData("party")]
    [InlineData("gear")]
    public async Task LateReceiptAfterLoad_CannotMutateEitherStateOrReleaseNextRequest(string action)
    {
        var first = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = new Host { Pending = first.Task };
        var (session, gear, random) = Create(host, """
            # party
            party_transfer('reserve', 'camp', 'result', '*')
            continued = true
            # gear
            augment_equipment('result', 4, 0.5, 2, true)
            continued = true
            """);
        session.PartyService.Join("a", "actor");
        var old = session.State;
        old.Inventory.AddItem(gear, 2);
        old.Currency.AddSilver(10);
        var save = session.SaveGameService.CreateSave();
        var earlier = session.StoryService.ExecuteAsync(action);
        Assert.False(earlier.IsCompleted);
        Assert.Throws<InvalidOperationException>(() => session.SaveGameService.CreateSave());
        session.SaveGameService.LoadSave(save);
        host.Pending = second.Task;
        var later = session.StoryService.ExecuteAsync(action);
        first.SetResult(0);
        Assert.Equal(StoryOutcome.StateReplaced, await earlier);
        Assert.False(session.Execution.CanSave);
        foreach (var state in new[] { old, session.State })
        {
            Assert.Empty(state.Story.Variables);
            Assert.True(state.Party.ContainsMember("a"));
            Assert.Equal(10, state.Currency.Silver);
            Assert.Equal(2, state.Inventory.GetStack(gear).Quantity);
        }
        second.SetResult(1);
        Assert.Equal(StoryOutcome.Completed, await later);
        Assert.Equal("cancelled", Result(session));
        Assert.True(session.Execution.CanSave);
        Assert.Equal(0, random.Calls);
    }

    [Theory]
    [InlineData("inventory", "stale")]
    [InlineData("quantity", "stale")]
    [InlineData("funds", "insufficient")]
    [InlineData("party", "stale")]
    [InlineData("change_back", "stale")]
    public async Task Confirmation_RechecksOwnershipAndFunds(string condition, string expected)
    {
        var pending = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = new Host { Pending = pending.Task };
        var (session, gear, random) = Create(host, """
            # party
            party_transfer('reserve', 'camp', 'result', '*')
            # gear
            augment_equipment('result', 4, 0.5, 2, true)
            """);
        session.PartyService.Join("a", "actor");
        var state = session.State;
        state.Currency.AddSilver(10);
        var stack = state.Inventory.AddItem(gear, 2);
        var party = state.Party;
        var run = session.StoryService.ExecuteAsync(condition is "party" or "change_back" ? "party" : "gear");
        Assert.False(run.IsCompleted);
        switch (condition)
        {
            case "inventory": state.SetInventory(new Inventory()); break;
            case "quantity": state.Inventory.RemoveItem(gear); break;
            case "funds": state.Currency.SpendSilver(8); break;
            case "party": state.SetParty(new Party()); break;
            case "change_back": party.MoveToFollowers("a"); party.MoveToMembers("a"); break;
        }
        pending.SetResult(0);
        await run;
        Assert.Equal(expected, Result(session));
        Assert.Equal(condition == "funds" ? 2 : 10, state.Currency.Silver);
        Assert.True(party.ContainsMember("a"));
        Assert.Equal(condition == "quantity" ? 1 : 2, stack.Quantity);
        Assert.Equal(0, random.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClosedPageRejectsLateConfirmationAndRetryPaysOnce(bool timeout)
    {
        var late = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = new Host { Pending = late.Task };
        var (s, gear, random) = Create(host, """
            # work
            augment_equipment('result', 4, 0.5, 2, true)
            change_silver(1)
            """);
        s.State.Currency.AddSilver(10);
        s.State.Inventory.AddItem(gear, 2);
        var run = s.StoryService.ExecuteAsync("work");
        var first = Assert.IsType<StoryRequestTicket>(s.Execution.Pending);
        Assert.Equal("augment_equipment", first.Owner);
        Assert.NotNull(first.Target);
        await Assert.ThrowsAsync<InvalidOperationException>(() => s.StoryService.ExecuteAsync("work"));
        Assert.True(s.Execution.CancelRequest(first, timeout));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Equal(timeout ? "timeout" : "cancelled", first.Result);
        Assert.Equal(10, s.State.Currency.Silver);
        Assert.Equal(0, random.Calls);
        Assert.True(s.Execution.CanSave);
        var next = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Pending = next.Task;
        var retry = s.StoryService.ExecuteAsync("work");
        var second = Assert.IsType<StoryRequestTicket>(s.Execution.Pending);
        Assert.True(first.Number < second.Number);
        late.SetResult(0);
        Assert.False(s.Execution.CancelRequest(first, true));
        Assert.Same(second, s.Execution.Pending);
        Assert.True(next.TrySetResult(0));
        Assert.False(next.TrySetResult(0));
        await retry;
        Assert.False(s.Execution.CancelRequest(second));
        Assert.Equal("failed_paid", second.Result);
        Assert.Equal(7, s.State.Currency.Silver);
        Assert.Equal(1, random.Calls);
        Assert.Null(s.Execution.Pending);
    }

    [Fact]
    public async Task QuoteRevisionDetectsChangeEvenAfterQuantityRestored()
    {
        var reply = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (s, gear, random) = Create(new Host { Pending = reply.Task }, """
            # work
            augment_equipment('result', 4, 0.5, 2, true)
            """);
        s.State.Currency.AddSilver(10);
        var stack = s.State.Inventory.AddItem(gear, 2);
        var run = s.StoryService.ExecuteAsync("work");
        var ticket = Assert.IsType<StoryRequestTicket>(s.Execution.Pending);
        s.State.Inventory.RemoveItem(gear);
        s.State.Inventory.AddItem(gear);
        Assert.NotEqual(ticket.Revision, stack.Revision);
        reply.SetResult(0);
        await run;
        Assert.Equal("stale", ticket.Result);
        Assert.Equal(10, s.State.Currency.Silver);
        Assert.Equal(0, random.Calls);
    }

    [Fact]
    public async Task RetiringWhileWaitingClosesOldRequestWithoutContinuing()
    {
        var late = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (s, _, _) = Create(new Host { Pending = late.Task }, """
            # work
            party_transfer('reserve', 'camp', 'result', '*')
            change_silver(1)
            """);
        s.PartyService.Join("a", "actor");
        var run = s.StoryService.ExecuteAsync("work");
        var ticket = Assert.IsType<StoryRequestTicket>(s.Execution.Pending);
        s.Retire();
        late.SetResult(0);
        Assert.Equal(StoryOutcome.StateReplaced, await run);
        Assert.Equal("expired", ticket.Result);
        Assert.True(s.State.Party.ContainsMember("a"));
        Assert.Equal(0, s.State.Currency.Silver);
    }

    [Fact]
    public async Task MissingDeclaration_DisablesCommandsAndKeepsExistingStoryBranch()
    {
        var (session, _, _) = Create(new Host(), """
            # guarded
            if has_capability('party.transfer')
              party_transfer('reserve', 'camp', 'result', '*')
            else
              change_silver(3)
            # unguarded
            augment_equipment('result', 1, 1, 1)
            """, enabled: false);
        await session.StoryService.ExecuteAsync("guarded");
        Assert.Equal(3, session.State.Currency.Silver);
        var error = await Assert.ThrowsAsync<ExpressionBindingException>(() => session.StoryService.ExecuteAsync("unguarded"));
        Assert.Contains("augment_equipment", error.Message);
        Assert.Empty(session.State.Story.Variables);
    }

    private static string Result(GameSession session, string key = "result") =>
        session.State.Story.Variables[key].AsString(key);

    private static StatModifierAffix Speed(int value) => new(StatType.Speed, ModifierValue.Add(value));

    private static (GameSession, EquipmentDefinition, CountingRandom) Create(Host host, string story, bool enabled = true)
    {
        var gear = TestContentFactory.CreateEquipment("sample");
        var parser = new ExpressionParser();
        var range = new EquipmentRandomAffixRangeDefinition
        {
            Min = parser.ParseExpression("1"), Max = parser.ParseExpression("1"),
        };
        var repository = TestContentFactory.CreateRepository(
            characters: [TestContentFactory.CreateCharacterDefinition("actor")],
            equipment: [gear], storyScripts: [StoryCompiler.Compile(story)],
            equipmentRandomAffixTables: [new EquipmentRandomAffixTableDefinition
            {
                Id = "example", When = parser.ParseExpression("true"),
                Options = [new EquipmentRandomAffixOptionDefinition
                {
                    Kind = EquipmentRandomAffixKind.AttackCombo, Weight = 1, Ranges = [range, range],
                }],
            }]);
        var manifest = new ModManifest("example", "Example", "1", ModType.Game, SaveImpact.Structural, Dependencies: [])
        {
            Capabilities = enabled ? [new("party.transfer", "1.0"), new("equipment.augment", "1.0")] : null,
        };
        var game = new ModContext(new ProjectDataRoot(AppContext.BaseDirectory), "example", manifest);
        var random = new CountingRandom();
        return (new GameSession(new GameState(), repository, host, randomService: random,
            capabilities: new ModLoadout(game, []).Capabilities), gear, random);
    }

    private sealed class CountingRandom : IRandomService
    {
        public int Calls { get; private set; }
        public double NextDouble() { Calls++; return 0.5; }
        public int NextInt(int minInclusive, int maxExclusive) { Calls++; return minInclusive; }
    }

    internal sealed class Host(params int[] choices) : IRuntimeHost, IApplicationRuntimeHost
    {
        private readonly Queue<int> _answers = new(choices);
        public List<ChoiceContext> Choices { get; } = [];
        public int Selections { get; private set; }
        public int ItemIndex { get; set; }
        public Task<int>? Pending { get; set; }
        public int DelayUntil { get; set; }

        public ValueTask<InventoryEntry?> SelectEquipmentAsync(
            IReadOnlyList<InventoryEntry> entries, EquipmentSelectionPurpose purpose, CancellationToken cancellationToken)
        {
            Assert.Equal(EquipmentSelectionPurpose.Augmentation, purpose);
            Selections++;
            return ValueTask.FromResult<InventoryEntry?>(entries[ItemIndex]);
        }

        public ValueTask<int> ChooseOptionAsync(ChoiceContext choice, CancellationToken cancellationToken)
        {
            Choices.Add(choice);
            return Pending is null || Choices.Count < DelayUntil ? ValueTask.FromResult(_answers.Dequeue()) : new(Pending);
        }

        public ValueTask DialogueAsync(DialogueContext dialogue, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public ValueTask<BattleOutcome> ResolveBattleAsync(BattleContext battle, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
