# Changelog

## [Unreleased]

### Added - machine.newdisk makes any kind of disk a drive offers
- `machine.newdisk` lists the kinds of new disk of a drive, the formatted ones first, and `--kind <id>` picks one.
  `--size <id>` still works and takes the same ids. A formatted kind is made from its layout. Giving `--kind` and
  `--size` with two different ids is refused.

### Added - free ROMs by command (2027-01-02)
- `machine.rom.download` fetches the free ROM files known for the attached machine's missing ROMs, or for one slot. The
  message about a missing ROM names the command where a free file is known.

### Added - the keys of the cassette deck, and a machine's note with machine.load (2027-01-02)
- `tape.play`, `tape.stop`, `tape.record`, `tape.rewind`, `tape.end`, `tape.seek` and `tape.status` work the cassette deck
  of any machine that has one; `--slot` and `--unit` pick the deck.
- `machine.load` prints what the machine says about the file it took as a `Note:` line, as `machine.mount` does.

### Fixed - no year for a part that states none
- `chip.list` leaves the year empty, and `chip.info` and `sound.info` say "(not stated)", for a part without a year.
  They showed 1970.

### Changed - channels by the name the chip gives them
- `chip.read` and `chip.decode` print "Z8530 SCC channel B.RR0" and "Z80 PIO port A.Mode" where they printed "ch1" and
  "ch0", for a chip whose data sheet letters its channels. `chip.dump` shows the name beside the channel number.
  `--channel` still takes the number. A chip with numbered channels, such as the Z80 CTC, is shown as before.

### Added - word ports in the chip commands (2026-12-31)
- `chip.read`, `chip.write` and `chip.decode` take the number of a port on a chip whose ports are 16-bit words, as on the
  ND-100 bus.

### Changed - chip registers of two and four bytes
- `chip.read`, `chip.decode`, `chip.write` and `chip.dump` take a register by name at its full width; `chip.ports` shows the width.
  A register the chip cannot answer for right now is shown with the reason.
- `chip.dump` also shows the registers behind the bus window of a chip that has both kinds.

### Added - break points on physical addresses, for one processor and for one program
- `break.set` and `watch.set` take `[processor/][space:]address[@level]`, `--processor` and `--program`:
  `break.set phys:0x5000`, `break.set z80/0x1300`, `break.set 0x2000 --program=3`. `break.clear` and `watch.clear` take
  the same with `--addr`. `break.list` and `watch.list` have a column "Bound to".

### Added - licences
- `licences` lists the parts of the program that hold work of others; `licences <part>` shows their copyright notices
  and licences.

### Added - SCSI drives and typed commands
- `machine.scsi.models [disk|tape|cdrom|optical]` lists the ready-made SCSI drives with maker, product and size.
- `machine.scsi.setup [slot] [unit] [KEY=value ...]` lists the drives on the machine's SCSI buses, shows what one of
  them says about itself, and changes it.
- `history [text] [--count n]` shows the commands typed in the program, or those with a text in them.

### Added - a stop on an I/O port at the command line
- `watch.set io:0x1C0 --mode read|write|readwrite` stops when the program uses the port, and
  `watch.clear --addr io:0x1C0` takes it away. Before, only a debugger outside the program could set one.

### Added - stops on a register being used
- `watch.reg.set A read`, `write` and `readwrite` stop when an instruction uses the register. `write` meant the same as
  `change` before; it still does on a processor that does not report the use.

### Added - program files for every machine
- `machine.load` (2026-12-29) takes Motorola S-record and Intel HEX files on every machine, known by their content,
  and the programs of a machine that only the debugger could load before (C64, C128, ND-100, ND-500).
- `machine.load <file> --address A` puts any file, or a part of it with `--offset` and `--length`, into memory as plain
  bytes; `--start A` sets the program counter.

### Fixed - machine.mount with a folder
- `machine.mount` (2026-12-30) takes a folder where the slot shows folders as disks (C64 folder drive, Amiga 1200). It
  answered "File not found".

### Fixed - machine.mount with a file name alone
- `machine.mount scsi NAME --type cdrom` (2026-12-29) looks in the folder of the chosen device type, and
  without `--type` in the folder of every kind the slot takes. It looked in the hard disk folder only.

### Fixed - watch on a physical address
- `watch.set phys:0x8000` (2026-12-29) sets the data breakpoint on the address on the bus. The debugger's
  refusal told the user to type it so, and the command did not take it.

### Added - the CMD HD at the command line (2026-12-29)
- `machine.iec.press <device> [button]` presses a button on the front of a drive; `machine.iec.state` shows the
  lamps of such a drive by their names.
- A disk mounted or taken out with `machine.mount`, `machine.unmount` or `media.mount` goes into the machine's
  settings, as in the window, and `machine.setup.save` keeps it. `--keep false` on the first two: for this run only.

### Fixed - loading and mounting while the machine runs
- `machine.load`, `machine.mount`, `machine.unmount` and `media.mount` (2026-12-27) change the machine on its
  own thread. Typed at the console of the window program they ran beside it, and a Spectrum tape could
  stop the machine with an error. The download of `media.mount` still does not hold the machine up.

### Fixed - machine options
- `machine.start` / `create` / `switch --args` (2026-12-02) also apply `display-scaling`, `screens` and
  `toolbar-panel`; they were ignored there, so an .ini script could not set them.

### Changed - machine speed
- `machine.speed` on a machine that runs at host speed (2026-12-02) shows how fast its CPU goes while
  busy, how much of the time that is, and the seconds spent executing and waiting; no rated clock.

### Added - files on disk images
- **`disk.convert <image> <new file> [--chs=c/h/s]`** (2026-11-19): a PC hard disk from raw
  (`.img`, `.hdd`) to fixed VHD (`.vhd`) or back, through RetroIO's converter, into a new file only.
  Every `disk.*` command now also works on a fixed VHD (found by its footer, which is never changed).
- **`disk.parts`, `disk.dir`, `disk.put`, `disk.get`, `disk.del`, `disk.mkdir`** (2026-11-18): files
  onto and off floppy images and FAT partitions of MBR hard-disk images (`--part=0..3`), through
  `RetroCore.Media.DiskFiles`. A change is refused by name when the disk is full, the partition is
  not FAT, or the image is in use (open elsewhere, or mounted in the attached machine).

### Added - new disk images
- **`machine.newdisk <slot> [path] --size <id> [--unit n] [--vhd true]`** (2026-11-03) creates a new,
  empty disk image at exactly a size the drive offers; it never grows afterwards. Without `--size` it
  lists the sizes with their geometry. A bare file name goes into the machine's folder for that kind of
  drive. The PC/AT offers the drive types of its BIOS.

### Changed - machine speed
- **`machine.speed` takes a percentage**: `machine.speed 150` (or `150%`) runs at 150 % of the
  machine's rated clock, `normal` goes back to 100 %, `full` is as fast as the host can. With no
  argument it shows the setting, the rated clock and the clock it gives, in MHz.

### Changed — log destinations
- **The `log.*` commands moved to their own `LogCommandModule`**, so every host has them: they were
  in the debugger module, which a host only gets with a debugger connection. New `log.status`;
  `log.level` takes a name (`warning`) as well as a number.
- **`log.dest` takes a list**: `log.dest console,file,nats` sends to all three. Values: console,
  trace, file, nats, off. An open log window keeps its lines whatever is chosen.
- **New `log.file [--path]`** sets or shows the log file; **new `log.nats [--server] [--subject]`**
  sets the NATS server and topic, turns NATS on, and shows lines sent and dropped.
- `log.on` adds the console instead of replacing every other place; `log.off` silences console,
  trace, file and NATS but not an open log window.

### Added — SCSI drive models

- **`machine.mount --model`** picks the drive model for a device type that comes in several
  (a SCSI disk: Sun3Disk, Micropolis1375, ...). `machine.slots` lists each type's models and
  default, and shows the model a unit holds next to its device type ("disk/Sun3Disk").
### Added — online media
- **`media.ratings.download [--force true]`** fetches the LaunchBox ratings database from the link
  the media metadata gives, imports it for every platform and deletes the download, printing
  each step; without `--force` it says "Not due" while the copy is new enough.
- **`media.ratings`, `media.ratings.import` and `media.pack`.** `media.ratings.import` reads a
  downloaded LaunchBox `Metadata.zip` into the ratings files of every platform the media
  metadata names and says which names LaunchBox does not have; `media.ratings` shows which file
  the attached machine is rated from. `media.pack` builds the indexes of every machine in the
  host's catalogue and writes the catalogue pack (`--out`, `--noindex true`).
- **`media.search --sort`** (listed, title, year, rating, category then rating, publisher), and
  two new columns: Rating (stars and votes) and CPU, which says when a release needs a later CPU
  or another CPU family than the machine has.
- **`MediaCommandModule`** — `media.sites`, `media.search`, `media.browse`, `media.files`,
  `media.get`, `media.mount`, `media.refresh`: find software for the attached machine on the
  web archives it declares with `[OnlineMediaSource]`, download it into the machine's
  `Downloads` folder, unpack zips and mount into a slot, the cartridge port or the program
  loader. Backed by `RetroCore.Media.Catalogue`; the Avalonia window uses the
  same service.

### Changed — chip browser
- **`ChipBrowserCommandModule` delegates all attribute decoding, offset arithmetic and
  debug-safe reads to `ChipRegisterInspection` in `Emulation.Abstractions`.** Output is
  unchanged; the module now only resolves names and renders tables. The Avalonia chip
  inspector uses the same helper, so the two show the same chips and values.

### Added — chip browser
- **`ChipBrowserCommandModule`** — `chip.list`, `chip.info`, `chip.ports`,
  `chip.read`, `chip.write`, `chip.decode`, `chip.bits`, `chip.dump`.
- **`#` ID column on `chip.list`** — sequential 1-based IDs. Every chip
  command accepts either the chip name or its `#` ID:
  `chip.info 1`, `chip.write 2 ControlA 0x35`, `chip.dump 3`.
- **Framework-infrastructure filter** — `chip.list` hides
  `RetroCore.SystemBus.*` plumbing (LambdaIOHandler, RAM /
  ROM region wrappers). Pass `--all` to include them.
- **`chip.ports` with no argument** — lists every chip and whether it
  declares `[ChipRegisterMap]`. Helps discoverability.
- **Debug-safe reads by default** — `chip.read`, `chip.decode`, `chip.dump`
  call `IIODevice.PeekPort` / `IMemoryDevice.PeekByte` so a status
  register isn't accidentally cleared. Pass `--live` for the
  side-effecting `Read*` path. The value line reports `[peek]` or
  `[live read]` so the user always knows which mode they got.
- **Auto-decode** — `chip.read` automatically renders the bit-by-bit
  decode table beneath the value line when the register has
  `[ChipRegisterBits(BitsEnum=...)]`. No need to call `chip.decode`
  separately for documented registers.
- **Better error messages** — `chip.ports 1` etc. now resolve the chip's
  display name when reporting "X declares no register map".

### Added — sound
- **`SoundCommandModule`** — gated on
  `RequireCapabilities = new[] { "chip:ISoundChip" }`. Polymorphic across
  every chip implementing `ISoundChip`:
  - `sound.list`, `sound.info` (defaults to the first sound chip when no
    name is supplied), `sound.mute`, `sound.unmute`, `sound.solo`,
    `sound.volume`, `sound.pan`.

### Added — radix
- **`CoreCommandModule.SetRadix`** — `set.radix hex|dec|oct|bin` (also
  `h`/`d`/`o`/`b` and `16`/`10`/`8`/`2`). Stored in
  `ctx.State["cli.radix"]`; every command that renders integers via
  `NumericFormatter` follows in lockstep. Replaces the legacy
  `HEX`/`DEC`/`OCT` toggles.

### Existing — kept
- `CoreCommandModule` — `help`, `exit`, `echo`, `clear`, `version`, `commands`.
- `ScriptCommandModule` — `script run`, `script stop`, `script vars`.
- `DiagnosticsCommandModule` — `diag.modules`, `diag.commands`.
