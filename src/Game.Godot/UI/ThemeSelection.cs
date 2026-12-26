using Game.Application;
using Game.Application.Mods;
using Game.Content.Themes;

namespace Game.Godot.UI;

public enum ThemeChange { Applied, RestartRequired, Unchanged, OnLaunch }

internal sealed class ThemePreviewChangedException() : InvalidOperationException("主题文件已变化，请核对新预览。");

// Created against an unpublished candidate. Only the active owner may save or repaint.
public sealed class ThemeSelection
{
	private static readonly string ProcessToken = Guid.NewGuid().ToString("N");
	private readonly LauncherSettingsStore _store;
	private readonly Func<ThemeChoices> _read;
	private ThemeRuntime? _runtime;
	private Action? _reflow;
	private bool _confirm, _changing;
	private bool _retired;
	internal bool Planning { get; }
	public string? GameId { get; }
	public ThemeChoices Choices { get; private set; }
	public ThemeOffer Effective { get; private set; }
	public ThemePreference Preference { get; private set; }
	public string? Rejected { get; private set; }
	public string? Pending => Preference.Pending;
	public bool RestartRequired => Pending != null && !_confirm && Preference.RestartAfter == ProcessToken &&
		(Pending == ThemePreference.Follow || Choices.CanSelect(Pending));

	internal ThemeSelection(string? game, LauncherSettingsStore store, ThemePreferences? saved,
		Func<ThemeChoices> read, string? preview = null, bool planning = false)
	{
		_store = store;
		GameId = game;
		Planning = planning;
		_read = read;
		Choices = read();
		Preference = saved?.For(game) ?? new();
		var decision = Choices.Resolve(Preference.Selected);
		Effective = decision.Effective;
		Rejected = decision.Rejected;
		if (preview != null && Choices.Available.FirstOrDefault(t => t.Layout == preview && Choices.CanSelect(t.Key)) is { } page)
		{
			Effective = page;
			return;
		}
		if (Pending is not { } key) return;
		if (key != ThemePreference.Follow && !Choices.CanSelect(key)) { Rejected = key; return; }
		if (Planning || Preference.RestartAfter == ProcessToken) return;
		var next = Choices.Resolve(Preference.Confirm().Selected);
		Effective = next.Effective;
		Rejected = next.Rejected;
		_confirm = true;
	}

	internal void Activate(ThemeRuntime runtime, Action? reflow = null)
	{
		_runtime = runtime;
		_reflow = reflow;
		if (Effective.Style is { } style) runtime.Apply(style);
		else runtime.Reset();
	}

	// Called only after the new game, pages and event bindings have been published.
	internal void Published(IDiagnosticLogger logger)
	{
		if (Rejected != null) logger.Warning($"主题 {Rejected} 不可用或不在许可范围，当前为 {Effective.Key}。");
		if (!_confirm) return;
		try { Save(Preference.Confirm()); }
		catch (Exception error) { logger.Warning($"主题已生效，未能确认偏好：{error.Message}"); }
	}

	internal void Retire() { _retired = true; _runtime = null; _reflow = null; }

	public void Refresh()
	{
		RequireActive();
		Choices = _read();
	}

	public ThemeChange Restore() => Change(null);
	public ThemeChange Select(string key) => Change(key ?? throw new ArgumentNullException(nameof(key)));

	public void CancelPending()
	{
		RequireActive();
		if (Pending == null) return;
		Save(new(Preference.Selected));
		Rejected = Choices.Resolve(Preference.Selected).Rejected;
	}

	private void RequireActive()
	{
		if (_retired || !Planning && _runtime == null || _changing) throw new InvalidOperationException("主题选择已失效或正在切换。");
	}

	private ThemeChange Change(string? key)
	{
		var shown = key == null ? null : Choices.Find(key);
		Refresh();
		var target = key == null ? Choices.Resolve(null).Effective : Choices.Require(key);
		if (shown?.Style is { } oldStyle && target.Style?.Document.GetRawText() != oldStyle.Document.GetRawText())
			throw new ThemePreviewChangedException();
		if (Planning)
		{
			// No game is published here. Confirm structural changes only after a real launch.
			if (Effective.Key != target.Key && (Effective.Layout != null || target.Layout != null))
			{
				Save(new(Preference.Selected, key ?? ThemePreference.Follow, RestartRequired ? ProcessToken : null));
				Rejected = null;
				return RestartRequired ? ThemeChange.RestartRequired : ThemeChange.OnLaunch;
			}
			Save(new(key));
			Effective = target;
			Rejected = null;
			return ThemeChange.OnLaunch;
		}
		if (Effective.Key != target.Key && (Effective.Layout != null || target.Layout != null))
		{
			Save(new(Preference.Selected, key ?? ThemePreference.Follow, ProcessToken));
			Rejected = null;
			return ThemeChange.RestartRequired;
		}
		var next = new ThemePreference(key);
		var runtime = _runtime!;
		long before = runtime.Revision;
		_changing = true;
		try
		{
			if (target.Style is { } theme) runtime.Apply(theme);
			else runtime.Reset();
			Save(next);
		}
		catch
		{
			if (runtime.Revision != before)
			{
				if (Effective.Style is { } old) runtime.Apply(old);
				else runtime.Reset();
			}
			throw;
		}
		finally { _changing = false; }

		Effective = target;
		Rejected = null;
		if (runtime.Revision == before) return ThemeChange.Unchanged;
		runtime.CancelHeld();
		_reflow?.Invoke();
		return ThemeChange.Applied;
	}

	private void Save(ThemePreference next)
	{
		var current = _store.LoadForUpdate();
		var all = current.Themes ?? new();
		if (all.For(GameId) != Preference) throw new InvalidOperationException("主题偏好已更改，请重新打开。");
		if (next == Preference) return;
		_store.Save(current with { Themes = all.With(GameId, next) });
		Preference = next;
		_confirm = false;
	}
}
