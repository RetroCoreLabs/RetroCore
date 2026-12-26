# RetroCore.Devices.S370.Comm3705

The IBM 3705 communications controller as an I/O device of the RetroCore IBM System/370 machines: its
storage, panel, load sequence, type 2 channel adapter and type 2 communication scanner, on the processor `RetroCore.CPU.IBM3705`.
Everything the host sees comes from the 3705's own program; no status or reply is made up in C#.

Sources: GC30-3004-6, *IBM 3704 and 3705 Communications Controllers Principles of Operation*, chapters
5, 7 and 10 and appendix B; SY27-0107-6, *Maintenance Library*, volume 1 chapter 6 and volume 2 chapters 9, B and C.
Page numbers in the code are those manuals'.

- `Ibm3705Controller`: storage, processor, panel keys and lights; runs on the machine's scheduler.
- `Type2ChannelAdapter`: the native subchannel (`IS370Device`) and the external registers X'50'-X'5F'.
- `Type2Scanner`: attachment base and scanner 1, external registers X'40'-X'47'; only with lines.

## The read-only storage file

A 3705 loads a 512-byte bootstrap from read-only storage (ROS). That program is IBM's and is **not** part of
this package or of any RetroCore repository: the user supplies the file. `Ibm3705Controller` takes its bytes.
Without them the load stops in phase 2: Load light on, hard stop, `LastProblem` says why, the adapter is off
the interface (condition code 3). The unit tests use small programs of their own.

**Where the images come from.** The public GitHub repository
<https://github.com/snhstq/IBM3705_R5> (commit `73994e8d6b1dd3b20903a7cb4da9fbeb70b84ea4`) carries two 512-byte
images as byte strings in its file `I3705/i3705_cpu.c`, not as separate files. **The repository does not
say where they come from.** IBM's own listing is in the ALD logic pages (CW101 and following, SY27-0107-6
volume 1 page 6-961), which have not been found, so no image is proven byte for byte.

| Folder and file under the S370 ROMs folder | Array in that file | Channel adapter types | MD5 |
|---|---|---|---|
| `3705-ROS-CA23/3705-ros-ca23.bin` | `maxiROS` | 2 and 3 (the type 2 adapter of this package) | `bf6693dd473316b803d837e3d7c4a7e7` |
| `3705-ROS-CA14/3705-ros-ca14.bin` | `miniROS` | 1 and 4 (not built yet) | `940110a4e8fbeca005953e285033ed6a` |

The S370 ROMs folder is `Machines/S370/ROMs` in the RetroCore folder, the same place every machine keeps its
ROMs. Each image goes in its own folder with a `SOURCE.txt` (address, commit, date, size, MD5, origin not
stated). To make a file: copy the bytes of the array (each `\xNN` in order) into a file of 512 bytes and
compare its MD5 with the table.

**Checks made against the manuals.**

- Type 1/4: SY27-0107-6 volume 1 page 2-030 says the program reads register X'61' (service address) at
  X'0138'; the bytes there are `61 1C`, an Input X'61'.
- Type 2/3, SY27-0107-6 volume 1 pages 2-040 to 2-070, all as the manual says: storage X'0000' holds
  X'7004', X'0032' X'0000', X'0056' X'FFFF', X'01FE' X'0404'; the branch on bit test begins at X'00A4';
  registers 5 and 7 after the instructions at X'00EE', X'00F0', X'01D8' and X'01DA' are FFFF/FFFF,
  FF37/FFFF, FF2F/0018 and FF2F/0018 (run on our 3705); it loops with X'0008' in the display while it waits
  for the Write IPL, presents status X'06' (device end, unit check) with the not-initialized sense, loads
  the module to X'0400' and enters it at X'0404'; a module with a wrong byte count gets status X'0F'.
  It uses only the type 2 registers X'50' to X'5C' that page 2-070 lists.

That the two images fit the manual this far supports them being IBM's; it does not prove every byte.

**Using it.** The ROM value of a 3705 in the machine's device list names the file. A relative path is
taken from the S370 ROMs folder, so a 3705 with the type 2 adapter is
`3705:660:II:128:3705-ROS-CA23/3705-ros-ca23.bin` (as `--device1=...` on the command line, or as the device
list line in the machine's .ini; the machine's help text for the device list says the same). `*` means no file.

`Ibm3705RealRosTests` ([Explicit]) runs the type 2/3 image through the real channel subsystem and writes
every adapter register access in order; it fails and names the path when the file is missing.

## The load (GC30-3004-6 pages 5-6 and 5-7)

Power on, the LOAD key, a Write IPL when the controller is initialized, Output X'79' 0.2, and a CCU check
with DIAGNOSTIC CONTROL at PROCESS start it. Phase 1 resets the processor, phase 2 copies the read-only
storage to X'0000', a halfword in each machine cycle, phase 3 starts level 1 at X'0010'. Output X'77' 0.0
ends phase 3 and the not-initialized condition. Phase 1 does not change the adapter.

## The type 2 channel adapter

- Commands: Write, Read, No-Op, Sense, Write IPL, Write Break; others are rejected, or accepted as
  nonstandard commands when the program enabled them (pages 10-8 and 10-9).
- Control words In, Out, Out Stop and TIC, chaining, zero count override, odd addresses; both forms
  (models A-H and J-L).
- Channel end comes from the hardware, device end from the program (Output X'54' and the reset of level 3).
- Level 3 and level 1 causes, program abort, attention, asynchronous device end, channel stop, halt,
  system reset, busy with its later device end, the sense and IPL unit exception latches, hard stop, the
  enable switch, diagnostic wrap mode as a state (off the interface).

## The type 2 scanner

- 96 interface control words of 46 bits; scan counter, address substitution, upper scan limit; four
  priority registers and the level 2 request; display register; scanner and line base disable.
- Set mode, monitoring of ring indicator and data set ready, disable; SDLC (LCD 8 and 9) and binary
  synchronous (LCD C and D) receive and transmit, bit by bit: ones counter, zero insertion and
  deletion, flag, abort, NRZI, turnaround, overrun, underrun and modem check.
- The program frames, counts and checks as on the machine (its CRC is the processor's); the scanner hands
  it characters, never frames.
- Lines, modems and what is at the far end come from `RetroCore.Devices.S370.CommLines`: line sets 1D
  with a modem clock. A line that can change nothing is not strobed; the far end wakes it.
- An interface is served only when its scan position comes. A scan of 96 takes 192 us on models E to H:
  too long for 9600 bits a second, so bits are lost unless the program sets the scan limit.
- A processor with a hard stop stops its lines too.

Not built, stops loudly: start-stop, autocall, data with a business machine clock, the diagnostic and
modem wrap, states without a use in the manual, a display or level 2 request of an interface without a
line. Scanners 2 to 4 are not installed: nobody answers.

## Time

The processor runs at its own cycle time in machine time, and each storage cycle the adapter steals
delays it by one cycle. A halfword goes through the channel every 7246 ns: 276 KB a second, the fastest
rate (page 10-1), a chosen value. A waiting controller sleeps until its interval timer; a stopped one
until it is woken.

A busy controller is called on every scheduler clock (every S/370 instruction slot) unless the machine's
`coprocessor-run-behind` setting lets it run behind: then it is called at most every 32 us of machine time
(`Ibm3705Controller.RunBehindLimitNanoseconds`; GA22-6974-4 page 28 gives a control unit up to 32 us in a
signal sequence, on an interface that is interlocked, page 8) and runs every cycle up to the machine time of
the call. What can be seen differently: its requests and status to the channel, and the moment a cycle steal
or a line event shows on the host side, up to that time late. Every call from the channel side (selection,
status, halt, reset, and reading `PendingStatus`, `Busy`, `Operational`) brings it up to date first. Not
while the adapter has work it counts in scheduler clocks (`CanRunBehindNow`). The panel's lights and
`s370.3705-status` read the state as it stands, which may be up to that time old.

## NCP high-level emulation (mode ncp-hle)

A **high-level emulation of IBM's NCP**, allowed by Ronny on 2026-12-03 for NCP only (everything else
runs the real mechanism). It exists so TK5 (MVS 3.8J), whose VTAM and TCAM expect NCPs that are
already loaded, works unchanged without IBM's NCP load modules. The 3705's processor does not run;
`NcpHleController` is the channel side and `NcpHleNetwork` the SNA side.

- Channel: Write and Write Break take one FID1 PIU and end with channel end and device end, plus
  status modifier when a PIU waits for the host (STATMOD=YES, GC30-3008-5 page 3-21). Read gives the
  buffer pad (BFRPAD; byte 0 holds its length) and one PIU, with unit exception when nothing waits or
  the read empties the queue. Attention tells the host a PIU waits. Commands X'93', X'31', X'51',
  X'32', X'52' end at once (their meaning is in no manual found). Write IPL takes the bytes and keeps
  their count. Any other command gets unit check, command reject.
- SNA: the local NCP (channel attached) and the remote one (behind it, in another subarea) answer
  the SSCP. Network addresses are split by MAXSUBA. A switched 3274 (`Ibm3274Sna` from CommLines,
  through `ISnaPeripheralLink`) sits behind the local NCP and dials in (REQCONT with its XID) when a
  TN3270 client switches a display on; its traffic is converted between FID1 and FID2.
- Requests not built get a negative response with sense; nothing is answered "yes" quietly.
- Not built (BUGS.md): segments from the host, a PIU longer than one read, loading the remote NCP,
  keeping SETCV values. TK5's leased PUs (N07P3, N10P3, ...) have nothing on their lines and VTAM
  says IST604I for them: that is TK5's configuration and stays.
- Proven with TK5: VTAM activates N07 to N15, TCAM's `F TP,ACTIV=T07` completes (IED382I), a TN3270
  client gets the logon screen, and LOGON HERC01 with its password reaches the TSO welcome. That needs
  the 3274 to answer TSO's query out of turn, a deliberate choice by Ronny (CommLines README, "Query
  without change direction").

## Chosen

- Output X'57' 0.0 is the sense unit exception latch (models J-L, and A-H with engineering change 318882).
- The not-initialized initial status is unit exception and unit check (SY27-0107-6 page 9-080).
- An Out Stop word with chain and zero count override holds for the program, like Out (SY27-0107-6 page 9-290).
- Write IPL fetches its first control word when the program resets level 3, without the INCWAR valid bit:
  SY27-0107-6 page 9-340 draws that gate without it (the valid bit gates Read and Write, page 9-440), and
  IBM's read-only storage program never sets it. The text on page 9-320 says the program "must also set
  INCWAR valid"; the logic page and IBM's program are followed.
- Data transfer in the diagnostic wrap state, the RESET key, a second adapter, the type 1, 3 and 4 adapters
  and the type 1 and 3 scanners are not built; a program that uses the wrap tags stops the 3705 loudly. What the
  manuals leave open is in `BUGS.md`.

## Tests

`Type2ChannelAdapterTests` drives the adapter through the real channel subsystem;
`Ibm3705ControllerTests` has a whole Write IPL done by a program in the 3705; `Ibm3705RealRosTests`
([Explicit]) does it with IBM's read-only storage program. `Type2ScannerTests` plays
the control program over the external registers, up to SNRM and UA with a 3274 on the line.
