# Console / Serial / Modem Architecture

Path in the repository: `src\Core\RetroCore.Abstractions\src\docs\console-architecture.md`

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
