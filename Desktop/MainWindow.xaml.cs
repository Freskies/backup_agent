using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BackupAgent.Databases;
using BackupAgent.Encryption;
using BackupAgent.Scheduling;
using System.ServiceProcess;
using Microsoft.Win32;

namespace BackupAgent;

public partial class MainWindow
{
	private IDatabase? _database;
	private ConnectionSettings? _connection;
	private string? _localFolder;
	private bool Direct => Current == Engine.SqlServer && SqlFormat.SelectedIndex == 2;
	private string? Destination => Direct ? ServerFolder.Text.Trim() : _localFolder;
	private bool _busy;
	private CancellationTokenSource? _search;
	private Engine Current => (Engine)Provider.SelectedIndex;

	[STAThread]
	public static void Main(string[] args)
	{
		SQLitePCL.Batteries_V2.Init();
		switch (args)
		{
			case ["--service"]:
				ServiceBase.Run(new BackupService());
				return;
			case [TaskElevation.Argument, ..] when !TaskElevation.IsAdministrator():
				MessageBox.Show("Servono i privilegi di amministratore per gestire i task.", "Backup Agent");
				return;
			case [TaskElevation.Argument, ..]:
			{
				BackupSettings? settings;
				try
				{
					settings = args switch
					{
						[_, var token] => TaskElevation.ReceiveAsync(token).GetAwaiter().GetResult(),
						[_] => null,
						_ => throw new ArgumentException("Expected at most one task elevation token.", nameof(args))
					};
				}
				catch (Exception)
				{
					MessageBox.Show("Impossibile ricevere la configurazione. Premi di nuovo Pianifica.", "Backup Agent");
					return;
				}
				new Application().Run(new TasksWindow(null, settings));
				return;
			}
			default:
				new Application().Run(new MainWindow());
				break;
		}
	}

	public MainWindow()
	{
		InitializeComponent();
		Provider.SelectedIndex = 0;
		Closing += (_, e) =>
		{
			if (!_busy) return;
			e.Cancel = true;
		};
	}

	private async void ChangeEngine(object sender, SelectionChangedEventArgs e)
	{
		try
		{
			var sql = Current == Engine.SqlServer;
			var file = Current == Engine.Sqlite;
			HostLabel.Content = file ? "Percorso del file" : "Server";
			Host.Text = "";
			ChooseFile.Visibility = file ? Visibility.Visible : Visibility.Collapsed;
			PortSection.Visibility = sql || file ? Visibility.Collapsed : Visibility.Visible;
			Port.Text = Current == Engine.PostgreSql ? "5432" : "3306";
			WindowsLogin.Visibility = Trust.Visibility = sql ? Visibility.Visible : Visibility.Collapsed;
			Trust.IsChecked = false;
			Username.Clear();
			ChangeLogin(sender, e);
			SqlFormat.Visibility = sql ? Visibility.Visible : Visibility.Collapsed;
			ChangeFormat(sender, e);
			await FindInstancesAsync();
		}
		catch (Exception)
		{
			Message("Impossibile aggiornare la configurazione. Seleziona di nuovo il motore o inserisci il server a mano.");
		}
	}

	private async Task FindInstancesAsync()
	{
		if (_search is { } previous)
		{
			await previous.CancelAsync();
			if (_search != previous) return;
			_search = null;
		}
		Host.ItemsSource = null;
		var engine = Current;
		if (engine == Engine.Sqlite)
		{
			Message("Imposta la connessione per iniziare.");
			return;
		}
		var token = (_search = new CancellationTokenSource()).Token;
		var found = new List<string>();
		Message("Ricerca delle istanze in corso…");
		try
		{
			if (engine == Engine.SqlServer)
			{
				found.AddRange(await Task.Run(InstanceDiscovery.FindSqlServerLocal, token));
				var partial = found.ToArray();
				await Dispatcher.InvokeAsync(() => ShowInstances(partial, "Ricerca in rete in corso…", token));
				var network = await InstanceDiscovery.FindSqlServerNetworkAsync(token);
				found.AddRange(network.Where(host => !found.Contains(host, StringComparer.OrdinalIgnoreCase)));
			}
			else
			{
				found.AddRange(await InstanceDiscovery.FindServerAsync(engine, token));
			}
		}
		catch (OperationCanceledException)
		{
			return;
		}
		catch (Exception)
		{
			// An unexpected failure only means fewer results: the server can still be typed by hand.
		}
		var result = found.ToArray();
		await Dispatcher.InvokeAsync(() => ShowInstances(result, null, token));
	}

	private void ShowInstances(string[] found, string? pending, CancellationToken token)
	{
		if (token.IsCancellationRequested) return;
		var typed = Host.Text;
		Host.ItemsSource = found;
		Host.Text = string.IsNullOrWhiteSpace(typed) && found.Length > 0 ? found[0] : typed;
		if (_busy || _database != null) return;
		Message(pending ?? (found.Length == 0
			? "Nessuna istanza trovata. Inserisci il server a mano."
			: $"Istanze trovate: {found.Length}. Scegli il server o inserisci un indirizzo."));
	}

	private void ChangeEncryption(object sender, RoutedEventArgs e) => UpdateFormat();

	private void ChangeFormat(object sender, SelectionChangedEventArgs e) => UpdateFormat();

	private void UpdateFormat()
	{
		if (ServerFolder == null) return;
		ServerFolder.Visibility = Direct ? Visibility.Visible : Visibility.Collapsed;
		Folder.Visibility = Direct ? Visibility.Collapsed : Visibility.Visible;
		Format.Text = Current switch
		{
			Engine.SqlServer when Direct && Encrypt.IsChecked == true => "Con un percorso sul server la cifratura non è disponibile. Scegli Backup con trasferimento locale o Schema e dati.",
			Engine.SqlServer when Direct => "BAK · Inserisci il percorso sul server o in rete. SQL Server deve poter scrivere nella cartella.",
			Engine.SqlServer when SqlFormat.SelectedIndex == 0 => "BAK · SQL Server crea e verifica il backup nella cartella predefinita. L’app lo sposta nella cartella scelta con Sfoglia.",
			Engine.SqlServer => "BACPAC · Esporta schema e dati. Per una copia coerente sospendi le scritture. Non include il log né le impostazioni del server.",
			Engine.PostgreSql => "DUMP · Archivio PostgreSQL da ripristinare con pg_restore.",
			Engine.Sqlite => "SQLITE · Copia del database con verifica di integrità.",
			_ => "SQL · Schema e dati. Sospendi le modifiche allo schema e le scritture sulle tabelle non transazionali."
		};
		if (Names.SelectedItem != null) UpdateDestinationMessage();
		UpdateControls();
	}

	private void ChangeServerFolder(object sender, TextChangedEventArgs e)
	{
		if (Names.SelectedItem != null) UpdateDestinationMessage();
		UpdateControls();
	}

	private void ChangeLogin(object sender, RoutedEventArgs e)
	{
		Secret.Clear();
		Credentials.Visibility = Current == Engine.Sqlite || Current == Engine.SqlServer && WindowsLogin.IsChecked == true
			? Visibility.Collapsed : Visibility.Visible;
	}

	private void PickFile(object sender, RoutedEventArgs e)
	{
		var picker = new OpenFileDialog { Title = "Scegli un database SQLite", Filter = "Database SQLite|*.db;*.sqlite;*.sqlite3|Tutti i file|*.*" };
		if (picker.ShowDialog(this) == true) Host.Text = picker.FileName;
	}

	private void PickFolder(object sender, RoutedEventArgs e)
	{
		var picker = new OpenFolderDialog { Title = "Scegli dove salvare il backup" };
		if (picker.ShowDialog(this) != true) return;
		Folder.ToolTip = _localFolder = Folder.Text = picker.FolderName;
		if (Names.SelectedItem != null) Message("Pronto per il backup.");
		UpdateControls();
	}

	private void Message(string text, bool error = false)
	{
		Status.Text = text;
		Status.ToolTip = text;
		Status.Foreground = error ? Brushes.Firebrick : Brushes.DarkSlateGray;
	}

	private void UpdateControls()
	{
		var connected = _database != null;
		Settings.IsEnabled = !_busy && !connected;
		Browse.IsEnabled = !_busy && !Direct;
		Names.IsEnabled = Connect.IsEnabled = !_busy;
		Connect.Content = connected ? "Disconnetti" : "Connetti";
		State.Text = connected ? "●   Connesso" : _busy ? "●   Connessione" : "●   Disconnesso";
		State.Foreground = connected ? Brushes.DarkGreen : Brushes.SlateGray;
		Badge.Background = connected ? Brushes.Honeydew : new SolidColorBrush(Color.FromRgb(229, 235, 244));
		Refresh.IsEnabled = connected && !_busy;
		SqlFormat.IsEnabled = ServerFolder.IsEnabled = !_busy;
		Tools.IsEnabled = EncryptionTools.IsEnabled = !_busy;
		Start.Content = Encrypt.IsChecked == true ? "Crea backup cifrato" : "Crea backup";
		Plan.IsEnabled = Start.IsEnabled = connected && !_busy && Names.SelectedItem != null && !string.IsNullOrWhiteSpace(Destination)
			&& !(Direct && Encrypt.IsChecked == true);
		Empty.Visibility = Names.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
		Hint.Text = connected ? "Verifica i permessi o aggiorna l’elenco." : "Connettiti per vedere i database disponibili.";
		Progress.IsIndeterminate = _busy;
		Progress.Visibility = _busy ? Visibility.Visible : Visibility.Collapsed;
	}

	private void SelectionChangedHandler(object sender, SelectionChangedEventArgs e)
	{
		if (Names.SelectedItem != null) UpdateDestinationMessage();
		UpdateControls();
	}

	private void UpdateDestinationMessage() =>
		Message(string.IsNullOrWhiteSpace(Destination) ? "Scegli la cartella di destinazione." : "Pronto per il backup.");

	private void Disconnect()
	{
		_database = null;
		_connection = null;
		ServerFolder.Clear();
		Secret.Clear();
		Names.ItemsSource = null;
		UpdateControls();
	}

	private async void ToggleConnection(object sender, RoutedEventArgs e)
	{
		try
		{
			if (_database != null)
			{
				Disconnect();
				Message("Connessione chiusa.");
				return;
			}
			if (string.IsNullOrWhiteSpace(Host.Text) ||
				Credentials.IsVisible && string.IsNullOrWhiteSpace(Username.Text) ||
				PortSection.IsVisible && (!ushort.TryParse(Port.Text, out var port) || port == 0))
			{
				Message("Controlla i campi della connessione e la porta.", true);
				return;
			}
			_connection = new ConnectionSettings(Current, Host.Text.Trim(), Port.Text.Trim(), Username.Text.Trim(),
				Secret.Password, Current == Engine.SqlServer && WindowsLogin.IsChecked == true, Trust.IsChecked == true);
			await LoadNames(_connection.Connect());
		}
		catch (Exception ex)
		{
			HandleConnectionError(ex);
		}
	}

	private async void Reload(object sender, RoutedEventArgs e)
	{
		try
		{
			if (_database != null) await LoadNames(_database);
		}
		catch (Exception ex)
		{
			HandleConnectionError(ex);
		}
	}

	private async Task<T> RunOperation<T>(Func<Action<string>, T> operation)
	{
		var elapsed = Stopwatch.StartNew();
		var stage = "Preparazione";
		var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
		timer.Tick += (_, _) => Message($@"{elapsed.Elapsed:hh\:mm\:ss} · {Volatile.Read(ref stage)}");
		try
		{
			_busy = true;
			UpdateControls();
			Message(stage);
			timer.Start();
			return await Task.Run(() => operation(text => Volatile.Write(ref stage, text)));
		}
		finally
		{
			timer.Stop();
			_busy = false;
			UpdateControls();
		}
	}

	private async Task LoadNames(IDatabase client)
	{
		var names = await RunOperation(client.List);
		_database = client;
		Secret.Clear();
		Names.ItemsSource = names;
		Message($"Database disponibili: {names.Length}");
		if (names.Length == 1) Names.SelectedIndex = 0;
		UpdateControls();
	}

	private void HandleConnectionError(Exception ex)
	{
		Disconnect();
		Message(ex is IOException ? ex.Message : Current == Engine.Sqlite
			? "File SQLite non valido o non accessibile."
			: "Connessione non riuscita. Controlla server, credenziali e certificato.", true);
	}

	private async void GenerateKeys(object sender, RoutedEventArgs e)
	{
		try
		{
			var picker = new SaveFileDialog
			{
				Title = "Salva la nuova chiave privata", Filter = "Chiave privata|*.pem",
				FileName = "cliente.pem", OverwritePrompt = false
			};
			if (picker.ShowDialog(this) != true || new KeyPasswordWindow(this, true).Prompt() is not { } password) return;
			var privatePath = picker.FileName;
			var publicPath = await RunOperation(report =>
			{
				report("Generazione delle chiavi");
				return BackupEncryption.GenerateKeys(privatePath, password);
			});
			Message("Chiavi generate.");
			MessageBox.Show(this, $"Chiave privata da custodire\n{picker.FileName}\n\nChiave pubblica da usare per i backup\n{publicPath}", "Backup Agent");
		}
		catch (Exception)
		{
			Message("Impossibile salvare le chiavi. Scegli un nome nuovo e una cartella scrivibile.", true);
		}
	}

	private async void DecryptBackup(object sender, RoutedEventArgs e)
	{
		try
		{
			var source = new OpenFileDialog { Title = "Scegli il backup cifrato", Filter = "Backup cifrato|*.enc" };
			var key = new OpenFileDialog { Title = "Scegli la chiave privata", Filter = "Chiave privata|*.pem" };
			if (source.ShowDialog(this) != true || key.ShowDialog(this) != true) return;
			var sourcePath = source.FileName;
			var privatePath = key.FileName;
			var output = new SaveFileDialog
			{
				Title = "Salva il backup in chiaro con un nome nuovo",
				FileName = Path.GetFileNameWithoutExtension(sourcePath), OverwritePrompt = false
			};
			if (output.ShowDialog(this) != true || new KeyPasswordWindow(this, false).Prompt() is not { } password) return;
			var destination = output.FileName;
			var path = await RunOperation(report =>
			{
				report("Decifratura del backup");
				BackupEncryption.Decrypt(sourcePath, destination, privatePath, password);
				return destination;
			});
			Message("Backup decifrato.");
			MessageBox.Show(this, $"Backup in chiaro salvato in\n{path}", "Backup Agent");
		}
		catch (Exception ex)
		{
			Message(ex is IOException ? ex.Message : "Decifratura non riuscita. Controlla i permessi e lo spazio disponibile.", true);
		}
	}

	private async void ShowTasks(object sender, RoutedEventArgs e)
	{
		try
		{
			await OpenTasksAsync(null);
		}
		catch (Exception)
		{
			Message("Impossibile aprire la pianificazione con i privilegi di amministratore.", true);
		}
	}

	private async void Schedule(object sender, RoutedEventArgs e)
	{
		try
		{
			if (ReadSettings() is { } settings) await OpenTasksAsync(settings);
		}
		catch (Exception)
		{
			Message("Impossibile avviare la pianificazione. Verifica le impostazioni del backup e i privilegi di amministratore.", true);
		}
	}

	private async Task OpenTasksAsync(BackupSettings? settings)
	{
		try
		{
			if (TaskElevation.IsAdministrator())
			{
				new TasksWindow(this, settings).ShowDialog();
				return;
			}

			IsEnabled = false;
			if (!await TaskElevation.LaunchAsync(settings, Process.Start))
				Message("Richiesta di amministratore annullata.");
		}
		finally
		{
			IsEnabled = true;
		}
	}

	private BackupSettings? ReadSettings()
	{
		if (_connection == null || Destination is not { } folder || Names.SelectedItem is not string name) return null;
		string? publicPath = null;
		if (Encrypt.IsChecked != true)
			return new BackupSettings(_connection, name, folder, (SqlBackupFormat)SqlFormat.SelectedIndex, publicPath);
		var picker = new OpenFileDialog { Title = "Scegli la chiave pubblica del cliente", Filter = "Chiave pubblica|*.pem" };
		if (picker.ShowDialog(this) != true) return null;
		publicPath = picker.FileName;
		return new BackupSettings(_connection, name, folder, (SqlBackupFormat)SqlFormat.SelectedIndex, publicPath);
	}

	private async void Save(object sender, RoutedEventArgs e)
	{
		try
		{
			if (ReadSettings() is not { } settings) return;
			var path = await RunOperation(settings.Run);
			Message("Backup completato.");
			var location = Direct ? "Backup verificato sul server" : "Backup completato in";
			MessageBox.Show(this, $"{location}\n{path}", "Backup Agent", MessageBoxButton.OK, MessageBoxImage.Information);
		}
		catch (Exception ex)
		{
			Message(ex is IOException ? ex.Message : "Backup non riuscito. Controlla permessi, spazio disponibile e accesso al database.", true);
		}
	}
}
