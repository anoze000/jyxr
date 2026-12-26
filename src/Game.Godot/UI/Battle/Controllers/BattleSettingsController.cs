using Godot;

namespace Game.Godot.UI.Battle;

internal sealed class BattleSettingsController(
    BattleBoardView board,
    CanvasItem speedUpActive,
    CanvasItem autoBattleActive,
    Func<bool> isAutoBattleEnabled,
    Action<bool> setAutoBattleEnabled,
    Func<bool> isInsideTree,
    Action<string> appendLog)
{
    private const int MinSpeedMultiplier = 1;
    private const int MaxSpeedMultiplier = 5;
    private readonly double _initialTimeScale = Engine.TimeScale;
    private bool _speedUpEnabled;
    private int _speedMultiplier = 2;

    public void Load()
    {
        var settings = Game.UserSettings.Current;
        _speedUpEnabled = settings.BattleSpeedUp;
        _speedMultiplier = Math.Clamp(settings.BattleSpeedMultiplier, MinSpeedMultiplier, MaxSpeedMultiplier);
        board.ShowBaseBoard = settings.ShowBattleBoard;
        setAutoBattleEnabled(settings.AutoBattle);
        ApplyTimeScale();
        RefreshButtons();
    }

    public void ToggleSpeedUp()
    {
        _speedUpEnabled = !_speedUpEnabled;
        ApplyTimeScale();
        RefreshButtons();
        appendLog(_speedUpEnabled ? Game.Display.Ui("battle.speed_on") : Game.Display.Ui("battle.speed_off"));
    }

    public void PresentAutoBattle(bool enabled)
    {
        appendLog(enabled ? Game.Display.Ui("battle.auto_on") : Game.Display.Ui("battle.auto_off"));
        if (isInsideTree())
        {
            RefreshButtons();
        }
    }

    public void RefreshButtons()
    {
        if (!isInsideTree()) return;
        speedUpActive.Visible = _speedUpEnabled;
        autoBattleActive.Visible = isAutoBattleEnabled();
    }

    public void RestoreTimeScale() => Engine.TimeScale = _initialTimeScale;

    public void Save()
    {
        Game.UserSettings.Update(settings => settings with
        {
            AutoBattle = isAutoBattleEnabled(),
            BattleSpeedUp = _speedUpEnabled,
            BattleSpeedMultiplier = _speedMultiplier,
        });
    }

    private void ApplyTimeScale() =>
        Engine.TimeScale = _speedUpEnabled ? _initialTimeScale * _speedMultiplier : _initialTimeScale;
}
