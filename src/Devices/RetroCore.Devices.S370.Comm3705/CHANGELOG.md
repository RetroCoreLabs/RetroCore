# Changelog

## Unreleased

- The registers of the 3705's channel adapter and scanner are shown with their names and bits by the Chip Inspector and the chip commands. A look moves no register on (2026-12-31).

- NCP high-level emulation (`NcpHle\NcpHleController`, `NcpHleNetwork`, `NcpHleSettings`): a
  high-level emulation of IBM's NCP, allowed as an exception to the rule that
  the real mechanism runs, for NCP only. With it no 3705 program runs: the controller takes the host's
  channel programs and answers as an already loaded local NCP and the remote NCP behind it (ACTPU, SDT,
  SETCV, ACTLINK, ACTCONNIN, CONTACT, CONTACTED, REQCONT, ANA, DACTPU, INOP; negative responses with
  sense X'8008', X'8004', X'0801', X'1003'). A switched 3274 (the CommLines 3274 SNA code) dials in
  when a TN3270 client connects. Some choices come from running TK5 and not from a manual. Tests: `NcpHleTests` (21).

- The controller is an `IRunBehindDevice`: with the machine's coprocessor-run-behind setting it may run
  up to 32 us behind (`Ibm3705Controller.RunBehindLimitNanoseconds`; GA22-6974-4 page 28, a control unit
  may take up to 32 us in a signal sequence, on an interlocked interface, page 8), never while the adapter
  has work it counts in scheduler clocks. Its processor still runs every cycle in machine time. The channel's
  reads of `PendingStatus`, `Busy` and `Operational` now bring it up to date first, like every other call
  from the channel. Tests `Ibm3705RunBehindTests` on the real scheduler: 1,000 instructions per machine
  millisecond at 0, 32 us and a larger setting (seen red without the catch-up in `PendingStatus`: fewer),
  the next call 33 ticks on at 32 us (seen red with the limit 0 and with `CanRunBehindNow` false).

- Test `A_busy_processor_runs_one_instruction_per_cycle_of_machine_time`: a branch to itself runs 1,000
  instructions in a millisecond of machine time on a model E to H, whether clocked every 250 ns, 1 us or
  once. Seen red (2,000) with the cycle time halved in `Ibm3705Controller.Run`.

- A scanner that leaves work due undone stops the 3705 with a problem message instead of hanging the
  machine. Tests for Output X'44' and the flag bit, the display register from scan to scan, address
  substitution, sending with a business machine clock, and a reset of the machine time after two seconds.
- Type 2 communication scanner with its attachment base, type 1 line interface bases and line sets 1D with
  modem clocks: `Ibm3705Controller` takes the lines.
- First version: the 3705's storage, panel, load from a read-only storage file, and the type 2 channel
  adapter (GC30-3004-6 chapter 10).
