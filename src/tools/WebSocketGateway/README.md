# RetroCore WebSocket terminal gateway

A small reference **gateway** that lets a RetroCore emulator running **in a browser** (WASM —
which cannot open raw TCP) expose its machine's serial ports to ordinary TCP terminal clients
(PuTTY, telnet, [retroterm](https://github.com/RetroCoreLabs)).

```
 PuTTY / telnet / retroterm  --TCP :5001-->  retrocore_gateway.py  --WebSocket :8765-->  browser emulator
                                              (this folder)                              (Transports.Tcp, #if BROWSER)
```

The browser side is the RetroCore **WebSocket-gateway transport** (built into the `net9.0-browser`
flavour of `RetroCore.Transports.Tcp`); it bridges a character device (`serial0`,
`serial1`, …) to this gateway over a WebSocket. This gateway is intentionally protocol-compatible
with the **nd100x gateway** (`gateway.js`), so retroterm and any other client built for that
protocol work unchanged.

## Run it

```bash
pip install websockets
python retrocore_gateway.py                 # WS :8765 (emulator), TCP :5001 (terminals)
python retrocore_gateway.py --ws-port 9000 --tcp-port 2323 --verbose
```

1. Start the gateway.
2. Open the RetroCore browser app and attach a serial port to `ws://<host>:8765` (the
   WebSocket-gateway transport).
3. `telnet localhost 5001` (or point PuTTY / retroterm at it) → pick a port from the menu → you
   are now typing into the emulated machine's serial line.

Run the self-test (no browser needed — it fakes both ends):

```bash
python test_gateway.py        # PASS: gateway relays term-input + term-output by identCode
```

## Protocol (the WebSocket interface)

One WebSocket connection from the emulator to the gateway. **Binary** frames carry the
high-frequency byte traffic; **JSON text** frames carry infrequent control. This is the terminal
subset of the nd100x gateway protocol (HDLC / disk frame types exist there but are not used here).

### Binary frames

The first byte is a type discriminator; the second is the `identCode` (a 1-byte id that multiplexes
many ports over the one socket); the rest is raw data. The length is implicit (the WebSocket frames
it).

| Type | Direction | Name | Layout |
|------|-----------|------|--------|
| `0x01` | gateway → emulator | **term-input** | `[0x01][identCode][data…]` — client keystrokes into the device's RX |
| `0x02` | emulator → gateway | **term-output** | `[0x02][identCode][data…]` — device output to the bound client |
| `0x30` | gateway → emulator | **dap-to-emu** | `[0x30][data…]` — DAP client bytes → the machine's DAP server (no identCode; single session) |
| `0x31` | emulator → gateway | **dap-from-emu** | `[0x31][data…]` — DAP server bytes → the tunnelled DAP client |

Output for an `identCode` with no client bound is silently dropped.

### JSON control frames

```jsonc
// emulator -> gateway, sent on connect (and whenever the port set changes):
{ "type": "register", "terminals": [ { "identCode": 43, "name": "serial0" },
                                     { "identCode": 44, "name": "serial1" } ] }

// gateway -> emulator, when a TCP client binds / leaves a port:
{ "type": "client-connected",    "identCode": 43 }
{ "type": "client-disconnected", "identCode": 43 }

// gateway -> emulator, when a DAP client attaches / detaches on the DAP port:
{ "type": "dap-connect" }
{ "type": "dap-disconnect" }
```

The gateway replaces its terminal list on every `register`. A `register` with the live ports is
what lets the TCP-side menu show the right names. `identCode` values are arbitrary per emulator
(RetroCore assigns one per character device); nd100x uses the ND hardware ident (43–50 decimal).

### TCP side (terminal clients)

A connecting client is shown a numbered menu of the **free** registered terminals (ones no other
client is bound to), picks one, and is then bridged byte-for-byte. Telnet `IAC` (0xFF) negotiation
bytes are skipped. This mirrors the desktop `console.mux` port selector — same idea, reached over a
WebSocket instead of a local socket.

## DAP tunnel (port 4711)

A browser-hosted machine also can't open the raw TCP port a debugger (VS Code) attaches to. The
gateway adds a **DAP tunnel**: a debugger connects to `--dap-port` (default **4711**), and its raw
DAP stream (Content-Length-framed JSON) is relayed verbatim over the WebSocket as `0x30` /
`0x31` frames to the machine's in-browser DAP server. Only one DAP client at a time (DAP is a
single session); a second connection is refused.

```
 VS Code  --TCP :4711-->  retrocore_gateway.py  --WS 0x30/0x31-->  browser machine DAP server
```

```bash
python retrocore_gateway.py --dap-port 4711     # 0 disables the tunnel
```

**Browser-side requirement (coexists with the pop-out DAP window).** The in-browser machine runs
its DAP server for the **pop-out debugger window** (a separate browser window). The tunnelled
external client (4711) is a SECOND front end onto that same DAP server, so the browser side must
route both: the `0x30`/`0x31` tunnel stream AND the in-page pop-out window into/out of the one DAP
server. That multiplexing is browser-side work (the WebSocket-gateway transport + the browser DAP
wiring); the gateway here is transport-agnostic and simply tunnels the external client's bytes.

## Writing your own gateway

The protocol is deliberately tiny: serve a WebSocket, parse `register`, route `0x02` frames to the
client bound to that `identCode`, and wrap inbound client bytes as `0x01` frames. `retrocore_gateway.py`
is ~200 lines and is the reference. A gateway can relay the TCP side to anything — a real serial
port, another telnet host, a modem — without the emulator caring.

## Reference

- nd100x gateway protocol: `E:\Dev\Emulators\ND\nd100x\docs\GATEWAY-PROTOCOL.md` (the authoritative
  spec this is compatible with) and its `tools/nd100-gateway/gateway.js`.
