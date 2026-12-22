# Formattazione con Rider

Il file [.editorconfig](../.editorconfig) riprende le preferenze esplicite del profilo
`Default` di Rider 2026.3. Le proprietà con prefisso `ij_` configurano i formatter JetBrains.

- Usa terminatori di riga CRLF in tutti i file di testo.
- Usa tab da 3 colonne per il rientro e spazi per allineare il testo con Smart Tabs.
- Le continuazioni occupano 3 colonne nei linguaggi configurati, 6 in CSS e JSON.
- In JSON Smart Tabs è disattivato. In Markdown la larghezza dei tab segue il profilo dell’editor.
- Il profilo conserva gli spazi a fine riga. Evita di aggiungerne involontariamente.

## Prima di consegnare

Verifica che il supporto EditorConfig sia attivo in **Settings → Editor → Code Style**.
Esegui **Code → Reformat Code** sui file nuovi e sulle parti modificate dei file esistenti.
Controlla il diff per evitare modifiche estranee. Per automatizzare la formattazione al salvataggio,
puoi attivare **Reformat code** in **Settings → Tools → Actions on Save**.

Le preferenze locali di rilevamento dei rientri e le azioni al salvataggio restano nell’IDE.
