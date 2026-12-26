# TK5 MVS 3.8J IPL on RetroCore - what the machine does (measured 2026-12-02)

Measured with the [Explicit] diagnostic tests in
`RetroCore.Machines.S370/tests/S370Tk5BootDiagnosticTests.cs`. They IPL a COPY of TK5's
`tk5res.390` (3390 at 390, the default 3215 console at 009), log every I/O instruction with its
CCW chain decoded, every I/O interruption with its CSW, every change in the old-PSW slots
(external 24, SVC 32, program 40, machine check 48, I/O 56), every SVC, the console text, and a
ring of the last 256 instructions with all registers. Identical log lines in a row (a TIO poll
loop) are counted, not repeated. The log goes to the folder in `TK5DIAG_LOG` (default %TEMP%).

## Short answer

The "1,000,000-step stop at PSW 00000000A0088EA4" was not a hang. It is the IPL loader
polling the disk with TIO while it reads the nucleus, which simply takes about 10.6 million
instructions. Run further, MVS NIP gets going, prints

    IEA101A SPECIFY SYSTEM PARAMETERS FOR RELEASE 03.8 .VS2

on the 3215 at 009, starts a READ on that console, and goes into an enabled wait
(PSW 070E0000 00000000) waiting for the operator to type the reply. That is where it stays at
20,000,000 steps. **Nothing is broken at this point: MVS is waiting for the operator.**

## What happened, in order (system volume only, no reply typed)

| Step (instructions) | What the log shows |
|---|---|
| 0 | IPL I/O from 390 ends after 30,176 channel slots; load indicator off; PSW 00000000 00000080. |
| 229,357 | First I/O by the IPL text: `TIO 390 cc0`, then `SIO 390` at 000948 with Seek (07), Search ID Equal (31), TIC back to the search - the normal CKD read chain. |
| 229,366 - 10,448,012 | The loader at 088E90-088EC8 reads the nucleus record by record. Each record: `SIO 390 cc0 at 088E90` (Seek 07, Set File Mask 1F mask 58, Search ID Equal 31, TIC, Read Data 06, Read Count 92), then a disabled loop at **088EA4/088EA8** issuing `TIO 390` which answers cc2 (busy) about 7,100 times, then `TIO 390 cc1` with CSW ...0C000000 (channel end + device end). Per 1M-step slice 088EA4 and 088EA8 each run about 499,000 times. This is the loop seen at the old 1M stop (PSW 00000000A0088EA4: BC mode, all masks off, ILC 2, CC 2). |
| 10,567,093 | One program interruption: old PSW 00000001 A00857CE (BC mode, interruption code 0001 = operation exception, ILC 2, so the instruction is at 0857CC), new PSW 00000000 0008781C. **Not yet explained**; see "Open" below. The IPL code set that new PSW itself, so a deliberate probe is possible - NOT verified. |
| 10,581,779 | NIP probes the channels: `TCH 0 cc0`, `STIDC 0`, `TCH 1/2 cc3`, `TCH 3 cc0`, `STIDC 3`, `TCH 4..8 cc3` - exactly the two channels the device list has (0 and 3). |
| 10,587,431 on | NIP runs in EC mode (CR0 C080EC40, PSW 070C...), issues SVCs (120, 1, 10, 8, 4, 0, 9 ...) and starts using I/O interruptions: SVC 1 (WAIT) is followed by "wait state entered, PSW 070E000000000000", then an I/O interruption from 390 ends the wait. 162 SVCs in total. Prefix is 00FEE000. |
| 10,916,755 | `SIOF 009` with one CCW: 09 (write, carriage return after) 55 bytes, text `IEA101A SPECIFY SYSTEM PARAMETERS FOR RELEASE 03.8 .VS2`. |
| 11,943,605 | `I/O INT 009 CSW 001E46D80C000000` - the console write ends (channel end + device end). About 1.03M instructions later, the console's print time at the default 1M instructions/s. |
| 11,945,743 | `SIOF 009` with one CCW: 0A (read inquiry) 80 bytes into 1E4448 - the reply read. |
| 11,948,431 | Enabled wait, PSW 070E0000 00000000 (EC, I/O + external enabled, wait bit). |
| 11,948,431 - 20,000,000 | Nothing else happens: no instruction, no I/O, no interruption. The 3215 holds the read until a line is typed. |

## Cause, with evidence

The boot is waiting for the reply to IEA101A on the console at 009. Evidence: the last I/O
started is the 80-byte read on 009 (command 0A), the CPU is in an enabled wait with the I/O
mask on, and the 3215's `ReadWaiting` stays true. TK5's own start script answers IEA101A
automatically (`scripts/ipl.rc`: an empty reply by default, `R 00,CMD=02` for the minimal set;
see `s370-tk5-requirements.md`). On RetroCore nobody types it.

## Done since

The reply to IEA101A is typed by `console.auto-reply` (Machines.S370 README, "Unattended MVS
IPL"), and the other TK5 volumes are on the device list (run 3 below).

## Open - not yet verified

- The operation exception at 0857CC: which instruction it is (the bytes are not in this log
  yet; the test now prints the six bytes at the faulting address) and whether real hardware
  would also refuse it. If it is an instruction the 370 has and our CPU marks NotModeled, that
  is a CPU defect.
- Whether the 7,100 TIO polls per record match real timing is not checked; it depends on the
  disk's modelled seek/rotation time and the 1M instructions/s setting. It is not an error.

## The operation exception at 0857CA - explained

The test now prints the bytes: at 0857CA stand `B200 F000`, i.e. operation code B200, which is
CONNECT CHANNEL SET (an optional System/370 multiprocessing / channel-set facility). The old
PSW's ILC is 2 (4 bytes), so 0857CE - 4 = 0857CA is the instruction. The IPL code had set the
program new PSW (0008781C) itself just before. Our generic 370 has no channel-set facility,
so an operation exception is the right answer for a machine without it. That NIP uses this to
probe for the facility is my reading of the evidence (own handler, run carries on normally
afterwards); I have not found it stated in an IBM manual.

## Run 2: system volume only, reply typed (`Measure_TK5_IPL_answering_IEA101A`)

At step 11,945,744 (the 3215 read is waiting) the test types an empty line (CR) at 009.
MVS goes on and then prints

    IEA317A SPECIFY UNIT FOR SYS1.MCAT.TK5 ON TK5CAT

and waits again (enabled wait 070E0000 00000000 through 60,000,000 steps). Cause: the master
catalog volume TK5CAT (391) is not in the device list. Expected; not a defect.

## Run 3: all tk5.cnf volumes, reply typed (`Measure_TK5_IPL_with_the_tk5_cnf_volumes`)

Volumes: 390, 391 (3390), 248, 249 (3350), 290-293, 298, 299, 190-192 (3390), 380 (3380).
After the empty reply MVS finds the catalog without asking (no IEA317A), and runs to step
16,745,226, where it starts its first I/O on the paging volume:

    SIO 248 cc0 at 02D1FC CAW 0000DF30
      CCW@00DF30 07 Seek          data 000000330000   (cyl 0x33, head 0)  flags 60 (CC+SLI)
      CCW@00DF38 1F Set File Mask data 88
      CCW@00DF40 08 TIC to FEBEC0
      CCW@FEBEC0 1B Seek Head     data 000000330000
      CCW@FEBEC8 31 Search ID Eq  data 0033000001
      CCW@FEBED0 08 TIC back
      CCW@FEBED8 05 Write Data    4096 bytes from FE5000

The run then stops with an exception thrown from the DASD device:

    System.NotSupportedException: IBM DASD: Seek Head after a 3880 Seek whose motion has not
    started is not modeled yet.
    at S370Dasd.DoSeek (RetroCore.Devices.S370.Dasd/src/S370Dasd.cs, the `_deferredCylinder >= 0` check)

This is the current stop point of the TK5 boot. It is not a wrong result: it is a path the DASD
package marks as not modelled and fails loudly on, as it should. The chain is ordinary MVS
paging-channel-program code (Seek, Set File Mask, TIC to a Seek Head of the same cylinder).

## Done since

Seek Head after a Seek whose arm motion has not started is built in the disk package
(`S370Dasd.DoSeek` moves to the deferred cylinder first), and operator replies are typed by
`console.auto-reply`.

## No emulator defect found so far

Every step read in order matched what the program asked for: the CKD chains, TIO/SIO condition
codes, CSWs (channel end + device end), console write and read, channel probes (TCH cc0 on the
two installed channels, cc3 on the others), and the operation exception for B200.

## 2026-12-02: paging volume unit checks were record overflow

**What failed.** With the 3880 Seek Head fix in, the run reached the paging volume at 248
(a 3350) and got 131 unit checks there. The diagnostic now logs the sense bytes MVS reads after
each unit check and the full chain of the failing Start I/O. Typical sense:
`00 08 00 00 80 01 06 00` - byte 1 bit 4, no record found, on cylinder 1 head 6.

**Cause.** The chains search for a record ID such as 0001 0006 05 and then write its data.
Decoding track 1/6 of the volume shows record 5 with the count `8001 0006 05 00 0556`
(1366 bytes): the top bit of the cylinder is set. Its other 2730 bytes are record 1 of
track 1/7. This is a record overflow record: GA26-1592-5 page 67 and GA26-1661-9 page 5-3 mark
a segment that continues on the next track with flag byte bit 4. The image format has no flag
byte and stores that bit as the top bit of the cylinder number. Our Search ID compared 8001
with 0001, missed on both turns of the track and ended with no record found. MVS also expects
Write Data to carry on into the next track without a new Seek Head (the next search in the
same chain is on head 7), which is what GA26-1661-9 pages 9-3 to 9-9 describe.

**Fix** (`RetroCore.Devices.S370.Dasd`): the drive hides the flag in every count it compares or
returns, and Read CKD, Read Key and Data, Read Data and Write Data carry on across the head
switch. File protected and end of cylinder end the operation with byte 1 bit 7 (operation
incomplete) and the restart code. Write Special CKD is built. Eight unit tests in
`tests/S370DasdOverflowTests.cs` fail without the fix.

**After the fix.** All 702 interruptions from 248 in the next run are channel end and device
end; no unit check on 248. The four unit checks left are on 390: multitrack Read CKD ending
with file protected or end of cylinder, which is what the manual gives for that chain.
IEA101A is now answered through the console auto-reply (`console.auto-reply`, rule in
`S370Tk5BootDiagnosticTests`), the same path a user has.

**Where it stops now** (300,000,000 steps, `Measure_TK5_IPL_with_the_tk5_cnf_volumes`):

    IEA101A SPECIFY SYSTEM PARAMETERS FOR RELEASE 03.8 .VS2
    IEA940I THE FOLLOWING PAGE DATA SETS ARE IN USE
     PLPA ... SYS1.PAGE.PLPA
     COMMON . SYS1.PAGE.COMMON
     LOCAL .. SYS1.PAGE.LOCAL
    IEA153I HARDCPY CONSOLE UNAVAILABLE
    IEA355A RESPECIFY HARDCPY OR CANCEL

IEA355A is written at about step 120,896,009 (SIOF to 009). From there the machine is in an
enabled wait, PSW 070E000000000000, until the step limit: MVS waits for an operator reply.
It has not been checked here why the hardcopy device named in the system parameters is not
available (which device TK5 names, and whether it is configured in our machine). That is the
next thing to read.

## 2026-12-02: IEA153I/IEA355A was a missing hardcopy printer at 30E

**What TK5 names.** Read from a copy of TK5RES (tk5res.390), not from memory:
- `SYS1.PARMLIB(IEASYS00)`: `HARDCPY=(30E,ALL,CMDS),      Provide hardcopy on 30E device`.
- `SYS1.SYSGEN.CNTL(IOGEN)` (the stage 1 I/O generation): `CONSOLE SECONS=O-30E,ALTCONS=010,ROUTCDE=ALL`
  (an output-only console), `PRT30E IODEVICE UNIT=1403,ADDRESS=30E,MODEL=2`, and the SCHEDULR
  macro with `HARDCPY=(30E,ALL,CMDS)`. The consoles generated are 010 and 011 (3277), 009 and
  01F (3215), and 30E (1403, hardcopy).
- TK5's `conf/tk5.cnf`: `030E 1403 log/hardcopy.log ${TK5CRLF}`.

**Cause.** `Measure_TK5_IPL_with_the_tk5_cnf_volumes` attached the disks and the 3215 at 009
but no device at 30E. MVS found no hardcopy device (IEA153I) and asked IEA355A. No emulator
defect: the device type (1403) exists in the machine.

**Fix.** The diagnostic attaches `1403:30E:<test folder>\hardcopy.log` as device 15. The
answer to IEA355A is not needed, so no console auto-reply was added for it.

**What happens now, read in order from the log** (`tk5diag-all-reply.log`, 120,765,020 steps):
1. Step 10,885,460: SIOF 30E with one No-Operation CCW (03, count 1); the printer ends at once,
   CC 1, CSW status channel end + device end. Nothing else is sent to 30E in the run.
2. IEA101A is answered (auto-reply), IEA940I lists the three page data sets, and IEA153I and
   IEA355A do not appear any more.
3. Step 120,705,362: program interruption, code 0001 (operation exception), old PSW
   070C3000001E83A0, ILC 2 (four bytes). The instruction is at 1E839C (this address
   translates to itself): `4DE0 BB62`, BAS 14,X'B62'(11). This machine has no BAS (see
   "the stop at 1E839C is the missing branch-and-save feature" below).
4. MVS then does HIO and CLRIO to 390, reads one record, and writes
   `IEA304W SYSTEM WAIT STATE - CODE 00090064` to 009.
5. Stop: disabled wait, PSW 0002039080090064, at step 120,765,020.

The diagnostic's program-interruption line was fixed at the same time: it read the ILC from
PSW bits 32-33 (BC mode only) and read storage at the virtual address; it now takes the EC-mode
ILC from location 141 and translates the address when DAT is on.

## 2026-12-02: internal log added

The S/370 now has on/off log switches for every part (`s370.log <parts> on`); see
"Log: following a boot" in `RetroCore.Machines.S370/README.md` for the parts, the TK5 recipe,
what a good IPL looks like line by line, and the open points from the first logged run (CPU not
stopped before the load key, 19 file-protected unit checks on multitrack Read Count, one negative
seek time). That first run, headless on copies of the volumes, reached IEA101A after 11.0 million
instructions. The window app, built 11:32 the same day, shows IEA101A and IEA940I on its main screen
(seen in a capture of the window).

## 2026-12-02: the stop at 1E839C is the missing branch-and-save feature

**What TK5 turns on.** `conf/tk5.cnf` includes `conf/tk5_updates/03`, which enables
HERC_370_EXTENSION, 017_MSA, 076_MSA_EXTENSION_3, 077_MSA_EXTENSION_4, HERC_MSA_EXTENSION_1 and 2,
HERC_TCPIP_EXTENSION and HERC_TCPIP_PROB_STATE. The TK4- README in the package calls
HERC_370_EXTENSION "S/370 Extension"; `doc/ArchExtensions.pdf` is about the Archiver programs,
not the CPU.

**Runs with the settings on** (the `tk5.cnf` volumes, 3350s on a 3830, `s370.log` parts
machine, cpu, dasd and console written to a second file; the defaults are unchanged):

| Test | Settings | Result |
|---|---|---|
| `Measure_TK5_IPL_with_the_general_instruction_extension` | `extension-general=true` | same stop, same steps |
| `Measure_TK5_IPL_with_all_the_tk5_updates_facilities` | `extension-all=true`, `host-tcpip=problem` | same stop, same steps |

Both: operation exception at step 120,705,362, old PSW 070C3000001E83A0, `4DE0BB62` at 1E839C;
then `IEA304W SYSTEM WAIT STATE - CODE 00090064` and the disabled wait PSW 0002039080090064 at
step 120,765,020. The crypto assists (MSA) are not built, so they were not on.

**Cause.** No setting gives BAS: `S370Opcodes.cs` has no row for 4D (BAS) or 0D (BASR). They are
IBM System/370 instructions, of the branch-and-save feature: GA22-7000-7 page 7-9 (definition),
pages D-4 and D-6 (feature; standard on the 3081, not available on the 3033 and older). They are
not in GA22-7000-4 (1975), which the opcode table was typed in from.

**The module.** Load module `IEAVNP15` of SYS1.NUCLEUS, CSECT `IEAVAP00`, with the
eyecatcher `IEAVAP00 ZP60041 10/07/23` (a module assembled in 2023). The bytes in the member
around the BAS match the SVC instructions the run logged at 1E8038, 1E80BC, 1E81A8 and 1E81B8.
The record holds nine instructions of the form 4Dxx Bxxx (a byte-pattern count, not a listing).

**Done since.** BAS and BASR are in the CPU, in the `InstructionExtension` group (setting
`extension-general`), so TK5 is booted with that setting on.

## 2026-12-03: job TP with the communication devices (`S370Tk5TpLinesTests`)

With every device of TK5's configuration (including 3C0-3C7, 0C0-0C7, 480, the 3705s at 660-667
without a ROS file and the four 2703 sets) TP allocates all its DD statements and starts; JES2
starts LINE1-4 on 670-673. TP's OPEN disables and then enables 680-683 and 688-68F, which wait for a
caller, and gives the 3270s at 3C0-3C7 a No Operation and a Sense. The operator script's
`F TP,ACTIV=T07` (and T10, T12, T14) gets cc3 from 664-667: `IED064I LINE 664 CONTROL UNIT NOT
OPERATIONAL`, `IED416I 3705 T07 IPL REQUIRED - ACTIVATE ABORTED`. The commands per address are in
`s370-3705-2703-plan.md` section 1.2a.

Not emulator faults, written down:

- `IST025I BLDL FAILED FOR IEDIAE IN VTAMLIB` (four times) and `... IEDIAK ...` (twice), from job NET.
  NET's procedure (SYS1.PROCLIB(NET)) has `VTAMLIB DD DSN=SYS1.VTAMLIB`. SYS1.VTAMLIB on TK5RES holds
  BSPLIN01 ... ISTZLFAB, N07R-N15R and no IEDIAE or IEDIAK; neither is in SYS1.LINKLIB (IEDIAA, IEDIAB
  only), SYS1.LPALIB or SYS1.TELCMLIB (IEDIAH, IEDIAM, IEDIAP01, IEDIAP03, IEDIAQ-IEDIAU). The TK5
  reference hardcopy log prints the same six lines. TK5 as delivered lacks the two modules.
- `IEF244I ... UNABLE TO ALLOCATE 8 UNIT(S)` / `IEF247I 3C0 OFFLINE`: not reproduced. It follows when
  3C0-3C7 are not in the device list (an older log shows `SIOF 3C0 cc3` at NIP).
- `IEE025I UNIT 480 HAS NO LOGICAL PATHS` and `IST068I SYSTEM ALLOCATION FOR NODE CUU0C0 UNSUCCESSFUL`
  (0C0-0C7): the tape at 480 and VTAM's local 3270s were not in the device list. With them, `IEE302I
  480 ONLINE`, and VTAM gets `IEA000I 0C0,IOE,05,0200,4000...` (intervention required) for each 3270
  with no TN3270 client connected.

## 2026-12-03: a TN3270 client on 0C0 and 3C0

`S370Tk5TpLinesTests.Boot_TK5_and_connect_tn3270_clients_to_0C0_and_3C0` connects a test TN3270
client to VTAM's 0C0 and then TCAM's 3C0 once VTAM (`IST020I`) and TP are up. Each display gives
Device End when its client connects, as GA23-0061-2 Figure 3-6 gives; MVS takes it, but neither VTAM
nor TCAM sends I/O to the unit on the Device End, and both screens stay empty. When the test presses
ENTER (Attention), VTAM reads the screen, writes its logon screen and answers `INPUT NOT RECOGNIZED`;
`LOGON HERC01` with password `CUL8TR` reaches the TK5R TSO welcome screen. TCAM's 3C0 answers ENTER
with `IKJ54012A ENTER LOGON -`. TK5's VTAM and TCAM wait for an Attention, not for the Device End;
the display follows the manual (BUGS.md row closed). Details in `s370-3705-2703-plan.md` section 1.2b.
