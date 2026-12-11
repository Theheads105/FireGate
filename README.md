<p align="center">
  <img src="./assets/logo.png" alt="FireGate Logo" width="210" />
</p>

<h1 align="center">FireGate</h1>

<p align="center">
  <a href="https://github.com/Theheads105/FireGate/actions/workflows/release.yml"><img src="https://github.com/Theheads105/FireGate/actions/workflows/release.yml/badge.svg" alt="CI & Release" /></a>
  <a href="https://github.com/Theheads105/FireGate/releases/latest"><img src="https://img.shields.io/github/v/release/Theheads105/FireGate?color=10b981&label=release" alt="Latest Release" /></a>
  <a href="https://github.com/Theheads105/FireGate/blob/main/LICENSE"><img src="https://img.shields.io/github/license/Theheads105/FireGate?color=38bdf8" alt="MIT License" /></a>
  <a href="https://glama.ai/mcp/servers/Theheads105/FireGate"><img src="https://glama.ai/mcp/servers/Theheads105/FireGate/badges/score.svg" alt="FireGate MCP server on Glama" /></a>
</p>

**FireGate** (`FireGate.exe` / `fbm`) is a local cryptographic safety gate, Service Account vault, and Model Context Protocol (MCP) server for Firebase. It stops both humans and autonomous AI coding agents (Codex, Antigravity, Claude Code, Cursor, VS Code Copilot) from deploying the wrong code, using the wrong Google identity, or overwriting production Hosting on the wrong Firebase project.

> «Il deploy è stato sospeso per evitare che il programmatore pubblichi nuovamente nel posto sbagliato.»

---

## Why FireGate exists

Working across multiple client Firebase projects on one machine creates two recurring failure modes:

1. **Identity & folder drift**: `firebase logout` / `firebase login` cycles leave stale mappings in `firebase-tools.json`, case-sensitive Windows path mismatches (`C:\` vs `c:\`), or `.firebaserc` files copied from old folders (`_OLD`).
2. **Over-privileged AI agents**: giving an AI assistant terminal access or an unfiltered MCP server lets it run `firebase deploy` without `--only` (wiping production Hosting when you only wanted to update `functions` or `firestore:rules`) or deploy Client A's directory into Client B's project.

FireGate places a local hardware-backed checkpoint in front of Firebase CLI:

- **Zero browser re-logins**: drop each project's Firebase Service Account `.json` onto its row in the native FireGate Desktop app. FireGate encrypts it with **Windows DPAPI (`crypt32.dll` CurrentUser)** on Windows (or `0600` **AES-256-GCM** on macOS/Linux) so plaintext private keys never sit on disk.
- **Complete `XDG_CONFIG_HOME` isolation**: if you run `firebase logout` globally once, `firebase deploy` outside FireGate has zero credentials and fails immediately with an authentication error. Even AI agents attempting to bypass MCP via raw shell commands hit a dead end.
- **Mandatory 4-point check before every deploy**:
  1. **Identity**: does the encrypted Service Account's internal `project_id` match the registered profile?
  2. **Project**: does `.firebaserc` match the registered Firebase project without split-brain overrides or parent-directory traps?
  3. **Local directory**: do the build folders and rule files declared in `firebase.json` exist, and is the folder free from permanent quarantine?
  4. **Target policy (`allowedTargets`)**: is the requested `--only` target explicitly permitted? Profiles restricted to `["functions", "firestore:rules"]` automatically block `--only hosting` and wildcard deploys without `--only`.
- **Out-of-band native OS confirmation popup**: while an MCP or CLI deploy call waits, FireGate opens a top-most native approval dialog directly on your interactive desktop (via the System Tray GUI or `csrss.exe` `MB_SERVICE_NOTIFICATION` on Windows, `osascript` on macOS, `zenity` on Linux) with default focus on **Block / No**. Terminal agents cannot click it on your behalf.
- **Multi-language UI & CLI (8 built-in languages + custom JSON packs)**: auto-detects your OS language on first run and lets you switch live between **English**, **Italiano**, **Español**, **Français**, **Deutsch**, **Português**, **日本語**, and **简体中文** (plus custom `~/.firegate/lang/<code>.json` language packs).

---

## Architecture

```text
  Codex / Antigravity / Cursor / VS Code / Terminal
                 │                     │
      MCP stdio (JSON-RPC)       CLI (`fbm deploy`)
                 └──────────┬──────────┘
                            ▼
                ┌───────────────────────┐
                │   FireGate Gatekeeper │
                │ 1. Identity check     │
                │ 2. .firebaserc check  │
                │ 3. Directory & build  │
                │ 4. allowedTargets     │
                └───────────┬───────────┘
                            ▼
           ┌─────────────────────────────────┐
           │ Native Desktop Approval Dialog  │
           │ (TopMost, default focus = NO)   │
           └────────────────┬────────────────┘
                            ▼
           ┌─────────────────────────────────┐
           │ DPAPI Vault Lease (ephemeral)   │
           │ + Isolated XDG_CONFIG_HOME      │
           │ -> firebase deploy --only ...   │
           │ -> Secure zero-wipe on exit     │
           └─────────────────────────────────┘
```

---

## Installation

### Option A: Download prebuilt self-contained binaries (no .NET SDK required)

Download the ready-to-run executables for your OS from [GitHub Releases](https://github.com/Theheads105/FireGate/releases/latest):

- **Windows (x64)**:
  - `FireGate-win-x64.exe` (rename to `FireGate.exe`): native Windows Desktop & System Tray application. Double-click to open the visual project manager with zero console window or browser tabs.
  - `fbm-win-x64.exe` (rename to `fbm.exe` in the same folder and add to your `PATH`): fast CLI wrapper and MCP `stdio` server.
- **macOS (Apple Silicon) & Linux (x64)**:
  - `firegate-osx-arm64` / `firegate-linux-x64`: standalone CLI and MCP `stdio` binary (also includes a loopback web dashboard fallback via `./firegate ui --web`).

### Option B: Build from source (.NET SDK, zero external NuGet packages)

FireGate uses zero third-party NuGet dependencies so you can audit and compile the entire codebase offline.

**Windows (PowerShell):**
```powershell
git clone https://github.com/Theheads105/FireGate.git
cd FireGate
.\scripts\install-windows.ps1
```

**macOS / Linux:**
```bash
git clone https://github.com/Theheads105/FireGate.git
cd FireGate
chmod +x scripts/install-unix.sh
./scripts/install-unix.sh
```

---

## Quick start

1. **Open the native FireGate Desktop window** (on Windows, double-click `FireGate.exe` or run `fbm ui`. No browser tab or terminal window is needed, and it stays quietly in your System Tray):
   - **White rows** = folders discovered or newly initialized by you / your AI agent (*Waiting for `.json`*).
   - **Green rows** = protected with a DPAPI-encrypted Service Account key and ready to deploy.
   - **Amber rows** = archived / `_OLD` folders permanently blocked from deploying.
2. **Initialize a new project (optional)**:
   - Click **`+ Nuovo Progetto`** in FireGate, or let your AI agent call `fbm_init_project` (`fbm init`). The project immediately appears in FireGate as a White row.
3. **Drop the Firebase `.json` file onto the row**:
   - Once the project exists on Firebase, follow the [Service Account Guide (EN / IT)](./docs/SERVICE_ACCOUNT_GUIDE.md) (or click **Guida JSON** inside FireGate) to download its `.json` key.
   - **Drag and drop the `.json` file directly onto the project row** (or click the row to pick it). FireGate encrypts the key via Windows DPAPI, extracts `project_id` automatically, creates/aligns `.firebaserc`, lets you toggle **Website / Database Rules / Cloud Functions**, and turns the row **Green**. Delete the downloaded `.json` file.
4. **Optional total lockdown**: run `firebase logout` globally once. From now on, raw `firebase deploy` in any terminal has no credentials, and only FireGate can authenticate verified runs.

---

## Connecting AI coding agents

### 1. Model Context Protocol (MCP)

Add FireGate to your agent's `mcp_config.json` (Antigravity, Cursor, Claude Desktop, Windsurf, VS Code):

```json
{
  "mcpServers": {
    "firegate": {
      "command": "C:\\Users\\<you>\\.firegate\\bin\\fbm.exe",
      "args": ["mcp"]
    }
  }
}
```

Exposed MCP tools (10 typed tools with MCP `annotations` and `outputSchema`):
- `fbm_init_project`: scaffolds a new Firebase workspace folder and adds it live to the FireGate Desktop app in *"Waiting for JSON"* state.
- `fbm_get_active_project`: reads detected project, bound identity metadata, `allowedTargets`, and quarantine status for one folder.
- `fbm_verify_context`: validates the 4-point match and target policy without deploying or opening popups.
- `fbm_list_profiles`: lists all registered folders and target policies across the machine (redacting secret keys).
- `fbm_scan_workspace`: recursively scans a directory tree for Firebase projects, split-brain states, and orphan parent traps.
- `fbm_set_target_policy`: updates a profile's `allowedTargets` whitelist (requires native OS human confirmation when widening permissions).
- `fbm_set_quarantine`: locks an obsolete `_OLD` folder into permanent quarantine, or lifts quarantine after native OS human confirmation.
- `fbm_remove_profile`: unlinks a folder from FireGate's registry after native OS human confirmation.
- `fbm_safe_deploy`: enforces `allowedTargets`, pauses for your native OS confirmation click, and runs the isolated deploy.
- `fbm_read_audit_log`: reads recent timestamped deployment, block, and policy events from `audit.jsonl`.

### 2. Agent Skill (`SKILL.md`)

Copy [`skills/firegate-safe-deploy/SKILL.md`](./skills/firegate-safe-deploy/SKILL.md) into `.agents/skills/firegate-safe-deploy/SKILL.md` (workspace) or `~/.agents/skills/` / `~/.gemini/config/skills/` (global).

### 3. PreToolUse shell hook (Antigravity / Claude Code)

FireGate includes a built-in `PreToolUse` hook (`fbm.exe hook-antigravity`) that intercepts raw `firebase deploy` shell commands if an agent attempts to bypass MCP:

```json
{
  "firegate-guard": {
    "enabled": true,
    "PreToolUse": [
      {
        "matcher": "run_command",
        "hooks": [
          {
            "type": "command",
            "command": "C:/Users/<you>/.firegate/bin/fbm.exe hook-antigravity",
            "timeout": 10
          }
        ]
      }
    ]
  }
}
```

---

## CLI reference

```powershell
fbm ui                               # Open native FireGate.exe Desktop app on Windows (or web UI on Unix)
fbm init --name "My App"             # Initialize folder in 'Waiting for JSON' state
fbm bind --file key.json             # Encrypt Service Account JSON via DPAPI & align .firebaserc
fbm scan [--root C:\Projects]        # Scan folders for Firebase projects & traps
fbm verify [--only functions]        # Run pre-operative checks (exit code 2 on anomaly)
fbm deploy --only functions          # Verified deploy with DPAPI key & native popup
fbm deploy --only hosting --dry-run  # Test policy enforcement without deploying
fbm vault list                       # List stored vault keys (metadata only)
fbm quarantine --dir .\App_OLD       # Permanently forbid deploys from an old folder
fbm audit --limit 30                 # Inspect deployment & block audit log
```

Pass `--json` to any CLI command for structured machine-readable output.

---

## Guida rapida in italiano

**FireGate** nasce per risolvere un problema concreto: lavorare su più progetti Firebase di clienti diversi dallo stesso PC (magari con l'aiuto di agenti AI come Codex, Antigravity o VS Code) senza dover fare `logout/login` continuo e senza rischiare di pubblicare il sito del Cliente A sul progetto del Cliente B.

1. Scarica gli eseguibili pronti da [GitHub Releases](https://github.com/Theheads105/FireGate/releases/latest) e avvia **`FireGate.exe`** (vera finestra nativa Windows con icona nella System Tray vicino all'orologio, niente browser o terminale nero aperto).
2. Puoi creare un nuovo progetto col bottone **`+ Nuovo Progetto`** oppure lasciarlo inizializzare dal tuo agente AI (`fbm_init_project`): la riga spunta in automatico in **Bianco (In attesa di JSON)**.
3. Appena il progetto è pronto su Firebase, **trascina semplicemente il file `.json` sulla riga** (vedi la [Guida passo-passo ai Service Account](./docs/SERVICE_ACCOUNT_GUIDE.md#guida-in-italiano-come-scaricare-o-creare-il-file-json-su-firebase)): FireGate cifra subito la chiave con **Windows DPAPI**, legge da solo l'ID del progetto, crea `.firebaserc` in automatico e colora la riga di **Verdino (Protetta)**.
4. Scegli con 3 spunte umane cosa può pubblicare (*Sito Web*, *Database*, *Functions*) e blocca in un clic le vecchie cartelle `_OLD`.

Per l'analisi architetturale completa (incluso il piano di emergenza), consulta il [Dossier Tecnico in Italiano](./docs/DOSSIER_TECNICO_IT.md).

---

## Running tests

```bash
dotnet run --project tests/FireGate.Tests/FireGate.Tests.csproj -c Release
```

## License

Released under the [MIT License](./LICENSE).
