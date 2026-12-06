---
name: firegate-safe-deploy
description: >-
  Enforces FireGate pre-deployment checks, project initialization, DPAPI Service Account isolation,
  and allowedTargets policies for Firebase. Activate whenever creating a new Firebase project,
  switching projects, editing .firebaserc or firebase.json, or deploying Hosting, Functions, Firestore, or Storage.
---

# FireGate Safe Deploy (`fbm`)

## Hard rules (never bypass)
- **NEVER** run raw `firebase deploy`, `firebase init`, `firebase use`, or `firebase login` commands in the terminal.
- **NEVER** manually edit `.firebaserc` to switch projects or bypass checks.
- **NEVER** attempt a wildcard deploy without an explicit `--only` target.
- Route all Firebase initialization, context checks, and deployments exclusively through **FireGate** (via the `firegate` MCP server or the `fbm` CLI).

## Initializing a new Firebase project

When starting a new app or website that will use Firebase:

1. Call the MCP tool `fbm_init_project` (or run `fbm init --dir "C:\path\to\project" --name "Project Name"`).
2. This scaffolds `firebase.json` and `.gitignore` rules if absent and makes the project row appear live inside the user's **FireGate** desktop window in *"Waiting for JSON"* state.
3. Stop and tell the user: *"Il progetto è già comparso in FireGate: quando hai creato il progetto su Firebase, trascina semplicemente il file `.json` del Service Account sulla riga del progetto."*

## Deploying to Firebase

Before running any deploy, inform the user in chat that a **native OS confirmation popup** (defaulting to **No**) will appear on screen and require their click.

### Preferred path: MCP tools
1. Call `fbm_get_active_project` with `directory`.
2. Call `fbm_verify_context` with `directory` and the explicit `target` (for example `"hosting"`, `"functions"`, or `"firestore:rules"`).
3. Only if verified (`isError: false`), call `fbm_safe_deploy` with `directory` and `target`. Wait for the user to approve the native OS confirmation dialog.

### CLI path (`fbm`)
1. Check status first:
   ```powershell
   fbm verify --dir "C:\path\to\project" --only hosting --json
   ```
2. Deploy **only** when exit code is `0`:
   ```powershell
   fbm deploy --dir "C:\path\to\project" --only hosting
   ```

## Handling blocked states & rejections

- `PENDING_SERVICE_ACCOUNT_JSON` or `UNREGISTERED_ENVIRONMENT`: tell the user to open **FireGate** (`fbm ui`) and drop the Firebase Service Account `.json` file onto the project row.
- `UNSPECIFIED_TARGET_BLOCKED` or `TARGET_FORBIDDEN_BY_POLICY`: that target is disabled on the project's permission switches in FireGate. Inform the user and never bypass with raw `firebase deploy`.
- `SERVICE_ACCOUNT_PROJECT_MISMATCH`: the bound Service Account belongs to a different Firebase project than `.firebaserc`. Stop immediately and alert the user.
- `DIRECTORY_QUARANTINED`: archived `_OLD` folder permanently blocked from deploying. Stop and ask which active folder to use.
- **User clicks "No" / Popup cancelled (exit code `3`)**: treat the deployment as intentionally aborted by the human. Do not retry automatically.
