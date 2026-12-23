using System.ServiceProcess;
using System.Windows;
using System.Windows.Controls;

namespace BackupAgent.Scheduling;

internal partial class TasksWindow
{
	private readonly TaskStore _store = TaskStore.SystemStore;
	private readonly BackupSettings? _settings;

	public TasksWindow(Window? owner, BackupSettings? settings)
	{
		InitializeComponent();
		if (owner == null) WindowStartupLocation = WindowStartupLocation.CenterScreen;
		else Owner = owner;
		_settings = settings;
		if (settings == null) Editor.Visibility = Visibility.Collapsed;
		else
		{
			TaskName.Text = settings.Database;
			Summary.Text = $"{settings.Database} → {settings.Folder}" +
				(settings.PublicKey == null ? "" : $" · Cifrato con {settings.PublicKey}");
		}
		Loaded += (_, _) => UpdateList();
	}

	private void UpdateList(Action? change = null)
	{
		Install.IsEnabled = Editor.IsEnabled = Toggle.IsEnabled = Remove.IsEnabled = false;
		try
		{
			if (!TaskElevation.IsAdministrator())
			{
				ServiceState.Text = "Apri Backup Agent come amministratore per gestire il servizio e i task.";
				return;
			}
			var status = ServiceSetup.Status();
			Install.IsEnabled = status is null or ServiceControllerStatus.Stopped;
			Install.Content = status == null ? "Installa e avvia servizio" : "Avvia servizio";
			if (status == null)
			{
				ServiceState.Text = "Installa il servizio per pianificare i backup anche con l’app chiusa.";
				return;
			}
			Editor.IsEnabled = true;
			change?.Invoke();
			var id = (Tasks.SelectedItem as ScheduledBackup)?.Id;
			var items = _store.List();
			Tasks.ItemsSource = items;
			Tasks.SelectedItem = items.Find(task => task.Id == id) ?? items.FirstOrDefault();
			UpdateButtons();
			ServiceState.Text = status == ServiceControllerStatus.Running
				? $"Servizio attivo · {items.Count} task"
				: "Servizio inattivo. Avvia BackupAgent da Servizi di Windows.";
		}
		catch (ArgumentException ex)
		{
			UpdateButtons();
			MessageBox.Show(this, ex.Message, Title);
		}
		catch (Exception)
		{
			ServiceState.Text = "Impossibile accedere ai task. Verifica installazione e permessi, poi premi Aggiorna.";
			Editor.IsEnabled = Toggle.IsEnabled = Remove.IsEnabled = false;
		}
	}

	private async void StartService(object sender, RoutedEventArgs e)
	{
		IsEnabled = false;
		try
		{
			await Task.Run(ServiceSetup.InstallOrStart);
			UpdateList();
		}
		catch (Exception ex)
		{
			ServiceState.Text = ex is System.IO.IOException ? ex.Message :
				"Avvio non riuscito. Controlla i permessi e il registro eventi di Windows.";
		}
		finally
		{
			IsEnabled = true;
		}
	}

	private void RefreshList(object sender, RoutedEventArgs e) => UpdateList();

	private void SelectTask(object sender, SelectionChangedEventArgs e) => UpdateButtons();

	private void UpdateButtons()
	{
		Toggle.IsEnabled = Remove.IsEnabled = Tasks.SelectedItem != null;
		Toggle.Content = Tasks.SelectedItem is ScheduledBackup { Enabled: false } ? "Riprendi" : "Pausa";
	}

	private void AddTask(object sender, RoutedEventArgs e)
	{
		if (_settings == null) return;
		var factor = Unit.SelectedIndex switch { 0 => 1, 1 => 60, _ => 1440 };
		if (!int.TryParse(Amount.Text, out var value) || value < 1 || value > 525600 / factor)
		{
			MessageBox.Show(this, "Inserisci un intervallo intero da un minuto a 365 giorni.", Title);
			return;
		}
		UpdateList(() =>
		{
			_store.Add(TaskName.Text, _settings, value * factor, DateTime.UtcNow);
			Editor.Visibility = Visibility.Collapsed;
		});
	}

	private void ToggleTask(object sender, RoutedEventArgs e)
	{
		if (Tasks.SelectedItem is ScheduledBackup task)
			UpdateList(() => _store.SetEnabled(task.Id, !task.Enabled));
	}

	private void RemoveTask(object sender, RoutedEventArgs e)
	{
		if (Tasks.SelectedItem is ScheduledBackup task &&
			MessageBox.Show(this, $"Eliminare il task «{task.Name}»? I backup già creati saranno conservati.",
				Title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
			UpdateList(() => _store.Delete(task.Id));
	}
}
