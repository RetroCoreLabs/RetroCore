#!/usr/bin/env python3
#
# SPDX-License-Identifier: MIT
# Copyright (c) 1985-2026 Ronny Hansen
# RetroCore Labs - https://github.com/RetroCoreLabs
# RetroCore -- Emulating yesterday's technology with today's code
#
# stdio <-> TCP bridge for the RetroCore.Commands.Mcp server.
#
# Claude Code (and most MCP clients) speak MCP over stdio, not over a raw TCP
# socket. Both sides use the SAME wire format -- newline-delimited JSON-RPC 2.0
# -- so this bridge forwards stdin -> socket and socket -> stdout. It is NOT a
# blind byte pipe: it answers `initialize` and `tools/list` locally (so the
# client connects and lists tools with NO backend running, like libdap's Python
# MCP server), and forwards everything else (`tools/call`, ...) verbatim. It also
# intercepts its own tool-list refresh response from the backend.
#
# INSTANT STARTUP -- LOCAL `initialize` (no backend round-trip):
# When Claude Code (re)starts the bridge it sends `initialize` and BLOCKS on the
# response ("Restarting MCP server process / This may take a few moments"). If we
# forwarded that to the TCP backend, startup would stall on the socket connect +
# round-trip, and hang entirely when the emulator is not up yet. Instead the
# bridge answers `initialize` ITSELF, immediately, with a static capabilities
# result (echoing the client's requested protocolVersion). The C# McpServer is
# STATELESS per line (no `_initialized` gate -- see McpServer.HandleMessage), so
# it neither needs nor expects an `initialize`; answering locally is correct and
# makes the client "connected" instantly. `notifications/initialized` is
# likewise swallowed locally.
#
# LOCAL `tools/list` (OFFLINE DISCOVERY):
# `tools/list` is answered locally from a cache, so a client can connect and list
# the available tools even when the emulator is not running. The cache is seeded
# with a static list (STATIC_TOOLS, mirroring the C# CliMcpBridge) and refreshed
# from the live backend on each connect (see TOOL REFRESH). Answering `tools/list`
# does NOT open the socket -- discovery never requires the backend.
#
# DELAYED (LAZY) CONNECTION:
# The bridge does NOT open the TCP socket at startup, nor for `initialize` /
# `tools/list`. It connects only when there is a real request to forward (the
# first `tools/call`). So merely launching Claude Code -- or listing tools --
# does not touch the emulator's port; the connection is established on first
# *use* and, after a drop with nothing pending, stays closed until the next call.
#
# AUTO-RECONNECT + TOOL REFRESH:
# The CLI host can be restarted while Claude keeps the bridge child alive. On the
# next `tools/call` the bridge transparently reconnects (capped backoff). On every
# connect it sends its OWN `tools/list` (id = BRIDGE_TOOLS_ID) to the backend,
# intercepts the response, and updates the cache; if the tool set actually changed
# it emits `notifications/tools/list_changed` so Claude re-lists. We advertise
# `capabilities.tools.listChanged = true` in the local `initialize` result to
# license that notification.
#
# FAIL FAST (no backend at all): a forwarded request waits at most
# BACKEND_GIVEUP seconds for a connect; then the bridge answers it with a
# JSON-RPC error naming the host and port. Before this the request sat in the
# pending buffer forever and the client only learned something was wrong from its
# own tool timeout (30 minutes in Claude Code). Requests buffered later start a
# new window, so a CLI host started afterwards is still picked up on the next call.
#
# DEAD-PEER DETECTION (TCP keepalive): a clean host shutdown sends a FIN, seen
# immediately as an empty recv -> drop. An ABRUPT death (kill -9, crash) may send
# nothing, leaving a half-open socket; SO_KEEPALIVE with short timers makes the
# OS fail the socket within a few seconds so the pump unblocks -> drop.
#
# CORRECTNESS -- NEVER DROP / REORDER CLIENT BYTES:
# stdin is read continuously on its own thread. Non-handshake lines are forwarded
# to the live socket, or appended (in order) to a pending buffer while
# disconnected and flushed, in order, on connect. The `initialize` line is the
# only thing removed from the forward stream, and it only ever appears before any
# tool traffic, so tool-call ordering is preserved.
#
# RAW FD FRAMING: os.read on the raw stdin fd returns as soon as >=1 byte is
# ready (a buffered .read(n) would block until n bytes). os.write to stdout is
# unbuffered. All stdout writes go through one lock so the local `initialize`
# reply, the `list_changed` notification, and backend->stdout bytes never
# interleave mid-line.
#
# IN-FLIGHT REQUEST TRADEOFF: if the backend dies after we sent a request but
# before its response arrived, that response is lost; Claude re-issues on
# timeout. Already-sent bytes are not retransmitted (at-most-once); buffered
# bytes are.
#
# EXIT: the bridge returns 0 ONLY when stdin reaches EOF (Claude closed the
# child). The socket is then closed cleanly.
#
# Usage (host/port resolution: argv > env var > default 127.0.0.1:46000):
#     python mcp-stdio-bridge.py [host] [port]
#     # or set RETROCORE_MCP_HOST / RETROCORE_MCP_PORT
#
# Register with Claude Code (user/global scope -- works from any directory). RETROCORE_REPO is the
# folder of your checkout:
#     claude mcp add --transport stdio --scope user retrocore -- python %RETROCORE_REPO%\src\Commands\RetroCore.Commands.Mcp\tools\mcp-stdio-bridge.py 127.0.0.1 46000
#
# The C# CLI host must listen on the same port -- `mcp.start --port N` or the
# host's --mcp=N launch flag.

import json
import os
import socket
import sys
import threading
import time

DEFAULT_HOST = "127.0.0.1"
DEFAULT_PORT = 46000
CHUNK = 65536

# Protocol version returned when the client's initialize omits one.
FALLBACK_PROTOCOL = "2024-11-05"

# Reconnect backoff, in seconds: fast first retry so a CLI that comes up a couple
# of seconds after launch is picked up quickly, capped so we don't busy-spin.
BACKOFF_MIN = 0.25
BACKOFF_MAX = 2.0
CONNECT_TIMEOUT = 2.0

# FAIL FAST WHEN NOTHING LISTENS: a forwarded request is buffered while the
# backend is down, but only this long. After it the bridge answers every pending
# request itself with a JSON-RPC error that names the host and port, so the client
# gets "the emulator is not running" in seconds instead of hanging until its own
# tool timeout (Claude Code waited 30 minutes on a cli_commands call, 2026-10-29).
# Long enough for the cold-start case where the CLI host comes up a couple of
# seconds after the first call; short enough to be an answer, not a wait.
BACKEND_GIVEUP = 6.0

# TCP keepalive timers (seconds). Worst-case dead-peer detection is roughly
# KEEPALIVE_IDLE + KEEPALIVE_INTVL * KEEPALIVE_CNT.
KEEPALIVE_IDLE = 3
KEEPALIVE_INTVL = 2
KEEPALIVE_CNT = 3

# Notification telling the client its tool list may have changed (emitted when a
# connect/reconnect refreshes the cached tool list and it actually changed).
LIST_CHANGED = (
    json.dumps(
        {"jsonrpc": "2.0", "method": "notifications/tools/list_changed"},
        separators=(",", ":"),
    )
    + "\n"
).encode("utf-8")

# Sentinel id for the bridge's OWN tools/list query, sent to the backend on each
# connect to refresh the cache. Its response is intercepted (not forwarded to the
# client) by matching this id.
BRIDGE_TOOLS_ID = "__bridge_tools_list__"
SENTINEL_TOOLS_LIST = (
    json.dumps(
        {"jsonrpc": "2.0", "id": BRIDGE_TOOLS_ID, "method": "tools/list"},
        separators=(",", ":"),
    )
    + "\n"
).encode("utf-8")

# Static seed for tools/list so the client can list tools with NO backend running
# (exactly like libdap's Python server, whose tool list is defined in-process).
# Mirrors RetroCore.Commands.Mcp `CliMcpBridge.RegisterTools` — keep in sync when
# adding tools there. The live list is refreshed from the backend on connect, so
# this only needs to be a reasonable default for the offline case.
STATIC_TOOLS = [
    {
        "name": "cli_run",
        "description": "Run a single CLI command line (e.g. 'machine.start dragon32', 'cpu.pc', 'trace.on --ring 256') and return its captured text output. Discover commands and parameters first with cli_commands (details=true).",
        "inputSchema": {"type": "object", "properties": {"command": {"type": "string", "description": "The full command line to run, including any <positional> args and --options."}}, "required": ["command"]},
    },
    {
        "name": "cli_commands",
        "description": "Discover the available CLI commands. Each line is a usage signature 'path <required> [optional] [--option=VALUE] [--flag]  —  description'. Pass details=true for each parameter/option description, required flags, aliases and detailed help. Optionally filter by a substring of the command path.",
        "inputSchema": {"type": "object", "properties": {"filter": {"type": "string", "description": "Optional case-insensitive substring to filter command paths."}, "details": {"type": "boolean", "description": "Include per-parameter/option descriptions, required flags, aliases, and detailed help."}}},
    },
    {
        "name": "cli_output",
        "description": "Read the most recent CLI scrollback / machine output (newest last).",
        "inputSchema": {"type": "object", "properties": {"maxLines": {"type": "integer", "description": "Maximum number of trailing lines to return (default 50)."}}},
    },
    {
        "name": "cpu_trace_on",
        "description": "Enable CPU execution tracing and (re-)allocate the trace ring buffer. Optionally restrict tracing to a single PC.",
        "inputSchema": {"type": "object", "properties": {"ring": {"type": "integer", "description": "Ring-buffer capacity (entries). 0 disables the ring; omit for the default (1024)."}, "pc": {"type": "integer", "description": "Trace only the instruction fetched at this PC. Omit to clear the filter."}}},
    },
    {
        "name": "cpu_trace_off",
        "description": "Disable CPU execution tracing.",
        "inputSchema": {"type": "object", "properties": {}},
    },
    {
        "name": "cpu_trace_filter",
        "description": "Set the single-PC trace filter (trace only that PC), or clear it when pc is omitted. Leaves the enabled state and the ring untouched.",
        "inputSchema": {"type": "object", "properties": {"pc": {"type": "integer", "description": "PC to trace exclusively. Omit to clear the filter."}}},
    },
    {
        "name": "cpu_trace_dump",
        "description": "Dump the CPU trace ring buffer — the last N retired instructions, oldest first.",
        "inputSchema": {"type": "object", "properties": {"count": {"type": "integer", "description": "Max entries to show (default: all retained)."}}},
    },
]


def _enable_keepalive(sock):
    """Turn on TCP keepalive with short timers so a silently-dead backend (no
    FIN/RST) is detected within a few seconds. Best-effort and cross-platform:
    every step is guarded so an unsupported option never breaks the bridge."""
    try:
        sock.setsockopt(socket.SOL_SOCKET, socket.SO_KEEPALIVE, 1)
    except OSError:
        return

    # Linux / most Unix: per-socket idle/interval/count tuning.
    if hasattr(socket, "TCP_KEEPIDLE"):
        try:
            sock.setsockopt(socket.IPPROTO_TCP, socket.TCP_KEEPIDLE, KEEPALIVE_IDLE)
            sock.setsockopt(socket.IPPROTO_TCP, socket.TCP_KEEPINTVL, KEEPALIVE_INTVL)
            sock.setsockopt(socket.IPPROTO_TCP, socket.TCP_KEEPCNT, KEEPALIVE_CNT)
        except OSError:
            pass
    # Windows: SIO_KEEPALIVE_VALS ioctl (onoff, idle_ms, interval_ms).
    elif hasattr(socket, "SIO_KEEPALIVE_VALS"):
        try:
            sock.ioctl(
                socket.SIO_KEEPALIVE_VALS,
                (1, KEEPALIVE_IDLE * 1000, KEEPALIVE_INTVL * 1000),
            )
        except OSError:
            pass


class Bridge:
    """Owns the shared connection state and the pending stdin buffer.

    Threads:
      * stdin pump  -- reads stdin, handles handshake locally, forwards the rest.
      * socket pump -- reads live socket -> stdout; signals drop on close.
      * connector   -- lazily (re)connects when there is pending data, flushes it,
                       and emits list_changed after a reconnect.
    """

    def __init__(self, host, port):
        self._host = host
        self._port = port

        # _lock guards _sock and _pending together so a flush-on-connect cannot
        # race a concurrent stdin append (which would reorder bytes).
        self._lock = threading.Lock()
        self._sock = None              # live socket, or None while disconnected
        self._pending = bytearray()    # forward bytes awaiting a connection
        self._pending_since = None     # monotonic time the oldest pending byte arrived

        # _out_lock serializes ALL stdout writes (initialize reply, list_changed,
        # and backend->stdout) so lines never interleave.
        self._out_lock = threading.Lock()
        self._out_fd = sys.stdout.fileno()

        self._eof = threading.Event()            # stdin EOF -> begin shutdown
        self._need_connect = threading.Event()   # connector should look at pending
        self._init_done = threading.Event()      # local initialize answered
        self._connect_count = 0                  # successful connects so far

        # Cached tools/list result, answered locally so the client can list tools
        # with no backend up. Seeded static; refreshed from the backend on connect.
        self._tools_lock = threading.Lock()
        self._tools_cache = [dict(t) for t in STATIC_TOOLS]

    # ----- stdout ---------------------------------------------------------------

    def _write_out(self, data):
        """Write a whole frame to stdout under the output lock (unbuffered fd)."""
        if not data:
            return
        with self._out_lock:
            try:
                os.write(self._out_fd, data)
            except (OSError, ValueError):
                pass

    # ----- connection lifecycle -------------------------------------------------

    def _drop_socket(self, sock):
        """Discard the given socket if it is still the current one."""
        with self._lock:
            if self._sock is sock:
                self._sock = None
        if sock is not None:
            try:
                sock.shutdown(socket.SHUT_RDWR)
            except OSError:
                pass
            try:
                sock.close()
            except OSError:
                pass

    def _connector_loop(self):
        """Lazily connect when there is pending data; flush it; pump replies."""
        backoff = BACKOFF_MIN
        while not self._eof.is_set():
            # Wait to be poked, but also poll so a missed wakeup self-heals.
            self._need_connect.wait(timeout=0.5)
            self._need_connect.clear()
            if self._eof.is_set():
                break

            with self._lock:
                have_sock = self._sock is not None
                have_pending = len(self._pending) > 0
            # Lazy: only connect when we actually have something to send.
            if have_sock or not have_pending:
                continue

            try:
                sock = socket.create_connection(
                    (self._host, self._port), timeout=CONNECT_TIMEOUT)
            except OSError:
                # Backend not up yet. Keep buffering and retry with backoff, but
                # only for BACKEND_GIVEUP seconds; then answer the pending requests
                # with an error so the client is told instead of left hanging.
                if self._fail_pending_if_overdue():
                    backoff = BACKOFF_MIN
                    continue
                self._need_connect.set()
                self._eof.wait(timeout=backoff)
                backoff = min(backoff * 2.0, BACKOFF_MAX)
                continue

            sock.settimeout(None)
            sock.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
            _enable_keepalive(sock)
            backoff = BACKOFF_MIN

            # Install the socket and flush everything buffered so far, IN ORDER,
            # while holding the lock so no stdin append can interleave.
            with self._lock:
                self._sock = sock
                pending = bytes(self._pending)
                self._pending.clear()
                self._pending_since = None
            if pending:
                try:
                    sock.sendall(pending)
                except OSError:
                    with self._lock:
                        self._pending[:0] = pending
                    self._drop_socket(sock)
                    self._need_connect.set()
                    continue

            self._connect_count += 1
            # Refresh the cached tool list from the (possibly restarted) backend.
            # The response carries BRIDGE_TOOLS_ID; _pump_socket intercepts it and
            # updates the cache, emitting list_changed only when it actually
            # changed. Best-effort: a send failure just falls through to the pump,
            # which detects the dead socket and reconnects.
            try:
                sock.sendall(SENTINEL_TOOLS_LIST)
            except OSError:
                pass

            # Pump this socket -> stdout until it dies, then loop to reconnect.
            self._pump_socket(sock)

    def _fail_pending_if_overdue(self):
        """When the oldest pending request has waited BACKEND_GIVEUP seconds for a
        backend that is not listening, answer every pending request with a
        JSON-RPC error (one per request id) and drop the buffer. Returns True
        when something was failed. Notifications (no id) are simply dropped."""
        with self._lock:
            if self._sock is not None or not self._pending:
                return False
            since = self._pending_since
            if since is None or (time.monotonic() - since) < BACKEND_GIVEUP:
                return False
            pending = bytes(self._pending)
            self._pending.clear()
            self._pending_since = None

        message = (
            "RetroCore CLI host is not listening on %s:%d. Start the emulator "
            "with the MCP server on (retrocore-cli: dotnet run -c Release -- --mcp, "
            "or type mcp.start at the cli> prompt) and call again."
            % (self._host, self._port)
        )
        for raw in pending.split(b"\n"):
            if not raw.strip():
                continue
            try:
                obj = json.loads(raw)
            except (ValueError, TypeError):
                continue
            if not isinstance(obj, dict) or obj.get("id") is None:
                continue
            resp = {
                "jsonrpc": "2.0",
                "id": obj.get("id"),
                "error": {"code": -32000, "message": message},
            }
            self._write_out((json.dumps(resp, separators=(",", ":")) + "\n").encode("utf-8"))
        return True

    def _pump_socket(self, sock):
        """Forward backend bytes to stdout until the socket closes, line by line,
        intercepting the bridge's own tools/list refresh response (the backend
        speaks one newline-delimited JSON-RPC message per line)."""
        buf = bytearray()
        try:
            while True:
                data = sock.recv(CHUNK)
                if not data:
                    break               # backend closed the connection
                buf.extend(data)
                while True:
                    nl = buf.find(b"\n")
                    if nl < 0:
                        break
                    line = bytes(buf[:nl + 1])
                    del buf[:nl + 1]
                    if not self._intercept_backend_line(line):
                        self._write_out(line)
        except (OSError, ValueError):
            pass
        finally:
            # Never drop bytes: flush any trailing partial (can't be a complete
            # message, so it cannot be our sentinel — forward it verbatim).
            if buf:
                self._write_out(bytes(buf))
            self._drop_socket(sock)

    def _intercept_backend_line(self, line):
        """Consume the bridge's own tools/list response (matched by BRIDGE_TOOLS_ID)
        and refresh the cache from it. Returns True when the line was consumed (so
        it is NOT forwarded to the client); False to forward it normally."""
        try:
            obj = json.loads(line)
        except (ValueError, TypeError):
            return False
        if not isinstance(obj, dict) or obj.get("id") != BRIDGE_TOOLS_ID:
            return False
        result = obj.get("result")
        if isinstance(result, dict):
            tools = result.get("tools")
            if isinstance(tools, list):
                self._update_tools_cache(tools)
        return True

    def _update_tools_cache(self, tools):
        """Replace the cached tool list; tell the client to re-list if it changed."""
        changed = False
        with self._tools_lock:
            if tools != self._tools_cache:
                self._tools_cache = tools
                changed = True
        if changed and self._init_done.is_set():
            self._write_out(LIST_CHANGED)

    # ----- forwarding -----------------------------------------------------------

    def _forward(self, data):
        """Send to the live socket, or buffer (in order) and ask to connect."""
        if not data:
            return
        with self._lock:
            sock = self._sock
            if sock is None:
                if not self._pending:
                    self._pending_since = time.monotonic()
                self._pending.extend(data)
                self._need_connect.set()
                return
            try:
                sock.sendall(data)
            except OSError:
                if not self._pending:
                    self._pending_since = time.monotonic()
                self._pending.extend(data)
                self._sock = None
                self._need_connect.set()

    # ----- stdin pump -----------------------------------------------------------

    def _handle_line(self, line):
        """Answer the MCP handshake locally; forward everything else."""
        method = None
        msg_id = None
        try:
            obj = json.loads(line)
            if isinstance(obj, dict):
                method = obj.get("method")
                msg_id = obj.get("id")
        except (ValueError, TypeError):
            obj = None

        if method == "initialize" and msg_id is not None:
            self._respond_initialize(obj, msg_id)
            return
        if method == "notifications/initialized":
            return  # handshake complete locally; backend is stateless
        if method == "tools/list" and msg_id is not None:
            # Answered locally from the cache so the client can list tools with no
            # backend running. Does NOT trigger a connect — the cache is refreshed
            # lazily when a real tools/call connects.
            self._respond_tools_list(msg_id)
            return
        self._forward(line)

    def _respond_tools_list(self, msg_id):
        """Answer tools/list locally from the cached (seeded + backend-refreshed)
        tool list, so listing works even when the backend is not running."""
        with self._tools_lock:
            tools = [dict(t) for t in self._tools_cache]
        resp = {"jsonrpc": "2.0", "id": msg_id, "result": {"tools": tools}}
        self._write_out((json.dumps(resp, separators=(",", ":")) + "\n").encode("utf-8"))

    def _respond_initialize(self, obj, msg_id):
        """Reply to initialize immediately with static server capabilities."""
        proto = FALLBACK_PROTOCOL
        try:
            params = obj.get("params") or {}
            client_proto = params.get("protocolVersion")
            if isinstance(client_proto, str) and client_proto:
                proto = client_proto
        except AttributeError:
            pass
        resp = {
            "jsonrpc": "2.0",
            "id": msg_id,
            "result": {
                "protocolVersion": proto,
                "capabilities": {"tools": {"listChanged": True}},
                "serverInfo": {"name": "retrocore-bridge", "version": "1.0.0"},
            },
        }
        self._write_out((json.dumps(resp, separators=(",", ":")) + "\n").encode("utf-8"))
        self._init_done.set()

    def _pump_stdin(self):
        """Read stdin forever, splitting into newline-delimited JSON-RPC lines."""
        fd = sys.stdin.fileno()
        buf = bytearray()
        try:
            while True:
                data = os.read(fd, CHUNK)   # returns as soon as >=1 byte ready
                if not data:
                    break                    # stdin EOF -> Claude closed child
                buf.extend(data)
                while True:
                    nl = buf.find(b"\n")
                    if nl < 0:
                        break
                    line = bytes(buf[:nl + 1])  # keep the trailing newline
                    del buf[:nl + 1]
                    self._handle_line(line)
        except (OSError, ValueError):
            pass
        finally:
            # Forward any trailing partial line (best effort) before shutdown.
            if buf:
                self._forward(bytes(buf))
            self._eof.set()
            self._need_connect.set()   # wake the connector so it can exit

    # ----- driver ---------------------------------------------------------------

    def run(self):
        conn = threading.Thread(target=self._connector_loop, daemon=True)
        conn.start()

        # stdin pump runs on the main thread; when it returns, stdin hit EOF.
        self._pump_stdin()

        # EOF: tear down the live socket so the socket pump unblocks and exits.
        with self._lock:
            sock = self._sock
            self._sock = None
        self._drop_socket(sock)

        # Give the connector a brief moment to notice EOF and unwind.
        conn.join(timeout=1.0)
        return 0


def main():
    # Resolution order for host/port: positional argv > environment variable >
    # built-in default. This lets the same registered command work against a CLI
    # host listening on a non-default port without editing the launch line.
    host = (sys.argv[1] if len(sys.argv) > 1
            else os.environ.get("RETROCORE_MCP_HOST", DEFAULT_HOST))
    port_str = (sys.argv[2] if len(sys.argv) > 2
                else os.environ.get("RETROCORE_MCP_PORT", str(DEFAULT_PORT)))
    try:
        port = int(port_str)
    except (TypeError, ValueError):
        port = DEFAULT_PORT
    return Bridge(host, port).run()


if __name__ == "__main__":
    sys.exit(main())
