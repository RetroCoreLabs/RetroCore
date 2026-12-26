#!/usr/bin/env python3
# SPDX-License-Identifier: MIT
# Copyright (c) 1985-2026 Ronny Hansen
# RetroCore Labs - https://github.com/RetroCoreLabs
#
# Self-test for retrocore_gateway.py: starts the gateway in-process, connects a fake
# emulator (WebSocket) and a fake terminal client (TCP), and verifies term-input /
# term-output are relayed by identCode. Run:  python test_gateway.py
#
# Requires: pip install websockets

import asyncio
import json
import sys

import websockets

from retrocore_gateway import Gateway, TERM_INPUT, TERM_OUTPUT, DAP_TO_EMU, DAP_FROM_EMU


async def read_until(reader, needle, timeout=2.0):
    buf = bytearray()
    async def _pump():
        while needle not in buf:
            chunk = await reader.read(256)
            if not chunk:
                return
            buf.extend(chunk)
    await asyncio.wait_for(_pump(), timeout)
    return bytes(buf)


async def run_test():
    gw = Gateway(verbose=False)
    ws_server = await websockets.serve(gw.handle_emulator, "127.0.0.1", 0)
    ws_port = ws_server.sockets[0].getsockname()[1]
    tcp_server = await asyncio.start_server(gw.handle_tcp_client, "127.0.0.1", 0)
    tcp_port = tcp_server.sockets[0].getsockname()[1]
    dap_server = await asyncio.start_server(gw.handle_dap_client, "127.0.0.1", 0)
    dap_port = dap_server.sockets[0].getsockname()[1]

    # Fake emulator connects + registers one terminal (serial0, identCode 43).
    emu = await websockets.connect(f"ws://127.0.0.1:{ws_port}")
    await emu.send(json.dumps({"type": "register", "terminals": [{"identCode": 43, "name": "serial0"}]}))
    await asyncio.sleep(0.15)  # let the gateway process 'register'

    # Fake terminal client connects, sees the menu, picks serial0.
    reader, writer = await asyncio.open_connection("127.0.0.1", tcp_port)
    menu = await read_until(reader, b"serial0")
    assert b"serial0" in menu, menu
    writer.write(b"1\n")
    await writer.drain()
    await read_until(reader, b"Connected to serial0")

    # client-connected control message reached the emulator.
    cc = json.loads(await asyncio.wait_for(emu.recv(), 2))
    assert cc == {"type": "client-connected", "identCode": 43}, cc

    # TCP -> emulator : term-input (0x01).
    writer.write(b"AB")
    await writer.drain()
    msg = await asyncio.wait_for(emu.recv(), 2)
    assert msg == bytes([TERM_INPUT, 43]) + b"AB", msg

    # emulator -> TCP : term-output (0x02).
    await emu.send(bytes([TERM_OUTPUT, 43]) + b"XY")
    got = await read_until(reader, b"XY")
    assert b"XY" in got, got

    # Output for an unbound identCode is silently dropped (no crash).
    await emu.send(bytes([TERM_OUTPUT, 99]) + b"ZZ")
    await asyncio.sleep(0.05)

    # ---- DAP tunnel (port 4711) -------------------------------------------------------
    dap_reader, dap_writer = await asyncio.open_connection("127.0.0.1", dap_port)
    dc = json.loads(await asyncio.wait_for(emu.recv(), 2))
    assert dc == {"type": "dap-connect"}, dc

    # DAP client -> emulator (0x30).
    dap_writer.write(b'{"seq":1,"type":"request"}')
    await dap_writer.drain()
    d2e = await asyncio.wait_for(emu.recv(), 2)
    assert d2e == bytes([DAP_TO_EMU]) + b'{"seq":1,"type":"request"}', d2e

    # emulator -> DAP client (0x31).
    await emu.send(bytes([DAP_FROM_EMU]) + b'{"seq":1,"type":"response"}')
    got_dap = await read_until(dap_reader, b'"response"')
    assert b'"response"' in got_dap, got_dap

    # A second DAP client is refused (single session).
    r2, w2 = await asyncio.open_connection("127.0.0.1", dap_port)
    busy = await asyncio.wait_for(r2.read(256), 2)
    assert b"already connected" in busy, busy
    w2.close()

    print("PASS: gateway relays term-input + term-output by identCode (retroterm-compatible framing)")
    print("PASS: gateway tunnels DAP both ways + refuses a second DAP client")
    dap_writer.close()

    writer.close()
    await emu.close()
    ws_server.close()
    tcp_server.close()
    dap_server.close()
    await ws_server.wait_closed()


if __name__ == "__main__":
    try:
        asyncio.run(run_test())
    except AssertionError as e:
        print("FAIL:", e, file=sys.stderr)
        sys.exit(1)
