using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace BackupAgent;

public partial class MainWindow
{
	private Database? _database;
	private string? _destination;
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
			Message("Attendi la fine dell’operazione prima di chiudere.");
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
		Format.Text = Current switch
		{
			Engine.SqlServer => "BACPAC · Esporta schema e dati. Per una copia coerente sospendi le scritture. Non include il log né le impostazioni del server.",
			Engine.PostgreSql => "DUMP · Archivio PostgreSQL da ripristinare con pg_restore.",
			Engine.Sqlite => "SQLITE · Copia del database con verifica di integrità.",
			_ => "SQL · Schema e dati. Sospendi le modifiche allo schema e le scritture sulle tabelle non transazionali."
		};
		Message("Imposta la connessione per iniziare.");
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
		_destination = Folder.Text = picker.FolderName;
		Folder.ToolTip = _destination;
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
		State.Text = connected ? "●   Connesso" : "●   Disconnesso";
		State.Foreground = connected ? Brushes.DarkGreen : Brushes.SlateGray;
		Badge.Background = connected ? Brushes.Honeydew : new SolidColorBrush(Color.FromRgb(229, 235, 244));
		Refresh.IsEnabled = connected && !_busy;
		Start.IsEnabled = connected && !_busy && Names.SelectedItem != null && _destination != null;
		Empty.Visibility = Names.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
		Hint.Text = connected ? "Verifica i permessi o aggiorna l’elenco." : "Connettiti per vedere i database disponibili.";
		Progress.IsIndeterminate = _busy;
		Progress.Visibility = _busy ? Visibility.Visible : Visibility.Collapsed;
	}

	private void SelectionChangedHandler(object sender, SelectionChangedEventArgs e)
	{
		if (Names.SelectedItem != null)
			Message(_destination == null ? "Scegli la cartella di destinazione." : "Pronto per il backup.");
		UpdateControls();
	}

	private void Disconnect()
	{
		_database = null;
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
			var client = new Database(Current, Host.Text.Trim(), Port.Text.Trim(), Username.Text.Trim(),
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

	private async Task LoadNames(Database client)
	{
		try
		{
			_busy = true;
			UpdateControls();
			Message("Connessione in corso…");
			var names = await Task.Run(client.List);
			_database = client;
			Secret.Clear();
			Names.ItemsSource = names;
			Message($"Database disponibili: {names.Length}");
			if (names.Length == 1) Names.SelectedIndex = 0;
		}
		finally
		{
			_busy = false;
			UpdateControls();
		}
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
			if (_database is not { } client || _destination is not { } folder || Names.SelectedItem is not string name) return;
			_busy = true;
			UpdateControls();
			Message("Backup in corso… Attendi il completamento.");
			var path = await Task.Run(() => client.Backup(name, folder));
			Message("Backup completato.");
			MessageBox.Show(this, $"Backup completato in\n{path}", "Backup Agent", MessageBoxButton.OK, MessageBoxImage.Information);
		}
		catch (Exception ex)
		{
			Message(ex is IOException ? ex.Message : "Backup non riuscito. Controlla permessi, spazio disponibile e accesso al database.", true);
		}
		finally
		{
			_busy = false;
			UpdateControls();
		}
	}
}
