---
name: firegate-safe-deploy
description: >-
  Enforces FireGate pre-deployment checks, project initialization, DPAPI Service Account isolation,
  and allowed_targets policies for Firebase. Activate whenever creating a new Firebase project,
  working with .firebaserc or firebase.json, or deploying Hosting, Functions, Firestore, or Storage.
---

# FireGate Safe Deploy (`fbm`)

Never run `firebase deploy` or `firebase init` blindly. Route Firebase initialization, status checks, and deployments through **FireGate** (via the `firegate` MCP tools or the `fbm` CLI).

## Initializing a new Firebase project

When starting a new app or website that will use Firebase:

1. Call the MCP tool `fbm_init_project` (or run `fbm init --dir "/path/to/project" --name "Project Name"`).
2. This creates `firebase.json` and `.gitignore` rules if absent and makes the project row appear live inside the user's **FireGate** desktop window in *"Waiting for JSON"* state.
3. Tell the user: *"Il progetto è già comparso in FireGate: quando hai creato il progetto su Firebase, trascina semplicemente il file `.json` del Service Account sulla riga del progetto."*

## Deploying to Firebase

### Preferred path: MCP tools
1. Call `fbm_get_active_project` with `directory`.
2. Call `fbm_verify_context` with `directory` and the explicit `target` (such as `"hosting"`, `"functions"`, or `"firestore:rules"`).
3. If verified (`isError: false`), call `fbm_safe_deploy` with `directory` and `target`. Wait while the user approves the native OS confirmation dialog.

### CLI path (`fbm`)
1. Check status first:
   ```powershell
   fbm verify --dir "/path/to/project" --only hosting --json
   ```
2. Deploy only when exit code is `0`:
   ```powershell
   fbm deploy --dir "/path/to/project" --only hosting
   ```

## Handling blocked states

- `PENDING_SERVICE_ACCOUNT_JSON` or `UNREGISTERED_ENVIRONMENT`: tell the user to open **FireGate** (`fbm ui`) and drop the Firebase Service Account `.json` file onto the project row.
- `UNSPECIFIED_TARGET_BLOCKED` or `TARGET_FORBIDDEN_BY_POLICY`: that target is disabled on the project's permission switches in FireGate. Do not bypass with raw `firebase deploy`.
- `DIRECTORY_QUARANTINED`: archived `_OLD` copy. Stop and ask which active folder to use.
