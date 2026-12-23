using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BackupAgent.Databases;
using Microsoft.Win32;

namespace BackupAgent;

public partial class MainWindow
{
	private IDatabase? _database;
	private string? _localFolder;
	private bool Direct => Current == Engine.SqlServer && SqlFormat.SelectedIndex == 2;
	private string? Destination => Direct ? ServerFolder.Text.Trim() : _localFolder;
	private bool _busy;
	private Engine Current => (Engine)Provider.SelectedIndex;

	[STAThread]
	public static void Main()
	{
		SQLitePCL.Batteries_V2.Init();
		new Application().Run(new MainWindow());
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

	private void ChangeEngine(object sender, SelectionChangedEventArgs e)
	{
		var sql = Current == Engine.SqlServer;
		var file = Current == Engine.Sqlite;
		HostLabel.Content = file ? "Percorso del file" : "Server";
		Host.Text = file ? "" : sql ? @".\SQLEXPRESS" : "localhost";
		ChooseFile.Visibility = file ? Visibility.Visible : Visibility.Collapsed;
		PortSection.Visibility = sql || file ? Visibility.Collapsed : Visibility.Visible;
		Port.Text = Current == Engine.PostgreSql ? "5432" : "3306";
		WindowsLogin.Visibility = Trust.Visibility = sql ? Visibility.Visible : Visibility.Collapsed;
		Trust.IsChecked = false;
		Username.Clear();
		ChangeLogin(sender, e);
		SqlFormat.Visibility = sql ? Visibility.Visible : Visibility.Collapsed;
		ChangeFormat(sender, e);
		Message("Imposta la connessione per iniziare.");
	}

	private void ChangeFormat(object sender, SelectionChangedEventArgs e)
	{
		if (ServerFolder == null) return;
		ServerFolder.Visibility = Direct ? Visibility.Visible : Visibility.Collapsed;
		Folder.Visibility = Direct ? Visibility.Collapsed : Visibility.Visible;
		Format.Text = Current switch
		{
			Engine.SqlServer when Direct => "BAK · Indica una cartella scrivibile da SQL Server sul server o in rete. Sfoglia mostra le cartelle di questo PC.",
			Engine.SqlServer when SqlFormat.SelectedIndex == 0 => "BAK · SQL Server crea e verifica il backup nella cartella predefinita. L’app lo sposta nella cartella scelta con Sfoglia.",
			Engine.SqlServer => "BACPAC · Esporta schema e dati. Per una copia coerente sospendi le scritture. Non include il log né le impostazioni del server.",
			Engine.PostgreSql => "DUMP · Archivio PostgreSQL da ripristinare con pg_restore.",
			Engine.Sqlite => "SQLITE · Copia del database con verifica di integrità.",
			_ => "SQL · Schema e dati. Sospendi le modifiche allo schema e le scritture sulle tabelle non transazionali."
		};
		SelectionChangedHandler(sender, e);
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
		if (Direct) ServerFolder.Text = picker.FolderName;
		else Folder.ToolTip = _localFolder = Folder.Text = picker.FolderName;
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
		Browse.IsEnabled = Names.IsEnabled = Connect.IsEnabled = !_busy;
		Connect.Content = connected ? "Disconnetti" : "Connetti";
		State.Text = connected ? "●   Connesso" : _busy ? "●   Connessione…" : "●   Disconnesso";
		State.Foreground = connected ? Brushes.DarkGreen : Brushes.SlateGray;
		Badge.Background = connected ? Brushes.Honeydew : new SolidColorBrush(Color.FromRgb(229, 235, 244));
		Refresh.IsEnabled = connected && !_busy;
		SqlFormat.IsEnabled = ServerFolder.IsEnabled = !_busy;
		Start.IsEnabled = connected && !_busy && Names.SelectedItem != null && !string.IsNullOrWhiteSpace(Destination);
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
			var client = DatabaseFactory.Create(Current, Host.Text.Trim(), Port.Text.Trim(), Username.Text.Trim(),
				Secret.Password, WindowsLogin.IsChecked == true, Trust.IsChecked == true);
			await LoadNames(client);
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
		var stage = "Preparazione…";
		var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
		timer.Tick += (_, _) => Message($"{elapsed.Elapsed:hh\\:mm\\:ss} · {Volatile.Read(ref stage)}");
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

	private async void Save(object sender, RoutedEventArgs e)
	{
		try
		{
			if (_database is not { } client || Destination is not { } folder || Names.SelectedItem is not string name) return;
			if (client is SqlServerDatabase sql)
				sql.Format = Direct ? SqlBackupFormat.ServerBak :
					SqlFormat.SelectedIndex == 0 ? SqlBackupFormat.Bak : SqlBackupFormat.Bacpac;
			var path = await RunOperation(report => client.Backup(name, folder, report));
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
