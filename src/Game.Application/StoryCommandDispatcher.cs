using Game.Core.Story;

namespace Game.Application;

public sealed class StoryCommandDispatcher
{
    private readonly GameSession _session;
    private readonly StoryExecutionContext _context;
    private readonly GameExpressionEnvironment _expressions;
    internal StoryChoiceCommands? Choices { get; }
    private readonly ExpressionEvaluator _evaluator = new();

    public StoryCommandDispatcher(
        GameSession session,
        IRuntimeHost host,
        StoryExecutionContext? context = null,
        bool includeDebugCommands = false)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(host);
        _session = session;
        _context = context ?? StoryExecutionContext.Empty;
        _expressions = new GameExpressionEnvironment(session);
        VariableMutations = new StoryVariableMutationService(session, _context);

        var builder = new AsyncExpressionCallRegistryBuilder<StoryCommandResult>(StoryCommandResult.None)
            .AddLibrary<StoryCommandAttribute>(new InventoryCurrencyStoryCommands(session))
            .AddLibrary<StoryCommandAttribute>(new AdventureStoryCommands(session))
            .AddLibrary<StoryCommandAttribute>(new StoryStateCommands(session, VariableMutations))
            .AddLibrary<StoryCommandAttribute>(new CharacterGrowthStoryCommands(session))
            .AddLibrary<StoryCommandAttribute>(new PartyLearningStoryCommands(session))
            .AddLibrary<StoryCommandAttribute>(new SpecialFlowStoryCommands(session, host))
            .AddLibrary<StoryCommandAttribute>(host);
        if (session.Capabilities.Enabled.Contains(Mods.ModCapabilities.PartyTransfer))
            builder.AddLibrary<StoryCommandAttribute>(new PartyTransferCommands(session, host, VariableMutations));
        if (session.Capabilities.Enabled.Contains(Mods.ModCapabilities.EquipmentAugment))
            builder.AddLibrary<StoryCommandAttribute>(new EquipmentAugmentCommands(session, host, VariableMutations));
        if (session.Capabilities.Enabled.Contains(Mods.ModCapabilities.ScopedState))
            builder.AddLibrary<StoryCommandAttribute>(new ModStateCommands(session));
        if (session.Capabilities.Enabled.Contains(Mods.ModCapabilities.Forge))
            builder.AddLibrary<StoryCommandAttribute>(new ForgeCommands(session, host, VariableMutations));
        if (session.Capabilities.Enabled.Contains(Mods.ModCapabilities.Mastery))
            builder.AddLibrary<StoryCommandAttribute>(new MasteryCommands(session));
        if (session.Capabilities.Enabled.Contains(Mods.ModCapabilities.Companions))
            builder.AddLibrary<StoryCommandAttribute>(new CompanionCommands(session, VariableMutations));
        if (session.Capabilities.Enabled.Contains(Mods.ModCapabilities.Payments))
            builder.AddLibrary<StoryCommandAttribute>(new PaymentCommands(session, host, VariableMutations));
        if (session.Capabilities.Enabled.Contains(Mods.ModCapabilities.Growth))
            builder.AddLibrary<StoryCommandAttribute>(new GrowthCommands(session, host, VariableMutations));
        if (session.Capabilities.Enabled.Contains(Mods.ModCapabilities.Foundation))
            builder.AddLibrary<StoryCommandAttribute>(new FoundationCommands(session, VariableMutations));
        if (session.Capabilities.Enabled.Contains(Mods.ModCapabilities.SkillSources))
            builder.AddLibrary<StoryCommandAttribute>(new InstanceSourceCommands(session));
        if (session.Capabilities.Enabled.Contains(Mods.ModCapabilities.Sampling))
            builder.AddLibrary<StoryCommandAttribute>(new SamplingCommands(session, VariableMutations));
        if (session.Capabilities.Enabled.Contains(Mods.ModCapabilities.StoryFlow))
        {
            builder.AddLibrary<StoryCommandAttribute>(new StoryTaskCommands(session, VariableMutations));
            builder.AddLibrary<StoryCommandAttribute>(Choices = new StoryChoiceCommands(session, host, VariableMutations, _context));
            builder.AddLibrary<StoryCommandAttribute>(new StoryResourceCommands(session, VariableMutations));
        }
        if (session.Capabilities.Enabled.Contains(Mods.ModCapabilities.RuleTables))
            builder.AddLibrary<StoryCommandAttribute>(new TableCommands(session, host, VariableMutations));
        if (session.Capabilities.Enabled.Contains(Mods.ModCapabilities.RuleContext))
            builder.AddLibrary<StoryCommandAttribute>(new RuleContextCommands(session));
        if (session.Capabilities.PulseOwners.Count > 0)
            builder.AddLibrary<StoryCommandAttribute>(new PulseCommands(session, VariableMutations));
        if (session.Capabilities.Enabled.Contains(Mods.ModCapabilities.Training))
            builder.AddLibrary<StoryCommandAttribute>(new TrainingCommands(session, host, VariableMutations));
        if (session.Capabilities.Enabled.Contains(Mods.ModCapabilities.NpcMemories))
            builder.AddLibrary<StoryCommandAttribute>(new NpcMemoryCommands(session));
        if (session.Capabilities.Enabled.Contains(Mods.ModCapabilities.Encounters))
            builder.AddLibrary<StoryCommandAttribute>(new EncounterCommands(session, VariableMutations, _context));
        if (includeDebugCommands)
        {
            builder.AddLibrary<DebugCommandAttribute>(host);
        }

        Registry = builder.Build();
    }

    public AsyncExpressionCallRegistry<StoryCommandResult> Registry { get; }

    internal StoryVariableMutationService VariableMutations { get; }

    public async ValueTask<StoryCommandResult> ExecuteCommandAsync(
        string name,
        IReadOnlyList<ExpressionValue> args,
        CancellationToken cancellationToken = default)
    {
        var state = _session.State;
        var generation = _session.Generation;
        var result = await Registry.InvokeAsync(name, args, cancellationToken);
        if (generation == _session.Generation && !cancellationToken.IsCancellationRequested)
            _session.Execution.ObserveResult(result, state);
        return result;
    }

    public async ValueTask<StoryCommandResult> ExecuteCallAsync(
        ParsedCall call,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await ExecuteCommandAsync(
                call.Root.Name,
                _evaluator.EvaluateArguments(call, _expressions.Create(_context)),
                cancellationToken);
        }
        catch (ExpressionException exception)
        {
            throw ExpressionException.WithLocation(exception, call.SourceName, call.Root.Span);
        }
    }
}
