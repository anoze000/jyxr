using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Story;

namespace Game.Application;

internal sealed partial class ApplicationStoryRuntimeHost : IStoryRuntimeContext
{
    private readonly GameSession _session;
    private readonly GameState _executionState;
    private readonly IRuntimeHost _externalHost;
    private readonly StoryExecutionContext _storyContext;
    private readonly StoryTextInterpolator _textInterpolator;
    private readonly StoryCommandDispatcher _commandDispatcher;
    private readonly ActiveExecution _execution;
    private StorySegmentEntry _currentEntry;
    private readonly long _generation;

    public ApplicationStoryRuntimeHost(
        GameSession session,
        GameState executionState,
        IRuntimeHost externalHost,
        StoryCommandDispatcher commandDispatcher,
        ActiveExecution execution, StorySegmentEntry entry,
        StoryTextInterpolator textInterpolator,
        ExpressionEnvironment expressionEnvironment, StoryExecutionContext storyContext)
    {
        _execution = execution;
        _storyContext = storyContext;
        _currentEntry = entry;
        _generation = session.Generation;
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _executionState = executionState ?? throw new ArgumentNullException(nameof(executionState));
        _externalHost = externalHost ?? throw new ArgumentNullException(nameof(externalHost));
        _commandDispatcher = commandDispatcher ?? throw new ArgumentNullException(nameof(commandDispatcher));
        _textInterpolator = textInterpolator ?? throw new ArgumentNullException(nameof(textInterpolator));
        ExpressionEnvironment = expressionEnvironment ?? throw new ArgumentNullException(nameof(expressionEnvironment));
    }

    public bool IsExecutionActive => ReferenceEquals(_session.State, _executionState) &&
        _session.Generation == _generation && !_session.Execution.IsTerminal;

    public void EnterStep(string segment, long ordinal)
    {
        // call and jump can cross files and package boundaries in the merged script.
        if (segment != _currentEntry.Id)
            _currentEntry = _session.ContentRepository.GetStorySegment(segment);
        _execution.Cursor = _currentEntry.UsesStoryFlow ? (_currentEntry.ScriptId, segment, ordinal) : null;
    }

    public ExpressionEnvironment ExpressionEnvironment { get; }

    private string Text(string raw, DataText? display = null)
    {
        var language = _currentEntry.Language;
        var value = language?.Find(raw) is { } phrase ? language.Render(phrase, (display ?? _session.Display).Locale) : raw;
        return _textInterpolator.Interpolate(value, display: display);
    }

    private (string Id, string? Label) Speaker(string raw, DataText? display = null)
    {
        int start = raw.IndexOf("@loc(", StringComparison.Ordinal);
        if (start >= 0 && _currentEntry.Language?.Find(raw[start..]) != null)
            return (_textInterpolator.Interpolate(raw[..start].TrimEnd(), identity: true), Text(raw[start..], display));
        return (_textInterpolator.Interpolate(raw, identity: true), null);
    }

    public async ValueTask<StoryCommandResult> ExecuteCommandAsync(
        ParsedCall call, IReadOnlyList<ExpressionValue> args, CancellationToken cancellationToken)
    {
        var language = _currentEntry.Language;
        var command = call.Root;
        if (language == null) return await ExecuteCommandAsync(command.Name, args, cancellationToken);
        // Only a literal in the compiled call can opt in. A variable containing the
        // identical spelling is still ordinary data, including inside a menu list.
        ExpressionValue[]? localized = null;
        Dictionary<int, string> menu = [];
        for (int i = 0; i < command.Arguments.Count; i++)
        {
            var arg = command.Arguments[i];
            if (command.Name == "flow_choose" && i == 3 && arg is ListExpressionSyntax labels)
            {
                ExpressionValue[]? items = null;
                for (int j = 0; j < labels.Items.Count; j++)
                    if (labels.Items[j] is LiteralExpressionSyntax { Value.Text: { } label } && language.Find(label) != null)
                    {
                        menu[j] = label;
                        (items ??= args[i].List!.ToArray())[j] = ExpressionValue.FromString(Text(label));
                    }
                if (items != null) (localized ??= args.ToArray())[i] = ExpressionValue.FromList(items);
            }
            else if (StoryLanguage.IsTextArgument(command.Name, i) &&
                     arg is LiteralExpressionSyntax { Value.Text: { } raw } && language.Find(raw) is { } phrase)
            {
                if (command.Name == "input_name")
                {
                    if (_externalHost is not IStoryNameHost input)
                        throw new StoryRuntimeException("本宿主不支持可翻译的命名初值。");
                    var id = args[0].AsString("characterId");
                    var name = await input.AskNameAsync(id, language.Render(phrase, _session.Display.Locale), cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    if (IsExecutionActive)
                        _session.PartyService.RenameOrCreateReserve(id, name.Edited ? name.Value : phrase.Original,
                            fromDefault: !name.Edited);
                    return StoryCommandResult.None;
                }
                if (command.Name == "flow_choose") menu[-1] = raw;
                (localized ??= args.ToArray())[i] = ExpressionValue.FromString(Text(raw));
            }
        }
        if (menu.Count == 0 || _commandDispatcher.Choices is not { } choices)
            return await ExecuteCommandAsync(command.Name, localized ?? args, cancellationToken);
        choices.MenuText = (index, fallback) => menu.TryGetValue(index, out var raw) ? Text(raw) : fallback;
        try { return await ExecuteCommandAsync(command.Name, localized ?? args, cancellationToken); }
        finally { choices.MenuText = null; }
    }

    public async ValueTask<StoryCommandResult> ExecuteCommandAsync(
        string name, IReadOnlyList<ExpressionValue> args, CancellationToken cancellationToken)
    {
        if (!_currentEntry.UsesStoryFlow || name is not ("shop" or "chest" or "xiangzi" or "video" or "movie" or
            "suggest" or "intertitle" or "wait" or "fade" or "shake" or "flash" or "tint" or "distort" or
            "filter" or "clear_filter" or "clear_tint" or "clear_distort"))
            return await _commandDispatcher.ExecuteCommandAsync(name, args, cancellationToken);
        using var request = _session.Execution.BeginRequest(name, cancellationToken);
        var result = await request.WaitAsync(_commandDispatcher.ExecuteCommandAsync(name, args, request.Token));
        if (request.IsCurrent) request.Complete("completed");
        return result;
    }

    public ValueTask AssignVariableAsync(
        string name,
        ExpressionValue value,
        CancellationToken cancellationToken)
    {
        _commandDispatcher.VariableMutations.Assign(name, value);
        return ValueTask.CompletedTask;
    }

    public ValueTask<bool> DeleteVariableAsync(string name, CancellationToken cancellationToken) =>
        ValueTask.FromResult(_commandDispatcher.VariableMutations.Delete(name, "del"));

    public async ValueTask DialogueAsync(DialogueContext dialogue, CancellationToken cancellationToken)
    {
        var locale = _session.SubtitleLocale;
        var display = locale == _session.Display.Locale ? _session.Display : _session.ContentRepository.DataTexts.For(locale);
        var (speaker, label) = Speaker(dialogue.Speaker, display);
        DialogueContext rendered;
        // Recognize the authored reference before legacy interpolation, never afterwards.
        var texts = _session.ContentRepository.ReadingTexts;
        if (texts.DialogueKey(_currentEntry.ScriptId, dialogue.Text) is { } key)
        {
            var binding = _session.Conditions.Capture(ReadingContext.Game, _storyContext.Variables).BindText(key);
            rendered = new DialogueContext(speaker, binding.Render(ReadingLayout.Body, locale).PlainText) { Reading = binding };
        }
        else rendered = new DialogueContext(speaker, Text(dialogue.Text, display));
        rendered = rendered with
        {
            SpeakerLabel = label, LineKey = _currentEntry.DialogueKey(texts, dialogue.Text),
            SubtitleLocale = locale == _session.Display.Locale ? null : locale
        };
        if (!_currentEntry.UsesStoryFlow)
        {
            await _externalHost.DialogueAsync(rendered, cancellationToken);
            return;
        }
        using var request = _session.Execution.BeginRequest("dialogue", cancellationToken);
        await request.WaitAsync(_externalHost.DialogueAsync(rendered, request.Token));
        if (request.IsCurrent) request.Complete("completed");
    }

    public async ValueTask<int> ChooseOptionAsync(ChoiceContext choice, CancellationToken cancellationToken)
    {
        using var request = _session.Execution.BeginRequest("choice", cancellationToken);
        while (true)
        {
            long revision = _session.DisplayRevision;
            var (speaker, label) = Speaker(choice.PromptSpeaker);
            var rendered = choice with
            {
                PromptSpeaker = speaker,
                SpeakerLabel = label,
                PromptText = Text(choice.PromptText),
                Options = choice.Options.Select(option => option with { Text = Text(option.Text) }).ToArray()
            };
            var offered = StoryOptionPage.Bind(_session, _storyContext, request.Ticket, _currentEntry.ScriptId, rendered, choice);
            var answer = await request.PresentAsync(_session, _externalHost, offered, 0);
            if (request.Ticket.Result != null || !request.IsCurrent) return default;
            if (revision != _session.DisplayRevision || answer is not int index) continue;
            if (!StoryOptionPage.TrySubmit(_session, offered, index, _commandDispatcher.VariableMutations, _externalHost)) continue;
            if (choice.Options.Any(option => option.Index == index))
                request.Complete(index.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return index;
        }
    }

    public Game.Core.Definitions.BattleEntry ResolveBattleEntry(string id) =>
        _session.ContentRepository.BattleEntries[id];

    public async ValueTask<BattleOutcome> ResolveBattleAsync(BattleContext battle, CancellationToken cancellationToken)
    {
        if (battle.EntryId == null) _session.State.SetCurrentReward(null);
        using var challenge = battle.EntryId == null ? null : _session.BattleService.BeginChallenge(battle.EntryId);
        using var stage = challenge?.OpenStage();
        using var window = stage == null ? _session.ModState.Enter("battle") : null;
        var result = await ResolveStageAsync(battle, stage, cancellationToken);
        if (result == BattleOutcome.Win && challenge?.Entry.Rewards != null && IsExecutionActive)
        {
            var entry = challenge.Entry;
            stage!.Dispose();
            await SettleAsync(challenge, new(challenge.Id, stage.Instance.Stage, entry.Id, entry.OptionId,
                entry.BattleId, entry.Id), cancellationToken);
        }
        if (challenge != null && IsExecutionActive)
            _session.BattleService.EndDisplay(challenge, result, 1);
        return result;
    }

    private async ValueTask<BattleOutcome> ResolveStageAsync(BattleContext battle, BattleStage? stage,
        CancellationToken cancellationToken)
    {
        if (stage != null) battle = battle with { Instance = stage.Instance };
        if (!_currentEntry.UsesStoryFlow) return await _externalHost.ResolveBattleAsync(battle, cancellationToken);
        using var request = _session.Execution.BeginRequest("battle", cancellationToken);
        request.Ticket.Target = battle.EntryId ?? battle.BattleId;
        if (stage?.Instance.SeriesPosition != null) stage.Ticket = request.Ticket;
        var outcome = await request.WaitAsync(ResolveAsync(request.Token));
        if (request.IsCurrent && stage?.Deployment != null &&
            (outcome == BattleOutcome.Cancel) != (stage.State == null))
            throw new InvalidOperationException("选人取消与实际建场状态不符。");
        if (request.IsCurrent && stage?.Instance.SeriesPosition != null &&
            stage.State?.Decision?.Cause == Game.Core.Battle.BattleEndCause.Surrender)
            outcome = BattleOutcome.Surrender;
        else if (request.IsCurrent && stage?.State is { Objectives: not null } state)
        {
            // The screen's legacy bool cannot distinguish a draw, a timeout and a loss.
            var decision = state.Decision ?? throw new InvalidOperationException("特殊战斗尚未产生终局。");
            outcome = decision.Outcome.Kind switch
            {
                _ when decision.Cause == Game.Core.Battle.BattleEndCause.Surrender &&
                    battle.AvailableOutcomes.Contains(BattleOutcome.Surrender) => BattleOutcome.Surrender,
                Game.Core.Battle.BattleOutcomeKind.Draw when battle.AvailableOutcomes.Contains(BattleOutcome.Draw)
                    => BattleOutcome.Draw,
                Game.Core.Battle.BattleOutcomeKind.Timeout when battle.AvailableOutcomes.Contains(BattleOutcome.Timeout)
                    => BattleOutcome.Timeout,
                Game.Core.Battle.BattleOutcomeKind.Winner when decision.Outcome.WinningTeam == state.RuleSettings.PlayerTeam
                    => BattleOutcome.Win,
                _ => BattleOutcome.Lose
            };
        }
        if (request.IsCurrent && request.Complete(outcome.ToString()) && outcome != BattleOutcome.Cancel)
        {
            if (stage?.Instance.Entry.Rewards != null)
            {
                var board = stage.State ?? throw new InvalidOperationException("奖励场次没有建场。");
                if (outcome == BattleOutcome.Win && board.Decision != null &&
                    (board.Decision.Cause == Game.Core.Battle.BattleEndCause.Surrender ||
                     board.Decision.Outcome.WinningTeam != board.RuleSettings.PlayerTeam))
                    throw new InvalidOperationException("胜利回调与实际战果不符。");
                if (outcome == BattleOutcome.Win) stage.ConfirmVictory();
            }
            stage?.RecordReport(outcome);
        }
        return outcome;

        async ValueTask<BattleOutcome> ResolveAsync(CancellationToken token)
        {
            var reason = stage?.Deployment?.Problem;
            if (reason == null)
            {
                try { return await _externalHost.ResolveBattleAsync(battle, token); }
                catch (EncounterUnavailableException e) when (stage?.Instance.Entry.Parameters.Encounter != null)
                {
                    token.ThrowIfCancellationRequested();
                    reason = e.Message;
                }
            }
            await _externalHost.DialogueAsync(new DialogueContext(_session.Display.Ui("narrative.narrator"), reason), token);
            return BattleOutcome.Cancel;
        }
    }

    public ValueTask PlayEffectAsync(string effectId, CancellationToken cancellationToken) =>
        _externalHost.PlayEffectAsync(effectId, cancellationToken);

    public async ValueTask GameOverAsync(CancellationToken cancellationToken) =>
        await _session.SessionFlowService.EndAsync(StoryOutcome.Defeated, _externalHost, cancellationToken);
}
