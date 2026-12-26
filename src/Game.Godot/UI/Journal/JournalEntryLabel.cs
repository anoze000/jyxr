using Game.Application;
using Game.Core.Model;
using Godot;

namespace Game.Godot.UI;

public partial class JournalEntryLabel : Label
{
    public void Setup(JournalEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        Text = $"{ClockFormatter.FormatLogPrefix(ClockState.Restore(entry.Timestamp), Game.Display)}，{entry.Text}";
    }
}
