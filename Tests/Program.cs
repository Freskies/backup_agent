using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BackupAgent.Databases;
using BackupAgent.Encryption;
using BackupAgent.Scheduling;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.SqlServer.Dac;

namespace BackupAgent.Tests;

internal static class Program
{
	private static async Task CheckDiscovery()
	{
		var window = new MainWindow();
		if (window.Host.Text.Length != 0) throw new Exception("Unexpected default server");
		window.Close();
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
		var local = InstanceDiscovery.FindSqlServerLocal();
		if (local.Any(host => host != "localhost" && !host.StartsWith(@".\", StringComparison.Ordinal)))
			throw new Exception("Unexpected local SQL Server host format");
		foreach (var engine in new[] { Engine.PostgreSql, Engine.MySql, Engine.MariaDb })
			if (await InstanceDiscovery.FindServerAsync(engine, timeout.Token) is { Length: > 0 } hosts && hosts is not ["localhost"])
				throw new Exception($"Unexpected {engine} host");
		using var cancelled = new CancellationTokenSource();
		cancelled.Cancel();
		try
		{
			await InstanceDiscovery.FindSqlServerNetworkAsync(cancelled.Token);
			throw new Exception("Cancelled network search completed");
		}
		catch (OperationCanceledException)
		{
		}
		Console.WriteLine($"Instance discovery OK ({local.Length} local SQL Server)");
	}

	private static async Task CheckElevation(BackupSettings settings)
	{
		foreach (var input in new BackupSettings?[] { null, settings })
		{
			if (await TaskElevation.LaunchAsync(input, info =>
				{
					if (!info.UseShellExecute || info.Verb != "runas" || info.ArgumentList[0] != "--tasks" ||
						info.ArgumentList.Count != (input == null ? 1 : 2))
						throw new Exception("Unexpected elevation request");
					throw new System.ComponentModel.Win32Exception(1223);
				}))
				throw new Exception("Cancelled elevation accepted");
		}

		Task<string>? result = null;
		await TaskElevation.LaunchAsync(settings, info =>
		{
			info.Verb = "";
			info.UseShellExecute = false;
			info.RedirectStandardOutput = true;
			var child = System.Diagnostics.Process.Start(info) ?? throw new Exception("Missing task receiver");
			result = child.StandardOutput.ReadToEndAsync();
			return child;
		});
		if (result == null || await result.WaitAsync(TimeSpan.FromSeconds(20)) != "OK")
			throw new Exception("Task settings lost during transfer");
		Console.WriteLine("Task elevation request and transfer OK");
	}

	[STAThread]
	private static void Main(string[] args)
	{
		if (args is ["--tasks", var token])
		{
			var settings = TaskElevation.ReceiveAsync(token).GetAwaiter().GetResult();
			if (settings.Connection.Password == "test-secret" && settings.Connection.Engine == Engine.Sqlite &&
				Directory.Exists(settings.Folder) && File.Exists(settings.Connection.Host))
				Console.Write("OK");
			return;
		}
		SQLitePCL.Batteries_V2.Init();
		var folder = Directory.CreateTempSubdirectory("BackupAgent-").FullName;
		try
		{
			CheckSqlite(folder);
			CheckFactory();
			CheckDiscovery().GetAwaiter().GetResult();
			CheckMove(folder);
			var sql = DatabaseFactory.Create(Engine.SqlServer, @".\MissingInstance", "", "", "");
			var steps = new List<string>();
			try
			{
				sql.Backup("sample", "relative", steps.Add);
				throw new Exception("Invalid destination accepted");
			}
			catch (IOException) when (steps.Contains("Verifica della cartella di destinazione"))
			{
				Console.WriteLine("BAK destination check OK");
			}
			var window = new MainWindow();
			var tasks = new TasksWindow(null, null);
			if (tasks.Unit.SelectedIndex != 2 || tasks.Amount.Text != "1") throw new Exception("Expected daily schedule");
			tasks.Close();
			if (!window.Format.Text.Contains("BAK")) throw new Exception("Expected native backup by default");
			if (!window.Browse.IsEnabled || window.Folder.Visibility != Visibility.Visible || window.ServerFolder.Visibility != Visibility.Collapsed)
				throw new Exception("Expected local BAK destination");
			window.SqlFormat.SelectedIndex = 2;
			window.Encrypt.IsChecked = true;
			if (window.Start.IsEnabled || !window.Format.Text.Contains("cifratura"))
				throw new Exception("Missing direct backup encryption warning");
			window.Encrypt.IsChecked = false;
			if (window.Browse.IsEnabled || window.ServerFolder.Visibility != Visibility.Visible ||
				!window.Format.Text.Contains("percorso sul server"))
				throw new Exception("Expected manual server path entry");
			window.ServerFolder.Text = @"D:\Backup";
			window.SqlFormat.SelectedIndex = 1;
			if (!window.Browse.IsEnabled || window.Folder.Visibility != Visibility.Visible || window.ServerFolder.Visibility != Visibility.Collapsed ||
				!window.Format.Text.Contains("BACPAC")) throw new Exception("Expected local BACPAC destination");
			window.Provider.SelectedIndex = 1;
			if (window.SqlFormat.Visibility != Visibility.Collapsed) throw new Exception("Unexpected SQL format selector");
			Console.WriteLine("SQL format selection OK");
			window.Close();
			if (args.Contains("--preview")) Preview();
			if (args.Contains("--localdb")) CheckLocalDb(folder);
			if (!args.Contains("--postgres")) return;
			var client = DatabaseFactory.Create(Engine.PostgreSql, "127.0.0.1", "55483", "backup_test",
				Environment.GetEnvironmentVariable("BACKUP_TEST_PASSWORD") ?? "");
			if (!client.List().Contains("postgres")) throw new Exception("Missing catalog");
			var archive = client.Backup("postgres", folder);
			if (!File.ReadAllBytes(archive).AsSpan().StartsWith("PGDMP"u8)) throw new Exception("Invalid archive");
			Console.WriteLine("PostgreSQL OK");
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}

	private static void CheckFactory()
	{
		foreach (var engine in Enum.GetValues<Engine>())
		{
			var client = DatabaseFactory.Create(engine, "", "", "", "");
			if ((engine, client) is not ((Engine.SqlServer, SqlServerDatabase) or
				(Engine.PostgreSql, PostgreSqlDatabase) or (Engine.MySql, MySqlDatabase) or
				(Engine.MariaDb, MariaDbDatabase) or (Engine.Sqlite, SqliteDatabase)))
				throw new Exception($"Unexpected database implementation for {engine}");
		}
		Console.WriteLine("Database factory OK");
	}

	private static void CheckMove(string folder)
	{
		var source = Path.Combine(folder, "original.bak");
		var target = Path.Combine(folder, "selected.bak");
		File.WriteAllText(source, "verified");
		File.WriteAllText(target, "existing");
		BackupFile.MoveBackup(source, source);
		try
		{
			BackupFile.MoveBackup(source, target);
			throw new Exception("Existing backup overwritten");
		}
		catch (IOException ex) when (ex.Message.Contains(source))
		{
			if (File.ReadAllText(source) != "verified" || File.ReadAllText(target) != "existing" ||
				File.Exists(target + ".partial")) throw new Exception("Unsafe transfer failure");
		}
		File.Delete(target);
		BackupFile.MoveBackup(source, target);
		if (File.Exists(source) || File.ReadAllText(target) != "verified") throw new Exception("Invalid transfer");
		Console.WriteLine("BAK move OK");
	}

	private static void CheckSqlite(string folder)
	{
		var source = Path.Combine(folder, "dati di prova.db");
		using var file = new SqliteConnection($"Data Source={source};Pooling=False");
		file.Open();
		using var command = file.CreateCommand();
		command.CommandText = "PRAGMA journal_mode=WAL; CREATE TABLE sample(id INTEGER); INSERT INTO sample VALUES (42)";
		command.ExecuteNonQuery();
		var client = DatabaseFactory.Create(Engine.Sqlite, source, "", "", "");
		var name = client.List().Single();
		var stages = new List<string>();
		var path = client.Backup(name, folder, stages.Add);
		if (!stages.SequenceEqual(["Verifica della cartella di destinazione", "Apertura del database SQLite", "Copia del database SQLite", "Verifica dell’integrità della copia SQLite", "Verifica e salvataggio del file di backup"]))
			throw new Exception("Unexpected SQLite progress");
		if (client.Backup(name, folder) == path) throw new Exception("Duplicate file");
		CheckSchedule(folder, source, name);
		command.CommandText = "CREATE TABLE payload AS SELECT randomblob(2200000) AS data";
		command.ExecuteNonQuery();
		CheckEncryption(folder, client, name);
		command.CommandText = "DELETE FROM sample";
		command.ExecuteNonQuery();
		using var copy = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
		copy.Open();
		using var query = copy.CreateCommand();
		query.CommandText = "SELECT id FROM sample";
		if ((long?)query.ExecuteScalar() != 42) throw new Exception("Missing data");
		if (Directory.GetFiles(folder, "*.partial*").Length != 0) throw new Exception("Partial files");
		Console.WriteLine("SQLite OK");
	}

	private sealed class TestClock : TimeProvider
	{
		public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
		public override DateTimeOffset GetUtcNow() => Now;
	}

	private static void CheckSchedule(string folder, string source, string name)
	{
		var clock = new TestClock { Now = new DateTimeOffset(2026, 1, 10, 12, 0, 0, TimeSpan.Zero) };
		var now = clock.Now.UtcDateTime;
		if (Schedule.First(now, new TimeOnly(12, 30), TimeZoneInfo.Utc) != now.AddMinutes(30) ||
			Schedule.First(now, new TimeOnly(11, 0), TimeZoneInfo.Utc) != now.AddHours(23) ||
			Schedule.Next(now, now.AddMinutes(32), 15, TimeZoneInfo.Utc) != now.AddMinutes(45))
			throw new Exception("Invalid schedule alignment");
		var zone = TimeZoneInfo.FindSystemTimeZoneById("W. Europe Standard Time");
		var before = new DateTime(2026, 3, 28, 8, 0, 0, DateTimeKind.Utc);
		if (Schedule.Next(before, before.AddMinutes(5), 1440, zone) != before.AddHours(23))
			throw new Exception("Daily backup changed local time");
		var service = Path.Combine(folder, "service");
		ServiceSetup.CopyApplication(AppContext.BaseDirectory, service);
		if (!File.Exists(Path.Combine(service, "BackupAgent.exe")) ||
			!File.Exists(Path.Combine(service, "BackupAgent.deps.json")) ||
			!File.Exists(Path.Combine(service, "BackupAgent.runtimeconfig.json")) ||
			!Directory.EnumerateFiles(service, "System.ServiceProcess.ServiceController.dll", SearchOption.AllDirectories).Any() ||
			!File.Exists(Path.Combine(service, "Microsoft.Data.Sqlite.dll")) ||
			File.Exists(Path.Combine(service, "BackupAgent.Tests.exe")))
			throw new Exception("Invalid service deployment");
		var path = Path.Combine(folder, "tasks.db");
		var store = new TaskStore(path);
		var destination = Directory.CreateDirectory(Path.Combine(folder, "scheduled")).FullName;
		var connection = new ConnectionSettings(Engine.Sqlite, source, "", "", "test-secret", false, false);
		var settings = new BackupSettings(connection, name, destination, SqlBackupFormat.Bak, null);
		var editor = new TasksWindow(null, settings);
		editor.StartTime.Text = "24:01";
		if (!editor.Preview.Text.Contains("HH:mm")) throw new Exception("Invalid time accepted");
		editor.StartTime.Text = "08:05";
		if (!editor.Preview.Text.Contains("08:05") || !editor.Amount.IsEnabled || !editor.StartTime.IsEnabled)
			throw new Exception("Schedule editor unavailable");
		editor.Close();
		Task.Run(() => CheckElevation(settings)).GetAwaiter().GetResult();
		store.Add("Daily", settings, 1440, now.AddMinutes(30));
		store.Add("Missing", settings with { Connection = connection with { Host = source + ".missing" } },
			60, now.AddHours(1));
		store = new TaskStore(path);
		var daily = store.List().Single(t => t.Name == "Daily");
		if (daily.Settings != settings || store.RunNext(clock) || File.ReadAllText(path).Contains("test-secret"))
			throw new Exception("Invalid saved schedule");
		store.SetEnabled(daily.Id, false);
		clock.Now = clock.Now.AddDays(3);
		if (!store.RunNext(clock) || store.RunNext(clock) || !store.List().Single(t => t.Name == "Missing").Result.Contains("Errore"))
			throw new Exception("Expected one failed attempt");
		store.SetEnabled(daily.Id, true);
		if (!store.RunNext(clock) || store.RunNext(clock) || Directory.GetFiles(destination, "*.sqlite").Length != 1)
			throw new Exception("Invalid catch-up");
		store.Delete(store.List().Single(t => t.Name == "Missing").Id);
		if (store.List().Single().Next != clock.Now.UtcDateTime.AddMinutes(30)) throw new Exception("Invalid next run");
		clock.Now = clock.Now.AddDays(1);
		if (!store.RunNext(clock) || Directory.GetFiles(destination, "*.sqlite").Length != 2)
			throw new Exception("Missing second scheduled backup");
		Console.WriteLine("Scheduled backups OK");
	}

	private sealed class LockedBackup : IDatabase, IDisposable
	{
		private FileStream? _file;
		public IOException Failure { get; } = new("Simulated backup failure");
		public string Folder { get; private set; } = "";

		public string[] List(Action<string>? report = null) => throw new NotSupportedException();

		public string Backup(string name, string folder, Action<string>? report = null)
		{
			Folder = folder;
			_file = File.Create(Path.Combine(folder, "locked.tmp"));
			throw Failure;
		}

		public void Dispose()
		{
			_file?.Dispose();
			if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
		}
	}

	private static void CheckCleanupFailure(string destination, string publicKey)
	{
		using var client = new LockedBackup();
		try
		{
			BackupEncryption.Create(client, "sample", destination, publicKey);
		}
		catch (IOException ex)
		{
			if (ex.InnerException is AggregateException { InnerExceptions: [var original, IOException or UnauthorizedAccessException] }
				&& ReferenceEquals(original, client.Failure) && ex.Message.Contains(client.Failure.Message)
				&& ex.Message.Contains(client.Folder)) return;
			throw new Exception("Missing backup or cleanup failure", ex);
		}

		throw new Exception("Expected backup and cleanup failures");
	}

	private static void CheckEncryption(string folder, IDatabase client, string name)
	{
		const string password = "test only passphrase";
		var customer = Path.Combine(folder, "customer.pem");
		var service = Path.Combine(folder, "service.pem");
		var customerPublic = BackupEncryption.GenerateKeys(customer, password);
		var servicePublic = BackupEncryption.GenerateKeys(service, password);
		var destination = Directory.CreateDirectory(Path.Combine(folder, "encrypted")).FullName;
		var output = Path.Combine(folder, "restored.sqlite");

		void Reject(Action action)
		{
			try { action(); }
			catch (IOException) { return; }
			throw new Exception("Unsafe operation accepted");
		}

		CheckCleanupFailure(destination, customerPublic);
		Reject(() => BackupEncryption.GenerateKeys(customer, password));
		Reject(() => BackupEncryption.Create(client, name, destination, customer));
		var sql = new SqlServerDatabase("", "", "", true, false) { Format = SqlBackupFormat.ServerBak };
		Reject(() => BackupEncryption.Create(sql, name, destination, customerPublic));
		var path = BackupEncryption.Create(client, name, destination, customerPublic);
		if (!path.EndsWith(".sqlite.enc") || Directory.GetFiles(destination).Single() != path ||
			File.ReadAllBytes(path).AsSpan().StartsWith("SQLite"u8)) throw new Exception("Plaintext backup");
		Reject(() => BackupEncryption.Decrypt(path, output, service, password));
		Reject(() => BackupEncryption.Decrypt(path, output, customer, "incorrect"));
		if (File.Exists(output)) throw new Exception("Unauthorized output");
		BackupEncryption.Decrypt(path, output, customer, password);
		Reject(() => BackupEncryption.Decrypt(path, output, customer, password));
		using (var restored = new SqliteConnection($"Data Source={output};Mode=ReadOnly;Pooling=False"))
		{
			restored.Open();
			using var query = restored.CreateCommand();
			query.CommandText = "SELECT id FROM sample";
			if ((long?)query.ExecuteScalar() != 42) throw new Exception("Invalid decrypted data");
		}
		File.Delete(output);
		var shared = BackupEncryption.Create(client, name, destination, customerPublic, servicePublic: servicePublic);
		BackupEncryption.Decrypt(shared, output, service, password);
		var second = output + ".second";
		BackupEncryption.Decrypt(shared, second, customer, password);
		if (!File.ReadAllBytes(output).SequenceEqual(File.ReadAllBytes(second))) throw new Exception("Recipient mismatch");
		File.Delete(output);
		var bytes = File.ReadAllBytes(shared);
		bytes[^1] ^= 1;
		File.WriteAllBytes(shared, bytes);
		Reject(() => BackupEncryption.Decrypt(shared, output, customer, password));
		File.WriteAllBytes(shared, bytes[..^32]);
		Reject(() => BackupEncryption.Decrypt(shared, output, customer, password));
		if (File.Exists(output) || Directory.GetFiles(folder, "*.partial").Length != 0)
			throw new Exception("Incomplete output");
		Console.WriteLine("Backup encryption OK");
	}

	private static void CheckLocalDb(string folder)
	{
		const string server = @"(localdb)\BackupAgentSmoke";
		var name = "Test" + Guid.NewGuid().ToString("N");
		using var connection = new SqlConnection($@"Server={server};Integrated Security=True;TrustServerCertificate=True;Pooling=False");
		connection.Open();
		using var cmd = connection.CreateCommand();
		cmd.CommandText = $"CREATE DATABASE [{name}]";
		cmd.ExecuteNonQuery();
		try
		{
			cmd.CommandText = $"CREATE TABLE [{name}].dbo.Sample(id INT PRIMARY KEY); INSERT INTO [{name}].dbo.Sample VALUES(42)";
			cmd.ExecuteNonQuery();
			var client = (SqlServerDatabase)DatabaseFactory.Create(Engine.SqlServer, server, "", "", "", true, true);
			if (!client.List().Contains(name)) throw new Exception("Missing catalog");
			using (var restricted = new SqlConnection(connection.ConnectionString))
			{
				restricted.Open();
				restricted.ChangeDatabase(name);
				using var setup = restricted.CreateCommand();
				setup.CommandText = """
					CREATE USER RestrictedReader WITHOUT LOGIN;
					GRANT VIEW DEFINITION TO RestrictedReader;
					GRANT SELECT ON sys.sql_expression_dependencies TO RestrictedReader;
					DENY SELECT ON dbo.Sample TO RestrictedReader;
					EXECUTE AS USER = 'RestrictedReader';
					""";
				setup.ExecuteNonQuery();
				try
				{
					SqlServerDatabase.CheckPermissions(restricted);
					throw new Exception("Missing SELECT was ignored");
				}
				catch (IOException ex) when (ex.Message.Contains("SELECT su [dbo].[Sample]"))
				{
					Console.WriteLine("SQL Server permission check OK");
				}
			}
			cmd.CommandText = $"USE [{name}]; DROP USER RestrictedReader; USE master;";
			cmd.ExecuteNonQuery();
			var stages = new System.Collections.Concurrent.ConcurrentQueue<string>();
			cmd.CommandText = "SELECT SERVERPROPERTY('InstanceDefaultBackupPath')";
			var staging = cmd.ExecuteScalar() as string ?? Path.GetTempPath();
			var backup = client.Backup(name, folder, stages.Enqueue);
			if (!backup.EndsWith(".bak") || Path.GetDirectoryName(backup) != folder ||
				File.Exists(Path.Combine(staging, Path.GetFileName(backup))) ||
				!stages.Contains("Spostamento del backup BAK"))
				throw new Exception("Expected a verified BAK moved to the selected folder");
			cmd.CommandText = $"DELETE FROM [{name}].dbo.Sample; RESTORE DATABASE [{name}] FROM DISK = @file WITH REPLACE, CHECKSUM";
			cmd.Parameters.AddWithValue("@file", backup);
			cmd.ExecuteNonQuery();
			cmd.CommandText = $"SELECT id FROM [{name}].dbo.Sample";
			if ((int?)cmd.ExecuteScalar() != 42) throw new Exception("Missing restored data");
			Console.WriteLine("SQL Server BAK restore OK");
			client.Format = SqlBackupFormat.Bacpac;
			using var package = BacPackage.Load(client.Backup(name, folder, stages.Enqueue));
			if (!stages.Any(stage => stage.StartsWith("Esportazione della tabella [dbo].[Sample]", StringComparison.Ordinal)))
				throw new Exception($"Missing table progress: {string.Join(", ", stages)}");
			Console.WriteLine("SQL Server OK");
		}
		finally
		{
			cmd.CommandText = $"DROP DATABASE [{name}]";
			cmd.ExecuteNonQuery();
		}
	}

	private static void Preview()
	{
		var window = new MainWindow();
		var panel = (FrameworkElement)window.Content;
		window.Content = null;
		panel.Resources = window.Resources;
		((System.Windows.Controls.Grid)panel).Background = window.Background;
		panel.Measure(new Size(1040, 750));
		panel.Arrange(new Rect(0, 0, 1040, 750));
		panel.UpdateLayout();
		var image = new RenderTargetBitmap(1040, 750, 96, 96, PixelFormats.Pbgra32);
		image.Render(panel);
		var png = new PngBitmapEncoder();
		png.Frames.Add(BitmapFrame.Create(image));
		using var output = File.Create(Path.Combine(AppContext.BaseDirectory, "preview.png"));
		png.Save(output);
		window.Close();
	}
}
