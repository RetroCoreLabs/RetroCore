#!/usr/bin/env bash
#
# SPDX-License-Identifier: MIT
# Copyright (c) 1985-2026 Ronny Hansen
# RetroCore Labs -- https://github.com/RetroCoreLabs
#
# Downloads the public C64 test program collection: the test list, the programs it names, the
# disk and cartridge images they mount, and the reference pictures. Nothing goes into the
# repository; the files are read by C64TestProgramTests (RetroCore.Machines.C64/tests/TestPrograms).
#
#   get-test-programs.sh [folder]
#
# Folder, first one given wins:
#   1. the argument
#   2. the C64_TEST_PROGRAMS environment variable (the tests read the same one)
#   3. <data folder>/Machines/C64/test-programs, the Linux data folder of RetroCorePaths
#
# The revision is fixed so two runs, and two PCs, test the same programs. Set C64_TEST_REVISION
# to move to a newer one. A file already there is not fetched again; to change revision, use an
# empty folder.
#
# Needs bash, awk and curl 7.66 or newer (parallel transfers). No Subversion client is needed: the
# server hands out single files over https.

set -euo pipefail

revision="${C64_TEST_REVISION:-46553}"
base="https://svn.code.sf.net/p/vice-emu/code/testprogs"
data="${XDG_DATA_HOME:-$HOME/.local/share}/retrocore"
target="${1:-${C64_TEST_PROGRAMS:-$data/Machines/C64/test-programs}}"

mkdir -p "$target/testbench"
target="$(cd "$target" && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

if [ -f "$target/REVISION" ] && [ "$(cat "$target/REVISION")" != "$revision" ]; then
    echo "error: $target holds revision $(cat "$target/REVISION"), not $revision; use an empty folder" >&2
    exit 1
fi

# Fetches every relative path on standard input that is not there yet.
fetch() {
    : > "$work/curl.cfg"
    while IFS= read -r path; do
        case "$path" in
            /*|*..*|*\"*|*\\*) echo "error: refused path '$path'" >&2; exit 1 ;;
        esac
        [ -s "$target/$path" ] && continue
        url="${path//%/%25}"; url="${url// /%20}"; url="${url//#/%23}"; url="${url//+/%2B}"
        printf 'url = "%s/%s?p=%s"\noutput = "%s/%s"\n' "$base" "$url" "$revision" "$target" "$path" >> "$work/curl.cfg"
    done
    [ -s "$work/curl.cfg" ] || return 0
    echo "fetching $(grep -c '^url' "$work/curl.cfg") files"
    # --globoff: a '[' in a name is a letter, not a range. Four at a time, to go easy on the server.
    curl --config "$work/curl.cfg" --globoff --fail --silent --show-error --create-dirs \
         --retry 4 --retry-delay 2 --max-time 120 --parallel --parallel-max 4 || failed=1
}
failed=0

echo "testbench/c64-testlist.in" | fetch
list="$target/testbench/c64-testlist.in"
[ -s "$list" ] || { echo "error: the test list was not fetched" >&2; exit 1; }

# A list line is: ../folder/,program,type,cycle limit,options... Only the types a program can
# judge without a person are fetched. The program name is empty when a cartridge is the test.
awk -F, '!/^#/ && ($3 == "exitcode" || $3 == "screenshot") {
    folder = $1; sub(/^\.\.\//, "", folder); if (folder !~ /\/$/) folder = folder "/"
    if ($1 !~ /^\.\.\//) folder = "testbench/" folder
    sub(/^testbench\/\.\//, "testbench/", folder)
    if ($2 != "") print folder $2
    for (i = 5; i <= NF; i++) if ($i ~ /^mount/) { name = $i; sub(/^[^:]*:/, "", name); print folder name }
}' "$list" | sort -u > "$work/files"
fetch < "$work/files"

# Reference pictures: one folder listing per test folder, then the .png files in it.
awk -F, '!/^#/ && $3 == "screenshot" {
    folder = $1; sub(/^\.\.\//, "", folder); if ($1 !~ /^\.\.\//) folder = "testbench/" folder
    sub(/\/$/, "", folder); print folder }' "$list" | sort -u > "$work/folders"
while IFS= read -r folder; do
    curl --globoff --fail --silent --show-error --retry 4 --max-time 60 "$base/${folder// /%20}/references/?p=$revision" \
        | grep -o 'href="[^"?/]*\.png' | sed "s|^href=\"|$folder/references/|" || echo "note: no reference pictures in $folder" >&2
done < "$work/folders" > "$work/pictures"
sed -i 's/%20/ /g; s/%2B/+/g' "$work/pictures"
fetch < "$work/pictures"

echo "$revision" > "$target/REVISION"
echo "$(find "$target" -type f | wc -l) files, $(du -sh "$target" | cut -f1), in $target"
[ "$failed" = 0 ] || { echo "error: some files could not be fetched (messages above); run again" >&2; exit 1; }
