# Tests

`Program.Main` esegue controlli di integrazione su Windows x64 con .NET 10.
Il progetto referenzia Desktop. Una verifica fallita genera un’eccezione e un codice di uscita
diverso da zero. La cartella temporanea dei backup viene rimossa alla fine.

Esegui dalla radice `dotnet run --project Tests`. `CheckElevation` simula il lancio e
il rifiuto della richiesta UAC. Verifica il trasferimento tramite named pipe tra due processi.
Per provare UAC da un account senza elevazione, annulla **Task pianificati** e verifica
che la finestra principale sia utilizzabile. Poi conferma **Pianifica** e verifica
database e destinazione nella finestra dei task.

Con un orologio simulato, `CheckSchedule`
verifica persistenza, protezione delle credenziali, pausa, ripresa, errore, recupero di una
scadenza, ripetizione ed eliminazione. Controlla anche l’anteprima dell’ora, il cambio
all’ora legale e la copia del servizio in una cartella temporanea.
Attendi `Scheduled backups OK`. La prova non installa
il servizio. Per verificarlo segui la [guida alla pianificazione](../Desktop/Scheduling/README.md).
Il test crea un database SQLite con WAL,
controlla la sequenza delle fasi, produce due copie, modifica la sorgente e verifica che la prima copia conservi il dato originale.
Controlla anche il formato BAK predefinito e il passaggio a BACPAC e a PostgreSQL.
Verifica lo spostamento del BAK, la coincidenza dei percorsi, la conservazione dei file
in caso di conflitto e il controllo della destinazione prima della connessione.
Verifica che `DatabaseFactory` restituisca il tipo previsto per ogni motore senza aprire connessioni.
`CheckEncryption` crea chiavi temporanee e verifica il recupero di un backup SQLite su più
blocchi, con uno e due destinatari. Controlla chiavi e password errate, alterazioni,
troncamenti, conflitti tra file e il blocco del BAK diretto con cifratura.
Un file bloccato simula il fallimento della pulizia dopo un errore di backup.
Il test verifica che restino disponibili entrambi gli errori e il percorso da eliminare.
I risultati attesi sono `Backup encryption OK`, `SQLite OK`, `Database factory OK`,
`Instance discovery OK`, `BAK move OK`, `BAK destination check OK` e `SQL format selection OK`.
`CheckDiscovery` verifica che la finestra non proponga un server predefinito, che la ricerca restituisca
host nel formato atteso e che una ricerca in rete già annullata si interrompa.

Opzioni aggiuntive da passare dopo `--` al comando precedente

- `--preview` genera `preview.png` nella cartella di compilazione dei test.
- `--localdb` richiede un’istanza SQL Server LocalDB di prova chiamata `BackupAgentSmoke`.
  Crea un database con nome casuale, ne controlla la visibilità e verifica che il controllo
  preliminare identifichi una tabella con permesso di lettura negato. Crea un BAK,
  verifica lo spostamento nella cartella scelta e l’assenza della copia originale, elimina
  il dato di prova e controlla che il ripristino lo recuperi. Esporta e apre il BACPAC,
  controlla la segnalazione della tabella in corso e rimuove il database creato.
- `--postgres` richiede un server di prova su `127.0.0.1:55483` con utente `backup_test`,
  password nella variabile `BACKUP_TEST_PASSWORD` e client PostgreSQL installati.
  Controlla l’elenco e la firma dell’archivio del database `postgres`.

Per MySQL e MariaDB prova con un database di test contenente una tabella con dati.
Avvia Desktop, seleziona il motore, inserisci i dati di accesso e premi **Connetti**.
Seleziona il database, scegli la cartella e crea il backup. Importa il file SQL in
un’istanza vuota di prova e confronta le righe con la sorgente.
