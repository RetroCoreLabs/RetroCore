#!/usr/bin/env bash
# ─────────────────────────────────────────────────────────────────────
#  Start an Apple II in the generic SDL3 graphics runner
#  (Mac / Linux sibling of run-appleii.bat).
#
#  With no args it is an Apple ][+. The machine finds its ROM in the
#  user's ROMs directory under the AppleII machine home:
#  <data folder>/Machines/AppleII/ROMs/. The data folder is the same on
#  Mac and Linux: the folder $RETROCORE_HOME names when it is set, else
#  the folder the pointer file ~/RetroCore/data-root.json names, else
#  ~/RetroCore itself.
#
#  The home folder is resolved by querying the AppleII machine DLL via
#     machinerun --dll AppleII.dll --print-path home
#  (single source of truth: RetroCorePaths).
#
#  Pass --rom=<path> to force a specific ROM.
#
#  Examples:
#    ./run-appleii.sh
#    ./run-appleii.sh --rom=/path/to/APPLE2E.ROM
#    ./run-appleii.sh iie                   # an Apple //e with APPLE2E.ROM
#    ./run-appleii.sh ii+                   # an Apple ][+ with apple.rom
# ─────────────────────────────────────────────────────────────────────

set -euo pipefail

DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
RUNNER="${DIR}/bin/Debug/net10.0/graphicsmachinerun"
APPLEII_DLL="${DIR}/../../RetroCore.Machines.AppleII/src/bin/Debug/net10.0/RetroCore.Machines.AppleII.dll"
MACHINERUN="${DIR}/../MachineRunner/bin/Debug/net10.0/machinerun"

if [[ ! -f "${RUNNER}" ]]; then
    echo "Runner not built. Building GraphicsMachineRunner..."
    (cd "${DIR}" && dotnet build -nologo)
fi

if [[ ! -f "${APPLEII_DLL}" ]]; then
    echo "Apple II DLL not built. Building Machines.AppleII..."
    (cd "${DIR}/../../RetroCore.Machines.AppleII" && dotnet build -nologo)
fi

if [[ ! -f "${MACHINERUN}" ]]; then
    echo "MachineRunner not built. Building it for --print-path queries..."
    (cd "${DIR}/../MachineRunner" && dotnet build -nologo)
fi

# Resolve the canonical AppleII home folder, then append /ROMs/<rom>.
APPLEII_HOME="$("${MACHINERUN}" --dll "${APPLEII_DLL}" --print-path home)"
if [[ -z "${APPLEII_HOME}" ]]; then
    echo "Failed to resolve AppleII home folder via --print-path." >&2
    exit 2
fi
DEFAULT_IIE="${APPLEII_HOME}/ROMs/APPLE2E.ROM"
DEFAULT_IIPLUS="${APPLEII_HOME}/ROMs/apple.rom"

# Accept "iie" / "ii+" / "iiplus" shortcuts — the machine, and --rom= with the default path.
MACHINE=AppleIIPlusMachine
if [[ $# -gt 0 ]]; then
    case "${1,,}" in
        iie)            MACHINE=AppleIIeMachine
                        set -- "--rom=${DEFAULT_IIE}" ;;
        ii+|iiplus)     set -- "--rom=${DEFAULT_IIPLUS}" ;;
    esac
fi

exec "${RUNNER}" --dll "${APPLEII_DLL}" --machine "${MACHINE}" "$@"
