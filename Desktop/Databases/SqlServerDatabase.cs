using System.IO;
using Microsoft.Data.SqlClient;
using Microsoft.SqlServer.Dac;

namespace BackupAgent.Databases;

internal enum SqlBackupFormat { Bak, Bacpac, ServerBak }

internal sealed class SqlServerDatabase(string host, string user, string password, bool integrated, bool trust) : IDatabase
{
	public SqlBackupFormat Format { get; set; } = SqlBackupFormat.Bak;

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

	public string[] List(Action<string>? report = null)
	{
		report?.Invoke("Connessione a SQL Server…");
		using var connection = new SqlConnection(SqlConnectionString("master"));
		connection.Open();
		report?.Invoke("Lettura dell’elenco dei database accessibili…");
		using var command = connection.CreateCommand();
		command.CommandText = """
			SELECT name FROM sys.databases
			WHERE database_id > 4 AND state = 0 AND HAS_DBACCESS(name) = 1
			ORDER BY name
			""";
		using var reader = command.ExecuteReader();
		var names = new List<string>();
		while (reader.Read()) names.Add(reader.GetString(0));
		return [.. names];
	}

	public string Backup(string name, string folder, Action<string>? report = null)
	{
		if (Format == SqlBackupFormat.Bacpac)
			return BackupFile.Export(name, folder, ".bacpac", report, temp => ExportBacpac(name, temp, report));

		var direct = Format == SqlBackupFormat.ServerBak;
		if (!direct) BackupFile.CheckDestination(folder, report);
		return BackupNative(name, folder, $"{BackupFile.Prefix(name)}{Guid.NewGuid():N}.bak", direct, report);
	}

	internal static void CheckPermissions(SqlConnection connection)
	{
		using var command = connection.CreateCommand();
		command.CommandText = """
			SELECT CASE
				WHEN ISNULL(HAS_PERMS_BY_NAME(DB_NAME(), 'DATABASE', 'VIEW DEFINITION'), 0) = 0
					THEN N'VIEW DEFINITION sul database'
				WHEN ISNULL(HAS_PERMS_BY_NAME('sys.sql_expression_dependencies', 'OBJECT', 'SELECT'), 0) = 0
					THEN N'SELECT su sys.sql_expression_dependencies'
				ELSE (
					SELECT TOP (1) N'SELECT su ' + t.full_name
					FROM sys.tables AS s
					CROSS APPLY (VALUES (QUOTENAME(SCHEMA_NAME(s.schema_id)) + '.' + QUOTENAME(s.name))) AS t(full_name)
					WHERE s.is_ms_shipped = 0 AND ISNULL(HAS_PERMS_BY_NAME(t.full_name, 'OBJECT', 'SELECT'), 0) = 0
				)
			END
			""";
		if (command.ExecuteScalar() is string missing)
			throw new IOException($"Impossibile esportare il database. Manca il permesso {missing}.");
	}

	private static string DefaultBackupFolder(SqlConnection connection)
	{
		using var command = connection.CreateCommand();
		command.CommandText = """
			SELECT SERVERPROPERTY('InstanceDefaultBackupPath'),
			       SERVERPROPERTY('ComputerNamePhysicalNetBIOS'), SERVERPROPERTY('IsLocalDB')
			""";
		using var reader = command.ExecuteReader();
		reader.Read();
		if (reader[0] is not string folder || string.IsNullOrWhiteSpace(folder))
			return reader[2] is 1 ? Path.GetTempPath() : throw new IOException("Cartella predefinita non disponibile. Scegli il backup diretto sul server.");
		if (!Path.IsPathFullyQualified(folder) || (!folder.StartsWith(@"\\") &&
			!string.Equals(reader[1] as string, Environment.MachineName, StringComparison.OrdinalIgnoreCase)))
			throw new IOException("La cartella predefinita è su un altro computer. Scegli il backup diretto sul server.");
		return folder;
	}

	private string BackupNative(string name, string folder, string fileName, bool direct, Action<string>? report)
	{
		if (direct && !Path.IsPathFullyQualified(folder) && !folder.StartsWith('/'))
			throw new IOException("Indica un percorso assoluto sul server o una cartella di rete.");
		string path;
		using var connection = new SqlConnection(SqlConnectionString("master"));
		using var command = connection.CreateCommand();
		command.CommandTimeout = 0;
		command.Parameters.AddWithValue("@database", name);
		try
		{
			report?.Invoke("Connessione a SQL Server…");
			connection.Open();
			var staging = direct ? folder : DefaultBackupFolder(connection);
			path = staging.StartsWith('/') ? staging.TrimEnd('/') + "/" + fileName : Path.Combine(staging, fileName);
			command.Parameters.AddWithValue("@path", path);
			report?.Invoke("Backup completo sul server…");
			command.CommandText = "BACKUP DATABASE @database TO DISK = @path WITH COPY_ONLY, CHECKSUM";
			command.ExecuteNonQuery();
		}
		catch (SqlException ex)
		{
			throw new IOException("Backup BAK non riuscito. Controlla il permesso BACKUP DATABASE e l’accesso in scrittura del servizio SQL Server alla cartella sul server.", ex);
		}
		try
		{
			report?.Invoke("Verifica del backup BAK…");
			command.CommandText = "RESTORE VERIFYONLY FROM DISK = @path WITH CHECKSUM";
			command.ExecuteNonQuery();
		}
		catch (SqlException ex)
		{
			throw new IOException($"File creato ma verifica non riuscita. Controlla il file e i permessi di ripristino sul server. {path}", ex);
		}
		if (direct) return path;
		report?.Invoke("Spostamento del backup BAK…");
		return BackupFile.MoveBackup(path, Path.Combine(folder, fileName));
	}

	private void ExportBacpac(string name, string temp, Action<string>? report)
	{
		var settings = SqlConnectionString(name);
		report?.Invoke("Connessione al database SQL Server…");
		try
		{
			using var connection = new SqlConnection(settings);
			connection.Open();
			report?.Invoke("Verifica dei permessi su schema e tabelle…");
			CheckPermissions(connection);
		}
		catch (SqlException ex)
		{
			throw new IOException("Impossibile verificare l’accesso al database. Controlla la connessione e i permessi.", ex);
		}

		report?.Invoke("Avvio dell’esportazione BACPAC…");
		var service = new DacServices(settings);
		service.ProgressChanged += (_, e) =>
		{
			if (e.Status != DacOperationStatus.Running) return;
			var stage = e.Message switch
			{
				"Extracting schema" or "Extracting schema from database" => "Lettura dello schema",
				"Resolving references in schema model" => "Analisi delle dipendenze dello schema",
				"Validating schema model" or "Validating schema model for data package" or "Validating schema" => "Verifica dello schema",
				"Processing tables for data extraction" => "Preparazione delle tabelle",
				"Exporting data" or "Exporting data from database" or "Processing Export." => "Esportazione dei dati",
				{ } message when message.StartsWith("Processing Table '", StringComparison.Ordinal) =>
					$"Esportazione della tabella {message[18..].TrimEnd('.', '\'')}",
				_ => "Esportazione BACPAC in corso"
			};
			report?.Invoke(stage);
		};
		service.ExportBacpac(temp, name);
	}
}
