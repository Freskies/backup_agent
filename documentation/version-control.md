# File da versionare

Condividi codice, test, documentazione e configurazioni di progetto come
[.editorconfig](../.editorconfig). Mantieni locali le preferenze personali di Rider,
gli artefatti di compilazione e i file con credenziali.

Usa [.gitignore](../.gitignore) per escludere i file generati. Per documentare le variabili
di ambiente puoi versionare un file `.env.example` con valori fittizi.

Prima del commit controlla `git status --short`, `git diff` e `git diff --cached`.
Per capire quale regola esclude un file usa `git check-ignore -v` seguito dal percorso.
