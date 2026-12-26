# Changelog — RetroCore.Adapters.Console.Zilog

## Unreleased

- `Z80Sio2ChannelConsole.DiscardInputWithoutCarrier`: host bytes that arrive while DCD is not
  asserted are thrown away and counted (`DiscardedWithoutCarrier`), as a modem passes nothing
  before carrier. Off by default.
- `Z80Sio2ChannelConsole.HoldInputAfterXoff` and `HoldInputWhileRtsReleased`: like
  `HoldInputWhileDtrReleased`, the port keeps bytes in its ring after the machine transmits XOFF
  (until XON) or while it holds RTS off (once it has had RTS on). Off by default.
- **A serial printer on a channel.** `Z8530ChannelConsole.AttachPrinter` puts the port's own
  `PortPrinter` on the line: what the channel sends goes to the printer with the data bits WR5
  selects (7, 6 or 8; five-or-fewer fails loudly), the terminal tab gets nothing, nothing from the
  host reaches the chip, and CTS and DCD read active until the printer is taken off.
  `Z8530PrinterPorts` reads `--NAME=terminal` / `--NAME=printer` for a machine's ports and lists the
  printers on them; the Sun-2, Sun-3, Sun-4c and Sun-4m use it for ttyb. Regression:
  `Z8530SerialPrinterTests`.

- **`LineLoopback`: the outside line disconnected while a machine tests its own line interface.**
  A terminal can loop its transmitter back into its own receiver for a self test, and while it does
  that it is not connected to the line in either direction. Set the property and the port holds the
  host's bytes in its ring instead of giving them to the chip, and keeps what the chip transmits
  off the line; clear it and the held bytes are delivered. Without it a host that is already
  talking has a character of its own in the receiver when the firmware reads back what it just
  sent, and the self test fails: the TDV-2215 stopped with "ERROR NO.:13" whenever its serial port
  was connected at switch-on. Regression:
  `LineLoopback_holds_host_bytes_out_of_the_chip_and_releases_them_afterwards` and
  `LineLoopback_keeps_transmitted_bytes_off_the_line`.

- **A ring the machine sizes, and an optional DTR hold.** The constructor takes `bufferSize`, so a
  machine can say how much of a burst its host line holds, and `HoldInputWhileDtrReleased` makes
  the port keep bytes back while the chip's DTR output is released. That is for a firmware that
  uses DTR as its "ready to receive" signal, the TDV-2215 among them. Off by default, and it only
  starts once the chip has asserted DTR at least once, so a machine that never uses the signal is
  never starved. Regression:
  `HoldInputWhileDtrReleased_KeepsBytesBackUntilTheMachineIsReadyAgain`.
- **The chip is no longer handed a whole burst.** `DeliverQueuedInput` used to push everything
  queued into the SIO, which holds it in a deep internal queue and releases one byte per character
  time. A host sending faster than the emulated line carries put thousands of bytes inside the
  chip, where its queue drops them silently once full: text was lost with no counter anywhere
  reporting it, and a real ND at 115200 into a TDV-2215 whose line runs at 19200 scattered the
  bottom of every screen. The port now keeps only a few bytes in the chip and leaves the backlog
  in its own ring, where `CanAcceptInput` reports it and `TryWriteByte` tells a transport writing
  too fast. A real SIO receive FIFO is three bytes deep, so this is also the more faithful of the
  two. Regression: `DeliverQueuedInput_LeavesTheBacklogInThePort_RatherThanBuryingItInTheChip`.
- **`Z80Sio2ChannelConsole` is an `ISerialPort`.** `SetSignal(Dcd | Cts, asserted)` may be called
  from any thread; the request is parked and applied to the chip's inputs by
  `DeliverQueuedInput` on the machine thread (CTS before DCD), so the chip sees a real
  transition and raises its external/status interrupt. An input nobody has requested is left
  exactly as the chip reset it. `GetSignal` reads DTR/RTS (the chip's outputs, followed through
  its `OnDTR`/`OnRTS` events) and the applied DCD/CTS; `OnSignalChanged` announces both on the
  machine thread. DSR and RI do not exist on the SIO and are ignored. The TDV-2215 needs this to
  go online. The SCC adapter does not implement it yet.
- **Both adapters queue instead of writing the chip.** `TryWriteByte` used to enter the SIO or
  SCC from whatever thread called it, and transports call it from their own reader threads. On
  the TDV-2215's live ND line at 115200 baud that mangled bytes (a 0x3F where the host sent a
  letter) and lost text. Each adapter now parks the bytes in a `MachineConsole` ring and
  implements `IQueuedInputConsole.DeliverQueuedInput`, which the machine thread calls through
  `MachineBase.DrainConsoleInput`. A byte the SCC's 16-byte FIFO refuses is held back and
  retried on the next delivery, so order and content survive; `TryWriteByte` returns false only
  when the ring itself is full. The package now references `Machines.Base` for the ring.
- **Initial release.** Extracted `Z8530ChannelConsole` from
  `Machines.Sun4m` (canonical XML) and `Machines.Sun3` (verbatim copy)
  into this shared adapter package. Sun-3 and Sun-4m now both consume
  it via `ProjectReference`; the per-machine copies are deleted. Future
  SCC-based machine ports (Mac SE/30, NeXT, Atari TT) take a single
  package reference instead of forking the file again.
