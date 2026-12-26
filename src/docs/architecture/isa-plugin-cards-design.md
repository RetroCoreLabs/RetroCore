# ISA plug-in cards - design

Where the cards live (2026-11-18, Ronny's decision in the PC/XT plan section 8): every card class
is in ONE shared package, `RetroCore.Devices.Isa`, used by every PC-family machine. They were in
the PC/AT package (`Machines.PCAT`) until then; the move changed no card id, jumper, saved card
list, .ini line or help text. The Sound Blaster 2.0 stays in `RetroCore.Chips.Creative`. Where this
document says a card is "in Machines.PCAT" or "in the PC/AT package", read `RetroCore.Devices.Isa`.
The card-list code of the board (`PcAtMachineBase.IsaCards.cs` and `.Printers.cs` below, now
`PcFamilyMachineBase.IsaCards.cs` and `.Printers.cs`) moved the
same day into the PC-family board base, `RetroCore.Machines.PcFamily` (`PcFamilyMachineBase`); a
machine gives only its data (slot widths, default card list, cards built around its own chips,
how a slot reaches its interrupt and DMA controllers). The PC/AT's older card settings stay in
`PcAtMachineBase.IsaCards.cs`.

Status: phase 1a BUILT (2026-11-15): package `RetroCore.Buses.Isa` (the name follows NAMING.md's
`Buses` family, not the `RetroCore.Bus.Isa` written below) with the card, slot and jumper
contracts, the three attributes, the clash check and the card catalogue; the PC/AT serial ports
are `PcSerialCard`s in its slots. Built later: bus tracing (phase 1b), ROM lookup for cards
(section 3, built on 2026-11-16 for the Sound Blaster 2.0, the first card with a ROM) and
`MapOptionRom` (built on 2026-11-18 for the video card). The AST FourPort and the AdLib (card `adlib`,
`AdLibCard`, now in `RetroCore.Devices.Isa`: 388h-389h, no jumpers, no IRQ; an `adlib=` line in an older .ini is turned into
the card once) were built on 2026-11-16. So was the IBM Parallel Printer Adapter (card `parallel`,
`ParallelPrinterAdapterCard`, now in `RetroCore.Devices.Isa`: 378h or 278h by jumper J1, IRQ 7 at both, built from the IBM Computer Technical Reference, August 1981, p.2-65 to 2-77 and logic p.D-22 and D-34; its printer listed for the printer window; in the PC/AT default card set since later on 2026-11-16, slot 3). The IBM Game Control Adapter was built on 2026-11-17 (card `gameport`, `GameControlAdapterCard` in Machines.PCAT, from the same book, p.2-117 to 2-122, logic p.D-49 and the BIOS listing p.A-17, with the Philips NE558 Quad timer sheet): port 201h only, no jumpers, no interrupt; a write fires the four one-shots, each lasting IBM's 24.2 us + 0.011 us per ohm measured on the machine's clock (emulated nanoseconds, which go on over a machine reset, as the card ignores RESET DRV); a read gives the four buttons on bits 7-4 and the one-shots on bits 3-0. The host's game controllers 0 and 1 are joysticks A and B. Not in the default card set. The Sound Blaster 2.0's joystick port is not this card and is still not built (its BUGS row). Measured while testing: the Award 286 and DTK 386 BIOSes look only
at COM1 and COM2, so the BIOS table and DOS show two ports even with four cards. The rest of
this page is the design as written on 2026-11-12. Decisions are at the end.

Phase 2 BUILT (2026-11-15): the card list `IsaCardSetup` with the `--isaN=` arguments
(`--isaN=CARD[,JUMPER=VALUE...]`, `--isaN=empty` and `--isaN.portM=CONNECTION`), the saved `IsaSlots` list, the
Cards and Ports tabs of the machine settings window, and the `isa.slots` / `isa.cards`
commands. The PC/AT default card set was decided on 2026-11-16 (decision D8) and is set in one
place, `PcAtDefaultCards`.

Decision D5 BUILT (2026-11-16): a card moved to another slot takes its serial port settings
along, in the window and in the `--isaN=` card list. `IsaCardSetup` keeps what a card taken out
of a slot had and gives it to the next card of the same kind put in, or to one of that kind put in by
the change just before with nothing set yet, so the move works in either order; a card that has
been in its slot for a while never takes another card's settings. In the window the jumpers go
along too; in the text form (`--isa1=empty --isa5=serial`) only the port settings do, and the
jumpers are what the `--isa5=` line says, as for every `--isaN=` line. The .ini form is
unchanged: one `--isaN=` line per slot, with its `--isaN.portM=` lines after it.

Options rule (Ronny, 2026-11-12): every runtime option must be in the machine's .ini file (a line
of its startup script) and in the help; a command-line flag is NOT required for every option.
Where this page says "flag, ini key and help line", read it that way.

Next: phase 1b (the ISA bus traced with the new recorder), then the AST FourPort.

AST FourPort BUILT 2026-11-16 (`AstFourPortCard`, `AstFourPortPorts`, now in `RetroCore.Devices.Isa`), from
AST's own manual: "Async Cluster Adapter User's Manual", 000344-001A, June 1986,
http://www.bitsavers.org/pdf/astResearch/000344-001A_Async_Cluster_Adapter_Jun1986.pdf (the
FourPort is AST's Async Cluster Adapter, board CC-832, four NS16450s; AST's FourPort/DOS
utilities, P/N 910139-001, use both names for the one card). Card id `fourport`, 8-bit, not in the
default card set. Switches and factory settings as the manual's table 2-1: compatible mode,
SW3-2 ON (2B0h-2BFh, COM1 and COM2 at 3F8h and 2F8h), IRQ 2, sharing off. The interrupt
register is at base + 1Fh (channel 4's scratch address): bit n reads 0 while channel n+1
interrupts, bit 7 is the Global Interrupt (manual figures 4-1 and 4-2). The four ports appear in
the Serial ports list as ports 1 to 4 of the card, with consoles tty8 upward. Interrupt sharing
between two boards, and the cases no source describes, fail with "not modeled yet"; they are in
Nuget/BUGS.md ("AST FourPort").

NE2000 (section 5b) BUILT 2026-11-15: the DP8390 is in the package
`RetroCore.Chips.NationalSemi`. It was built as a second package under the new chip naming, beside
the old-named one that held the NS16550; on 2026-12-22 the two were merged into
`RetroCore.Chips.NationalSemi`, which is the package this page means below. The card is
`Ne2000Card` (now in `RetroCore.Devices.Isa`), card `ne2000`. Defaults decided by Ronny on
2026-11-16: the card's own factory settings are 300h and IRQ 3; the PC/AT's default card list
fits it on IRQ 2 (IRQ 9 on the AT) so it does not clash with COM2; the station address is
Novell's prefix 00:00:1B and three random bytes, made once per machine and kept with the machine:
in the desktop app it is kept with the setup (`Setups/<board>/.in-use/Nvram/` for the running machine, `Setups/<board>/<setup name>/Nvram/` for a saved setup); retrocore-cli keeps it in `Nvram/ne2000-mac-ID.bin` in the machine's home folder. A second NE2000 gets bytes of its own.
`EthernetManager` gained `Unregister` for a card taken out. Operating systems ping the test gateway through it: Slackware 3.3
and ELKS 0.9.2 (`PcAtNe2000OsTests`, commit 8141f72fe) and Windows 95 (commit 3f80b68d0). The
NE1000 is built 2026-11-19 (`Ne1000Card`, card `ne1000`, the same code in
`NovellEthernetCard` at 8 bits) and pings from the AT's 8-bit slot 7. Not built: the boot ROM
socket.

## What Ronny asked for

- A new kind of thing that is not a chip: a **plug-in card** for the PC's ISA bus. A card is a
  board with several chips, I/O ports, memory windows, maybe an option ROM, interrupt and DMA
  lines, and jumpers.
- Cards are set up **per machine**. A card's own information tells the machine which ROM file it
  needs, and the machine finds it in its ROM folder (or a ROM folder shared by the PC family).
- Every setting a card has (I/O address, memory address, IRQ, DMA, ROM) shows up, **with its
  default**, in the machine's configuration window.
- Every machine with an ISA bus lets the user put **any card in any slot**.
- A new machine starts with a **working default set** of cards (graphics, sound, serial, ...).
- **View -> Bus activity** can show the **ISA** bus: every card access (ports, memory windows,
  IRQ, DMA), for analysis and debugging. The **MCP** can read the same. Both can switch tracing on
  and off and set **filters**, and when nobody watches the cost on the hot path is as close to
  zero as possible.

## What exists today (measured 2026-11-12)

Machines:
- Four AT models (`pcat286`, `pcat386`, `pcat486`, `pcat486-cs4031`) all derive from
  `PcAtMachineBase` and share the folder `Machines/PCAT`. The XT-like machine is
  `Machines.PCXT` (MDA or CGA, an XT-IDE ROM), built differently.
- Everything that was a card on a real AT is hard-wired in `PcAtMachineBase`: the VGA card
  (ports 3B0-3DF, memory A0000-BFFFF, its ROM forced to C0000), the four COM ports (fixed address
  and IRQ tables), both IDE channels, the floppy controller (DMA 2), the AdLib (a yes/no option at
  388h; an ISA card since 2026-11-16). There is no parallel port, game port or network card (the parallel port and the NE2000 exist
  since 2026-11-16 as ISA cards, not on the board, and the game port since 2026-11-17).
- Optional hardware is switched with `[MachineOption]` attributes on the class and parsed by hand
  in `ConfigureFromArgs`.

ROMs:
- `[MachineRom]` (slot, files, sizes, MD5, required) is declared per concrete machine class (not
  inherited). `RomManager.Resolve` searches the overrides, then `roms.override.json`, then the
  machine's `ROMs` folders. The four AT models already share one folder; a section keyed by model
  Id in the override file wins over a shared line. There is no ROM folder shared across machine
  folders.

Configuration:
- Options are fixed per machine type at compile time (reflection on attributes). Kinds: Bool,
  Enum, Int, Text, File, and Choice (a dropdown where each value can carry its own number or text
  fields). Saved per model in `Machines/<Folder>/config-<MachineId>.json` as a flat name-value
  map; defaults are never written (the window shows the attribute's Default).
- Missing for cards: per-field defaults, dropdown fields (I/O base, IRQ, DMA), hex numbers, a ROM
  file field, a value list that depends on another setting, grouping (one section per slot), a
  conflict check, and options decided at run time.

Card ideas already in the code:
- `IExpansionCard` / `IExpansionHost` / `IExpansionPort` (Machines.Base, used by the Dragon): the
  card installs itself through a host. One slot, no DMA, no declared resources.
- Sun4m SBus (`Sun4mSbusSlot`, `ISbusCard`): numbered slots, `Plug`, refusing a second card,
  per-slot interrupt, bus-master DMA. Cards are hard-coded.
- IEC device slots (design `iec-device-slots-design.md`, `IIecBusMachine`): a catalogue of
  device kinds, a factory, attach and detach, and the choice per address saved in the config.
- The legacy ND-100 code turns a thumbwheel (jumper) setting into address, ident code and
  interrupt level, and refuses two devices on one setting.
- None of them declares its resources before it is installed, models jumpers as settings,
  checks two cards against each other, or scans option ROMs.

Bus activity:
- The window asks each machine for its buses (`DebugBuses.Register(name, BusKind, bus)`); kinds
  are Memory, Iec, Scsi, Ata, Econet. PC/AT port traffic already shows in the Memory view.
- Cost when nobody watches: two or three null or bool checks per port access, cheaper than the
  port lookup itself (a linear walk of the I/O devices).
- Missing: an ISA entry, IRQ and DMA tracing (the 8259 and 8237 have no trace events; DMA memory
  cycles are recorded as plain reads and writes), any MCP or CLI tool for bus traffic, and filters
  that stop traffic being recorded (the window's filter only changes what is drawn).

## Facts about the real bus (to be checked against the IBM PC AT Technical Reference)

- 8-bit slot (PC/XT): IRQ 2-7, DMA 1-3. 16-bit AT slot adds IRQ 10, 11, 12, 14, 15 and DMA 0, 5,
  6, 7 (5-7 move 16-bit words); the 8-bit IRQ 2 pin is IRQ 9 on an AT.
- Cards use I/O 100h-3FFh; most decode only A0-A9.
- Option ROMs live in C0000-EFFFF. The BIOS scans in 2 KB steps for 55h AAh, a length byte in
  512-byte blocks and a byte sum of 0, then calls offset 3. Video at C0000 is done first.
- Typical cards and their jumper choices (factory default first):
  - VGA: ports 3B0-3DF, memory A0000-BFFFF, ROM C0000; IRQ 2/9 usually off.
  - Serial: COM1 3F8/IRQ4, COM2 2F8/IRQ3 (COM3 3E8, COM4 2E8 by convention).
  - Parallel: 378/IRQ7, 278/IRQ5, 3BC (on the MDA card). The IBM Parallel Printer Adapter itself
    uses IRQ 7 at both 378h and 278h (logic p.D-34: the IRQ line is fixed); IRQ 5 for 278h is a
    convention of other cards.
  - AdLib: 388h fixed, no IRQ, no DMA.
  - Sound Blaster 2.0: 220 or 240; IRQ 2, 3, 5, 7 (factory 7); DMA 1 (Creative/Tandy faxback
    03162). The plan's "IRQ 5" came from an example in Creative's guide and is corrected here.
  - Sound Blaster 16: 220/240/260/280, IRQ 2/5/7/10, DMA 0/1/3 and 5/6/7, MPU-401 300/330.
  - NE2000: 300 (and 280, 2C0, 320, 340, 360), IRQ 3 and others, boot ROM C8000-D8000 optional.
    Checked in section 5b: the Novell board itself offers 300/320/340/360 and IRQ 2-5 (factory
    300, IRQ 3); the other values are clone cards.
  - Game port: 201h fixed. The IBM Game Control Adapter decodes all of A9-A0 (logic p.D-49):
    201h only, no jumpers, no interrupt, no DMA.
- Later Plug and Play ISA cards have no jumpers; the BIOS or OS writes the resources through ports
  279h/A79h. This design allows it later if every resource stays changeable at run time.

## The design

### 1. The card (new, in Machines.Base or a new `RetroCore.Bus.Isa` package)

```
[IsaCard(Id = "sb20", Name = "Sound Blaster 2.0", Maker = "Creative Labs", Model = "CT1350",
         Year = 1991, Width = IsaSlotWidth.Bits8)]
[IsaJumper("io",  "I/O address", Choices = "220|240",     Default = "220", Hex = true)]
[IsaJumper("irq", "Interrupt",   Choices = "2|3|5|7",     Default = "7")]
[IsaJumper("dma", "DMA channel", Choices = "1",           Default = "1")]
[IsaCardRom("dsp", Files = new[] { "ct1351v202.bin" }, Sizes = new[] { 4096 }, Required = true,
            Description = "...")]
public sealed class SoundBlaster20Card : IIsaCard { ... }
```

- `[IsaCard]`: identity (like `[Chip]`), the slot width it needs, and a short description.
- `[IsaJumper]`: one per jumper or switch: a name, a label, the **list of real choices** (from
  the card's manual), the factory default, and whether it shows in hex. A card's settings are
  only these choices, so every one becomes a dropdown (the house rule: no text boxes for
  structured settings).
- `[IsaCardRom]`: the ROM slots of the card, with the same fields as `[MachineRom]`.
- `IIsaCard.GetResources(settings)`: given the jumper values, the card returns what it will claim
  (port ranges, memory windows, option-ROM address and size, IRQ lines, DMA channels). This is
  pure: it runs **before** the card is built, so two cards can be checked against each other in
  the configuration window and before boot.
- `IIsaCard.Install(IIsaSlot slot, settings, roms)` and `Uninstall()`: the card wires its chips
  through the slot. `Reset()` follows the bus RESET line.

### 2. The slot and the bus (new, modelled on `IExpansionHost` and `Sun4mSbusSlot`)

- `IsaBus` belongs to the machine: the number of slots and the width of each (an IBM AT has
  eight: six 16-bit and two 8-bit; the count per board comes from the board's manual).
- `IIsaSlot`, handed to the card:
  - `MapIo(first, last, IIsaIoHandler)` and `MapMemory(first, last, IIsaMemoryHandler)`,
  - `MapOptionRom(address, bytes)`,
  - `SetIrq(line, level)` (the bus combines cards on one line, as the COM ports do today),
  - `AttachDma(channel, IDmaPeripheral)` and `SetDmaRequest(channel, level)` (the table that was
    added for the floppy, extended to 16-bit channels when the 8237 gets its 16-bit path),
  - `Clock(device, hz, name)` (the scheduler) and `AddSound(ISoundChip)` (the mixer).
- An 8-bit card in a 16-bit slot sees only the 8-bit lines; a 16-bit card is refused in an 8-bit
  slot.
- What stays on the motherboard: PIC, PIT, DMA controllers, RTC/CMOS, keyboard controller, ports
  61h and 92h, the chipset.

### 3. ROMs

- A card's ROM slot is resolved by `RomManager` under the name `<cardId>.<slot>` (for example
  `sb20.dsp`, `vga.bios`), so the existing override file and `--rom:` overrides work unchanged.
- Search order: overrides, `roms.override.json`, the machine's `ROMs` folder, then a **shared ROM
  folder for ISA cards** (decision D2), so one VGA BIOS or DSP image serves every PC model.
- The shared folder and the machine's folder are searched **with their subfolders**, so a user
  may keep each card's ROMs in a folder of its own (for example `ROMs/sb20/`) or all in one.
- Option ROMs are placed where the card's jumpers say, and the BIOS finds them by its own scan.
- Built 2026-11-16: `RomManager.ResolveSlot` does the search above; the shared folder is
  `IsaCards/ROMs` in the machines folder (`IsaCardRoms.SharedFolderName`). The PC/AT resolves
  each `[IsaCardRom]` of a card before fitting it; a required ROM that is not found leaves the
  slot empty with a problem in plain words (`CardSetupProblems`), and `--rom:<cardId>.<slot>=PATH`
  fits the card again with the named file.
- Built 2026-11-18 with the video card: `IIsaSlot.MapOptionRom(address, image, name)` puts a
  card's ROM in the memory map through the board (`IIsaBoard.InstallOptionRom`); the window must
  be one the card claimed with `AddOptionRom`, and the ROM comes off with the card. Card memory
  goes the same way (`IIsaBoard.AttachMemory`): on the 486 CS4031 board the chipset passes it to
  the cards, one memory window and one ROM ("not modeled yet" for a second). The video card's
  BIOS is still the machine's `vgabios` ROM slot, not a `vga.bios` card slot: each model names
  its own file (the 286 has none, and a card slot would find a shared file and give it one).

### 4. The card catalogue

- Cards are found by their `[IsaCard]` attribute in the loaded packages, like machines are. The
  slot dropdown lists only cards that fit the slot width and the machine family.

### 5. Configuration

- A new section in the machine config file, structured instead of the flat option map:
  `"IsaSlots": [ { "Slot": 1, "Card": "vga", "Jumpers": { } }, { "Slot": 2, "Card": "sb20",
  "Jumpers": { "io": "220", "irq": "7", "dma": "1" } } ]`.
  Only values that differ from the default are written.
- Each machine declares its **default card set**, used when no config exists yet. The PC/AT's
  (Ronny, 2026-11-16): COM1 in slot 1, an NE2000 in slot 2 (a free 16-bit slot) on IRQ 2, the
  IBM Parallel Printer Adapter in slot 3 at 378h and IRQ 7 (LPT1; added later the same day), COM2
  in slot 7. An NE2000 with no host network chosen is simply not connected; that is no error. A
  Sound Blaster left at IRQ 7 shows the sharing warning with the printer card; that is accepted.
  The PC/XT, when built, gets the parallel printer card in its default set too.
- The machine settings window gets a **Cards** tab: one row per slot with a card dropdown
  ("empty" included), and under it the card's jumpers as dropdowns with the factory default
  shown. A conflict (two cards on one port range, IRQ, DMA channel or memory window) is shown on
  the row in plain words, in red, but Save and boot are still allowed (decision D4): real PCs
  shared some lines (two printer ports on IRQ 7), and real clashes must be reproducible.
- The same section reaches the machine as `--isa<N>=<card>[,jumper=value...]`, so the CLI host and
  scripts can set it too (the house rule: every option as a flag, an ini key and a help line).

### 5a. Serial ports found from the cards

- Today each PC/AT serial port already has a connection setting (`SerialConnectionSetting`):
  terminal tab, telnet server on a TCP port, telnet client to a fixed host:port, virtual modem,
  serial mouse, or nothing. But the ports are four fixed options, `tty0` to `tty3`
  (`PcAtMachineBase`), so a card cannot add ports of its own.
- New: a card **reports its serial ports** (`IIsaCard.GetSerialPorts(settings)`: a name per
  port, the UART behind it). The machine collects the ports of every fitted card and the
  configuration window builds a **"Serial ports" list** from them (decision D6): one row per
  port, showing the card and slot, the name the guest sees (COM3, /dev/tty2a), and the existing
  connection dropdown. A new port starts as a terminal tab.
- A port's setting belongs to **the card and the port number**, for example "slot 3, port 2"
  (decision D5). Moving a card to another slot carries its port settings along; fitting another
  card shifts nothing. Saved in the slot's entry:
  `{ "Slot": 3, "Card": "ast-fourport", "Jumpers": { }, "Ports": { "2": "tcp-server:2323" } }`.
- On the command line: `--isa3.port2=tcp-server:2323`. The old `--tty0` to `--tty3` flags keep
  working for the motherboard-style ports while those still exist.
- **Multi-port cards**, so four lines do not take four slots. The first is the **AST FourPort**
  (decision D7): four 16450-class UARTs on one card sharing one interrupt, plus a register
  that tells the driver which port raised it. Drivers exist in SCO Xenix/Unix, Linux and
  OpenBSD; base 1A0h or 2A0h by jumper, IRQ 2 to 7 by switch, interrupt sharing by switch
  (OpenBSD ast(4)). The register's offset and bit layout and the card's own manual were found
  on 2026-11-16 and the card is built; see the status at the top of this page.

### 5b. Network card: NE2000 and NE1000

Researched 2026-11-12. Nothing is built. No DP8390 code exists anywhere in the repository today
(searched the NuGet tree and the legacy `Emulated.*` tree); the network chips that do exist are
the AMD Am7990 LANCE (Sun-3, Sun-4c, Sun-4m), the Intel 82586, the 3Com 3C400 (`E3C400`) and
the RISC-V virtio card.

**Which card first, and why.** The Novell NE2000 on the AT machines and its 8-bit brother, the
Novell NE1000, on the XT. They are one design at two bus widths, both built round the National
DP8390 network chip, and the driver table below shows they are the card with the most drivers
across the operating systems we run. The name NE2000 stands for a whole board: the DP8390, a
data port, a reset port, a station address PROM and the buffer RAM behind them. A driver talks to
the board, not only to the chip, so emulating the chip alone is not enough.

Drivers for each operating system we test (researched 2026-11-12; "not confirmed" means no
source was found either way):

| OS | NE1000 (8-bit) | NE2000 (16-bit) | What the driver expects | Source |
|---|---|---|---|---|
| PC-DOS 3.30, MS-DOS 6.22 | yes, Crynwr packet driver `NE1000.COM` (free) | yes, Crynwr `NE2000.COM` (free); Novell ODI `NE2000.COM` | Crynwr: `ne2000 <int> [irq [io]]`; defaults NE2000 IRQ 2, 300h; NE1000 IRQ 3, 300h | Crynwr `install.doc` and `ne2000.asm` (packet driver collection, textfiles.com mirror); Microsoft KB Q97767 |
| MINIX 2.0.4 | yes, `dp8390` driver | yes, same driver | set in the boot monitor: `DPETH0=<io>:<irq>:0` for an NE board; unset, the driver runs with no card | MINIX 2.0.2 boot(8) (the 2.0.4 page was not reachable) |
| IBM Xenix 2.00 | no | no | only third-party boards (3Com, Excelan, Interlan) | comp.unix Usenet, Sept 1986 |
| SCO Xenix 286 2.1.3 | no | no | SCO's network packages were 386 only; Excelan needs its own EXOS 205 board | OS/2 Museum, "1988 networking 386 Xenix"; comp.unix.xenix.sco, Oct 1990 |
| SCO Xenix 386 2.3.4 | no | no | SCO TCP/IP supported 3C501, 3C503, WD8003 and IBM Token Ring | comp.unix.xenix.sco, Nov 1990 |
| QNX 4 (4.0 demo and later) | yes, `Net.ether1000` | yes, same driver (8 KB or 16 KB found by itself) | finds port and IRQ itself; `-p`, `-i` to force | QNX 4.25 utilities reference, Net.ether1000. Not confirmed on the 4.0 demo disk itself |
| Linux ELKS 0.9.2 | yes, `ne0` detects 8-bit | yes, `ne0` | 300h, IRQ 12 by default; changed in `/bootopts` (`ne0=irq,port,,flags`) | ELKS `ports.h` at tag v0.9.2; ELKS release notes 0.7.0 |
| Slackware 3.3 (Linux 2.0.30) | yes, `ne.c` names an 8-bit board "NE1000" | yes, built into the `net.i` boot kernel (not `bare.i`) | probes 300h, 280h, 320h, 340h, 360h; finds the IRQ itself; IRQ 2 becomes 9 | Linux 2.0.30 `drivers/net/ne.c` (read); Slackware 3.3 `kernels/net.i/config` |
| Windows 3.11 | not in the box | not in the box | plain Windows 3.11 has no network; the DOS packet driver plus a Winsock is the usual way | not confirmed in a Microsoft source |
| Windows for Workgroups 3.11 | not confirmed | yes, "NE2000 compatible", NDIS2 `ne2000.dos` | resources asked in setup; defaults not confirmed | Microsoft KB 89834; Novell `wfw.txt` |
| Windows 95 | not confirmed | yes, `ne2000.sys` in the box | defaults not confirmed | Microsoft KB Q169984 |
| OS/2 Warp 3 | no | no | Warp 3 itself has dial-up only | OS/2 FAQ (MIT) |
| OS/2 Warp Connect (MPTS) | not confirmed | yes for the Eagle NE2000plus; free add-on `NE2000WC.OS2` for other NE2000s | add-on readme suggests 300h-31Fh and IRQ 10 or 11 | `ne2kwc.zip` README |

So the NE2000 and NE1000 cover DOS, MINIX, QNX 4, both Linuxes, Windows for Workgroups,
Windows 95 and Warp Connect. **No Xenix had an NE driver.** The alternatives, checked only to
confirm the choice: the 3Com 3C503 has drivers in Crynwr, MINIX, Slackware and SCO Xenix 386
(but not QNX's list or ELKS); the WD8003/SMC has Crynwr, MINIX, Slackware and SCO Xenix 386;
the 3C509 has Crynwr, Slackware, ELKS and QNX but not MINIX 2.0 or (not confirmed) Xenix. None
covers more of our list than the NE2000. The 3C503 is the card that adds Xenix 386, and it is
built round the same DP8390, so it is the natural second network card: the chip is reused and
only the board logic is new. Xenix 286 and IBM Xenix 2.00 had no network card from their maker
at all.

Driver addresses: the Crynwr defaults, the Linux probe, ELKS and the Novell factory setting all
agree on 300h. They do not agree on the interrupt (Novell 3, Crynwr NE2000 2/9, ELKS 12, MINIX
whatever `DPETH0` says, Linux and QNX find it themselves), so DOS, MINIX and ELKS get the
interrupt on their command line or boot settings in the tests anyway. Note that ELKS's default
IRQ 12 is a clone setting: the Novell board only offers 2 to 5.

**The board to emulate.** "Verified" means read in a National document; "cross-checked" means
read in a driver's source, which is a witness, not the spec.

| Fact | NE2000 (16-bit, AT) | NE1000 (8-bit, XT) | Source |
|---|---|---|---|
| Network chip | DP8390 | DP8390 | DP8390D datasheet; National AN-887 calls the I/O-port board "NE2000 mode" |
| I/O block | 32 ports: base+00h-0Fh DP8390 registers, 10h-17h data port, 18h-1Fh reset port | 32 ports, same layout | Verified: AN-887 figure 4. 8-bit: AN-479 (National's 8-bit PC board: 32 ports, 10h-1Fh are the data port) |
| Data port | word wide when the DP8390's DCR selects words (WTS = 1) | byte wide | Verified: DCR bit WTS, datasheet section 10; AN-887 3.2 |
| Reset | a read of the reset port starts it, a write ends it; allow 1.6 ms, then the DP8390 shows RST in its interrupt status | same | Verified: AN-887 3.1. Cross-checked: Linux 2.0.30 `ne.c` |
| Station PROM | 32 bytes at buffer address 0000h, read through remote DMA. Each PROM byte shows twice in a byte-wide read; bytes 0-5 are the MAC, then 57h 57h ("W", word board) | not doubled; MAC in bytes 0-5, 57h 57h at bytes 0Eh-0Fh | Verified for the 16-bit board: AN-887 figure 7 and 3.2 (the word at 1Eh reads 5757h on a 16-bit board, 4242h on 8-bit). NE1000 layout: cross-checked only (Linux `ne.c`) |
| Buffer RAM | 16 KB at 4000h-7FFFh (pages 40h-7Fh) | 8 KB at 2000h-3FFFh (pages 20h-3Fh) | NE2000: verified, AN-887 figure 6. NE1000: verified for National's 8-bit board (AN-479: 8k x 8 at 2000h-3FFFh, PROM at 0000h-001Fh); cross-checked Linux `ne.c` |
| Aliases | PROM and RAM repeat across the 64 KB the DP8390 addresses (partial decode) | same | Verified: AN-887 figure 6; AN-479 note on partial decoding |
| I/O base jumpers | 300h, 320h, 340h, 360h; factory 300h | NOT VERIFIED (National's 8-bit board was fixed at 300h) | Novell's NE2000 sheet as quoted in comp.os.minix, 27 Feb 2000; an Eagle NE2000T sheet agrees |
| IRQ jumpers | 2, 3, 4, 5 (2 is IRQ 9 on an AT); factory IRQ 3 | NOT VERIFIED (National's 8-bit board: 2, 3, 4, 5, factory 3) | same Novell quote; AN-479 |
| Boot ROM | a socket for a boot EPROM exists (jumper W11, remote reset); its address choices NOT VERIFIED | NOT VERIFIED | same Novell quote |
| PC DMA | not used: NE drivers move everything with port reads and writes through remote DMA | same (National's 8-bit board could also use PC DMA 1 or 3) | AN-479; Linux `ne.c` uses port I/O only |

Not found yet: a Novell NE2000 or NE1000 manual. The Novell jumper facts above come from a
quotation, and the NE1000's own jumper choices and boot ROM addresses are unknown. Clone cards
(and the Oracle Solaris device guide) list more IRQs (9, 10, 11, 12, 15) and bases (280h,
2C0h ...); those belong to clones, not to the Novell boards.

Chip behaviour drivers depend on (datasheet sections 9 to 12): the page-select bits in the
command register; the remote DMA counter (RSAR, RBCR, and the "remote DMA complete" bit in ISR
when the count reaches 0); the current remote DMA address registers advancing as the data port is
read, which the datasheet's "remote write with high speed buses" procedure polls; the receive
ring with its 4-byte header (status, next page, length); the loopback modes (drivers use them
while reading the PROM and in self-tests); and the power-on state (LAS set in DCR).

**Default jumpers that work with the most operating systems.**
- AT (NE2000): I/O 300h, the Novell factory setting and the first address the Linux probe
  tries. Interrupt: the Novell factory IRQ 3 clashes with COM2 (2F8h, IRQ 3), which the AT
  machines fit by default (COM2 in slot 7 of `PcAtDefaultCards`). The Novell jumper IRQ 2
  arrives as IRQ 9 on an AT, is the Crynwr NE2000 default, and is free on our AT machines, so it
  is the strongest candidate; left open below.
- XT (NE1000): 300h-31Fh would overlap the XT-IDE card at 300h-30Fh (`PcXtMachine`),
  so the NE1000 default is 320h, which the Novell jumpers and the Linux probe list both cover.
  Interrupt 3: the XT machine has no serial port today, and IRQ 5 (XT-IDE) and 6 (floppy) are
  taken.

**How it is built: the Sun-3 pattern, unchanged.** Read 2026-11-12:
- The chip is its own package; the machine only wires it. The LANCE is
  `RetroCore.Chips.Amd/src/Am7990Lance.cs`: registers, rings, address filter,
  CRC, a transmit event (`OnPacketTransmit`), a receive queue (`EnqueueReceivedPacket`), an
  interrupt event (`OnInterrupt`), and bus-master DMA through two delegates (`DmaIn`, `DmaOut`)
  that the machine points at its memory. The DP8390 goes into the
  `RetroCore.Chips.NationalSemi` package next to the NS16550, built the same way;
  its local DMA reaches the board's buffer RAM and PROM through the same kind of delegates, and
  the board owns that memory.
- A small adapter (`Am7990EthernetController`, 95 lines) turns the chip's two ends into
  `IEthernetController` (`Name`, `FrameTransmitted`, `DeliverFrame`). The DP8390 gets the same.
- The machine registers it once: `Ethernet.Register(new Am7990EthernetController("le", chip))`
  in `Sun3Machine.cs`. On the PC the card does this from `Install`, as the July rules above
  already say.
- `EthernetManager` (`RetroCore.Machines.Base/src/Network/EthernetManager.cs`)
  joins all controllers to one host backend: a transmit goes to `IEthernetBackend.Send`, a
  received frame goes to every controller's `DeliverFrame`. Frames carry no FCS.
- Backends: none (frames dropped); `NullEthernetBackend` with a loopback mode for tests
  (`RetroCore.Network`); `PcapEthernetBackend` on a real host adapter
  (`RetroCore.Network.Pcap`). Pcap captures on its own thread into a queue; the
  engine calls `machine.Ethernet.Poll()` on the emulation thread (`EmulationEngine.cs`), so the
  chip only ever sees one thread. Hosts register the pcap factory with
  `EthernetBackends.Register`, so no machine depends on pcap.
- The user's choice is two machine options, `net` (none or pcap) and `net-device` (an adapter
  from a live list), plus the CLI commands `net.devices`, `net.pcap`, `net.off`, `net.status`.
  The PC machines take the same two options (flag, ini key and help line, as the house rule
  asks).
- The MAC address: the Sun-3 reads it from its IDPROM chip; the RISC-V virtio card uses a fixed
  52:54:00:12:34:56. On the NE board the MAC lives in the station PROM, so it becomes a card
  setting with a default. Novell's own boards began 00:00:D8 (Linux `ne.c` lists 00 00 D8 as
  "ancient real NE1000"). The default is an open question below.
- Interrupts: the chip raises its event, the card passes it to `IIsaSlot.SetIrq`, which on the
  AT ends at the master PIC or, for IRQ 2/9, at the slave PIC's line 1.
- Timing: the chip is clocked through `RegisterDeviceByFrequency` as the LANCE is, never from
  `Run()`.
- Tests that exist and can be copied: `Am7990LanceTests` (power-on state, registers, internal
  loopback, transmit, receive write-back, address filter, CRC), `Sun3NetworkingTests` (the
  controller is registered; `net=none`, `net=pcap`, a named device, a host without pcap),
  `EthernetManagerTests`, `NullEthernetBackendTests`, and the RISC-V `GatewayResponder` test
  backend: a fake gateway at 10.0.2.2 that answers ARP and ping, which the RISC-V Linux network
  test in `RiscVLinuxTests` uses to prove a guest ping with no real network. The PC proofs
  below reuse it.

**XT and AT from one design.** One DP8390 chip class, one board class with a width setting, and
two `[IsaCard]` entries so each OS sees the board it expects. The NE2000 card needs a 16-bit
slot (`IsaSlotWidth.Bits16`), has 16 KB at 4000h, a doubled PROM, and turns its data port to
words when the guest sets WTS. The NE1000 card needs an 8-bit slot, has 8 KB at 2000h and a
plain PROM. An NE2000 cannot go into an XT slot (the 16-bit rule in section 2). Real NE1000s
worked in AT machines too, so the NE1000 may be offered in AT slots.

**Tests that prove it,** in order, each written to fail first:
1. Chip: power-on state; page select; remote DMA read and write with RBCR counting down and RDC
   set; CRDA advancing; the receive ring wrapping, with the 4-byte header; the address filter
   (own address, broadcast, multicast hash); loopback with CRC; each interrupt bit and its mask.
2. Board: the reset port (read starts, write ends, RST set); the PROM read the way the drivers
   do it (byte mode, 32 bytes from 0000h): doubled with 57h 57h on the NE2000, plain on the
   NE1000; the NE2000's word at 1Eh reads 5757h; buffer RAM on the right pages; aliases where
   AN-887 figure 6 shows them.
3. Frame round trip through `EthernetManager` with the loopback backend: the guest's frame
   reaches the backend byte for byte; a frame handed to the backend lands in the ring with the
   right header and raises the interrupt.
4. Operating system proofs, each an Explicit boot test with the `GatewayResponder` backend: DOS
   loads the Crynwr `NE2000.COM` (`NE1000.COM` on the XT) and a packet-driver ping reaches the
   gateway; MINIX 2.0.4 finds the card at boot and pings; Slackware 3.3 prints the `ne.c` probe
   line and pings; ELKS brings its interface up; then Windows 95, Windows for Workgroups 3.11
   and OS/2 bind their NE2000 drivers.

**Decided (Ronny, 2026-11-16):**
- A card always has its own factory settings: the NE2000 is 300h and IRQ 3, Novell's factory
  setting. A machine's default card list sets a jumper where the machine needs something else:
  the PC/AT list fits the NE2000 on IRQ 2 (IRQ 9 on the AT), so it does not clash with COM2. The
  user's own card list overrides both. The window and `isa.slots` show the factory setting and
  the machine's default separately.
- The default station address is Novell's prefix 00:00:1B and three random bytes, made once
  per machine and kept with it, so it is the same on every run; a second NE2000 gets random
  bytes of its own. The window and `isa.slots` show it; `ne2000-mac` overrides it.

**Open questions** (asked when the card is built, not decided here):
- Whether to model the boot ROM socket now (no ROM image or address list found yet).
- Where the Novell NE2000 and NE1000 manuals can be found, to replace the quoted jumper facts.

Sources for this section:
- National Semiconductor, DP8390D/NS32490D NIC Network Interface Controller, July 1995
  (literature number SNLS377A).
- National Semiconductor AN-887, AT/LANTIC Software Developer's Guide, May 1993: the NE2000
  mode I/O map, memory map, PROM map, reset sequence and bus-size ID word.
- National Semiconductor AN-479, DP839EB Network Evaluation Board, in the 1988 National Data
  Communications, Local Area Networks, UARTs Handbook (bitsavers): the 8-bit PC board, 8 KB at
  2000h, 32 x 8 PROM, 32 ports, IRQ 2-5, factory 300h and IRQ 3.
- National Semiconductor AN-874, Writing Drivers for the DP8390 NIC Family, July 1993.
- Novell NE2000 jumper and factory settings as quoted by Al Woodhull, comp.os.minix,
  27 Feb 2000: https://groups.google.com/g/comp.os.minix/c/YJzF8JHbD_Y
- Linux 2.0.30 `drivers/net/ne.c` (the Slackware 3.3 kernel), as a cross-check only.
- Driver table: Crynwr packet drivers
  https://discmaster.textfiles.com/view/6631/Collection%20of%20Internet.iso/msdos/pktdrvr/docsexe/install.doc ;
  MINIX 2.0.2 boot(8) https://minnie.tuhs.org/ftp/minix/2.0.2/wwwman/man8/boot.8.html ;
  Xenix https://www.tuhs.org/Usenet/comp.unix/1986-September/000486.html ,
  http://www.os2museum.com/wp/1988-networking-386-xenix/ ,
  https://www.tuhs.org/Usenet/comp.unix.xenix.sco/1990-November/001692.html ;
  QNX 4 https://www.qnx.com/developers/docs/qnx_4.25_docs/qnx4/utils/n/netether1000.html ;
  ELKS https://raw.githubusercontent.com/ghaerr/elks/v0.9.2/elks/include/arch/ports.h ;
  Slackware 3.3 https://mirrors.edge.kernel.org/slackware/slackware-3.3/kernels/net.i/config ;
  Windows for Workgroups https://ftp.zx.net.nz/pub/Patches/ftp.microsoft.com/MISC/KB/en-us/89/834.HTM ;
  Windows 95 https://jeffpar.github.io/kbarchive/kb/169/Q169984 ;
  OS/2 https://web.mit.edu/os2/www/faq/os2faq0311.html ,
  https://discmaster.textfiles.com/view/21553/20-NDrivers.zip/ne2kwc.zip/README.TXT

### 6. Bus activity and the MCP

- `BusKind.Isa` and an `IsaBusActivitySource`; the PC machines register "ISA" next to "IDE".
- What is traced: each card's port reads and writes (named by card), each card's memory window
  accesses, IRQ line changes (and the vector the 8259 hands out), DMA requests, each DMA byte with
  its channel, and terminal count. DMA memory cycles get their own access type.
- Cost when nobody watches: the slot's handlers call the card directly. The trace wrapper is
  installed **only while a trace is on** (attach time), so a closed view costs nothing on the
  card path; IRQ and DMA trace events are null-checked delegates.
- Filters are applied **when recording**, not when drawing: cards, port ranges, memory ranges,
  kinds (I/O, memory, IRQ, DMA) and read/write. A filter is compiled when it is set (a 64K-bit
  port map, a kind mask), so the test per access is one array lookup. A card that no filter names
  is not wrapped at all.
- The window and the MCP each get their own source instance with their own filter; the bus
  wraps a card if any live trace wants it.
- New CLI commands, which the MCP reaches like the CPU trace tools: `isa.slots` (cards,
  jumpers, resources, conflicts), `bus.list`, `bus.on isa [filters]`, `bus.filter`, `bus.off`,
  `bus.dump`; and MCP tools `bus_trace_on`, `bus_trace_filter`, `bus_trace_off`,
  `bus_trace_dump`.

## Rules kept from the July ISA plan

The July 2026 plan (`ISA-BUS-EXPANSION-IMPLEMENTATION-PLAN.md`, never built, deleted 2026-11-12
when Ronny chose this design) said a card is only a chip in a slot. This design replaces that,
and keeps the July rules that still fit:
- **No second port-decoding system.** A card installs the chips we already have onto the
  machine's normal `SystemBus` (`AttachIODevice`, `AttachMemoryDevice`); `IIsaSlot.MapIo` and
  `MapMemory` are thin calls onto it, so the bus, `chip.list`, `chip.ports` and `chip.read` see
  the card's chips as today.
- **Use the existing interfaces for what a chip is:** storage through `IStorageCallbackReceiver`
  and `MachineBase.AddController`, Ethernet through `IEthernetController` and
  `MachineBase.Ethernet.Register`, a screen through `IDisplayChip` and the machine's `Display`.
- **Timing only through the scheduler** (`RegisterDeviceByFrequency`); never tick a card from
  the machine's `Run()`.
- **The machine registers the ISA bus for tracing** in its constructor, never the ISA package.
- **IDE keeps its own ATA bus** for decoding; the ISA view shows ports and interrupts by card.
- Every chip on a card gets the chip CLI decoration (`[Chip]`, register map where the chip has
  one, side-effect-free peek), with tests. No `LambdaIOHandler` for a new card.
- Conflicts are warned about, not refused (the July plan and decision D4 agree).

Jumper choices the July plan listed. They are claims, to be checked against each card's manual
before the card is built:

| Card | Default I/O | Other I/O | Default IRQ | Other IRQ |
|---|---|---|---|---|
| XT-IDE | 300h | 320h, 330h | 5 | 3, 7 |
| AT IDE | 1F0h | 170h | 14 | 15 |
| NE2000 | 300h | 280h, 320h, 340h | 3 | 4, 5, 9, 10 |
| Serial | 3F8h | 2F8h, 3E8h, 2E8h | 4 | 3 |
| AdLib | 388h | none | none | none |
| Parallel (IBM) | 378h | 278h | 7 | none |

The XT machine (`pcxt`) keeps its XT-IDE card at 300h, IRQ 5, as its default fit.

## Phases

1. The contracts (`IIsaCard`, `IIsaSlot`, `IsaBus`, the three attributes), the resource conflict
   check, and the **serial ports moved onto them as the first card** (decision D1: one simple
   card first, to prove the design before the complex ones). Tests: resources from jumpers,
   conflicts, the serial ports found by the BIOS and DOS through the slot, and the "Serial
   ports" list built from the cards (section 5a). Then the AST FourPort, then the AdLib (both built 2026-11-16).
2. Configuration: the `IsaSlots` section, default card sets, the `--isa<N>=` flags, the Cards
   section of the window.
3. The rest of the existing hardware becomes cards, one at a time: parallel port (new; built
   2026-11-16), game
   port (built 2026-11-17), IDE and floppy controller (built 2026-11-17, see below), VGA (built
   2026-11-18, see below). The OS boot tests must stay green throughout.
   The hard disk and floppy controllers became two cards on 2026-11-17, both in the default card set:
   the IBM AT Fixed Disk and Diskette Drive Adapter (card `atdisk`, `AtFixedDiskDisketteCard`, slot 6:
   hard disks at 1F0h-1F7h and 3F6h on IRQ 14, floppy drives at 3F0h-3F5h and 3F7h on IRQ 6 and
   DMA 2; jumpers `disk=1F0|170` and `diskette=3F0|370` from the IBM PC AT Technical Reference,
   March 1984, the adapter's chapter, Interfaces) and the second IDE channel (card `ide2`,
   `SecondIdeChannelCard`, slot 8: 170h-177h and 376h on IRQ 15, the CD-ROM drive's channel, no
   jumpers, as the board had it). The chips and drives stay the machine's; the cards put their ports,
   interrupt lines, DMA channel and clocks on the bus. Both carry `[IsaCard(WasOnBoard = true)]`:
   a whole card list that names neither (saved, or an .ini line written, before 2026-11-17) gets
   them back in their default slots or the first free ones, and a change that puts another card
   in their slot moves them to a free slot (`IsaCardSetup.KeepCardsThatWereOnBoard`); only
   `--isaN=empty` on their slot or a whole list naming one of them takes one out. What is not the
   real card is a Nuget/BUGS.md row ("PC/AT disk adapter cards").
   Since 2026-11-18 (Ronny's decision of 2026-11-17: "of course we should support plugging in 1
   or 0 or 2 or 4") every card list is written with its version, `IsaCardSetup.CurrentListVersion`
   = 2: the .ini line and the arguments a host sends start with `--isa-list=2`, and the saved
   settings keep `IsaSlotsVersion` beside `IsaSlots`. A list with the version is kept exactly as
   written, with any number of disk cards, none included; only a list without it gets the cards
   back as above. The machine still has one set of disk chips, so a second `atdisk` or `ide2` is
   left out with a problem in plain words.
   The video card became a card on 2026-11-18, the last of this phase: card `vga`
   (`VgaDisplayAdapterCard`, named as the IBM Personal System/2 Display Adapter), slot 5 of the
   default card set, at the addresses the board had: the VGA chip's ports 3B0h-3DFh, its display
   memory A0000h-BFFFFh, its clock, and the model's video BIOS at C0000h (`MapOptionRom`). No
   jumpers (none found in a document). The chip stays the machine's, so only one video card can
   be fitted. With no video card the machine's screen is a notice that says so in plain words
   (`PcAtMachineBase.NoVideoCardScreen`), and the host reads the screen again after a command or
   a settings change. It carries `[IsaCard(WasOnBoard = true, NamedFromListVersion = 3)]`, and
   `CurrentListVersion` is now 3: a list of version 3 is kept as written; a list of version 2
   that names no video card gets it back (and keeps its disk cards as written); a list with no
   version gets the video card and the disk cards back. Eight slots now hold seven default cards,
   with slot 4 (16-bit) left empty (decision D10).
   The Cirrus Logic CL-GD5428 video card was added on 2026-11-18: card `gd5428`
   (`CirrusGd5428Card`, 16-bit), the CL-GD5428 chip of `RetroCore.Chips.Cirrus` (built on the VGA
   chip, no copy) with 1 MB, or 2 MB with the card setting `memory=2M` (added 2026-11-20),
    and Cirrus Logic's video BIOS 1.41 (ROM slot `gd5428.bios`). It is
   picked in place of the VGA card (`--isa5=gd5428`); the VGA card stays the default. Both cards
   carry `[IsaCard(OnlyOneKind = "video card")]`: a second card of a kind the machine takes only
   one of is left out with a problem in plain words (both would answer at 3B0h-3DFh, and the bus
   does not share a port), and `KeepCardsThatWereOnBoard` does not give the VGA card back to a
   list that holds another video card. It is the same refusal a second `vga` card already got
   (the machine has one chip for it), not a D4 warning: two video cards on the same ports are
   not emulated.
4. Bus activity "ISA" with recording filters, IRQ and DMA trace events, CLI and MCP tools.
5. The Sound Blaster 2.0 card (pcat386-boot-plan item 10, step 2) built on this, and the network
   card (section 5b): the Novell NE2000 (16-bit) on the AT machines, a DP8390 chip on a board
   with its data port, reset port, station PROM and buffer RAM, frames through the Ethernet
   manager. The NE1000, the same board at 8 bits, comes from the same code.
6. The XT machine (PC/XT) moves to 8-bit slots with the same cards; its XT-IDE adapter
   becomes the first XT card, and the NE1000 (section 5b) its network card.
7. Later: Plug and Play ISA, the Sound Blaster 16, and the 3Com 3C503
   network card (the same DP8390 chip; the card SCO Xenix 386 has a driver for, section 5b).
8. In the end (Ronny, 2026-11-16): the hard disk controller and the video card stop being part
   of the PC/AT board and become ISA cards like the others, so a user can take them out, move
   them or fit a different one. The hard disk controller is done (2026-11-17, with the floppy
   controller, phase 3 above), and so is the video card (2026-11-18, phase 3 above).

## Decisions (Ronny, 2026-11-12)

- D1: **all** the on-board hardware becomes cards, but one simple card goes first (the serial
  ports) so the design is proven before the complex cards move.
- D2: a **shared ROM folder for PC cards**, searched after the machine's own folder; both are
  searched with subfolders, so ROMs may sit in one folder per card.
- D3: the configuration window shows the board's **real numbered slots** (8-bit and 16-bit), each
  with a card dropdown and the card's jumpers under it.
- D4: a conflict between two cards is **shown as a warning; saving and booting are still
  allowed**.
- D5: a serial port's connection setting belongs to the **card and port number**, not the COM
  number, so moving or adding cards never moves a TCP listener.
- D6: all serial ports from all cards are shown in **one "Serial ports" list**.
- D7: the first multi-port serial card is the **AST FourPort**.
- D8 (2026-11-16): a card always has its own factory settings; a machine's default card list
  sets a jumper only where the machine needs it, and the user's list overrides both. The PC/AT
  default card set is COM1 (slot 1), an NE2000 (slot 2, IRQ 2 which is IRQ 9 on the AT), the
  IBM Parallel Printer Adapter (slot 3, 378h, IRQ 7; added later the same day) and COM2
  (slot 7). On 2026-11-17 the disk controllers joined it (phase 3): `atdisk` in slot 6 and `ide2`
  in slot 8, and on 2026-11-18 the video card, `vga` in slot 5. The NE2000's default station address is Novell's 00:00:1B and three random bytes
  made once per machine.
- D9 (2026-11-16): the hard disk controller and the video card become ISA cards in the end
  (phase 8).
- D10 (2026-11-18, Ronny: "for each slot you choose which card. and if that card is serial port
  card with 1 2 or 4 com ports it still one slot. then the user chooses whichever card he wants per
  slot - and we have some sensible defaults - which includes having space for a network card"):
  **the slots are the model.** The card in each slot is the only truth for what is fitted, and a
  card takes one slot whatever it carries (a serial card with one port, the AST FourPort with
  four). No machine option puts a card in or out beside the slot list: the PC/AT's older
  `serial-ports`, `adlib`, `ne2000`, `ne2000-io` and `ne2000-irq` are no longer machine options.
  They are only read: an old .ini line that names them becomes card list changes (applied before
  the line's `--isaN=` arguments), and old saved values, with `tty0`-`tty3`, are turned into the
  saved card list once at the next start (`IsaCardSetup.TakeOldSettings`, which calls the
  machine's `IIsaCardMachine.ApplyOldSettings`; the host is `RetroCoreConfigService.TakeOldCardSettings`)
  and taken out of the saved settings, so they are never written again. When a card list was
  already saved it says what is fitted and the older values are only dropped. What does not fit
  (`serial-ports=4` on the default cards finds a slot for COM3 but not COM4) is left out and named
  in plain words; nothing is refused for lack of a slot. The PC/AT default cards stay as they
  are, with the NE2000, and leave slot 4, a 16-bit slot, empty for a second network card or
  anything else. The single-port serial card offers COM1 to COM4; IBM's adapter documents only
  COM1 and COM2, so COM3 and COM4 are a Nuget/BUGS.md row ("PC/AT serial card COM3 and COM4").

## The IEC bus view (checked 2026-11-12)

The owner reported that View -> Bus activity shows nothing for the Commodore IEC bus. Read end
to end:
- The recording path works: the C64, C128 and Commodore LCD each register their one IEC bus,
  the window subscribes to its per-edge event, and a 100 ms timer drains the ring.
- The window is empty because the C64 and C128 **skip the bus for LOAD and SAVE** by default
  (the KERNAL fast-load shortcut copies the file straight into RAM). Traffic appears only in
  bit-level transport, with OPEN/PRINT#/GET#, or when the shortcut declines.
- The filter only changes the drawing, there is no on/off control, and no CLI or MCP tool reads
  bus traffic. No test drives a real IEC edge through the recorder.

So the IEC bus gets the same work as ISA in phase 4: on/off and filters applied when recording
(line mask, plus decoded kinds: command, data byte, direction), its own recorder per user (the
window, the MCP), the window saying when the fast-load shortcut bypassed the bus (or the
shortcut reporting device, file name and byte count as a record), the shared `bus.*` CLI
commands and MCP tools, and a test that runs a bit-level load and checks what was recorded.
