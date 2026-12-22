using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.SqlServer.Dac;

namespace BackupAgent;

internal enum Engine { SqlServer, PostgreSql, MySql, MariaDb, Sqlite }

internal sealed class Database(Engine engine, string host, string port, string user, string password,
	bool integrated = false, bool trust = false)
{
	private string Extension => engine switch
	{
		Engine.SqlServer => ".bacpac",
		Engine.PostgreSql => ".dump",
		Engine.Sqlite => ".sqlite",
		_ => ".sql"
	};

	private string SqlConnectionString(string catalog) => new SqlConnectionStringBuilder
	{
		DataSource = host,
		InitialCatalog = catalog,
		IntegratedSecurity = integrated,
		UserID = integrated ? "" : user,
		Password = integrated ? "" : password,
		Encrypt = true,
		TrustServerCertificate = trust,
		ConnectTimeout = 12,
		Pooling = false
	}.ConnectionString;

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

	public string[] List()
	{
		switch (engine)
		{
			case Engine.Sqlite:
				if (!File.Exists(host) || new FileInfo(host).Length == 0)
					throw new IOException("Scegli un database SQLite esistente e non vuoto.");
				using (var file = OpenFile(host, SqliteOpenMode.ReadOnly))
				using (var query = file.CreateCommand())
				{
					query.CommandText = "SELECT count(*) FROM sqlite_master";
					query.ExecuteScalar();
					return [Path.GetFileName(host)];
				}
			case Engine.SqlServer:
				using (var connection = new SqlConnection(SqlConnectionString("master")))
				{
					connection.Open();
					using var command = connection.CreateCommand();
					command.CommandText = """
						SELECT name FROM sys.databases
						WHERE database_id > 4 AND state = 0 AND HAS_DBACCESS(name) = 1
						ORDER BY name
						""";
					using var reader = command.ExecuteReader();
					var names = new List<string>();
					while (reader.Read()) names.Add(reader.GetString(0));
					return names.ToArray();
				}
			case Engine.PostgreSql:
				var json = RunClient("psql", ["-XAt", "-v", "ON_ERROR_STOP=1", "-d", "postgres", "-c",
					"SELECT json_agg(datname ORDER BY datname) FROM pg_database WHERE datallowconn AND NOT datistemplate AND has_database_privilege(datname,'CONNECT')"]);
				return JsonSerializer.Deserialize<string[]>(json) ?? [];
			default:
				var result = RunClient(engine == Engine.MySql ? "mysql" : "mariadb",
					["-BN", "-e", "SELECT HEX(SCHEMA_NAME) FROM information_schema.SCHEMATA WHERE SCHEMA_NAME NOT IN ('information_schema','mysql','performance_schema','sys') ORDER BY SCHEMA_NAME"]);
				return result.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
					.Select(hex => Encoding.UTF8.GetString(Convert.FromHexString(hex))).ToArray();
		}
	}

	public string Backup(string name, string folder)
	{
		if (!Directory.Exists(folder)) throw new IOException("Scegli una cartella accessibile.");
		var safe = string.Concat(name.Take(90).Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
		var id = Guid.NewGuid().ToString("N");
		var target = Path.Combine(folder, $"backup_{safe}_{DateTime.Now:yyyyMMdd_HHmmss}_{id[..6]}{Extension}");
		var temp = Path.Combine(folder, $".{id}.partial{Extension}");
		try
		{
			switch (engine)
			{
				case Engine.Sqlite:
					using (var source = OpenFile(host, SqliteOpenMode.ReadOnly))
					using (var destination = OpenFile(temp, SqliteOpenMode.ReadWriteCreate))
					{
						source.BackupDatabase(destination);
						using var check = destination.CreateCommand();
						check.CommandText = "PRAGMA quick_check";
						if (check.ExecuteScalar() as string != "ok")
							throw new IOException("Verifica del backup SQLite non riuscita.");
					}
					break;
				case Engine.SqlServer:
					new DacServices(SqlConnectionString(name)).ExportBacpac(temp, name);
					break;
				case Engine.PostgreSql:
					RunClient("pg_dump", ["-Fc", "-f", temp, "-d", name]);
					break;
				default:
					RunClient(engine == Engine.MySql ? "mysqldump" : "mariadb-dump",
						["--single-transaction", "--quick", "--hex-blob", "--routines", "--events",
							"--result-file=" + temp, "--databases", "--", name]);
					break;
			}
			if (new FileInfo(temp).Length == 0) throw new IOException("Il file di backup è vuoto.");
			File.Move(temp, target);
			return target;
		}
		finally
		{
			File.Delete(temp);
		}
	}

	private string RunClient(string tool, string[] arguments)
	{
		var postgres = engine == Engine.PostgreSql;
		var info = new ProcessStartInfo(FindTool(tool))
		{
			UseShellExecute = false,
			CreateNoWindow = true,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			RedirectStandardInput = true,
			StandardOutputEncoding = Encoding.UTF8
		};
		if (postgres)
		{
			info.Environment["PGPASSWORD"] = password;
			info.Environment["PGCLIENTENCODING"] = "UTF8";
			info.Environment["PGCONNECT_TIMEOUT"] = "12";
			info.ArgumentList.Add("-w");
			// libpq can interpret a database argument as a connection string.
			if (tool == "pg_dump")
			{
				info.Environment["PGDATABASE"] = arguments[^1];
				arguments = arguments[..^2];
			}
		}
		else
		{
			info.Environment["MYSQL_PWD"] = password;
			info.ArgumentList.Add("--no-defaults");
			info.ArgumentList.Add("--protocol=TCP");
			info.ArgumentList.Add("--default-character-set=utf8mb4");
			info.ArgumentList.Add("--connect-timeout=12");
		}
		info.ArgumentList.Add("--host=" + host);
		info.ArgumentList.Add("--port=" + port);
		info.ArgumentList.Add((postgres ? "--username=" : "--user=") + user);
		foreach (var argument in arguments) info.ArgumentList.Add(argument);
		using var process = Process.Start(info) ?? throw new IOException($"Avvio di {tool} non riuscito.");
		process.StandardInput.Close();
		var output = process.StandardOutput.ReadToEndAsync();
		var error = process.StandardError.ReadToEndAsync();
		process.WaitForExit();
		Task.WaitAll(output, error);
		if (process.ExitCode != 0)
			throw new IOException($"{tool} ha restituito un errore ({process.ExitCode}). Verifica server, credenziali, permessi e versione del client.");
		return output.Result;
	}

	private string FindTool(string tool)
	{
		var root = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
		var parent = engine switch
		{
			Engine.PostgreSql => Path.Combine(root, "PostgreSQL"),
			Engine.MySql => Path.Combine(root, "MySQL"),
			_ => root
		};
		var pattern = engine == Engine.MariaDb ? "MariaDB*" : "*";
		var installed = Directory.Exists(parent)
			? Directory.GetDirectories(parent, pattern)
				.OrderByDescending(d => int.TryParse(Path.GetFileName(d), out var version) ? version : 0)
				.ThenByDescending(d => d, StringComparer.Ordinal)
				.Select(d => Path.Combine(d, "bin"))
			: [];
		var paths = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';');
		return installed.Concat(paths).Where(Path.IsPathFullyQualified)
			.Select(d => Path.Combine(d, tool + ".exe")).FirstOrDefault(File.Exists)
			?? throw new IOException($"Installa il client con {tool}.exe o aggiungi la sua cartella al PATH e riavvia l’app.");
	}
}
