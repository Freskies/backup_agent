using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace BackupAgent.Scheduling;

internal static class TaskElevation
{
	public const string Argument = "--tasks";

	public static bool IsAdministrator()
	{
		using var identity = WindowsIdentity.GetCurrent();
		return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
	}

	public static async Task<bool> LaunchAsync(BackupSettings? settings, Func<ProcessStartInfo, Process?> start)
	{
		var executable = Environment.ProcessPath ?? throw new IOException();
		var info = new ProcessStartInfo(executable)
		{
			UseShellExecute = true,
			Verb = "runas",
			WorkingDirectory = AppContext.BaseDirectory,
			ArgumentList = { Argument }
		};
		var id = Guid.NewGuid();
		using var pipe = settings == null ? null : CreatePipe(id);
		if (pipe != null) info.ArgumentList.Add(id.ToString("N"));
		try
		{
			using var child = start(info) ?? throw new IOException();
			if (pipe != null)
			{
				using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
				await pipe.WaitForConnectionAsync(timeout.Token);
				if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var pid) || pid != child.Id)
					throw new IOException();
				await JsonSerializer.SerializeAsync(pipe, settings, cancellationToken: timeout.Token);
			}
			return true;
		}
		catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
		{
			return false;
		}
	}

	private static NamedPipeServerStream CreatePipe(Guid id)
	{
		var security = new PipeSecurity();
		security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
			PipeAccessRights.FullControl, AccessControlType.Deny));
		security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
			PipeAccessRights.Read, AccessControlType.Allow));
		using var user = WindowsIdentity.GetCurrent();
		security.AddAccessRule(new PipeAccessRule(user.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
		return NamedPipeServerStreamAcl.Create($"BackupAgent-{id:N}", PipeDirection.Out, 1,
			PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);
	}

	public static async Task<BackupSettings> ReceiveAsync(string token)
	{
		var id = Guid.ParseExact(token, "N");
		using var pipe = new NamedPipeClientStream(".", $"BackupAgent-{id:N}", PipeDirection.In,
			PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous);
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
		await pipe.ConnectAsync(timeout.Token);
		return await JsonSerializer.DeserializeAsync<BackupSettings>(pipe, cancellationToken: timeout.Token)
			?? throw new IOException();
	}

	[DllImport("kernel32.dll")]
	private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint clientProcessId);
}
