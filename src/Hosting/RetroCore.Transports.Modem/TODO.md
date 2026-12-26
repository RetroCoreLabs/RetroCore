# RetroCore.Transports.Modem — TODO

Full path: `E:\Dev\Repos\Ronny\RetroCore\src\Hosting\RetroCore.Transports.Modem\TODO.md`

## Phase 1 — DONE (Wave 1 scaffolding)

- [x] Package scaffold, csproj, project references.
- [x] `ModemState` enum.
- [x] `AtCommand` record struct.
- [x] `HayesAtParser.ParseLine` signature.
- [x] `HayesModemTransport` skeleton with locked ctor + IConsoleTransport surface.

## Phase 2 — Hayes AT command implementation — DONE (Wave 4)

Implementation complete. Parser handles every Hayes command shape from
the Tiki-100 reference (`modem_process_cmd()` in
`~/repos/tiki100/src/devices/serial/serial_net.c`). Transport wires the
machine port + inner carrier via a synthesised `CarrierBridge`
`IMachineConsole`, runs an RX drain Timer at 20 ms ticks so chip FIFO
back-pressure is honoured, and dispatches Z/E/H/O/D/I + +IP?/+STATUS?/
+PORT/+TELNET. `+++` escape transitions DataMode → CommandMode after
pre-guard (1 s inactivity); post-guard simplified — transitions on the
third '+' immediately.

Tests: 26 green (19 parser, 7 transport — incl. real TCP CONNECT
round-trip + NO CARRIER on closed port).

### Deferred (not blocking Wave 4)

- `AT+SERVER=on|off` + `ATA` RING flow — server-mode accept needs an
  accept-one-at-a-time semantic that `IConsoleTransport` does not yet
  model. Currently both return `ERROR` / `NO CARRIER`.
- Phonebook entries (`AT&Z0=<host:port>`, `ATDS0`).
- DTR / DCD propagation via `ISerialPort`.

## Phase 3 — Next week starting point

See `HANDOFF.md` in this folder for the full picture.

### Pick this up first (small, unblocks user-facing testing)

- [ ] Add a `hayes:<inner-spec>` grammar to
      `src/Apps/RetroCore.Cli/ConsoleTransportRegistry.cs`
      (`BuildTransport`). Recognise `hayes:tcp:connect:host:port`,
      build a `TcpConnectTransport` first, wrap it in a
      `HayesModemTransport`, return that. That's what makes Wave 4
      reachable from the `console.attach` CLI command.
- [ ] After that lands, smoke-test on any decorated machine with a
      serial UART:
      `console.attach <port> hayes:tcp:connect:bbs.example:23`
      then type `ATDT…` at the guest's terminal.

### Phase 3a — Server-mode RING flow (medium, design needed)

`AT+SERVER=on|off` + `ATA`. Currently returns `ERROR`/`NO CARRIER`.

Needs an accept-one-at-a-time semantic on `IConsoleTransport` (or a
new `IPendingAcceptTransport`). Outline in `HANDOFF.md` §"What's
deferred — 1. AT+SERVER".

### Phase 3b — Optional polish

- [ ] Phonebook config — `AT&Z0=<host:port>` style stored entries,
      dialled with `ATDS0`. (The machine's phone book, a dialled number to
      host:port, is already here: `ModemPhoneBook`, the second constructor
      argument; ConsoleTransportRegistry gives the machine's book to a
      `modem` console.)
- [ ] V.21 / V.22 fake handshake delay so the guest sees realistic
      connect timing.
- [ ] DTR / RTS / DCD propagation to / from the machine port via
      `ISerialPort` when it implements it.
- [ ] Real `AT+IP?` query via `NetworkInterface.GetAllNetworkInterfaces()`
      instead of the hard-coded `127.0.0.1`.
- [ ] Enforce the `+++` post-guard (1 s of inactivity after the third
      `+`) per strict Hayes spec.
- [ ] `ATSn=…` S-register grammar (auto-answer ring count, escape
      character, etc.).

## References

- TIKI-100 modem (`SERMODE_MODEM`, `modem_process_cmd()`):
  `~/repos/tiki100/src/devices/serial/serial_net.c`.
- TIKI-100 driver header: `~/repos/tiki100/src/devices/serial/serial_net.h`.
- ND-100 HDLC modem (queue + worker thread + reconnect backoff):
  `~/repos/nd100x/src/devices/hdlc/modem.c` / `modem.h`.
- Architecture: `E:\Dev\Repos\Ronny\RetroCore\src\Core\RetroCore.Abstractions\src\docs\console-architecture.md`.
- Interfaces:
  `E:\Dev\Repos\Ronny\RetroCore\src\Core\RetroCore.Abstractions\src\Machines\Console\IConsoleTransport.cs`,
  `IMachineConsole.cs`.
