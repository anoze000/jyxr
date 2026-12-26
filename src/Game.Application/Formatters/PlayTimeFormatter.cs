using Game.Core.Definitions;

namespace Game.Application;

public static class PlayTimeFormatter
{
    public static string FormatHoursAndMinutes(long totalSeconds, DataText display = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(totalSeconds);

        var totalMinutes = totalSeconds / 60;
        var hours = totalMinutes / 60;
        var minutes = totalMinutes % 60;
        return hours == 0
            ? display.Ui("clock.min", minutes)
            : display.Ui("clock.duration", hours, minutes);
    }
}
