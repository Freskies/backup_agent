using System.IO;

namespace BackupAgent.Databases;

internal static class BackupFile
{
	public static string Prefix(string name)
	{
		var safe = string.Concat(name.Take(90).Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
		return $"backup_{safe}_{DateTime.Now:yyyyMMdd_HHmmss}_";
	}

	public static void CheckDestination(string folder, Action<string>? report)
	{
		report?.Invoke("Verifica della cartella di destinazione…");
		if (!Path.IsPathFullyQualified(folder) || !Directory.Exists(folder)) throw new IOException("Scegli una cartella accessibile.");
		var temp = Path.Combine(folder, $".{Guid.NewGuid():N}.partial");
		try
		{
			using var probe = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
			probe.WriteByte(0);
		}
		catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
		{
			throw new IOException("Impossibile scrivere o eliminare file nella cartella. Verifica i permessi e lo spazio disponibile.", ex);
		}
	}

	public static string Export(string name, string folder, string extension, Action<string>? report, Action<string> export)
	{
		CheckDestination(folder, report);
		var id = Guid.NewGuid().ToString("N");
		var target = Path.Combine(folder, $"{Prefix(name)}{id[..6]}{extension}");
		var temp = Path.Combine(folder, $".{id}.partial{extension}");
		try
		{
			export(temp);
			report?.Invoke("Verifica e salvataggio del file di backup…");
			if (new FileInfo(temp).Length == 0) throw new IOException("Il file di backup è vuoto.");
			File.Move(temp, target);
			return target;
		}
		finally
		{
			File.Delete(temp);
		}
	}

	internal static string MoveBackup(string source, string destination)
	{
		if (string.Equals(Path.GetFullPath(source), Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase))
			return destination;

		var partial = destination + ".partial";
		var created = false;
		try
		{
			using var input = File.OpenRead(source);
			using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None))
			{
				created = true;
				input.CopyTo(output);
				output.Flush(true);
				if (output.Length == 0 || output.Length != input.Length) throw new IOException();
			}
			File.Move(partial, destination);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			if (!created)
				throw new IOException($"Spostamento non riuscito. Il backup verificato è disponibile in {source}", ex);
			try { File.Delete(partial); }
			catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
			{
				throw new IOException($"Backup verificato in {source}. Elimina il file incompleto {partial}", cleanup);
			}
			throw new IOException($"Spostamento non riuscito. Il backup verificato è disponibile in {source}", ex);
		}
		try
		{
			File.Delete(source);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			throw new IOException($"Backup salvato in {destination}. Elimina manualmente la copia in {source}", ex);
		}
		return destination;
	}
}
