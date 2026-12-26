#!/usr/bin/env python3
#
# SPDX-License-Identifier: MIT
# Copyright (c) 1985-2026 Ronny Hansen
# RetroCore Labs - https://github.com/RetroCoreLabs
#
# Automated tests for mcp-stdio-bridge.py.
#
# The bridge is launched AS A SUBPROCESS so it uses real OS stdin/stdout pipes
# (the production code path: os.read/os.write on raw fds). A controllable fake
# TCP JSON-RPC server stands in for the C# RetroCore.Commands.Mcp backend, and
# can be started/stopped/restarted on a fixed free port to exercise cold start
# and mid-session restart.
#
# Run:
#     python -m pytest test_mcp_stdio_bridge.py -v
# or as a plain script (exits non-zero on failure):
#     python test_mcp_stdio_bridge.py

import json
import os
import socket
import subprocess
import sys
import threading
import time

HERE = os.path.dirname(os.path.abspath(__file__))
BRIDGE = os.path.join(os.path.dirname(HERE), "mcp-stdio-bridge.py")


def free_port():
    """Reserve a free localhost TCP port, then release it for the bridge."""
    s = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    s.bind(("127.0.0.1", 0))
    port = s.getsockname()[1]
    s.close()
    return port


class FakeServer:
    """Minimal newline-delimited JSON-RPC responder.

    Accepts one client at a time; for each complete '...\\n' line it parses the
    JSON-RPC request and writes back a result echoing the method + id. Models the
    real server's STATELESS, per-line behaviour. start()/stop() are reusable so a
    single instance can simulate a backend restart on the same port.
    """

    def __init__(self, port, tools=None):
        self._port = port
        self._srv = None
        self._thread = None
        self._stop = threading.Event()
        self.received = []           # list of parsed request dicts (all clients)
        self._lock = threading.Lock()
        # Tool list returned for tools/list (stands in for the C# server's tools).
        self.tools = tools if tools is not None else [
            {"name": "cli_run"}, {"name": "cli_commands"}, {"name": "cli_output"},
        ]

    def start(self):
        self._stop.clear()
        self._srv = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        self._srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        self._srv.bind(("127.0.0.1", self._port))
        self._srv.listen(5)
        self._srv.settimeout(0.25)
        self._thread = threading.Thread(target=self._accept_loop, daemon=True)
        self._thread.start()

    def _accept_loop(self):
        while not self._stop.is_set():
            try:
                conn, _ = self._srv.accept()
            except socket.timeout:
                continue
            except OSError:
                break
            threading.Thread(target=self._serve, args=(conn,), daemon=True).start()
        try:
            self._srv.close()
        except OSError:
            pass

    def _serve(self, conn):
        conn.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
        conn.settimeout(0.25)
        buf = b""
        while not self._stop.is_set():
            try:
                chunk = conn.recv(65536)
            except socket.timeout:
                continue
            except OSError:
                break
            if not chunk:
                break
            buf += chunk
            while b"\n" in buf:
                line, buf = buf.split(b"\n", 1)
                if not line.strip():
                    continue
                try:
                    req = json.loads(line.decode("utf-8"))
                except ValueError:
                    continue
                with self._lock:
                    self.received.append(req)
                if req.get("method") == "tools/list":
                    resp = {"jsonrpc": "2.0", "id": req.get("id"),
                            "result": {"tools": self.tools}}
                else:
                    resp = {"jsonrpc": "2.0", "id": req.get("id"),
                            "result": {"echo": req.get("method")}}
                try:
                    conn.sendall((json.dumps(resp) + "\n").encode("utf-8"))
                except OSError:
                    return
        try:
            conn.close()
        except OSError:
            pass

    def stop(self):
        self._stop.set()
        try:
            self._srv.close()
        except OSError:
            pass
        if self._thread:
            self._thread.join(timeout=2.0)

    def methods_received(self):
        with self._lock:
            return [r.get("method") for r in self.received]


def start_bridge(port):
    return subprocess.Popen(
        [sys.executable, BRIDGE, "127.0.0.1", str(port)],
        stdin=subprocess.PIPE,
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
    )


def send_line(proc, obj):
    proc.stdin.write((json.dumps(obj) + "\n").encode("utf-8"))
    proc.stdin.flush()


def read_response(proc, timeout=10.0):
    """Read one newline-terminated JSON object from the bridge's stdout.

    Done on a worker thread so a stuck bridge cannot block the test forever.
    """
    result = {}

    def reader():
        line = proc.stdout.readline()
        result["line"] = line

    t = threading.Thread(target=reader, daemon=True)
    t.start()
    t.join(timeout)
    if "line" not in result or not result["line"]:
        return None
    return json.loads(result["line"].decode("utf-8"))


def read_until_id(proc, want_id, timeout=15.0):
    """Read responses until one with the wanted id, skipping notifications (e.g.
    a tools/list_changed the bridge emits when it refreshes its tool cache)."""
    deadline = time.time() + timeout
    while time.time() < deadline:
        msg = read_response(proc, timeout=max(0.2, deadline - time.time()))
        if msg is None:
            return None
        if msg.get("id") == want_id:
            return msg
    return None


def kill(proc):
    try:
        proc.kill()
    except OSError:
        pass
    try:
        proc.wait(timeout=5)
    except Exception:
        pass


# --------------------------------------------------------------------------- #
# A. Backend up first. initialize is answered LOCALLY (not forwarded); the first
#    real request is what actually opens the TCP connection.
# --------------------------------------------------------------------------- #
def test_a_backend_up_first():
    port = free_port()
    srv = FakeServer(port)
    srv.start()
    proc = start_bridge(port)
    try:
        # initialize is answered by the bridge itself, echoing the client's
        # requested protocolVersion -- it must NOT be forwarded to the backend.
        send_line(proc, {"jsonrpc": "2.0", "id": 1, "method": "initialize",
                         "params": {"protocolVersion": "2025-06-18"}})
        resp = read_response(proc, timeout=10.0)
        assert resp is not None, "no initialize response"
        assert resp["id"] == 1
        assert resp["result"]["protocolVersion"] == "2025-06-18"
        assert "tools" in resp["result"]["capabilities"]
        assert "echo" not in resp["result"], "initialize must not be forwarded"

        # notifications/initialized is swallowed locally (no response, no forward).
        send_line(proc, {"jsonrpc": "2.0", "method": "notifications/initialized"})

        # tools/call IS forwarded -> echoed by the backend. (A list_changed may
        # arrive too as the bridge refreshes its tool cache on connect.)
        send_line(proc, {"jsonrpc": "2.0", "id": 2, "method": "tools/call"})
        resp = read_until_id(proc, 2, timeout=10.0)
        assert resp is not None, "no tools/call response"
        assert resp["result"]["echo"] == "tools/call"

        # The backend saw tools/call but neither initialize nor initialized.
        methods = srv.methods_received()
        assert "tools/call" in methods
        assert "initialize" not in methods
        assert "notifications/initialized" not in methods
    finally:
        kill(proc)
        srv.stop()


# --------------------------------------------------------------------------- #
# B. Cold start: initialize is answered IMMEDIATELY and locally even though no
#    backend is listening (no TCP connect required). A real request sent before
#    the backend is up is buffered and delivered on the lazy connect.
# --------------------------------------------------------------------------- #
def test_b_cold_start_local_init_then_lazy_forward():
    port = free_port()
    proc = start_bridge(port)
    srv = FakeServer(port)
    try:
        # No server listening yet -- initialize must still be answered at once.
        t0 = time.time()
        send_line(proc, {"jsonrpc": "2.0", "id": 1, "method": "initialize"})
        resp = read_response(proc, timeout=5.0)
        assert resp is not None, "local initialize not answered"
        assert resp["id"] == 1
        assert "protocolVersion" in resp["result"]
        assert (time.time() - t0) < 3.0, "local initialize was not immediate"

        # A real (forwarded) request before the backend exists must be buffered,
        # then delivered once the backend appears (lazy connect on first forward).
        # tools/call is forwarded; tools/list would be answered locally instead.
        send_line(proc, {"jsonrpc": "2.0", "id": 2, "method": "tools/call"})
        time.sleep(0.8)
        srv.start()
        resp = read_until_id(proc, 2, timeout=15.0)
        assert resp is not None, "buffered tools/call never answered"
        assert resp["result"]["echo"] == "tools/call"
        assert "initialize" not in srv.methods_received()
    finally:
        kill(proc)
        srv.stop()


# --------------------------------------------------------------------------- #
# B2. No backend at all: a forwarded request is answered with a JSON-RPC error
#     after BACKEND_GIVEUP seconds instead of hanging forever. The error names the
#     host and port so the user knows what to start. A later request, sent once
#     the backend is up, still goes through (the give-up does not poison the bridge).
# --------------------------------------------------------------------------- #
def test_b2_no_backend_fails_fast_with_error():
    port = free_port()
    proc = start_bridge(port)
    srv = FakeServer(port)
    try:
        send_line(proc, {"jsonrpc": "2.0", "id": 1, "method": "initialize"})
        assert read_response(proc, timeout=5.0)["id"] == 1

        t0 = time.time()
        send_line(proc, {"jsonrpc": "2.0", "id": 2, "method": "tools/call",
                         "params": {"name": "cli_commands", "arguments": {}}})
        resp = read_until_id(proc, 2, timeout=20.0)
        waited = time.time() - t0
        assert resp is not None, "request with no backend was never answered"
        assert "error" in resp, "expected a JSON-RPC error, got %r" % (resp,)
        assert str(port) in resp["error"]["message"]
        assert "127.0.0.1" in resp["error"]["message"]
        assert waited < 15.0, "fail-fast took %.1fs" % waited
        assert waited >= 5.0, "failed before the give-up window (%.1fs)" % waited

        # The backend comes up later: the next call connects and is served.
        srv.start()
        send_line(proc, {"jsonrpc": "2.0", "id": 3, "method": "tools/call"})
        resp = read_until_id(proc, 3, timeout=15.0)
        assert resp is not None and resp["result"]["echo"] == "tools/call"
    finally:
        kill(proc)
        srv.stop()


# --------------------------------------------------------------------------- #
# C. Mid-session restart: handshake, drop server, send req, restart server.
# --------------------------------------------------------------------------- #
def test_c_mid_session_restart():
    port = free_port()
    srv = FakeServer(port)
    srv.start()
    proc = start_bridge(port)
    try:
        send_line(proc, {"jsonrpc": "2.0", "id": 1, "method": "initialize"})
        resp = read_response(proc, timeout=10.0)
        assert resp is not None and resp["id"] == 1

        # Backend goes away (CLI restart).
        srv.stop()
        time.sleep(0.5)
        assert proc.poll() is None, "bridge exited when backend dropped"

        # Request sent during the gap must be buffered, not lost.
        send_line(proc, {"jsonrpc": "2.0", "id": 2, "method": "tools/call"})
        time.sleep(0.5)

        # Backend comes back on the same port.
        srv2 = FakeServer(port)
        srv2.start()
        try:
            resp = read_until_id(proc, 2, timeout=15.0)
            assert resp is not None, "no response after reconnect"
            assert resp["result"]["echo"] == "tools/call"
            assert proc.poll() is None, "bridge died during reconnect"

            # And it keeps working afterwards.
            send_line(proc, {"jsonrpc": "2.0", "id": 3, "method": "ping"})
            resp = read_until_id(proc, 3, timeout=10.0)
            assert resp is not None
        finally:
            srv2.stop()
    finally:
        kill(proc)
        srv.stop()


# --------------------------------------------------------------------------- #
# D. stdin EOF -> bridge exits 0.
# --------------------------------------------------------------------------- #
def test_d_stdin_eof_exits():
    port = free_port()
    srv = FakeServer(port)
    srv.start()
    proc = start_bridge(port)
    try:
        send_line(proc, {"jsonrpc": "2.0", "id": 1, "method": "initialize"})
        assert read_response(proc, timeout=10.0) is not None

        proc.stdin.close()           # Claude closed the child's stdin (EOF)
        try:
            rc = proc.wait(timeout=8.0)
        except subprocess.TimeoutExpired:
            kill(proc)
            raise AssertionError("bridge did not exit on stdin EOF")
        assert rc == 0, "bridge exit code %r != 0" % rc
    finally:
        kill(proc)
        srv.stop()


# --------------------------------------------------------------------------- #
# E. After a backend restart, the next request reconnects and the bridge emits a
#    tools/list_changed notification so the client re-lists the (maybe changed)
#    tools, alongside the normal echoed response.
# --------------------------------------------------------------------------- #
def test_e_list_changed_on_reconnect():
    port = free_port()
    srv = FakeServer(port)
    srv.start()
    proc = start_bridge(port)
    try:
        # Handshake (local) + first real call -> opens connection #1.
        send_line(proc, {"jsonrpc": "2.0", "id": 1, "method": "initialize"})
        assert read_response(proc, timeout=10.0)["id"] == 1
        send_line(proc, {"jsonrpc": "2.0", "id": 2, "method": "tools/list"})
        assert read_response(proc, timeout=10.0)["id"] == 2

        # Backend restarts on the same port.
        srv.stop()
        time.sleep(0.5)
        srv2 = FakeServer(port)
        srv2.start()
        try:
            # Next request reconnects (#2) -> list_changed AND the echoed response.
            send_line(proc, {"jsonrpc": "2.0", "id": 3, "method": "tools/call"})
            saw_changed = False
            saw_resp = False
            deadline = time.time() + 15.0
            while time.time() < deadline and not (saw_changed and saw_resp):
                msg = read_response(proc, timeout=5.0)
                if msg is None:
                    break
                if msg.get("method") == "notifications/tools/list_changed":
                    saw_changed = True
                elif msg.get("id") == 3:
                    saw_resp = True
            assert saw_changed, "no tools/list_changed after reconnect"
            assert saw_resp, "no response after reconnect"
        finally:
            srv2.stop()
    finally:
        kill(proc)
        srv.stop()


# --------------------------------------------------------------------------- #
# F. tools/list is answered LOCALLY from the static seed even with NO backend
#    running -- the client can discover tools offline (like libdap's server).
# --------------------------------------------------------------------------- #
def test_f_tools_list_local_no_backend():
    port = free_port()
    proc = start_bridge(port)            # NB: no FakeServer started
    try:
        send_line(proc, {"jsonrpc": "2.0", "id": 1, "method": "initialize"})
        assert read_response(proc, timeout=5.0)["id"] == 1

        send_line(proc, {"jsonrpc": "2.0", "id": 2, "method": "tools/list"})
        resp = read_until_id(proc, 2, timeout=5.0)
        assert resp is not None, "tools/list not answered without a backend"
        names = [t["name"] for t in resp["result"]["tools"]]
        assert "cli_run" in names
        assert "cli_commands" in names
        assert "cpu_trace_on" in names
        assert len(names) >= 5
    finally:
        kill(proc)


# --------------------------------------------------------------------------- #
# G. On the first real connect the bridge refreshes its tool cache FROM the
#    backend (sentinel tools/list) and emits list_changed; a later tools/list
#    then returns the live backend tool set, not the static seed.
# --------------------------------------------------------------------------- #
def test_g_tools_list_refreshed_from_backend():
    port = free_port()
    srv = FakeServer(port, tools=[{"name": "only_backend_tool"}])
    srv.start()
    proc = start_bridge(port)
    try:
        send_line(proc, {"jsonrpc": "2.0", "id": 1, "method": "initialize"})
        assert read_response(proc, timeout=10.0)["id"] == 1

        # A real call connects; the bridge sends its sentinel tools/list and
        # refreshes the cache (7-tool seed -> the backend's single tool) + notifies.
        send_line(proc, {"jsonrpc": "2.0", "id": 2, "method": "tools/call"})
        saw_changed = False
        saw_resp = False
        deadline = time.time() + 15.0
        while time.time() < deadline and not (saw_changed and saw_resp):
            msg = read_response(proc, timeout=5.0)
            if msg is None:
                break
            if msg.get("method") == "notifications/tools/list_changed":
                saw_changed = True
            elif msg.get("id") == 2:
                saw_resp = True
        assert saw_changed, "no list_changed after the cache refreshed from the backend"
        assert saw_resp, "no tools/call response"

        # tools/list now returns the live (refreshed) set, not the static seed.
        send_line(proc, {"jsonrpc": "2.0", "id": 3, "method": "tools/list"})
        resp = read_until_id(proc, 3, timeout=5.0)
        assert resp is not None
        names = [t["name"] for t in resp["result"]["tools"]]
        assert names == ["only_backend_tool"], names
        assert "tools/list" in srv.methods_received(), "backend never got the refresh query"
    finally:
        kill(proc)
        srv.stop()


if __name__ == "__main__":
    failures = 0
    for name, fn in sorted(globals().items()):
        if name.startswith("test_") and callable(fn):
            try:
                fn()
                print("PASS", name)
            except Exception as ex:  # noqa: BLE001
                failures += 1
                print("FAIL", name, "->", repr(ex))
    sys.exit(1 if failures else 0)
