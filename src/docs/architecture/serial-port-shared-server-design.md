# Serial ports through one shared server - design

The telnet side and the SSH side are built. SSH uses FxSsh 1.4.0 (section "SSH: the library" below).

Options rule: every runtime option must be in the machine's .ini file (a line
of its startup script) and in the help; a command-line flag is NOT required for every option.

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

IBM 3270 display stations share the machine's one shared-server port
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

The `@` form is ours (a choice made for this server), not from an RFC; TN3270 clients let the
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
`console.mux <port>` line (or the settings window's telnet choice) for any port to open. Not built on purpose: the server is not started by default, telnet has no login, and nothing starts that the user did not ask for. No default port was chosen for it. The settings window's default telnet port is 2300
(`SharedSerialServerScript.DefaultTelnetPort`, a chosen value).

## SSH: the library

The library is **FxSsh 1.4.0** (MIT). Its version is in the central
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
