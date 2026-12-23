using System.ServiceProcess;

namespace BackupAgent.Scheduling;

internal sealed class BackupService : ServiceBase
{
	public const string NameInWindows = "BackupAgent";
	private readonly CancellationTokenSource _stop = new();
	private Task? _worker;

	public BackupService()
	{
		ServiceName = NameInWindows;
		CanShutdown = true;
	}

	protected override void OnStart(string[] args) => _worker = Task.Run(ProcessTasks);

	private async Task ProcessTasks()
	{
		var store = TaskStore.SystemStore;
		while (!_stop.IsCancellationRequested)
		{
			try
			{
				if (store.RunNext(TimeProvider.System)) continue;
			}
			catch (Exception ex)
			{
				try
				{
					EventLog.WriteEntry($"Impossibile aggiornare la pianificazione. {ex.GetType().Name}",
						System.Diagnostics.EventLogEntryType.Error);
				}
				catch (Exception)
				{
					// Keep polling even when the Windows event log is unavailable.
				}
			}
			await Task.Delay(TimeSpan.FromSeconds(15), _stop.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
		}
	}

	protected override void OnStop()
	{
		_stop.Cancel();
		while (_worker is { IsCompleted: false })
		{
			RequestAdditionalTime(15000);
			_worker.Wait(10000);
		}
	}

	protected override void OnShutdown() => OnStop();
}
