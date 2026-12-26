# RetroCore.Devices.S370.UnitRecord

IBM card readers, card punches and line printers for the S/370 channel
(`RetroCore.Buses.S370Channel`). The aim: MVS 3.8J JES2 reads jobs from a reader and prints
and punches its output.

| Class | Device | Manual |
|---|---|---|
| `S370CardReader2540` | 2540 reader, 1000 cards a minute | GA24-3312-9 (2821 Control Unit) |
| `S370CardPunch2540` | 2540 punch, 300 cards a minute | GA24-3312-9 |
| `S370CardReader3505` | 3505 reader, B1 800 / B2 1200 cards a minute | GA21-9124-5 |
| `S370CardPunch3525` | 3525 punch, P1 100 / P2 200 / P3 300 cards a minute | GA21-9124-5 |
| `S370Printer1403` | 1403 models 2, 3, N1, 7 | GA24-3312-9, GA24-3073-8 |
| `S370Printer3211` | 3211 with FCB and UCSB | GA24-3543-0 |
| `S370CardReaderSocket` | host TCP port that feeds decks to a reader | (host feature, not IBM) |

## Host side

- Readers: `LoadTextFile` (one line per card, up to 80 characters, translated with
  `CodePage`, 037 by default), `LoadBinaryFile` (80-byte EBCDIC cards), `LoadCardImageFile`
  (160-byte card images for data mode 2 on the 3505), `LoadDeck`,
  `QueueHostDeck` (from any thread), then the keys `PressEndOfFile`, `PressStart`, `PressStop`.
- Punches: `LoadBlankCards`, `PressStart`, `AttachOutput(path, Text or Binary)`.
- Printers: `Output.Attach(path)` writes a text file. A space moves to a new line, an
  overprint starts with CR, and a new form starts with FF.

### Card reader TCP port

The reader listens on a TCP port and takes one deck per connection. Connect, send the whole
deck, then close the connection. The cards go into the hopper, and the end-of-file and start
keys are pressed. The program then reads them.

The settings are:

- the port number;
- the format: `text` (one line per card, translated to EBCDIC with the reader's code page) or
  `binary` (80-byte cards);
- end of file, on (the default) or off;
- the address to listen on: 127.0.0.1 (the default) or all addresses.

A deck is refused and nothing is loaded when it has a line over 80 characters, a character the
code page lacks, or a binary length that is not a whole number of cards. If the port is in use,
`Start` throws with a plain message and nothing listens. The same text is in
`S370CardReaderSocket.HelpText`.

## Scheduling

Device end comes later than channel end. Each device must be clocked
(`ISchedulableDevice.Clock`) on the machine thread, or device end never arrives. The devices
read machine time in nanoseconds through the clock delegate given to their constructor.

## Values that are not from a manual (marked ASSUMPTION in the code)

- 2540 reader run-in: 3 x 60 ms. The 2540 punch run-in: 2 x 200 ms. The feed clutch points
  are taken as one per card cycle.
- 3505 feed: device end one card cycle after the feed starts. A feed after the last card gives
  unit exception, the same as a read.
- 3505/3525 sense bytes are cleared by any new command other than sense or no-op.
- 3525: device end one card cycle after channel end.
- 3211: device end at the end of carriage motion.
- 1403 settling and spacing figures are from GA24-3312-9, and every derived sum is commented.
- A control code in text output becomes a space.
- The socket limit is 16 MB per deck.
- The 1403 starts with a 66-line form tape: channel 1 at line 1, channel 2 at 7, channel 12
  at 60 (GA24-3543-0 Figure 4, used as a default).

## Card code (S370CardCode)

All 256 EBCDIC codes and their card punches, from the IBM System/370 Reference Summary GX20-1850-3
panels 9-12 (read from the page images). A valid punch pattern has at most one punch in rows 1-7
(GA24-3312-9 page 9), which gives exactly 256 patterns. Card image layout: GA21-9124-5 page 8.
The readers translate between card images and EBCDIC in both data modes; the punches send a
card image to a text output file through the same table. 2540 diagnostic write X'25' (page 26):
the punch, paired with its reader by `PairWith`, stores the 160 six-bit bytes in the reader
buffer; the next read returns them through the read translator; reader busy is command reject.

## Diagnostic and card image commands

- 2540 reader and punch, diagnostic check read X'C6' (GA24-3312-9 page 26): one check byte per
  buffer column (80), all zero, as a machine with no parity, translate or address error gives;
  channel end and device end together. INTERPRETATION: 80 bytes (the manual says the bits show
  the position of an error) and no card motion.
- 2540 punch, read and no feed X'C2' / X'E2' (page 16, valid to the punch without the
  punch-feed-read feature; the diagnostic read of page 26 is the same command): the punch buffer
  (the last card written) goes to the channel, no card moves, channel end and device end
  together. A second one with no write between gives unit check with unusual command sequence.
- 3211 check read X'06' (GA24-3543-0 page 16): one byte per print position; bit 5 (print line
  complete) where a print compare was completed or the position was blank or null; bits 6-7
  never set. Zero before the first write (CHOSEN, no power-on contents given).
- 3211 diagnostic write X'05' (page 16): loads the print buffer, no printing, no carriage motion;
  channel end and device end together (INTERPRETATION of page 12, "no printing or carriage
  motion").
- 3211 diagnostic gate X'0E' (pages 12, 16): immediate. A check read right after it sends the
  forms control address register, one byte (INTERPRETATION: the line number, address one = line
  1). CHOSEN: the gate affects only the next command other than sense and no-op.
- 3505 data mode 2 (GA21-9124-5 page 8): 160 bytes, two a column, from cards loaded with
  `LoadCardImageFile` (160-byte card images; bits 0 and 1 of every byte must be zero).
- 3525 data mode 2 (pages 8, 72): up to 160 bytes, bits 0 and 1 ignored, a short count filled
  with X'00'. The punched card is kept as a 160-byte card image; binary output writes the 160
  bytes.

## 2821 two-channel switch (GA24-3312-9 pages 65-69, A24-3312-7 page 70)

`var sw = new S3702821Switch(clock); sw.Attach(printer, 0); sw.Attach(reader, 1); sw.Attach(punch, 2);`
puts the units on the switch at their fixed unit addresses (page 66: printer 1 000, reader 001,
punch 010, printer 2 011, printer 3 100). Each unit is then a device with two channel paths
(`IS370MultiPathDevice` of the channel package, `PathCount` = 2). The machine attaches each
device at its address on channel A (path 0) and on channel B (path 1):
`channelsA.Attach(0x00E, printer, 0)` (or `channelsA.Attach(0x00E, printer)`) and
`channelsB.Attach(0x10E, printer, 1)` - another channel, or a second machine's channel subsystem.

- Connections (pages 67-69): implicit, from a command until its channel end (INTERPRETATION: the
  channel package takes an operation's channel end into its subchannel as soon as it is given,
  GA22-7000-4 page 226); contingent, after unit check until a
  command other than Test I/O or No-op to that device, and during chaining from device end to the
  next channel end; reserved, by a special sense command.
- Special sense commands (page 67), bit 3 on: X'14' X'34' X'54' X'74' X'94' X'B4' X'D4' X'F4'
  reserve, release or leave the 2821 and the addressed device, and do a normal sense. Not the
  first command of a chain: command reject. INTERPRETATION: a release acts only from the channel
  that holds the reserve.
- Status to the other channel (Figure 22): control-unit busy X'50' while the 2821 is held by the
  first channel, then control unit end alone at the printer 1 address; busy alone X'10' for a
  device reserved to, or still busy with, the first channel, then an unsolicited device end when
  the first channel has taken that device's device end (page 69). Combination 2 (X'70', a control
  unit end not yet taken, page 68): the channel package leaves the control unit end in the 2821
  until channel B's CPU takes the interruption (GA22-7000-4 page 226), and the 2821 answers the
  next selection from B itself, at any unit address including printer 1 (the device tells the
  channel it selects with that status held, `SelectsWithPendingStatusOn`).
- A not-ready-to-ready device end goes to both channels; when either machine's CPU takes it, it is
  cleared for the other (page 69).
- General reset (Figure 23): the resetting channel's reserves, connections and status go, the
  other channel's stay and its running operation is not reset. A general reset while any device
  runs an operation gives control-unit busy to both channels for 250 ms (CHOSEN from "about 250
  milliseconds"), then control unit end. Selective reset is not given by the channel package.
- Busy rules once the switch exists (pages 8, 21, 37): each unit works on its own (page 8); busy
  is the channel's own busy from channel end to device end for the channel that started the
  operation (page 21); the other channel gets combination 4 instead.
- Partitioning switches (page 65 Figure 21, page 66): `SetPartitioningSwitch(channel, active)`.
  Active connects the 2821 to that channel at once. Inactive partitions it off only after "Any
  operation in progress between the affected channel and any 2821-controlled I/O unit is
  completed" and "The processing unit has entered either the wait or stopped state"; the switch
  checks both on each device tick, reading the processing unit's state through the delegate the
  machine gives with `ConnectProcessingUnit(channel, stopped)` (inactive without it throws: the
  rule cannot be decided). Partitioned, the 2821 "cannot communicate" with that channel: the units
  are not operational there (condition code 3, GA22-7000-4 page 193), nothing is presented to it
  (owed status waits until it is active again), and a reservation to it ends (page 68 item 3,
  page 69 item 1a). INTERPRETATION: a partitioned channel holds no connection of the 2821.
- 2167 remote configuration console (page 66): `new S3702821Switch(clock,
  remoteConfigurationConsole: true)`; `SetRemotePartitioning(channel, active)` then controls
  partitioning and the toggles do not, unless `CustomerEngineerDiagnosticMode` is set ("except when
  the 2821 is modified for diagnostic purposes by a customer engineer"). The 2167's own panel is
  not in GA24-3312-9 and is not modelled.
- A control unit end owed when no printer 1 is attached goes to the lowest unit address attached
  (CHOSEN; Figure 22 gives only the printer 1 address). During a 1400 compatibility read the 2821
  stays connected until the device end after the card feed is accepted (page 69).
- Not built: "Power drops on the channel to which the 2821 is reserved" (page 68 item 2) - no
  power model on the channel.

What the machine (`RetroCore.Machines.S370`, not this package) needs: make the switch, attach
the units to it, attach each unit a second time with `S370ChannelSubsystem.Attach(address,
device, 1)` on the second channel or machine, and, to use partitioning, give each channel's
processing-unit wait/stopped state with `ConnectProcessingUnit` and put the toggles on the
operator panel. Clock each unit once (not once per path).

## Chosen answers

No command throws `NotSupportedException`. 1400 compatibility read (11C1 0010): built from
GA24-3312-9 page 17 (6 ms, automatic feed into R1, feed command accepted in the 6 ms, unit
exception with the last card). Where the manuals do not say:

Reference behaviour, no IBM source found:
- 1403 diagnostic read X'02' (GA24-3312-9 page 42: six-bit print code without the UCS feature; the
  EBCDIC to print code table is not in GA24-3312-9, A24-3312-7, GA24-3073-8, SY24-3395-3 or
  Y24-3503-0, whose UDC-6 shows only a "PRINT TRANSLATE" box, logic pages 33.33.26-27, not
  published): the buffer bytes as written. The endings are IBM's: the 1403 function test F830-5
  (2821 maintenance diagnostic programs, bitsavers `7_2821_MDP.pdf`) expects channel end and device
  end together after the diagnostic read and channel end, then device end, after the diagnostic
  write; the 2821 logic volumes (`1_2821_ALD.pdf` to `3_2821_ALD.pdf`, `5_2821_CCD.pdf`) are scans
  without text and were not read for the code table;
- 1403 skip to a channel with no hole in the tape (runaway carriage; GA24-3312-9 pages 35-37 and
  42-43 and GA24-3073-8 searched): the printer goes not ready, unit check with the device end,
  sense intervention required;
- 3211 skip to channel 0 X'83' with nothing suppressed: channel end and device end; a carriage
  control, write or diagnostic write after a diagnostic gate: the ordinary command (GA24-3543-0
  pages 13, 16, 23-24).

CHOSEN:
- 1403 diagnostic write (---- -101): device end after one scan, a 48th of the print time (derived
  from "48 scan-times" in the UCS pages of GA24-3312-9);
- an invalid card code in data mode 1 (2540, 3505): data check as the manuals give, and X'00' for
  the column; a 3525 card with such a column goes to a text output file with a question mark there;
- 2540 punch: read before any card was written gives blank columns; the compatibility read reads
  the punch buffer; a short diagnostic write leaves the rest without punches; a diagnostic write
  with no paired reader is taken;
- system reset of a 2540, 1403 or 3211 in mechanical motion (GA24-3312-9 page 9 "the results are
  unpredictable"; GA24-3543-0 page 17): the motion ends with its device end, the rule of pages
  10-11 for a malfunction reset.

Not built: on the 3505 the diagnostic read, OMR and RCE (command reject, as an uninstalled
feature); on the 3525 the read and print features (command reject); 1403 UCS commands (command
reject). MVS 3.8J issues none of the cases above in a normal run; a carriage tape that lacks a
channel a program skips to can give the runaway carriage, and a load key during a card cycle
gives the system reset.

- Never raised, because a host deck or host file cannot cause them: card checks (validity,
  hole count, motion), bus-out parity and print checks.
