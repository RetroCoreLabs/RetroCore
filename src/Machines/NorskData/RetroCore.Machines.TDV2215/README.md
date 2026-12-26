# RetroCore.Machines.TDV2215

Tandberg TDV-2215 terminal (TDV-2200 family; the ND-320 console of Norsk Data machines) on the
RetroCore NuGet stack. It runs the real TDV-2215 firmware (U31 + U32, checksummed by the power-on
test) on an Intel 8085.

## What is in the box

| Part | Package |
|------|---------|
| Intel 8085 | `RetroCore.CPU.Intel8080` (8085 mode, RST 5.5/7.5, INTR vectors, SID) |
| TMS9927 video timer | `RetroCore.Chips.TexasInstruments.Tms9927` |
| ER3400 EAROM (setup memory) | `RetroCore.Chips.GeneralInstruments.Er3400` |
| 2 x MC6850 ACIA (keyboard, printer) | `RetroCore.Chips.Motorola` |
| Z80 SIO/2 host line (channels A and B) | `RetroCore.Chips.Zilog` + `Adapters.Console.Zilog` |
| 8253 baud-rate timer | `RetroCore.Chips.Intel` |
| 82S129 memory mapper PROM, control ports, character generator display, printer line | `RetroCore.Machines.TdvFamily` (shared with the TDV 2200/9 S) |
| ND-320 keyboard (layout 129903) and its sounder, the firmware and PROM images | this package |

## Keys

- Setup menu: **Alt+M twice** (the MODE key, code 0xF8). Shift+F12 also sends MODE.
- **Enter** sends the keypad ENTER code (0xED), which is what the setup menu selects with.
  **Shift+Enter** sends the RETURN code (0xCD).
- Arrow keys, Home, F1-F8 (P1-P8), the numeric keypad, Escape (0xDB), Pause (BREAK), Print.
- Typed text (the host's text input and `kb.queue` / paste) is sent as its ASCII code, whatever the
  host keyboard layout: the 129903 keyboard sends ASCII for every printable key. Characters outside
  ASCII (Nordic letters) have no known code and are dropped.

## Clocks

The CPU runs at 2.4576 MHz and the 8253 baud-rate timer at 1.2288 MHz. The legacy machine used the
4.9152 MHz crystal for both. The firmware settles it: its divisor table gives 4 for 19200 baud with
the SIO in x16 mode (4 x 16 x 19200 = 1.2288 MHz), and its EAROM delay loops match the ER3400
datasheet only at 2.4576 MHz. At the old 1:1 ratio the firmware could not keep up with a 19200
stream and dropped text into its full 255-byte receive ring.

## Host line

The SIO channel A is console port `serial0` (channel B is `serial1`). It can be put on a real serial
port of your computer, dialled out over TCP, or left for `console.attach`.

The line is read by the transport's own thread, but the machine is one thread: the transport
writes the serial0 port, which queues the bytes, and `Run` delivers them to the SIO on the
machine thread (`DrainConsoleInput`, which the hosts call too). Nothing touches a chip from another
thread.

### A real serial port (COM11 at 115200)

Put the port on serial0, the terminal's host line, in whichever way suits:

- **The Serial Ports window:** `Machine ▸ Serial Ports…` in the Avalonia app. Pick the device,
  speed, data bits, parity, stop bits and flow control, press Apply to connect now, and Save to
  have it connect again the next time this machine starts. The card prints the `console.attach`
  command its settings are the same as.
- **The Cli:** `console.attach serial0 serial:COM11:9600:7E1`.
- **The config file:** the window writes a `Ports` section into
  `ROOT/Machines/TDV2215/config.json`, and each binding with `AutoAttach` connects on start.

A port that cannot be opened (wrong name, in use by another program) leaves the transport in the
Failed state and the machine runs without a line; the window and `console.transports` both show it.

The bit rate is the host port's only. Bytes are re-clocked into the emulated SIO at the speed the
terminal's own setup selects (Communication Switches, Transmission Speed, 19200 at most), so a host
port at 115200 does not garble anything, but a host that sends long bursts faster than the
terminal's own speed fills the terminal's 255-byte receive ring and text is lost, exactly as on the
real terminal. Either run the host side at the terminal's speed or turn on the terminal's
Communication Handshake (XON/XOFF) and let the host honour it.

**Set the terminal's own format to match the wire.** The line format exists in two places and both
have to agree: the host port's, set here, and the terminal's own, set in its setup menu. A real ND
line is 7E1, and a terminal left on 8N1 against it renders text that is mostly right and wrong in
places, which is a slow thing to diagnose because it looks like a rendering fault rather than a
setting. Measured on a live ND: 9600 with the terminal on 8N1 drew a damaged screen, and the same
line with the terminal on 7E1 drew it perfectly.

The other direction matters too. With the host port open as 8N1 against a 7E1 far end, every
received byte carries its parity bit in bit 7, which selects the graphics half of the character
generator, and every byte sent is rejected by the far end.

### Feeding it at a speed it can take

serial0 holds **4000 bytes**, about two seconds of the terminal's own 19200 line. A screen redraw
fits in that with room to spare, so a host that sends in bursts and then pauses is carried without
losing a character. It is not a cure for a host that never pauses: at 115200 in and 19200 out the
backlog grows by about 9600 bytes a second, and no buffer of any size survives that.

What stops a host is the terminal's own flow control, and it has two.

**Neither of the terminal's own signals can help, and it is worth knowing why.** The firmware
would transmit XOFF once 190 characters are waiting in its receive buffer (ROM 0x02F2), with XON
when it has caught up (0x0F3F), if the Communication Handshake switch is on. But the emulated line
hands it bytes at exactly the speed its own setup selects, so it never falls behind and never
reaches that threshold: the surplus from a faster host never reaches the terminal at all, it waits
in the buffer here. Measured in `Tdv2215FlowControlTests`. It has no DTR flow control at all; the
only firmware that touches DTR is the hang-up routine in U33 at 0x42A0.

**So the host has to be slowed at the wire.** Either set it to the terminal's own speed, which is
what actually works, or open the port with hardware flow control and let the driver stop it:

```
console.attach serial0 serial:COM11:115200:7E1:rtscts
```

Whether the terminal drives DTR as a handshake is decided inside the terminal, in its own setup
memory, by the firmware running on the emulated 8085. RetroCore has no setting for it and should
not have one: it reads the pin and does as it is told.

The terminal's own line tops out at **19200 baud**. The firmware's divisor table at ROM 0x0A78 has
twelve entries ending at 19200, and the setup memory's parameter byte 7 picks one of them; there is
no faster setting on a TDV-2215. **Run the host side at 19200 too.** A host at 115200 hands the
port bytes six times faster than the emulated line carries them, so the backlog grows for as long
as the host keeps sending: first the screen lags by about a second, and once the backlog outgrows
what the port can hold, text is lost and the bottom of the screen comes out as scattered
characters. A real TDV-2215 on such a line loses the same text. Either match the speeds or turn on
the terminal's Communication Handshake (XON/XOFF) and have the host honour it.

### A TCP host

`--host=... --port=...` (defaults: none, 9000) dials out with a TCP client, the same as
`console.attach serial0 tcp-connect:host:port`.

### The Online switch and the cable

The setup menu's Communication Switches page has an "Online" row with two choices. "Toggle" (the
factory setting, setup parameter byte 3 = 0x23) boots the terminal local: keys echo on the screen
and nothing goes out on the line. "Online" (byte 3 = 0x21) boots it for the host, but the firmware
does not trust the switch alone: it comes up in line mode 0, where it shows what the host sends
and drops every key, until SIO channel A reports DCD and CTS turning active through the chip's
external/status interrupt (handler at 0x03EB, line-state lookup in U33 at 0x4000 with its table at
0x387E). Then it is online (mode 2): keys go out on the line, nothing echoes locally. A saved setup
memory with Online set therefore looked dead in the emulator until the menu was walked once per
session.

The machine models the cable. While a transport on serial0 is open (the COM port opened, the TCP
client connected) the line settles for a couple of seconds, then CTS comes up and DCD about 80 ms
after it, so a terminal saved as Online is online shortly after boot, after every reset, and when
a host is plugged in later. Carrier deliberately waits for the power-on self test to finish: a
transition that arrives while the firmware is still programming the SIO is never noticed.

Carrier is put on both places the one wire reaches: the SIO's DCD input and the status buffer's
/CAR input. That is not belt and braces. The SIO's DCD only reaches the firmware as an
external/status interrupt, and an interrupt that lands while the firmware is busy elsewhere is
simply missed, which left the terminal offline at random; the firmware also POLLS /CAR in its
periodic task at 0x0530 and re-evaluates the line state from it, and a poll cannot be missed.

The terminal's own DTR takes no part in this. A host or modem asserts carrier whether or not the
terminal has raised DTR, and the TDV-2215 raises DTR only when its setup memory says to, so a
saved setup with that switch off would otherwise leave the line down for ever and the terminal
dropping every key. Losing carrier takes the terminal offline and it does not put itself back on
the line; a reset with the host still attached does. The regression tests are in
`Tdv2215KeyboardToHostLineTests`.

## Sound

The terminal has no speaker. The bell and the key click both belong to the ND-320 keyboard, and the
terminal asks for them over the keyboard line: operation 5 sounds the bell, which is what it does
when the host sends BEL, and operations 2 and 3 switch clicking on and off. Once clicking is on the
keyboard clicks under every key by itself.

`TdvBeeper` is that sounder. It is scheduled at the audio sample rate, so one tick is one sample and
a tone is counted out in emulated time, and it sits in the machine's mixer like any other sound
chip. The pitch and the lengths are chosen to sound like the terminal rather than measured from
one, and the source says so.

## Cursor

The setup menu's cursor shape drives BKCUR, control port 2 bit 2. Clear is the line cursor: the
cell's underline scan line (scan 11) inverted, blinking. Set is the block cursor: the whole cell
inverted, steady. CEN (bit 4) enables the cursor at all and VOF (bit 3) switches the whole picture
off; the firmware sets both the way it wants them, and the display follows the bits rather than
its own idea. All of that is the U55 attribute PROM's doing, see "Display".

## Keyboard line

The ND-320 keyboard talks to the terminal over a serial line into an MC6850 on RST 5.5. The keyboard
model sends one byte per character time (9600 baud, so 960 bytes per second) through the scheduler;
a lone key code goes out at once, a multi-byte reply such as the layout ID "129903" is queued. The
setup screen (MODE twice, Alt+M Alt+M) asks for that ID before it draws its menu.

RST 5.5 is a level input on the 8085. The ACIA keeps its IRQ line high while bytes remain, so the
machine re-asserts RST 5.5 from that level every instruction; otherwise a second byte that lands
while the first is still unread is never read and the keyboard goes dead (see
`Tdv2215KeyboardIrqTests`).

## Keys

The key codes come from the manufacturer's own table for this keyboard: layout code **129903**, in
"Keyboard Layout-Definitions 961299 -3-.txt" beside the keyboard ROM 961299 rev 3 in the TDV-2200
hardware archive. Every key has a normal, a shifted and a control code, and sends exactly one byte;
the 0xFF-prefixed control codes belong to the later ND-320 layout 531300, on a keyboard this
terminal does not have.

Four things a PC keyboard gets wrong on its own:

 - **Page Up and Page Down** press C47 ROLL UP (key code 0x0C) and C49 ROLL DOWN (0x17). This
   keyboard has no Page keys; rolling the screen is the nearest thing it does.
 - **Insert and End send nothing**, because there is no key for either. The other TDV-2215 keyboard
   (layout 129221 on keyboard 961292) does have INSCHAR, INSLINE, DELLINE and DELCHAR, and those
   codes were measured to do nothing in this terminal's firmware: nothing on the host line, and
   nothing on the screen of a local terminal.
 - **A PC's Backspace sends DEL (0x7F)**, the same as Delete, because SINTRAN erases on 7F; the
   left arrow sends 0x08 (the same in every TDV emulator, decided 2026-12-11). On the terminal's own
   keyboard E13 Backspace (0x08) and B47 Left (0xB4) both reach a host as 0x08: the firmware
   converges them, while the other three arrows keep codes of their own (0x18 right, 0x1C up,
   0x0B down). Tests `PcBackspace_SendsDel7F`.
 - **A PC's Tab is tab right** (0x09, shifted 0x99), and Ctrl + Tab sends 0x09 as the TAB key left
   of Q does. Test `PcTab_IsTabRightA49_AndCtrlTabSendsF47`.

`TdvKeyboard.SendKeyCode` presses a key by its code, for the keys with no PC equivalent at all:
DEL CHAR, ER LINE, ER PAGE, TAB LEFT and the rest.

### The on-screen keyboard

The machine describes its keyboard to the host (`IVirtualKeyboardMachine`), so the host's virtual
keyboard shows the TDV-2200 keyboard with layout 129903: the function row with P1 to P8, DEL CHAR,
CLEAR and LINE; the four typing rows with Å, Ø and Æ where a Norwegian keyboard has them; the 3 x 7
editing cluster (ER LINE, ER PAGE, SI SO, ROLL up and down, the arrows, home, tab left and right);
and the 5 x 7 keypad with ESC, CSI, MODE and BREAK along its top. Every key sends the code the
manufacturer's table gives it, its shift code when SHIFT or LOCK is latched, its control code when
CTRL is; the blank caps that do have a code show the code in hex. Keys with no code in the table
(CLEAR, CAPS) are drawn and do nothing.

Those keys reach the machine as key codes, not as characters: `KeyOutput.Code` on the key,
`IKeyCodeMachine.SendKeyCode` on the machine, and the host's controller and dispatch carry the
code between them. `TdvKeyboardLayout` builds the picture; `Tdv2215VirtualKeyboardTests` holds
every code and presses the keys end to end.

## ROM images

Every image in `Tdv2215Roms` is byte for byte the dump it came from, and `Tdv2215RomImageTests`
holds each one to its chip's size and its checksum: U27 the mapper PROM (961125, 82S129), U31 and
U32 the firmware (961264-10 and 49032-2-11, 2764), U33 the EPROM (49032-11-3, 2716), U55 the
attribute PROM (961127, 82S131), U63 the character generator (961133, 2732) and U67 (961126,
74S471). A checksum failing there means an image was edited: fetch the dump again rather than
adjust the number.

The six chips the machine reads (U27, U31, U32, U33, U55, U63) are also ROM slots, so the host's
ROM Manager (Machine, ROMs) lists each one with its expected size and MD5. A dump in the machine's
`ROMs` folder under the archive's own file name (`961133 0.2732.u63`) or a plain `u63.bin` is used
when it verifies; a file of the right size with other contents is reported as a checksum mismatch
and the built-in dump stays, so a stray file cannot change the firmware without being asked. To
run a different dump, pick it as an override in the ROM Manager (or pass it to the CLI), which is
used as it is. With an empty folder every slot reads "missing" and the machine boots on the
built-in images, which is the normal state. `Tdv2215RomSlotTests` holds all of that.

### Where the dumps came from

All seven images are in the repository (`src/Roms/Tdv2215Roms.cs`); the user needs to supply
nothing. They were taken from the Tandberg ROM collection on GitHub, folder
<https://github.com/Supermagnum/Tandberg/tree/main/TDV-2200/ROM-Files/TDV-2200%20Base%20Unit%20TDV-2215>,
which holds all seven files under the names below (plus two pictures of the U63 font). That
collection does not say who read the chips; its README links
<https://sites.google.com/site/tingox/tdv2200> as its source site. The collection is marked
CC-BY-SA-4.0, but it does not say whether that covers the ROM images, so the licence of the images
is **not known**. The checksums are of the arrays in the source, and each MD5 is the one the slot
checks.

| Chip | File name in the collection | Size | MD5 | SHA-1 |
|---|---|---|---|---|
| U27 mapper PROM 961125 (82S129) | `961125.82S129.u27` | 256 | `73092bda107fc93dc4d823965200c77c` | `73be0667f647e9c16860a25cf486b00e3a33e499` |
| U31 firmware 961264-10 (2764) | `961264-10.2764.u31` | 8,192 | `05eea96a41fac2df9d013993e93b620d` | `173f99aa249a7a0c511601fffa343735ffec4086` |
| U32 firmware 49032-2-11 (2764) | `49032-2-11.2764.u32` | 8,192 | `a4a2204128035f625e55728d9ceac725` | `4feba015a3875059f3b01526f5088d9f3a12e29a` |
| U33 firmware 49032-11-3 (2716) | `49032-11-3-.2716.u33` | 2,048 | `3b9944985133412bfb48144aafe3e53c` | `6f33a9828c89fa23f413dc0b7ae6c70ce6598a3e` |
| U55 attribute PROM 961127 (82S131) | `961127.82S131.u55` | 512 | `da55c95b991b2360f144ed4d3f61df85` | `f8b8ef96080a0b51a8c6bd6a7f334dce40349a16` |
| U63 character generator 961133 (2732) | `961133 0.2732.u63` | 4,096 | `096a19fea6b4adff899852b7b1660747` | `5cb3ba788848832878b1575735605e3893b208c2` |
| U67 PROM 961126 (74S471), stored, not read by the machine | (same folder) | 256 | `0b8e329b195fbe6c978d8f2dff9586f3` | `787e08896b0a897d147bb5438fb14a897aa4bf7f` |

The same source file also keeps three TDV-2200 images (`U32_2200`, `U33_2200`, `U63_2200`) that
are switched off at compile time and never built. Their comment names
<http://heim.bitraf.no/tingo/td/tandberg-tdv-2200-9.html> as their source; that page was not
opened to confirm it. Licence not known.

The underscore at 0x5F in U63 is lit on all sixteen rows, and it is the only glyph in that image
with any data in rows 14 and 15, which the hardware never displays. That is what the real chip
contains, confirmed against the archive dump, so the terminal draws a solid block where an
underscore belongs. Nothing here patches it.

## Display

The character generator draws 80 x 25 cells of 8 x 14 dots from the U63 ROM. The firmware scrolls by
rotating rows in the 2 KB character RAM and advancing the TMS9927's first displayed row with its
up-scroll command; the display follows that row, so screen row y shows RAM row (y + first) mod 25.
The cursor row register holds a RAM row too, so the cursor is drawn relative to that first row.

Double-width lines (attribute 0xE, used by the setup headers and DWL lines) draw each glyph
sixteen dots wide over its own cell and the trailing space the firmware stores with it.

### The attribute generator: U55

What a cell looks like on any scan line is a lookup in the U55 attribute PROM (82S131, 512 x 4,
dump 961127), exactly as the board wires it. The wiring is read from sheet 3 of the KiCad redraw of
the mainboard schematic (the `tandberg-tdv2200-series` repository, "re-created from a paper copy"):

| PROM input | Signal | Where it comes from |
|---|---|---|
| A0 | BLKFRQ | the blink divider, a 74LS390 clocked by VSYNC: 20 frames a period, high for 8 |
| A1..A4 | AB0..AB3 | the cell's attribute from the attribute RAM |
| A5 | UNLIEN | the underline scan line, 11 (RS0, RS1 and RS3 set, RS2 clear, with strap SW27) |
| A6 | /CURSEN | low when the cursor is on the cell and CEN (control port 2 bit 4) is set |
| A7 | VON | high while VOF (bit 3) is clear and the beam is in the picture |
| A8 | BKCUR | control port 2 bit 2 |

and the four outputs, latched with the character, are ELONG (bit 0, double width), INVERT (bit 1),
visible (bit 2 low is INVIS) and normal intensity (bit 3 low is LOWINT). The dump gives the
attribute bits the meanings the probe tests had found by feeding the firmware: 1 inverse video,
2 low intensity, 4 underline (invisible and inverted on scan 11: a solid line), 8 blink (shown while
BLKFRQ is high), 0xE double width, 0xF invisible. It also says things nobody had guessed: a blinking
underline (0xC) blinks the line and keeps the character; blink with inverse (0x9) alternates normal
and inverse video instead of hiding; the block cursor is drawn at full intensity whatever the
cell's attribute; VOF shows the same all-invisible entry for every cell, which is how the firmware
blanks the picture. `Tdv2215AttributePromTests` holds each of those on the screen.

The blink rate is the one thing the two sources disagree on: the service notes say "one sixteenth
of VSYNC, 3.12 Hz", the schematic's 74LS390 divides by 2, 2 and 5, which is 2.5 Hz at 50 Hz with the
signal high for 8 frames and low for 12. The schematic is followed. Whether strap SW27 is fitted
(scan 11 alone, as the service notes describe the line cursor) or open (scans 9 and 11 both) has not
been checked on a real terminal; scan 11 alone is modelled.

The host selects attributes with SO code SI (code 'A' inverse, space low intensity, 'Q' underline,
'0' blink, 'a' invisible, 'q' normal) or, once the GRM switch is at SGR, with CSI p m (2, 4, 5, 7,
8). The board has two independent write enables, CHRW for the character RAM and ATRW for the
attribute RAM, and the firmware paints attributes onto existing text with ATRW alone.

## The line self test

The power-on test at ROM 0x0C38 checks the line interface before anything else uses it. It clears
/BAC (control port 2 bit 6), which loops the interface back on itself, then:

 - writes WR5 three times through ROM 0x0CCD with DTR and RTS in turn and reads the status port
   back, so the modem control outputs are seen to reach the modem status inputs. A miss is error
   **0x12** (ROM 0x0CA4).
 - transmits 0x55 on channel A and reads it back, then 0x2A. Nothing coming back is error **0x14**
   (0x0CA9); the wrong byte coming back is error **0x13** (0x0CAE).

The number on the screen is hexadecimal. The other error path worth knowing is the setup-table
walk at ROM 0x0B63, whose number is the failing record's setup-memory address less 0x50; that one
leaves the address in RAM 0x5E03, which is how the two are told apart.

A looped-back line interface is disconnected from the line in **both** directions. The machine
holds the host off the receiver through `Z80Sio2ChannelConsole.LineLoopback` while /BAC is
asserted, and keeps the test's own bytes off the line. What the host sent meanwhile waits in the
port's 4000-byte ring and is delivered when the test is over, so nothing is lost. Leaving the line
connected during the test is what made the terminal stop with "ERROR NO.:13" whenever its serial
port was plugged in at switch-on: the host's next character was in the receiver where the
firmware expected to read back its own.

## Line mode: local versus online

With the factory setup memory the terminal boots in **local** mode: keys echo on the screen and
nothing is sent. The "Online" switch has two positions, "Toggle" (factory; the keyboard's LOCAL
key switches between local and online, and its code is not known here) and "Online" (always
online). To go online:

1. Alt+M, Alt+M opens the CONFIGURATION MENU. Cursor down twice to "Communication Switches", ENTER.
2. Cursor down twice to "Online", ENTER; the choices "Online / Toggle" appear on the bottom row.
   Cursor left to "Online", ENTER. The row now reads `*Online`.
3. ESC to the CONFIGURATION MENU, ESC again to the CONFIGURATION EXIT menu, ENTER on "Make Switches
   Permanent", then ESC. The terminal is online (`Tdv2215LineModeDiagTests` walks this path).

A Norsk Data host (PED, SINTRAN) needs the terminal's "Extended Control Mode" Function Switch on
as well; with it off the terminal is in TDV-2115 compatible mode and the host's ESC and CSI
sequences show as text. `Tdv2215ExtendedControlTests` shows the difference.

The firmware keeps the mode in a byte at 0x5DF8 (1 local, 2 online, 0 keys dropped), derived from
the setup parameters by the U33 EPROM code. A wrong combination of Communication Switches leaves it
at 0: every key is silently dropped although the host's output is still shown. "Reset to Initial
Switches" in the CONFIGURATION EXIT menu, or deleting `Nvram\er3400.bin` while the app is closed,
returns to the factory parameters.

## Setup memory

The ER3400 contents live in the machine's NVRAM folder as `Nvram\er3400.bin` (512 packed bytes,
two four-bit words per byte). They are written when they change: once a second of emulated time while
the terminal runs, and again when the machine is reset, stopped or closed. The
factory image programs the power-on test table `80 A4 A4 92 00 x11 80` at bytes 0x50..0x5F: the
firmware checksums U31, U32 and U33, whose bytes sum to 0xAA. See
`DOCS/TDV2215_ER3400_EAROM_ANALYSIS_2026-09-02.md` in the RetroCore repository.

## Usage

```csharp
using RetroCore.Machines.TDV2215;

TDV2215Machine machine = new TDV2215Machine();
machine.Run(1_000_000);
```

## License

MIT License - see [LICENSE](LICENSE)

## Test reports

Every long `[Explicit]` test of this package (a boot, an install, a ROM start-up) writes a Markdown report of its last run, passed or failed, to `Machines\TDV2215\Reports\<test name>.md` in the RetroCore media folder, with its settings, steps, measurements, the reason it passed or failed, and links to its pictures (`Machines\TDV2215\Screenshots\`), recordings and logs. See [OS-Test-Reports.md](../docs/OS-Test-Reports.md).
