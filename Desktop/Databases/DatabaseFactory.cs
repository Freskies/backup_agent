namespace BackupAgent.Databases;

internal enum Engine { SqlServer, PostgreSql, MySql, MariaDb, Sqlite }

internal static class DatabaseFactory
{
	public static IDatabase Create(Engine engine, string host, string port, string user, string password,
		bool integrated = false, bool trust = false) => engine switch
	{
		Engine.SqlServer => new SqlServerDatabase(host, user, password, integrated, trust),
		Engine.PostgreSql => new PostgreSqlDatabase(host, port, user, password),
		Engine.MySql => new MySqlDatabase(host, port, user, password),
		Engine.MariaDb => new MariaDbDatabase(host, port, user, password),
		Engine.Sqlite => new SqliteDatabase(host),
		_ => throw new ArgumentOutOfRangeException(nameof(engine))
	};
}
