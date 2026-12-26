# Serial ports through one shared server - design

Status: telnet side and SSH side BUILT (2026-11-18). SSH uses FxSsh 1.4.0 (Ronny's choice,
section "SSH: the library" below).

Options rule (Ronny, 2026-11-12): every runtime option must be in the machine's .ini file (a line
of its startup script) and in the help; a command-line flag is NOT required for every option.

## What Ronny asked for

- One telnet/SSH server per machine instead of one TCP listener per serial port.
- After connecting, the user sees the machine's shared ports and picks one, or takes the first
  free port with one key press.
- It can be shared on the LAN, a WAN or the internet, with ONE address to give out.

## Decisions (Ronny, 2026-11-12)

- **Both telnet and SSH.** Telnet for the local network and old terminal programs; SSH for
  anything further away.
- **One server per machine.** The RetroCore app runs one machine at a time and stays that way;
  more machines means more `retrocore-cli` processes, each with its own server and ports.
- **Password login.** SSH asks for a user name and password (or a key) set in the machine's
  configuration. Telnet listens on the local network only, unless switched on for all addresses
  on purpose. The guest operating system's own login still follows.
- **A busy port is busy.** One user per port; a port in use is shown as busy and cannot be
  joined.

## What is built (2026-11-18)

### The per-port choice "shared"

- Every serial port that uses the shared connection setting (`SerialConnectionSetting`, in
  `Machines.Base`) has a new choice `shared`, shown in the settings window as "Shared serial
  server". That is every PC serial port (PC/AT; the serial cards and the AST FourPort lines in
  the ISA slots). It needs no field: the one server's port is set with `console.mux`.
- The Zilog 8530 ports have it too (2026-11-18): the Sun-2, Sun-3, Sun-4c and Sun-4m ttyb, and
  the Macintosh modem and printer ports (128K, 512K, Plus, SE, IIci) take `terminal`, `shared` or
  `printer` (`SerialConnectionSetting.TerminalPrinterOrSharedValues`, read by
  `Z8530PrinterPorts`, which marks the port in the machine's device list). One shared
  mechanism: the port list, the menu and the server are the same as for the PC. These ports'
  modem inputs that the machine's terminal cable reaches follow the client (see "Carrier on the
  Sun and Macintosh ports").
- The machine's device manager (`CharacterDeviceManager`) remembers the port as shared
  (`IsShared`) and builds no transport for it. The server attaches one when a client picks the
  port and detaches it when the client leaves.
- On a PC line the modem inputs follow the client: DSR, CTS and carrier (DCD) are off until a
  client picks the port, on while it is there, and off again when it leaves, so the guest sees
  carrier lost. (An earlier version of this page said the telnet server choice drops carrier
  "today". Measured 2026-11-18, it does not: `tcp-server` keeps carrier on all the time, whether
  a client is connected or not. The `shared` choice is the first that drops it.)

### The server (telnet)

- Started with `console.mux <port>` in either program (the desktop app and `retrocore-cli`);
  it stops with the machine. A machine that should always have it carries the line in its
  startup script (`startup-<machine id>.cli` in the machine's folder), which both programs run
  after the machine's settings are applied.
- After connecting, the client sees the menu's top line, then a numbered list of the machine's
  SHARED ports only, by the name the guest uses, the port name and, for a port on a card, the
  card's slot (`1) COM1 (tty0, ISA slot 1)  free`, `2) COM3 (tty2, ISA slot 4)  busy - telnet
  from 192.168.1.20`; a port with no guest name shows `ttyb`). The slot comes from the port
  itself (`IConsolePlace`, set by the PC card list as a card goes in), so the list stays one
  shared piece of code. Enter takes the first free port; a number
  takes that port; a busy port is refused with a line saying who holds it; Q leaves.
- When no shared port is free the client is told "All shared serial ports are busy" and
  disconnected. When the machine shares no port at all the client is told how to share one and
  disconnected.
- On the port, the menu key then M brings the menu back without dropping the connection (see
  "The menu key" below). Leaving the port, by the menu key or by disconnecting, frees it.
- Telnet serves this computer and the local network only by default: loopback, 10/8,
  172.16/12, 192.168/16, 169.254/16, IPv6 link-local fe80::/10 and unique-local fc00::/7. Anyone
  else is told so and disconnected. `console.mux <port> telnet all` serves any address.
- What the client types goes through the port's own input queue, as for every other
  transport. The port is attached and detached on the machine thread: the server's client
  threads ask (`PostAttach` / `PostDetach` on `ICharacterDeviceRegistry`) and the machine thread
  does it in `MachineBase.DrainConsoleInput`, which both hosts call every run slice. Before this
  the menu attached ports from the client's own thread, which the machine-is-one-thread rule
  does not allow.
- "Busy" counts requests still waiting for the machine thread (2026-11-18): a port whose detach
  is asked for is free at once, one whose attach is asked for is taken at once, and the machine
  thread takes a request off its queue only after carrying it out. Otherwise a client that left
  a port and picked it again straight away could be told the port was "in use on this
  computer".

### The server (SSH)

- Started with `console.mux <port> ssh`, next to or instead of the telnet side. After the login
  the client gets exactly what a telnet client gets: the same list, the same menu, the same menu
  key. Both sides run one session class (`SharedPortClient`) and share one list of who holds which
  port, so a port taken over telnet shows in the SSH list as busy with its telnet holder, and the
  other way round. A port held over SSH shows as `ssh login <user>`.
- Login: a user name (`console.mux.ssh.user`) and a password (`console.mux.ssh.password`), a key
  file (`console.mux.ssh.keys`, one public key per line as in OpenSSH's `authorized_keys`), or
  both. Nothing else gets in: a wrong password, a wrong user name, an empty password and a key not
  in the file are all refused, FxSsh's "none" login stays off, and the SSH side does not start at
  all until a user and a password or key file are set. The password is kept as written in the
  machine's startup script, which lives in the user's own settings folder, never in git.
  Passwords are compared as SHA-256 hashes in fixed time.
- Host key: ECDSA P-256, made the first time SSH starts and kept in `ssh-host-key.pem` in the
  machine's own folder (beside `startup-<id>.cli`), then used at every start, so clients see the
  same server and do not warn. On Linux and macOS the file is readable by its owner only. A file
  that is there but is not such a key is left alone and SSH does not start, saying which file:
  a new key would make every client that knows the server refuse it. `console.mux status` shows
  the key's SHA-256 fingerprint, as OpenSSH prints it.
- Algorithms (FxSsh 1.4.0, read from its source at tag v1.4): key exchange ECDH on P-256/384/521
  and Diffie-Hellman groups 14, 16 and 18 with SHA-2; host and user keys ECDSA and RSA with
  SHA-256/512; AES-256-CTR and AES-128/256-GCM; HMAC-SHA2-256/512. Nothing with SHA-1, no CBC, no
  plain `ssh-rsa` signatures. A client that offers only SHA-1 key exchange cannot connect (test).
- Works on Linux: the key is made and read with .NET's `ECDsa`, which is the same on every OS.
  The old server made a Windows-only key at every start, so it did not start on Linux.
- Who may connect by address: NOT limited for SSH. FxSsh 1.4.0 does not tell the server a
  client's address (its session keeps the socket to itself), so the telnet side's local-network
  rule cannot be applied, and an SSH holder is shown by login name, not address. The login is
  what keeps strangers out; `console.mux <port> ssh local` is accepted but the `local|all` word
  only changes the telnet side.
- FxSsh does not say which port its listener got, so `console.mux 0 ssh` picks a free port first.

### The menu key

- Default **Ctrl+^** (byte 1Eh), then **M**. Pressing Ctrl+^ twice sends one Ctrl+^ to the guest;
  Ctrl+^ followed by any other key sends both.
- Why Ctrl+^: it is not a terminal control key (Ctrl+C, Ctrl+S, Ctrl+Q, Ctrl+Z and Ctrl+\ are),
  it is not an editing key in WordStar, emacs or the DOS editors, and telnet clients pass it on.
  Ctrl+] was ruled out because telnet clients keep it for their own menu, so it never reaches
  the server. vi does use Ctrl+^ (switch to the other file); the "twice sends one" rule keeps it
  there. The second key M makes a stray Ctrl+^ harmless.
- It is a setting: `console.mux.key ctrl-<char>`. Refused, with the reason: ctrl-] (telnet
  clients keep it), ctrl-m and ctrl-j (Enter), ctrl-h (backspace), ctrl-i (tab).
- On a Norwegian keyboard Ctrl+^ may be awkward to type; `console.mux.key ctrl-b` (or another)
  is the way round it.

### Settings, help and where they show

| What | .ini / startup-script line | Default |
|---|---|---|
| Start the server | `console.mux 2300` (any free TCP port) | not started |
| Who may connect | `console.mux 2300 telnet local` or `... telnet all` | local |
| Which network cards it listens on (telnet and SSH) | `console.mux.listen all`, `local` (this computer only), a card name such as `Ethernet` (its IPv4 addresses) or an IPv4 address; the desktop app offers them in a list | all |
| Menu key | `console.mux.key ctrl-^` | ctrl-^ |
| Menu top line | `console.mux.banner Lab PC serial lines` | "RetroCore shared serial ports" |
| Start the SSH side | `console.mux 2222 ssh` | not started |
| SSH user name | `console.mux.ssh.user lab` | none: SSH does not start |
| SSH password | `console.mux.ssh.password <text>` (`off` turns it off) | none |
| SSH key file | `console.mux.ssh.keys <file>` (`off` turns it off) | none |
| SSH host key | made once in `ssh-host-key.pem` in the machine's folder | made at first start |
| A port is offered | the port's connection setting `shared` (`tty0=shared` on a PC) | not shared |
| Show who holds which port | `console.mux status` | |
| Stop | `console.mux stop` | |
| Keep the running settings | `console.mux.save` (writes the lines above into the startup script) | |

- Help: each command's description (`help console.mux`, `help console.mux.key`, ...).
- No command-line flag was added: one startup-script line does it in both programs. A flag can
  come with the container work (to-do item 10) if a container start needs one.
- Where they are kept: only as these `console.mux` lines in the machine's startup script, so
  both programs start the server the same way. Two things write them, through one shared class
  (`Cli.Hosts/src/Console/SharedSerialServerScript.cs`), which takes every old `console.mux`
  line out and puts the new ones where the first of them was, every other line kept:
  - the desktop app's settings window, Ports page, section "Shared serial server"
    (2026-11-18): telnet off / this computer and the local network / any address, SSH off / on,
    each with a port number field, the menu key as a dropdown of the keys the server takes, and
    the top line and SSH user, password and key file (with Browse) as typed fields. The section
    shows the lines it will write, the .ini page shows them too, and Save + reboot writes them
    before the machine restarts. A setting that would not work (SSH on without a login, two
    sides on one port, a password the script line would read differently) keeps the window
    open and the script as it was;
  - `console.mux.save` in either program, which writes the server as it runs now.
- The SSH password is written in the script as typed; the script is in the person's own
  settings folder, never in a repository.
- Shown in the app: the Serial ports window lists, per port, the transport on it; a shared
  port with a client shows `shared server: telnet from 192.168.1.20`. `console.mux status`
  prints the same list in either program.

### Tests

- `Cli.Hosts/tests/SharedSerialServerTests.cs`: the list (shared ports only, by guest name),
  Enter takes the first free port with bytes both ways, a busy port shown with its holder and
  refused, all busy told and disconnected, the menu key returns to the menu and frees the port,
  disconnecting frees the port, no shared port, the local-network address table, the menu key
  setting and the key filter; the telnet and SSH sides sharing one list of who holds which port.
- `Transports.Tcp/tests/SshPortSelectorServerTests.cs` (a real SSH client, SSH.NET 2026.0.1, test
  only): the right password logs in, gets the shared-port menu, bytes flow both ways and leaving
  frees the port; a wrong password, a wrong user and an empty password are refused; the host key
  is made once and is the same after a restart; a file that is not a key is left alone; no login
  set means no start; a key in the key file logs in and another key is refused; a client offering
  only SHA-1 cannot connect. Each was checked to fail when the code it covers is broken.
- `UI.RetroCore.Tests/SharedSerialServerMachineTests.cs`: a PC/AT 286 with `--tty0=shared`;
  picking COM1 through the server gives the guest carrier, the guest's UART echoes what the
  client types, and the menu key drops the carrier again.
- `UI.RetroCore.Tests/Avalonia/SerialPortSettingWindowTests.cs`: "Shared serial server" is a
  choice with no field, saves as `shared`, and opens picked.
- `UI.RetroCore.Tests/SharedSerialServerSccMachineTests.cs`: a Sun-3 with `--ttyb=shared` and a
  Macintosh Plus with `--printer-port=shared`: only that port is listed, a client picks it, what
  the SCC sends reaches the client and what the client types reaches the SCC's receiver, and
  setting the port back to terminal or printer takes it off the list.
  `Adapters.Console.Zilog/tests`: `shared` marks the port in the device list, terminal and
  printer clear it, and without a device list `shared` is refused. The Sun ttyb tests pin the
  list `terminal|shared|printer`.
- `Cli.Hosts/tests/SharedSerialServerScriptTests.cs`: the lines in the order the commands need
  and read back the same; old lines replaced in place with every other line kept; the refused
  settings; a new script made from the template; `console.mux.save` writes into the machine's
  script (in a temporary root).
- `UI.RetroCore.Tests/Avalonia/MachineConfigSharedServerWindowTests.cs`: the section shows the
  script's settings in dropdowns, a change shows as lines (also on the .ini page), SSH without a
  login is refused with the script untouched, and Save writes the lines in place.
- `Machines.Base/tests/Console/`: the setting reads `shared`; the device manager builds nothing
  for it and carries out requests from other threads only on the machine thread, in order.
  `IsBusy` counts waiting requests and a port being left is never busy, also while the machine
  thread is detaching it.

### The other machines' serial ports (2026-11-22)

Every NuGet machine with a serial port can now pick `shared`. The ports that take only a
terminal or the shared server use one shared class, `TerminalPortConnections`
(`Machines.Base/src/Console`), with the choices `terminal|shared`
(`SerialConnectionSetting.TerminalOrSharedValues`). The machine supplies only its port names:
it builds the class with them, declares one Ports-page option per port, and passes each
configuration argument to `TryConfigure`. In an .ini: `machine.start ID --args "--serial0=shared"`.

| Machine | Ports | Carrier |
|---|---|---|
| Cpuville Z80 CP/M (`cpmz80`) | `console` | not modelled on this port |
| MC68000 Tiny BASIC (`tinybasic68k`) | `console` | not modelled on this port |
| RISC-V machines (all, through `RiscVVirt`) | `uart0` | not modelled on this port |
| Tandberg TDV-2215 (`tdv2215`) | `serial0` (host line), `serial1` | serial0: the existing cable model follows any transport, a shared client included (CTS, then DCD; dropped when it goes) |
| Tiki 100 (`tiki100`) | `serial0`, `serial1` | not modelled on these ports |

Not given the setting, on purpose: the CP/M 8080 machine (`CPM80`), whose console is a trap
in the BDOS rather than a serial port, and the ND-5000 ACCP board, which is left alone.
Tests: one `<Machine>SharedSerialPortTests` per machine's test project.

### Carrier on the Sun and Macintosh ports (2026-11-22)

A Sun or Macintosh port set to `shared` now follows the client the way a terminal on the
machine's null-modem cable would: the SCC inputs that cable reaches go active while a client is
connected and inactive when none is, and go back to their levels from before when the port is
set to something else. The machine names those inputs (`Z8530PrinterPorts`, the
`terminalCable` constructor argument); the port list follows the device list's attach and
detach events, as the PC does.

| Machine | Inputs that follow the client | Source |
|---|---|---|
| Sun-3 (3/60) | CTS only | Sun-3/60 Installation Manual 800-1987-05, Appendix B, Figure B-1: cable 530-1056 crosses 4-5 and 6-20, pin 8 (DCD) not connected |
| Sun-4m SPARCstation 10 | CTS and DCD | SPARCstation 10 install manual 800-6313-10, Appendix E: pins 6 and 8 joined to the terminal's pin 20, pin 5 to its pin 4 |
| Sun-4m SPARCstation 4, 5, 20, LX, SPARCclassic | CTS and DCD | **Not verified**: the SPARCstation 10 cable is used; their own documents were not found |
| Sun-2/120, Sun-4c (SPARCstation 1, 1+, 2, IPC, IPX) | CTS only | **Not verified**: no document with their terminal cable was found; CTS is the one input both documented Sun cables drive |
| Macintosh (all) | CTS only | Inside Macintosh: Devices, Serial Driver, pages 7-4 to 7-7: the other end's DTR reaches CTS (HSKi), DCD is not used; on the Plus and earlier DCD is the mouse (Apple Technical Note DV16) |

What the guest sees (Zilog Z8030/Z8530 SCC Technical Manual, September 1986): CTS and DCD are
active-low inputs (section 1.4.1, page 1-4) shown in RR0 bits 5 and 3 (pages 7-19 and the page
after); a change raises an External/Status interrupt when WR1 bit 0 and the input's enable in
WR15 are set (section 4.2.3, page 4-6). The chip model raised it only for DCD; CTS now raises
it too. With an input's WR15 enable set, its first change closes the External/Status latches,
and RR0 holds the latched levels until Reset External/Status Interrupts (WR0 command 2); an
input that changed an odd number of times meanwhile closes them again (section 4.2.3, pages 4-6
and 4-7). Modelled 2026-11-22 for CTS and DCD (`Channel.cs`, Chips.Zilog).

Also from the Sun-3/60 manual (page 15): printers use the same cable, so a Sun-3 serial printer
now holds CTS only (BUGS.md, "Sun ttyb serial printer").

Tests: `Sun3SharedTtybCarrierTests`, `Sun4mSharedTtybCarrierTests`, `MacSharedPortCarrierTests`,
and `CtsPinChange_*` in the Zilog chip tests.
### 3270 terminals (2026-12-02)

Ronny decided (2026-12-02): IBM 3270 display stations share the machine's one shared-server port
too. No second front door, no new hub: the same `console.mux` telnet port serves the serial port
menu and the 3270s.

**How the server tells a 3270 client from a plain telnet client.** While 3270 mode is on, the
telnet side first sends `IAC DO TERMINAL-TYPE` (RFC 1091) to each new client, before the greeting.

- The client answers `IAC WILL TERMINAL-TYPE`: the server sends `IAC SB TERMINAL-TYPE SEND IAC SE`
  and reads the type. A type starting `IBM-3278` or `IBM-3279` (any case) is a 3270 client. Any
  other type (`XTERM`, `VT100`, `ANSI`, ...) is a plain client.
- The client answers `IAC WONT TERMINAL-TYPE`, types a character, or says nothing within the wait
  (`console.mux.3270.wait`, default 2000 ms, a chosen value): a plain client.
- A plain client then gets the greeting and the menu exactly as before; what it sent while being
  asked is put back in front of what it types next, so nothing is lost.
- A 3270 client never sees the menu. Those two messages are exactly the first two steps of a
  TN3270 server's own negotiation (RFC 1576 section 4), so nothing extra was said to it; the
  display station's negotiation (`Tn3270ServerSession.Resume`, Display3270 package) runs from the
  start, checks that it would have sent exactly those bytes, reads what the client already
  answered, and goes on with EOR and BINARY. The negotiation code exists once.
- "Is a 3270" goes by the prefix alone, so a 3270 client asking for something we cannot give
  (model 9, a broken selector) is refused on its own screen, never dropped into the menu.
- With 3270 mode off nothing is asked and a client sees exactly what it saw before.
- A TN5250 client (AS/400 terminal types such as `IBM-3179-2`) is not a 3270 and gets the menu,
  which it cannot show; 5250 is not modeled.

**Which display station.** A 3270 client goes to:

1. `@ADDRESS` after the type (`IBM-3278-2@0C0`): that station, if free and of the client's model;
   otherwise refused with the reason (busy and by whom, or the model it is).
2. `@GROUP` (a selector that is no station's address): the first free station of that group and
   the client's model.
3. no selector: the first free station of the client's model that is in no group.
   `console.mux.3270.grouped-to-any on` lets such a client take a grouped station too;
   `console.mux.3270.assign named` gives no station at all without a selector.

The `@` form is ours (Ronny's choice for this server), not from an RFC; TN3270 clients let the
user type any terminal type (x3270 and wc3270 have a terminal-name setting). "Of the client's
model": a station behind a 3274 on a line takes only a client naming its own model. A display on the
machine's own channels (TK5's local 3270s) takes a client of any model 2 to 5 and runs at the
client's model while it is connected, as a local 3270 does on the reference mainframe emulator (it
sets the display's model from the client's terminal type), so a 3278-4 client gets a TK5 model 2
display with a 43-row screen (2026-12-09). When free stations were passed over only for their
model, the client is told that ("No free display station is a model 4; a free one is a model 2"),
not the busy text. A type without a model (`IBM-3278`) counts as
`console.mux.3270.model` (default 2, a chosen value).

**None fits.** The client is shown the reason (or `console.mux.3270.busy-text`) on its own screen:
the station code negotiates to 3270 mode with the client's model, sends one Erase/Write with the
text in code page 037 (keyboard left locked), and disconnects. With no 3270 on the machine at all
there is no 3270 code to say it with, and the connection is just closed.

**Busy is busy.** One client per station; a station's holder shows as `tn3270 from <address>`
(`TelnetPortSelectorServer.SnapshotBlockTerminals`). Leaving frees it at once.

**Over SSH.** Not offered: TN3270 runs over telnet, and the SSH side keeps its menu.

**The machine side.** A machine offers a 3270 by registering it with its device list
(`CharacterDeviceManager.RegisterBlockTerminal`, interface `IBlockTerminalRegistry` in
Abstractions, a new interface beside `ICharacterDeviceRegistry`, so no existing implementation
changed). The server finds it through the registry it already has, so the hosts did not change.
On the System/370 (`RetroCore.Machines.S370`) a 3270 in the device list is shared by default:

| Device list entry | Means |
|---|---|
| `3270:0C0` | model 2 on the shared server, no group (chosen defaults) |
| `3270:0C0:shared:3:127.0.0.1:TSO` | model 3 on the shared server, group TSO (the listen address is not used) |
| `3270:0C0:shared:2:127.0.0.1:-` | `-` is no group |
| `3270:0C0:3270:2:127.0.0.1` | its own TN3270 server on port 3270 of 127.0.0.1, as before 2026-12-02 |

Two or three values are refused, so an entry cut short is not read as something else. In an .ini:
`machine.start s370-generic --args "--device1=3270:0C0"`. The help text is the device list
setting's description (`S370DeviceOptions.Description`).

The 3215/3210/1052 consoles join the menu with the machine setting `console-connection`
(`terminal|shared`, Ports page; `--console-connection=shared` in an .ini), the shared
`SerialConnectionSetting` choices every machine uses.

**Settings** (all in `SharedSerialServerOptions`; each has a help line in
`SharedSerialServerOptions.Help3270()` and is read by `TryApply3270Setting`, written back by
`Setting3270Lines`, defaults left out):

| What | .ini / startup-script line | Default |
|---|---|---|
| 3270 mode | `console.mux.3270 auto\|on\|off` | auto: on when the machine shares a 3270 |
| Take `-E` types | `console.mux.3270.extended on\|off` | on |
| Wait for the terminal type | `console.mux.3270.wait <ms>` (100-30000) | 2000 (chosen) |
| Model of `IBM-3278` with no number | `console.mux.3270.model <2-5>` | 2 (chosen) |
| How stations are given | `console.mux.3270.assign first-free\|named` | first-free |
| Grouped stations to any client | `console.mux.3270.grouped-to-any on\|off` | off |
| Text when none is free | `console.mux.3270.busy-text <text>` | "All 3270 display stations are busy. Try again later." |

Listen address and port: the same as the menu's (`console.mux <port>`, `telnet local|all`);
nothing new. TN3270E (RFC 2355) is not this server's: the server reads only the terminal type
and hands the connection on; the station's own session (`Tn3270ServerSession`, Display3270
package) offers TN3270E after it when the station's `Tn3270E` setting is on (default off), with
CONNECT naming the station's address or group. That setting is not in the machine's device list
yet, so it has no .ini line.

**3287 printers.** A client whose terminal type is `IBM-3287-1` (RFC 2355 section 7.1's printer
device type; the only 3287 form taken, any other 3287 form is refused) is routed like a display
client but only to endpoints of kind `3287` (model 1), with the same `@ADDRESS` and `@GROUP`
selectors; a display client is never given a printer, and a printer client naming a display
station is refused. A refused printer client is closed without a message: a printer has no screen
to show it on. Auto mode is on when the machine shares a 3270 or a 3287.

**Tests.** `Transports.Tcp/tests/SharedServer3270Tests.cs` (stand-in stations): first free, next,
third refused with the busy text; `@ADDRESS` and busy at an address; `@GROUP` and grouped stations
kept for their group; grouped-to-any; named-only; another model refused; `-E` on and off; the bytes
already exchanged reach the station; disconnect frees the station; a plain client (WONT, XTERM,
no answer) still gets the menu and can pick a port; mode off asks nothing; auto; the settings;
terminal type reading; a printer client gets a 3287 and a display client never does; a printer
client naming a display station or a group is routed by kind; auto with only a 3287; printer
terminal types. `Display3270/tests/Tn3270SharedEndpointTests.cs`: the negotiation goes on
without asking again and the client reaches the device; one client per station; the busy message
in code page 037; a disagreeing negotiation fails. `Machines.S370/tests/S370MachineSharedServerTests.cs`:
the device list forms, the own-port form unchanged, a new list takes old 3270s off, the 3215 in
the menu with `console-connection=shared`, and a TN3270 client through the real server to the
real device and freed when it leaves.

**In the hosts (Cli.Hosts, 2026-12-02).** Both programs (retrocore-cli and the RetroCore window
app) build their commands through `CliIntegrationBootstrap`, so this is one piece of code:

- Each line is a command of its own in `ConsoleCommandModule` (`console.mux.3270`,
  `console.mux.3270.extended`, ... `console.mux.3270.busy-text`), so a startup-script line runs
  as typed. Each calls `TryApply3270Setting` on the host's running options; a refused value is
  an error and changes nothing. The options object is the running server's own, so a change
  holds for the next client without a restart.
- Help: each command's description, and `console.mux.3270` with no value prints every line of
  `Help3270()` with the value it has now. A setting command with no value prints its help line
  and value.
- `console.mux status` lists, under the serial ports, `3270 display stations (3270 mode on|off):`
  and one line per station: `3270 0C0  model 2, no group  free` or
  `... busy - tn3270 from <address>`. A machine sharing no 3270 with mode auto or off shows no
  3270 part, as before.
- `console.mux.save` and the settings window write the lines through
  `SharedSerialServerScript.Options3270` (defaults left out, before the lines that start the
  server); a line the rules would refuse (a busy text over 1900 characters or with a line
  break) keeps the window open.
- Settings window, Ports page, section "Shared serial server", part "3270 terminals": 3270 mode,
  extended types, grouped to any and how stations are given as dropdowns, the model as a
  dropdown of 2-5 with its screen size, the wait as a number field, the busy text typed.
- Tests: `Cli.Hosts/tests/SharedServer3270HostTests.cs` (every line through the command stack
  both programs build, a refused value, help, status with stations, no 3270 part without one,
  the script lines), `SharedSerialServerScriptTests.ConsoleMuxSave_WritesThe3270Settings`, and
  `UI.RetroCore.Tests/Avalonia/MachineConfigSharedServerWindowTests.The3270Part_...`.

**The server does not start by itself.** A machine with shared 3270s still needs a
`console.mux <port>` line (or the settings window's telnet choice) for any port to open. Not
built on purpose: the earlier decisions say "Start the server: not started" by default, telnet
has no login, and Ronny's rule from 2026-11-18 is that nothing starts that the user did not ask
for. Opening a listening port when a machine starts would change that, so it waits for his
decision; no default port was chosen for it. The settings window's default telnet port is 2300
(`SharedSerialServerScript.DefaultTelnetPort`, a chosen value from 2026-11-18).

## Not done yet

- **ND-100.** There is no ND-100 machine in the NuGet packages yet
  (`Machines.ND100/TODO.md`: deferred, not started); the ND-100 that runs today is the old
  `Emulated.*` code, which the shared server is not part of. The ND-100 terminals get the choice
  when that machine is built.

  Decided by Ronny, 2026-12-06, for the ND-100 terminals on this server:
  - No menu is built in the old program. Its TCP port (for example D102's `tcp start 9102`
    with `device add TERM n --port=9102`) keeps putting a new connection on the first line
    with no TCP client until the ND-100 moves here.
  - The menu is this server's menu (free and busy lines listed, a busy one refused),
    not a second menu like the one in nd100x (`src/ndlib/telnetserver.c`).
  - A key, `B`, lists the busy lines with who holds them (for debugging).
  - **A new connection is never put on a busy line.** Busy also means a line where SINTRAN
    still has a user logged in after the old connection died. The check goes in the
    machine's answer to `ICharacterDeviceRegistry.IsBusy`. Today neither the old program nor
    nd100x looks at this: both count a line free when no TCP client is attached.
  - When SINTRAN logs the user out on a line, the server drops that line's TCP connection.

  What is known for building this (measured 2026-12-06 on D102, BUGS.md top row):
  - At the `@` prompt a hang-up logs the user out: the terminal reports "carrier missing"
    (input status bit 11, ND-06.016.01) and one character is queued so SINTRAN reads the
    status. Measured on D100 and D102, as SYSTEM and as NOTIS.
  - While NOTIS-BG runs, a hang-up does not log out: NOTIS stays logged in (WHO-IS-ON), and
    the next connection to that line found BG still there (NDInsight session, 2026-12-04
    and 2026-12-05). In one case the line then answered nothing at all; D102's debugger
    showed every typed character handed to the CPU, so the emulated terminal is not where
    it stops.
  - Logout on missing carrier is a per-terminal mode (`TerminalMode` monitor call, modes
    8-15, ND-860228-2 page 532). From the NPL source (a different revision from the running
    binary, not checked against its bytes): the terminal driver marks the line (`5LBRK` in
    `DFLAG`), clears its buffers, and after 2 seconds restarts the waiting program with an
    I/O error (`MP-P2-TERM-DRIV.NPL`, `XC-P2-1.NPL`); the logout is left to that program.
  - Not found yet: where SINTRAN records who is logged in on each line (what WHO-IS-ON
    lists), and how the emulator can see a logout. Both must be carved and checked on a
    live machine before `IsBusy` and the drop on logout are written.

  **Decided by Ronny, 2026-12-09 - this replaces the `IsBusy` / drop-on-logout plan above:**
  - The hardware emulation never reads SINTRAN's internal tables. A version that found each
    line's datafield and read its state word was written, proved live, and taken out again
    (RetroCore b582cbaa1, removed in 45c231aae).
  - A hang-up leaving the user logged in is accepted: it is what a real ND does with default
    settings. Measured on a D100 copy: the emulated card reports the lost carrier, SINTRAN's
    driver restarts the waiting program with an I/O error after 2 seconds, and QED kept
    running. With `@TERMINAL-MODE,,,,YES` the same hang-up logged the user out. Login resets
    that answer to NO. `@STOP-TERMINAL` frees a held line.
  - LOGOUT gives no hardware signal on a terminal line: every control register write to
    TERMINAL 5 was logged through login and LOGOUT, and nothing at logout means "hang up"
    (only output control bit 2, which ND-06.016.01 calls unused and which is also written at
    login). So a hard-wired line cannot close its connection on logout.
  - SINTRAN itself always sets logout on missing carrier for TAD lines (remote terminals over
    XMSG/COSMOS; `MAKETDFS` in `PH-P2-OPPSTART.NPL`). **Plan item:** besides TCP to an
    emulated terminal line, a TCP port may be configured to give a TAD login instead, where a
    hang-up logs out and LOGOUT ends the session as SINTRAN does for remote terminals. Not
    started.

  Work so far on that record (2026-12-06, SINTRAN K on D102; carve in NDInsight
  `tools/sintran-segment-carver/versions/K-VSX-500`, symbols K03):
  - The monitor call `TerminalStatus` (330 octal) returns a state word for any terminal,
    -1 = no one logged in (ND-860228-2 page 536). Checked: K's monitor-call table is at
    005545 (K03 `MCTAB`); slots 5 (`RDISK` 075154) and 144 (`MAGTP` 026353) match the
    K03 symbols, and slot 330 is `TRTER` at 154733, in segment `003-S3COM`.
  - Read in the disassembly, not yet proved live: `TRTER` calls `LOGPH` (logical device
    number to device record, resident at 011577), `CHTER`, then `XGTDF` for word 24 (octal)
    of the record, then `CHTAC` (073321), which compares word 1 of the record with that
    value; if they differ, or word 22 (octal) is 0, the answer is -1. Which record this is
    and what words 1, 22 and 24 mean is not proved.
  - `LOGPH` live on D102 matches the carve. It splits the number into group (number / 64)
    and index (number % 64, times 2), takes the group's table address from 004327 and a
    bank from 006545, and reads two words through the TX instructions (address = bank,
    then X). Those two cells read differently through the normal page table, the
    alternate page table and the carve, and the address that gives does not hold a table,
    so how `LOGPH` reaches its table is not settled.
  - Measured by memory difference (D102, TERMINAL 9 = logical 48: memory before login,
    logged in as SYSTEM, after logout; words that changed and changed back): in the first
    1 MB 12 words, in 4 MB 162 (most in one block at 02464xxx, the new session's working
    memory). None lies near the terminal's I/O address (1300 octal). Two identical records
    (0033522 and 0366162) count 0 to 1, which looks like the user's own logged-in count
    (per user, not per line; not proved). Pointer-like values 140030, 140050, 140760
    change in what looks like a table of program descriptions (0260031, 0260360), which
    would fit "the terminal is held by its own login session" - not proved.
    Later checked: that table at 0260000 is a list of 8-word records whose first two words
    look like waiting-list links, not terminal records, so this lead is closed.
  - WHO-IS-ON uses the same test (read in the disassembly): K03 `WHOIS` = 066443 in
    `003-S3COM` walks a list of terminal records until -1, and for each calls `XGTDF`
    (005374) with 22 and 24 (octal) and then `CHTAC` (073321) - the same three calls in
    the same order as `TRTER`. So this one test is SINTRAN's own "someone is logged in on
    this line". What 22, 24 and `CHTAC` mean is still to be read and proved on D102.
  - Read: `XGTDF` (resident 005374) returns word T of a datafield (or of its extended
    part when word 3 bit 11 is set). Checked in K03 SYMBOL-1-LIST: `BSTAT` = 000022
    (line 745) and `5BPAS` / `5BCOM` / `5BUSE` = 0 / 1 / 2 (lines 793-795). So word 22 that
    both routines read is BSTATE, the terminal's login state: 0 = logged out, 1 = logged in
    at the @ prompt, 2 = running a program. This is the value the emulator needs to read.
    Still open: what word 24 and `CHTAC` add, and where a given terminal's datafield is in
    memory (the background-program table `9FBPR` = K03 066642 does not read as a table at
    physical 066642, so it is mapped elsewhere). The two 0-to-1 words from the memory
    difference (0033522, 0366162) sit in records holding the text "SCRATCH", so they are
    not a datafield's BSTATE.
  - Measured again through level 3's data page table (`dspace:...@3`, 64K words, before
    login / logged in / after logout on TERMINAL 9): 22 words change and change back. Word
    007522 goes 0 to 1, but its record at 007500 is an open-file entry named
    `SCRATCH04'` (the terminal's scratch file), so that is a file count, not BSTATE.
    BSTATE did not show up in level 3's data space, so the datafields are mapped
    somewhere else (another level's page table, or reached through the TX instructions as
    `LOGPH` does). Through the same space, 066621 onwards holds 26-word records (the
    background-program descriptions, `9FBPR` = 066642), each with a pointer 040100,
    040120, ... into blocks at 040113, 040171, 040247, ... (056 apart). What those blocks
    are is not proved.
  - Found the `LOGPH` table (measured on D102; the debugger's `phys:` addresses count in
    words): its two cells read through level 3's data space give table 020000 in bank 1,
    so the table is at physical word 0x12000, two words per logical device number. Logical
    47 (TERMINAL 8) holds 025331 / 025344 and logical 48 (TERMINAL 9) 025357 / 025372;
    logical 1 (console) 024352 / 024365. These are the input / output datafields in
    level 3's data space (word 2 of each is its own address).
  - The terminal input datafields have the "extended" bit (word 3 = 114044, bit 11), so
    `XGTDF` reads word T from physical bank (word -4 >> 6) at (word -3 + T): TERMINAL 8 at
    bank 4, 013200; TERMINAL 9 at bank 4, 013600. Word 22 there is 000134 on both lines,
    although TERMINAL 8 has NOTIS logged in and TERMINAL 9 nobody, and a login on TERMINAL
    9 changed nothing in either part of its input datafield. So BSTATE is NOT in the
    terminal's input datafield; `TRTER` / `WHOIS` must reach it through another record
    (the background program's datafield, per RP-P2-1 `X:=CCBPTERM`). Not found yet.
  - SINTRAN's own answer, 22:46: WHO-IS-ON on D102 (from TERMINAL 9) lists 1 SYSTEM,
    39 NOTIS, 48 SYSTEM (the session asking), 769 SYSTEM, 670 SYSTEM. 39 decimal = 47
    octal = TERMINAL 8, so SINTRAN does count the stuck line as logged in by NOTIS. The
    numbers are logical device numbers in decimal.
  - Read 2026-12-07: `CHTER` (066347) calls resident 020031, which looks the datafield
    up in a -1-terminated list reached through word 14 and, when found, returns with the
    same datafield. So `TRTER` then reads word 22 and 24 of the terminal's INPUT
    datafield - and on D102 word 22 there was 000134 on both TERMINAL 8 (NOTIS logged in)
    and TERMINAL 9 (nobody). So word 22 of the input datafield is not the login flag, and
    the earlier step "word 22 = BSTATE" is wrong for this record: `BSTAT` = 22 is the
    offset in the background program's datafield (RP-P2-1 `X:=CCBPTERM`), a different
    record. What `TRTER` answers with, and where BSTATE lives, is still open.
  - SOLVED 2026-12-07, measured on D102: the two bullets above were wrong because logical
    47 was read as decimal; 47 is OCTAL (39 decimal). BSTATE IS in the terminal's input
    datafield (NPL: `TTIFIELD.BSTATE`, MP-P2-TERM-DRIV `10DFOPP.BSTATE`, RP-P2-1
    `X:=CCBPTERM; T:="BSTATE"; CALL XGTDFADDR`), offset 22 octal (K03 `BSTAT`).
    How to find it on SINTRAN K (D102):
    1. `LOGPH` table at physical word 0x12000 (bank 1, 020000), two words per logical
       device number; the second word is the input datafield. Logical 1 (console)
       024352, logical 47 (TERMINAL 8) 024604, logical 60 (TERMINAL 9) 024632.
    2. If word 3 of the datafield has bit 11 set, the field is in the extended part
       (bank = word -4 >> 6, address = word -3 + 22); otherwise it is word 22 of the
       datafield in level 3's data space. TERMINAL 8 and 9 have word 3 = 114040 (bit 11
       clear), so BSTATE = level 3 data word datafield + 22.
    Measured on TERMINAL 9: 0 with nobody on the line; 011 after ESC (login prompt,
    `5LOGI`); 1 logged in at @ (`5BCOM`); 0 after LOGOUT. TERMINAL 8 read 1 at the same
    time (logged in). K03 values: `5BPAS`=0, `5BCOM`=1, `5BUSE`=2, `5BESC`=3, `5LOGI`=011,
    `5ENMA`=013. So "busy" = BSTATE not 0. The table address and the datafield addresses
    are SINTRAN K's; another SINTRAN version needs its own (read them from the cells
    `LOGPH` uses, K: 004327 / 006545 in level 3's data space).
  - CAUTION, 14:58 the same day: reading datafield + 22 through level 3's data page table
    later gave 402 for TERMINAL 8 and 9 alike (and 400 for the console), and the same
    values sit at physical 0100604 / 0100632 / 0100352, which did not change when ESC was
    pressed on TERMINAL 8. So the clean 0 / 011 / 1 / 0 readings above came through a page
    table that maps the datafields only some of the time; how the emulator reaches the
    LIVE datafield reliably is not settled yet. Do not code from the addresses above.
  - Hang-up while an ordinary program waits for input (2026-12-07, D102 TERMINAL 8):
    logged in as SYSTEM, `COPY-FILE` waiting at "DESTINATION FILE:", TCP closed. A new
    connection 70 s later landed on TERMINAL 8 and got the SINTRAN banner and ENTER, so
    SINTRAN did log that user out. So the dead line is not general: it shows with NOTIS-BG,
    which turns escape off (`DFLAG` 020001), as measured before.
  - LIVE BSTATE FOUND, 2026-12-07 15:32, measured on D102 (SINTRAN K). This replaces the
    CAUTION above; the 402 / 000134 values were read from the wrong place.
    - A full physical-memory difference (4 MB; TERMINAL 9 free / after ESC / logged in /
      after LOGOUT) found exactly one word going 0 -> 011 -> 1 -> 0: physical word
      01004067 octal = 01004045 + 22.
    - Bank 4 holds every terminal's full datafield, in blocks of 0400 words: input
      datafields at ...045 and ...445 (word 3 = 114040), output datafields at ...200 and
      ...600 (word 3 = 114044; their word 22 is 000134, which is what was read before).
      At that moment exactly two input datafields had BSTATE 1: 01000045 (console) and
      01004045 (TERMINAL 9, the session logged in); WHO-IS-ON listed 1, 48, 769, 670 -
      769 and 670 are remote (TAD) connections without a datafield here.
    - The way there, same answer through level 3's data space and through physical
      memory: the resident datafield (the address in the `LOGPH` table, second word of
      the entry) has the full datafield's place in its words -4 and -3:
      physical = ((word -4) >> 6) * 65536 + (word -3). Console 024352 -> 000400 / 000045 ->
      01000045; TERMINAL 8 024604 -> 000401 / 003445 -> 01003445; TERMINAL 9 024632 ->
      000402 / 004045 -> 01004045. The resident datafields themselves sit at physical
      (virtual + 054000) on D102 (024346 -> 0100346).
    - So for SINTRAN K: busy = word 22 of the full datafield is not 0. The table address
      (physical 0x12000) and the 054000 offset are D102 / SINTRAN K measurements; another
      version or memory size must be measured again before code relies on them.
  - The dead line, reproduced with BSTATE watched (D102, TERMINAL 8, 2026-12-07 16:10):
    free 0; logged in as SYSTEM 1; `@NOTIS-BG` (terminal type 100) running 2; TCP
    connection closed; BSTATE still 2 at every check for 30 s; a new connection was then
    put on TERMINAL 8 by the old program's "no TCP client" rule and got no answer at all,
    not even to ESC. So SINTRAN never logged that user out and the line stays held by
    NOTIS-BG. With the BSTATE test (busy = not 0) the server would have refused this line.
    TERMINAL 8 was left in that state.
  - Rerun with "carrier missing" also in the output status register (commit 71e931487),
    D102, TERMINAL 8, 2026-12-07 20:38: under NOTIS-BG, BSTATE still 2 at 15 s and 30 s
    after the TCP close, and the next connection again landed on the held line. A user left
    at the `@` prompt went 1 -> 0 within 10 s of the close, so SINTRAN's hang-up handling
    works there. The SINTRAN source explains the difference. On a plain terminal line,
    "carrier missing" only clears the buffer and, after 2 s, ends the program's waiting I/O
    with an error (MP-P2-TERM-DRIV IOAPD, XC-P2-1 ITTOMR -> CLBF / IORESTART). The "always
    log out on missing carrier" flag (5LBLOG) is set only for TAD remote terminals
    (PH-P2-OPPSTART MAKETDFS, MP/RP-P2-TAD). A program that ignores the error, like
    NOTIS-BG, keeps the line until `@STOP-TERMINAL`. Not checked on real hardware. So the
    busy-line test (BSTATE not 0) is required, not only a safety net.
  - Same night, more cases (D102, TERMINAL 8). QED, 7-bit with ESC enabled, is held exactly
    like NOTIS-BG, so it is neither the 8-bit line change nor NOTIS-BG turning ESC off.
    NOTIS-BG left with the EXIT function key (back at `@`) and then dropped: logged out
    within 10 s. QED on the build from before the carrier fix (RetroCore 1.9.26.9,
    06.Dec.2026): also held (BSTATE 2 at 15 s), so the fix changed nothing for a running
    program. Rule today: a dropped line logs the user out only at the `@` prompt.


## SSH: the library

Decided by Ronny, 2026-11-18: **FxSsh 1.4.0** (MIT). Its version is in the central
`eng/build/Directory.Packages.props`.

Why it was looked at (checked 2026-11-18): the server used FxSsh 1.1.0, which is unlisted on
nuget.org and speaks only SHA-1 key exchange (`diffie-hellman-group1-sha1`,
`diffie-hellman-group14-sha1`), `ssh-rsa`/`ssh-dss` host keys and `hmac-sha1`/`hmac-md5`.
OpenSSH 8.8 and later "disables RSA signatures using the SHA-1 hash algorithm by default"
(OpenSSH 8.8 release notes), so a current `ssh` client refused it. Its host key had to be a
Windows key-container blob, so SSH did not start on Linux. The test client of the time (SSH.NET
2024.2.0) has two high-severity security advisories, and restore refused it, so the Tcp test
project was out of the solution (to-do item 14).

The candidates compared:

| | FxSsh 1.4.0 | Microsoft.DevTunnels.Ssh 3.12.42 | Our own SSH |
|---|---|---|---|
| Licence | MIT | MIT | ours |
| Latest | 2026-08-03 | 2026-08-24 | - |
| Who | one maintainer (Aimeast), ~160 stars | Microsoft (Dev Tunnels), ~160 stars | us |
| Algorithms | rsa-sha2-256/512, ECDSA, ECDH, AES-GCM / AES-CTR, HMAC-SHA2 | rsa-sha2-256/512, ECDSA, ECDH, AES-GCM / CTR, HMAC-SHA2 | all to write |
| Server shell + PTY + password login | yes, events for each | protocol library; logging into a user account on the server is not implemented, so the shell and login handling would be ours | all to write |
| Host key | PEM text, platform-neutral | its own key handling | ours |
| Change for us | same author and event model; the API changed (PEM host keys, renamed classes) | new API, more code of ours on top | months, and security bugs are ours |

The risk is a single maintainer; Microsoft's library is the fallback if FxSsh stops being kept
up. Writing SSH ourselves was ruled out: it is a security protocol, and every mistake in it would
be ours.

The test client is SSH.NET 2026.0.1, test project only, also in the central file: no known
security advisories on nuget.org (checked 2026-11-18; 2024.2.0, 2025.0.0 and 2025.1.0 each have
two high-severity ones). With it the Tcp test project restores again and is back in
`RetroCore.slnx`.
