using System.Text.RegularExpressions;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Definitions;

namespace Game.Application;

internal sealed class StoryTextInterpolator
{
    private const string HeroVariableName = "MALE";
    private const string FemaleVariableName = "FEMALE";
    private const string ZhenlongLevelVariableName = "ZHENLONG_LEVEL";
    private static readonly Regex PlaceholderPattern = new(@"\$([\p{L}_〇][\p{L}\d_〇]*)\$", RegexOptions.Compiled);

    private readonly GameSession _session;
    private readonly IExpressionVariableResolver _variables;

    public StoryTextInterpolator(GameSession session, IExpressionVariableResolver variables)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
        _variables = variables;
    }

    private GameState State => _session.State;

    public string Interpolate(string text, bool identity = false, DataText? display = null)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (text.Length == 0)
        {
            return text;
        }

        return PlaceholderPattern.Replace(text, match => ReplacePlaceholder(match, identity, display ?? _session.Display));
    }

    private string ReplacePlaceholder(Match match, bool identity, DataText display)
    {
        var variableName = match.Groups[1].Value;
        return TryResolvePlaceholder(variableName, identity, display, out var value)
            ? value
            : match.Value;
    }

    private bool TryResolvePlaceholder(string variableName, bool identity, DataText display, out string value)
    {
        switch (variableName)
        {
            case HeroVariableName:
                return TryResolveCharacterName(Party.HeroCharacterId, identity, display, out value);
            case FemaleVariableName:
                return TryResolveCharacterName(Party.HeroineCharacterId, identity, display, out value);
            case ZhenlongLevelVariableName:
                value = ((long)_session.Profile.ZhenlongqijuLevel + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                return true;
            default:
                if (ExpressionSymbol.IsIdentifierStart(variableName[0]) &&
                    variableName.All(ExpressionSymbol.IsIdentifierPart) &&
                    _variables.TryResolve(variableName, out var variable))
                {
                    value = variable.ToString();
                    return true;
                }
                value = string.Empty;
                return false;
        }
    }

    private bool TryResolveCharacterName(string characterId, bool identity, DataText display, out string value)
    {
        if (State.Party.TryGetCharacter(characterId, out var character) && character is not null)
        {
            value = identity ? character.Name : display.Name(character);
            return true;
        }

        if (_session.ContentRepository.TryGetCharacter(characterId, out var definition))
        {
            value = identity ? definition.Name : display.Name(definition);
            return true;
        }
        value = string.Empty;
        return false;
    }
}
