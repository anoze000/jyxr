using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Application;

public static class GameDifficultyFormatter
{
    public static string FormatNameCn(GameDifficulty difficulty, DataText display = default) => difficulty switch
    {
        GameDifficulty.Normal => display.Ui("mode.normal"),
        GameDifficulty.Hard => display.Ui("mode.hard"),
        GameDifficulty.Crazy => display.Ui("mode.crazy"),
        _ => throw new InvalidOperationException($"Unsupported difficulty: {difficulty}"),
    };
}
