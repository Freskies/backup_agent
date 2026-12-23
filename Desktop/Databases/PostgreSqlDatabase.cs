using System.Diagnostics;
using System.Text.Json;

namespace BackupAgent.Databases;

internal sealed class PostgreSqlDatabase(string host, string port, string user, string password) : IDatabase
{
	private readonly DatabaseClientRunner _runner = new("PostgreSQL");

	private ProcessStartInfo CreateClient(string tool)
	{
		var info = _runner.Create(tool);
		info.Environment["PGPASSWORD"] = password;
		info.Environment["PGCLIENTENCODING"] = "UTF8";
		info.Environment["PGCONNECT_TIMEOUT"] = "12";
		info.ArgumentList.Add("-w");
		info.ArgumentList.Add("--host=" + host);
		info.ArgumentList.Add("--port=" + port);
		info.ArgumentList.Add("--username=" + user);
		return info;
	}

	public string[] List(Action<string>? report = null)
	{
		report?.Invoke("Connessione e lettura dell’elenco dei database…");
		var json = DatabaseClientRunner.Run(CreateClient("psql"), ["-XAt", "-v", "ON_ERROR_STOP=1", "-d", "postgres", "-c",
			"SELECT json_agg(datname ORDER BY datname) FROM pg_database WHERE datallowconn AND NOT datistemplate AND has_database_privilege(datname,'CONNECT')"]);
		return JsonSerializer.Deserialize<string[]>(json) ?? [];
	}

	public string Backup(string name, string folder, Action<string>? report = null) =>
		BackupFile.Export(name, folder, ".dump", report, temp =>
		{
			report?.Invoke("Connessione ed esportazione con pg_dump…");
			var info = CreateClient("pg_dump");
			// libpq can interpret a database argument as a connection string.
			info.Environment["PGDATABASE"] = name;
			DatabaseClientRunner.Run(info, ["-Fc", "-f", temp]);
		});
}
