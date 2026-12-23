# Cifratura locale dei backup

Il modulo usa System.Security.Cryptography di .NET 10. Funziona senza account o servizi
esterni. L’interfaccia attuale autorizza soltanto il cliente.

## Primo utilizzo e recupero

1. Su un PC fidato del cliente apri **Genera chiavi** e scegli un nome nuovo,
   ad esempio `cliente.pem`. Imposta una password lunga e unica di almeno 12 caratteri.
   `BackupEncryption.GenerateKeys` salva la chiave privata protetta da password e
   la chiave pubblica `cliente.public.pem` nella stessa cartella.
2. Custodisci la privata anche su un supporto separato e conserva la password in un
   gestore di password. Se perdi una delle due non puoi recuperare i backup.
   Conserva le vecchie chiavi finché esistono backup che ne dipendono.
3. Trasferisci sul PC di backup solo la pubblica e verificane la provenienza.
   Seleziona **Cifra backup** e scegli la pubblica quando avvii il backup.
   L’opzione è disattivata a ogni avvio. Il nome del database e la data restano visibili
   nel nome del file, ad esempio `backup_archivio_20261223_120000_012345.sqlite.enc`.
4. Prova subito **Decifra backup** su un PC fidato. Scegli il file `.enc`, la privata,
   un nuovo percorso per il file in chiaro e inserisci la password. Verifica il risultato
   con il motore originale. La decifratura non importa i dati nel database.

## File temporanei e gestione degli errori

`BackupEncryption.Create` controlla la pubblica prima di chiamare `IDatabase.Backup`.
Il client genera una copia in chiaro in una sottocartella `BackupAgent-*` della cartella
temporanea dell’utente. Prevedi spazio per questa copia e per il file cifrato.
Per BAK, SQL Server crea prima il file in chiaro nella cartella dell’istanza.
Restano valide le [indicazioni sul recupero del BAK](../README.md) in caso di errore.
Il BAK diretto sul server viene rifiutato perché il PC potrebbe non poterlo leggere.

Il modulo elimina la cartella di lavoro al termine anche in caso di errore e segnala
se la pulizia fallisce. Se falliscono sia il backup sia la pulizia, l’eccezione
`IOException` contiene una `AggregateException` con entrambi gli errori, in quest’ordine.
Il messaggio indica anche la cartella da eliminare.
Usa volumi protetti e controlla i residui dopo un arresto
improvviso, compresi i file `.partial` in chiaro durante la decifratura.
La cancellazione ordinaria non garantisce la rimozione fisica dei dati.
`Decrypt` pubblica il risultato solo dopo la verifica di tutti i blocchi.
Una password o chiave errata, dati corrotti o un nome già occupato interrompono
l’operazione senza sovrascrivere file esistenti.

## Formato BAE1

Il formato è specifico di Backup Agent. Conserva una versione compatibile per il recupero.

- Chiavi RSA a 3072 bit in PEM, pubblica SPKI e privata PKCS#8 cifrata con AES-256-CBC
  e PBKDF2-HMAC-SHA256 con 600 000 iterazioni.
- Intestazione con firma di formato ASCII `BAE1`, numero di destinatari su un byte,
  lunghezza originale Int64 little-endian e una copia della chiave casuale AES-256
  per file cifrata con RSA-OAEP-SHA256 per ciascun destinatario (384 byte ciascuna).
- Blocchi da 1 MiB, ultimo eventualmente più corto, ciascuno seguito dal tag GCM
  di 16 byte. Il nonce è composto da quattro byte zero e dall’indice del blocco
  a partire da zero su otto byte big-endian. L’intera intestazione è autenticata
  come dato associato a ogni blocco. Il formato non certifica l’identità del mittente.
- Il parametro facoltativo `servicePublic` permette di aggiungere un secondo destinatario
  alla creazione. Ciascuna privata può recuperare da sola lo stesso backup.
  Desktop non passa questo parametro. Un futuro servizio non ottiene accesso retroattivo.

Esegui `dotnet run --project Tests -c Release` dalla radice e verifica `Backup encryption OK`.
