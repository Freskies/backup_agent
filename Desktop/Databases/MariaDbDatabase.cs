namespace BackupAgent.Databases;

internal sealed class MariaDbDatabase(string host, string port, string user, string password)
	: MySqlDatabaseBase(host, port, user, password, new DatabaseClientRunner("", "MariaDB*"), "mariadb", "mariadb-dump");
