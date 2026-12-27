#!/usr/bin/env bash
#
# SPDX-License-Identifier: MIT
# Copyright (c) 1985-2026 Ronny Hansen
# RetroCore Labs -- https://github.com/RetroCoreLabs
#
# Runs the C64 test program collection on RetroCore's C64 in several processes and writes one
# table of results. Fetch the collection first with get-test-programs.sh.
#
#   run-test-programs.sh <programs> [max cycles]
#
#   programs    failing         those that do not pass yet, tests/TestPrograms/failing-programs.tsv
#               passing         those that pass (hours)
#               wrong-pictures  those in tests/TestPrograms/wrong-pictures.tsv
#               all             every program (hours)
#               or a text: only programs whose name holds it, such as VICII/ or CIA/tod
#   max cycles  give up on a program after this many cycles. The list allows some programs
#               450 million; a program that was cut off this way is marked CUT SHORT.
#
# JOBS sets the number of processes (default: three quarters of the processors).
# The three C64 ROMs must be in <data folder>/Machines/C64/ROMs.

set -euo pipefail

src="$(cd "$(dirname "$0")/../../.." && pwd)"
project="$src/Machines/Commodore/RetroCore.Machines.C64/tests"
. "$(dirname "$0")/data-folder.sh"
programs="${1:-}"
if [ -z "$programs" ]; then
    echo "usage: run-test-programs.sh failing|passing|wrong-pictures|all|<text> [max cycles]" >&2
    exit 2
fi
[ -n "${2:-}" ] && export C64_TEST_MAX_CYCLES="$2"
jobs="${JOBS:-$(( ($(nproc) * 3 + 3) / 4 ))}"
export MSBUILDDISABLENODEREUSE=1   # leave no build process behind

if [ "$programs" = failing ] && ! grep -qv "^#" "$project/TestPrograms/failing-programs.tsv"; then
    echo "no program is in failing-programs.tsv"
    exit 0
fi

name="$(printf '%s' "$programs" | tr -c 'A-Za-z0-9.-' '_')"
report="$data/Machines/C64/Reports/test-programs-$name.tsv"
mkdir -p "$(dirname "$report")"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

dotnet build -c Release -nodeReuse:false -v quiet "$project"
# Run a copy, so the project can be built again while the programs run.
framework="$(basename "$(ls -td "$project"/bin/Release/net* | head -1)")"
cp -r "$project/bin/Release/$framework" "$work/bin"

case "$programs" in
    failing)        filter="TestCategory=C64ProgramsFailing" ;;
    passing)        filter="TestCategory=C64ProgramsPassing" ;;
    wrong-pictures) filter="TestCategory=C64ProgramsWrongPicture" ;;
    all)            filter="TestCategory=C64ProgramsFailing|TestCategory=C64ProgramsPassing|TestCategory=C64ProgramsWrongPicture" ;;
    # A test case is named after its program, so its full name ends with folder/program.
    *)              filter="FullyQualifiedName~$programs" ;;
esac
for ((i = 0; i < jobs; i++)); do
    C64_TEST_SHARD="$i/$jobs" C64_TEST_RESULTS="$work" \
        dotnet test "$work/bin/RetroCore.Machines.C64.Tests.dll" --filter "$filter" > "$work/log-$i" 2>&1 &
done
wait || true   # a failing program fails its process; the table below tells which

cat "$work"/results-*.tsv 2>/dev/null | sort > "$report" || true
if [ ! -s "$report" ]; then
    echo "error: no program was run. Output of the first process:" >&2
    tail -20 "$work/log-0" >&2
    exit 1
fi

awk -F'\t' '{ split($1, p, "/"); g = p[1] "/" p[2]; n[g]++; if ($2 == "pass") ok[g]++ }
    END { for (g in n) printf "%-32s %4d of %4d\n", g, ok[g], n[g] }' "$report" | sort
awk -F'\t' '{ n++; if ($2 == "pass") ok++ } END { printf "\n%d of %d programs pass\n", ok, n }' "$report"

# A program that passes no longer belongs in the failing list.
awk -F'\t' 'NR == FNR { listed[$1]; next } $2 == "pass" && $1 in listed { print "passes now, take it out of failing-programs.tsv: " $1 }' \
    "$project/TestPrograms/failing-programs.tsv" "$report"
echo "every program: $report"
