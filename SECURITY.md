# Security policy

## Supported versions

| Version | Supported |
| :--- | :--- |
| `2.1.x` | Yes |
| `2.0.x` | Yes |
| `< 2.0.0` | No (upgrade to `2.1.x`) |

## Security model guarantees

FireGate is designed as a local privilege boundary between autonomous AI coding agents and live Firebase / Google Cloud infrastructure:

1. **Zero external NuGet packages**: `FireGate.csproj` uses only `.NET` base class libraries and native OS APIs (`crypt32.dll` and `user32.dll` on Windows), reducing third-party supply-chain exposure.
2. **Encryption at rest**: Service Account JSON credentials imported into `~/.firegate/vault.json` are encrypted via Windows DPAPI (`CryptProtectData` bound to `CurrentUser` plus application-specific entropy) or `0600` AES-256-GCM on macOS and Linux. Plaintext private keys are never persisted in `vault.json` or `registry.json` and are never returned by MCP tools.
3. **Ephemeral credential leasing & zero-wipe**: during an approved deployment, the decrypted Service Account is materialized inside a user-ACL-restricted directory under an isolated `XDG_CONFIG_HOME` (preventing silent fallback to global `firebase-tools` OAuth sessions), then overwritten with zeroes (`CryptographicOperations.ZeroMemory` and zero-byte file overwrite) in a `finally` block and swept on every process startup.
4. **Out-of-band human confirmation**: MCP tools that deploy (`fbm_safe_deploy`), widen target permissions (`fbm_set_target_policy`), lift quarantine (`fbm_set_quarantine`), or unlink a profile (`fbm_remove_profile`) block on a top-most native OS confirmation dialog defaulting to **No / Block** (`MB_DEFBUTTON2`).

## Reporting a vulnerability

Please do **not** open a public GitHub issue for undisclosed security vulnerabilities (such as credential-exposure bugs, policy bypasses, or MCP privilege escalation).

Report security issues privately via [GitHub Private Vulnerability Reporting](https://github.com/Theheads105/FireGate/security/advisories/new) on this repository. Include reproduction steps, affected OS, and impact details. We aim to acknowledge reports within 48 hours.
