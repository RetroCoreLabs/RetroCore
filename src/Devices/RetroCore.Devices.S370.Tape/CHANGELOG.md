# Changelog

## 0.1.0 (unreleased)

- `AwsTapeImage.Open` waits for a tape image held by another program on Linux and macOS too. It
  knew only the Windows error numbers (32 and 33); Linux reports a held file with error 11, so the
  open failed at once there. Outside Windows a file counts as held only when the other program
  shares nothing.

- `AwsTapeImage.Open` tries again every 20 ms for up to 2 seconds when Windows says another
  program holds the file (sharing or lock violation, often the virus scanner), then passes the
  error on unchanged.

- Sleeps on the scheduler (`IWakeableDevice`) until its next event; the machine time of every event
  is unchanged.

- No command throws "not modeled yet" any more: blank tape, Diagnostic Mode Set with the command
  after it, Set Diagnose, Request TIE, unlisted codes, the two-channel switch and zlib HET blocks
  with flags byte 2 X'80' all answer (README, "Chosen answers").

- First version: IBM 3420 Models 3-8 on a 3803 Model 2, AWS and HET (zlib) tape images,
  read, read backward, write, the motion commands, sense, mode set, timing from GA32-0021-1.
- Data Security Erase, Loop Write-To-Read, Diagnostic Mode Set, Request Track-In-Error after an
  800 BPI read, device end when a unit becomes ready, bzip2 HET blocks (RetroIO
  Bzip2Decoder), from GA32-0021-1 pages 24-27 and 37-43.
- Seven-track units (3420 Models 3, 5, 7 with the feature): Mode Set 1, translator, data
  converter, parity and Data Converter Check, from GA32-0021-1 pages 11-47 and A22-6866-4
  pages 12-20.
- `S370TapeControl`: one 3803 shared by up to eight units; control unit busy during ERG, WTM,
  BSB, BSF, FSB and FSF and Control Unit End (GA32-0021-1 pages 24 and 37). Forward space and
  backspace over a tape mark now end with Control Unit End as page 37 bit 2 item 2 gives.
- IBM 2401 Models 1-6 on a 2803 Model 1 or 2 (A22-6866-4): commands (Figure 14 page 12),
  speeds and densities (Figure 12 page 9), timing (Figure 39 page 50), six sense bytes (pages
  22-26), rewind and rewind-unload disconnect, tape indicate on backward motion (Figure 15).
- Two channel interfaces: the 3803 two-channel switch (MLM volume 4 sections 58-011 and 58-012;
  Sense Reserve / Sense Release, GA32-0021-1 pages 23-24) and the 2804 simultaneous control
  (A22-6866-4 page 28), through `S370TapeDrive.InterfaceB` (`S370TapeInterfaceB`).
- The second interface is now a channel path: `S370TapeDrive` implements the channel package's
  `IS370MultiPathDevice`, and the machine attaches path 1 with
  `S370ChannelSubsystem.Attach(address, drive, 1)` (on another channel or another machine's
  subsystem). `InterfaceB` and `S370TapeInterfaceB` are removed: they only existed because the
  channel package could not put one device on two channels. `PathCount` gives 2 with the switch or
  on a 2804.
- Status stacked for one interface now lasts until that machine's CPU takes it (the channel
  leaves it in the unit, GA22-7000-4 page 226), so the switch stays with that interface meanwhile
  (MLM 58-011) and a Control Unit End not yet taken makes the control busy (page 37 Busy item 3).
- 3803: device end when the unit becomes not busy after a selection got busy while it moved tape,
  on each interface that got it (GA32-0021-1 page 38 Device End item 6, page 40 footnote **),
  including the busy the channel answers itself (`IS370SelectionRefusedDevice`).
