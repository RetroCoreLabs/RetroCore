# Terminal I/O Roadmap — telnet, virtual terminals, outbound TCP, WiFi modem

> **STATUS: PLANNED — not started.** Captures a cross-machine networking /
> terminal-I/O subsystem that's needed by many emulators (Sun-3, Sun-4c,
> Sun-4m, ND-100, BSD-on-ND100, Mac SE/30, Tiki-100, future ND-500, etc.).
> Each of those exposes character devices (SCC, ZS, MFP, DUART) that
> today have no host-side endpoint other than the unit-test event hook.
> Don't start any of this until the per-machine cores boot to a useful
> state — the prerequisites (display, scheduler, MMU, disk) come first.

Full path of this file:
`E:\Dev\Repos\Ronny\RetroCore\src\TERMINAL-IO-ROADMAP.md`

## Why this is one subsystem, not per-machine

Every classic-era emulator we host eventually wants the same five
things from its character devices:

1. A way to **see** the bytes the guest emits (console, log, scrollback).
2. A way to **type** bytes back into the guest (keystrokes, paste).
3. **Multiple virtual terminals** so a multi-port machine (Sun has 2 SCCs
   = 4 channels; ND-100 has ND-bus terminals) shows each port separately
   without one window per machine.
4. **Remote access** — telnet/SSH-style inbound TCP so a developer can
   attach a real terminal emulator (PuTTY, xterm) to e.g. ttya.
5. **Outbound** — for emulators that model a modem (Hayes AT-command
   wrapper around a TCP/WebSocket connection) so the guest OS can
   "dial out" to a BBS, IRC, or modern internet endpoint.

Implementing this once shared = one well-tested surface. Implementing
it per-machine = N inconsistent half-finished bridges.

## Tier and package shape

```
RetroCore.TerminalIO              (new — top-level abstractions)
RetroCore.TerminalIO.Telnet       (inbound telnet server + RFC 854 negotiation)
RetroCore.TerminalIO.Hayes        (Hayes AT-command wrapper for outbound)
RetroCore.TerminalIO.WifiModem    (RetroNet/WIC64-style outbound)
RetroCore.Hosting.Machines.TerminalConsole         (host-side virtual-terminal manager)
```

Tier graph:

- `Emulation.TerminalIO` (abstractions) — `ICharacterDevice` (already
  exists for some chips), `ITerminalEndpoint`, `TerminalSession`. Zero
  external deps.
- `Emulation.TerminalIO.Telnet` — `TelnetServer` listens on a TCP port,
  accepts RFC-854 connections, exposes each as an `ITerminalEndpoint`
  that the machine binds to.
- `Emulation.TerminalIO.Hayes` — wraps an `ITerminalEndpoint` with
  Hayes-AT state machine (`ATDT <host:port>` opens a sockets stream,
  `+++ATH` hangs up). Used by modem emulation.
- `Emulation.TerminalIO.WifiModem` — modern equivalent, exposes WiFi
  AT commands (`AT+CWLAP`, `AT+CIPSTART`) so a guest that talks WIC64
  / RetroNet protocol over a serial port reaches the live internet.
- `Cli.Hosts.TerminalConsole` — multi-tab terminal window in the SDL2 /
  Avalonia hosts. Alt-1 / Alt-2 / Alt-3 cycle virtual terminals. Each
  tab is an `ITerminalEndpoint` driven by the active machine.

## Machine integration shape

A machine that owns a character device wires it once:

```csharp
// In MachineBase ctor or BuildBundle:
_sccConsole.OnChannelATransmit += b => _terminalManager.Get("ttya").Write(b);
_terminalManager.Get("ttya").OnReceive += b => _sccConsole.QueueChannelAReceive(b);
```

The machine doesn't know whether the endpoint is a host console window,
an inbound telnet connection, or a script feeding bytes. The terminal
manager owns the routing.

## Bindings users want at runtime

| Endpoint | Form | Notes |
|---|---|---|
| Local virtual terminal (Alt-1) | `tty:1` | Default for primary console |
| Local virtual terminal (Alt-2) | `tty:2` | e.g. ttyb / second SCC port |
| Inbound telnet on port 23 | `telnet:listen=23` | Multi-machine; one machine per port range |
| Outbound to BBS | `hayes:`<br/>(AT-dial dialled from the guest at runtime) | No fixed endpoint at bind time |
| Outbound WiFi modem | `wifi:`<br/>(AT-CWLAP from the guest) | Same shape |
| Log to file | `file:capture.log` | Test/debug — bytes appended |
| Bidirectional script | `script:expect.lua` | Test automation |

## Cross-references — which emulators benefit

| Machine package | Character devices | Today |
|---|---|---|
| `Machines.Sun3` | 2 × Z8530 SCC | Unit-test event hook only |
| `Machines.Sun4c` | 2 × Z8530 SCC | Unit-test event hook only |
| `Machines.Sun4m` | 2 × Z8530 SCC | Unit-test event hook (this drove the roadmap — boot reaches OBP but only tests can see it) |
| `Machines.MacClassic` | SCC (modem + printer) | None |
| `Machines.MacSE30` | SCC (modem + printer) | None |
| `Machines.Tiki100` | Z80 SIO | Console-host hookup |
| `Machines.ND100` | NDBusTerminal | Legacy network-server class, will fold into this |
| `Machines.PDP11` | DL11/SLU | None |

## Scope guardrails (so this stays one cohesive landing later, not creep)

- **No backwards-compat shims for the legacy `ConnectionManager`.** That
  class lives in `Emulated.HW\Common\Machine\` and serves the legacy
  ND-100 path; the new package is forward-only.
- **No GUI dependencies in `Emulation.TerminalIO`** — abstractions stay
  zero-dep. SDL2 / Avalonia widgets live in
  `Cli.Hosts.TerminalConsole` (or per-host packages).
- **Keystroke encoding is the machine's job, not the terminal's.** The
  terminal endpoint deals in 8-bit bytes. Mapping host-key → SCC
  receive-byte (or to a matrix-keyboard scancode) is per-machine.
- **No async/await.** Per project rule. The TCP plumbing uses sync
  socket APIs in a worker thread.

## Order of operations when we eventually pick this up

1. Land `Emulation.TerminalIO` abstractions + `Telnet` implementation
   first. Validate with the simplest machine that already boots to a
   prompt (Tiki-100? Apple I?). Cross-test with `telnet localhost 23`
   from PuTTY.
2. Add `Cli.Hosts.TerminalConsole` multi-tab UI. Bind Alt-1/2/3.
3. Cut Sun-4m's `SccConsole.OnChannelATransmit` over to the manager so
   the SDL2 demo finally sees the OBP prompt without running tests.
4. Repeat per machine in priority order (Sun-3 → Mac SE/30 → etc.).
5. **Last**: Hayes + WiFi-modem outbound — only after a stable inbound
   surface is real-world-validated by at least two machines.

## What this roadmap does NOT cover

- Network-card emulation (LANCE, NE2000, etc.) — those are *block-mode*
  Ethernet, not character. Their host bridge is TAP / pcap, separate
  problem.
- Audio capture / playback (CS4231, SID). Same character-vs-stream
  rationale — different roadmap.
- Disk image attachment — handled by the block-device controller model
  (`AddController` + `MachineStorageManager`) per `docs/storage.md`.
