using System.Globalization;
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
			StartTime.Text = DateTime.Now.AddMinutes(5).ToString("HH:mm", CultureInfo.InvariantCulture);
			Hint.Visibility = Visibility.Collapsed;
			Summary.Text = $"{settings.Database} → {settings.Folder}" +
				(settings.PublicKey == null ? "" : $" · Cifrato con {settings.PublicKey}");
		}
		Loaded += (_, _) => UpdateList();
	}

	private void UpdateList(Action? change = null)
	{
		Install.IsEnabled = Save.IsEnabled = Toggle.IsEnabled = Remove.IsEnabled = false;
		try
		{
			if (!TaskElevation.IsAdministrator())
			{
				ServiceState.Text = "Apri Backup Agent come amministratore per gestire il servizio e i task.";
				return;
			}
			var status = ServiceSetup.Status();
			var canStart = status is null or ServiceControllerStatus.Stopped;
			Install.IsEnabled = canStart;
			Install.Content = status == null ? "Installa e avvia servizio" : "Avvia servizio";
			Install.Visibility = status == ServiceControllerStatus.Running ? Visibility.Collapsed : Visibility.Visible;
			Save.Content = status == null ? "Installa e salva" : canStart ? "Avvia e salva" : "Salva task";
			Save.IsEnabled = canStart || status == ServiceControllerStatus.Running;
			if (status == null)
			{
				ServiceState.Text = "L’installazione copia Backup Agent in Program Files e avvia il servizio Windows.";
				return;
			}
			change?.Invoke();
			var id = (Tasks.SelectedItem as ScheduledBackup)?.Id;
			var items = _store.List();
			Tasks.ItemsSource = items;
			Tasks.SelectedItem = items.Find(task => task.Id == id) ?? items.FirstOrDefault();
			UpdateButtons();
			ServiceState.Text = status == ServiceControllerStatus.Running
				? $"Servizio attivo · {items.Count} task"
				: "Servizio inattivo. Premi Avvia servizio o aggiorna lo stato.";
		}
		catch (ArgumentException ex)
		{
			UpdateButtons();
			MessageBox.Show(this, ex.Message, Title);
		}
		catch (Exception)
		{
			ServiceState.Text = "Impossibile accedere ai task. Verifica installazione e permessi, poi premi Aggiorna.";
			Save.IsEnabled = Toggle.IsEnabled = Remove.IsEnabled = false;
		}
	}

	private async void StartService(object sender, RoutedEventArgs e) => await EnsureService();

	private async Task<bool> EnsureService()
	{
		IsEnabled = false;
		ServiceState.Text = "Preparazione e avvio del servizio in corso…";
		try
		{
			await Task.Run(ServiceSetup.InstallOrStart);
			UpdateList();
			return true;
		}
		catch (Exception ex)
		{
			UpdateList();
			ServiceState.Text = $"Impossibile avviare il servizio. {ex.GetBaseException().Message}";
			return false;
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

	private bool ReadTime(out TimeOnly time) => TimeOnly.TryParseExact(StartTime.Text.Trim(),
		"H:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

	private void PreviewTime(object sender, TextChangedEventArgs e)
	{
		Preview.Text = ReadTime(out var time)
			? "Primo avvio previsto il " + Schedule.First(DateTime.UtcNow, time, TimeZoneInfo.Local)
				.ToLocalTime().ToString("dd/MM/yyyy 'alle' HH:mm", CultureInfo.InvariantCulture)
			: "Inserisci l’ora in formato HH:mm, ad esempio 22:30.";
	}

	private async void AddTask(object sender, RoutedEventArgs e)
	{
		if (_settings == null) return;
		if (!ReadTime(out var time) || string.IsNullOrWhiteSpace(TaskName.Text))
		{
			MessageBox.Show(this, "Inserisci il nome e un’ora valida, ad esempio 22:30.", Title);
			return;
		}
		var factor = Unit.SelectedIndex switch { 0 => 1, 1 => 60, _ => 1440 };
		if (!int.TryParse(Amount.Text, out var value) || value < 1 || value > 525600 / factor)
		{
			MessageBox.Show(this, "Inserisci un intervallo intero da un minuto a 365 giorni.", Title);
			return;
		}
		var first = Schedule.First(DateTime.UtcNow, time, TimeZoneInfo.Local);
		if (Install.IsEnabled && !await EnsureService()) return;
		UpdateList(() =>
		{
			_store.Add(TaskName.Text, _settings, value * factor, first);
			Editor.Visibility = Visibility.Collapsed;
			Hint.Visibility = Visibility.Visible;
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
