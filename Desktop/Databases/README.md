# Databases

[DatabaseFactory.Create](DatabaseFactory.cs) riceve il motore e i parametri di connessione
da [Desktop](../README.md) e restituisce un [IDatabase](IDatabase.cs).
`List` restituisce i database accessibili e `Backup` riceve nome e cartella e restituisce
il percorso del backup. Entrambi accettano una funzione per comunicare l’avanzamento.

- `SqlServerDatabase` usa SqlClient per creare e verificare i BAK e DacFx per esportare i BACPAC.
  La finestra imposta `Format` prima di ogni backup, anche a connessione già avvenuta.
- `SqliteDatabase` apre il file con Microsoft.Data.Sqlite e verifica la copia con `PRAGMA quick_check`.
- `PostgreSqlDatabase` usa `psql` e `pg_dump`.
- `MySqlDatabase` e `MariaDbDatabase` condividono query e opzioni in `MySqlDatabaseBase`.
  La prima usa `mysql` e `mysqldump`, la seconda `mariadb` e `mariadb-dump`.

`DatabaseClientRunner` cerca gli eseguibili nelle cartelle di installazione e nel PATH.
Se un client termina con un errore, segnala il codice di uscita tramite `IOException`.
`BackupFile` controlla la destinazione locale e rinomina le esportazioni temporanee
solo se non sono vuote. Se lo spostamento di un BAK fallisce, conserva l’originale
verificato e ne indica il percorso. Il BAK diretto resta sul server.

Dalla radice esegui `dotnet run --project Tests -c Release` per verificare la selezione
dei motori, la copia SQLite e lo spostamento dei BAK. I [test di integrazione](../../Tests/README.md)
descrivono i requisiti per provare i server.
