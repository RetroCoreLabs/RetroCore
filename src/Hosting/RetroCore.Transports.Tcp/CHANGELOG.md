# Changelog

All notable changes to this package are documented in this file.

## [Unreleased]

### Added

- **The machine's DTR and RTS reach the wire.** A port that is an `ISerialPort` has its DTR and RTS
  outputs mirrored onto the real serial port's pins, and kept there as the machine changes them. A
  terminal releases DTR to tell the host it cannot take any more, and that only stops the host if
  the pin actually reaches the cable.

### Fixed

- **TCP lines no longer lose bytes when the machine's input is full.** Both the connecting line
  (`tcp:client`) and the listening line (`tcp:server`) threw away a byte the machine refused, with
  nothing reporting it. They now wait and hand it over when the machine has room, as the serial port
  line already did; the bytes wait in the socket meanwhile and TCP slows the sender down.

- **A serial line with parity no longer shows characters the host never sent.** Text from a real
  ND host on COM11 at 115200 7E1 reached the emulated TDV-2215 with a "?" inserted every few
  hundred bytes, moving to different places on each redraw, while RetroTerm on the same cable was
  clean. `SerialPort.ParityReplace` defaults to 63, which is "?", and setting any parity other
  than None turns on that Windows error character, so every byte the driver believed failed its
  parity check was handed over as a question mark. `SerialPortTransport` now calls
  `StopParityErrorsBecomingQuestionMarks` before opening the port, so a suspect byte arrives as it
  was received. The errors are not swallowed: `LineErrors` and `LastLineError` count and name what
  the driver reported, because a line producing them is still misconfigured or noisy. RetroTerm
  found and fixed the same defect on 30 August 2026. Regression:
  `ParityReplace_IsOff_SoADriverParityErrorNeverBecomesAQuestionMark`.

### Added (Wave 1 — console scaffolding)

- Package scaffold + project layout mirroring `Chips.Terminal`.
- `NullTransport` — concrete, drains output, no input. Real implementation.
- `StdInOutTransport` — concrete, wires host `Console.In` / `Console.Out`
  with a background reader thread. Real implementation. Constructor
  overload accepts injected `TextReader` / `TextWriter` for unit tests.
- `TcpListenTransport` — class skeleton with locked public surface.
  Bodies throw `NotImplementedException`. Wave 3 work.
- `TcpConnectTransport` — class skeleton with locked public surface.
  Bodies throw `NotImplementedException`. Wave 3 work.
- `TelnetIacFilter` — static filter stub; `Filter(ReadOnlySpan<byte>,
  Span<byte>) → int` signature locked. Wave 3 implementation.
- Unit-test project with `NullTransportTests` (3 contract tests passing)
  and `StdInOutTransportTests` (placeholder `[Ignore]` tests documenting
  the Wave 2 approach for stdin redirection).
