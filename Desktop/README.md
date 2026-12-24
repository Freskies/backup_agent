# Desktop

`MainWindow.Main` inizializza SQLite e avvia l’interfaccia WPF su Windows x64 con .NET 10.
`MainWindow` passa i parametri a [DatabaseFactory](Databases/README.md) e chiama
`IDatabase.List` e `IDatabase.Backup` in background.
La sessione conserva in memoria i parametri per riconnettersi a ogni operazione.
**Pianifica** salva una configurazione indipendente per il [servizio Windows](Scheduling/README.md).
Il menu **Pianificazione** apre la lista dei task anche senza connessione.
Entrambi i comandi richiedono i privilegi di amministratore per la sola finestra dei task.
Se annulli la richiesta di Windows, la connessione e la destinazione restano disponibili.
Con `--service`, `Main` avvia il servizio senza aprire WPF.
Usa **Aggiorna** per rileggere il catalogo. Con SQLite la selezione riguarda un solo file.
La barra di stato indica la fase in corso e il tempo trascorso dall’avvio dell’operazione.
Per i file salvati dal PC l’app prova a creare, scrivere ed eliminare un file nella cartella scelta.
Con **Cifra backup** la finestra passa il client e la chiave pubblica a
[BackupEncryption.Create](Encryption/README.md). La destinazione di lavoro del client
diventa una cartella temporanea locale. **Strumenti → Genera chiavi** e **Strumenti → Decifra backup**
sono disponibili anche senza connessione al database.

All’avvio e a ogni cambio di motore `MainWindow.FindInstances` cerca in background i server
con [InstanceDiscovery](Databases/README.md), senza proporre un server predefinito.
Il campo **Server** è una casella modificabile: l’elenco contiene le istanze trovate e
la prima compila il campo se è ancora vuoto. Quello che scrivi non viene mai sostituito.
Per SQL Server compaiono prima le istanze locali e poi, in coda, quelle visibili in rete.
Se non trova nulla la barra di stato lo segnala e puoi digitare il server a mano.
Con SQLite non c’è ricerca: scegli il file.

- SQL Server usa SqlClient e DacFx. Indica un’istanza come `.\SQLEXPRESS` o `server,porta`.
  Il formato predefinito **Backup con trasferimento locale (.bak)** usa `BACKUP DATABASE` con `COPY_ONLY`
  e `CHECKSUM`, seguito da `RESTORE VERIFYONLY`. Servono i permessi di backup e verifica.
  SQL Server scrive e legge nella cartella indicata da `SERVERPROPERTY('InstanceDefaultBackupPath')`.
  Se LocalDB non la indica, l’app usa la cartella temporanea dell’utente.
  L’utente Windows deve poter leggere ed eliminare il BAK in quella cartella.
  Dopo la verifica l’app copia il BAK nella destinazione scelta, controlla la dimensione,
  rinomina il file e solo allora elimina l’originale. Prevedi spazio per entrambe le copie.
  Se le cartelle coincidono il file resta al suo posto. Se il trasferimento fallisce,
  il messaggio indica dove recuperare il backup verificato.
  Per un’istanza remota serve una cartella predefinita UNC accessibile dal PC.
  In alternativa scegli **Backup diretto sul server (.bak)** e digita il percorso di una cartella accessibile
  al servizio SQL Server, ad esempio `D:\Backup` sul server o `\\archivio\backup` in rete.
  In questa modalità **Sfoglia** è disabilitato.
  Con **Schema e dati (.bacpac)**, prima di avviare DacFx, l’app controlla `VIEW DEFINITION` sul database e `SELECT` su
  `sys.sql_expression_dependencies` e sulle tabelle utente visibili. Indica il primo permesso
  mancante. Restrizioni sulle singole colonne o permessi modificati durante il backup
  possono comunque interrompere l’esportazione. La barra mostra la tabella in corso
  quando DacFx la segnala in un formato riconosciuto.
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

Per i trasferimenti sul PC l’app usa un nome temporaneo nella cartella scelta e rinomina il file al termine.
Il nome finale contiene il database, la data, l’ora e un identificativo per evitare sovrascritture.
In caso di errore l’app mostra un messaggio e tenta di eliminare il file temporaneo locale.
Verifica periodicamente il ripristino in un ambiente separato.

## Prova

Dalla radice esegui `dotnet run --project Desktop`, scegli SQLite e apri un file valido.
Premi **Connetti**, scegli una cartella con **Sfoglia** e premi **Crea backup**.
Disconnettiti e apri il nuovo file SQLite con la stessa procedura.
