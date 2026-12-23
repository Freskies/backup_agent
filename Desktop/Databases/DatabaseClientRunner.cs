using System.Diagnostics;
using System.IO;
using System.Text;

namespace BackupAgent.Databases;

internal sealed class DatabaseClientRunner(string directory, string pattern = "*")
{
	public ProcessStartInfo Create(string tool)
	{
		return new ProcessStartInfo(FindTool(tool))
		{
			UseShellExecute = false,
			CreateNoWindow = true,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			RedirectStandardInput = true,
			StandardOutputEncoding = Encoding.UTF8
		};
	}

	public static string Run(ProcessStartInfo info, string[] arguments)
	{
		var tool = Path.GetFileNameWithoutExtension(info.FileName);
		foreach (var argument in arguments) info.ArgumentList.Add(argument);
		using var process = Process.Start(info) ?? throw new IOException($"Avvio di {tool} non riuscito.");
		process.StandardInput.Close();
		var output = process.StandardOutput.ReadToEndAsync();
		var error = process.StandardError.ReadToEndAsync();
		process.WaitForExit();
		Task.WaitAll(output, error);
		return process.ExitCode != 0 ? throw new IOException($"{tool} ha restituito un errore ({process.ExitCode}). Verifica server, credenziali, permessi e versione del client.") : output.Result;
	}

	private string FindTool(string tool)
	{
		var root = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
		var parent = Path.Combine(root, directory);
		var installed = Directory.Exists(parent)
			? Directory.GetDirectories(parent, pattern)
				.OrderByDescending(d => int.TryParse(Path.GetFileName(d), out var version) ? version : 0)
				.ThenByDescending(d => d, StringComparer.Ordinal)
				.Select(d => Path.Combine(d, "bin"))
			: [];
		var paths = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';');
		return installed.Concat(paths).Where(Path.IsPathFullyQualified)
			.Select(d => Path.Combine(d, tool + ".exe")).FirstOrDefault(File.Exists)
			?? throw new IOException($"Installa il client con {tool}.exe o aggiungi la sua cartella al PATH e riavvia l’app.");
	}
}
