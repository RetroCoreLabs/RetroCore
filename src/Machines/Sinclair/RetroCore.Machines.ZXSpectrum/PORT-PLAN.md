# ZX Spectrum NuGet Port — Implementation Plan

**Plan file:** `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Sinclair\RetroCore.Machines.ZXSpectrum\PORT-PLAN.md`
**Author:** porting agent (grounded against verified source + APIs, 2026-06-15)
**Source of truth:** `src\docs\architecture\zxspectrum-machine-port-briefing.md` (1100 lines). Where this plan differs from the briefing, a **[DISCREPANCY]** note explains why — those are verified-against-code corrections, not assumptions.

---

## 0. Verified facts (surveyed, NOT assumed)

These were confirmed by reading the actual files — citations inline.

### Legacy source (`Emulated.Machines\Sinclair\ZXSpectrum\`)
- Active rasteriser is **`Chips\Screen.cs`** (`Screen : DisplayChipBase, IDisplayChip`, `[ChipConfig(50, ...)]`). It owns `uint[] screen` sized `Height*Width`, draws via `drawScreen(bool flash)`, counts `vsync_cnt` to `cycles_pr_frame = 69888` and fires `OnVsync` + `HasFrame(true)`.
  - **[DISCREPANCY]** The briefing repeatedly cites `ScreenV3.cs:24-52` as the canonical rasteriser. The survey shows **`ScreenV3.cs` is a minimal stub** (renders a magenta rectangle, unused). **`Screen.cs` is the real one**; `ScreenV2.cs` is an earlier per-byte attempt. → Lift the address-scramble + palette + flash logic from **`Screen.cs`**, not `ScreenV3.cs`.
- Screen-address scramble (`Screen.cs:221`): `pixelIndex = screenIndex + (((( y & 0x7)<<3) | ((y & 0x38)>>3) | (y & 0xc0)) << 5)`.
- 16-colour palette table at `Screen.cs:102-127` (normal + bright; a `SwitchColors` R/B-swap variant). Flash handled in `SpeccyMachine.cs:203-204` (counter=16, toggles every 16 frames).
- Port `$FE`: read keyboard rows at `SpeccyMachine.cs:269-297` (rows via `$FEFE,$FDFE,$FBFE,$F7FE,$EFFE,$DFFE,$BFFE,$7FFE`); write beeper bit at `SpeccyMachine.cs:237-242`.
  - **[VERIFY-MAME]** Legacy gates the beeper on **bit 3**. Real hardware: **bit 4 = EAR/speaker** (the loud beeper line), bit 3 = MIC. Confirm bit mapping against `E:\Dev\Emulators\mame\src\mame\sinclair\spectrum.cpp` (`spectrum_port_fe_w`) before finalising the Beeper wiring. Port the legacy behaviour but correct if MAME disagrees, preserving the legacy comment.
- 50 Hz IRQ: `Screen.Clock(ii)` T-state counter, `cycles_pr_frame = 69888` (48K).
- Keyboard matrix (8×5) at `SpeccyMachine.cs:386-404` — rows/cols documented in §6 below.
- `Chips\Beeper.c` (the C header) — **ignored per user instruction (2026-06-15).** Not a source.
- **Beeper source = the user's existing C# `Beeper.cs`** at `Emulated.HW\Common\Sound\Beeper.cs` (MIT, © Ronny Hansen). Verified: `class Beeper : IOMemoryBase, IDebugChip, ISoundChip`; `Initialize(cpuFreqHz, audioSampleRate, magnitude)`, `SetSound(bool)`, `Clock(InterruptInfo)` counts down 16× fixed-point `CpuTicksPerSample` and `PushSample`s with a 512-tap DC-block filter (`ApplyDcAdjustment`). → **Port this file verbatim** into `Chips.Sinclair\src\Beeper.cs`, keeping the MIT header + all XML docs + the DC-adjust algorithm; only swap the *plumbing* (legacy `IOMemoryBase`/`InterruptInfo`/legacy `SoundMixer` → NuGet `ChipBase, ISoundChip` + NuGet `SoundMixer.PushSample`). No DSP rewrite.
- `KernelChip.cs` holds the embedded 48K ROM `byte[] spectrum48k`. No 128K ROM exists in the legacy tree.
- Datasheet citations to **preserve verbatim**: `Screen.cs:21-35` (tech_48.html / tech_128.html / breakintoprogram screen-layout), `SpeccyMachine.cs:21-46` (floooh/chips, TomHarte/CLK, ZXMAK2). (`Beeper.c` ignored — no citations carried from it.)

### 48K ROM identity — UNKNOWN RESOLVED ✅
- `ROMChips\48.rom` = **16384 bytes, SHA-1 `5ea7c2b824672e914525d1d5c419d71b84a426a2`** — this **matches** the well-known public-domain Amstrad 48K v2 image named in the briefing. → Lift verbatim as `ZXSpectrumRoms.Spectrum48k`. No need to ask.

### Canonical APIs (verified against current master)
- **CpuZ80** (`CPU.Z80\src\CpuZ80.cs:83`): `public CpuZ80(ISystemBus systemBus)`; `public int ExecuteOne()` **returns cycle count**; `ClockSpeed` property; interrupts via `SetINT(byte dataBus=0xFF)` / `SetNMI()` / `ClearINT()` (`CpuZ80.Interrupts.cs:164-178`). `IrqType` enum has `RESET/NMI/IRQ/...`. `AddressMask=0xFFFF`.
- **MachineBuilder**: `.WithCpuType(CpuArchitecture.Z80)` → auto-calls `SetIOPortMask(8)` at `.Build()`. `.Memory()` → `MemoryBuilder`, `.IO()` → `IOBuilder`, `.Build()` → `SystemBus`.
- **MemoryBuilder**: `Ram(start,end,name,useFastPath=true)`, `Ram(start,end,byte[] data,name)`, `ROM(start,end,name).LoadArray(data)`, `Chip<T>(chip,name)`, `Device(IMemoryDevice,name)`, `Mirror(mask)`. Calling `.Memory()` again mid-chain returns a fresh builder on the same bus.
- **I/O**: `bus.AttachIODevice(new LambdaIOHandler(startPort, endPort, LambdaIOReadHandler, LambdaIOWriteHandler, name))`. Delegates: `byte Read(uint port)`, `void Write(uint port, byte value)`. **Ports are full 16-bit `uint`** (`IOPortMapper.cs:55-79`).
- **IIODevice** (`Abstractions\src\Chips\IIODevice.cs`): `uint StartPort/EndPort`, `byte ReadPort(uint)`, `byte PeekPort(uint)` (default→ReadPort), `void WritePort(uint,byte)`, `bool IsMappedPort(uint)`.
- **AY38910** (`Chips.GeneralInstruments\src\AY38910.cs:112`): `AY38910(uint startPort, string name, float cpuFrequencyHz, int audioSampleRateHz=44100, float volume=0.5f, AY38910ChipType chipType=AY38912)`; implements `ISoundChip + IIODevice`.
- **SoundMixer** (`Chips.Base\src\SoundMixer.cs:82`): `SoundMixer(int sampleRate=44100, int bufferSize=128, int ringBufferCapacity=8192)`; `AddChip(ISoundChip)`; `Render(float[], offset, frameCount)`.
- **DisplayChipBase** (`Chips.Base\src\DisplayChipBase.cs:40`): `: MemoryBase, IDisplayChip, ISchedulableDevice`. Subclass implements `GetDisplayBuffer()/GetDisplayBufferSpan()/Capabilities/HasNewFrame/GetDisplayStatistics()/SetActive()`. Base gives `Framebuffer`, `HasFrame(bool)`, `VSync/HSync`, `RecordFrameRendered()`.
- **SystemBus overlays** (`SystemBus.cs:162-196`): `InstallOverlay(start,end,byte[] data,bool readOnly,string name,bool enabled=false)`; `bool SetOverlayEnabled(string name,bool enabled)`. Overlays checked before fast-path; zero cost when none installed.
- **Tiki100Machine** is the canonical Z80 reference: Run loop ticks display **per CPU cycle**, AY at **CPU/2** via a cycle accumulator, throttles every ~30000 cycles via `DelayClockSpeedTicks`. Implements `IConfigurableMachine, IGraphicsMachine, IInputMachine, IMatrixKeyboardMachine, IVirtualKeyboardMachine, IAudioMachine`.

---

## 1. Architecture decisions

| Decision | Choice | Rationale |
|---|---|---|
| ULA home | **NEW `Chips.Sinclair` package** | Vendor-namespacing matches every other chip pkg; ULA is reusable (TS2068/Pentagon/SAM share DNA). |
| ULA shape | `Ula : DisplayChipBase, IIODevice` | DisplayChipBase gives framebuffer + VSync + HasNewFrame free; IIODevice claims port `$FE` (A0==0). |
| ULA ticking | **Per CPU T-state in the Run loop** (NOT scheduler) | It is a raster-timed chip: counts 69888 T-states → IRQ, future contended-mem + border timing need T-state granularity. Matches machine-integration skill's "scanline video clocks directly in run loop." Rasterise lazily in `GetDisplayBuffer()`. |
| Beeper | **Port the user's existing C# `Emulated.HW\Common\Sound\Beeper.cs`** into `Chips.Sinclair\src\Beeper.cs` as `Beeper : ChipBase, ISoundChip` | Reuse the user's MIT DSP verbatim (16× fixed-point downsample + 512-tap DC-block); swap only the base-class/mixer plumbing. `SetSound(bool)` driven by ULA `OnBeeperBitsChanged`; ticked per T-state; `PushSample` to `SoundMixer`. |
| AY-3-8912 | **Reuse** `Chips.GeneralInstruments.AY38910` | Already on master, `AY38912` variant. 128K only. |
| Z80 | **Reuse** `CPU.Z80.CpuZ80` | On master, used by Tiki100/CpmZ80. |
| Bus | **Canonical `SystemBus` via `MachineBuilder`** | Hard rule. No `ISystemBus` subclass, no `SystemBusAdapter`, no CPU events. |
| Variant model | **Single `[Machine]` class + enum-variant + table-driven config** | Adding a model = enum value + config row + ROM bytes (see §7). |

---

## 2. Two-package layout

```
src/Chips/RetroCore.Chips.Sinclair/        ← NEW
  src/  Ula.cs, UlaConstants.cs, UlaPalette.cs, Beeper.cs, Variants/UlaVariant.cs
  tests/ UlaScreenLayoutTests, UlaPortTests, UlaIrqTimingTests, UlaPaletteTests,
         UlaKeyboardScanTests, UlaRasteriseTests, BeeperTests
src/Machines/Sinclair/RetroCore.Machines.ZXSpectrum/   ← TODO.md only today
  src/  ZXSpectrumMachine.cs, ZXSpectrumVariant.cs, ZXSpectrumConfig.cs,
        Rom/ZXSpectrumRoms.cs, Keyboard/ZXSpectrumKeyboard.cs,
        Keyboard/ZXSpectrumVirtualKeyboard.cs, Joystick/ZXSpectrumJoystick.cs,
        Tape/TapPlayer.cs (follow-up)
  tests/ ZXSpectrumVariantTests, ZXSpectrumKeyboardTests, ZXSpectrumJoystickTests,
         ZXSpectrumVirtualKeyboardTests, ZXSpectrumSoundTests, ZXSpectrumBannerTests,
         ZXSpectrumPerfTests
```

Each package: `.sln`, `Directory.Build.props` (inherits `eng/build` for SourceLink), `global.json`, `nuget.config`, `docs/README.md`.

---

## 3. Commit cadence (mandatory order — chip first)

1. **`Chips.Sinclair` scaffolding** — empty package + test project build green.
2. **`Ula` skeleton** — `DisplayChipBase + IIODevice`, ports stubbed, palette + scramble table populated. Tests: screen-layout round-trip + palette.
3. **`Ula` port `$FE`** — border latch, beeper bits + `OnBeeperBitsChanged`, keyboard-scan delegate. Tests: port read/write.
4. **`Ula` IRQ + frame timing** — 50 Hz IM1 fires once per 69888 T-states; `OnVsync`. Tests: IRQ timing.
5. **`Ula` rasterisation** — full 256×192 bitmap+attribute into cached `uint[]`, FLASH counter, border render. Zero-alloc. Tests: rasterise.
6. **`Beeper`** — re-impl from C header (preserve licence/citations), `ISoundChip`. Tests.
7. **`Machines.ZXSpectrum` scaffolding** — package + test build green.
8. **`ZXSpectrumVariant` + `ZXSpectrumConfig`** — `ParseConfigId`, `ForVariant`, `ValidConfigIds`. Tests.
9. **`ZXSpectrumRoms`** — embedded 48K bytes (verbatim from `48.rom`). 128K → `[Ignore]` if not bundled.
10. **`ZXSpectrumKeyboard`** (matrix) + **`ZXSpectrumVirtualKeyboard`** (key layout) + **`ZXSpectrumJoystick`** (Kempston + Sinclair). Tests for each.
11. **`ZXSpectrumMachine` — 48K path** — MachineBuilder bus, ULA+keyboard+beeper+joystick wiring, Run loop, all capability interfaces. Variant smoke tests.
12. **Banner regression gate** (48K) — **THE GATE**. Debug, don't commit-around.
13. **128K path** — 2nd ROM overlay, AY wiring, `$7FFD` paging. Construction smoke (banner 128K nice-to-have).
14. **Sound smoke + perf gate** → `perf/perf-history.jsonl`.
15. **README + CHANGELOG**, then `pwsh src\eng\scripts\sync-port-status.ps1`.

After each commit: one-paragraph status (landed / test count / next). No remote push without explicit OK. No "Claude" in commits.

---

## 4. ULA — the heart (`Chips.Sinclair\src\Ula.cs`)

```csharp
public sealed class Ula : DisplayChipBase, IIODevice
```
- **Video**: 256×192 inner, 32×24 attr cells. Scramble table + palette lifted from legacy `Screen.cs`. Cached `uint[]` framebuffer, rasterise in place in `GetDisplayBuffer()` (no per-frame `new`).
- **Timing**: `UlaVariant.Ula48K` (224 T-states/line × 312 = 69888) / `Ula128K` (228 × 311 = 70908). `Tick()` advances T-state counter, fires `OnInterruptRaised` + `OnVsync(true)` at frame boundary, `HasFrame(true)`, `RecordFrameRendered()`.
- **Port `$FE`** (claims A0==0 → `StartPort=0x0000,EndPort=0xFFFF` with `IsMappedPort = (port & 1)==0`):
  - Write: bits 0-2 border, bit 3 MIC, bit 4 EAR → `OnBeeperBitsChanged(earBit,micBit)` **[VERIFY-MAME bit map]**.
  - Read: bits 0-4 keyboard cols (active low) for the row selected by the upper address byte via `OnKeyboardScan(rowMask)`; bit 6 EAR-IN (tape, later); bit 7 = 1 (issue 3).
- **Named delegates only** (CLAUDE.md rule): `UlaKeyboardScanHandler`, `UlaInterruptHandler`, `UlaVsyncHandler`, `UlaBeeperHandler`, `UlaScreenReadHandler`. No `event Action`, no `EventArgs`.
- **128K**: `ScreenBank` property (bank 5 vs 7) so the machine can repoint screen reads on `$7FFD` bit 3.
- **Contended memory**: deferred (config flag `ContendedMemory=false`), documented as known limitation — matches legacy.

---

## 5. Machine bus composition (`MachineBuilder`)

**48K** — ROM `0x0000-0x3FFF` (readonly), ULA chip claims screen RAM region, contended RAM `0x4000-0x7FFF` with `useFastPath:false` (VRAM-shadow rule — else screen stays black), upper RAM `0x8000-0xFFFF` fast-path. Port `$FE` via ULA `IIODevice`. Kempston joystick `$1F` via small `IIODevice`.

**128K** — ROM1 initial overlay, ULA, Bank5 screen (`useFastPath:false`), Bank2, banked `0xC000-0xFFFF`. `$7FFD`/`$1FFD` paging handled by a machine-owned IO handler that toggles overlays (`InstallOverlay`/`SetOverlayEnabled`) and repoints `Ula.ScreenBank`. AY-3-8912 on `$FFFD`/`$BFFD`.

**Run loop** (Tiki100 shape): `int cycles = _cpu.ExecuteOne();` → tick ULA `cycles` times (T-state granularity) → beeper tick → AY at CPU/2 via accumulator (128K) → throttle every ~30000 cycles. `_ula.OnInterruptRaised += () => _cpu.SetINT();` (Z80 IM1). `Reset()` last line of ctor.

---

## 6. Keyboard, virtual keyboard, joystick (your added requirements)

### 6.1 Physical matrix — `ZXSpectrumKeyboard` (8×5, lifted from `SpeccyMachine.cs:386-404`)
| Row (addr line low) | b0 | b1 | b2 | b3 | b4 |
|---|---|---|---|---|---|
| `$FEFE` | CAPS SHIFT | Z | X | C | V |
| `$FDFE` | A | S | D | F | G |
| `$FBFE` | Q | W | E | R | T |
| `$F7FE` | 1 | 2 | 3 | 4 | 5 |
| `$EFFE` | 0 | 9 | 8 | 7 | 6 |
| `$DFFE` | P | O | I | U | Y |
| `$BFFE` | ENTER | L | K | J | H |
| `$7FFE` | SPACE | SYM SHIFT | M | N | B |

`ReadRow(byte rowMask)` returns active-low column bits; ULA's `OnKeyboardScan` calls it. Host `KeyDown/KeyUp` (from `IInputMachine`) set/clear matrix bits. Reuse the shared `AsciiHostKeyMap` (do NOT copy per-machine — per `retrocore-keyboard-input`). Composite keys (e.g. comma = SYM+N, BACKSPACE = CAPS+0) handled by pressing two matrix coords.

### 6.2 Virtual keyboard — `IVirtualKeyboardMachine` (`ZXSpectrumVirtualKeyboard`)
- Implement `IVirtualKeyboardMachine` like `Tiki100Machine` so the host renders an on-screen Spectrum keyboard with the iconic key-front legends (BASIC keywords, symbol-shifted chars).
- Provide the layout (rows of `{ label, matrixRow, matrixCol, requiresCapsShift, requiresSymShift }`) so the host can draw it and route taps to `KeyDown/KeyUp`.
- Special keys: CAPS SHIFT, SYMBOL SHIFT, ENTER, SPACE, BREAK (CAPS+SPACE). Reset button (Spectrum+) → host key (e.g. Pause/F9 per `machine_front_panel_buttons`), wired to `ColdReset`/`Reset`.
- Tests: tapping a virtual key produces the correct two-coord matrix state and the ROM reads the right `LAST-K`.

### 6.3 Joystick — `ZXSpectrumJoystick` (Kempston + Sinclair)
- **Kempston**: tiny `IIODevice` at port `$1F`, returns digital bitmap **active-HIGH** (b0 Right, b1 Left, b2 Down, b3 Up, b4 Fire, b5-7=0). Subscribe `MachineBase.JoystickPressed/Released` (ignore `JoystickAxis` — digital only).
- **Sinclair / Interface 2**: keyboard-row overlay — J1 → keys `6 7 8 9 0`, J2 → `1 2 3 4 5`; funnel into `KeyDown/KeyUp` on matching matrix coords.
- Config: `port 0` defaults to Kempston; `useSinclairJoystick` option switches to overlay mode.
- Pattern reference: `Dragon\src\Joystick\DragonJoystick.cs` (analogue; ours is simpler/digital).
- Tests: press Up on Kempston → `ReadPort(0x1F)` bit 3 set; Sinclair Up → matrix coord for `9` (J1) goes active-low.

### 6.4 Sound working (your requirement)
- 48K: ULA `OnBeeperBitsChanged` → `Beeper.SetState` → `SoundMixer.AddChip(beeper)`. `IAudioMachine` exposes the mixer so the SDL host plays it.
- 128K: AY-3-8912 added to the same mixer; beeper still present.
- **Live validation** (not just unit tests): after the banner boots, drive a `BEEP` from BASIC (or a tone via AY) and confirm non-silent mixer output, plus listen via the SDL host (see §9).

---

## 7. Variant extensibility (your requirement — add Spectrum+ / 128 / others)

Table-driven so a new model is **one enum value + one config row + ROM bytes**:

```csharp
public enum ZXSpectrumVariant
{
    Spectrum16K, Spectrum48K, SpectrumPlus,      // 48K-class hardware
    Spectrum128, SpectrumPlus2, SpectrumPlus2A, SpectrumPlus3  // 128K-class
}

public readonly struct ZXSpectrumConfig
{
    public ZXSpectrumVariant Variant { get; }
    public int RamSizeKB { get; }          // 16 / 48 / 128
    public uint ClockHz { get; }           // 3_500_000 (48K) / 3_546_900 (128K)
    public bool HasAy { get; }             // 128-class
    public bool HasBankPaging { get; }     // $7FFD
    public bool HasPlus3Paging { get; }    // $1FFD
    public bool HasResetButton { get; }    // Spectrum+ / 128
    public string[] RomImageKeys { get; }  // names into ZXSpectrumRoms
    // ForVariant(v) returns the row; ParseConfigId("+2a") maps string→enum; ValidConfigIds lists them.
}
```

- **ZX Spectrum+ (1984)**: electrically **identical to 48K** — same ULA, same ROM, same 69888 T-states. Differences are case + plastic keyboard + **reset button**. → Config row = 48K with `HasResetButton=true`. configId `"+"` or `"plus"`. Trivial; ships in v1 as a 48K alias (no new ROM).
- **ZX Spectrum 128 "Toastrack" (1985 ES / 1986 UK)**: the planned **128K** path — 128 KB bank-switched RAM, AY-3-8912, RGB out, improved BASIC, two ROMs. configId `"128k"` / `"128"`.
- **v1 ships**: `48k` (banner gate) + `+`/Spectrum+ (alias) + `128k` (construction smoke; banner if ROMs bundled). `16k`, `+2`, `+2a`, `+3` declared in the enum but ctor throws `NotImplementedException("variant not yet supported")` until ROMs + paging land.
- **Adding a future variant** documented in `docs/README.md`: (1) add enum value, (2) add `ForVariant` row, (3) add ROM bytes/key, (4) add a `[TestCase]` to `ZXSpectrumVariantTests`, (5) host catalogue surfaces it automatically from the enum.

---

## 8. Comprehensive unit tests (your requirement)

**`Chips.Sinclair.Tests`**
- `UlaScreenLayoutTests` — `(x,y)→address` round-trips; `(0,0)→0x4000`, `(255,191)→` expected scrambled addr; attribute cell `(col,row)→0x5800+row*32+col`.
- `UlaPaletteTests` — 16 ARGB values incl. BRIGHT; FLASH inversion.
- `UlaPortTests` — write `$FE`=0x07 → border 7, beeper `(false,...)`; write 0x18 → beeper bits set; keyboard read returns selected row.
- `UlaKeyboardScanTests` — stub `OnKeyboardScan`; `ReadPort(0xFEFE)` vs `ReadPort(0xFDFE)` select correct rows.
- `UlaIrqTimingTests` — exactly 69888 `Tick()` → 1 `OnInterruptRaised`; 128K → 70908.
- `UlaRasteriseTests` — write a known bitmap+attr pattern into a backing RAM the ULA reads, rasterise, assert specific framebuffer pixels; assert **zero allocation** across two consecutive frames (re-uses same `uint[]`).
- `BeeperTests` — `SetState` toggling at a known rate produces a non-DC square wave; sample-period math vs sample rate; DC-adjust converges.

**`Machines.ZXSpectrum.Tests`**
- `ZXSpectrumVariantTests` — construction smoke `[TestCase("48k")] [TestCase("128k")] [TestCase("+")]`; default = 48K + ClockSpeed 3_500_000; 128K `HasAy`; follow-up variants throw `NotImplementedException`.
- `ZXSpectrumKeyboardTests` — every matrix coord round-trips; composite keys (BACKSPACE=CAPS+0, comma=SYM+N).
- `ZXSpectrumVirtualKeyboardTests` — virtual key tap → correct two-coord matrix state.
- `ZXSpectrumJoystickTests` — Kempston bitmap (active-high) per direction; Sinclair overlay maps to keyboard coords.
- `ZXSpectrumSoundTests` — beeper toggling yields non-silent mixer `Render`; 128K AY register write yields tone (mixer non-silent). Silent-but-present is acceptable for AY presence.
- `ZXSpectrumBannerTests` (**THE GATE**, `[Timeout(30000)]`) — boot 48K, run ~8M instr, scan attribute RAM `0x5A00-0x5AFF` for ≥20 non-default cells (banner), then verify FLASH bit toggles ~16 frames apart (cursor blink). Exact cell address to be pinned from a **legacy boot trace via DAP** (§9) — do NOT pin ROM PC addresses.
- `ZXSpectrumPerfTests` — 1M-instruction boot loop, floor `> 5_000_000 instr/sec`, append `perf/perf-history.jsonl`.

**Forbidden** (per briefing): pinning ROM PC addresses; UI/Avalonia deps; Manic Miner auto-load (`_LOAD_MANIC_`); requiring audible AY. **Never modify existing Z80 tests** to make this compile.

---

## 9. Debugging & live testing workflow (DAP + RetroCore MCP)

Per your instruction. The SDL2 CLI host must be started **manually first** — I cannot launch it.

1. **Attach the machine to the runner**: add `<ProjectReference>` to `src\Apps\RetroCore.Cli\RetroCore.Cli.csproj` (the `/cli-attach-machine` skill automates this), build Release.
2. **You start the host** (so MCP/DAP are reachable):
   ```
   ! dotnet run -c Release --project src\Apps\RetroCore.Cli -- --mcp --dap
   ```
   Nothing is reachable until it's up (per `reference_start_host_for_mcp_dap`).
3. **RetroCore MCP** (`mcp__retrocore__*`) — `cli_run "machine.start zxspectrum"`, `display.status`, `host.screenshot`, `kb.queue`/`kb.paste` to validate keyboard, `chip.list`/`chip.read` to inspect the ULA. Validate **per machine** with `kb.queue` + screenshot (the keyboard-input skill's proof bar).
4. **DAP MCP** (`mcp__dap-debugger__*`) — connect (TCP 4711), set breakpoints, single-step the 48K boot, read `0x5800-0x5AFF` after the banner to **pin the cursor cell** for the regression test, and trace why the banner/cursor diverges if it does.
5. **MAME** at `E:\Dev\Emulators\mame\src\mame\sinclair\spectrum.cpp` — the reference when behaviour diverges (port `$FE` bit map, ULA timing, palette). Clean-room: read for understanding, don't copy code.

---

## 10. Open items to confirm before/while coding (won't block scaffolding)

1. **MemoryMapper read routing** through the ULA for the contended bank — only matters if/when contended memory is added; v1 defers it. Verify before designing contended timing.
2. **128K ROM images** (`128-0.rom`/`128-1.rom`) not in the legacy tree. If not bundled, 128K banner test `[Ignore("128K ROMs not yet bundled")]`; construction smoke still passes via missing-ROM-tolerant ctor.
3. **Port `$FE` beeper bit (3 vs 4)** — resolve against MAME (§0).
4. **`MachineMediaType.Tapes`** enum value exists — verify in `Abstractions.Machines.MachineMediaType`.

## 10b. DELIVERED (2026-06-15)

- **`Chips.Sinclair`** (NEW package): `Beeper` (user's MIT C# beeper ported to `ChipBase, ISoundChip` — DSP verbatim, plumbing only changed), `Ula` (`DisplayChipBase, IIODevice` — 256×192 attribute video, 50 Hz IM 1 IRQ, port $FE keyboard/border/beeper, FLASH, zero-alloc rasterise), `UlaPalette`, `UlaConstants`, `UlaVariant`. **27 tests green.**
- **`Machines.ZXSpectrum`**: enum-variant machine (48K / Spectrum+ / 128K + declared follow-ups), embedded 48K ROM, `ZXSpectrumKeyboard` (on reusable `MatrixKeyboardBase`), `IVirtualKeyboardMachine` 4-row on-screen layout, `ZXSpectrumJoystick` (Kempston + Sinclair), 128K banked memory (`PagedRamWindow`) + `$7FFD` paging port + AY-3-8912 via `Ay128PortAdapter`, reusable snapshot loaders (`SnaSnapshot`, `Z80SnapshotFile` v1, `ZXSnapshotState`, `ZXSnapshotLoader`) decoupled from the machine. **39 tests green incl. the banner gate + perf gate (13.3M instr/sec, floor 5M).**
- **48K BOOTS** to the © 1982 Sinclair Research banner — regression-locked (`ZXSpectrumBannerTests`).
- Verified-not-assumed corrections made along the way: real rasteriser is legacy `Screen.cs` (not `ScreenV3.cs`); 48K ROM SHA matches the Amstrad image (embedded verbatim); **I/O port mask must be 16-bit** (MachineBuilder defaults Z80 to 8-bit, which is correct for Tiki but silently breaks ZX keyboard-row + $7FFD decode) — fixed via `bus.SetIOPortMask(16)`.
- Wired into `RetroCore.Cli` → `machine.start zxspectrum`.

### Still open / not done here
- **128K editor ROM (ROM 0) not bundled** — 128K constructs, pages, and runs the AY, but boots the 48K-fallback ROM until ROM 0 is supplied. 128K boot is therefore unverified.
- **Live DAP + RetroCore MCP validation**: requires the SDL host to be started manually (`! dotnet run -c Release --project src\Apps\RetroCore.Cli -- --mcp --dap`), which an agent cannot launch. The package is wired and ready for it.
- `.z80` v2/v3, `.tap`/`.tzx` tape, contended memory: deferred (see below).

## 11. Deferred (explicitly out of v1 scope)
Contended memory; TZX; fast-loaders/ROM traps; Microdrive/IF1; +3 μPD765A floppy; DivIDE/DivMMC/ESXDOS; Multiface; snapshot loaders (`.z80`/`.sna`) until after banner gate; full PAL border geometry (20-px default kept).
