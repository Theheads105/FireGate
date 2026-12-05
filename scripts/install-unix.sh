#!/usr/bin/env bash
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
INSTALL_DIR="${HOME}/.firegate/bin"
mkdir -p "${INSTALL_DIR}"

echo "Building FireGate..."
dotnet publish "${REPO_ROOT}/src/FireGate/FireGate.csproj" -c Release -p:PublishSingleFile=true --self-contained false -o "${INSTALL_DIR}"

mv -f "${INSTALL_DIR}/FireGate" "${INSTALL_DIR}/firegate" 2>/dev/null || true
chmod +x "${INSTALL_DIR}/firegate"
ln -sf "${INSTALL_DIR}/firegate" "${INSTALL_DIR}/fbm"

echo "Installed firegate and fbm to ${INSTALL_DIR}"
echo "Add '${INSTALL_DIR}' to your PATH if not already present."
