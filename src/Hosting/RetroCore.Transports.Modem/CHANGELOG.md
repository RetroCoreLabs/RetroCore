# Changelog

All notable changes to this package are documented in this file.

## [Unreleased]

### Added (Wave 4 — Hayes AT command implementation)

- `HayesAtParser.ParseLine` — full implementation. Tolerates optional
  `AT` prefix, strips trailing `CR`/`LF`/space, upper-cases the command
  letter, preserves parameter case (for dial strings + extension
  values), parses extension grammar `+NAME[=parameter]`.
- `HayesModemTransport` — full implementation:
  - CommandMode: line buffer with echo, `CR`/`LF`/`BS`/`DEL` handling.
  - DataMode: bytes forward via synthesised `CarrierBridge`
    `IMachineConsole` the inner transport attaches to.
  - `+++` escape with 1 s pre-guard (post-guard simplified — transition
    on the third `+`).
  - Dispatch: `Z`, `E0`/`E1`, `H`/`H0`, `O`, `D[T|P]<host>[:<port>]`,
    `I0..I4`, `+IP?`, `+STATUS?`, `+PORT=<n>`, `+TELNET=0|1`.
  - `OnInnerStateChanged` drives `ConnectingMode → DataMode` (CONNECT)
    and `DataMode → CommandMode` (NO CARRIER).
  - 20 ms / 16 bytes per tick RX-drain `Timer` respects chip FIFO
    back-pressure.
- `FakeMachineConsole` test helper (thread-safe in-memory port).
- `HayesAtParserTests` — 19 table-driven tests.
- `HayesModemTransportTests` — 7 end-to-end tests including a real
  local `TcpListener` peer for the ATDT CONNECT path with byte
  round-trip in both directions, and the closed-port `NO CARRIER` case.

### Deferred

- `AT+SERVER=on|off` + `ATA` RING flow — returns `ERROR` / `NO CARRIER`
  in this release. Server-mode accept needs an accept-one-at-a-time
  semantic that `IConsoleTransport` doesn't yet model.
- Phonebook (`AT&Z0=…`, `ATDS0`).
- DTR / DCD propagation via `ISerialPort`.

### Added (Wave 1 — console scaffolding)

- Package scaffold + project layout mirroring the sibling
  `RetroCore.Transports.Tcp` package.
- `ModemState` enum — `CommandMode`, `DataMode`, `RingingMode`,
  `ConnectingMode`. Documents the Hayes Smartmodem state-machine.
- `AtCommand` record struct — parsed command shape (command char,
  parameter, extension name).
- `HayesAtParser` class with `ParseLine(ReadOnlySpan<byte>) → AtCommand`
  signature locked. Body throws `NotImplementedException`. Wave 2 work.
- `HayesModemTransport` class implementing `IConsoleTransport`. Ctor
  takes inner `IConsoleTransport` (the carrier). All bodies throw
  `NotImplementedException`. Wave 2 work.
- Unit-test project with placeholder `[Ignore]` tests sketching the
  asserts Wave 2 will land.
