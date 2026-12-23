namespace BackupAgent.Databases;

internal sealed class MySqlDatabase(string host, string port, string user, string password)
	: MySqlDatabaseBase(host, port, user, password, new DatabaseClientRunner("MySQL"), "mysql", "mysqldump");
