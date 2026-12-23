namespace BackupAgent.Databases;

internal interface IDatabase
{
	string[] List(Action<string>? report = null);
	string Backup(string name, string folder, Action<string>? report = null);
}
