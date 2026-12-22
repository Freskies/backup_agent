# Desktop

`MainWindow.Main` inizializza SQLite e avvia l’interfaccia WPF su Windows x64 con .NET 10.
`MainWindow` raccoglie i parametri e chiama `Database.List` e `Database.Backup` in background.
La sessione conserva in memoria i parametri per riconnettersi a ogni operazione.
Usa **Aggiorna** per rileggere il catalogo. Con SQLite la selezione riguarda un solo file.

- SQL Server usa SqlClient e DacFx. Indica un’istanza come `.\SQLEXPRESS` o `server,porta`.
  La verifica del certificato è attiva per impostazione predefinita. Il BACPAC consente
  di importare schema e dati. Non sostituisce un backup nativo BAK, non comprende il log
  e può fallire su oggetti non supportati da DacFx. Sospendi le scritture durante l’esportazione.
- PostgreSQL usa psql per leggere il catalogo e pg_dump in formato personalizzato per i dati.
  Non esporta i ruoli globali del cluster.
- MySQL e MariaDB usano i rispettivi client e programmi di dump elencati nel [README](../README.md).
  Sono inclusi routine ed eventi, per cui occorrono i relativi permessi. La transazione singola
  offre coerenza per le tabelle transazionali. Evita modifiche allo schema e scritture su
  tabelle non transazionali durante il backup.
- I client esterni vengono cercati nelle installazioni standard in Program Files e nel PATH.
  Le password passano nell’ambiente del processo figlio. Usa client e percorsi affidabili.
- SQLite usa Microsoft.Data.Sqlite con winsqlite3, apre la sorgente in sola lettura
  e controlla la copia con `PRAGMA quick_check`.

I file vengono scritti con un nome temporaneo nella cartella scelta e rinominati al termine.
Il nome finale contiene il database, la data, l’ora e un identificativo per evitare sovrascritture.
In caso di errore l’app mostra un messaggio e tenta di eliminare il file parziale.
Verifica periodicamente il ripristino in un ambiente separato.

## Prova

Dalla radice esegui `dotnet run --project Desktop`, scegli SQLite e apri un file valido.
Premi **Connetti**, scegli una cartella con **Sfoglia…** e premi **Crea backup**.
Disconnettiti e apri il nuovo file SQLite con la stessa procedura.
