---
name: firegate-safe-deploy
description: >-
  Enforces FireGate pre-deployment checks, DPAPI Service Account isolation, and allowed_targets
  policies before any Firebase deployment. Activate whenever working with Firebase projects,
  inspecting .firebaserc or firebase.json, or deploying Hosting, Functions, Firestore, or Storage.
---

# FireGate Safe Deploy (`fbm`)

Never run `firebase deploy` or `firebase use` directly. Route every Firebase status check and deployment through **FireGate** (either via the `firegate` MCP tools or the `fbm` CLI).

## Preferred path: MCP tools

When the `firegate` MCP server is connected, call its typed tools instead of shell commands:

1. Call `fbm_get_active_project` with `directory` set to the project root.
2. Call `fbm_verify_context` with `directory` and the explicit `target` (for example `"functions"` or `"firestore:rules"`).
3. If `isError` is `false`, call `fbm_safe_deploy` with `directory` and `target`. Wait while the user approves or rejects the native OS confirmation dialog.

## CLI path (`fbm`)

When operating via terminal commands:

1. Verify the three-way binding (Identity, Project, Directory) and target policy in JSON mode:
   ```powershell
   fbm verify --dir "/path/to/project" --only functions --json
   ```
2. Check the exit code and `passed` field:
   - Exit code `0` (`"passed": true`): proceed to deploy.
   - Exit code `2` (`"passed": false`): stop immediately. Report the anomaly codes to the user.
3. Run the guarded deploy with an explicit `--only` target:
   ```powershell
   fbm deploy --dir "/path/to/project" --only functions
   ```

## Handling blocked states

- `UNREGISTERED_ENVIRONMENT`: ask the user to open `fbm ui`, upload the project's Service Account JSON into the DPAPI vault, and select the permitted `allowedTargets`.
- `UNSPECIFIED_TARGET_BLOCKED` or `TARGET_FORBIDDEN_BY_POLICY`: the requested target (such as `hosting`) is blocked by the project's `allowedTargets` policy. Do not attempt to bypass FireGate with raw `firebase deploy`.
- `DIRECTORY_QUARANTINED`: stop immediately. The folder is an archived or backup copy. Ask the user which active folder to use.
- `SERVICE_ACCOUNT_PROJECT_MISMATCH`: the bound Service Account belongs to a different Firebase project than `.firebaserc`. Stop and alert the user.
