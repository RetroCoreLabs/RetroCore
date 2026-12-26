# TK5 (MVS 3.8J Turnkey 5): what RetroCore must model

Written 2026-12-02. The MVS system the System/370 machine targets is **MVS 3.8J Turnkey 5 (TK5)**
from <https://www.prince-webdesign.nl/tk5>. This page lists every device and every setting in
TK5's configuration files, and what RetroCore has for each today.

## Source

| What | Value |
|------|-------|
| Web page | <https://www.prince-webdesign.nl/tk5> (read 2026-12-02): "MVS Turnkey 5 Update 6", page dated "Update 2026/11/30". Update 6 is cumulative (includes Updates 1-5). |
| Download | `mvs-tk5.zip`, 468,269,935 bytes, server date 2026-12-01, SHA-256 `8c5e42f6083fb52c8c9b904a12fbc6a70398ced219134318e49157f327112968` (recorded in `SOURCE.txt` beside it). |
| Where it lies | `%USERPROFILE%\OneDrive\Documents\RetroCore\Machines\S370\Downloads\prince-webdesign.nl\` (only `conf\` and `dasd\` are unpacked there). |
| Manual | `TK5-Introduction-and-User-Manual.pdf` from the same site: chapter 9 "DASD volumes" (page 37) and chapter 11 "Running the TK5 environment" (pages 41-43). |
| Files read | TK5's configuration files `conf/tk5.cnf` and everything it includes (`tk5_default.cnf`, `tk5_specific02.cnf`, `tk5_updates.cnf` + `tk5_updates/01-10`, `intcons.cnf`, `extcons.cnf`, `cbt_dasd.cnf`, `source_dasd.cnf`, `local.cnf` + `local_conf/01-10`, `local_conf/tcpnje`), and the start scripts `mvs.bat`, `mvs_ipl`, `scripts/ipl.rc`, `scripts/tk5.rc`, `scripts/SCR101A_*`, `scripts/SCR00010A`, `scripts/tk5_updates/*`, `unattended/mode`. Every line was read in order. |

The configuration files belong to another emulator. They are read here as data only.

### How the configuration is put together

`tk5.cnf` is the main file. Values written `${NAME:=default}` are taken from an environment
variable or a `local_conf/tk5.parm` file sourced by the start script, else the default shown.
The files it pulls in, in order:

1. `cbt_dasd.cnf`, `source_dasd.cnf`: comments only (place holders for the optional CBT and
   source volumes from `srccbt.zip`).
2. Consoles: `conf/${TK5CONS:=intcons}.cnf`, so `intcons.cnf` unless TK5CONS says `extcons`.
3. Optional devices: `conf/tk5_${REP101A:=default}${CMD101A}.cnf`, so `tk5_default.cnf`; with
   `REP101A=specific` the start script sets `CMD101A=02` and it becomes `tk5_specific02.cnf`
   (the "minimal configuration", manual page 41).
4. `tk5_updates.cnf`: includes `tk5_updates/01` to `10`; 01-03 hold settings, 04-10 are
   "reserved for future use".
5. `local.cnf` (unless LOCALCNF is set otherwise): includes `local_conf/tcpnje` (every device
   line commented out) and `local_conf/01` to `10` (all "reserved for future use").

## Devices

Status words: **modeled** = a RetroCore package does it and the S/370 machine's device list
(`S370DeviceRegistry`) can name it; **missing** = nothing yet.

### DASD (disks) - `tk5.cnf`

All 15 image files are present in the download's `dasd/` folder. Volume names are from manual
Figure 16.

| Address | Type | Volume | What it is | Settings | Status |
|---------|------|--------|------------|----------|--------|
| 390 | 3390 | TK5RES | System residence, the IPL volume | `dasd/tk5res.390`, control unit 3990 | modeled |
| 391 | 3390 | TK5CAT | Master catalog | `dasd/tk5cat.391`, cu 3990 | modeled |
| 392 | 3390 | TK5DLB | Distribution libraries (not needed to IPL, manual page 31) | `dasd/tk5dlb.392`, cu 3990 | modeled |
| 380 | 3380 | INT001 | INTERCOMM volume | `dasd/int001.380`, cu 3880 | modeled |
| 190 | 3390 | TSO001 | TSO user data sets 1 | `dasd/tso001.190`, cu 3990 | modeled |
| 191 | 3390 | TSO002 | TSO user data sets 2 | `dasd/tso002.191`, cu 3990 | modeled |
| 192 | 3390 | TSO003 | TSO user data sets 3 | `dasd/tso003.192`, cu 3990 | modeled |
| 248 | 3350 | PAGE00 | Paging volume | `dasd/page00.248`, cu 3830 | modeled (`3350-3830`, note 1) |
| 249 | 3350 | SPOOL0 | JES2 spool | `dasd/spool0.249`, cu 3830 | modeled (`3350-3830`, note 1) |
| 290 | 3390 | WORK01 | Temporary data sets 1 | `dasd/work01.290`, cu 3990 | modeled |
| 291 | 3390 | WORK02 | Temporary data sets 2 | `dasd/work02.291`, cu 3990 | modeled |
| 292 | 3390 | WORK03 | Temporary data sets 3 | `dasd/work03.292`, cu 3990 | modeled |
| 293 | 3390 | WORK04 | Temporary data sets 4 | `dasd/work04.293`, cu 3990 | modeled |
| 298 | 3390 | TK5001 | Package volume 1 | `dasd/tk5001.298`, cu 3990 | modeled |
| 299 | 3390 | TK5002 | Package volume 2 | `dasd/tk5002.299`, cu 3990 | modeled |

Note 1: TK5 puts its 3350s behind a **3830** control unit. The device list type `3350-3830` is a
3350 on a 3830 Model 2 (Machines.S370 README, "Devices").

The image files are compressed CKD (`CKD_C370`), opened by `RetroIO.Storage.Ckd`.

### Unit record and tape - `tk5.cnf`

| Address | Type | What it is | Settings | Status |
|---------|------|------------|----------|--------|
| 002 | 3211 | Line printer | output to `prt/prt002.txt`, CR LF line ends | modeled (UnitRecord) |
| 00E | 1403 | Line printer (JES2 printer) | `prt/prt00e.txt`, CR LF | modeled (UnitRecord) |
| 00C | 3505 | Card reader, jobs come in over TCP | port `${RDRPORT:=3505}`, socket reader, ASCII cards, long lines cut, end of file after each deck | modeled (UnitRecord) |
| 10C | 3505 | Second card reader over TCP | `localhost:3506`, socket reader, EBCDIC cards, cut, end of file | modeled (UnitRecord) |
| 00D | 3525 | Card punch | `pch/pch00d.txt`, ASCII | modeled (UnitRecord) |
| 480 | 3420 | Tape drive | `*` = no tape mounted | modeled (Tape) |
| 10D | 3525 | Second card punch | `pch/pch10d.txt`, ASCII | modeled (UnitRecord) |
| 00F | 1403 | Line printer | `prt/prt00f.txt`, CR LF | modeled (UnitRecord) |
| 30E | 1403 | Printer used as the hard-copy log | `log/hardcopy.log`, CR LF | modeled (UnitRecord) |

The reader at 00C/10C is fed from a **TCP socket** (a job is sent to a port and arrives as a card
deck): the 3505's deck TCP port on the device list does that.

### Consoles - `intcons.cnf` (used) / `extcons.cnf` (alternative)

| Address | Type | What it is | Settings | Status |
|---------|------|------------|----------|--------|
| 009 | 3215-C | 3215 console printer-keyboard whose keyboard and printer are the emulator's own command window (MVS commands typed with a `/` prefix, manual page 41). The default (`intcons`). | none | modeled (3215; the "command window" form is our console port) |
| 01F | 3215 | 3215 reached over the console TCP port (`extcons` only) | `CONS` | modeled (3215 on the shared serial server) |
| 010 | 3270 | 3270 used as MVS master console (`extcons` only) | `CONS` | modeled (3270) |

`extcons.cnf` also holds commented-out lines for 01F 3215-C, 009 3215, 009 3215-C and 011 3270.
`unattended/mode` in the download says `CONSOLE`, which only changes how the start script runs
the emulator (in a window or in the background); it does not change the device list.

### Local 3270s - `tk5.cnf`

| Address | Type | What it is | Settings | Status |
|---------|------|------------|----------|--------|
| 0C0-0C6 | 3270 | 7 display stations for VTAM (TSO logons; the manual's ETPS section names 0C0 as its default terminal, as a 3270 model 4) | none | modeled (3270) |
| 0C7 | 3287 | 3270 printer on the local 3274 | none | modeled (3287) |
| 3C0-3C7 | 3270 | 8 display stations for TCAM | `TCAM` (a name that lets a TN3270 client ask for a TCAM station) | modeled (3270, group `TCAM`) |

A TN3270 client connects to port 3270 (`CNSLPORT`) and gets the first free station
(manual page 42). Our shared serial server does the same; its group feature covers `TCAM`.

### Optional devices - `tk5_default.cnf` (used by default)

| Address | Type | What it is | Settings | Status |
|---------|------|------------|----------|--------|
| 610 | CTCT | Channel-to-channel adapter, carried over TCP (for the MVSDDT debugger) | listen 17610, peer 127.0.0.1:18610, buffer 1024 | modeled (3088) |
| 611 | CTCT | Second CTC for MVSDDT | listen 17611, peer 127.0.0.1:18611, 1024 | modeled (3088) |
| 660 | 3705 | Communications controller running NCP for VTAM | lport 37051, local NCP N07, remote N08, unit size 252, ack speed 1000 | modeled (3705; TK5 runs with mode `ncp-hle`) |
| 661 | 3705 | NCP for VTAM | lport 37052, N10/N11, idblk 017, idnum 00018, subareas 10/11, 252, 1000 | modeled (3705; TK5 runs with mode `ncp-hle`) |
| 662 | 3705 | NCP for VTAM | lport 37053, N12/N13, idblk 017, idnum 00019, subareas 12/13, 252, 1000 | modeled (3705; TK5 runs with mode `ncp-hle`) |
| 663 | 3705 | NCP for VTAM | lport 37054, N14/N15, idblk 017, idnum 0001a, subareas 14/15, 252, 1000 | modeled (3705; TK5 runs with mode `ncp-hle`) |
| 664 | 3705 | NCP for TCAM | lport 37055, T07/T08, 252 | modeled (3705; TK5 runs with mode `ncp-hle`) |
| 665 | 3705 | NCP for TCAM | lport 37056, T10/T11, idblk 017, idnum 00018, subareas 10/11, 252 | modeled (3705; TK5 runs with mode `ncp-hle`) |
| 666 | 3705 | NCP for TCAM | lport 37057, T12/T13, idblk 017, idnum 00019, subareas 12/13, 252 | modeled (3705; TK5 runs with mode `ncp-hle`) |
| 667 | 3705 | NCP for TCAM | lport 37058, T14/T15, idblk 017, idnum 0001a, subareas 14/15, 252 | modeled (3705; TK5 runs with mode `ncp-hle`) |
| 668 | 3705 | 3705 acting as a 3791L cluster controller | 3791 mode, lport 37911, subarea 3, 252, 1000 | missing |
| 669 | 3705 | 3791L | lport 37912, subarea 3, 252, 1000 | missing |
| 66A | 3705 | 3791L | lport 37913, subarea 3, 252, 1000 | missing |
| 66B | 3705 | 3791L | lport 37914, subarea 3, 252, 1000 | missing |
| 670-673 | 2703 | 4 remote job entry (RJE) lines, binary synchronous | dial in, lport 37801-37804, BSC line control | modeled (2703) |
| 680-683 | 2703 | 4 teletype (TWX, 3335) lines | dial in, lport 33351-33354, telegraph type 2, upper-case translate, terminal tty, skip 88C9DF | modeled (2703) |
| 688-68B | 2703 | 4 IBM 2741 typewriter lines, correspondence code | dial in, lport 27411-27414, IBM type 1 line control, term 2741, skip 5EDE, code corr | modeled (2703) |
| 68C-68F | 2703 | 4 IBM 2741 lines, EBCD (paper tape) code | dial in, lport 27415-27418, IBM type 1, term 2741, skip 5EDE, code ebcd | modeled (2703) |

`tk5_specific02.cnf` (the minimal configuration) holds only the two CTCs and the four RJE 2703
lines above, with the same values. With it the start script answers IEA101A with
`R 00,CMD=02`, and TCAM, MF1, JRP, SNASOL and the NCPs do not start (manual page 41).

`local_conf/tcpnje`: 8 lines for addresses 090-097 (NJE over TCP, device `tcpnje`/2703), all
commented out. Not part of the running system unless a user turns them on.

### Count

Default configuration: **71 device addresses** - 15 DASD, 9 unit record and tape, 1 console
(009), 16 local 3270-type (15 displays, 1 printer), 2 CTC, 12 3705, 16 2703.

| Status | Devices |
|--------|---------|
| Modeled | every device above except the four 3791L clusters |
| Missing | 3705 as a 3791L cluster controller x 4 (668-66B) |

## Settings that are not devices

| Setting (file) | TK5 value | What it means | What RetroCore has |
|----------------|-----------|---------------|--------------------|
| CPUSERIAL (tk5.cnf) | 000611 | CPU serial number STORE CPU ID gives | `cpu-id` setting (decimal 0-16777215; 000611 is read as hex here, so 0x000611 = 1553, not verified how TK5 means it) |
| CPUMODEL | 3033 | Model number STORE CPU ID gives | `model` setting has 3033 |
| MAINSIZE | 16 (MB) | Main storage | `storage` setting, default 16384 KB |
| XPNDSIZE | 0 | No expanded storage | nothing needed (we have none) |
| NUMCPU / MAXCPU | 1 / 1 | One CPU | one CPU (multiprocessing code exists in the CPU, one CPU in the machine) |
| ARCHLVL | S/370 | System/370 mode | `s370-generic` machine |
| TZOFFSET | +0000 | Time zone offset added to the time-of-day clock | `time-zone` setting (`+HHMM`/`-HHMM`) |
| TIMERINT (tk5_updates/01) | 10000 microseconds | How often the emulator updates its timers (an emulator tuning value, not hardware) | not needed as such; the interval timer, CPU timer and clock comparator run (setting `clock`) |
| facility enable HERC_370_EXTENSION (tk5_updates/03) | on | Lets an S/370-mode CPU run some newer (ESA/390) instructions; not IBM S/370 hardware | `extension-general` setting, off by default (also BAS and BASR, which TK5's nucleus uses) |
| facility enable 017_MSA, 076_MSA_EXTENSION_3, 077_MSA_EXTENSION_4, HERC_MSA_EXTENSION_1, HERC_MSA_EXTENSION_2 | on | Message-security (crypto) instructions; the HERC_ ones are inventions of the other emulator | not built (no crypto); `extension-hexfloat` and `extension-binaryfloat` are the other groups |
| facility enable HERC_TCPIP_EXTENSION, HERC_TCPIP_PROB_STATE | on | An invented instruction that gives the guest TCP/IP sockets on the host (used by TK5's TCP/IP programs such as FTPD/HTTPD, not verified which use it) | `host-tcpip` setting (`off`, `supervisor`, `problem`) |
| DIAG8CMD | ENABLE ECHO | DIAGNOSE X'08' lets the guest send commands to the emulator itself | `diagnose8` and `diagnose8-command` settings |
| CNSLPORT | 3270 | TCP port for TN3270 clients (and 3215 `CONS`) | shared serial server port (`console.mux <port>`) |
| HTTP PORT / ROOT / START | 8038, `hercules/httproot`, start | The emulator's own web control page | host-only; nothing needed |
| MSGLEVEL -EMSGLOC, OSTAILOR QUIET, `${EXPLICIT_LOG}` | | Emulator message and logging options | host-only |
| cckd gcint=10, fsync=0 (tk5_updates/02) | | Compressed disk image housekeeping | host-only (RetroIO.Storage.Ckd's business) |
| `${S37X}`, `${DYNCRYPT}` (tk5_updates/02) | `#` (off) | Optional emulator add-on modules, not loaded by default | nothing needed |
| Code page | not set in any file read | | 3215 uses code page 037; no TK5 value to match |
| IPL address (scripts/ipl.rc) | `ipl 390` | IPL from TK5RES (ipl.rc: "IPL address changed to 390", 2023/05/25) | `ipl-device` setting and the load key (README "Initial program load") |
| Load parameter | none given | `ipl 390` has no load parameter | none needed (GA22-7000-4 has no load parameter) |
| Operator replies (scripts/ipl.rc, SCR101A_*) | IEA101A answered with an empty reply (default) or `R 00,CMD=02` (minimal); `D T` after message HHC00010A | Done by the emulator's script engine watching console messages | `console.auto-reply` (Machines.S370 README, "Unattended MVS IPL") |
| Start scripts `tk5.rc`, `tk5_updates.rc`, `local.rc` | | Show the TK5 logo; run `scripts/tk5_updates/01-10` (comments only) and `local_scripts/01-10` (comments only) | nothing needed |
| TSO users (manual page 42) | HERC01/HERC02 password CUL8TR, HERC03/HERC04 PASS4U, IBMUSER IBMPASS | Guest data, not configuration | nothing needed; useful for a logon test |

## What is still missing

Everything needed to IPL TK5 and log on to TSO is built: IPL from a device, the disks, the clocks
and timers (with `time-zone` for TZOFFSET), the 3215 console with `console.auto-reply`, the 3270
stations over TN3270, JES2's spool and paging volumes, the unit record devices, the 3287, the 3705
(mode `ncp-hle` for TK5), the 2703 lines, the CTC, the 3420 tape, the extra instruction groups
(`extension-*` settings), host TCP/IP and DIAGNOSE 8. Not built: crypto (message security)
instructions, and:

- NJE over TCP (090-097): commented out in TK5, not on the device list.
- The 3791L cluster controllers at 668-66B (3705 plan, phase 10).

The manuals each device was built from are listed in its package README.
