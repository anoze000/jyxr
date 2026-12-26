using Game.Core.Definitions;
using Game.Presentation.Battle;

namespace Game.Godot.UI.Battle;

internal sealed class BattleSurrenderCoordinator(
	Func<BattleFlowStateMachine?> getFlow,
	Func<BattleFlowContext?> getContext,
	Action<Exception> reportFailure) : IDisposable
{
	private readonly CancellationTokenSource _cancellation = new();
	private bool _isConfirming;
	internal bool IsConfirming => _isConfirming;
	private bool _disposed;

	public void Request()
	{
		var flow = getFlow();
		if (_disposed || _cancellation.IsCancellationRequested || flow is null || flow.IsBattleEnded ||
			getContext()?.State.CanSurrender != true || getContext()?.IsSurrenderRequested == true || _isConfirming)
		{
			return;
		}

		_ = ConfirmAsync();
	}

	public void Cancel()
	{
		if (!_disposed) _cancellation.Cancel();
	}

	public void Dispose()
	{
		if (_disposed) return;
		_disposed = true;
		_cancellation.Cancel();
		_cancellation.Dispose();
	}

	private async Task ConfirmAsync()
	{
		_isConfirming = true;
		var pendingFlow = getFlow();
		var owner = Game.CaptureOwner();
		var token = _cancellation.Token;
		try
		{
			var confirmed = await UIRoot.Instance.ShowConfirmAsync(
				getContext()?.State.Objectives?.Surrender == SurrenderPolicy.Draw
					? Game.Display.Ui("battle.confirm_draw")
					: Game.Display.Ui("battle.confirm_loss"),
				cancellationToken: token);
			if (confirmed && !token.IsCancellationRequested && owner.IsCurrent &&
				getFlow() is { IsBattleEnded: false } flow && ReferenceEquals(flow, pendingFlow) &&
				getContext()?.IsSurrenderRequested != true)
			{
				await flow.DispatchAsync(new BattleUiIntent.Surrender());
			}
		}
		catch (OperationCanceledException) when (token.IsCancellationRequested)
		{
		}
		catch (Exception exception)
		{
			reportFailure(exception);
		}
		finally
		{
			_isConfirming = false;
		}
	}
}
