using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BackupAgent.Databases;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.SqlServer.Dac;

namespace BackupAgent.Tests;

internal static class Program
{
	[STAThread]
	private static void Main(string[] args)
	{
		SQLitePCL.Batteries_V2.Init();
		var folder = Directory.CreateTempSubdirectory("BackupAgent-").FullName;
		try
		{
			CheckSqlite(folder);
			CheckFactory();
			CheckMove(folder);
			var sql = DatabaseFactory.Create(Engine.SqlServer, @".\MissingInstance", "", "", "");
			var steps = new List<string>();
			try
			{
				sql.Backup("sample", "relative", steps.Add);
				throw new Exception("Invalid destination accepted");
			}
			catch (IOException) when (steps.Contains("Verifica della cartella di destinazione…"))
			{
				Console.WriteLine("BAK destination check OK");
			}
			var window = new MainWindow();
			if (!window.Format.Text.Contains("BAK")) throw new Exception("Expected native backup by default");
			if (window.Folder.Visibility != Visibility.Visible || window.ServerFolder.Visibility != Visibility.Collapsed)
				throw new Exception("Expected local BAK destination");
			window.SqlFormat.SelectedIndex = 2;
			if (window.ServerFolder.Visibility != Visibility.Visible) throw new Exception("Missing direct server backup");
			window.ServerFolder.Text = @"D:\Backup";
			window.SqlFormat.SelectedIndex = 1;
			if (window.Folder.Visibility != Visibility.Visible || window.ServerFolder.Visibility != Visibility.Collapsed ||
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
		if (!stages.SequenceEqual(["Verifica della cartella di destinazione…", "Apertura del database SQLite…", "Copia del database SQLite…", "Verifica dell’integrità della copia SQLite…", "Verifica e salvataggio del file di backup…"]))
			throw new Exception("Unexpected SQLite progress");
		if (client.Backup(name, folder) == path) throw new Exception("Duplicate file");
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
				!stages.Contains("Spostamento del backup BAK…"))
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