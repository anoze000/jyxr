using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Application;

public static class ClockFormatter
{
    private static readonly string[] ChineseDigits =
    [
        "零",
        "一",
        "二",
        "三",
        "四",
        "五",
        "六",
        "七",
        "八",
        "九",
    ];

    public static string FormatDateCn(ClockState clock) => FormatDate(clock, default);
    public static string FormatDateTimeCn(ClockState clock) => FormatDateTime(clock, default);
    public static string FormatLogPrefixCn(ClockState clock) => FormatLogPrefix(clock, default);
    public static string FormatTimeSlotCn(TimeSlot timeSlot) => FormatTimeSlot(timeSlot, default);

    public static string FormatDate(ClockState clock, DataText display)
    {
        ArgumentNullException.ThrowIfNull(clock);
        return display.Ui("clock.date", FormatPositiveInteger(clock.Year, display),
            FormatPositiveIntegerCn(clock.Month), FormatPositiveIntegerCn(clock.Day));
    }

    public static string FormatTimeSlot(TimeSlot slot, DataText display) =>
        display.Ui("clock.hour", slot.ToChineseBranch());

    public static string FormatDateTime(ClockState clock, DataText display) =>
        display.Ui("clock.date_time", FormatDate(clock, display), FormatTimeSlot(clock.TimeSlot, display));

    public static string FormatLogPrefix(ClockState clock, DataText display) =>
        display.Ui("clock.log", FormatDate(clock, display), FormatTimeSlot(clock.TimeSlot, display));

    public static string FormatPositiveIntegerCn(int value) => FormatPositiveInteger(value, default);

    public static string FormatPositiveInteger(int value, DataText display)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);

        var groups = new List<int>();
        var remaining = value;
        while (remaining > 0)
        {
            groups.Add(remaining % 10_000);
            remaining /= 10_000;
        }

        var result = string.Empty;
        var pendingZero = false;
        for (var i = groups.Count - 1; i >= 0; i--)
        {
            var group = groups[i];
            if (group == 0)
            {
                pendingZero = result.Length > 0;
                continue;
            }

            var isLeadingGroup = result.Length == 0;
            if (!isLeadingGroup && (pendingZero || group < 1_000))
            {
                result += ChineseDigits[0];
            }

            result += FormatIntegerGroupCn(group, isLeadingGroup);
            if (i > 0) result += display.Ui(i == 1 ? "clock.ten_thousand" : "clock.hundred_million");
            pendingZero = false;
        }

        return result;
    }

    private static string FormatIntegerGroupCn(int value, bool omitLeadingOneForTen)
    {
        var unitValues = new[] { 1_000, 100, 10, 1 };
        var unitTexts = new[] { "千", "百", "十", string.Empty };
        var result = string.Empty;
        var pendingZero = false;

        for (var i = 0; i < unitValues.Length; i++)
        {
            var unitValue = unitValues[i];
            var digit = value / unitValue % 10;
            if (digit == 0)
            {
                pendingZero = result.Length > 0;
                continue;
            }

            if (pendingZero)
            {
                result += ChineseDigits[0];
                pendingZero = false;
            }

            if (digit != 1 || unitValue != 10 || result.Length > 0 || !omitLeadingOneForTen)
            {
                result += ChineseDigits[digit];
            }

            result += unitTexts[i];
        }

        return result;
    }
}
