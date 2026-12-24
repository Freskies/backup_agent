using System.IO;
using System.Net.Sockets;
using System.ServiceProcess;
using Microsoft.Data.Sql;
using Microsoft.Win32;

namespace BackupAgent.Databases;

/// <summary>Finds the database servers installed on this PC or reachable from it. Every method returns an empty list on failure.</summary>
internal static class InstanceDiscovery
{
	private const string SqlServerInstances = @"SOFTWARE\Microsoft\Microsoft SQL Server\Instance Names\SQL";
	private const string DefaultSqlServerInstance = "MSSQLSERVER";
	private static readonly TimeSpan ProbeTimeout = TimeSpan.FromMilliseconds(700);

	/// <summary>Reads the SQL Server instances registered on this PC (64 and 32 bit), as <c>localhost</c> or <c>.\NAME</c>.</summary>
	public static string[] FindSqlServerLocal()
	{
		var hosts = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
		{
			try
			{
				using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
				using var key = root.OpenSubKey(SqlServerInstances);
				if (key == null) continue;
				foreach (var name in key.GetValueNames())
					hosts.Add(name.Equals(DefaultSqlServerInstance, StringComparison.OrdinalIgnoreCase) ? "localhost" : $@".\{name}");
			}
			catch (Exception)
			{
				// An unreadable registry view only means fewer results.
			}
		}
		return [.. hosts];
	}

	/// <summary>Asks the network for SQL Server instances. It is slow, so stop waiting with the token. Instances of this PC are skipped.</summary>
	public static async Task<string[]> FindSqlServerNetworkAsync(CancellationToken token)
	{
		try
		{
			var table = await Task.Run(() => SqlDataSourceEnumerator.Instance.GetDataSources(), token).WaitAsync(token);
			var hosts = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (System.Data.DataRow row in table.Rows)
			{
				var server = row["ServerName"] as string;
				var instance = row["InstanceName"] as string;
				if (string.IsNullOrWhiteSpace(server) || server.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)) continue;
				hosts.Add(string.IsNullOrWhiteSpace(instance) ? server : $@"{server}\{instance}");
			}
			return [.. hosts];
		}
		catch (OperationCanceledException)
		{
			throw;
		}
		catch (Exception)
		{
			return [];
		}
	}

	/// <summary>Looks for PostgreSQL, MySQL or MariaDB on this PC through its Windows service and its standard port.</summary>
	public static async Task<string[]> FindServerAsync(Engine engine, CancellationToken token)
	{
		var (service, port) = engine switch
		{
			Engine.PostgreSql => ("postgresql", 5432),
			Engine.MySql => ("mysql", 3306),
			Engine.MariaDb => ("mariadb", 3306),
			_ => throw new ArgumentOutOfRangeException(nameof(engine))
		};
		var installed = await Task.Run(() => HasService(service), token);
		// MySQL and MariaDB share the port: an open port counts only when no service names the other one.
		var otherFamilyMember = engine is Engine.MySql or Engine.MariaDb && await Task.Run(() => HasService("mysql") || HasService("mariadb"), token);
		var found = installed || !otherFamilyMember && await IsOpenAsync(port, token);
		return found ? ["localhost"] : [];
	}

	private static bool HasService(string prefix)
	{
		try
		{
			var services = ServiceController.GetServices();
			try
			{
				return services.Any(service => service.ServiceName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
			}
			finally
			{
				foreach (var service in services) service.Dispose();
			}
		}
		catch (Exception)
		{
			return false;
		}
	}

	private static async Task<bool> IsOpenAsync(int port, CancellationToken token)
	{
		using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
		timeout.CancelAfter(ProbeTimeout);
		try
		{
			using var client = new TcpClient();
			await client.ConnectAsync("localhost", port, timeout.Token);
			return true;
		}
		catch (OperationCanceledException) when (!token.IsCancellationRequested)
		{
			return false;
		}
		catch (Exception ex) when (ex is SocketException or IOException)
		{
			return false;
		}
	}
}
