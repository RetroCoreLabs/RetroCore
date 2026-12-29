# RetroCore.Machines.TDV2200

**First start:** [the machine's help](src/Help/Tdv2200/about.md). In the program: `machine.help tdv2200`.

The Tandberg TDV 2200/9 S terminal, sold by Norsk Data as the ND-320, for the RetroCore
emulation framework.

## What it is

- The 8085 main board running the real 9 S firmware, unpatched, on the board the whole TDV 2200
  family shares (`RetroCore.Machines.TdvFamily`): TMS9927 video timer, ER3400 set-up memory, Z80
  SIO host line (console ports `serial0` and `serial1`), keyboard and printer MC6850s, 8253 baud
  timer.
- The 4580 keyboard (layout 965313). Every code it sends is read from the keyboard's own ROM.
- Machine id `tdv2200`.

- The TD720 graphics board (its own Z80, firmware "TD720 FW067 V1.4", Digital Engineering 1984)
  running in step with the main board; option `graphics=fitted` (default) or `none`. Its Z80
  clock and the source of its NMI tick are assumed until the real board is seen (BUGS.md).

- Text and graphics on one screen in both hosts (retrocore-cli and the desktop app), an
  on-screen 4580 keyboard, and the light pen on mouse clicks. How the two pictures line up on
  the real terminal is not known yet. Open work: `TODO.md`.

## Keyboard lamps and the line

The operator panel (the desktop app's panel strip, `panel.*` commands in both hosts) shows the eight
lamps of the 4580 keyboard and a LOKAL key. The terminal's firmware switches them itself:

| Lamp | Lit when |
|---|---|
| LINE | the line is online; goes out when the host connection closes |
| WAIT | the terminal waits for the line; blinking when a Dialed line is lost (press LOKAL) |
| L1-L4 | the host switches them: `ESC [ n S` on, `ESC [ n T` blinking, `ESC [ n R` off (n = 1-4; measured for L1) |
| ERROR | the line received a byte with a parity, overrun or framing error (read in the firmware, not run) |
| CAR | lit together with WAIT while the line is down (measured, `Lamps_ShowLineOnlineAndWaiting`); what else switches it is not read yet. Its place is taken from a photographed 4580 |

For a fixed line set Modem = Leased in set-up (Communication Switches): the terminal goes back
online by itself after the line returns. With Dialed it waits for LOKAL.

## Keys

| Terminal key | Host key |
|---|---|
| MODE (twice opens set-up) | Ctrl + F11 (HJELP with Ctrl) |
| HJELP / SLUTT | F11 / F12 or End |
| P1-P8 | F1-F8 |
| LOKAL | Pause |
| ROLL UP / ROLL DOWN | Page Up / Page Down |
| Carriage return | Enter |
| ENTER (set-up menus) | Keypad Enter, or Alt + Enter (for a keyboard with no number pad). The big Enter is Carriage Return. |
| DEL (E14, the back-arrow key where a PC has Backspace; sends 7F) | Backspace or Delete |
| Left arrow (sends 08) | Left |
| Tab right (A49, next field in NOTIS-BG forms; same as Alt + T) | Tab |
| TAB (F47, left of Q; sets and removes tab stops in NOTIS-WP) | Ctrl + Tab |
| CAPS (terminal sends capitals) | Caps Lock |
| LOCK (shift lock; Shift releases it) | Scroll Lock |

Keys a PC keyboard does not have are on Alt + letter, the same as on the nd-120 terminal and in
RetroTerm. Shift passes through; Ctrl + Alt (AltGr) is left alone so AltGr still types characters.
The Windows key is left to the operating system.

| Alt + | 4580 key | Alt + | 4580 key | Alt + | 4580 key |
|---|---|---|---|---|---|
| A | D48 | I | D99 | S | G47 |
| B | E47 | J | E48 | T | A49 (tab right) |
| C | E49 | K | G48 | U | G51 (FUNK) |
| D | C47 | M | G9 | V | G11 |
| E | E13 | N | G12 | W | F48 |
| F | G10 | O | G13 | X | G54 |
| G | C49 | P | G52 | Y | G49 |
| H | G53 | Q | F49 | Z | C99 |
| R | A47 | | | | |

## Set-up menu, and keeping the changes

The terminal's own firmware draws and runs the set-up menu; nothing here is emulator code.

1. Press **Ctrl + F11 twice** (MODE twice). The CONFIGURATION MENU shows five pages:
   Convenience Switches, Function Switches, Communication Switches, PUSH-keys, Tabulation-Rack.
2. **Up / Down** picks a page, **keypad Enter** opens it.
3. On a page, Up / Down picks a row and **keypad Enter** opens its choice list on the bottom line.
   **Left / Right** steps through the choices, and **keypad Enter** takes one. A changed row is
   marked with `*`.
4. **Esc** goes back to the menu. **Esc** again opens the CONFIGURATION EXIT menu:
   Make Switches Permanent, Reset to Initial Switches, Make Tabulation-Rack Permanent,
   Reset to Initial Tabulation-Rack.
5. Pick **Make Switches Permanent** and press **keypad Enter**; the line answers `yes`.
6. Press **Esc** once more to leave set-up. The firmware writes the set-up chip (an ER3400
   electrically alterable ROM) at this point, not at step 5.

The set-up chip is kept on disk: the file is written about one second of machine time after the
firmware changes it, in the machine's `Nvram` folder, and it is loaded the next time the terminal
starts, the same way as on the TDV 2215. Test:
`Tdv2200BootTests.MakeSwitchesPermanent_IsSavedToDisk_AndLoadedByTheNextMachine` changes the
Online switch, saves it, and starts a second machine from the file.

## Connecting the host line to a TCP host

The host line is the console `serial0`. In both hosts it is joined to a host computer over TCP with
`console.attach`; the terminal dials out as a TCP client and sends and receives plain bytes:

```
machine.switch tdv2200
console.attach serial0 tcp:client:HOST:PORT:raw
machine.run
```

- `tcp:client:` the terminal connects out to the host.
- `HOST:PORT` the host's address and its terminal port, for example `127.0.0.1:20810`.
- `raw` plain bytes, no telnet handling.

The same three lines work in an .ini script, typed at the console, or sent through the host's MCP
server (`retrocore-cli --mcp=PORT`, tool `cli_run`).

The host end must listen on that port. For an emulated ND-100 running in RetroCore, the machine's
RetroCore.ini has `tcp start PORT` and maps terminal lines to it (used 2026-12-10: a copy of D102
with TERM 8-10 on port 20810, NOTIS-BG on TERM 8).

Check the link with `console.stats serial0`: "RX accepted" climbs as the host sends, and "RX
rejected" stays at 0. The LINE lamp lights when the firmware is online.

Line speed and handshake are the terminal's own set-up (Communication Switches), not part of the
attach string. Graphics from NOTIS-BG need Communication Handshake = XON/XOFF; see
"Graphics from a fast host line" below.

NOTIS-BG also needs the SINTRAN line to obey XON/XOFF (ND-210793-3-EN section 6.1), or the
terminal's stop and go bytes reach NOTIS-BG as key presses and close the chart: find the line's
logical device number with `@WHO-IS-ON` (decimal), then `@SINTRAN-SERVICE`,
`*CHANGE-DATA <number in octal>,I,Y,Y,N`, `DFLAG/` 1000, `CNTREG/` 44005, Esc to leave. On first
start NOTIS asks "What is your terminal type?": answer 93 (Tandberg TDV 2200/9S ND-NOTIS).
`machine.screen.text` reads the terminal's text screen (also over MCP), so a script can wait for a
prompt before it types.

## Options

| Option | Values | What it does |
|---|---|---|
| `graphics` | `fitted` (default), `none` | Whether the TD720 graphics board is in the terminal. |
| `cpu-speed` | `1` (default), `2`, `4`, `8` | How many times faster than the real terminal the 8085 and the graphics board's Z80 run. The host line, printer, keyboard and 50 Hz frame keep their real speeds. |
| `setup` | `sgr` (default), `tdv2115` | The set-up the terminal starts with when it has no saved set-up of its own. `sgr`: Graphic Rendition SGR, Extended Control Mode On, Modem Leased (the line comes back online by itself after the host cable is plugged in again). `tdv2115`: the older set-up, Graphic Rendition Attr., Extended Control Mode Off (TDV 2115 compatible), Modem Dialed (after a re-plug the online key is needed). A saved set-up (Make Switches Permanent) always wins. |

In an .ini script: `machine.start ID --args "--cpu-speed=4"`, or `machine.start ID --args "--setup=tdv2115"`.

## The set-up it starts with

A new terminal (no saved set-up file) starts with Graphic Rendition SGR, Extended Control Mode
On and Modem Leased: the 9 S's own mode, the owner's choice of 2026-12-07. These are bytes in the
emulated set-up chip that the firmware reads at power-on (`TDV2200Machine.FactoryParameters`);
the firmware is not patched and no key is pressed for it. The bytes are the ones the firmware
itself writes when those switches are set in its own set-up menu
(`Tdv2200DefaultSetupTests.DefaultSetup_IsWhatTheFirmwaresOwnMenuWrites`). With Modem Leased the
terminal goes back online by itself when the host cable is plugged in again
(`Replug_TerminalComesBackOnlineByItself`). The real terminal's factory set-up is the older one;
option `setup=tdv2115` gives that.

### Graphics from a fast host line

When a host sends graphics faster than the terminal draws them, the terminal's 256-byte input
buffer fills. What happens then is the set-up's choice, as on the real terminal: with
**Communication Handshake** at its factory value **Off** the firmware drops the extra bytes and the
picture breaks. For NOTIS-BG and other graphics hosts:

In the set-up menu, Communication Switches, set Communication Handshake to **XON/XOFF** or
**DTR** (the choices are Off, XON/XOFF and DTR).

The emulator's queue on the host line obeys whatever the terminal uses: after the terminal sends
XOFF, or while it holds DTR or RTS off, the bytes the host has already sent wait in the queue
instead of overflowing the terminal, and go in once the terminal is ready again. The host still
sees the XOFF or the signal. A real cable has no such queue (those bytes would be lost on the real
terminal), so this is help from the emulator. It is on while a host is attached to `serial0`.

Measured with the NOTIS-BG EX01/EX02 column chart at a true 19200 baud with XON/XOFF
(`Tdv2200GraphicsLinkTests.NotisBgChartAt19200Baud_WithXonXoff_DrawsTheSamePicture`): the picture
is exactly that of a slow replay at every CPU speed, also when the host ignores XOFF. With the
queue's help switched off (`HoldInputAfterXoff = false`) a host that obeys XOFF still gets the exact
picture, but a host that ignores it leaves 7,303 picture bytes wrong at factor 1, 6,699 at factor 2
and none at factor 4.
`cpu-speed` still makes the terminal draw faster in real time.

## ROMs

The firmware, the PROMs, the character generator and the keyboard ROM are **not in the package**.
The user puts the ROM files in `<data folder>/Machines/TDV2200/ROMs`, one file per chip, under one
of the names in the table. Every slot is required: with a file missing or wrong that chip is
empty, the slot is reported in the machine's ROM report, and the host shows which file to put
where instead of a running terminal. The display reads its characters from the loaded `u63` file.

| Slot | Chip | File names | Size | MD5 |
|---|---|---|---|---|
| u93 | 965090-24, firmware part 1 | `965090-24 -1-.27128.u93`, `u93.bin` | 16 KB | 6f4961cbcd83e53a961bfc311e66f3a5 |
| u32 | 965094-24, firmware part 2 | `965094-24 -3-.2764.u32`, `u32.bin` | 8 KB | 9552fe2a7a18acb3c70233cae73d9e99 |
| u27 | 965190, memory map PROM | `965190 -0-.82S129.u27`, `u27.bin` | 256 B | 258ea6e326013cced61fec35b3b65f8d |
| u55 | 961127, attribute PROM | `961127 -0-.82S131.u55`, `u55.bin` | 512 B | da55c95b991b2360f144ed4d3f61df85 |
| u63 | 965115, character generator | `965115 -2-.27128.u63`, `u63.bin` | 16 KB | 1c46e32bf277cc0fa5d95367b49580d4 |
| kbd | 965313, 4580 keyboard | `965313 -0-.2716.u8`, `keyboard-965313.bin` | 2 KB | 196f06270444166a040b291b88f37209 |
| u61 | 067141, graphics board firmware part 1 | `067141 92AF.2764.u61`, `u61.bin` | 8 KB | fdf91cda6786736df0c918ff8a9f84ee |
| u53 | 067142, graphics board firmware part 2 | `067142 229C.2764.u53`, `u53.bin` | 8 KB | 19a82d17491d8d94eb8b6ae834ac943c |

## Hardware facts

Every fact the machine rests on, with the ROM address or document it was read from:
`src/docs/tdv2200-9s-hardware-facts.md`.

## License

MIT, see `LICENSE`.
