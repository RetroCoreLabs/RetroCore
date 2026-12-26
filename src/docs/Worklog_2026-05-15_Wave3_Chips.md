# Worklog — Wave 3 Chip Layer (2026-05-15 → 2026-05-16)

Port-machines-to-nuget-format Wave 3: getting every chip the Mac Plus / SE / Classic needs out of `Emulated.HW` / `Emulated.Machines` and into per-vendor NuGet packages.

## Wave 2 close-out

| Step | Artifact | Status |
|---|---|---|
| 7 | `src/Machines/Atari/RetroCore.Machines.AtariST/` — `AtariSTMachine : MachineBase, IGraphicsMachine, IInputMachine` wiring MC68000 + Shifter + MFP + dual MC6850 ACIA + YM2149 + WD1772 + DMA + IKBD via canonical `SystemBus` + `MachineBuilder`. 4 RAM configs (520/1040/MEGA2/MEGA4), TOS 1.x/2.x auto-detect. | ✅ committed `34077f100` |
| 7 tests | 11 wiring tests green | ✅ |
| 8 | Real TOS boot verification | ⏳ deferred until ROM drop |

Outstanding from Wave 2: real-TOS boot test (needs your ROM). All structural work done.

## Wave 3 chip ports

Every Mac chip lands in a vendor-named NuGet package, not inside the future `Machines.MacClassic`. Per explicit ask: video chip lives in `Chips.Apple`, not in the machine project.

| # | Chip | Source (legacy) | Target package | LOC | Tests | Notes |
|---|---|---|---|---|---|---|
| 1 | Zilog Z8530 SCC | `Emulated.HW/Zilog/SCC/Z8530/*.cs` (~1500 across 4 files) | `Chips.Zilog` (existing — added SCC alongside Z80CTC/PIO) | new ~850 | **12** | Mac IIci `EnableAutoLoopback` + RR0 0x17 mask preserved verbatim |
| 2 | MOS 6522 VIA | `Emulated.HW/MOS/VIA/MOS6522/*.cs` (1502) | `Chips.MOS` (brand-new) | 1502 | **35** | No legacy tests; comprehensive new suite covering T1 (one-shot + free-run + PB7), T2 (one-shot + PB6 pulse counting), IFR/IER, CA1/CA2/CB1/CB2 handshakes, shift register out/in |
| 3 | Apple IWM floppy | `Emulated.HW/Apple/FDD/IWM/*.cs` (270) | `Chips.Apple` (brand-new) | 270 | **15** + 7 `[Ignore]` | Honest port: legacy is a register-storage skeleton. 7 ignored tests document the missing Q6/Q7 state machine, motor/drive/phase/step logic, R/W data path — future work |
| 4 | Mac RTC | `Emulated.HW/Apple/RTC/MacRTC.cs` (401) | `Chips.Apple` | 401 | **21** + 2 `[Ignore]` | Bit-serial protocol over VIA Port B; 256-byte PRAM with `GetPramSnapshot`/`LoadPramSnapshot` persistence. Reset preserves PRAM (battery-backed). `MacRTCPramChanged` named delegate. Ignored: 1Hz IRQ line not modeled, small-PRAM variant flag never branches in legacy |
| 5 | Mac BW Video | `Emulated.Machines/Apple/Machintosh/MacintoshVideoDisplayChip.cs` (98) | `Chips.Apple` (renamed to `MacVDC` per user) | 98 | **16** | `DisplayChipBase + IDisplayChip`, 512x342 1-bit, `MacVideoRamRead` named callback. PA6-toggled main/alt buffer at $1A700 / $12700. Polarity verbatim: bit=1→black, bit=0→white |
| 6 | NCR 5380 SCSI | `Emulated.HW/NCR/SCSI/NCR5380/NCR5380SCSI.cs` (~1000) | `Chips.NCR` (brand-new) | ~700 + plug-in target iface | **22** + 1 `[Ignore]` | MAME-derived; full 8-register surface, mini-bus replaces shared `SCSIBus` infrastructure. `INcr5380Target` plug-in. Ignored: parity-IRQ-mask path not isolatable without host-glue port |

**Total Wave 3 chip work**: 121 new passing tests, 10 ignored placeholders (each with a written reason), 4 packages, 0 build warnings.

## Architectural decisions taken

- **Chips, not machines, own chip code**. `MacVDC`, `MacRTC`, and `IWM` all live in `Chips.Apple` so other Apple machines (MacII, Apple IIgs SuperDrive) can reuse them.
- **Named delegates only**. Every event uses a purpose-built delegate type — `Mos6522InterruptChanged`, `MacRTCPramChanged`, `MacVideoRamRead`, `Z8530InterruptChanged`, `IwmInterruptChanged`, etc. Zero `event Action<...>` introduced.
- **Address ranges set post-construction** via `SetAddressRange(start, end)` — every chip's constructor takes only a `string name`. Machines wire ranges via `bus.AttachMemoryDevice(...)`.
- **Comments preserved verbatim**. Datasheet refs, ASCII pin diagrams, ROM-quirk explanations carried over. Only adjustment: fix malformed XML doc syntax that breaks the strict NuGet build.
- **Honest porting**. When the legacy is a skeleton (IWM), tests document what works and `[Ignore]` placeholders document what doesn't. No fudging to make missing behavior look working.

## Stub legacy features carrying `[Ignore]` tests (future work)

### IWM (7 ignored — entire chip is a register-storage skeleton)
- Q6/Q7 soft-switch state machine
- Motor on/off events
- Drive select events
- Head step pulses
- Write-data path
- Read-data path
- Status SENSE bit

### MacRTC (2 ignored)
- 1Hz interrupt line (legacy doesn't model the IRQ output)
- Small-PRAM variant addressing (`_isBigPram` flag exists but never branches)

### NCR 5380 (1 ignored)
- IRQ-masked-when-disabled — parity-check path needs host glue to test in isolation

## Next on Wave 3

`Machines.MacClassic` (Mac Plus / SE) — the actual machine that wires MC68000 + Z8530 SCC + 6522 VIA + IWM + MacRTC + MacVDC + NCR 5380 into a working system. Then Wave 4 starts on Sun-2.

## Commits landed this session

- `34077f1` — `Machines.AtariST`: Wave 2 step 7
- `_______` — `Chips.Zilog`: Wave 3 step 1 (Z8530 SCC)
- `_______` — `Chips.MOS`: Wave 3 step 2 (6522 VIA)
- `_______` — `Chips.Apple`: Wave 3 step 3 (IWM)
- `_______` — `Chips.Apple` + `Chips.NCR`: Wave 3 steps 4-6 (MacRTC, MacVDC, NCR 5380)
