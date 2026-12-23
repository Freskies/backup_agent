using System.Text;

namespace BackupAgent.Databases;

internal abstract class MySqlDatabaseBase(string host, string port, string user, string password,
	DatabaseClientRunner runner, string client, string dump) : IDatabase
{
	private string RunClient(string tool, string[] arguments)
	{
		var info = runner.Create(tool);
		info.Environment["MYSQL_PWD"] = password;
		info.ArgumentList.Add("--no-defaults");
		info.ArgumentList.Add("--protocol=TCP");
		info.ArgumentList.Add("--default-character-set=utf8mb4");
		info.ArgumentList.Add("--connect-timeout=12");
		info.ArgumentList.Add("--host=" + host);
		info.ArgumentList.Add("--port=" + port);
		info.ArgumentList.Add("--user=" + user);
		return DatabaseClientRunner.Run(info, arguments);
	}

	public string[] List(Action<string>? report = null)
	{
		report?.Invoke("Connessione e lettura dell’elenco dei database…");
		var result = RunClient(client,
			["-BN", "-e", "SELECT HEX(SCHEMA_NAME) FROM information_schema.SCHEMATA WHERE SCHEMA_NAME NOT IN ('information_schema','mysql','performance_schema','sys') ORDER BY SCHEMA_NAME"]);
		return
		[
			.. result.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
				.Select(hex => Encoding.UTF8.GetString(Convert.FromHexString(hex)))
		];
	}

	public string Backup(string name, string folder, Action<string>? report = null) =>
		BackupFile.Export(name, folder, ".sql", report, temp =>
		{
			report?.Invoke($"Esportazione con {dump}…");
			RunClient(dump,
				["--single-transaction", "--quick", "--hex-blob", "--routines", "--events",
					"--result-file=" + temp, "--databases", "--", name]);
		});
}
