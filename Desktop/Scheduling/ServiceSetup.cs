using System.Diagnostics;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;

namespace BackupAgent.Scheduling;

internal static class ServiceSetup
{
	private static readonly string Root = Path.Combine(Environment.GetFolderPath(
		Environment.SpecialFolder.ProgramFiles), "BackupAgent");
	public static readonly string Data = Path.Combine(Root, "Tasks");
	private const string Account = @"NT SERVICE\BackupAgent";

	public static ServiceControllerStatus? Status()
	{
		using var controller = new ServiceController(BackupService.NameInWindows);
		try
		{
			return controller.Status;
		}
		catch (InvalidOperationException ex) when (ex.InnerException is System.ComponentModel.Win32Exception { NativeErrorCode: 1060 })
		{
			return null;
		}
	}

	public static void InstallOrStart()
	{
		var executable = Path.Combine(Root, "BackupAgent.exe");
		if (!string.Equals(Environment.ProcessPath, executable, StringComparison.OrdinalIgnoreCase))
			throw new IOException($"Apri come amministratore la versione pubblicata in {executable}.");
		if (Status() == null)
		{
			var command = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"))
			{
				UseShellExecute = false, CreateNoWindow = true,
				ArgumentList =
				{
					"create", BackupService.NameInWindows, "binPath=", $"\"{executable}\" --service",
					"start=", "auto", "obj=", Account, "DisplayName=", "Backup Agent"
				}
			};
			using var process = Process.Start(command) ?? throw new IOException("Impossibile avviare sc.exe.");
			process.WaitForExit();
			if (process.ExitCode != 0) throw new IOException($"Installazione non riuscita (codice {process.ExitCode}).");
		}

		var security = new DirectorySecurity();
		security.SetAccessRuleProtection(true, false);
		Grant(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl);
		Grant(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl);
		Grant(new NTAccount(Account), FileSystemRights.Modify);
		var directory = new DirectoryInfo(Data);
		if (!directory.Exists) directory.Create(security);
		else if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
			throw new IOException("La cartella dei task non può essere un collegamento.");
		else directory.SetAccessControl(security);

		if (!EventLog.SourceExists(BackupService.NameInWindows))
			EventLog.CreateEventSource(BackupService.NameInWindows, "Application");

		using var service = new ServiceController(BackupService.NameInWindows);
		service.Start();
		service.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20));
		return;

		void Grant(IdentityReference identity, FileSystemRights rights) =>
			security.AddAccessRule(new FileSystemAccessRule(identity, rights,
				InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
	}
}
