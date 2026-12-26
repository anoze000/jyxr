using Game.Application;
using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Tests;

public sealed class StoryCommandLineServiceTests
{
    [Fact]
    public void Parse_SupportsCanonicalThinTokens()
    {
        var service = CreateService(out _);
        var invocation = service.Parse("sample_command \"hello world\" true");
        Assert.Equal("sample_command", invocation.Name);
        Assert.Equal("hello world", invocation.Arguments[0].AsString("test"));
        Assert.True(invocation.Arguments[1].AsBoolean("test"));
    }

    [Fact]
    public void Parse_PreservesQuotedScalarStringsAndParenthesesInThinArguments()
    {
        var service = CreateService(out _);

        var invocation = service.Parse("sample_command 'true' '123'");
        Assert.Equal("true", invocation.Arguments[0].AsString("test"));
        Assert.Equal("123", invocation.Arguments[1].AsString("test"));

        var parentheses = service.Parse("journal 丹药(大)");
        Assert.Equal("丹药(大)", parentheses.Arguments[0].AsString("test"));
    }

    [Fact]
    public async Task ExecuteAsync_SupportsThinAndFullDsl()
    {
        var service = CreateService(out var session);
        await service.ExecuteAsync("change_silver 10");
        await service.ExecuteAsync("journal('踏入江湖')");
        Assert.Equal(10, session.State.Currency.Silver);
        Assert.Equal("踏入江湖", Assert.Single(session.State.Journal.Entries).Text);
    }

    [Fact]
    public async Task ExecuteAsync_SupportsApprovedAliasAndRejectsAdapterAlias()
    {
        var service = CreateService(out var session);
        await service.ExecuteAsync("get_money 10");
        Assert.Equal(10, session.State.Currency.Silver);
        await Assert.ThrowsAsync<ExpressionBindingException>(async () => await service.ExecuteAsync("cost_money 10"));
    }

    [Fact]
    public async Task ExecuteAsync_BooleanParametersAreStrict()
    {
        var service = CreateService(out var session);
        await service.ExecuteAsync("set_no_regret true");
        Assert.True(session.State.Adventure.NoRegret);
        await Assert.ThrowsAsync<ExpressionBindingException>(async () => await service.ExecuteAsync("set_no_regret 1"));
    }

    [Fact]
    public async Task ConsoleListsPreserveQuotedTextAndDispatchThroughTheRegisteredCommand()
    {
        var item = new NormalItemDefinition { Id = "丸 ] A, B", Name = "药", ConsumeOnUse = true };
        var session = new GameSession(new GameState(), TestContentFactory.CreateRepository(items: [item]));
        var console = session.StoryService.CommandLine;
        var list = console.Parse("join_random ['true', \"123\", 'A, B']").Arguments[0].AsList("test");
        Assert.Equal(["true", "123", "A, B"], list.Select(x => x.AsString("test")).ToArray());
        var full = console.Parse("add_random_item(['丸 ] A, B'], 2)");
        Assert.Equal(item.Id, Assert.Single(full.Arguments[0].AsList("test")).Text);
        await console.ExecuteAsync("add_random_item [\"丸 ] A, B\"] 2");
        Assert.Equal(2, session.State.Inventory.GetStack(item).Quantity);
    }

    [Theory]
    [InlineData("join_random ['a'")]
    [InlineData("join_random [['a']]")]
    [InlineData("join_random [item_target]")]
    [InlineData("join_random ['a']junk")]
    public void ThinConsoleRejectsMalformedOrNonLiteralLists(string line)
    {
        var service = CreateService(out _);
        Assert.Throws<InvalidOperationException>(() => service.Parse(line));
    }

    private static StoryCommandLineService CreateService(out GameSession session)
    {
        session = new GameSession(new GameState(), TestContentFactory.CreateRepository());
        return session.StoryService.CommandLine;
    }
}
