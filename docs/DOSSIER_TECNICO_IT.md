# FireGate™: Dossier Tecnico e Specifiche di Progetto

**Sottotitolo operativo:** *Firewall crittografico locale, cassaforte Service Account DPAPI e server MCP per impedire a sviluppatori umani e agenti AI di pubblicare il progetto giusto sul cliente sbagliato.*

**Repository ufficiale:** [github.com/Theheads105/FireGate](https://github.com/Theheads105/FireGate)  
**Stack:** C# / .NET nativo single-file (`FireGate.exe` / `fbm.exe`), zero dipendenze NuGet esterne, Win32 `crypt32.dll` (DPAPI) + `user32.dll`, protocollo MCP JSON-RPC 2.0 su `stdio`.

---

## 01. Specifiche funzionali: cosa deve fare FireGate™

Chi sviluppa contemporaneamente piattaforme Firebase per più clienti sullo stesso computer convive con due rischi strutturali:
1. L'attrito continuo di fare `firebase logout` e `firebase login` passando dal browser a ogni cambio cliente.
2. Il rischio concreto (moltiplicato dall'arrivo di agenti AI autonomi come Codex, Antigravity, Cursor e VS Code Copilot) di lanciare `firebase deploy` nella cartella giusta mentre è rimasto attivo l'account di un altro cliente, oppure di lanciare un deploy generico che sovrascrive l'intero sito Hosting in produzione quando volevi aggiornare solo una Cloud Function.

FireGate™ non si limita a cambiare account: **sostituisce la fiducia cieca con un blocco pre-operativo obbligatorio**.

### I quattro controlli bloccanti prima di ogni deploy
1. **Chi sei (Identità crittografica):** verifica quale Service Account cifrato nel Vault (o quale sessione OAuth) è vincolato alla cartella corrente e controlla che il campo interno `project_id` della chiave coincida col progetto atteso.
2. **Dove stai lavorando (Progetto Firebase):** legge `.firebaserc` nella directory corrente, blocca l'ereditarietà accidentale da cartelle padre (es. configurazioni orfane finite in `C:\Users\<utente>`) e intercetta stati di *split-brain* tra `.firebaserc` e la cache interna di `firebase-tools`.
3. **Cosa stai pubblicando (Directory e artefatti locali):** analizza `firebase.json` (sia configurazioni singole sia multi-sito in array), verifica che le cartelle di build (`public`, `dist`, `functions`) e i file delle regole (`firestore.rules`) esistano davvero sul disco, e blocca permanentemente le directory archiviate messe in **Quarantena** (come le copie `_OLD`).
4. **Quale bersaglio stai toccando (`allowedTargets`):** ogni progetto definisce esplicitamente quali servizi possono essere aggiornati da quella cartella (es. `["functions", "firestore:rules"]`). Qualsiasi tentativo di deploy senza `--only` o con `--only hosting` su un profilo ristretto viene abbattuto prima ancora di leggere le credenziali.

Quando anche uno solo dei controlli fallisce, FireGate™ interrompe l'esecuzione con codice di uscita `2` ed emette il verdetto ufficiale:

> **VERIFICA PRE-OPERATIVA: CORRISPONDENZA NON VERIFICATA**  
> «Il deploy è stato sospeso per evitare che il programmatore pubblichi nuovamente nel posto sbagliato.»

---

## 02. Architettura: come gestisce account, OAuth e progetti

L'architettura di FireGate™ (v2.0) si divide in due eseguibili nativi gemelli privi di dipendenze esterne: **`FireGate.exe`** (vera applicazione Desktop Windows e System Tray senza console nera) e **`fbm.exe`** (motore veloce da terminale, **Server MCP** su `stdio` e intercettore Hook).

```mermaid
flowchart TD
    Human["Sviluppatore Umano (Desktop / System Tray)"]
    AI["Agenti AI (Antigravity, Codex, Cursor, VS Code)"]

    subgraph Entrypoints["Canali di Ingresso"]
        UI["App Desktop Nativa Windows + System Tray (FireGate.exe)"]
        CLI["CLI Wrapper (fbm init / fbm verify / fbm deploy)"]
        MCP["Server MCP stdio (fbm.exe mcp - 6 Tool)"]
        Hook["PreToolUse Hook (fbm.exe hook-antigravity)"]
    end

    subgraph Core["Motore FireGate.exe"]
        Verifier["GateVerifier (4 Controlli + Cross-Check)"]
        Vault["VaultService (Windows DPAPI / AES-256-GCM)"]
        Popup["NativeConfirmation (Win32 TopMost Dialog)"]
        Deployer["SafeDeployer (XDG_CONFIG_HOME Isolato)"]
    end

    Firebase["Firebase CLI (firebase deploy --project ... --only ...)"]

    Human --> UI
    Human --> CLI
    AI --> MCP
    AI -. "Tentativo firebase deploy crudo" .-> Hook
    Hook -- "Decision: DENY" --> AI

    UI --> Verifier
    CLI --> Verifier
    MCP --> Verifier

    Verifier -- "Conforme" --> Popup
    Popup -- "Click umano su SI" --> Vault
    Vault -- "Lease effimero chiave" --> Deployer
    Deployer --> Firebase
```

### Il bug nascosto di `firebase-tools` e come FireGate™ lo neutralizza
Analizzando il codice sorgente interno di `firebase-tools` (`lib/requireAuth.js`), emerge un comportamento insidioso: se sul PC è rimasta una sessione OAuth umana attiva dentro `~/.config/configstore/firebase-tools.json`, **Firebase CLI dà precedenza all'utente umano loggato e ignora in silenzio la variabile `GOOGLE_APPLICATION_CREDENTIALS`**.

FireGate™ risolve il problema alla radice:
- Quando avvia un deploy tramite Service Account, inietta nel processo figlio una directory `XDG_CONFIG_HOME` isolata e vuota (`~/.firegate/runtime/isolated-xdg`), invisibile alle sessioni globali.
- In questo modo `firebase-tools` non vede alcun account umano residuo ed è forzato ad autenticarsi esclusivamente con il Service Account del cliente selezionato.
- Inoltre, normalizza i percorsi Windows eliminando il bug di *case-sensitivity* (`C:\Roby\...` contro `c:\Roby\...`) che fa fallire i dizionari JSON di `firebase-tools`.

---

## 03. Workflow: selezione profilo, logout, login, verifica

Il flusso di lavoro trasforma il login da operazione ripetitiva quotidiana a configurazione una tantum.

```mermaid
sequenceDiagram
    participant Dev as Sviluppatore / AI
    participant FG as FireGate (fbm)
    participant OS as Windows DPAPI & Win32 UI
    participant FB as Firebase / Google Cloud

    Note over Dev,FG: Fase 0 (Una tantum): Importazione JSON nel Vault + firebase logout globale
    Dev->>FG: Richiede deploy (fbm deploy --only functions / MCP fbm_safe_deploy)
    FG->>FG: Verifica Identità + .firebaserc + Artefatti + allowedTargets
    alt Anomalia rilevata (es. progetto o target vietato)
        FG-->>Dev: Exit Code 2: "Il deploy è stato sospeso..."
    else Tutti i 4 controlli verdi
        FG->>OS: Apre MessageBoxW TopMost (Focus predefinito = NO)
        OS-->>FG: Conferma esplicita umana (Click su SI)
        FG->>OS: CryptUnprotectData (decifra Service Account)
        FG->>FB: Esegue firebase deploy in XDG_CONFIG_HOME isolato
        FB-->>FG: Esito pubblicazione
        FG->>FG: Sovrascrive con zeri (ZeroMemory) ed elimina il file effimero
        FG-->>Dev: Report finale + salvataggio in audit.jsonl
    end
```

### Le tre fasi operative
1. **Setup iniziale, Drag & Drop e "Grande Logout":** per ogni progetto esistente (o inizializzato da un agente AI tramite `fbm_init_project`) basta trascinare il file `.json` del Service Account direttamente sulla riga corrispondente nella finestra nativa di `FireGate.exe` e cancellare il file scaricato. FireGate™ legge il `project_id`, allinea `.firebaserc` e cifra la chiave. Una volta censiti i progetti, si lancia `firebase logout` globale nel terminale: da quel momento in poi, il computer non possiede più credenziali Firebase libere.
2. **Cambio progetto a costo zero:** spostandosi dalla cartella del Cliente A alla cartella del Cliente B non serve alcun comando di login o switch. FireGate™ riconosce la cartella canonica e seleziona automaticamente la chiave cifrata corrispondente.
3. **Verifica e pubblicazione:** prima di ogni rilascio, `fbm verify` (o il tool MCP `fbm_verify_context`) espone lo stato dei semafori. Solo `fbm deploy` (o `fbm_safe_deploy`) può materializzare per pochi secondi la credenziale necessaria.

---

## 04. Sicurezza: gestione delle credenziali e protezione dai deploy sul progetto sbagliato

FireGate™ applica cinque livelli di difesa indipendenti:

| Livello di difesa | Meccanismo tecnico implementato | Rischio neutralizzato |
| :--- | :--- | :--- |
| **1. Cifratura a riposo (DPAPI)** | Chiamata nativa P/Invoke a `CryptProtectData` (`crypt32.dll`) vincolata a `CurrentUser` + entropia applicativa dedicata (`FireGate.ServiceAccountVault.v1`). Su Linux/macOS usa AES-256-GCM con chiave `0600`. | Furto o lettura in chiaro di `vault.json` da parte di script esterni o backup copiati su altre macchine. |
| **2. Zero residui su disco** | La credenziale decifrata vive solo per la durata del comando dentro una cartella con ACL ristretta all'utente corrente, viene azzerata byte per byte (`ZeroMemory` / zero-fill) nel blocco `finally` e bonificata anche a ogni avvio dell'app. | Chiavi private dimenticate in `%TEMP%` dopo un crash o un'interruzione di corrente. |
| **3. Isolamento IAM per progetto** | Una chiave Service Account del Cliente B possiede permessi Google Cloud IAM **solo** sul progetto B. | Anche in caso di manomissione manuale dei file locali, Google Cloud rifiuta a livello crittografico qualsiasi scrittura verso il Cliente A. |
| **4. Filtro `allowedTargets` + Quarantena** | Whitelist rigorosa dei bersagli (`functions`, `firestore:rules`, `hosting`) e stato `quarantined` per vecchie copie di lavoro. | Un agente AI che lancia `firebase deploy` senza `--only` spianando il sito web, o un umano che pubblica dalla cartella `Progetto_OLD`. |
| **5. Conferma umana Out-of-Band + Hook** | Finestra nativa Win32 `MessageBoxW` (`MB_SYSTEMMODAL \| MB_TOPMOST \| MB_DEFBUTTON2`) fuori dal terminale dell'AI + hook `PreToolUse` che blocca `firebase deploy` diretti. | Agenti autonomi che tentano di auto-approvarsi i comandi da shell o aggirare il server MCP. |

---

## 05. Gestione anomalie: cosa succede quando Google decide di non collaborare

Anche quando identità, cartella e progetto combaciano al millimetro, l'infrastruttura Google Cloud può mettersi di traverso. Ecco i casi reali previsti e come FireGate™ guida alla risoluzione:

1. **`403 Permission Denied` al primo deploy col Service Account:**
   - *Causa:* il file `.json` scaricato al volo dalla scheda *Firebase Admin SDK* nasce coi permessi per leggere il database, ma spesso non possiede ancora i ruoli per pubblicare Hosting o Cloud Functions.
   - *Soluzione:* aggiungere in Google Cloud IAM i ruoli minimi indicati nella guida integrata (`Firebase Hosting Admin`, `Firebase Rules Admin` o `Cloud Functions Developer` + `Service Account User`).
2. **API Google Cloud disabilitate sul progetto (`SERVICE_DISABLED`):**
   - *Causa:* sui progetti appena creati, il deploy via Service Account non sempre può abilitare da solo le API `cloudfunctions.googleapis.com`, `cloudbuild.googleapis.com` o `artifactregistry.googleapis.com`.
   - *Soluzione:* cliccare il link diretto restituito nello `stderr` di Firebase CLI per attivare l'API una tantum sulla Console Google Cloud, oppure assegnare `Service Usage Consumer`.
3. **Orologio di Windows sfasato (`invalid_grant: Invalid JWT: Token must be a short-lived token`):**
   - *Causa:* l'autenticazione tramite chiave privata RSA firma un token JWT con finestra temporale stretta; se l'orologio del PC è indietro o avanti di oltre 5 minuti rispetto ai server NTP di Google, OAuth2 rigetta la firma pensando a un replay attack.
   - *Soluzione:* risincronizzare l'ora di Windows (`Impostazioni -> Data e ora -> Sincronizza ora` o `w32tm /resync`).
4. **Chiave revocata o ruotata dalla console (`invalid_grant: Invalid JWT Signature`):**
   - *Causa:* qualcuno ha eliminato la chiave nella scheda *Keys* di Google Cloud IAM.
   - *Soluzione:* generare una nuova chiave `.json`, importarla in `fbm ui` (FireGate™ aggiorna il record esistente per quel progetto) e riprovare.
5. **Interruzione brutale di corrente o crash durante il deploy:**
   - *Comportamento FireGate™:* al successivo avvio di qualsiasi comando (`fbm`, `FireGate.exe`, `mcp`), la routine `SweepStaleEphemeralCredentials()` controlla la cartella runtime protetta, sovrascrive con zeri eventuali file rimasti appesi e li rimuove prima di fare qualsiasi altra operazione.

---

## 06. Piano di emergenza: cosa fare quando FireGate™ seleziona il profilo corretto, ma Roberto riesce comunque a fare qualcosa di sbagliato

FireGate™ garantisce matematicamente che tu stia pubblicando **dalla cartella autorizzata del Cliente B, con la chiave del Cliente B, sul progetto Firebase del Cliente B**. Non può però (ancora) impedire a Roberto di scrivere un bug spettacolare dentro il codice del Cliente B e cliccare convinto **"Sì"** sul popup di conferma alle 23:45.

Quando il deploy era *formalmente autorizzato* ma il contenuto pubblicato era una pessima idea, scatta la **Procedura di Contenimento Danni in 4 Mosse**:

### Caso A: Hai appena rotto il sito web in produzione (`hosting`)
Niente panico e soprattutto **non metterti a correggere il codice al volo in preda all'ansia** facendo altri tre deploy rotti di fila. Firebase Hosting conserva lo snapshot immutabile di ogni singolo rilascio:
1. Apri la **Console Firebase del cliente -> Hosting -> Dashboard**.
2. Scorri alla tabella **Cronologia rilasci** (*Release history*).
3. Trova la riga immediatamente precedente al tuo deploy (puoi verificare il minuto esatto aprendo `fbm audit` nel terminale).
4. Clicca i tre puntini a destra e premi **Esegui rollback** (*Rollback*). Tempo di ripristino effettivo sulla CDN globale: **meno di 10 secondi**.

### Caso B: Hai incollato nel frontend del Cliente B il `firebaseConfig` (o `.env`) del Cliente A
Questo è il sabotaggio più subdolo in assoluto: FireGate™ vede cartella B, chiave B e progetto B (tutto regolare!), ma l'applicazione JavaScript compilata dentro `public/` punta all'`apiKey` e al `projectId` del database del Cliente A.
1. **Sintomo immediato:** il sito del Cliente B mostra i dati del Cliente A (o dà errori di permessi Firestore inspiegabili).
2. **Azione immediata:** esegui subito il **Rollback Hosting** del Caso A per togliere online il bundle contaminato.
3. **Bonifica:** controlla `.env.production` e l'oggetto `initializeApp(firebaseConfig)` nel codice sorgente, ricompila da zero (`npm run build` pulendo `dist/`) e verifica che dentro i file `.js` generati compaia solo il `projectId` del Cliente B.

### Caso C: Hai pubblicato regole `firestore.rules` che chiudono fuori tutti gli utenti (o aprono tutto)
1. Apri **Console Firebase -> Firestore Database -> Regole**.
2. Nel pannello a sinistra sono elencate tutte le versioni storiche con data e ora.
3. Seleziona la versione precedente a quella indicata da `fbm audit` e clicca **Ripristina**.

### Caso D: Non ti ricordi nemmeno più cosa hai appena combinato
Prima di toccare qualsiasi cosa a caso, chiedi il referto medico al registro forense locale di FireGate™:
```powershell
fbm audit --limit 10
```
Dentro `~/.firegate/audit.jsonl` trovi scritto al secondo chi ha chiesto il deploy (`cli` o `mcp-agent`), su quale `projectId`, da quale `directory` e con quali `targets`. Così sai subito quale incendio spegnere per primo, e con quale cliente preparare la scusa ufficiale.
