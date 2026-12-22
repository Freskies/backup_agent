using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BackupAgent;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.SqlServer.Dac;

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
			if (args.Contains("--preview")) Preview();
			if (args.Contains("--localdb")) CheckLocalDb(folder);
			if (args.Contains("--postgres"))
			{
				var client = new Database(Engine.PostgreSql, "127.0.0.1", "55483", "backup_test",
					Environment.GetEnvironmentVariable("BACKUP_TEST_PASSWORD") ?? "");
				if (!client.List().Contains("postgres")) throw new Exception("Missing catalog");
				var archive = client.Backup("postgres", folder);
				if (!File.ReadAllBytes(archive).AsSpan().StartsWith("PGDMP"u8)) throw new Exception("Invalid archive");
				Console.WriteLine("PostgreSQL OK");
			}
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}

	private static void CheckSqlite(string folder)
	{
		var source = Path.Combine(folder, "dati di prova.db");
		using var file = new SqliteConnection($"Data Source={source};Pooling=False");
		file.Open();
		using var command = file.CreateCommand();
		command.CommandText = "PRAGMA journal_mode=WAL; CREATE TABLE sample(id INTEGER); INSERT INTO sample VALUES (42)";
		command.ExecuteNonQuery();
		var client = new Database(Engine.Sqlite, source, "", "", "");
		var name = client.List().Single();
		var path = client.Backup(name, folder);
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
			var client = new Database(Engine.SqlServer, server, "", "", "", true, true);
			if (!client.List().Contains(name)) throw new Exception("Missing catalog");
			using var package = BacPackage.Load(client.Backup(name, folder));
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
