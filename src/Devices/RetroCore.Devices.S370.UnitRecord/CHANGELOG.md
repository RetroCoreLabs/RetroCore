# Changelog

## 0.1.0 (unreleased)

- Sleeps on the scheduler (`IWakeableDevice`) until its next event; the machine time of every event
  is unchanged. A deck from the host rings the reader's host wake (`IWakeableDevice.AttachHostWake`,
  2026-12-05) and the machine thread takes it at its next tick; until 2026-12-05 the reader looked for
  one once a millisecond of machine time, which woke an idle machine a thousand times a second.

- No command throws "not modeled yet" any more. Built: the 2540 1400 compatibility read
  (GA24-3312-9 page 17), 1403 diagnostic read and write (page 42), data check for an invalid card
  code, 3211 X'83' and commands after a diagnostic gate, a system reset in mechanical motion, a
  skip to a channel that is not on the carriage tape. The chosen answers are in the README.

- First version: IBM 2540 card reader and card punch on a 2821, 1403 printer on a 2821, 3211
  printer on a 3811. Decks from host files, punch and printer output to host files, sense bytes
  and timing from IBM GA24-3312-9, GA24-3073-8 and GA24-3543-0.
- 2540 diagnostic check read, reads to the 2540 punch, 3211 check read, diagnostic write and
  diagnostic gate, card image (data mode 2) on the 3505 and 3525, from GA24-3312-9 pages 16 and
  26, GA24-3543-0 pages 12 and 16, GA21-9124-5 pages 8 and 72.
- Card code table (all 256 codes, GX20-1850-3 panels 9-12): card image and EBCDIC in both
  directions on the 2540, 3505 and 3525; 2540 diagnostic write X'25' into the paired reader's
  buffer (GA24-3312-9 page 26).
- 2821 two-channel switch (`S3702821Switch`, `S370UnitRecordInterfaceB`): special sense
  commands, implicit / contingent / reserved connections, Figure 22 status to the other channel,
  shared ready device end and Figure 23 general reset, from GA24-3312-9 pages 65-69 and
  A24-3312-7 page 70. Devices now implement `SelectCommand` / `ExecuteCommand`; `Select` and
  `Execute` on the base class route through the switch.
- The second channel is now a channel path: `S370UnitRecordDevice` implements the channel
  package's `IS370MultiPathDevice`; the machine attaches path 1 with
  `S370ChannelSubsystem.Attach(address, device, 1)`. `InterfaceB` and `S370UnitRecordInterfaceB`
  are removed (they existed only because the channel package could not put one device on two
  channels). `PathCount` gives 2 on a switch.
- Figure 22 combination 2 (X'70', GA24-3312-9 page 68) is reachable: the control unit end stays in
  the 2821 until channel B's CPU takes it (GA22-7000-4 page 226), and the 2821 answers the next
  selection from B itself, at any unit address including printer 1.
- The shared not-ready-to-ready device end is now cleared for the other channel when either
  machine's CPU takes it (page 69), not when the channel would have taken it at once.
- Partitioning switches and the 2167 remote configuration console (page 66):
  `SetPartitioningSwitch`, `SetRemotePartitioning`, `ConnectProcessingUnit`,
  `CustomerEngineerDiagnosticMode`, `IsPartitioned`. A partitioned channel gets "not operational"
  (condition code 3); partitioning ends a reservation to that channel (pages 68-69).
