# Tests

`Program.Main` esegue controlli di integrazione su Windows x64 con .NET 10.
Il progetto referenzia Desktop. Una verifica fallita genera un’eccezione e un codice di uscita
diverso da zero. La cartella temporanea dei backup viene rimossa alla fine.

Esegui dalla radice `dotnet run --project Tests`. Il test crea un database SQLite con WAL,
produce due copie, modifica la sorgente e verifica che la prima copia conservi il dato originale.
Il risultato atteso è `SQLite OK`.

Opzioni aggiuntive da passare dopo `--` al comando precedente

- `--preview` genera `preview.png` nella cartella di compilazione dei test.
- `--localdb` richiede un’istanza SQL Server LocalDB di prova chiamata `BackupAgentSmoke`.
  Crea un database con nome casuale, ne controlla la visibilità, esporta e apre il BACPAC,
  poi rimuove il database creato.
- `--postgres` richiede un server di prova su `127.0.0.1:55483` con utente `backup_test`,
  password nella variabile `BACKUP_TEST_PASSWORD` e client PostgreSQL installati.
  Controlla l’elenco e la firma dell’archivio del database `postgres`.

Per MySQL e MariaDB prova con un database di test contenente una tabella con dati.
Avvia Desktop, seleziona il motore, inserisci i dati di accesso e premi **Connetti**.
Seleziona il database, scegli la cartella e crea il backup. Importa il file SQL in
un’istanza vuota di prova e confronta le righe con la sorgente.
