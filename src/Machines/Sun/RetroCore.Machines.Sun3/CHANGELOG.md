# Changelog

All notable changes to `RetroCore.Machines.Sun3`.

## [Unreleased]

### Added
- The chip tools show every register of the board's chips with its name, its whole width and its bits.
- **The cgeight** (CG8, 2026-12-29), Sun's 24-bit colour card, for the P4 connector: `--p4=cgeight`. The
  boot PROM finds it and writes on it. SunOS on it is untried.
- The machine's own help: first start, disks, network and problems (`machine.help`, or ? in the window).

### Changed
- **The built-in screen and a P4 card at the same time** (2026-12-29). The settings `screen` (on, off) and
  `p4` (empty, cgfour, cgsix) take the place of `display`, which is not read any more. Each screen has its
  own tab. The PROM writes on the screen its EEPROM names.

### Fixed
- **The 3/60 runs at 20 MHz** (2026-12-31), was 16.67. The board has a 40 MHz oscillator divided by two for the
  68020 and the 68881 (Sun-3/60 CPU schematic 501-1205-01, July 1987, sheet 1), and the Sun-3 Hardware
  Configuration Guide of November 1989 gives 20 MHz (page 7, table 1-1, and page 13).
- **The EEPROM keeps its settings** (2026-12-28). It is written to a file of its own per model
  (`Nvram/sun3-60-eeprom.bin` for the 3/60) while the machine runs and when it stops. Before, it was
  filled with the factory settings at each start, so what the PROM monitor's `q` command or the
  `eeprom` program had set was lost. With no file it holds the same factory settings as before.
- **Keys typed faster than the machine reads them are no longer lost** (2026-12-27). The keyboard waits
  for room in the serial chip and sends its bytes in order. Before, the bytes after the first 17 were
  lost: "banner" and Return typed in one go lost the Return.
- **The chips run at their own clocks** (2026-12-27). The scheduler got one tick for each instruction
  but was set up for CPU clocks, so every chip ran several times slow: the clock chip counted 10
  hundredths in a second and not 100, the mouse sent 2 packets and not 24, the picture came 6 times and
  not 66. Now it gets the clocks each instruction took, and the serial chips (4.9152 MHz), the LANCE
  (10 MHz) and the SCSI card (1.5 MB/s) have their own rates.
- The 3/50 runs at 15 MHz (was 16.67) and the 3/160 at 16.67 MHz (was 25), as the Sun Field Engineer
  Handbook of December 1990 gives them (Volume I, pages CPU-29, CPU-37 and CPU-39).
- The 3/260 ran as a 16.67 MHz machine in the program's window; it is 25 MHz.
- A breakpoint stops the chips with the CPU, and a power-on starts the machine's time at zero again.

### Changed
- **Hard-disk images live in `Media/HardDisks`** (2026-11-03), no longer in `Media/Disks`: every machine
  keeps hard disks and floppies in folders of their own, and a mount from the wrong one is refused.

### Added
- Configure, Ports, `net`: a TAP card with its name (`tap`) and a TCP link with its computer and port (`tcp`), and
  fields for the ports of `listen`, `hub` and `udp`. A card that does not exist is said in a red line, with the
  commands that make it; the machine starts without a network.
- **SCSI drive models** — the SCSI slot is now the shared `Devices.SCSI.ScsiStorageSlot`: a
  target can be any hard disk, tape or CD-ROM preset, chosen per mount (Storage window, or
  `machine.mount --model`), with Sun3Disk, EmulexMT02 and GenericCDROM as the defaults. The
  machine's own copy of the target bookkeeping is gone.

- Initial Sun-3 machine package.
- `Sun3Machine` — single sealed `[Machine]`-decorated class covering all
  seven Sun-3 silicon variants (3/50, 3/60, 3/75, 3/110, 3/140, 3/160,
  3/260) via constructor `configId`. Default = Sun-3/60.
- `Sun3MachineConfig` + `Sun3MachineVariant` — variant table lifted
  verbatim from `Emulated.Machines/Sun/Sun3/Sun3MachineConfig.cs`, scoped
  down to the seven Sun-3 (MC68020) variants and with the explicit
  rejection of Sun-3x configIds (`3x80`, `3X80`, `sun3x80`, `80x`,
  `3x460`, `3X460`, `sun3x460`, `460x`) at parse time. Sun-3x is a
  separate package (out of scope for this commit).
- `Sun3MachineConfigTests` — 35 cases covering parse/round-trip,
  rejection of Sun-3x ids, RAM size, IDPROM byte, CPU clock, PROM
  base/size, and VME flag per variant.
- `Sun3MachineVariantTests` — variant-driven construction smoke tests:
  every Sun-3 configId builds cleanly, picks MC68020 as the CPU,
  resolves the right RAM size, constructs a Sun3MMU, and rejects Sun-3x
  configIds. Also covers the CPU.Bus = Machine.Bus regression guard,
  the Translator-null-at-construction (boot-mode) invariant, reset
  vector loading, flat-bus RAM/PROM access, and big-endian byte order.
- `Sun3_60BootTests` — boot-to-POST regression gate scaffold, currently
  `[Ignore]`'d pending the PROM byte image and the FC=3 boot-mode
  redirect chip wrappers. Matches the
  `Sun4cSS2BootTests` precedent.
- `Sun3MachinePerfTests` — 1 M-instruction tight NOP-loop perf gate on
  the Sun-3/60 machine. Hard floor: `> 1,000,000 instr/sec`. History
  recorded to `perf/perf-history.jsonl`.

### Wired

- **CPU + MMU plug-in scaffolding**. `Sun3Machine` constructs a
  `Sun3MMU` and exposes it via `MmuChip`. `cpu.State.PhysicalBus` is
  set at construction so the post-NOTBOOT MMU-mediated path is ready;
  `cpu.State.Translator` stays `null` (boot mode) until the FC=3
  Enable register chip wrapper lands and can drive the
  `OnNotBootChanged` event. Mirrors the Sun-4c shape where
  `Sun4cSystemEnable.OnNotBootChanged` toggles the translator.
- **Memory-space-aware bus**. `BuildBundle()` declares RAM and PROM in
  BOTH the flat-bus surface (boot mode) and the OBMEM / OBIO
  memory-space buckets (normal mode), sharing one byte[] backing
  store per region so the two surfaces stay in lock-step.
- **CPU.Bus = Machine.Bus**. `BuildBundle()` constructs the bus once
  and hands it to both the MC68020 and `MachineBase`, regression-
  guarded by `Construction_CpuBusEqualsMachineBus`.
- **Pre-staged reset vectors**. Until the real PROM image lands,
  `BuildBundle()` writes `SSP = 0x0FE60C00` at physical 0 and
  `PC = 0x0FEF0000` (PROM base) at physical 4 so `MC68KCpu.Reset()`
  brings the CPU up at the PROM entry without bus errors. Matches the
  documented Sun-3/60 v3.0.1 reset vector pair.

### Not built in this version

- **PROM byte loading** — placeholder 0xFF until the host-side path
  resolver lands and the 64 KB `sun3_60_v3.0.1.bin` is bundled through
  the machine catalogue's `[MediaDirectory(Firmware)]` declaration.
  Boot-to-POST test (`Sun3_60BootTests.Sun3_60_Boot_ReachesPostBannerEntry`)
  is `[Ignore]`'d until the PROM bytes arrive.
- **FC=3 control-space chip wrappers** — `Sun3SegmapRegister`,
  `Sun3PagemapRegister`, `Sun3ContextRegister`, `Sun3EnableRegister`
  and `Sun3IdpromChip` are not built yet. The Enable register is the gate that flips
  `cpu.State.Translator` between null (boot mode) and the MMU.
- **OBIO chip wiring** — Z8530 SCC × 2 (keyboard/mouse + console),
  Intersil ICM7170 TOD, EEPROM, NCR5380 SI (Sun3SIBoard), AMD Am7990
  LANCE Ethernet. All chips exist in `Chips.Sun` / `Chips.Intersil` /
  `Chips.Zilog` / `Chips.Amd`; wiring lands in follow-up commits.
- **Display framebuffer** — bwtwo at PA 0xFF000000 (mono, default)
  and cgtwo at PA 0xFF400000 (Carrera VME color). `SunBwTwo` already
  exists in `Chips.Sun` (Path-C compose pattern).
- **Sun-3x boot fixes** — out of scope for this package; lands in
  `RetroCore.Machines.Sun3x`.

### Notes

- Lifted Sun-3 OBIO and framebuffer address constants verbatim from
  `MachineSun3Memory.cs` and `Sun3MachineConfig.cs`. The legacy
  emulator's known quirks (v3.0.1 PROM 30-second SCSI stall at
  VA 0xFFFFE0BA — see `MachineSun3Memory.cs` line ~397; v3.0.1 PROM's
  Type-4 keyboard probe via zs1 channel A) are flagged in the
  `Sun3Machine.cs` "Legacy preservation notes" comment block for the
  follow-up wiring commits.
