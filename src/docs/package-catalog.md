# RetroCoreLabs Emulation Package Catalog

## Active Packages

| Package | Category | Description | Version | Status | Repo |
|---------|----------|-------------|---------|--------|------|
| `RetroCore.Abstractions` | Abstractions | Pure contracts — `ISystemBus`, `IChip`, `IMemoryDevice`, `IIODevice`, `IIODevice16`, `ICartridge`, memory/cartridge enums, named bus-event delegates, `IMemoryStreamer` | 0.1.0 | In Development | monorepo |
| `RetroCore.Common` | Common | Shared utilities — purpose-built static `Logger` for HW/CPU/device debug output, `Numeric` parsing/formatting | 0.1.0 | In Development | monorepo |
| `RetroCore.CPU.Base` | CPU | Per-domain CPU base — `IrqType`, `StopMode`, `BlockingState`, `BreakpointType`, `InstructionFlags` + helper, `BreakPoint` | 0.1.0 | In Development | monorepo |
| `RetroCore.Chips.Base` | Chips | Per-domain chip base — minimal `ChipBase` (`Name`, `ChipType`, `IsEnabled`, `Reset`, virtual `Tick`) | 0.1.0 | In Development | monorepo |
| `RetroCore.Machines.Base` | Machines | Per-domain machine base — lean `MachineBase` (Bus + Cpu + RunState lifecycle + cooperative Stop), `MachineDescriptionAttribute`, `MachineRunState` enum | 0.1.0 | In Development | monorepo |
| `RetroCore.CPU.MC68K` | CPU | Motorola 68000 series CPU emulator | 0.1.0 | In Development | monorepo |
| `RetroCore.CPU.SPARC` | CPU | Sun SPARC CPU emulator | 0.1.0 | In Development | monorepo |
| `RetroCore.CPU.PowerPC` | CPU | PowerPC CPU emulator | 0.1.0 | In Development | monorepo |
| `RetroCore.Diagnostics.Perf` | Diagnostics | Top-level cross-CPU perf gate — reads every CPU's `perf/perf-history.jsonl`, compares to each baseline, fails the build when any CPU regresses | 0.1.0 | In Development | monorepo |
| `RetroCore.Chips.Intersil` | Chips | Intersil ICM7170 RTC | 0.1.0 | In Development | monorepo |
| `RetroCore.Chips.Mostek` | Chips | Mostek MK48T02 / MK48T08 Timekeeper (NVRAM + TOD clock) | 0.1.0 | In Development | monorepo |
| `RetroCore.Chips.Sun` | Chips | Sun Microsystems custom chips and Sun-specific glue around third-party silicon. Currently ships Sun-4c Counter/Timer. | 0.1.0 | In Development | monorepo |
| `RetroCore.Chips.Amd` | Chips | AMD silicon (planned: Am7990 LANCE Ethernet, Am9513 System Timing Controller) — empty skeleton | 0.1.0 | In Development | monorepo |
| `RetroCore.Chips.Ncr` | Chips | NCR silicon (planned: NCR5380 SCSI, NCR53C9x ESP SCSI) — empty skeleton | 0.1.0 | In Development | monorepo |
| `RetroCore.Chips.ThreeCom` | Chips | 3Com 3C400 Multibus Ethernet controller (1982), the Ethernet board of the Multibus Sun-2: control and status register, address ROM and RAM, one transmit and two receive buffers in 8 KB of memory, and `E3C400EthernetController`, which joins it to a machine's network. Collisions and packets with errors are not modelled. | 0.1.0 | In Development | monorepo |
| `RetroCore.Chips.NationalSemi` | Chips | National Semiconductor silicon (planned: MM58167B RTC) — empty skeleton | 0.1.0 | In Development | monorepo |
| `RetroCore.Chips.Intel` | Chips | Intel silicon (planned: i82586 Ethernet) — empty skeleton | 0.1.0 | In Development | monorepo |

## Buses

| Package | Category | Description | Version | Status | Repo |
|---------|----------|-------------|---------|--------|------|
| `RetroCore.Buses.SCSI` | Buses | SCSI bus protocol — wired-OR control bus, REQ/ACK byte handshake, target FSM (`SCSIFullDevice`), drive presets / factory. SCSI targets are block devices on the standard `IStorageCallbackReceiver` + `MachineStorageManager` contract (no SCSI-specific storage backend). `Devices.SCSI` ships the target-side device classes (HDD / CD-ROM / tape / floppy). | 0.1.0 | In Development | monorepo |
| `RetroCore.Devices.SCSI` | Devices | SCSI target devices — Phase 2 step 1 ships `SCSIConfigurableHDD` (data-driven HDD target subclassing `SCSIFullDevice`). `SCSIFloppy`, `SCSIHDD`/`SCSIHDDMicropolis`, `SCSICDROM`, `SCSITape` land in subsequent steps. | 0.1.0 | In Development | monorepo |

## Planned Packages

| Package | Category | Description | Status |
|---------|----------|-------------|--------|
| `RetroCore.CPU.Z80` | CPU | Zilog Z80 CPU emulator | Planned |
| `RetroCore.CPU.MOS6502` | CPU | MOS 6502 CPU emulator | Planned |
| `RetroCore.CPU.ND100` | CPU | Norsk Data ND-100 / ND-110 CPU emulator | Planned |
| `RetroCore.CPU.ND500` | CPU | Norsk Data ND-500 CPU emulator | Planned |
| `RetroCore.Chips.Motorola` | Chips | ACIA, PIA, SAM, MFP, CRT, VDG | Planned |
| `RetroCore.Chips.Zilog` | Chips | Z8530 SCC, Z80 SIO | Planned |
| `RetroCore.Chips.MOS` | Chips | CIA (3 variants), VIA, SID, VIC-II, VDC | Planned |
| `RetroCore.Chips.Apple` | Chips | IWM, SWIM, RTC, Keyboard, Sound, Video | Planned |
| `RetroCore.Chips.Sun` | Chips | Sun MMU / Display / Clock / Ethernet wrappers | Planned |
| `RetroCore.Formats` | Formats | SRecord, AOUT, D64, Cartridge, Cassette parsers | Planned |
| `RetroCore.Storage` | Storage | `IStorageBackend`, FileSystem + Memfs backends | Planned |

## Deferred Within an Active Package

| Deferred piece | Lives in | Why |
|---|---|---|
| `CpuBase` + `RegistersBase` + `IDisassembler` / `DisassemblyResult` / `DisassemblyResultPool` + `IBreakpointManager` / `AdvancedBreakpoint` | `Emulated.HW\Common\CPU\` | 3100-line `CpuBase` plus `DisassemblyResult` transitive deps (`FetchedInstructionBase`, `InstructionBase`) plus `Emulated.DAP` coupling. Scheduled to land with the first native-CPU migration into NuGet. |

## Package Locations

- **Monorepo root:** `Nuget\`
- **Shared build config:** `Nuget\_shared\`
- **Package template:** `src\eng\_template\`
- **Package standard:** `src\docs\PACKAGE-STANDARD.md`
