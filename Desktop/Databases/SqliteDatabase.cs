using System.IO;
using Microsoft.Data.Sqlite;

namespace BackupAgent.Databases;

internal sealed class SqliteDatabase(string path) : IDatabase
{
	private static SqliteConnection OpenFile(string path, SqliteOpenMode mode)
	{
		var connection = new SqliteConnection(new SqliteConnectionStringBuilder
		{
			DataSource = path,
			Mode = mode,
			Pooling = false
		}.ConnectionString);
		connection.Open();
		return connection;
	}

	public string[] List(Action<string>? report = null)
	{
		report?.Invoke("Apertura del file SQLite…");
		if (!File.Exists(path) || new FileInfo(path).Length == 0)
			throw new IOException("Scegli un database SQLite esistente e non vuoto.");
		using var file = OpenFile(path, SqliteOpenMode.ReadOnly);
		using var query = file.CreateCommand();
		query.CommandText = "SELECT count(*) FROM sqlite_master";
		query.ExecuteScalar();
		return [Path.GetFileName(path)];
	}

	public string Backup(string name, string folder, Action<string>? report = null) =>
		BackupFile.Export(name, folder, ".sqlite", report, temp =>
		{
			report?.Invoke("Apertura del database SQLite…");
			using var source = OpenFile(path, SqliteOpenMode.ReadOnly);
			using var destination = OpenFile(temp, SqliteOpenMode.ReadWriteCreate);
			report?.Invoke("Copia del database SQLite…");
			source.BackupDatabase(destination);
			report?.Invoke("Verifica dell’integrità della copia SQLite…");
			using var check = destination.CreateCommand();
			check.CommandText = "PRAGMA quick_check";
			if (check.ExecuteScalar() as string != "ok")
				throw new IOException("Verifica del backup SQLite non riuscita.");
		});
}
