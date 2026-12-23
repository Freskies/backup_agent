# Pianificazione dei backup

## Installazione su Windows x64

Con .NET 10 Desktop Runtime e SDK .NET 10, pubblica dalla radice in PowerShell x64
come amministratore. Usa una cartella dedicata con i permessi predefiniti di Program Files.
Per aggiornare, chiudi l’app e arresta prima il servizio con `Stop-Service BackupAgent`.
Conserva la sottocartella `Tasks`.

```powershell
dotnet publish Desktop -c Release --self-contained false -o "$env:ProgramFiles\BackupAgent"
```

Avvia `%ProgramFiles%\BackupAgent\BackupAgent.exe` da Esplora file senza elevazione.
Windows chiede i privilegi di amministratore quando apri **Task pianificati** o premi
**Pianifica**. Se annulli, puoi continuare a usare la finestra principale.
Se hai già avviato il programma come amministratore, la finestra si apre direttamente.

1. In **Pianificazione → Task pianificati** premi **Installa e avvia servizio**.
   `ServiceSetup` registra con `sc.exe` l’eseguibile pubblicato con l’argomento
   `--service`, l’avvio automatico e l’account virtuale `NT SERVICE\BackupAgent`.
2. Concedi a questo account la lettura del file SQLite e della chiave pubblica,
   e la modifica della cartella di destinazione. Proteggi la chiave pubblica da modifiche.
   Per SQL Server con autenticazione Windows autorizza l’identità del servizio sul server.
   Per risorse remote in dominio viene normalmente usato l’account computer.
   Usa percorsi UNC e installa i client nel PATH di sistema. Una prova manuale usa
   l’account interattivo e non dimostra che il servizio abbia gli stessi permessi.
3. Per una prova scegli un database SQLite di test, connettiti e scegli una cartella.
   Premi **Pianifica**, imposta un minuto e premi **Salva task**. Chiudi l’app.
   Dopo circa 75 secondi verifica il nuovo file e riapri la lista e conferma la richiesta di Windows.
   **Aggiorna** rilegge l’ultimo esito. Seleziona una riga per vedere percorso e dettagli.
   Usa **Pausa**, **Riprendi** o **Elimina**. Per sostituire una configurazione
   crea un nuovo task ed elimina il precedente. I file già prodotti restano sul disco.

## Finestra di amministrazione

`TaskElevation` avvia lo stesso eseguibile con `runas` e `--tasks` per aprire solo
`TasksWindow`. Per un nuovo task passa anche un identificatore casuale. La configurazione
viaggia su una named pipe locale dopo la verifica del PID del processo avviato.
Le credenziali non vengono scritte in file temporanei o negli argomenti del processo.
Chiudi la finestra dei task per terminare il processo amministrativo.

## Esecuzione e dati

`BackupService.OnStart` avvia un ciclo che interroga `TaskStore` ogni 15 secondi quando
non ci sono scadenze. Il servizio esegue un backup alla volta, in ordine di scadenza.
La prima esecuzione avviene dopo l’intervallo scelto (da un minuto a 365 giorni,
predefinito 24 ore). Dopo ogni tentativo, anche fallito, l’intervallo riparte dalla fine.
Le scadenze sono in UTC e la lista usa l’ora locale. Alla ripresa un task scaduto
parte una sola volta. Pausa ed eliminazione non interrompono un backup già avviato.
Se il processo termina prima di registrare l’esito, il servizio può ripetere il backup.

`BackupSettings.Run` usa gli stessi client e la stessa cifratura del backup manuale.
`TaskStore` usa Microsoft.Data.Sqlite e winsqlite3. Salva la configurazione, comprese
le credenziali, con DPAPI LocalMachine in `%ProgramFiles%\BackupAgent\Tasks\schedule.db`.
Nome, intervallo, stato, scadenza ed esito (anche percorsi) sono in chiaro.
La protezione dipende anche dai permessi sulla cartella, limitati ad amministratori,
SYSTEM e servizio. Chi può leggere il database sulla stessa macchina può decifrare
le configurazioni. Non condividere la cartella. Il servizio non richiede la chiave privata.
Per problemi di accesso all’archivio consulta il registro Applicazione di Windows.

Per rimuovere il servizio da PowerShell amministrativo usa `Stop-Service BackupAgent`
e poi `sc.exe delete BackupAgent`. La rimozione lascia i file e le configurazioni sul PC.
