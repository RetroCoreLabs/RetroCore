# RetroCore.Machines.S370

**First start:** [the machine's help](src/Help/S370/about.md). In the program: `machine.help s370-generic`.

Generic IBM System/360 and System/370 machines for RetroCore: main storage (16 MB by default) and the
`RetroCore.CPU.S370` CPU, with the `RetroCore.Buses.S370Channel` channel subsystem and the devices
of a configurable device list. An address with no device answers "not operational" (condition
code 3).

| Machine id     | What it is                                    |
|----------------|-----------------------------------------------|
| `s360-generic` | System/360 instruction set, 16 MB storage, one 3215 console at 009 by default |
| `s370-generic` | System/370 instruction set, 16 MB storage, one 3215 console at 009 by default |

A map of the machine, its channels and devices, with photos and the source file of each device, and the
paths from a 3270 screen to MVS (local, and through a 3705 and a remote 3274 to the TSO logon):
[docs/s370-map.html](docs/s370-map.html).

## Target MVS system: TK5

The MVS system this machine targets is MVS 3.8J Turnkey 5 (TK5) from
<https://www.prince-webdesign.nl/tk5>. Its devices and settings, and which of them RetroCore
models: `src/docs/architecture/s370-tk5-requirements.md`.

### Installing TK5

`scripts/install-tk5.ps1` (PowerShell 7) installs TK5 from its zip, for this and later TK5 releases:

```
pwsh scripts/install-tk5.ps1                                  # download the official zip and install it
pwsh scripts/install-tk5.ps1 -Source <path to mvs-tk5.zip>    # install from a zip already on disk
pwsh scripts/install-tk5.ps1 -RunCopy tk5-new                 # also make a copy to boot, Media\tk5-new
```

It works in the S/370 machine folder (`%USERPROFILE%\OneDrive\Documents\RetroCore\Machines\S370`,
or `-MachineFolder`). The zip is kept in `Downloads\prince-webdesign.nl`; the disk volumes (`dasd`),
`conf`, `scripts`, `herclogo.txt` and the `README_*.txt` files go into
`Downloads\prince-webdesign.nl\mvs-tk5`, byte for byte as in the zip, which is where the S/370 tests
read them. The Hercules program files are not unpacked. Beside them it writes `SOURCE.txt` (where
the zip came from, the date, its SHA-256 and the TK5 update level, read from `herclogo.txt`) and
`SHA256SUMS.txt`; every file is checked against its zip entry after the unpack.

An existing install is never replaced without `-Force`. MVS writes to its disks, so a run is booted
from a copy: `-RunCopy <name>` copies the volumes and `herclogo.txt` into a NEW folder
`Media\<name>` and writes `tk5-start.cli` there (the device list, the IEA101A/IEA305A auto-replies,
the load key and the TN3270 port, `-TerminalPort`, default 3271). Start it with
`retrocore-cli --script <folder>\tk5-start.cli`. `Media\tk5-run` is never touched. With
`herclogo.txt` beside `tk5res.390` the greeting setting `tn3270-greeting-file=auto` finds it.

What TK5's jobs need in the device list (measured 2026-12-03, `s370-3705-2703-plan.md` section 1.2a):

- Job TP (TCAM) allocates 664-667, 3C0-3C7, 680-683 and 688-68F; every one must be in the device list
  or TP stops with a JCL error (`IEF371I` for a missing 3705, `IEF244I`/`IEF247I ... OFFLINE` for a
  missing 3270): `3705:664:II:128:*` to `667`, `3270:3C0:shared:2:127.0.0.1:TCAM` to `3C7`,
  `2703:680:tty:4`, `2703:688:2741c:4`, `2703:68C:2741e:4`. JES2's RJE lines want `2703:670:bsc:4`.
- The operator script activates the TCAM 3705s (`F TP,ACTIV=T07`); without a ROS file they answer
  condition code 3 and TCAM says `IED416I 3705 T07 IPL REQUIRED - ACTIVATE ABORTED`. With IBM's ROS
  (`3705:664:II:128:3705-ROS-CA23/3705-ros-ca23.bin`) they answer "not initialized" and TCAM says
  `IED142I 664 IPL REQUIRED FOR 3705` and the same IED416I: TK5 has no real NCP and its loader is a stand-in. The rest of TP
  runs: its 2703 lines are enabled and wait for a caller.
- VTAM's local 3270s are 0C0-0C6 with a 3287 at 0C7, and the operator script varies tape 480 online.
- A TN3270 client that connects to 0C0-0C6 (or TCAM's 3C0-3C7) after VTAM has started sees the
  greeting screen (RetroCore's lines and TK5's picture, settings `tn3270-greeting` and
  `tn3270-greeting-file`; before 2026-12-07 an empty screen): press ENTER and VTAM writes its logon screen (TCAM asks `IKJ54012A ENTER LOGON -`). TK5's
  VTAM writes again on the Attention of the key, not on the Device End the display gives when the
  client connects (measured 2026-12-03; `LOGON HERC01` then reaches TSO). The TK5 picture on the
  greeting screen is not written by MVS: RetroCore shows the file `herclogo.txt` from the TK5
  folder when a client connects (settings `tn3270-greeting`, `tn3270-greeting-file`).
- `IST025I BLDL FAILED FOR IEDIAE IN VTAMLIB` (and IEDIAK) is TK5's own: the modules are not on its
  disks, and TK5's own log shows the same lines. Nothing to configure.

## Running a program

A program is a raw storage image (`.core` or `.bin`) that starts at address 0. Loading it copies
it into storage and takes the PSW from the doubleword at address 0 - the way an initial program
load ends on the real machine. The machine does not start by itself.

- retrocore-cli: `retrocore-cli --machine s370-generic --dap`, then `machine.load <file>.core`.
- RetroCore window app: pick the machine, drop the `.core` file on the window.

A program normally ends by loading a wait PSW; the machine then stops in the wait state and
the debugger shows the PSW. A wait PSW that leaves I/O interruptions enabled
idles until a device interrupts, as on the real machine. Anything not built yet stops the CPU
with a message naming it.

## Devices

The device list is the settings `device0` to `device127` (the Cards page of the settings window shows `device0` to `device15`; a script or `--args` gives the rest). Each
position is a dropdown of device types, with one field per value the type needs; the text form
is `TYPE:ADDRESS[:VALUES]`:

| Type | Values after the address | What it is |
|------|--------------------------|------------|
| `3215`, `3210`, `1052` | none | Console printer-keyboard (`RetroCore.Devices.S370.Console`). It is a console port of the machine (named like `3215-009`), so the cli and the window app attach to it like a serial port. With `console-connection=shared` it is offered by the machine's shared serial server instead. |
| `3270` | none, or connection, model 2-5, where an own server listens[, group] | 3278 display station on a local 3274 (`RetroCore.Devices.S370.Display3270`). `3270:0C0` (the default form since 2026-12-02): model 2 on the machine's shared serial server, where a TN3270 client reaches it on the same port as the serial menu (`console.mux`). Connection `shared` or a TCP port; group 1-8 letters and digits or `-` for none (`3270:0C0:shared:2:127.0.0.1:TSO`; a client asks for it as `IBM-3278-2@TSO`, or for the station as `IBM-3278-2@0C0`). With a TCP port (`3270:0C0:3270:2:all`, 0 = any free one) it has its own TN3270 server, listening where the fourth value says: `all` (every network card, the default since 2026-12-10), `local` (this computer only), a network card's name as Windows shows it (`Ethernet`, `Wi-Fi`: its IPv4 addresses) or an IPv4 address; which starts the first time the machine runs and stops when the machine is closed; a port that cannot be listened on is reported in the machine's `Problems` list and no other port is tried. |
| `3330`, `3350`, `3380`, `3390`, `3330-11`, `3340-35`, `3340-70`, `3375`, `2314`, `2311`, `3350-3830` | image file, then optionally `ro` | Count-key-data disk drive (`RetroCore.Devices.S370.Dasd`) with a CKD image file (`RetroIO.Storage.Ckd`): `3350:190:mvsres.350`, `3390:1A0:tk5res.390:ro`. A relative path is taken from the machine's media folder (`Machines/S370/Media`); `%MACHINE_MEDIA%` and the other .ini names may be used; a full path with a drive letter works. A missing file is refused when the setting is read, an image of another device type when the list is applied. `ro` is the write inhibit switch: a write is command reject on the 3330, 3330-11, 3350 and 3350-3830, and equipment check with write inhibited on the others (reference behaviour, no IBM source found). Mounting raises the drive's not-ready-to-ready status once. Control units: 3830 Model 1 for the 3330; 3880 for the 3330-11, 3340, 3350, 3375 and 3380; 3990 for the 3390; 2841 for the 2311; the 2314's own; `3350-3830` is a 3350 on a 3830 Model 2 (what TK5 and Hercules configurations call `3350 cu=3830`). The 2311 and 2314 (and the 3330 on its 3830-1) have no Sense ID and answer it with command reject. |
| `3420` | image (`*` = no tape), `rw`/`ro`, model 3-8 (default 8), control name (default `-`) | Magnetic tape unit on a 3803 (`RetroCore.Devices.S370.Tape`), AWS or HET image: `3420:480`, `3420:480:work.aws:ro:6`. `ro` = a reel without a write enable ring. No tape = not ready. Units whose entries give the same control name share one 3803 (`3420:480:*:rw:8:A` and `3420:481:*:rw:8:A`): at most eight, all on one channel; `-` is a 3803 of the unit's own. |
| `2401` | image, `rw`/`ro`, model, control name, control model, control features | Magnetic tape unit on a 2803 or 2804 (A22-6866-4), device type X'2401': `2401:180`, `2401:180:old.aws:ro:3:-:2803-1`. Model `1`-`6` (default `6`), `4D`-`6D` with dual density, `1S`-`3S` seven-track. Control model `2803-1`, `2803-2` (default), `2804-1`, `2804-2`; a Model 1 control takes Models 1-3 only. Features `none` (default), `7track`, `7track+conv`; a seven-track unit needs `7track`. The control name works as for the 3420; units sharing a control must name the same control model and features. A 2804's second channel interface is not offered. |
| `2540R`, `3505` | deck file (`*` = empty hopper), `text`/`binary`; 3505 also deck TCP port (`none` or 0-65535), listen address (IPv4), model B1/B2 (default B2) | Card readers (`RetroCore.Devices.S370.UnitRecord`). A deck file is put in the hopper with the end-of-file and start keys pressed when the machine first runs. The 3505's port takes one deck per connection (`S370CardReaderSocket`), opens at the first run, and a port in use goes to `Problems`: `3505:00C:*:text:3505`. |
| `2540P`, `3525` | output file (`*` = none), `text`/`binary`; 3525 also model P1-P3 (default P3) | Card punches. With a file the punch gets 1,000,000 blank cards (a chosen number) and its start key is pressed when the machine first runs; without one it stays not ready. |
| `1403`, `3211` | output file (`*` = none); 1403 also model 2, 3, N1 or 7 (default N1); then TCP port (`none` = default) and listen address (default 127.0.0.1) | Printers. With a file and no port the start key is pressed when the list is applied; without either the printer is not ready. With a port the paper also goes to one TCP client, as a Hercules `sockdev` printer: ready while a client is connected, intervention required while none is; code page 437 text, LF per line, CR before an overprint, FF for a new form. Example: `1403:00E:*:N1:1403`. RetroTerm's "Line printer" connection is such a client. |
| `3287` | output file (`*` = none), `shared`/`none`, group (`-` = none), TN3270E `on`/`off`, partner display address (`-` = none) | 3287 printer on the local 3274 (`RetroCore.Devices.S370.Display3270`): printouts added to the file; with `shared` (the default) it is offered on the machine's shared serial server to TN3270 printer clients. `3287:0C7:prt0c7.txt`. |
| `3088` | side `X`/`Y`, `listen`/`connect`, host, port, `normal`/`high` (X side only) | Channel-to-channel adapter, one side (`RetroCore.Devices.S370.Ctc`), linked to another emulator over TCP: `3088:610:X:listen:127.0.0.1:17610`, `3088:610:Y:connect:localhost:17610`. The link starts at the first run, stops when the machine is closed. |
| `3705` | model `I`, `II` (default, models E-H) or `II-J` (models J-L), storage in K (default 128), read-only storage file (`*` = none, the default), line file (`*` = none, the default) | 3705 communications controller with a type 2 channel adapter and, with a line file, a type 2 scanner (`RetroCore.Devices.S370.Comm3705`): `3705:660:II:128:*`. The file is the 512 bytes of the bootstrap read-only storage, which you supply; none comes with RetroCore. A relative path is taken from the machine's ROMs folder (`Machines/S370/ROMs`): `3705:660:II:128:3705-ROS-CA23/3705-ros-ca23.bin` for IBM's image for the type 2 channel adapter (where it comes from: README of `RetroCore.Devices.S370.Comm3705`). Without it the 3705 stops while loading, gives condition code 3 and the machine reports the problem. Keys `load`, `interrupt`, `enable`, `disable` with `s370.button 660`; `s370.3705-status 660` shows its lights. Line file: `3705:660:II:128:*:lines.txt`, its form in the README of `RetroCore.Devices.S370.CommLines`; `s370.line-status 660` shows the lines. A line with `station=tcp` listens on its port, or with `call=HOST:PORT` calls its far end (two machines: one listens, one calls). A line with `station=hdlc` sends an SDLC line's frames as byte-stuffed HDLC frames over TCP (the stream of nd100x `--hdlc` and the HDLC gateway), listening or calling the same way. A line with `station=3274 lus=N` has an SNA 3274 with N displays, each offered on the shared 3270 server as `<3705>-<line>-<LU>` (`660-020-02`). |
| `2703` | terminals `tty` (default), `2741c`, `2741e` or `bsc` (binary synchronous), lines 1-8 (default 8; 1-4 for `bsc`, default 4), telnet port of the first line - for `bsc` the TCP port of its line end - (`-` = none, the default; `0` = free ports), listen address (default 127.0.0.1), speed in bits a second (`0` = 2400 for bsc, 110 for tty, 134.5 for 2741), `switched` (default) or `leased`, for `bsc` `listen` (default) or `call` | 2703 transmission control, one line set (`RetroCore.Devices.S370.Tcu2703`): one device address per line from the entry's address on, so `2703:020:tty:8:33320` takes 020-027 and line n listens for telnet on port 33320 + n. The telnet connection is the caller: Enable on a switched line ends when somebody is connected, Disable hangs up. A `bsc` line's far end is a TCP line end (`TcpLineStation` of `RetroCore.Devices.S370.CommLines`): another program connects and exchanges records (type, two length bytes, payload: 1 hello, 2 request to send, 3 bits low-order bit first); the connection is the call. `2703:670:bsc:4:37670:127.0.0.1:2400:leased` gives lines 670-673 on ports 37670-37673; with `call` as the last value the line ends call the far end instead, LISTEN being its host (a name or an address) and PORT its port, and call again every second while it is not there - so `2703:670:bsc:4:37670:othermachine:2400:leased:call` links them to the first machine's lines. `s370.line-status 020` shows the lines. What the manuals leave open, or what is not built, is refused or ended on that one line (Command Reject at selection, Equipment Check after it), named once per line in the problem list, and is in `Nuget/BUGS.md`, rows `IBM 2703`. |

Device files: a relative path is taken from the machine's media folder (`Machines/S370/Media`), `%MACHINE_MEDIA%` and the other .ini names may be used. A file a device reads must exist; an output file's folder must exist, and the file is made (or emptied) when the list is applied. A 3270 entry takes TN3270E `on`/`off` as a sixth value (`3270:0C0:shared:2:127.0.0.1:-:on`, off by default); on its own TCP server the TN3270E device name is the station's address. Every device with timing is on the machine's device scheduler and is taken off it, and its files and ports closed, when the list changes or the machine is disposed.

The address is three hex digits: channel, then device (`009` is device 09 on channel 0). A
channel is installed for every channel a device uses; `channel0` to `channel15` set its type,
`byte-multiplexer` (a chosen default) or `block-multiplexer` (System/370 only). Two devices at one
address are refused. Types are looked up by name in the machine's `DeviceTypes` registry; a type
registered there at run time works in an argument or .ini line but is not in the dropdown.

The default list is one 3215 at 009 - a chosen default (the console manuals give 009 and 01F as
usual console addresses). No 3270 is in the default list, so the machine opens no network port
unless asked. A shared 3270 opens none either: the shared serial server opens one port for
everything when started (`console.mux <port>`), and turns its 3270 mode on by itself when the
machine shares a 3270 (design: `src/docs/architecture/serial-port-shared-server-design.md`,
"3270 terminals").

In an .ini script or on the command line:
`machine.start s370-generic --args "--device1=3270:0C0 --console-connection=shared"`. `machine.options` lists
every setting with its help text.

Operator keys (machine methods, call on the machine thread): `PressLoadKey()`, `PressStartKey()`
(leave the stopped state), `PressStoreStatusKey()` (store status, only when stopped; not on a
System/360), `PressInterruptKey()` (external interruption), `PressRestartKey()` (restart
interruption, System/370 only) and `PressRequestKey(address)` (attention from the console at that
address). The same keys are host commands in retrocore-cli and the window app while an S/360 or
S/370 is attached: `s370.load`, `s370.start`, `s370.store-status`, `s370.interrupt`,
`s370.restart`, `s370.request 009`.

Device commands while the machine runs (same hosts, run on the machine thread; they do not change
the device list setting, so applying the list again builds the devices as written there):

| Command | What it does |
|---|---|
| `s370.tape-mount 480 work.aws [rw\|ro]` | Load a reel on the 3420 at 480 (`ro` = no write enable ring). Refused while a tape is mounted or moving. |
| `s370.tape-unmount 480` | Remove the reel; the unit becomes not ready. |
| `s370.disk-mount 190 work.350 [rw\|ro]` | Mount a CKD volume on the disk drive at 190 (device type must match; `ro` on 3330/3350 only). Refused while a volume is mounted or the drive is busy. |
| `s370.disk-unmount 190` | Take the volume off; the drive becomes not ready. |
| `s370.deck 00C job.txt [text\|binary]` | Put a deck in the reader's hopper, behind the cards there. No key is pressed. |
| `s370.button 00C` | List the keys on the device at 00C. |
| `s370.button 00C eof` | End-of-file key of a card reader. |
| `s370.button 00C ready` | Start key of a card reader, card punch or 1403/3211 printer. |
| `s370.button 00C not-ready` | Stop key of the same devices. |
| `s370.button 009 request` | REQUEST key of a console printer-keyboard. |

Machine methods behind them: `MountTape`, `UnmountTape`, `MountDisk`, `UnmountDisk`, `LoadDeck`,
`PressEndOfFileKey`, `PressDeviceStartKey`, `PressDeviceStopKey`; `DeviceKeys(address)` describes a
device's keys with the shared `OperatorKey` type, and `s370.button` lists and presses those.

Problems a host service meets on its own thread (a deck the 3505 port refuses, a CTC link
problem) are posted (`PostProblem`, any thread) and moved to `Problems` on the machine thread at
the start of every `Run` (`ApplyPostedProblems`). Services that report them implement
`IS370ProblemSource`.

In the window app the drawn operator panel is the Display tab and the console at 009 has a tab of
its own; both can be dragged out and docked back. retrocore-cli shows the console and prints the
panel with `panel.show`.

![The drawn System/370 panel](docs/images/s370-panel.png)

`panel=360-50` and `panel=360-65` draw the originals; float the Display tab or enlarge the window to
read their small print.

![The drawn Model 50 panel, running](docs/images/s360-50-panel.png)

![The drawn Model 65 panel, running](docs/images/s360-65-panel.png)

Lamps show the machine's real state; a lamp whose source is not emulated (microcode, parity, checks)
stays dark (`src/docs/architecture/s370-operator-panels-research.md` 8.2).

The machine keys and the load lamp are also on the shared operator panel (`IOperatorPanelMachine`,
see `src/docs/architecture/operator-panel.md`): the window app shows them
on the drawn panel in the Display tab (View / Operator Panel brings it to the front; the toolbar
shows no keys or lamps for this machine unless its setting `toolbar-panel` is `usual`; in an .ini
script: `machine.start s370-generic --args "--toolbar-panel=usual"`). A key or switch that has no effect now is dimmed and its
tooltip says why; POWER OFF switches the machine off. The console keys (REQUEST, END, CANCEL,
READY, NOT READY) are under each console's terminal tab (not in Display), and in
both hosts as `console.key 3215-009 [key]`. Both hosts offer `panel.keys` and
`panel.press <key> [argument]` (keys `load`, `start`, `stop`, `store-status`, `interrupt`, `restart`,
`request <address>`). The `s370.*` key commands run the same panel keys.

## 3705 in NCP high-level emulation mode (ncp-hle)

A 3705 entry can name mode `ncp-hle` instead of the default `real`: a **high-level emulation of
NCP**, allowed for NCP only. No 3705 program runs; the controller answers TK5's
VTAM and TCAM as the already loaded NCPs they expect. The values after the mode are the local NCP's
name, the remote NCP's name, their subareas, the terminal number (IDNUM, hex) of the switched 3274 that
dials in, its displays (1-32) and MAXSUBA (default 31). For TK5:

```
3705:660:II:128:*:*:ncp-hle:N07:N08:7:8:00017:4
3705:661:II:128:*:*:ncp-hle:N10:N11:10:11:00018:4
3705:664:II:128:*:*:ncp-hle:T07:T08:7:8:00017:4
```

A TN3270 client reaches the 3274's displays through the shared 3270 server as
`IBM-3278-2@NCP660`. TK5's logon screen comes up there, and LOGON HERC01 with its password reaches
the TSO welcome (the 3274 answers TSO's query out of turn, a departure from IBM's 3274 manual, chosen on purpose; CommLines README). What is proven and what is open: Comm3705 README.

## Initial program load (the load key)

`ipl-device` is the load-unit-address switches (three hex digits), `ipl-clear` the
enable-system-clear key. `PressLoadKey()` (machine method, machine thread; host command `s370.load`)
does the reset (system-clear or initial program reset: initial CPU reset, then I/O system reset,
which signals system reset to every device) and turns the load indicator on. The channels then
run the IPL I/O operation in machine time while `Run` is called (the CPU executes nothing
meanwhile): the implied read of 24 bytes to location 0, chaining on to the CCWs at 8 and 16.
When it ends without exceptional conditions the PSW is loaded from 0, the I/O address is stored
(2-3 for a BC-mode PSW, 185-187 for an EC-mode PSW) and the load indicator goes off
(GA22-7000-4 page 54). Otherwise the CPU idles with the load indicator on and the address is not
stored (page 55): no device at the address, any status other than channel end, device end and
status modifier, any channel condition (incorrect length, program check, ...), or a PSW format
error. `LoadFailure` says which. GA22-7000-4 has no load parameter.

## Log: following a boot

Each part of the emulator can write lines to the shared emulator log (the same one every machine
uses: `log.dest`, `log.file`, `log.level`, and View - Log Messages in the window app). All parts
are off at start and cost nothing while off. Switch them with `s370.log` in retrocore-cli, the
window app's console or an .ini line; it works before `machine.start`, so power-on is logged too:

```
log.dest file
log.file --path=s370-boot.log
s370.log machine,channel,dasd on
machine.start s370-generic --args "--ipl-device=390 --device1=3390:390:tk5res.390"
```

Problems (a load that did not complete, a device that cannot listen, options the machine refuses) are
written to the log whether a part is on or not. A program interruption that repeats unchanged is one
line and then a count at 10, 100, 1000 ... repeats and when the run ends.

`s370.log` alone shows which parts are on; `s370.log all off` stops them. Every line starts with
its part in brackets, which the log window shows as the category. The lines are written at level
Information, so a `log.level` above that hides them.

| Part | Tag | What it writes |
|---|---|---|
| `machine` | `[S370 Machine]` | power-on, reset, load key (device, reset kind), IPL started, IPL complete with the PSW loaded or why it did not complete, operator keys, why the machine runs no instructions (CPU stopped, load not complete) and why it stops (CPU wait or halt with its reason) |
| `cpu` | `[S370 CPU]` | every interruption (class, code with the program-check name, ILC, old PSW and where it was stored, new PSW), wait state entered (PSW, enabled channels), stop and start changes with the reason |
| `channel` | `[S370 Channel]` | SIO/SIOF (with the CAW), TIO, CLRIO, HIO, HDV, TCH, STIDC with the condition code; every CCW that takes control (address, command, data address, flags, count, key; first, command chain, data chain, TIC); ending status with residual count; interruption conditions queued; status a device raised on its own; CSW stores; I/O interruptions taken; IPL start and end; I/O system reset; devices attached |
| `dasd` | `[S370 DASD]` | every command at selection and at its end: command name, track (CCHH), the record it is on (CCHHR), status, time, search satisfied or not, end of file, and the sense bytes with their meaning on a unit check |
| `tape` | `[S370 Tape]` | every command at selection and at its end with the block position, tape marks, sense bytes on a unit check |
| `console` | `[S370 Console]` | every command, the text each write printed (a new line shown as `\|`), reads waiting for the operator, the REQUEST key, the sense byte on a unit check |
| `unitrecord` | `[S370 Unit record]` | card readers, punches and printers: every command, end of file, the end-of-file key, sense bytes on a unit check |
| `3270` | `[S370 3270]` | 3270 display stations and 3287 printers: every command, sense byte on a unit check |
| `ctc` | `[S370 CTC]` | channel-to-channel adapters: every command and its status |

The switches are `S370Log` in `RetroCore.CPU.S370`; the command is `S370LogCommandModule`.

### Following a TK5 boot

For a whole MVS boot switch on `machine,cpu,dasd,console` and leave `channel` off. The channel
part writes every TEST I/O, and while the loader waits for a busy disk it polls with TEST I/O
over and over: in the first full TK5 run (2026-12-02, 11.0 million instructions) 5.08 million of
5.24 million lines (308 MB) were `TIO cc=2`. Switch `channel` on only for a short run or a
single channel program.

```
log.dest file
log.file --path=tk5-boot.log
s370.log machine,cpu,dasd,console on
machine.start s370-generic --args "--ipl-device=390 --device1=3390:390:<full path>/tk5res.390 ..."
console.auto-reply add 3215-009 "IEA101A" ""
panel.press load
```

What a good IPL shows, in this order (from that run):

1. `machine`: the load key, IPL started from 390.
2. `dasd`: Read IPL (R1), Read Data (R2, into storage at 3A98), then the loader's own channel
   program: TIC, Seek, Search ID Equal not satisfied and then satisfied at R4, Read Data.
3. `machine`: `IPL complete: PSW 0000000000000080`.
4. Many disk reads while the nucleus loads.
5. `console`: `3215 009 ... printed "IEA101A SPECIFY SYSTEM PARAMETERS FOR RELEASE 03.8 .VS2"`,
   then `cpu`: wait state, enabled for I/O, waiting for the reply.

If the log stops before step 1, the load key never reached the machine. If it stops between 1
and 3, look at the last `dasd` line and its sense bytes. If step 5 is in the log but the message
is not on the screen, the fault is in the window app's display, not in the machine.

Open points from the first run, not yet checked against the manuals:

- Before the load key the CPU is not in the stopped state: after power-on it runs from zeroed
  storage and takes operation exceptions (1,000 in a `Run(1000)`), each with a new PSW of 0.
- 19 unit checks with sense `00 04 ...` (file protected) on multitrack Read Count commands that
  run past the allowed area at CCHH 0003000E and 0004000x. This may be MVS's normal way of
  finding the end of an area.
- One disk line shows a negative time (`Seek ... -752 ns`): a chained command starts at the head
  position, which can be earlier than the current machine time; the channel treats it as 0.

## Unattended MVS IPL: console auto-replies (TK5)

TK5's own start scripts answer MVS's prompts on the 3215 at 009 through Hercules' message
watcher (`scripts/ipl.rc`, `scripts/SCR101A_*`, `scripts/shutdown` in the TK5 zip). The shared
`console.auto-reply` command does the same here (every machine has it; see the Cli.Hosts README).
Put the lines in the machine's startup script to have them at every start:

```
# TK5 default: empty reply to IEA101A (and to IEA305A, which TK5 answers with the same script)
console.auto-reply add 3215-009 "IEA101A" ""
console.auto-reply add 3215-009 "IEA305A" ""
# TK5 minimal set instead (REP101A=specific, CMD101A=02): use this line in place of the IEA101A one
# console.auto-reply add 3215-009 "IEA101A" "R 00,CMD=02"
```

What TK5's scripts type, and when (each after a pause of `IPL_PAUSE`, 4 s of wall time by
default, or 3 s in the shutdown scripts):

| TK5 waits for | TK5 types | Script |
|---|---|---|
| `IEA101A` | empty line (default) or `R 00,CMD=02` | `ipl.rc` -> `SCR101A_default` / `SCR101A_specific02` |
| `IEA305A` | the same as for `IEA101A` | `ipl.rc` -> `SCR101A_*` |
| `HHC00010A` (a Hercules message, not MVS) | `D T` | `ipl.rc` -> `SCR00010A` |
| (no message: after the IPL) | `D T` | `ipl.rc` |
| `HASP099` | `$PJES2` | `shutdown` -> `pjes2` (shutdown only) |
| `HASP085` | `Z EOD` | `shutdown` -> `z_eod` (shutdown only) |
| `IEE334I` | `QUIESCE` | `shutdown` -> `quiesce` (shutdown only) |

The 4-second pause is not needed here: the reply waits in the 3215's input until MVS reads it
(`delay=<ms>` exists for a machine that needs one; the S/370 has the machine clock it needs).
Left out of the block above: the two `D T` lines (not answers to an MVS message; `HHC00010A`
never appears here) and the three shutdown answers, which only belong once a shutdown is
started (TK5's `shutdown` script, run by the user, starts it by typing `F BSPPILOT,SHUTNOW`).
They can be added the same way, one `console.auto-reply add 3215-009 ...` line each.

## Not built yet

See `TODO.md`.

## Settings

| Setting   | Values                                  | What it does |
|-----------|-----------------------------------------|--------------|
| `storage` | 2-16384 KB, a multiple of 2 (default 16384) | Installed main storage; addresses above it give an addressing exception. A change clears storage and the storage keys. |
| `model`   | `generic`, 115 ... 195, 3031-3033, 4331-4381 | Model number STORE CPU ID reports (GA22-7000-4 page 111). Does not change how the CPU behaves. |
| `cpu-id`  | 0-16777215 (default 0)                  | CPU identification number STORE CPU ID reports. |
| `device0`-`device127` | `none` or `TYPE:ADDRESS[:VALUES]` (default `device0=3215:009`) | The device list, see "Devices". |
| `console-connection` | `terminal`, `shared` | What the console printer-keyboards are connected to: a terminal tab, or the machine's shared serial server. |
| `coprocessor-run-behind` | 0 (default) to 1000000 microseconds | How far the 3705 communications controllers may run behind the CPU before they must be brought up to date; at most 32 us each (GA22-6974-4 page 28: a control unit may take up to 32 us in a channel signal sequence, on an interlocked interface, page 8). 0 = exact. A 3705 still runs every one of its cycles in machine time, and every channel call brings it up to date first. Seen differently: its requests and status to the channel, and the moment its data transfers and line events show, up to that much later. Nothing else changes. TK5 with eight 3705s running IBM's ROS: see `s370-3705-2703-plan.md` section 1.2c for the measured speed. `machine.start s370-generic --args "--coprocessor-run-behind=32"` |
| `console-speed` | `instant`, `real` (default `instant`) | How fast the console printer-keyboards print: at once, or at the original's speed (3215: 85 characters a second). |
| `disk-speed` | `instant`, `real` (default `instant`) | How long the disk drives take for a command. `instant`: no machine time; seeks, rotation and transfer cost nothing and the status is the same as with `real`. MVS 3.8J turnkey 5's start-up needs it: its fixed waits assume such disks (with `real` its SNASOL can start before VTAM is ready, BUGS.md). `real`: the drives' own seek, rotation and record times (3350: 16.7 ms a turn, 3390: 14.1 ms). `machine.start s370-generic --args "--disk-speed=real"` |
| `channel0`-`channel15` | `byte-multiplexer`, `block-multiplexer` | Type of a channel that a device is on. |
| `ipl-device` | `none` or 3 hex digits (default `none`) | Device the load key reads the IPL record from. |
| `ipl-clear` | `true`, `false` (default `false`) | Enable-system-clear key: the load key clears storage and keys first. |
| `tn3270-greeting` | `true`, `false` (default `true`) | What a TN3270 client sees on a 3270 when it connects, before the system writes to it: six lines from RetroCore (version and commit with build date, this computer, date and time, server and client addresses, the machine with CPU model and id, device number and terminal type), and TK5's greeting picture below them when `tn3270-greeting-file` finds one; `false` = an empty screen. The system in the machine sees no difference (Device End, an empty device screen). Used at the next connection. `--tn3270-greeting=false` |
| `panel` | `generic` (default), `360-50`, `360-65` | Which operator panel the window app draws and `panel.show` prints: the System/370 controls every model has (GA22-7000-4 pages 243-248), or that System/360 model's panel with its roller lamp rows. `--panel=360-65` |
| `panel-sample` | 0-1000000 (default 1000) | Instructions between two panel lamp samples while a drawn panel is visible; a lamp glows by the share of samples with its bit on. 0 = the value at the end of each run slice. `--panel-sample=1000` |
| `panel-running-address` | `show` (default), `dark` | Lamp rows that showed a microcode register while the real machine ran (Model 50 instruction-address row, Model 65 D register): our instruction address while running, or dark. `--panel-running-address=dark` |
| `tn3270-greeting-file` | `auto` (default), `none` or a file path | The greeting picture: herclogo.txt, the file TK5 ships at the root of its folder (only read). `auto` = herclogo.txt beside the IPL disk image (`ipl-device`) or in the folder above it, as in a TK5 folder (`dasd/tk5res.390`, `herclogo.txt` beside `dasd`). A relative path is taken from the machine's media folder. Its own top lines (emulator version, host) are left out; RetroCore's lines stand there. `--tn3270-greeting-file=C:/tk5/herclogo.txt` |
| `clock` | `machine`, `host` (default `machine`) | What the time-of-day clock, clock comparator, CPU timer and interval timer count on: emulated machine time (stands still while paused) or the computer's real clock. A change keeps every timer value. On a System/360 it sets the interval timer's source. `machine.start s370-generic --args "--clock=host"` |
| `time-zone` | `+HHMM` / `-HHMM`, -2359 to +2359 (default `+0000`) | Offset added to the host's UTC date when the clock starts (TK5's TZOFFSET form). A change starts the clock again from the host date. `--time-zone=+0100` |
| `instructions-per-second` | `full` (default), `limit:1000000` or just a number, 1000-100000000 | How fast the CPU runs. `full`: as fast as the host can, while machine time is real time: the clocks, the timers and the disk (with `disk-speed=real`), tape, printer and console (with `console-speed=real`) delays last as long as on a real machine, and a program gets far more done in them. A CPU in an enabled wait lets the host sleep until the next device or timer event (100 ms at most); a key, a card deck, a TN3270 client or record, a stop or a host command wakes it at once. The host's timer can wake it a few hundred microseconds later than asked, so a timer event in a wait can be seen that much late. Hosts show how fast the CPU goes while it is busy and how much of the time that is (`36.6 MIPS when busy, 84 % busy`; also `machine.speed`). Machine time still stands still while the machine is paused: a time of 250 ms or more between two run slices does not count. The `clock` setting is not changed by it. `machine.speed 50` makes machine time run at half of real time. A number: every instruction takes 1/number of a second of machine time; the host runs that many a second and the machine falls behind real time when the host cannot. A higher number gives the program more instructions per disk turn, not faster disks. The numbers are chosen values, not IBM figures: no model's timing manual has been read yet. In an `.ini` script: `machine.start s370-generic --args "--instructions-per-second=full"`. |
| `extension-general` | `true`, `false` (default `false`) | Later IBM general instructions that MVS 3.8J turnkey 5 switches on in System/370 mode. With it on, operation codes 84 and 85 are BRXH and BRXLE instead of WRITE DIRECT and READ DIRECT. `--extension-general=true` |
| `extension-hexfloat` | `true`, `false` (default `false`) | Later IBM hexadecimal floating-point instructions. `--extension-hexfloat=true` |
| `extension-binaryfloat` | `true`, `false` (default `false`) | IBM binary (IEEE) floating-point instructions. `--extension-binaryfloat=true` |
| `extension-all` | `true`, `false` (default `false`) | All three groups above at once. `--extension-all=true` |
| `host-tcpip` | `off`, `supervisor`, `problem` (default `off`) | Not an IBM instruction: operation code 75 gives programs in the machine this computer's network (TK5's FTP and HTTP servers need `problem`). Any program allowed to use it has this computer's network access. `--host-tcpip=problem` |
| `diagnose8` | `true`, `false` (default `false`) | Not an IBM function: DIAGNOSE 8 hands a command line to the host, which runs it only if `diagnose8-command` names it, and returns the answer. `--diagnose8=true` |
| `diagnose8-command` | a command name, one per entry; `none` empties (default: none) | A command DIAGNOSE 8 may run (first word, case ignored). Both programs (retrocore-cli and the window app) run it with their own command stack, as if typed in their console, and give back what it printed; do not list a command that stops, powers off or replaces the machine (it would run inside the guest's instruction). `--diagnose8-command=echo` |

BAS (4D) and BASR (0D), the branch-and-save feature of GA22-7000-7 page 7-9, come with
`extension-general`; TK5's nucleus uses BAS, so TK5 needs `extension-general=true` (or `extension-all=true`).
