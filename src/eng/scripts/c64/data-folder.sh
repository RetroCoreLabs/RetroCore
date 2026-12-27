#
# SPDX-License-Identifier: MIT
# Copyright (c) 1985-2026 Ronny Hansen
# RetroCore Labs -- https://github.com/RetroCoreLabs
#
# Sets "data" to RetroCore's data folder, by the rule the programs and the tests follow
# (RetroCorePaths.ResolveUserDataRoot): RETROCORE_HOME, else the folder named in
# ~/RetroCore/data-root.json, else ~/RetroCore. Read by the scripts beside it.

data="${RETROCORE_HOME:-}"
if [ -z "$data" ]; then
    data="$HOME/RetroCore"
    if [ -f "$data/data-root.json" ]; then
        data="$(sed -n 's/.*"dataRoot"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p' "$data/data-root.json" | head -1)"
        [ -n "$data" ] || { echo "error: $HOME/RetroCore/data-root.json names no folder" >&2; exit 1; }
    fi
fi
