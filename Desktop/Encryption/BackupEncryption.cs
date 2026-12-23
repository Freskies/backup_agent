using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using BackupAgent.Databases;

namespace BackupAgent.Encryption;

internal static class BackupEncryption
{
	private const int RsaBits = 3072;
	private const int WrappedSize = RsaBits / 8;
	private const int BlockSize = 1024 * 1024;
	private const int TagSize = 16;
	private static ReadOnlySpan<byte> Magic => "BAE1"u8;

	public static string GenerateKeys(string privatePath, string password)
	{
		if (string.IsNullOrWhiteSpace(password)) throw new IOException("Inserisci una password per la chiave privata.");
		var publicPath = Path.ChangeExtension(privatePath, "public.pem");
		using var rsa = RSA.Create(RsaBits);
		var parameters = new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 600_000);
		var pem = rsa.ExportEncryptedPkcs8PrivateKeyPem(password, parameters);
		Publish(privatePath, pem, WritePem);
		try
		{
			Publish(publicPath, rsa.ExportSubjectPublicKeyInfoPem(), WritePem);
			return publicPath;
		}
		catch
		{
			File.Delete(privatePath);
			throw;
		}
	}

	private static void WritePem(Stream stream, string pem)
	{
		using var writer = new StreamWriter(stream, leaveOpen: true);
		writer.WriteLine(pem);
	}

	public static string Create(IDatabase client, string name, string folder, string customerPublic,
		Action<string>? report = null, string? servicePublic = null)
	{
		if (client is SqlServerDatabase { Format: SqlBackupFormat.ServerBak })
			throw new IOException("Per la cifratura scegli una destinazione sul PC.");
		BackupFile.CheckDestination(folder, report);
		var key = RandomNumberGenerator.GetBytes(32);
		try
		{
			var customer = Wrap(key, customerPublic);
			var service = servicePublic == null ? null : Wrap(key, servicePublic);
			var staging = Directory.CreateTempSubdirectory("BackupAgent-");
			string target;
			try
			{
				var source = client.Backup(name, staging.FullName, report);
				target = Path.Combine(folder, Path.GetFileName(source) + ".enc");
				report?.Invoke("Cifratura del backup");
				using var input = File.OpenRead(source);
				var header = new byte[13 + customer.Length + (service?.Length ?? 0)];
				Magic.CopyTo(header);
				header[4] = (byte)(service == null ? 1 : 2);
				BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(5), input.Length);
				customer.CopyTo(header, 13);
				service?.CopyTo(header, 13 + customer.Length);
				Publish(target, input, (output, sourceStream) =>
				{
					output.Write(header);
					Transform(sourceStream, output, key, header, false);
				});
			}
			catch (Exception ex)
			{
				DeleteStaging(staging, ex);
				throw;
			}

			DeleteStaging(staging);
			return target;
		}
		finally
		{
			CryptographicOperations.ZeroMemory(key);
		}
	}

	private static void DeleteStaging(DirectoryInfo staging, Exception? backupError = null)
	{
		try
		{
			staging.Delete(true);
		}
		catch (Exception cleanupError) when (cleanupError is IOException or UnauthorizedAccessException)
		{
			var instruction = $"Elimina la copia temporanea in chiaro in {staging.FullName}";
			if (backupError == null) throw new IOException(instruction, cleanupError);

			var message = backupError is IOException ? backupError.Message : "Backup non riuscito.";
			throw new IOException($"{message}{Environment.NewLine}{instruction}",
				new AggregateException(backupError, cleanupError));
		}
	}

	private static byte[] Wrap(byte[] key, string publicPath)
	{
		using var rsa = RSA.Create();
		try
		{
			var pem = File.ReadAllText(publicPath).Trim();
			if (!pem.StartsWith("-----BEGIN PUBLIC KEY-----", StringComparison.Ordinal) ||
				!pem.EndsWith("-----END PUBLIC KEY-----", StringComparison.Ordinal)) throw new CryptographicException();
			rsa.ImportFromPem(pem);
			return rsa.KeySize != RsaBits
				? throw new CryptographicException()
				: rsa.Encrypt(key, RSAEncryptionPadding.OaepSHA256);
		}
		catch (Exception ex) when (ex is CryptographicException or ArgumentException)
		{
			throw new IOException("Scegli una chiave pubblica RSA a 3072 bit in formato PEM.", ex);
		}
	}

	public static void Decrypt(string source, string destination, string privatePath, string password)
	{
		using var rsa = RSA.Create();
		try
		{
			rsa.ImportFromEncryptedPem(File.ReadAllText(privatePath), password);
			using var input = File.OpenRead(source);
			var prefix = new byte[13];
			input.ReadExactly(prefix);
			if (!prefix.AsSpan(0, 4).SequenceEqual(Magic) || prefix[4] is not (1 or 2))
				throw new IOException("Formato del backup cifrato non riconosciuto.");
			var header = new byte[prefix.Length + prefix[4] * WrappedSize];
			prefix.CopyTo(header, 0);
			input.ReadExactly(header.AsSpan(prefix.Length));
			var key = Unwrap(rsa, header.AsSpan(prefix.Length));
			try
			{
				Publish(destination, input, (output, sourceStream) => Transform(sourceStream, output, key, header, true));
			}
			finally
			{
				CryptographicOperations.ZeroMemory(key);
			}
		}
		catch (Exception ex) when (ex is CryptographicException or ArgumentException or EndOfStreamException)
		{
			throw new IOException("Decifratura non riuscita. Controlla chiave privata, password e integrità del file.",
				ex);
		}
	}

	private static byte[] Unwrap(RSA rsa, ReadOnlySpan<byte> recipients)
	{
		while (!recipients.IsEmpty)
		{
			try
			{
				return rsa.Decrypt(recipients[..WrappedSize], RSAEncryptionPadding.OaepSHA256);
			}
			catch (CryptographicException)
			{
				recipients = recipients[WrappedSize..];
			}
		}

		throw new CryptographicException();
	}

	private static void Transform(Stream input, Stream output, byte[] key, byte[] header, bool decrypt)
	{
		var remaining = BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(5));
		if (remaining <= 0 || key.Length != 32) throw new CryptographicException();
		using var aes = new AesGcm(key, TagSize);
		var buffer = new byte[BlockSize];
		Span<byte> tag = stackalloc byte[TagSize];
		Span<byte> nonce = stackalloc byte[12];
		nonce.Clear();
		// Each file has a fresh key. The block index binds order and the header binds total length.
		try
		{
			for (ulong index = 0; remaining > 0; index++)
			{
				BinaryPrimitives.WriteUInt64BigEndian(nonce[4..], index);
				var block = buffer.AsSpan(0, (int)Math.Min(remaining, BlockSize));
				input.ReadExactly(block);
				if (decrypt)
				{
					input.ReadExactly(tag);
					aes.Decrypt(nonce, block, tag, block, header);
					output.Write(block);
				}
				else
				{
					aes.Encrypt(nonce, block, block, tag, header);
					output.Write(block);
					output.Write(tag);
				}

				remaining -= block.Length;
			}

			if (input.ReadByte() != -1) throw new CryptographicException();
		}
		finally
		{
			CryptographicOperations.ZeroMemory(buffer);
		}
	}

	private static void Publish<T>(string target, T state, Action<Stream, T> write)
	{
		var temp = Path.Combine(Path.GetDirectoryName(target)!, $".{Guid.NewGuid():N}.partial");
		var created = false;
		try
		{
			using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
			{
				created = true;
				write(output, state);
				output.Flush(true);
			}

			File.Move(temp, target);
		}
		finally
		{
			if (created) File.Delete(temp);
		}
	}
}