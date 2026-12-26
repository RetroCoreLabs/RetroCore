#!/usr/bin/env python3
# SPDX-License-Identifier: MIT
# Copyright (c) 1985-2026 Ronny Hansen
# RetroCore Labs - https://github.com/RetroCoreLabs
# RetroCore -- Emulating yesterday's technology with today's code
#
# RetroCore WebSocket terminal gateway.
#
# Bridges external TCP terminal clients (PuTTY / telnet / retroterm) to a RetroCore
# emulator that runs in a browser (WASM) and cannot open raw TCP itself. The browser's
# WebSocket-gateway transport connects here; this process exposes the machine's serial
# ports to the outside world over plain TCP.
#
#   PuTTY / retroterm  --TCP-->  this gateway  --WebSocket-->  browser emulator
#
# It speaks the SAME hybrid binary/JSON protocol as the nd100x gateway (gateway.js), so
# tooling built for that protocol (retroterm) works unchanged. See README.md in this
# folder for the full protocol. Only the TERMINAL subset is implemented (no HDLC / disk).
#
#   Binary frames (over the WebSocket):
#     0x01  term-input   [0x01][identCode][data...]   gateway -> emulator (client keystrokes)
#     0x02  term-output  [0x02][identCode][data...]   emulator -> gateway (device output)
#   JSON control frames:
#     {"type":"register","terminals":[{"identCode":N,"name":"serial0"},...]}  emulator -> gateway
#     {"type":"client-connected","identCode":N}     {"type":"client-disconnected","identCode":N}
#
# Usage:  python retrocore_gateway.py [--ws-port 8765] [--tcp-port 5001] [--verbose]
#
# Requires: pip install websockets

import argparse
import asyncio
import json
import sys

try:
    import websockets
except ImportError:
    print("This gateway needs the 'websockets' package:  pip install websockets", file=sys.stderr)
    sys.exit(1)

# Binary frame type discriminators (first byte).
TERM_INPUT = 0x01    # gateway -> emulator   [0x01][identCode][data]
TERM_OUTPUT = 0x02   # emulator -> gateway   [0x02][identCode][data]
DAP_TO_EMU = 0x30    # gateway -> emulator   [0x30][data]  Debug Adapter Protocol bytes (no identCode — single session)
DAP_FROM_EMU = 0x31  # emulator -> gateway   [0x31][data]


class Gateway:
    """Single-emulator terminal gateway: one WebSocket (the emulator) fanned out to many
    TCP terminal clients, routed by identCode."""

    def __init__(self, verbose=False):
        self.verbose = verbose
        self.emulator_ws = None                  # the one connected emulator WebSocket
        self.registered = {}                     # identCode -> name (from the 'register' message)
        self.bindings = {}                       # identCode -> asyncio.StreamWriter (bound TCP client)
        self.dap_client = None                   # the one tunnelled DAP client (StreamWriter), or None

    def log(self, *a):
        print("[gateway]", *a)

    def vlog(self, *a):
        if self.verbose:
            print("[gateway]", *a)

    # ---- WebSocket side (the emulator) -------------------------------------------------

    async def handle_emulator(self, ws):
        if self.emulator_ws is not None:
            await ws.close(code=4000, reason="an emulator is already connected")
            return
        self.emulator_ws = ws
        self.log("emulator connected")
        try:
            async for message in ws:
                if isinstance(message, bytes):
                    await self._on_binary(message)
                else:
                    await self._on_json(message)
        except websockets.ConnectionClosed:
            pass
        finally:
            self.emulator_ws = None
            self.registered = {}
            # Drop every bound TCP client — their terminals are gone.
            for w in list(self.bindings.values()):
                try:
                    w.close()
                except Exception:
                    pass
            self.bindings = {}
            if self.dap_client is not None:
                try:
                    self.dap_client.close()
                except Exception:
                    pass
                self.dap_client = None
            self.log("emulator disconnected")

    async def _on_binary(self, frame):
        if len(frame) < 1:
            return
        if frame[0] == TERM_OUTPUT and len(frame) >= 2:
            ident = frame[1]
            data = frame[2:]
            writer = self.bindings.get(ident)
            if writer is not None and data:
                try:
                    writer.write(data)
                    await writer.drain()
                except Exception:
                    pass  # client vanished; the TCP handler will clean up
            # If no client is bound to this identCode, the output is silently discarded.
        elif frame[0] == DAP_FROM_EMU:
            # Debug Adapter Protocol response/event bytes from the browser machine's DAP server,
            # destined for the tunnelled DAP client (VS Code etc.) on the DAP TCP port.
            data = frame[1:]
            writer = self.dap_client
            if writer is not None and data:
                try:
                    writer.write(data)
                    await writer.drain()
                except Exception:
                    pass

    async def _on_json(self, text):
        try:
            msg = json.loads(text)
        except json.JSONDecodeError:
            return
        if msg.get("type") == "register":
            self.registered = {}
            for t in msg.get("terminals", []):
                self.registered[int(t["identCode"])] = t.get("name", "term" + str(t["identCode"]))
            self.log("registered", len(self.registered), "terminal(s):",
                     ", ".join(f"{n}(id={i})" for i, n in self.registered.items()))

    async def send_term_input(self, ident, data):
        ws = self.emulator_ws
        if ws is None:
            return
        try:
            await ws.send(bytes([TERM_INPUT, ident]) + bytes(data))
        except Exception:
            pass

    async def send_control(self, obj):
        ws = self.emulator_ws
        if ws is None:
            return
        try:
            await ws.send(json.dumps(obj))
        except Exception:
            pass

    # ---- TCP side (terminal clients) ---------------------------------------------------

    async def handle_tcp_client(self, reader, writer):
        peer = writer.get_extra_info("peername")
        self.vlog("TCP client", peer, "connected")
        ident = await self._select_terminal(reader, writer)
        if ident is None:
            try:
                writer.close()
            except Exception:
                pass
            return

        self.bindings[ident] = writer
        await self.send_control({"type": "client-connected", "identCode": ident})
        name = self.registered.get(ident, "term")
        writer.write(("\r\nConnected to " + name + ".\r\n").encode("ascii"))
        await writer.drain()
        self.log("TCP", peer, "bound to", name, "(id=" + str(ident) + ")")

        try:
            while True:
                data = await reader.read(4096)
                if not data:
                    break
                await self.send_term_input(ident, data)
        except Exception:
            pass
        finally:
            if self.bindings.get(ident) is writer:
                del self.bindings[ident]
                await self.send_control({"type": "client-disconnected", "identCode": ident})
            try:
                writer.close()
            except Exception:
                pass
            self.vlog("TCP client", peer, "disconnected from id=" + str(ident))

    # ---- DAP tunnel (port 4711) --------------------------------------------------------

    async def handle_dap_client(self, reader, writer):
        # Tunnel a Debug Adapter Protocol client (VS Code, etc.) on the DAP TCP port to the
        # browser machine's in-browser DAP server over the WebSocket. The raw DAP stream
        # (Content-Length framed JSON) is relayed verbatim; the gateway parses nothing.
        peer = writer.get_extra_info("peername")
        if self.emulator_ws is None:
            writer.write(b"No emulator connected.\r\n")
            try:
                await writer.drain()
            finally:
                writer.close()
            return
        if self.dap_client is not None:
            writer.write(b"A DAP client is already connected.\r\n")
            try:
                await writer.drain()
            finally:
                writer.close()
            return

        self.dap_client = writer
        await self.send_control({"type": "dap-connect"})
        self.log("DAP client", peer, "tunnelled to the browser machine")
        try:
            while True:
                data = await reader.read(4096)
                if not data:
                    break
                ws = self.emulator_ws
                if ws is None:
                    break
                try:
                    await ws.send(bytes([DAP_TO_EMU]) + data)
                except Exception:
                    break
        except Exception:
            pass
        finally:
            if self.dap_client is writer:
                self.dap_client = None
                await self.send_control({"type": "dap-disconnect"})
            try:
                writer.close()
            except Exception:
                pass
            self.vlog("DAP client", peer, "disconnected")

    # Present a menu of FREE registered terminals and read the client's pick.
    async def _select_terminal(self, reader, writer):
        while True:
            free = [(i, n) for i, n in self.registered.items() if i not in self.bindings]
            if not free:
                writer.write(b"\r\nNo free ports (is the emulator connected?). Disconnecting.\r\n")
                await writer.drain()
                return None

            menu = ["\r\n=== RetroCore gateway ==="]
            for n, (ident, name) in enumerate(free, start=1):
                menu.append(f" {n}) {name} (id={ident})")
            menu.append(f"Select port (1-{len(free)}), ENTER for first, or Q to quit: ")
            writer.write(("\r\n".join(menu)).encode("ascii"))
            await writer.drain()

            line = await self._read_line(reader, writer)
            if line is None:
                return None
            line = line.strip()
            if line == "":
                return free[0][0]
            if line in ("q", "Q"):
                return None
            if line.isdigit():
                k = int(line)
                if 1 <= k <= len(free):
                    return free[k - 1][0]
            writer.write(b"Invalid selection.\r\n")
            await writer.drain()

    # Read one CR/LF-terminated line, echoing printable chars (we run character-at-a-time).
    async def _read_line(self, reader, writer):
        buf = bytearray()
        while True:
            b = await reader.read(1)
            if not b:
                return None
            c = b[0]
            if c == 0xFF:  # telnet IAC — skip the 2 following negotiation bytes
                await reader.read(2)
                continue
            if c in (0x0D, 0x0A):
                writer.write(b"\r\n")
                await writer.drain()
                return buf.decode("ascii", "ignore")
            if c in (0x08, 0x7F):  # backspace
                if buf:
                    buf.pop()
                    writer.write(b"\x08 \x08")
                    await writer.drain()
                continue
            if 0x20 <= c < 0x7F:
                buf.append(c)
                writer.write(bytes([c]))  # echo
                await writer.drain()


async def main():
    ap = argparse.ArgumentParser(description="RetroCore WebSocket terminal gateway")
    ap.add_argument("--ws-port", type=int, default=8765, help="WebSocket port the emulator connects to (default 8765)")
    ap.add_argument("--tcp-port", type=int, default=5001, help="TCP port terminal clients connect to (default 5001)")
    ap.add_argument("--dap-port", type=int, default=4711, help="TCP port a DAP client (VS Code) tunnels through (default 4711; 0 disables)")
    ap.add_argument("--host", default="0.0.0.0", help="bind address (default all interfaces)")
    ap.add_argument("--verbose", action="store_true")
    args = ap.parse_args()

    gw = Gateway(verbose=args.verbose)

    ws_server = await websockets.serve(gw.handle_emulator, args.host, args.ws_port)
    tcp_server = await asyncio.start_server(gw.handle_tcp_client, args.host, args.tcp_port)
    dap_server = None
    if args.dap_port:
        dap_server = await asyncio.start_server(gw.handle_dap_client, args.host, args.dap_port)

    gw.log(f"WebSocket (emulator) on :{args.ws_port}   TCP (terminals) on :{args.tcp_port}"
           + (f"   DAP on :{args.dap_port}" if dap_server else "   DAP disabled"))
    gw.log("waiting for the browser emulator to connect, then connect a terminal (e.g. telnet localhost "
           + str(args.tcp_port) + ")")
    if dap_server:
        async with ws_server, tcp_server, dap_server:
            await asyncio.Future()  # run forever
    else:
        async with ws_server, tcp_server:
            await asyncio.Future()  # run forever


if __name__ == "__main__":
    try:
        asyncio.run(main())
    except KeyboardInterrupt:
        pass
