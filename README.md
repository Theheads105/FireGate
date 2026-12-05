<p align="center">
  <img src="./assets/logo.png" alt="FireGate Logo" width="210" />
</p>

<h1 align="center">FireGate</h1>

**FireGate** (`FireGate.exe` / `fbm`) is a local cryptographic safety gate, Service Account vault, and Model Context Protocol (MCP) server for Firebase. It stops both humans and autonomous AI coding agents (Codex, Antigravity, Claude Code, Cursor, VS Code Copilot) from deploying the wrong code, using the wrong Google identity, or overwriting production Hosting on the wrong Firebase project.

> «Il deploy è stato sospeso per evitare che il programmatore pubblichi nuovamente nel posto sbagliato.»

---

## Why FireGate exists

Working across multiple client Firebase projects on one machine creates two recurring failure modes:

1. **Identity & folder drift**: `firebase logout` / `firebase login` cycles leave stale mappings in `firebase-tools.json`, case-sensitive Windows path mismatches (`C:\` vs `c:\`), or `.firebaserc` files copied from old folders (`_OLD`).
2. **Over-privileged AI agents**: giving an AI assistant terminal access or an unfiltered MCP server lets it run `firebase deploy` without `--only` (wiping production Hosting when you only wanted to update `functions` or `firestore:rules`) or deploy Client A's directory into Client B's project.

FireGate places a local hardware-backed checkpoint in front of Firebase CLI:

- **Zero browser re-logins**: import each project's Firebase Service Account `.json` once via the local Control Room UI. FireGate encrypts it with **Windows DPAPI (`crypt32.dll` CurrentUser)** on Windows (or `0600` **AES-256-GCM** on macOS/Linux) so plaintext private keys never sit on disk.
- **Complete `XDG_CONFIG_HOME` isolation**: if you run `firebase logout` globally once, `firebase deploy` outside FireGate has zero credentials and fails immediately with an authentication error. Even AI agents attempting to bypass MCP via raw shell commands hit a dead end.
- **Mandatory 4-point check before every deploy**:
  1. **Identity**: does the encrypted Service Account's internal `project_id` match the registered profile?
  2. **Project**: does `.firebaserc` match the registered Firebase project without split-brain overrides or parent-directory traps?
  3. **Local directory**: do the build folders and rule files declared in `firebase.json` exist, and is the folder free from permanent quarantine?
  4. **Target policy (`allowedTargets`)**: is the requested `--only` target explicitly permitted? Profiles restricted to `["functions", "firestore:rules"]` automatically block `--only hosting` and wildcard deploys without `--only`.
- **Out-of-band native OS confirmation popup**: while an MCP or CLI deploy call waits, FireGate opens a top-most native OS warning dialog (`MessageBoxW` on Windows, `osascript` on macOS, `zenity` on Linux) with default focus on **No**. Terminal agents cannot click it on your behalf.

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
           │ Native OS Confirmation Popup    │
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

### Option A: Download prebuilt binary

Grab `FireGate-win-x64.exe`, `firegate-osx-arm64`, or `firegate-linux-x64` from [GitHub Releases](https://github.com/Theheads105/FireGate/releases).

Double-clicking `FireGate.exe` on Windows starts the loopback Control Server (`http://127.0.0.1:4747`) and opens the Control Room UI in your browser.

### Option B: Build from source (.NET 8 or newer, zero external NuGet packages)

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

1. **Open the local Control Room**:
   ```powershell
   fbm ui
   ```
2. **Import a Firebase Service Account key**:
   - Follow the step-by-step [Service Account Guide (EN / IT)](./docs/SERVICE_ACCOUNT_GUIDE.md) to create a least-privilege deploy Service Account or download a `.json` key from an existing one.
   - Click **+ Carica Service Account (.json)** in FireGate. Once imported into the DPAPI vault, delete the downloaded `.json` file.
3. **Authorize your project directory & lock `allowedTargets`**:
   - Pick your project folder in the dashboard, bind its Vault key, and check only the targets allowed for that folder (for example `functions` and `firestore:rules`, leaving `hosting` unchecked).
   - Mark archived or `_OLD` folders as **Quarantined** so nobody can ever deploy from them.
4. **Optional total lockdown**: run `firebase logout` globally once. From now on, raw `firebase deploy` in any terminal has no credentials, and only FireGate can authenticate verified runs.

---

## Connecting AI coding agents

### 1. Model Context Protocol (MCP) — Recommended

Add FireGate to your agent's `mcp_config.json` (Antigravity, Cursor, Claude Desktop, Windsurf, VS Code):

```json
{
  "mcpServers": {
    "firegate": {
      "command": "C:\\Users\\<you>\\.firegate\\bin\\FireGate.exe",
      "args": ["mcp"]
    }
  }
}
```

Exposed MCP tools:
- `fbm_get_active_project`: returns detected project, bound identity, `allowedTargets`, and verification report.
- `fbm_verify_context`: validates the 3-way match and target policy without deploying.
- `fbm_list_profiles`: lists registered folders and target policies (never exposes keys).
- `fbm_scan_workspace`: scans a folder tree for Firebase projects, split-brain states, and orphan parent traps.
- `fbm_safe_deploy`: enforces `allowedTargets`, pauses for your native OS confirmation click, and runs the isolated deploy.

### 2. Agent Skill (`SKILL.md`)

Copy [`skills/firegate-safe-deploy/SKILL.md`](./skills/firegate-safe-deploy/SKILL.md) into `.agents/skills/firegate-safe-deploy/SKILL.md` (workspace) or `~/.agents/skills/` / `~/.gemini/config/skills/` (global).

### 3. PreToolUse shell hook (Antigravity / Claude Code)

FireGate includes a built-in `PreToolUse` hook (`FireGate.exe hook-antigravity`) that intercepts raw `firebase deploy` shell commands if an agent attempts to bypass MCP:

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
            "command": "C:/Users/<you>/.firegate/bin/FireGate.exe hook-antigravity",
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
fbm ui [--port 4747]                 # Launch local Control Room UI & REST API
fbm scan [--root C:\Projects]        # Scan folders for Firebase projects & traps
fbm verify [--only functions]        # Run pre-operative checks (exit code 2 on anomaly)
fbm deploy --only functions          # Verified deploy with DPAPI key & native popup
fbm deploy --only hosting --dry-run  # Test policy enforcement without deploying
fbm vault import --file key.json     # Encrypt Service Account JSON into DPAPI vault
fbm vault list                       # List stored vault keys (metadata only)
fbm quarantine --dir .\App_OLD       # Permanently forbid deploys from an old folder
fbm audit --limit 30                 # Inspect deployment & block audit log
```

Pass `--json` to any CLI command for structured machine-readable output.

---

## Guida rapida in italiano

**FireGate** nasce per risolvere un problema concreto: lavorare su più progetti Firebase di clienti diversi dallo stesso PC (magari con l'aiuto di agenti AI come Codex, Antigravity o VS Code) senza dover fare `logout/login` continuo e senza rischiare di pubblicare il sito del Cliente A sul progetto del Cliente B.

1. Avvia `FireGate.exe` (doppio clic o `fbm ui` da terminale).
2. Carica per ciascun progetto il file `.json` del Service Account (vedi la [Guida passo-passo ai Service Account](./docs/SERVICE_ACCOUNT_GUIDE.md#guida-in-italiano-come-scaricare-o-creare-il-file-json-su-firebase)): viene cifrato subito tramite **Windows DPAPI** dentro `~/.firegate/vault.json` e puoi cestinare il file in chiaro.
3. Spunta per ogni cartella solo gli **`allowedTargets`** ammessi (es. `functions` e `firestore:rules`, lasciando spento `hosting` per evitare disastri sul sito in produzione) e metti in **Quarantena** le vecchie copie `_OLD`.
4. Collega il server MCP (`FireGate.exe mcp`) e la Skill `SKILL.md`: ogni tentativo di deploy fuori regola viene bloccato a monte, e quelli conformi ti chiedono comunque il via libera tramite finestra nativa di Windows in primo piano.

---

## Running tests

```bash
dotnet run --project tests/FireGate.Tests/FireGate.Tests.csproj -c Release
```

## License

Released under the [MIT License](./LICENSE).
