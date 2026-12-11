# Contributing to FireGate

Contributions that improve security, cross-platform reliability, or AI agent integration are welcome.

## Design principles

1. **Zero external NuGet dependencies**: keep `src/FireGate/FireGate.csproj` free of third-party NuGet packages so anyone can audit and compile the entire security vault offline.
2. **Never weaken human-in-the-loop gates**: any new CLI flag or MCP tool that deploys code, widens `allowedTargets`, lifts quarantine, or alters project bindings must require out-of-band human confirmation via `NativeConfirmation`.
3. **Never log or return secrets**: `VaultService` ciphertexts, PEM private keys, and OAuth refresh tokens must never appear in stdout, MCP responses, or `audit.jsonl`.

## Building and running tests locally

Requires `.NET SDK 8.0` or `.NET SDK 10.0`:

```bash
# Run the automated security & MCP protocol test suite
dotnet run --project tests/FireGate.Tests/FireGate.Tests.csproj -c Release
```

On Windows, build both `FireGate.exe` (Desktop & System Tray GUI) and `fbm.exe` (Console CLI & MCP server) with:

```powershell
.\scripts\install-windows.ps1
```

## Submitting pull requests

1. Ensure `dotnet run --project tests/FireGate.Tests/FireGate.Tests.csproj -c Release` passes with zero errors.
2. When adding or modifying MCP tools in `src/FireGate/Mcp/McpStdioServer.cs`, keep `annotations`, `outputSchema`, `structuredContent`, and sibling-disambiguation guidelines accurate and consistent.
3. Update `CHANGELOG.md` and `README.md` if user-facing commands or MCP schemas change.
