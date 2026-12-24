# Backup Agent

App desktop per Windows x64 per elencare i database accessibili e salvarne uno sul PC o sul server.

## Avvio

Apri `BackupAgent.slnx` in Rider e seleziona **Backup Agent** nella barra degli strumenti e premi **Run**, oppure usa l’SDK .NET 10 da PowerShell.

```powershell
dotnet build BackupAgent.slnx -c Release
dotnet run --project Desktop -c Release
```

Dopo la compilazione puoi aprire direttamente `Desktop\bin\Release\net10.0-windows\BackupAgent.exe`.
Mantieni accanto all’eseguibile le dipendenze generate. Per eseguirlo serve .NET Desktop Runtime 10 x64.

Scegli il motore, imposta la connessione e premi **Connetti**. Seleziona un database.
Per SQL Server il formato predefinito è **Backup con trasferimento locale (.bak)**. L’app sposta il backup
verificato dalla cartella predefinita dell’istanza alla destinazione scelta sul PC.
Se la cartella dell’istanza è remota e non condivisa, scegli **Backup diretto sul server (.bak)**
e inserisci un percorso sul server. Per esportare schema e dati scegli **Schema e dati (.bacpac)**.
**Sfoglia** è disabilitato per il backup diretto sul server. Premi **Crea backup**.
Per cambiare server premi **Disconnetti**.

Per eseguire backup anche con l’app chiusa, segui la [guida al servizio Windows](Desktop/Scheduling/README.md).
Avvia Backup Agent normalmente. Windows chiede i privilegi di amministratore quando apri
**Pianificazione → Task pianificati** o premi **Pianifica**. Dalla lista dei task puoi
installare e avviare il servizio anche da Rider. L’app copia i file in `%ProgramFiles%\BackupAgent`.
Dopo aver scelto database e destinazione, premi **Pianifica**, imposta nome, ora locale
e intervallo in minuti, ore o giorni. Premi **Installa e salva** al primo utilizzo.

La cifratura è facoltativa e funziona offline. Sul PC del cliente usa **Strumenti → Genera chiavi**
e custodisci la chiave privata e la password separatamente. Sul PC di backup seleziona
**Cifra backup**, premi **Crea backup cifrato** e scegli la chiave pubblica del cliente.
Per recuperare il file originale usa **Strumenti → Decifra backup**. Il backup diretto sul server
non supporta questa opzione. Leggi la [guida alla cifratura](Desktop/Encryption/README.md)
per la gestione delle copie temporanee e delle chiavi.

| Motore | Requisiti | Risultato |
| --- | --- | --- |
| SQL Server | Autenticazione Windows o SQL e [permessi per il formato scelto](Desktop/README.md) | Backup completo BAK sul PC o sul server, esportazione BACPAC sul PC |
| PostgreSQL | `psql` e `pg_dump` compatibili con il server, accesso al database `postgres` | Archivio personalizzato per `pg_restore` |
| MySQL | `mysql` e `mysqldump` | Script SQL |
| MariaDB | `mariadb` e `mariadb-dump` | Script SQL |
| SQLite | File locale leggibile, motore SQLite di Windows | Copia SQLite verificata |

Per eseguire il test di base con un database temporaneo usa `dotnet run --project Tests`.

## Come orientarsi

- [AGENTS.md](AGENTS.md) raccoglie le regole di lavoro e rimanda alle guide in `documentation/`.
- [Configurazione di Rider](documentation/formatting.md) spiega come applicare lo stile condiviso.
- [Struttura e README](documentation/structure.md) descrive come documentare un nuovo modulo.

## Moduli

- [Desktop](Desktop/README.md) gestisce l’interfaccia e la sessione di lavoro.
- [Scheduling](Desktop/Scheduling/README.md) gestisce i task persistenti e il servizio Windows.
- [Databases](Desktop/Databases/README.md) gestisce le connessioni e i backup dei cinque motori.
- [Encryption](Desktop/Encryption/README.md) genera le chiavi, cifra i backup locali e recupera i file originali.
- [Tests](Tests/README.md) usa il codice di Desktop per controllare i file generati.
