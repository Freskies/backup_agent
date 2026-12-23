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
Per SQL Server il formato predefinito è **Backup completo (.bak)**. L’app sposta il backup
verificato dalla cartella predefinita dell’istanza alla destinazione scelta sul PC.
Se la cartella dell’istanza è remota e non condivisa, scegli **Backup diretto sul server (.bak)**
e inserisci un percorso sul server. Per esportare schema e dati scegli **Schema e dati (.bacpac)**.
**Sfoglia…** mostra sempre le cartelle del PC. Premi **Crea backup**.
Per cambiare server premi **Disconnetti**. I file prodotti non sono cifrati dall’app.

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
- [Databases](Desktop/Databases/README.md) gestisce le connessioni e i backup dei cinque motori.
- [Tests](Tests/README.md) usa il codice di Desktop per controllare i file generati.
