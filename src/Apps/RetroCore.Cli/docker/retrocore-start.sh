#!/bin/sh
#
# SPDX-License-Identifier: MIT
# Copyright (c) 1985-2026 Ronny Hansen
# RetroCore Labs — https://github.com/RetroCoreLabs
# RetroCore -- Emulating yesterday's technology with today's code
#
# The start script of the retrocore-cli container image. It turns the container's settings
# (environment variables, the usual way a Docker image is set up) into ordinary retrocore-cli
# options; retrocore-cli itself reads no environment variables (Ronny, 2026-12-10).
#
# Settings:
#   MACHINE        the machine to start, as in 'machine.list' (required), e.g. sun3
#   SETUP          the saved setup of that machine to start with (its disks and settings)
#   CONSOLE_PORT   TCP port for the machine's primary console (telnet); default 2323
#   SERIAL_PORT    another console port over TCP, as name:port, e.g. ttyb:2324
#   SPEED          speed in percent of the real machine, 10-1000
#   MCP_PORT       turn the command server (MCP) on, on this port and every address, so it can
#                  be reached through docker run -p. Anyone who reaches it controls the emulator
#                  and its files; there is no password. Off when not set.
#   START_SCRIPT   a .cli script inside /data to run at start, e.g. /data/start.cli
#   PUID, PGID     run as this user and group number, so files written in /data belong to
#                  the person who owns the folder on the host
#   TZ             time zone, e.g. Europe/Oslo (read by the system, not by this script)
# Anything given after the image name on 'docker run' is passed on to retrocore-cli as it is.
#
# /data is the RetroCore data folder (Machines, ROMs, disks, settings), mounted from outside
# with -v. retrocore-cli refuses to start when /data is not there, so a missing -v cannot
# lose what the machine writes.

set -eu

DATA=/data
EXE=/app/retrocore-cli

if [ -z "${MACHINE:-}" ]; then
    echo "retrocore-start: MACHINE is not set. Example: docker run -e MACHINE=sun3 -e SETUP=SunOS ..." >&2
    exit 2
fi

set -- --console --home "$DATA" --machine "$MACHINE" --console-tcp "${CONSOLE_PORT:-2323}" "$@"
if [ -n "${SETUP:-}" ]; then
    set -- "$@" "--setup=$SETUP"
fi
if [ -n "${SPEED:-}" ]; then
    set -- "$@" --speed "$SPEED"
fi
if [ -n "${MCP_PORT:-}" ]; then
    set -- "$@" "--mcp=$MCP_PORT" --mcp-all-addresses
fi

# SERIAL_PORT and START_SCRIPT become one small start script, run before the machine runs.
START_FILE=""
if [ -n "${SERIAL_PORT:-}" ] || [ -n "${START_SCRIPT:-}" ]; then
    START_FILE=$(mktemp /tmp/retrocore-start.XXXXXX.cli)
    if [ -n "${SERIAL_PORT:-}" ]; then
        case "$SERIAL_PORT" in
            *:*) ;;
            *) echo "retrocore-start: SERIAL_PORT must be name:port, e.g. ttyb:2324 (got '$SERIAL_PORT')." >&2; exit 2 ;;
        esac
        echo "console.attach ${SERIAL_PORT%%:*} tcp:server:${SERIAL_PORT#*:}" >> "$START_FILE"
    fi
    if [ -n "${START_SCRIPT:-}" ]; then
        echo "script.run \"$START_SCRIPT\"" >> "$START_FILE"
    fi
    set -- "$@" --script "$START_FILE"
fi

if [ "${RETROCORE_START_DRY_RUN:-}" = "1" ]; then
    # For checking this script without the program: print the command it would run.
    printf '%s' "$EXE"
    for a in "$@"; do printf ' [%s]' "$a"; done
    printf '\n'
    if [ -n "$START_FILE" ]; then cat "$START_FILE"; rm -f "$START_FILE"; fi
    exit 0
fi

# Run as PUID/PGID when given and started as root; the files in /data then belong to that user.
if [ -n "${PUID:-}" ] && [ "$(id -u)" = "0" ]; then
    if [ -n "$START_FILE" ]; then
        chown "${PUID}:${PGID:-$PUID}" "$START_FILE"
    fi
    # The one-file program unpacks its built-in native parts under $HOME at start; root's home
    # (/root) is not writable for that user, so it gets /tmp (measured 2026-12-22: without this the
    # program stops with "Failed to determine location for extracting embedded files").
    exec setpriv --reuid="$PUID" --regid="${PGID:-$PUID}" --clear-groups env HOME=/tmp "$EXE" "$@"
fi

exec "$EXE" "$@"
