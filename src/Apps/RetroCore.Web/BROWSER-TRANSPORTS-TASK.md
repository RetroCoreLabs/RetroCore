# Task briefing — Browser transports + DAP tunnel (for the WASM front-end owner)

This is a self-contained command/briefing for whoever owns the RetroCore WASM front end
(`RetroCore.Desktop.Wasm` + `RetroCore.Hosting.Machines.WASM`). The desktop side,
the shared core, the protocol, and the **server end (a tested Python gateway)** are all done;
what remains is the **browser-side, JS-interop, browser-verified** work, which belongs here.

## Goal

Let a RetroCore machine running in the browser (WASM, no raw sockets) reach the outside world:

1. **P4 — WebSocket→gateway transport:** bridge a machine character device (`serial0`, …) over a
   WebSocket to the RetroCore gateway, so external TCP terminals (PuTTY/telnet/**retroterm**) can
   talk to it. **Includes tunnelling DAP** to the in-browser debugger.
2. **P5 — Web Serial transport:** bridge a character device to a **real** serial port via the
   Web Serial API (`navigator.serial`, Chrome/Edge).

## Already done — DO NOT rebuild

- `RetroCore.Transports.Tcp` **multi-targets `net9.0` + `net9.0-browser`**; desktop
  transports (TCP/serial/SSH/mux/file/stdio) are `#if !BROWSER`'d out. **Browser transports go in
  the same lib under `#if BROWSER`.** (commit `808bed811`)
- The neutral core: `IConsoleTransport`, `CharacterDeviceManager`, `ICharacterDeviceRegistry`,
  `IMachineConsole`. **A browser transport just implements `IConsoleTransport`.** Each machine's
  serial ports are already registered with `MachineBase.CharacterDevices` (verified).
- **The gateway is the SERVER end and is TESTED:** `src/Apps/WebSocketGateway/retrocore_gateway.py`
  (terminals `0x01`/`0x02` + `register`, and the **DAP tunnel** `0x30`/`0x31`). Run it to verify
  your browser code. Protocol: `src/Apps/WebSocketGateway/README.md` (authoritative) + memory
  `reference_nd100x_gateway_protocol.md`. It is nd100x/retroterm-compatible.

## Protocol (what the browser transport must speak over the WebSocket)

Binary frames `[type][identCode?][data…]`; JSON text frames for control.

| Frame | Dir (browser=emulator) | Meaning |
|------|------------------------|---------|
| `0x01` `[id][data]` | recv | term-input → `device.TryWriteByte` |
| `0x02` `[id][data]` | send | `device.OnByteOutput` → here |
| `0x30` `[data]` | recv | DAP client bytes → feed the in-browser DAP server |
| `0x31` `[data]` | send | DAP server bytes → here |
| JSON `register` | send on connect | `{"type":"register","terminals":[{"identCode":N,"name":"serial0"},…]}` |
| JSON `client-connected/-disconnected`, `dap-connect/-disconnect` | recv | control |

Assign one `identCode` per character device (stable per session).

## P4 — WebSocketGatewayTransport (`#if BROWSER`)

- New `Transports.Tcp/src/WebSocketGatewayTransport.cs`, `#if BROWSER`, implements `IConsoleTransport`.
- `Attach`: open a WebSocket to the configured gateway URL (JS interop); send `register`; subscribe
  `device.OnByteOutput` → `[0x02][id][bytes]`; on inbound `[0x01][id][data]` → `device.TryWriteByte`.
- **Config choice:** gateway URL + whether offered, wired into the WASM config; spec e.g.
  `ws:<gatewayUrl>` in the (browser) spec factory.
- **JS interop wiring:** `Transports.Tcp` is a class library, not an RCL, so the JS module is best
  delivered by THIS app (`wwwroot/`). Follow the existing `window.retrocore` IIFE pattern in
  `wwwroot/retrocore.js`. Likely cleanest: the WASM host passes a small interop adapter
  (`IJSRuntime` + `DotNetObjectReference`) into the transport, rather than the lib importing JS
  directly. Decide + keep it tidy.

## P5 — WebSerialTransport (`#if BROWSER`)

- New `Transports.Tcp/src/WebSerialTransport.cs`, `#if BROWSER`, implements `IConsoleTransport`.
- JS interop to `navigator.serial`: `requestPort()` on a user gesture (permission prompt),
  `open({baudRate})`, a read loop → `device.TryWriteByte`, `device.OnByteOutput` → the writable
  stream. Feature-detect `navigator.serial`; degrade gracefully on Firefox/Safari.

## DAP tunnel + pop-out window — the integration to design

**Current state:** the browser DAP UI is a PLACEHOLDER (`Pages/Debugger.razor` ~line 18 — "will be
built here once the spec is provided; the engine already exposes a DebugGate / DAP session"). So the
**pop-out DAP window is also to-be-built**, on the engine's existing DAP session.

Build the in-browser DAP server to accept TWO front ends onto the ONE debug session:
1. the in-browser **pop-out debugger window** (likely `window.open`'d), and
2. the **tunnelled external client** — `0x30` bytes from the gateway feed the DAP session;
   the session's output → `0x31` back to the gateway → the external debugger (VS Code on `:4711`).

DAP is single-session per client, so define the multiplexing policy first (e.g. one active
controller + mirrored events, or last-attached-wins). **FIRST STEP: map how the engine's
`DebugGate`/DAP session is consumed today**, then choose the policy so the tunnel is a clean second
client, not a conflict.

## Verify (you have a browser; the desktop side can't)

```bash
python src/Apps/WebSocketGateway/retrocore_gateway.py --verbose
# run the WASM app; attach serial0 to ws://localhost:8765
telnet localhost 5001        # pick serial0 → type → see it in the machine
# DAP: point a debugger at localhost:4711 → tunnels to the in-browser DAP server
```

## Constraints

- `#if BROWSER` for all of it; keep BOTH `net9.0` and `net9.0-browser` builds green, and the desktop
  tests untouched.
- Repo rules: no LINQ / no `foreach`, named delegates (no bare `Action`/`Func`/`EventArgs`),
  comments kept generously. Validate the browser build + a real browser run before reporting done.
