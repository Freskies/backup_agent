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

	internal static void CopyApplication(string source, string destination)
	{
		var options = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
		CopyDirectory(new DirectoryInfo(source), destination, true);

		void CopyDirectory(DirectoryInfo input, string output, bool top)
		{
			if ((Directory.CreateDirectory(output).Attributes & FileAttributes.ReparsePoint) != 0)
				throw new IOException("La cartella del servizio non può essere un collegamento.");
			foreach (var file in input.EnumerateFiles("*", options))
			{
				if (file.Extension != ".dll" && !(top && file.Name is "BackupAgent.exe" or
					"BackupAgent.deps.json" or "BackupAgent.runtimeconfig.json")) continue;
				var target = Path.Combine(output, file.Name);
				if (File.Exists(target) && (File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0)
					throw new IOException("I file del servizio non possono essere collegamenti.");
				file.CopyTo(target, true);
			}
			foreach (var child in input.EnumerateDirectories("*", options))
			{
				if (top && child.Name != "runtimes" && !child.EnumerateFiles("*.resources.dll", options).Any()) continue;
				CopyDirectory(child, Path.Combine(output, child.Name), false);
			}
		}
	}

	public static void InstallOrStart()
	{
		if ((Directory.CreateDirectory(Root).Attributes & FileAttributes.ReparsePoint) != 0)
			throw new IOException("La cartella di Backup Agent non può essere un collegamento.");
		if (Status() == null)
		{
			var executable = Path.Combine(Root, "BackupAgent.exe");
			if (!string.Equals(Environment.ProcessPath, executable, StringComparison.OrdinalIgnoreCase))
				CopyApplication(AppContext.BaseDirectory, Root);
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
