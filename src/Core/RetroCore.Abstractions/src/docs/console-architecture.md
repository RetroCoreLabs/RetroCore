# Console / Serial / Modem Architecture

Full path: `E:\Dev\Repos\Ronny\RetroCore\src\Core\RetroCore.Abstractions\src\docs\console-architecture.md`

## Problem

Some emulated machines (Apple I, Generic8080, CP/M, ND-100 console-only,
Sun-3 pre-init) deliver their primary output through a byte-stream serial
port rather than a framebuffer. Some graphics machines ALSO have serial
ports (Mac SE/30 modem, Tiki-100 SerA/SerB, ND-100 HDLC link, Sun-3
zs-onboard). All of these need:

- A uniform host-side surface for reading machine output and feeding back
  keystrokes
- A way to render the byte stream — natively as VT100/VT52/ANSI in the
  host window, OR raw text for teletype-style machines
- A way to expose the byte stream over the network (TCP/telnet, Hayes
  modem, optionally SSH / websocket later)
- Support for multiple ports per machine, each independently
  renderer-attached and transport-attached

Today's `IConsoleMachine` in `Machines.Base` is callback-based and assumes
ONE port per machine (CPM80 / CpmZ80). It can't model multi-port machines
and bakes the host-side IO into the machine class. We need a port-based
abstraction.

## Five-layer model

```
Layer 5  HOST                    ── Cli.Hosts.Sdl2, UI.RetroCore (Avalonia)
         "wire this port to that
          transport with that
          renderer"

Layer 4  RENDERER                ── Chips.Terminal (Vt100Renderer, RawTextRenderer)
         IConsoleRenderer        IConsoleRenderer.Attach(IMachineConsole)
                                 Exposes IDisplayChip → host paints it

Layer 3  TRANSPORT               ── Transports.Tcp, Transports.Modem
         IConsoleTransport       IConsoleTransport.Attach(IMachineConsole)
                                 Owns worker thread + ring buffer

Layer 2  PORT                    ── Abstractions (THIS package)
         IMachineConsole         The contract everything else talks to
         ISerialPort             (adds modem signals)
         IConsoleHost            Machine-side marker

Layer 1.5 ADAPTER                ── Machines.<X>/Console/ (until shared)
         Bridges chip events     Thin chip-specific class that subscribes to
         to IMachineConsole      the chip's TX event and re-raises OnByteOutput,
                                 plus forwards TryWriteByte into the chip's
                                 RX FIFO. NO buffering, NO IConsoleHistory,
                                 NO policy. Lives OUTSIDE the chip package so
                                 Chips.* stays pure silicon emulation.
                                 Example: Z8530ChannelConsole in
                                 Machines.Sun4m/src/Console/ (extracts to a
                                 shared adapter package when the second SCC
                                 machine arrives).

         HISTORY DECORATOR       ── Machines.Base/Console/
         IConsoleHistory ring    Generic IMachineConsole decorator that
                                 wraps any inner port + a power-of-two ring
                                 buffer. Machines that want late-attach
                                 replay wrap their chip-port adapter with
                                 HistoryBufferedConsole; pure pass-through
                                 when capacity=0. Buffering is a HOST
                                 concern — never inside a chip adapter.

Layer 1  CHIP                    ── Chips.Motorola.ACIA.MC6850, Chips.Zilog.Z8530, ...
         Emulated silicon        Pure register / signal / IRQ emulation. Has
                                 NO awareness of IMachineConsole; never
                                 imports the Abstractions.Machines.Console
                                 namespace. Knowledge flow is one-way: the
                                 adapter (Layer 1.5) knows the chip; the
                                 chip does not know the adapter.
```

## Layer contracts

### Layer 1 — Chips expose ports

Every UART / DART / ACIA / HDLC chip that already exists in `Chips.*`
implements `IMachineConsole` on its register pair. Each port is one
side of the silicon (`Z80Dart` channels A and B = two ports;
`MC6850ACIA` = one port).

The chip's existing register read/write paths feed bytes INTO the port
on transmit (`OnByteOutput` fires when the TX buffer drains) and pull
bytes OUT of the port on receive (`TryWriteByte` populates the RX FIFO).

### Layer 2 — Port abstraction

`IMachineConsole` — single byte stream, thread-safe for one
producer + one consumer per direction. Properties: `Name`, `Kind`,
`BaudRate`, `Encoding`, `CanAcceptInput`, `PendingInputCount`,
`PendingOutputCount`. Events: `OnByteOutput`, `OnBytesOutput`. Verbs:
`TryWriteByte`, `TryWriteBytes`.

`ISerialPort : IMachineConsole` — extends with modem control signals
(DTR / RTS / DCD / DSR / CTS / RI) via `GetSignal` / `SetSignal` /
`OnSignalChanged`.

`IConsoleHost` — machine-side marker, parallel to `IGraphicsMachine`.
Exposes `PrimaryConsole` and `IReadOnlyList<IMachineConsole> Consoles`.

### Layer 3 — Transports move bytes across boundaries

`IConsoleTransport.Attach(IMachineConsole)` subscribes to the port's
output event and writes the bytes somewhere (TCP socket, modem AT
state machine, log file). Reverse direction: the transport reads from
its source and calls `TryWriteByte` to feed the machine.

Phase 1 transports:
- `NullTransport` — discards machine output, never delivers input
- `StdInOutTransport` — wires the host process stdin/stdout
- `TcpListenTransport(port)` — bind, accept one telnet client
- `TcpConnectTransport(host, port)` — dial out, reconnect on disconnect

Phase 2+:
- `HayesModemTransport(inner: IConsoleTransport)` — AT command emulator
  on top of an inner transport (typically TCP). Implements DT / DP /
  H / ATA / +SERVER / +TELNET per the Tiki-100 modem reference

### Layer 4 — Renderers paint bytes to a framebuffer

`IConsoleRenderer.Attach(IMachineConsole)` subscribes to `OnByteOutput`,
interprets the byte stream (ANSI escape sequences, plain ASCII,
control codes), updates an internal text grid, paints into its
`Surface` (an `IDisplayChip`). The host pipeline then renders that
display chip exactly as it renders an emulated video chip.

Phase 1 renderers:
- `Vt100Renderer` (in `Chips.Terminal`) — DEC VT100/VT102 ANSI
- `RawTextRenderer` (in `Chips.Terminal`) — fixed-grid plain text for
  teletype-style guests

### Layer 5 — Host glue

The Cli host's bootstrap detects machines that implement `IConsoleHost`
but NOT `IGraphicsMachine` and auto-attaches:
- A renderer to `PrimaryConsole` (default: `Vt100Renderer`)
- That renderer's `Surface` becomes the host window's display chip
- Host keystrokes route into `PrimaryConsole.TryWriteByte`

For machines that implement BOTH `IGraphicsMachine` and `IConsoleHost`,
the user picks via `console.show <name>` whether the host window shows
the framebuffer or a console-renderer pane (multi-pane support is
Phase 2).

## Package layout

| Package | New? | Holds |
|---|---|---|
| `RetroCore.Abstractions` | existing | `Machines/Console/` — interfaces + enums + delegates only. Zero new transitive deps. |
| `RetroCore.Machines.Base` | existing | Concrete `MachineConsole : IMachineConsole` (thread-safe ring buffer) + adapters between the legacy callback-style `IConsoleMachine` and the new port surface |
| `RetroCore.Chips.Terminal` | existing | `Vt100Renderer : IConsoleRenderer`, `RawTextRenderer : IConsoleRenderer`, fonts, decoder (existing) |
| `RetroCore.Transports.Tcp` | **NEW** | `NullTransport`, `StdInOutTransport`, `TcpListenTransport`, `TcpConnectTransport`, telnet IAC filter |
| `RetroCore.Transports.Modem` | **NEW** | `HayesModemTransport` wrapping an inner `IConsoleTransport` — full AT command parser ported from the Tiki-100 reference |

## Cross-references

- `nd100x` reference (WSL `~/repos/nd100x/`): `src/devices/terminal/`,
  `src/devices/hdlc/modem.{h,c}`, `src/devices/devices_types.h`
- `tiki100` reference (WSL `~/repos/tiki100/`): `src/devices/serial/`
- Existing legacy callback model:
  `src/Core/RetroCore.Machines.Base/src/IConsoleMachine.cs`
- Existing VT100 chip source:
  `src/Chips/RetroCore.Chips.Terminal/src/Decoder/Termcap.cs`,
  `src/FontBitmaps/FontVT100.cs`

## Migration

- Wave 1 (current): scaffold all interfaces + new package skeletons.
  No machine wired up yet. Legacy `IConsoleMachine` in Machines.Base
  untouched.
- Wave 2: concrete `MachineConsole` + `Vt100Renderer`, bridge one
  machine (CPM80) to expose `IMachineConsole`, wire retrocore-cli to
  auto-render console hosts via VT100.
- Wave 3: transports — `TcpListenTransport` + `TcpConnectTransport`
  with Cli `console.attach tcp:listen:2323` style commands.
- Wave 4: `HayesModemTransport` + the Tiki-100 wifi-modem use case.
- Wave 5: migrate `IConsoleMachine` callbacks to the new port surface
  + retire the old interface.
