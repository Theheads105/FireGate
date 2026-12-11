# Changelog

All notable changes to **FireGate** are documented in this file.

## [2.2.0] - 2026-12-11

### Added
- **Multi-language internationalization (`I18n`)**: built-in live language selector in the Windows Desktop UI and `fbm lang <code>` CLI command supporting 8 languages (`en`, `it`, `es`, `fr`, `de`, `pt`, `ja`, `zh`) with automatic OS UI culture detection and extensible `~/.firegate/lang/*.json` custom language packs.

## [2.1.0] - 2026-12-11

### Added
- **Complete MCP lifecycle tools**: added `fbm_set_target_policy`, `fbm_set_quarantine`, `fbm_remove_profile`, and `fbm_read_audit_log` (10 cohesive `fbm_*` tools total), gating any permission widening, quarantine release, or profile removal behind out-of-band native OS human approval.
- **MCP `2025-06-18` `annotations`, `outputSchema`, and `structuredContent`**: added accurate `readOnlyHint`, `destructiveHint`, `idempotentHint`, and `openWorldHint` annotations, typed JSON `outputSchema` definitions, and disambiguated sibling-routing usage guidelines across all tools for TDQS v1.2 compliance.
- **Repository governance**: added `SECURITY.md`, `CHANGELOG.md`, and `CONTRIBUTING.md`.

## [2.0.2] - 2026-12-06

### Changed
- Aligned `README.md` and Italian technical dossier with the v2.0 native Windows Desktop & System Tray architecture.
- Added CI build, GitHub Release, MIT License, and Glama MCP score badges plus automated GitHub Release notes.
- Hardened `skills/firegate-safe-deploy/SKILL.md` with explicit anti-bypass rules and popup abort handling.

## [2.0.1] - 2026-12-06

### Fixed
- Routed deploy confirmation popups directly through the running `FireGate.exe` Desktop/Tray process over local IPC (with Win32 `MB_SERVICE_NOTIFICATION` `csrss.exe` fallback when closed), ensuring approval dialogs always appear on the visible desktop even when `fbm.exe` is spawned inside hidden AI agent consoles (`SW_HIDE`).

## [2.0.0] - 2026-12-06

### Added
- Native Windows Desktop & System Tray application (`FireGate.exe` `WinExe`) with color-coded project cards, 1-step Service Account `.json` drag-and-drop, automatic `.firebaserc` alignment, and live `FileSystemWatcher` updates.
- Dedicated `fbm.exe` console CLI and MCP `stdio` binary, plus `fbm_init_project` (`fbm init` / `fbm bind`) workflow.

## [1.0.0] - 2026-12-05

### Added
- Initial release of FireGate: Windows DPAPI (`crypt32.dll`) & Unix AES-256-GCM Service Account vault, 4-point pre-deployment verifier, isolated `XDG_CONFIG_HOME` execution, `allowedTargets` firewall, `PreToolUse` shell interceptor, and MCP `stdio` server.
