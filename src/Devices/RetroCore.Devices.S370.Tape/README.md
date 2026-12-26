# RetroCore.Devices.S370.Tape

IBM 3420 magnetic tape units (Models 3 to 8) on a 3803 Model 2 tape control, and IBM 2401
units (Models 1 to 6) on a 2803 or 2804 tape control, as devices on the S/370 channel
(`RetroCore.Buses.S370Channel`). Tapes are image files in the AWS format, or HET
(AWS with zlib- or bzip2-compressed blocks).

## Attaching it to a machine

```csharp
var tape = new S370TapeDrive(S370TapeProfile.Ibm3420Model8(), () => machineTimeNs);
channels.Attach(0x480, tape);
scheduler.Register(tape);                     // motion commands end from Clock()
tape.Load(AwsTapeImage.Open(path, writable: true));
```

The clock must return the same machine time (ns) the scheduler ticks carry. The drive must be
clocked: motion commands give channel end at once and device end later from `Clock()`.
A read-only image is a reel without a write enable ring (file protected).

`AwsTapeImage.Open` waits when Windows says another program holds the file (a sharing or lock
violation, often the virus scanner just after the file was written): it tries again every 20 ms
for up to 2 seconds, then passes the error on unchanged. RetroIO's CKD disk image open does the same.

## Commands built (IBM GA32-0021-1 page numbers)

| Command | Code | Behaviour | Source |
|---|---|---|---|
| Write | 01 | one block, length = what the channel gives; CE DE (+UE past end-of-tape marker) | pp 23, 38 |
| Read Forward | 02 | one block; tape mark = CE DE UE | p 23 |
| Read Backward | 0C | one block, bytes last first; at load point CE DE UC | p 23 |
| Sense | 04 | 24 bytes (bytes 0-6 and 9 filled, see below) | pp 23, 39-45 |
| No-Operation | 03 | CE DE, sense kept | p 27 |
| Rewind | 07 | CE, then DE at load point | pp 24-25 |
| Rewind Unload | 0F | CE, then DE CUE UC; unit not ready | p 25 |
| Erase Gap | 17 | CE, then DE; the image ends here | p 25 |
| Write Tape Mark | 1F | CE, then DE (ERG first at 1600/6250) | p 25 |
| Backspace Block / File | 27 / 2F | CE, then DE; UE on a tape mark (block); UC at load point | pp 25-26 |
| Forward Space Block / File | 37 / 3F | CE, then DE; UE on a tape mark (block only) | p 26 |
| Mode Set 2 | C3 D3 CB | 1600 / 6250 / 800 BPI, for the models that have it | pp 22, 27 |
| Mode Set 1 (seven-track) | 13 ... BB | sets density, parity, converter, translator for every seven-track unit on the 3803 (with the seven-track feature); no-op reset sense without it | p 22, p 27 |
| Request Track-In-Error | 1B | no-op reset sense after 1600/6250; after an 800 BPI read it takes the one track-in-error byte, CE DE (the next read is the corrective read) | p 24 |
| Loop Write-To-Read | 8B | takes the data through the write path, no tape motion, CE DE; sense byte 4 bit 5; command reject on a file-protected reel | pp 25, 39, 43 |
| Diagnostic Mode Set | 0B | CE DE; marks the rest of the chain | p 27 |
| Data Security Erase | 97 | only chained right after Erase Gap (else command reject); CE, then DE at the end-of-tape marker; no unit exception; the image ends at the start point | pp 26, 37, 39 |
| Sense Reserve / Release | F4 / D4 | command reject without the two-channel switch; with it, see "Two channels" | p 23-24, 39 |
| other codes | | command reject | p 39 |

Also modelled: file protect (Write, Write Tape Mark, Erase Gap give command reject, sense byte 0
bit 0, byte 1 bit 6), not ready (intervention required), load point, tape indicate past the
end-of-tape marker, busy while moving tape, word count zero, backward and write status, and
device end when the unit becomes ready after it answered not ready or was unloaded (page 25
note, page 40 footnote).

bzip2 HET blocks are decoded with `RetroIO.Storage.Compression` (`Bzip2Decoder`) from the local
feed `src/eng/localfeed` (see `nuget.config`). CHOSEN: a bzip2 block may decode to at most
16 MiB.

Sense bytes: byte 0 errors; byte 1 TU status A/B, load point, write status, file protect;
byte 2 track in error (NRZI only); byte 3 1600 BPI and backward; byte 4 tape indicate; byte 5
new subsystem; byte 6 dual density, not-1600, model identification (page 44); byte 9 6250 tape
control.

## Timing (GA32-0021-1 Figure 1, page 12)

| Model | Speed (ips) | Read access 1600/6250 (ms) | Write access 1600/6250 (ms) | Rewind 2400 ft (s) |
|---|---|---|---|---|
| 3 | 75 | 4.0 / - | 4.0 / - | 60 |
| 4 | 75 | 4.0 / 2.3 | 3.0 / 2.1 | 60 |
| 5 | 125 | 2.9 / - | 2.9 / - | 60 |
| 6 | 125 | 2.6 / 1.6 | 2.0 / 1.5 | 60 |
| 7 | 200 | 2.0 / - | 2.0 / - | 45 |
| 8 | 200 | 1.65 / 1.1 | 1.28 / 0.95 | 45 |

Gaps 0.6 in (800/1600) and 0.3 in (6250), page 11. Erase gap 4.2/3.6 in and 3.75/3.45 in,
page 25. End-of-tape marker 2359 ft after load point (GA32-0006-5 Figure 1).

**Chosen, not from a manual:**
- a block takes access time + (its bytes at the current density + one gap) at tape speed; the
  tape stops between commands;
- backward moves use the forward figures; 800 BPI uses the 1600 BPI access times;
- rewind time is the full-reel figure in proportion to the distance from load point;
- Rewind Unload's ending status comes at once ("when the command becomes effective");
- Sense, Loop Write-To-Read and Request Track-In-Error take no time; the start density is 1600 BPI;
- Data Security Erase takes the distance to the end-of-tape marker at tape speed; Loop
  Write-To-Read with no data gives word count zero as a Write does (it uses the Write data path,
  page 25);
- the whole tape is measured at the current density, and Erase Gap does not move the position
  (the image keeps neither); the end-of-tape marker 16 ft before the reel end (the figure also
  gives 25 ft); sense bytes 13-23 are zero; sense byte 9 bit 4 set on Models 4, 6, 8.
- Read Backward and Backspace Block: only "at load point" is taken as the manual's "at or into
  load point" unit check; Backspace File reaching load point without a tape mark gives unit check.

## Chosen answers

No command throws `NotSupportedException`. Where the manuals do not say, the answer is one of
these.

Reference behaviour, no IBM source found (searched GA32-0021-1, S229-6019-2, GA32-0020-0,
GA32-0006-5, the 3803-2/3420 Maintenance Library volumes 1-4, A22-6866-4, Y22-2853-1 and the
3803-2 microcode supplement; for the zlib mark also cbttape.org, xmi.readthedocs.io and the HET
library header):
- reading or spacing past the last block of the image (blank tape): unit check with equipment
  check (byte 0 bit 3) and, on a 3420, sense byte 7 X'60'; the position does not change. It ends
  after one access time (CHOSEN). The 3803-2 microprogram listing (bitsavers
  `3803-M2_MPL_Sep1973.pdf`, ROS2 statements 1193-1290 and 1582) waits for the beginning of a record
  with no time limit seen there, and ends with unit check when the tape unit raises an interruption,
  as at the end of the reel; which sense bits follow was not traced;
- Set Diagnose X'4B': command reject;
- 2401: codes Figure 14 of A22-6866-4 does not list: command reject;
- HET blocks with flags byte 2 X'80': zlib; with both compression marks: damaged;
- after a Diagnostic Mode Set at 6250, Read, Read Backward and Write: command reject.

From the manuals:
- Request Track-In-Error always takes its byte; its conditions apply only after a read
  (GA32-0021-1 page 24; 2401: Y22-2853-1 page 112);
- Mode Set 2 for a density the model lacks: no-operation (MLM volume 4);
- unlisted mode-set-type codes: no-operation, sense reset (GA32-0021-1 page 10 item 2, CHOSEN);
- 2401: codes ending 011 other than Request TIE: channel end, device end, nothing done; mode
  modifier 001 ("reserved for diagnostics") needs the customer engineer's panel plug (Y22-2853-1
  pages 112-113; CHOSEN: not plugged);
- Diagnostic Mode Set (page 27) at 1600 (tracks with successive ones lost: envelope and data
  check, multiple track), at 800 (P track: byte 3 bit 4 and data check) and on seven-track (C bits
  lost), and for Loop Write-To-Read (page 24). The nine-track image keeps no parity, so a block
  written that way reads back good.

CHOSEN:
- the seven-track translator writes a byte not on A22-6866-4 Figure 18 as its six low-order bits;
- two-channel switch: any command to another unit during a contingent connection is answered
  control unit busy, as MLM 58-012 gives for Test I/O and NOP (MAP 13-240 gives no status).

MVS 3.8J issues none of these in a normal run; its error recovery can meet the blank-tape answer
(a tape with no trailer label) and Request Track-In-Error.

Also not built: Device End item 7 on page 38 (what status the first selection after ready gives
is not said). HALT I/O needs nothing (the unit carries on, page 28).

## IBM 2401 on a 2803 / 2804 (A22-6866-4)

`S370TapeProfile.Ibm2401(model, dualDensity)` (Models 1-6) or `Ibm2401SevenTrack(model)`
(Models 1-3), on an `S370TapeControl(S370TapeControlModel.Ibm2803Model1 / Ibm2803Model2 /
Ibm2804Model1 / Ibm2804Model2, sevenTrackFeature, dataConverterFeature)`; without a control the
drive makes a 2803 Model 2. Device type X'2401'. Model 1 controls take Models 1-3 only (page 10).

- Commands (Figure 14, page 12): Write 01, Read 02, Read Backward 0C, Sense 04, Rewind 07,
  Rewind Unload 0F, Erase Gap 17, Write Tape Mark 1F, Backspace Block/File 27/2F, Forward Space
  Block/File 37/3F, the seven-track mode sets (DDMMM011) and the nine-track mode set (C3 = 1600,
  CB = 800, a NOP on Models 1-3). Modifier 000 is a NOP (INTERPRETATION: X'43' and X'83' too).
  Mode modifier 011 is Request Track-In-Error, a NOP on a PE unit (note 5). Data converter on
  without the converter feature: command reject, the rest of the mode set is done (page 23).
- Speeds and densities (Figure 12, page 9): 37.5 / 75 / 112.5 inches per second; Models 1-3 800
  NRZI, Models 4-6 1600 PE (800 with dual density, set from the control's nine-track mode at a
  write at load point, page 15).
- Timing (Figure 39, page 50): time per byte, gap time, load point time, direction change times,
  Write Tape Mark times, for NRZI and PE controls. Rewind frees the control after 30 ms (at once
  at load point), and a Control Unit End owed to a unit refused meanwhile goes alone at that unit
  (INTERPRETATION of page 29: "any of the addresses"). Rewind Unload gives its device end at
  45 ms, then the unit stays busy for the Figure 39 rewind-unload time scaled by the tape out.
- Sense (pages 22-26): six bytes. Byte 0 intervention required; byte 1 status A / B, seven
  track, load point, write status, file protect; byte 2 0x03 for NRZI and seven-track (CHOSEN 0
  for PE); byte 3 PE and backward status. Sense to a not-ready unit arms a device end for when it
  becomes ready (page 15). Tape indicate turns off on any backward operation on Models 1-3
  (Figure 15, page 14).
- 2803: "the TCU has an interrupt pending" (page 22) - INTERPRETATION: status another unit holds
  that the channel has not taken gives control unit busy.

## Two channels: 3803 two-channel switch and 2804

`new S370TapeControl(sevenTrackFeature: false, twoChannelSwitch: true)` (3803) or an
`Ibm2804Model1/2` control has two channel interfaces, and each drive on it is a device with two
channel paths (`IS370MultiPathDevice` of the channel package, `PathCount` = 2). The machine
attaches path 0 (interface A) and path 1 (interface B) at the unit's address on each channel:

```csharp
channelsA.Attach(0x480, drive, 0);   // or channelsA.Attach(0x480, drive) - the drive is path 0 itself
channelsB.Attach(0x180, drive, 1);   // another channel of this machine, or a second machine's subsystem
```

Each path then has its own signals, held status, busy and system reset in the channel package.

3803 switch (MLM volume 4 sections 58-011 and 58-012; GA32-0021-1 pages 23-24, 37, 39, 45, 48):
- Neutral until one interface selects the control. It stays with that interface while a chain
  runs there, while the control is busy with an operation it started (page 24), while status for
  it is held, while it has a contingent connection (unit check presented, until a command other
  than Test I/O or NOP to that unit while ready), and while it holds the reserve.
- The other interface gets a short busy (busy and status modifier, X'50') and later a Control
  Unit End alone at the unit it addressed ("a random tape unit address unless presented along
  with Device End", 58-012).
- Sense Reserve (F4) / Sense Release (D4) as the first command of a chain reserve / release the
  control and then act as a Sense; chained, they get command reject (page 39 item 4). Release only
  from the reserving interface (page 24). Sense byte 9 bit 7 shows the reserve (page 45), byte 17
  bit 0 the feature (page 48).
- Device end goes to the interface that started the operation (58-012). A unit rewinding for the
  other interface answers plain busy (page 37 Busy item 1).
- A system reset from one interface drops that interface's status, chains, reserve and
  contingent connection only ("A Reset can be accepted only from the operating channel", 58-011).
- Status stacked for one interface stays in the unit until that machine's CPU takes it (the
  channel package holds device status in the device, GA22-7000-4 page 226); the switch stays with
  that interface meanwhile ("If the channel stacks status ... the tape control will remain
  connected to that interface until status is accepted", 58-011).
- Device end when the unit becomes not busy after a selection got busy while it moved tape, on
  every interface that got that busy (page 38 Device End item 6; page 40 footnote **, "or
  switched"), whether the unit answered busy itself (rewinding for the other interface) or the
  channel did (`IS370SelectionRefusedDevice`). 3803 only: A22-6866-4 was not read for this rule, so
  a 2401 does what it did before.

2804 (A22-6866-4 page 28): a read section (read, read backward, rewind, rewind unload, the space
commands) and a write section (write, write tape mark, erase gap). Control unit busy for command
interference (the section is busy with the other interface) and address interference (the unit
is operating for the other interface); a Control Unit End alone when the other interface goes idle
and is not chaining. Mode settings are kept per interface ("Neither mode set affects the other").

What the machine (`RetroCore.Machines.S370`, not this package) needs: device type X'2401' in its
device list; for two interfaces, attach the drive a second time with
`S370ChannelSubsystem.Attach(address, drive, 1)` at the second address (on a second channel of
the machine, or in the second machine's subsystem); clock every drive on the scheduler once, as
today (not once per path).

## Seven-track (3420 Models 3, 5, 7 with the seven-track feature)

`S370TapeProfile.Ibm3420SevenTrack(model)` on an `S370TapeControl(sevenTrackFeature: true)`.
Mode Set 1 (GA32-0021-1 Figure 6 page 22) is held by the control for all its units (page 27).
GA32-0021-1 page 16 says the translator and converter work "similar to" the 3803 Model 1, so
they are taken from A22-6866-4: translator Figures 18 and 20 (pages 17 and 19), substitute blank
and translator off (page 18), data converter and Data Converter Check (pages 18-20). Parity
error on read gives Data Check and sense byte 3 bit 0 (pages 39 and 42). Gap 0.75 inch, erase
gap 4.5 / 3.75 inches (pages 11 and 25). Sense byte 1 bit 3, byte 6 bits 1 and 3, byte 13
bits 0-1 (pages 40, 44, 47). A tape character is one image byte: B A 8 4 2 1 in bits 2-7, the
C bit in 0x40 (CHOSEN, no manual gives an image format). INTERPRETATION: the reset setting is
A22-6866-4 Figure 14 note 1 (800 BPI, odd, converter on, translator off), and the access times
are the 1600 BPI row, as for 800 BPI nine-track.

## Shared 3803 (up to eight units)

Pass one `S370TapeControl` to each `S370TapeDrive` (at most eight, page 9). While a unit does
ERG, WTM, BSB, BSF, FSB or FSF the control is busy (page 24): another unit gets Busy with Status
Modifier, and Control Unit End then goes with the device end of that operation (page 37 bit 2
item 1; INTERPRETATION: presented with device end, the case MLM volume 4 section 58-012 defines
fully). A motion command ending in unit check or unit exception carries Control Unit End too
(page 37 bit 2 item 2). A Control Unit End not yet taken makes the control busy for the other
units (page 37 Busy item 3); the channel package leaves it in the unit until the CPU
takes it, so this window is open while the CPU is disabled for that channel.

Note: the tape control asks for bytes until the channel stops it, so a Write without SLI gets
incorrect length from the channel model ("long block on output", GA22-7000). Programs that
write with the exact count and no SLI should be checked against this.

## Sources

IBM manuals from bitsavers (copies and SOURCE.txt in the RetroCore media folder,
`Machines/S370/Downloads/bitsavers/`): GA32-0021-1 (3803-2/3420 description), A22-6866-4
(2400 series, 2803/2804, text), S229-6019-2
(3420/3803 reference guide), GA32-0006-5 (tape requirements, marker positions), GA32-0020-0,
GA22-6866-5 (2400 series, scan only), GA22-7000 (channel rules), the 3803-2/3420 Maintenance
Library volumes 1-4 (September 1979). bzip2: Joe Tsai's "bzip2 format" description, through
RetroIO's decoder. AWS layout: cbttape.org
"AWSTAPE Utilities and Information" and xmi.readthedocs.io "Understanding Virtual Tape Files".
