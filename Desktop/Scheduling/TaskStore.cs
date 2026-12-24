using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using BackupAgent.Databases;
using BackupAgent.Encryption;
using Microsoft.Data.Sqlite;

namespace BackupAgent.Scheduling;

internal sealed record ConnectionSettings(Engine Engine, string Host, string Port, string User, string Password,
	bool Integrated, bool Trust)
{
	public IDatabase Connect() => DatabaseFactory.Create(Engine, Host, Port, User, Password, Integrated, Trust);
}

internal sealed record BackupSettings(ConnectionSettings Connection, string Database, string Folder,
	SqlBackupFormat Format, string? PublicKey)
{
	public string Run(Action<string>? report = null)
	{
		var client = Connection.Connect();
		if (client is SqlServerDatabase sql) sql.Format = Format;
		return PublicKey == null ? client.Backup(Database, Folder, report) :
			BackupEncryption.Create(client, Database, Folder, PublicKey, report);
	}
}

internal sealed record ScheduledBackup(long Id, string Name, BackupSettings? Settings, int Minutes,
	DateTime Next, bool Enabled, string Result)
{
	public string Source => Settings == null ? "Configurazione illeggibile" :
		$"{Settings.Connection.Engine} · {Settings.Database} · {Settings.Connection.Host}";
	public string Interval => Minutes % 1440 == 0 ? $"{Minutes / 1440} g" :
		Minutes % 60 == 0 ? $"{Minutes / 60} h" : $"{Minutes} min";
	public string NextRun => Enabled ? Next.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture) : "In pausa";
	public string Details => Settings == null ? "" :
		$"{Settings.Folder}\n{(Settings.Connection.Engine == Engine.SqlServer ? Settings.Format + " · " : "")}" +
		(Settings.PublicKey == null ? "Senza cifratura" : $"Chiave pubblica · {Settings.PublicKey}");
}

internal static class Schedule
{
	public static DateTime First(DateTime now, TimeOnly time, TimeZoneInfo zone)
	{
		var today = TimeZoneInfo.ConvertTimeFromUtc(now, zone).Date;
		return FindFuture(today + time.ToTimeSpan(), now, 1, zone);
	}

	public static DateTime Next(DateTime due, DateTime end, int minutes, TimeZoneInfo zone)
	{
		if (minutes % 1440 == 0)
		{
			var days = minutes / 1440;
			return FindFuture(TimeZoneInfo.ConvertTimeFromUtc(due, zone).AddDays(days), end, days, zone);
		}

		var interval = TimeSpan.FromMinutes(minutes).Ticks;
		return due.AddTicks((Math.Max(0, (end - due).Ticks) / interval + 1) * interval);
	}

	private static DateTime FindFuture(DateTime local, DateTime after, int days, TimeZoneInfo zone)
	{
		local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
		while (true)
		{
			if (!zone.IsInvalidTime(local))
			{
				var utc = TimeZoneInfo.ConvertTimeToUtc(local, zone);
				if (utc > after) return utc;
			}
			local = local.AddDays(days);
		}
	}
}

internal sealed class TaskStore(string path)
{
	public static TaskStore SystemStore => new(Path.Combine(ServiceSetup.Data, "schedule.db"));

	private SqliteConnection Open()
	{
		var connection = new SqliteConnection(new SqliteConnectionStringBuilder
		{
			DataSource = path, Pooling = false, DefaultTimeout = 5
		}.ConnectionString);
		try
		{
			connection.Open();
			using var command = connection.CreateCommand();
			command.CommandText = """
				CREATE TABLE IF NOT EXISTS tasks (
					id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL, settings BLOB NOT NULL,
					minutes INTEGER NOT NULL, due INTEGER NOT NULL, enabled INTEGER DEFAULT 1,
					result TEXT DEFAULT 'In attesa')
				""";
			command.ExecuteNonQuery();
			return connection;
		}
		catch
		{
			connection.Dispose();
			throw;
		}
	}

	private void Execute(string sql, params (string Key, object Value)[] parameters)
	{
		using var connection = Open();
		using var command = connection.CreateCommand();
		command.CommandText = sql;
		foreach (var (key, value) in parameters) command.Parameters.AddWithValue(key, value);
		command.ExecuteNonQuery();
	}

	public void Add(string name, BackupSettings settings, int minutes, DateTime firstUtc)
	{
		if (string.IsNullOrWhiteSpace(name) || minutes is < 1 or > 525600)
			throw new ArgumentException("Indica un nome e un intervallo da un minuto a 365 giorni.");
		var data = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(settings), null, DataProtectionScope.LocalMachine);
		Execute("INSERT INTO tasks(name, settings, minutes, due) VALUES ($name, $data, $minutes, $due)",
			("$name", name.Trim()), ("$data", data), ("$minutes", minutes), ("$due", firstUtc.Ticks));
	}

	public void Delete(long id) => Execute("DELETE FROM tasks WHERE id=$id", ("$id", id));

	public void SetEnabled(long id, bool enabled) =>
		Execute("UPDATE tasks SET enabled=$enabled WHERE id=$id", ("$enabled", enabled), ("$id", id));

	public List<ScheduledBackup> List(DateTime? dueBy = null)
	{
		using var connection = Open();
		using var command = connection.CreateCommand();
		command.CommandText = "SELECT id, name, settings, minutes, due, enabled, result FROM tasks " +
			(dueBy.HasValue ? "WHERE enabled=1 AND due <= $now ORDER BY due, id LIMIT 1" : "ORDER BY due, id");
		if (dueBy.HasValue) command.Parameters.AddWithValue("$now", dueBy.Value.Ticks);
		using var reader = command.ExecuteReader();
		var tasks = new List<ScheduledBackup>();
		while (reader.Read())
		{
			BackupSettings? settings = null;
			try
			{
				var bytes = ProtectedData.Unprotect((byte[])reader[2], null, DataProtectionScope.LocalMachine);
				settings = JsonSerializer.Deserialize<BackupSettings>(bytes);
			}
			catch (Exception ex) when (ex is CryptographicException or JsonException)
			{
				// Keep unreadable entries visible so an administrator can remove them.
			}
			tasks.Add(new ScheduledBackup(reader.GetInt64(0), reader.GetString(1), settings, reader.GetInt32(3),
				new DateTime(reader.GetInt64(4), DateTimeKind.Utc), reader.GetBoolean(5), reader.GetString(6)));
		}
		return tasks;
	}

	public bool RunNext(TimeProvider clock)
	{
		var task = List(clock.GetUtcNow().UtcDateTime).FirstOrDefault();
		if (task == null) return false;
		string result;
		try
		{
			result = task.Settings == null ? "Configurazione illeggibile" : "Completato · " + task.Settings.Run();
		}
		catch (Exception ex)
		{
			result = ex is IOException ? "Errore · " + ex.Message :
				"Errore · Controlla connessione, permessi e spazio disponibile.";
		}
		var end = clock.GetUtcNow().UtcDateTime;
		Execute("UPDATE tasks SET due=$due, result=$result WHERE id=$id", ("$id", task.Id),
			("$due", Schedule.Next(task.Next, end, task.Minutes, clock.LocalTimeZone).Ticks),
			("$result", $"{end.ToLocalTime():g} · {result}"));
		return true;
	}
}
