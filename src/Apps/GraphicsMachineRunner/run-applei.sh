#!/usr/bin/env bash
# ─────────────────────────────────────────────────────────────────────
#  Start the Apple I machine in the generic SDL2 graphics runner
#  (Mac / Linux sibling of run-applei.bat).
#  ROM is embedded — no external file required.
# ─────────────────────────────────────────────────────────────────────

set -euo pipefail

DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
RUNNER="${DIR}/bin/Debug/net10.0/graphicsmachinerun"
APPLEI_DLL="${DIR}/../../RetroCore.Machines.AppleI/src/bin/Debug/net10.0/RetroCore.Machines.AppleI.dll"

if [[ ! -f "${RUNNER}" ]]; then
    echo "Runner not built. Building GraphicsMachineRunner..."
    (cd "${DIR}" && dotnet build -nologo)
fi

if [[ ! -f "${APPLEI_DLL}" ]]; then
    echo "Apple I DLL not built. Building Machines.AppleI..."
    (cd "${DIR}/../../RetroCore.Machines.AppleI" && dotnet build -nologo)
fi

exec "${RUNNER}" --dll "${APPLEI_DLL}" "$@"
