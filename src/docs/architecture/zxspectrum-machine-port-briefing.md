# Sinclair ZX Spectrum Machine Port — LLM Briefing

Self-contained brief for porting the **Sinclair ZX Spectrum** family
(16K / 48K / 128K / +2 / +2A / +3) into the RetroCoreLabs NuGet
ecosystem. Read this end-to-end before writing any code. The
companion skills and architecture docs cited inline are
authoritative — when this brief disagrees with a skill, the skill wins.

> **Status when this brief was written (2026-05-17):**
> - `RetroCore.CPU.Z80` is on master and used by
>   `Machines.Tiki100`, `Machines.CpmZ80`. Verified API:
>   `public partial class CpuZ80 : CpuBase` with ctor
>   `public CpuZ80(ISystemBus systemBus)`
>   (`src/CPU/RetroCore.CPU.Z80/src/CpuZ80.cs:59,80`).
> - `RetroCore.Chips.GeneralInstruments` is on master
>   and ships `AY38910` (covers `AY38910ChipType.AY38912` — the
>   exact variant used by the 128K Spectrum). It is an
>   `IIODevice + ISoundChip` (`AY38910.cs:47`).
> - **`RetroCore.Chips.Sinclair` does NOT exist on
>   master.** The ULA needs a home. This brief recommends creating
>   it as a new vendor-namespaced chip package (option (a) in the
>   TODO). The rationale and scaffolding sequence are below.
> - The `Machines.ZXSpectrum` package contains only a `TODO.md`
>   stub — no src/, no csproj, no sln.
> - Legacy code lives at `Emulated.Machines/Sinclair/ZXSpectrum/`
>   (496-line `SpeccyMachine.cs`, 159-line `SpeccyMemory.cs`, the
>   `Chips/` folder with `Beeper.c` [sic — `.c` extension, actually
>   C# content], `Border.cs`, `Screen.cs`, `ScreenV2.cs`,
>   `ScreenV3.cs`, plus `ROMChips/` and `ROMHooks/`).
> - Legacy machine boots the 48K ROM and currently auto-loads
>   Manic Miner via `Games.manicMiner` when `_LOAD_MANIC_` is
>   defined (`SpeccyMachine.cs:8,161-181`). The port targets the
>   plain-ROM banner first.

## Hard rules — non-negotiable

1. **Use canonical `SystemBus` + `MachineBuilder` everywhere.** No
   `MyMemory : ISystemBus`. No `SystemBusAdapter` (the legacy
   `SpeccyMachine.cs:126` uses `new SystemBusAdapter(mem)` —
   **do not lift that pattern**, see
   `feedback_never_subclass_isystembus`). The Tiki100 port at
   `src/Machines/Tiki/RetroCore.Machines.Tiki100/src/Tiki100Machine.cs:499-506`
   is the canonical Z80-on-MachineBuilder shape.
2. **Preserve every comment verbatim** when lifting code from
   `Emulated.Machines/Sinclair/ZXSpectrum/`. The screen-layout
   datasheet citations at `Chips/ScreenV3.cs:18-52` and the
   keyboard-matrix wiring at `SpeccyMachine.cs:386-405` are
   particularly important — port them across.
3. **Never modify the existing Z80 unit tests** to make this code
   compile (memory `feedback_never_change_unit_tests`).
4. **No LINQ, no `foreach`, no closures on hot paths, no
   `Microsoft.Extensions.Logging`.** Use
   `RetroCore.Common.Logger`. The legacy file
   `SpeccyMachine.cs` already uses `Logger.Log` correctly — keep it.
5. **No Claude / AI attribution in git commits.**
6. **The ZX Spectrum copyright banner appearing on screen + a
   blinking cursor is the regression gate.** The 48K ROM at
   `0x0000-0x3FFF` (lifted from
   `Emulated.Machines/Sinclair/ZXSpectrum/ROMChips/48.rom`) prints
   the © Sinclair Research banner during BASIC interpreter
   initialisation; the cursor blink is the FRAMES-system-variable-
   driven flash bit toggling on the `K` (Keyword) prompt. Without
   a working ULA video path + keyboard scan + 50 Hz interrupt the
   banner never appears.
7. **Per-frame allocations on the hot path are banned** (memory
   `feedback_zero_alloc_hot_path`). The framebuffer must be a
   single cached `uint[]` re-rasterised in place by the ULA,
   exactly like the legacy `ScreenV3.drawScreen()` re-uses
   `private uint[] screen` at `Chips/ScreenV3.cs:57`.
8. **Use PowerShell on Windows for builds** — never bare bash with
   `cd /d`.

## Skills required reading (read in this order)

- `retrocore-machine-integration` — the canonical machine pattern,
  `[Machine]` attribute, debugger wiring, sound / display discovery,
  storage slot registry.
- `retrocore-csharp` — coding standards, member ordering, naming,
  performance prohibitions.
- `retrocore-debugger-spaces` — DAP wire protocol for memory spaces.
  ZX Spectrum 48K is a flat space; 128K has banked ROM/RAM that the
  DAP server needs to surface as separate spaces if a debugger is to
  inspect the inactive bank. See "Memory paging for 128K" below.
- `retrocore-cpu-test` — apply per the relevant unit-test patterns.

## What you're porting — the variant table

The Spectrum line is six silicon variants between 1982 and 1987.
Two are flagships for the first port (48K and 128K). The remainder
are config-driven follow-ups per the TODO.

| configId | Year | RAM | ROM | Sound | Paging | Notes |
|---|---|---|---|---|---|---|
| `"16k"`   | 1982 | 16 KB  | 1 × 16 KB (48k.rom) | Beeper | None | The original. Half-populated 48K board with the top half empty. Follow-up. |
| `"48k"`   | 1982 | 48 KB  | 1 × 16 KB (48k.rom) | Beeper | None | **Default for `new ZXSpectrumMachine()`** — this is the variant the legacy boots today and the banner-regression target. |
| `"128k"`  | 1986 | 128 KB | 2 × 16 KB (128k-0.rom editor / 128k-1.rom 48k-compat) | AY-3-8912 + Beeper | $7FFD bank reg | The "Toastrack". Adds AY sound chip, second ROM (the 48K BASIC is mapped via the ROM-select bit), banked RAM via I/O port $7FFD. |
| `"+2"`    | 1986 | 128 KB | 2 × 16 KB (+2 ROMs, Amstrad-built) | AY-3-8912 + Beeper | $7FFD | Amstrad-era. Built-in tape deck. Same paging as 128K; different ROM image. Follow-up. |
| `"+2A"`   | 1987 | 128 KB | 4 × 16 KB (+3 ROMs) | AY-3-8912 + Beeper | $7FFD + $1FFD | Special paging mode (all-RAM via $1FFD bit 0); same case as +2 but +3 ROM set. Follow-up. |
| `"+3"`    | 1987 | 128 KB | 4 × 16 KB (+3 ROMs) | AY-3-8912 + Beeper | $7FFD + $1FFD | Adds 3" floppy (μPD765A FDC). Follow-up after +2A. |

> **Scope for the first port: `48k` and `128k`.** The other four
> configIds may be declared in the variant enum but their ctors
> throw `NotImplementedException("variant not yet supported")` until
> follow-up commits land their ROM images and bank logic. This
> mirrors the Sun-4c brief's "PROM images other than SS2" approach.

All Spectrum variants share:

- **CPU**: Zilog Z80A (`CpuZ80`, `CpuArchitecture.Z80`).
- **Clock**: 3.5 MHz on 48K; 3.5469 MHz on 128K (PAL colour-subcarrier
  divisor). Both expressed as `_cpu.ClockSpeed = 3_500_000` resp.
  `3_546_900`.
- **Video**: 256 × 192 pixels, 32 × 24 attribute cells (8 × 8 per
  cell, 2-of-16 colours per cell + BRIGHT + FLASH), border 48 px
  L/R + 48 px top + 56 px bottom in PAL hardware. The legacy emu
  uses a reduced 20-px border on all sides
  (`SpeccyMachine.cs:132,186-187`). Port preserves the 20-px
  default and exposes the real PAL border dimensions as a config
  option.
- **Frame rate**: 50 Hz (PAL). 224 T-states per scanline × 312 lines
  on 48K = 69 888 T-states per frame, giving 3 500 000 / 69 888 ≈
  50.08 Hz. 128K uses 228 × 311 = 70 908 T-states per frame =
  50.022 Hz (cited at `Chips/ScreenV3.cs:24-26`).
- **Interrupt**: a single IM 1 interrupt at the start of vertical
  retrace, 50 Hz. Z80 IM 1 vector at `0x0038`.
- **Keyboard**: 8 × 5 matrix scanned via I/O port `0xFE` with the
  upper address byte selecting one of 8 rows (active low). The
  legacy implementation is at `SpeccyMachine.cs:269-297`.
- **Sound**: 48K = single-bit beeper on port `0xFE` bit 4 (EAR)
  and bit 3 (MIC) — `SpeccyMachine.cs:240-242`. 128K adds an
  AY-3-8912 on ports `0xFFFD` (register select) / `0xBFFD` (data).
- **Tape I/O**: read via `0xFE` bit 6 (EAR-IN); write via bit 3
  (MIC-OUT). Both 48K and 128K BASIC use the same ROM `LD-BYTES` /
  `SA-BYTES` routines. Tape input handling is detailed below.

## Package layout — TWO packages

```
src/Chips/RetroCore.Chips.Sinclair/        ← NEW package
  RetroCore.Chips.Sinclair.sln
  Directory.Build.props
  global.json
  nuget.config
  src/
    RetroCore.Chips.Sinclair.csproj
    docs/README.md
    Ula.cs                       ← the Uncommitted Logic Array — the heart
                                   of the Spectrum. IIODevice + IDisplayChip
                                   + ISchedulableDevice. Owns the framebuffer,
                                   the 50 Hz IRQ source, the attribute clock,
                                   the keyboard read multiplexer, the
                                   border colour latch, the beeper bit
                                   shadow, and the contended-memory clock.
    UlaConstants.cs              ← screen geometry constants, border-width
                                   defaults, attribute timing tables.
    UlaPalette.cs                ← the 16 Spectrum colours (8 normal + 8 BRIGHT)
                                   as ARGB uint values.
    Variants/
      UlaVariant.cs              ← enum { Ula48K, Ula128K } — selects
                                   timing (224 vs 228 T-states/line) and
                                   port-decoding rules.
  tests/
    RetroCore.Chips.Sinclair.Tests.csproj
    UlaScreenLayoutTests.cs      ← pixel-address → screen-coordinate
                                   round-trips per the schema at
                                   Chips/ScreenV3.cs:38-52.
    UlaPortTests.cs              ← port $FE read/write semantics.
    UlaIrqTimingTests.cs         ← 50 Hz interrupt fires once per frame.
    UlaPaletteTests.cs           ← 16-colour palette + FLASH attribute.

src/Machines/Sinclair/RetroCore.Machines.ZXSpectrum/   ← already scaffolded (TODO.md only)
  RetroCore.Machines.ZXSpectrum.sln
  Directory.Build.props
  global.json
  nuget.config
  src/
    RetroCore.Machines.ZXSpectrum.csproj
    docs/README.md
    ZXSpectrumMachine.cs         ← sealed, [Machine(Id="zxspectrum")]
                                   Single class, enum-variant pattern.
                                   Default ctor = "48k".
    ZXSpectrumVariant.cs         ← enum { Spectrum16K, Spectrum48K, Spectrum128K,
                                   SpectrumPlus2, SpectrumPlus2A, SpectrumPlus3 }
    ZXSpectrumConfig.cs          ← struct: RamSize, RomImage(s), ClockHz,
                                   HasAy, HasBankPaging, HasPlus3Paging.
                                   ParseConfigId + ForVariant helpers.
    Rom/
      ZXSpectrumRoms.cs          ← embedded byte[] arrays per variant.
                                   48k.rom is in
                                   Emulated.Machines/Sinclair/ZXSpectrum/
                                   ROMChips/48.rom — lift as a byte[] at
                                   build time (existing precedent:
                                   Tiki100/Rom/TikiRom.cs).
    Keyboard/
      ZXSpectrumKeyboard.cs      ← 8×5 matrix mapper. Uses the abstractions'
                                   HostKey enum (same shape as Tiki100's
                                   KeyboardMapper). Read by the ULA's $FE
                                   handler via a delegate.
    Tape/
      TapPlayer.cs               ← .tap file reader (pulse stream).
      TzxPlayer.cs               ← .tzx reader. Defer to follow-up if
                                   pressed for time; .tap covers 80% of
                                   tape software including the ROM
                                   LOAD "" path used by the cursor-banner
                                   regression test.
  tests/
    RetroCore.Machines.ZXSpectrum.Tests.csproj
    ZXSpectrumVariantTests.cs    ← construction smoke for 48k + 128k.
    ZXSpectrumBannerTests.cs     ← the regression gate fixture.
    ZXSpectrumKeyboardTests.cs   ← matrix mapping round-trips.
```

### Why `Chips.Sinclair` as a new package (option (a))

The TODO at
`src/Machines/Sinclair/RetroCore.Machines.ZXSpectrum/TODO.md:7`
lists three options:

1. New `Chips.Sinclair` package.
2. Fold the ULA into another package.
3. Leave inside `Machines.ZXSpectrum`.

**Recommend option 1**, because:

- Vendor namespacing is the established pattern. `Chips.Apple`,
  `Chips.Atari`, `Chips.Sun`, `Chips.Motorola`, `Chips.MOS`,
  `Chips.Zilog`, `Chips.Mostek`, `Chips.Intersil`, `Chips.Ncr`,
  `Chips.NationalSemi`, `Chips.GeneralInstruments`,
  `Chips.WesternDigital`, `Chips.ThreeCom`, `Chips.Intel`,
  `Chips.Amd` — all exist (verified via `ls Nuget/`). Sinclair
  belongs in the same shape.
- The ULA is reusable in future Sinclair / Amstrad-Sinclair-era
  ports (TS2068 / Pentagon / SAM Coupé share enough video DNA
  that the ULA chip would be subclassed or composed).
- Option 2 (folding into another package) is wrong on principle —
  Spectrum hardware is not Atari, Apple, MOS, or Zilog silicon.
- Option 3 (chip in the machine package) violates the layering
  established by every other machine (Tiki100 reuses
  `Chips.GeneralInstruments`, `Chips.Zilog`, `Chips.WesternDigital`;
  Dragon reuses `Chips.Motorola`).

The ULA chip lands first as its own commit; the machine port
follows. See "Commit cadence" below.

## Class hierarchy (1 machine class, not 6)

```
MachineBase                                    (existing, Machines.Base)
 └── ZXSpectrumMachine          sealed,
                                [Machine(Id="zxspectrum", DisplayName="ZX Spectrum")]
       — Single class covers all 6 within-family variants via
         ZXSpectrumConfig + configId string.
       — Constructs the Ula chip from Chips.Sinclair (always present).
       — Constructs the AY38910 chip from Chips.GeneralInstruments
         (only when Config.HasAy is true — 128K and later).
       — Wires the Z80 CPU at the per-variant ClockHz.
       — Hooks ULA.OnVsync → MachineBase.FlagVSYNC.
       — Hooks ULA.OnInterruptRaised → CpuZ80.SetIrqFlag(IRQ).
       — Takes configId ∈ {"16k","48k","128k","+2","+2a","+3"};
         maps to ZXSpectrumVariant; constructs from
         ZXSpectrumConfig.ForVariant(...). Default = "48k".
       — Implements IGraphicsMachine, IAudioMachine, IInputMachine,
         IMatrixKeyboardMachine — same as Tiki100Machine
         (Tiki100Machine.cs:75).
```

One `[Machine]`-decorated class because every within-family
difference is config-driven (RAM size, ROM image set, clock,
AY presence, paging style). This is the **enum-variant** pattern
per `retrocore-machine-integration` §"Layer 6". The same shape
the Sun-3 / Sun-4c briefings prescribe.

Host UI gets ONE entry ("ZX Spectrum"); user picks "48K" or "128K"
from a variant dropdown the host catalogue surfaces from the
`ZXSpectrumVariant` enum.

## Bus composition with MachineBuilder

### 48K

```csharp
// Inside ZXSpectrumMachine.BuildBus48K():
SystemBus bus = new MachineBuilder()
    .WithCpuType(CpuArchitecture.Z80)
    .Memory()
        // 16 KB ROM at 0x0000-0x3FFF (cassette overlay style — the
        // legacy is at SpeccyMemory.cs:21-22).
        .ROM(0x0000, 0x3FFF, "Spectrum_48k_ROM")
            .LoadArray(ZXSpectrumRoms.Spectrum48k)
        // 16 KB screen / contended RAM at 0x4000-0x7FFF — the ULA
        // contends this bank with the CPU during pixel-fetch
        // windows. Routed via the ULA chip so contended-memory
        // timing can later be added without re-routing.
        .Chip(_ula, "ULA")                     // claims 0x4000-0x57FF screen + 0x5800-0x5AFF attrs
        .Ram(0x4000, 0x7FFF, "Contended_RAM_16KB", useFastPath: false)
        // 32 KB upper RAM, never contended.
        .Ram(0x8000, 0xFFFF, "Upper_RAM_32KB")
    .Build();
```

Critical detail per the Tiki100 reference at
`Tiki100Machine.cs:494-498` and memory `feedback_vram_fastpath_shadow`:
**when a memory-mapped chip (ULA) shares address space with RAM,
the RAM MUST use `useFastPath:false`** or the RAM silently swallows
the chip's writes and the screen stays black. Tiki100 hit this
exact regression. Apply the same rule here.

> **Open question:** does the canonical `MemoryBuilder.Chip()` +
> `.Ram(...useFastPath:false)` pair correctly route a *read*
> through the ULA chip when the ULA needs to observe screen reads
> for contended timing? Survey the SystemBus implementation before
> wiring. If reads always fall to RAM, then contended memory
> emulation requires either (a) the ULA to own the RAM bytes
> outright (lifting them into the chip), or (b) a SystemBus hook
> that fires on every access in the contended range. Verify before
> coding.

### 128K

```csharp
SystemBus bus = new MachineBuilder()
    .WithCpuType(CpuArchitecture.Z80)
    .Memory()
        // ROM 0 (editor) and ROM 1 (48K BASIC) overlaid at 0x0000-0x3FFF.
        // Banked via $7FFD bit 4. Install ROM 1 as the initial overlay;
        // toggle via _bus.SetOverlayEnabled("ROM0"/"ROM1", ...) on $7FFD writes.
        .ROM(0x0000, 0x3FFF, "Initial_ROM_Placeholder")
            .LoadArray(ZXSpectrumRoms.Spectrum128k_Rom1)
        .Chip(_ula, "ULA")                     // claims screen bank 5 + (when banked) screen bank 7
        // Bank 5: 0x4000-0x7FFF (always — primary screen).
        .Ram(0x4000, 0x7FFF, "Bank5_Screen", useFastPath: false)
        // Bank 2: 0x8000-0xBFFF (always).
        .Ram(0x8000, 0xBFFF, "Bank2")
        // Bank 0/1/2/3/4/5/6/7 banked into 0xC000-0xFFFF — select via
        // $7FFD bits 0-2. Install Bank 0 as initial; swap via
        // _bus.InstallOverlay() / SetOverlayEnabled() on $7FFD writes.
        // (Reuses the same overlay verb the Tiki100 ROM swap uses at
        // Tiki100Machine.cs:520.)
        .Ram(0xC000, 0xFFFF, "Bank0_Initial")
    .Build();
```

128K bank swap mechanics covered in "Memory paging for 128K" below.

### I/O ports

Z80 I/O is `IOChipBuilder` territory. The Tiki100 wires its chips
via `MachineBuilder.IO()...Chip(...)` (verify exact verb at
`src/Core/RetroCore.SystemBus/src/IOChipBuilder.cs:19`).
The ULA's `IIODevice.ReadPort` / `WritePort` methods claim every
port whose low bit is 0 (the Spectrum's I/O decoding is
`A0 == 0` for the ULA — full 16-bit decoding hits any of $00FE,
$01FE, …, $FFFE). Port-mapper installation order:

```csharp
// On ZXSpectrumMachine.ctor (pseudo-code — verify exact builder
// verb against IOChipBuilder.cs):
//   bus.InstallIODevice(_ula, "ULA");            // claims A0==0
//   if (Config.HasAy)
//   {
//       bus.InstallIODevice(_ay,  "AY-3-8912");  // claims $BFFD + $FFFD
//   }
```

The legacy uses CPU-level events
(`cpu.IOPort.OnIOReadEvent += IOPort_OnIOReadEvent;` at
`SpeccyMachine.cs:152-153`). **Do not lift that pattern** — route
I/O through the bus's IIODevice mapper as Tiki100 does.

## CPU wiring

```csharp
// ZXSpectrumMachine.ctor (mirrors Tiki100Machine.cs:161-167):
private static (SystemBus.SystemBus bus, Ula ula) BuildComponents(ZXSpectrumConfig cfg)
{
    Ula ula = new Ula(cfg.IsAtLeast128K ? UlaVariant.Ula128K : UlaVariant.Ula48K);
    SystemBus.SystemBus bus = cfg.IsAtLeast128K
        ? BuildBus128K(ula, cfg)
        : BuildBus48K(ula, cfg);
    return (bus, ula);
}

private ZXSpectrumMachine((SystemBus.SystemBus bus, Ula ula) components, ZXSpectrumConfig cfg)
    : base(components.bus, new CpuZ80(components.bus))
{
    _config = cfg;
    _bus = components.bus;
    _cpu = (CpuZ80)Cpu;
    _ula = components.ula;
    _cpu.ClockSpeed = cfg.ClockHz;     // 3 500 000 or 3 546 900

    if (cfg.HasAy)
    {
        _ay = new AY38910(0xFFFD, "AY-3-8912",
                          cfg.ClockHz / 2,        // AY runs at CPU/2 = 1.75 MHz
                          44100, 0.5f,
                          AY38910ChipType.AY38912);
        _soundMixer = new SoundMixer(sampleRate: 44100, bufferSize: 512);
        _soundMixer.AddChip(_ay);
    }

    _keyboard = new ZXSpectrumKeyboard();
    _ula.OnKeyboardScan = row => _keyboard.ReadRow(row);   // delegate, NOT EventArgs

    _ula.OnInterruptRaised += () => _cpu.SetIrqFlag(IrqType.IRQ);
    _ula.OnVsync           += state => { if (state) FlagVSYNC = true; };

    Reset();
}
```

**Do not** subscribe `cpu.OnClockOut += Cpu_OnClockOut` and manually
tick chips like the legacy does at `SpeccyMachine.cs:149,305-346`.
Use the canonical Run loop that calls `_cpu.ExecuteOne()` then walks
chip ticks by the returned cycle count — the Tiki100 pattern at
`Tiki100Machine.cs:243-288` is the template. The scheduler-driven
`ISchedulableDevice` route (memory
`feedback_clockspeed_zero_realtime_paced`) is also acceptable.

## ULA wiring — the heart of the Spectrum

The ULA (Uncommitted Logic Array) is a single Ferranti gate-array
chip that does video, audio mux, keyboard read, border colour, and
the 50 Hz interrupt. The legacy splits this across `Chips/Screen*.cs`
+ inline handlers in `SpeccyMachine.cs`. The port consolidates
into ONE `Ula` chip in `Chips.Sinclair`.

### Roles the Ula chip implements

```csharp
public sealed class Ula : ChipBase, IIODevice, IDisplayChip, ISchedulableDevice
{
    // ── Video timing ────────────────────────────────────────────
    // 50 Hz frame rate. 224 (48K) or 228 (128K) T-states per line.
    // 312 (48K) or 311 (128K) lines per frame.
    // Layout per Chips/ScreenV3.cs:24-26 (preserve those citations).
    //
    // Border above + below screen (per PAL); 48 px L/R + 48 top +
    // 56 bottom on real hardware. Legacy uses 20 px on all sides
    // (SpeccyMachine.cs:132). Port preserves the 20-px default.

    // ── Screen memory layout ────────────────────────────────────
    // 6144 bytes bitmap data at 0x4000-0x57FF.
    //   192 lines × 32 bytes; lines are NOT linear:
    //     address = 0x4000 | ((y & 0xC0) << 5)
    //                     | ((y & 0x07) << 8)
    //                     | ((y & 0x38) << 2)
    //                     | (x >> 3)
    //   (Lift the table from Chips/ScreenV3.cs:44-52 verbatim.)
    //  768 bytes attribute data at 0x5800-0x5AFF.
    //   32 × 24 cells, 1 byte/cell: bits 0-2 INK, bits 3-5 PAPER,
    //   bit 6 BRIGHT, bit 7 FLASH.

    // ── 16-colour palette ───────────────────────────────────────
    // Normal (BRIGHT=0): 8 colours at 0xCD intensity.
    // Bright (BRIGHT=1): same 8 colours at 0xFF intensity.
    // FLASH toggles INK/PAPER every 16 frames (legacy at
    // SpeccyMachine.cs:202-227 — preserve the counter logic).

    // ── Port $FE — the ULA's only port ──────────────────────────
    // Write (bits):
    //   0-2  Border colour
    //   3    MIC (tape OUT) — also drives the beeper bit on 48K
    //   4    EAR / speaker (beeper bit)
    //   5-7  unused
    // Read:
    //   0-4  keyboard column data (active low) for the row selected
    //        by the upper address byte (A8..A15 — active low rows)
    //   6    EAR-IN (tape input)
    //   7    issue 2/3 distinction (return 1 to claim issue 3)
    //
    // Decoding: A0 must be 0. ALL even ports route here. The
    // legacy IO handler at SpeccyMachine.cs:269-297 cases the
    // full 16-bit port for keyboard rows; the porting agent
    // implements that as a switch on the upper byte inside
    // Ula.ReadPort.

    // ── Public events / delegates ───────────────────────────────
    public delegate byte UlaKeyboardScanHandler(byte rowMask);
    public UlaKeyboardScanHandler? OnKeyboardScan;     // machine wires to ZXSpectrumKeyboard

    public delegate void UlaInterruptHandler();
    public event UlaInterruptHandler? OnInterruptRaised;

    public delegate void UlaVsyncHandler(bool state);
    public event UlaVsyncHandler? OnVsync;

    public delegate void UlaBeeperHandler(bool earBit, bool micBit);
    public event UlaBeeperHandler? OnBeeperBitsChanged;

    public delegate byte UlaScreenReadHandler(ushort address);
    public UlaScreenReadHandler? OnReadScreenByte;     // machine wires this to bus
}
```

Per `retrocore-csharp` and the project rule
"never use 'event Action' which is unclear" (CLAUDE.md), every
public event uses a named delegate, no `EventArgs`.

### Contended memory

On the real ZX Spectrum the ULA contends for the 16 KB screen
bank (`0x4000-0x7FFF` on 48K; banks 5 + 7 on 128K) for 128 of
every 224 T-states per screen line. CPU accesses during that
window are delayed by 1–6 T-states. The legacy emulator **does
not** implement contended memory (verify by searching
`SpeccyMachine.cs` / `SpeccyMemory.cs` for "contend" — no hits).

> **Argument for including contended memory in v1:** without it,
> demos and games timed to the cycle (most border/raster effects)
> render wrong. But the regression gate is the copyright banner,
> not demoscene productions.
>
> **Argument against:** adding contended-memory timing increases
> the bus access cost on every read/write in the contended bank.
> The CpuBase / SystemBus hook to inject T-state penalty per access
> doesn't exist yet (verify). Wiring it is its own multi-day
> design — out of scope for the banner regression gate.
>
> **Recommendation:** ship without contended-memory in v1. Add a
> `ZXSpectrumConfig.ContendedMemory` flag (default false) and a
> follow-up commit. Document the limitation in the README under
> "Known limitations". This matches the legacy behaviour, so no
> regressions vs current Emulated.Machines.

### Rasterisation strategy

The ULA owns a cached `uint[] _framebuffer` sized
`Width * Height` (e.g. 296 × 232 with default 20-px border) and
rasterises it in place per frame. **No `new uint[...]` calls per
frame** (per `feedback_zero_alloc_hot_path`). Use the legacy
`ScreenV3` shape at `Chips/ScreenV3.cs:57,88-115` as the starting
point but consolidate `Refresh()` and `drawScreen(flash)` into a
single zero-alloc `Rasterise(bool flash)`.

The ULA's `IDisplayChip.GetDisplayBuffer()` returns the cached
buffer. The host blits it directly (no allocation, no `BlockCopy`).
Compare against the legacy `SpeccyMachine.cs:216-228` which already
does this for the `uint[]` path but still allocates a `byte[]` for
the SDL path (`GetScreenInBytes` at line 205). The port DOES NOT
implement `GetScreenInBytes` — the host adapter does any byte/uint
conversion via a single cached scratch buffer if required.

## AY-3-8912 wiring for 128K

`AY38910` is already on master at
`src/Chips/RetroCore.Chips.GeneralInstruments/src/AY38910.cs:47`
and supports the 128K Spectrum's variant via
`AY38910ChipType.AY38912`. The Tiki100 reference at
`Tiki100Machine.cs:169` is one constructor call.

Ports for the Spectrum 128K:
- `$FFFD` — register select (write)
- `$BFFD` — register data (write); also reads register $0E for the
  parallel-port-as-keypad shenanigans (not in scope).

Both ports decode with `A1 == 0, A14 == 1, A15 == 1` for `$FFFD`
and `A1 == 0, A14 == 1, A15 == 1` swapped on bit 14 for `$BFFD`.
Implement as the AY's `ReadPort` / `WritePort` claiming addresses
where `(port & 0xC002) == 0xC000` (register-select) or
`(port & 0xC002) == 0x8000` (data). Verify the masks against
`Chips/ScreenV3.cs` neighbouring docs and the floooh/chips
`zx.h` reference cited at `SpeccyMachine.cs:34-44`.

`AY38910` runs at CPU/2. Drive it from the per-frame Run loop
via a cycle accumulator, exactly like Tiki100 at
`Tiki100Machine.cs:267-273`. The mixer (`SoundMixer`) handles
sample emission.

The 48K beeper is not the AY — it's a 1-bit speaker driven by
port `$FE` bits 3 and 4. Wire it to either a dedicated `Beeper`
chip in `Chips.Sinclair` (small — derive from the legacy
`Chips/Beeper.c` [sic] which despite the extension is C# at
115 lines) or as an inline `ISoundChip` exposed by the ULA. The
cleaner shape is a separate `Beeper` chip; the ULA fires
`OnBeeperBitsChanged(earBit, micBit)` and the machine bridges
that to the beeper. Both 48K and 128K have a beeper (the AY does
NOT replace it).

## Memory paging for 128K

The 128K, +2, +2A, and +3 all add bank paging via port `$7FFD`:

```
bit 0-2  RAM bank (0-7) → 0xC000-0xFFFF
bit 3    Screen select: 0 = bank 5 (0x4000-0x7FFF), 1 = bank 7
bit 4    ROM select: 0 = ROM 0 (editor/menu/48k toggle), 1 = ROM 1 (48K BASIC)
bit 5    "lock paging" — once set, further $7FFD writes ignored until reset
```

+2A / +3 add a second paging port `$1FFD`:
```
bit 0    1 = special "all RAM" mode (banks 0/1/2/3 mapped instead of ROM + RAM)
bit 1-2  Special-mode bank selection
bit 3    ROM high-bit (combined with $7FFD bit 4 = 4 ROMs)
bit 4    Disk motor (+3 only)
bit 5    Printer strobe
```

Implementation strategy in `ZXSpectrumMachine`:

1. The machine subscribes (or installs an IO device) for writes to
   `$7FFD` and `$1FFD`.
2. On `$7FFD` write:
   - Recompute the RAM overlay at `0xC000-0xFFFF`. Use
     `_bus.SetOverlayEnabled("Bank0", false)` etc., or
     `_bus.InstallOverlay(0xC000, 0xFFFF, _ramBanks[bank], false, $"Bank{bank}", enabled:true)`.
     The Tiki100 ROM swap at `Tiki100Machine.cs:350-359` is the
     reference verb.
   - If bit 3 changed, update which bank the ULA reads for screen
     data (ULA exposes a `ScreenBank` property).
   - If bit 4 changed, swap the ROM overlay similarly.
   - If bit 5 sets, latch a `_pagingLocked` flag.
3. On `$1FFD` write (+2A/+3 only): handle special all-RAM mode.

**Caveat:** the `InstallOverlay` / `SetOverlayEnabled` API was added
as default-interface verbs on `ISystemBus`
(memory `nuget_expansion_card_pattern.md`). Verify both are
present and functional on master before relying on them. If
`SetOverlayEnabled` doesn't accept hot-swap of a previously-installed
overlay, fall back to keeping all 8 RAM banks as `byte[]` arrays
owned by the machine and switching by `InstallOverlay` on every
paging write (heavier but correct).

## Variants — config-driven inside the `[Machine]` class

```csharp
[Machine(
    Id = "zxspectrum",
    DisplayName = "ZX Spectrum",
    FolderName = "ZXSpectrum",
    WindowTitle = "ZX Spectrum Emulator",
    Description = "Sinclair ZX Spectrum (Z80, ULA video). Variants: 16K, 48K, 128K, +2, +2A, +3.",
    Family = "Z80",
    Vendor = "Sinclair Research",
    ScreenWidth = 296,    // 256 + 20 + 20
    ScreenHeight = 232,   // 192 + 20 + 20
    XFactor = 3,
    YFactor = 3,
    Tags = new[] { "micro", "z80", "home-computer", "british", "sinclair", "1982" })]
[MediaDirectory(MachineMediaType.Tapes,       "Tapes",       "Cassette tape files (.tap, .tzx, .pzx)")]
[MediaDirectory(MachineMediaType.Programs,    "Programs",    "Program files (.z80, .sna - memory snapshots)")]
[MediaDirectory(MachineMediaType.SaveStates,  "SaveStates",  "Save state files")]
[MediaDirectory(MachineMediaType.Screenshots, "Screenshots", "Screenshot files")]
public sealed class ZXSpectrumMachine : MachineBase, IGraphicsMachine, IAudioMachine, IInputMachine, IMatrixKeyboardMachine
{
    /// <summary>Default = 48K (the model the legacy emulator boots today and the banner-regression target).</summary>
    public ZXSpectrumMachine() : this("48k") { }

    public ZXSpectrumMachine(string configId)
        : this(BuildComponents(ZXSpectrumConfig.ForVariant(ZXSpectrumConfig.ParseConfigId(configId))),
               ZXSpectrumConfig.ForVariant(ZXSpectrumConfig.ParseConfigId(configId)))
    {
    }

    private ZXSpectrumMachine((SystemBus.SystemBus bus, Ula ula) components, ZXSpectrumConfig cfg)
        : base(components.bus, new CpuZ80(components.bus))
    {
        // ... see "CPU wiring" above
    }

    public ZXSpectrumConfig Config => _config;
}
```

Lift the `MachineMediaType` set verbatim from the legacy at
`SpeccyMachine.cs:103-106`.

## Tape input handling

The cursor-banner regression gate does NOT require tape to work —
the 48K ROM prints the banner before it ever touches tape I/O.
But the TODO calls out tape ROM loading as a fast follow.

Plain `.tap` files are a sequence of `length-prefixed blocks`:
```
2 bytes  block length (little-endian)
N bytes  block data (first byte = flag: 0x00 header / 0xFF data,
                       last byte = parity)
```

The standard ROM loader at `LD-BYTES` (`0x0556` in the 48K ROM)
reads tape bits by sampling port `$FE` bit 6 and timing pulses.
A `TapPlayer` is a state machine that:
1. Owns a `byte[]` of the .tap file.
2. On each ULA `Tick()`, advances a pulse-state counter to produce
   the next EAR-IN bit (1 or 0) for the current pulse.
3. Exposes `bool EarIn { get; }` which the ULA samples when port
   `$FE` is read.

**`.tzx` is more complex** (pulse-level encoded with control blocks).
Defer to a follow-up commit. **`.tap` covers the banner-and-LOAD path**
which is the regression gate's only tape requirement (if any tape
test gets added).

**Fast loaders** (the ROM-trap "skip the analogue path" hack used
by FUSE et al.) are out of scope for v1.

## Tests required

### Variant-driven smoke fixtures

```csharp
[TestFixture]
public class ZXSpectrumVariantTests
{
    [TestCase("48k")]
    [TestCase("128k")]
    public void Construction_BuildsBusAndCpuForFlagshipVariants(string configId)
    {
        ZXSpectrumMachine m = new ZXSpectrumMachine(configId);
        Assert.That(m.Bus, Is.Not.Null);
        Assert.That(m.Cpu, Is.Not.Null);
        Assert.That(m.Cpu, Is.InstanceOf<CpuZ80>());
    }

    [TestCase("16k")] [TestCase("+2")] [TestCase("+2a")] [TestCase("+3")]
    public void Construction_DefersFollowUpVariants(string configId)
    {
        // Until ROM images + paging logic land, follow-up variants
        // throw at construction with a clear message.
        Assert.Throws<NotImplementedException>(() => new ZXSpectrumMachine(configId));
    }

    [Test]
    public void Construction_DefaultIs48K()
    {
        ZXSpectrumMachine m = new ZXSpectrumMachine();
        Assert.That(m.Config.Variant, Is.EqualTo(ZXSpectrumVariant.Spectrum48K));
        Assert.That(m.Cpu.ClockSpeed, Is.EqualTo(3_500_000));
    }

    [Test]
    public void Construction_128K_HasAy()
    {
        ZXSpectrumMachine m = new ZXSpectrumMachine("128k");
        Assert.That(m.Config.HasAy, Is.True);
        Assert.That(m.Cpu.ClockSpeed, Is.EqualTo(3_546_900));
    }
}
```

### ULA unit fixtures (in `Chips.Sinclair.Tests`)

- **`UlaScreenLayoutTests`** — round-trip `(x, y) → screenAddress`
  per the schema lifted from `Chips/ScreenV3.cs:44-52`. Verify
  pixel `(0,0)` lands at `0x4000`, pixel `(255,191)` lands at the
  expected scrambled address.
- **`UlaPortTests`** — write to port `$FE` value `0x07` (white
  border, MIC=0, EAR=0): verify `BorderColour` property = 7,
  `OnBeeperBitsChanged` fires with `(false, false)`. Write
  `0x18`: verify `(true, true)`.
- **`UlaIrqTimingTests`** — `Tick()` exactly 69 888 times (one
  48K frame); count `OnInterruptRaised` invocations; expect 1.
- **`UlaPaletteTests`** — verify the 16 ARGB values match the
  documented Spectrum colour table (compare against the table
  cited in `floooh/chips/zx.h` referenced at `SpeccyMachine.cs:34`).
- **`UlaKeyboardScanTests`** — ULA configured with a stub
  `OnKeyboardScan` that returns `0x1F` for row 0 and `0x0F`
  otherwise; ULA `ReadPort(0xFEFE)` returns `0x1F`; `ReadPort(0xFDFE)`
  returns `0x0F`.

### ZX Spectrum copyright banner regression gate

```csharp
[TestFixture]
public class ZXSpectrumBannerTests
{
    [Test]
    [Timeout(30_000)]
    public void Spectrum48K_Boots_BannerVisibleAndCursorBlinks()
    {
        ZXSpectrumMachine machine = new ZXSpectrumMachine("48k");
        machine.Reset();

        // The 48K ROM prints the banner during BASIC interpreter init.
        // PROM execution reaches the "MAIN" loop (0x12A2) once the
        // banner has been laid into screen RAM. We don't pin a PC
        // address; we look for the banner text in attribute + bitmap
        // memory after running long enough for it to be drawn.
        //
        // The banner is:  "© 1982 Sinclair Research Ltd"
        // It appears at the bottom of the screen (row 21).
        //
        // The cursor (a flashing K) appears at the BASIC prompt
        // after the banner; the FLASH attribute bit toggles every
        // ~16 frames.
        //
        // Run for ~5 simulated seconds (5 × 50 frames × 69 888 T-states
        // ≈ 17.5 M T-states ≈ 17.5 M / 4 ≈ 4.4 M instructions).
        long executed = 0;
        const long MaxInstructions = 8_000_000;
        while (executed < MaxInstructions)
        {
            executed += machine.Run((int)System.Math.Min(MaxInstructions - executed, 100_000));
        }

        // Capture the framebuffer; scan attribute memory for non-zero
        // bytes (banner cells have non-default INK/PAPER) — at least
        // 24 attribute cells worth of banner text must be present.
        uint[] fb = machine.Display.GetDisplayBuffer();
        Assert.That(fb, Is.Not.Null);

        // Sample attribute RAM (0x5800-0x5AFF) for the banner row.
        int nonDefaultAttrCells = 0;
        for (uint addr = 0x5A00; addr < 0x5AFF; addr++)
        {
            byte attr = machine.Bus.ReadMemory(addr);
            if (attr != 0x38 && attr != 0x00) nonDefaultAttrCells++;
        }
        Assert.That(nonDefaultAttrCells, Is.GreaterThanOrEqualTo(20),
            "ZX Spectrum 48K copyright banner must lay non-default attributes into the bottom screen rows");

        // Cursor blink: run another ~32 frames, sample the cursor cell
        // attribute twice 16 frames apart, expect a change in the
        // FLASH-inverted INK/PAPER pair.
        // (Exact cell address depends on the cursor X — typically
        // column 0, row 21 after "© ... ". Survey the legacy boot
        // trace to identify the cell.)
    }
}
```

The exact attribute-memory check needs verification against an
actual legacy boot trace. The porting agent should run the legacy
emulator under a debugger, capture `0x5800-0x5AFF` after the
banner appears, and pick the most stable test pattern.

### What you MUST NOT add as tests

- Tests that pin specific PC addresses inside the 48K ROM —
  ROM disassembly is well-known but version-specific. Use
  framebuffer / attribute-memory inspection instead.
- Tests that depend on the Avalonia host or any UI.
- Tests that exercise Manic Miner or any auto-load snapshot.
  The legacy `_LOAD_MANIC_` define is a developer convenience;
  do not lift it into the port (memory
  `feedback_only_fix_new_nuget` — don't bring forward legacy quirks).
- Tests that depend on AY sound being audible. The mixer can
  run silently and still pass.

## Per-machine perf gate

Per the canonical CPU-completion checklist (memory
`nuget_perf_tracking_requirement`), every machine package ships
a perf gate. Mirror the Tiki100 / Sun-3 pattern: a 1 M-instruction
boot-loop fixture with hard floor `> 5 000 000 instr/sec` on the
Z80 (the Z80 baseline is the 8080's 37 M/sec dispatch ceiling —
Z80 with its prefix tables runs lower; gate at 5 M to leave
headroom). Records to
`src/Machines/Sinclair/RetroCore.Machines.ZXSpectrum/perf/perf-history.jsonl`.

If perf falls below 1 M instr/sec during the banner test, the
ULA rasteriser is the suspect (likely per-pixel allocation or a
hidden boxing). Profile with `dotnet-trace`.

## What you can defer

- **+2 / +2A / +3 variants** beyond ctor-throws-NotImplementedException.
  Banner regression on 48K + construction smoke on 128K is the
  v1 gate.
- **16K variant.** Trivial config delta from 48K (just a smaller
  upper-RAM region) but no current ROM-only test exercises it.
- **Contended memory timing** — see "ULA wiring" argument above.
  Document as a known limitation.
- **TZX tape support.** TAP is enough for the v1 LOAD path if
  one is added at all.
- **Fast loader / ROM trap hooks.** Out of scope.
- **Microdrive / Interface 1.** Out of scope.
- **+3 floppy disk (μPD765A).** Out of scope (needs new chip port
  in `Chips.Nec` or similar).
- **DivIDE, DivMMC, ZXMMC, ESXDOS.** Out of scope (modern peripherals).
- **Multiface 1/3** snapshot / cheat hardware. Out of scope.
- **Kempston joystick** on port `$1F`. Trivial; add as a follow-up.
- **Snapshot loaders** (`.z80`, `.sna`). The legacy uses
  `SnapshotManager` at `SpeccyMachine.cs:137,164-181`. Port these
  AFTER the banner regression passes — they're orthogonal to the
  gate. See memory `nuget_machine_file_drop` for the
  `MachineBase.TryLoadFile` virtual override convention.
- **Border colour visual rendering.** The ULA can store the border
  colour byte without rasterising the border to the framebuffer
  in v1 — banner test doesn't inspect border pixels. Add full
  border render in a follow-up.

## What you MUST NOT defer

- **ULA video rasterisation (bitmap + attribute) in the 256×192
  inner screen area.** Without this no banner appears. Period.
- **ULA 50 Hz IM 1 interrupt.** Without this the BASIC interpreter's
  main loop (`MAIN-EXEC` / `MAIN-4` etc.) never advances — no
  cursor blink, no keyboard polling.
- **Port `$FE` keyboard read multiplexer.** The ROM polls keys
  inside the main loop; broken reads cause infinite spin and
  the banner never settles into the cursor state. Verify by
  inspecting `LAST-K` system variable behaviour in attribute RAM.
- **48K memory map (16 KB ROM + 48 KB RAM with correct ROM
  write-protection).** Writes to `0x0000-0x3FFF` must be no-ops,
  not bus errors. The legacy at `SpeccyMemory.cs:60-64`
  silently swallows ROM writes — the canonical `.ROM(...)` builder
  verb does this automatically per Tiki100 reference at
  `Tiki100Machine.cs:520` (ROM installed as `readOnly:true` overlay).
- **The single `OnInterruptRaised` → `_cpu.SetIrqFlag(IrqType.IRQ)`
  bridge.** Without IM 1 the cursor never blinks even if every
  other path works.

## Honest unknowns to flag before committing

Survey first, then ask the user if any of these block progress:

1. **Does `MemoryBuilder.Chip(..., useFastPath:false)` route reads
   through the chip when the chip also wants to observe screen
   memory reads for contended timing?** The Tiki100 reference uses
   the pattern but TIKI's video chip OWNS its RAM (it's the
   `TikiDisplay` chip itself). For the Spectrum, contended timing
   needs the RAM bytes to live in the bus while the ULA observes
   reads. Verify the `MemoryMapper` dispatch order for reads,
   not just writes, before committing v1's bus layout.

2. **`ISystemBus.InstallOverlay` / `SetOverlayEnabled` semantics
   for HOT swap.** The 128K paging writes `$7FFD` hundreds of times
   per second. Verify that swapping the `0xC000-0xFFFF` RAM bank
   via repeated `InstallOverlay` calls is allocation-free and
   thread-safe on the Run loop. If not, fall back to a custom
   `IMemoryDevice` that owns all 8 banks and dispatches by an
   internal `_currentBank` field.

3. **Is there a `Beeper` shape on master in `Chips.Sinclair` (when
   it exists) or `Chips.Base`?** The legacy `Chips/Beeper.c`
   ([sic] `.c` extension; C# content) is 115 lines and implements
   a single-bit oscillator with low-pass filter. Lift into
   `Chips.Sinclair/src/Beeper.cs` unless an equivalent already
   exists. **If unsure, ask.**

4. **`SoundMixer.AddChip(ISoundChip)` for the beeper.** The
   Tiki100 reference adds the AY this way. Verify the beeper's
   sample rate / mix-down behaviour against the mixer's
   expectations.

5. **48K ROM image bytes — is the legacy `ROMChips/48.rom` binary
   file the right one?** Compare SHA against the well-known
   Amstrad-released 48K ROM (the public-domain "Spectrum 48K v2"
   image, SHA-1 `5ea7c2b824672e914525d1d5c419d71b84a426a2` per
   World of Spectrum). If it matches, lift verbatim as
   `byte[] ZXSpectrumRoms.Spectrum48k`. If not, **stop and ask**.

6. **128K ROM image availability.** The legacy code does NOT
   appear to load a 128K ROM (search `ROMChips/` — only `48.rom`,
   `KernelChip.cs` referencing `spectrum48k`, and `Games.cs`).
   The 128K port needs both ROM 0 (editor) and ROM 1 (48K BASIC).
   Source: Amstrad public-domain 128K ROM set
   (`128-0.rom`, `128-1.rom`). The host expects them at
   `Roms/zx-spectrum-128k/` per the storage contract; document
   the path. **If the ROMs aren't bundled, 128k variant smoke
   test should `[Ignore("128K ROMs not yet bundled")]`** until they
   land.

7. **Does the canonical `IIODevice.ReadPort` / `WritePort` signature
   accept full 16-bit ports?** The Z80 puts the high byte on the
   bus when `OUT (n),A` is used and on every `OUT (C),r`, so the
   ULA needs the full 16-bit port to do keyboard row decoding.
   Verify `IIODevice` at
   `src/Core/RetroCore.SystemBus/src/IOPortMapper.cs:55,77`
   — `ReadPort(uint port)` / `WritePort(uint port, byte value)` —
   the `uint` is wide enough; confirm CpuZ80 propagates the full
   16-bit value (high byte from A or from `B`) on `OUT (C),r` and
   `IN r,(C)`.

8. **Whether the `MachineMediaType.Tapes` enum value exists.**
   The legacy uses it at `SpeccyMachine.cs:103`. Verify against
   `RetroCore.Abstractions.Machines.MachineMediaType`.

## Stop and ask

Do not guess. Stop and ask when:

- The existing CPU.Z80 tests fail after any of your commits —
  the new code is wrong (memory `feedback_never_change_unit_tests`).
- The banner-regression test fails persistently and you can't
  identify the divergence from legacy behaviour in 30 minutes of
  investigation. Compare against a legacy boot trace; the legacy
  IS known to produce the banner today.
- A 48K ROM image SHA mismatch is found — confirm with the user
  which release-version to ship.
- `MemoryMapper` read-routing doesn't dispatch through the ULA
  chip for the contended bank — this is a foundational architectural
  question, escalate before designing around it.
- You find yourself wanting to subclass `ISystemBus` or write a
  `SpeccyMemory : ISystemBus` like the legacy. Don't.
- You find yourself wanting to wire CPU events
  (`cpu.OnClockOut`, `cpu.IOPort.OnIOReadEvent`, `cpu.IOPort.OnIOWriteEvent`
  per `SpeccyMachine.cs:149,152-153`). Don't — use the bus's
  `IIODevice` mapper and the canonical Run loop.

## Commit cadence

The numbered sequence below is mandatory. Scaffold `Chips.Sinclair`
FIRST because the machine depends on the ULA chip type.

1. **`Chips.Sinclair` package scaffolding** — empty package builds
   (csproj, sln, Directory.Build.props, README, test csproj).
2. **`Ula` chip skeleton** in `Chips.Sinclair/src/Ula.cs` —
   `IIODevice + IDisplayChip + ISchedulableDevice`, ports stubbed,
   palette + screen-address table populated. Unit tests for screen
   layout + palette.
3. **`Ula` port `$FE` handler** — border colour latch, beeper
   bits + event, keyboard scan delegate. Unit tests.
4. **`Ula` interrupt + frame timing** — 50 Hz IM 1 fires once per
   frame; `OnVsync` event. Unit tests.
5. **`Ula` rasterisation** — full 256×192 bitmap + attribute
   render into the cached `uint[]` framebuffer. FLASH counter.
   Unit tests.
6. **`Beeper` chip in `Chips.Sinclair`** (port from legacy
   `Chips/Beeper.c`). `ISoundChip`. Unit tests.
7. **`Machines.ZXSpectrum` package scaffolding** — csproj, sln,
   etc. Empty package builds.
8. **`ZXSpectrumVariant` enum + `ZXSpectrumConfig` struct**
   (`ParseConfigId`, `ForVariant`, `ValidConfigIds`). Unit tests.
9. **`ZXSpectrumRoms`** — embedded 48K ROM bytes. 128K ROM bytes
   if available (otherwise `[Ignore]` 128K tests with a note).
10. **`ZXSpectrumKeyboard`** — 8×5 matrix mapper. Unit tests.
11. **`ZXSpectrumMachine` sealed `[Machine]` class — 48K path
    only.** MachineBuilder bus, ULA + keyboard + beeper wiring,
    Run loop. `ZXSpectrumVariantTests` for "48k" construction
    + default-is-48K.
12. **Banner regression gate** (`ZXSpectrumBannerTests`).
    THIS IS THE GATE — if it fails, debug rather than committing.
13. **128K path** — second ROM, AY-3-8912 wiring, $7FFD bank
    paging. Construction smoke test; banner test on 128K is a
    nice-to-have, not gating.
14. **Per-machine perf gate** + records to `perf/perf-history.jsonl`.
15. **README + CHANGELOG.**

Status update after each commit — one-paragraph summary in the
chat: what landed, test count + green/red, what's next. Don't
push to remote without explicit user authorization.

## Final deliverable

When you've completed the scope above:

1. Table of commits with SHAs and one-line subjects.
2. Test count across the new fixtures (Ula chip unit tests +
   variant smoke + keyboard + banner regression + perf gate).
3. Banner regression result for 48K (PASS expected — this is the
   gate).
4. Construction-only result for 128K (PASS, even without ROMs
   bundled if the ctor handles the missing-ROM case cleanly).
5. Construction-throws-NotImplementedException results for the
   four follow-up variants.
6. Perf gate measurement on the 48K boot inner loop.
7. Honest list of unknowns / blockers encountered.
8. Recommended next package / next port — likely 128K ROM
   bundling + AY sound smoke, or +2/+2A variant landing, or
   contended-memory follow-up.

## Cross-references

- **Companion briefings**:
  - `DOCS/Architecture/sun3-machine-port-briefing.md` —
    enum-variant pattern template.
  - `DOCS/Architecture/sun4c-machine-port-briefing.md` —
    enum-variant pattern + chip-extraction-first commit cadence.
- **Variant + ROM source of truth**: legacy
  `Emulated.Machines/Sinclair/ZXSpectrum/SpeccyMachine.cs:96-194`
  and `ROMChips/48.rom`.
- **ULA legacy reference**: `Chips/ScreenV3.cs` (123 lines, current
  most-complete attempt), `Chips/Screen.cs`, `Chips/ScreenV2.cs`
  (earlier attempts — survey for the most correct bitmap+attribute
  rasterisation), `Chips/Border.cs`, `Chips/Beeper.c`.
- **Z80 CPU NuGet**:
  `src/CPU/RetroCore.CPU.Z80/src/CpuZ80.cs:59,80`.
- **AY-3-8910/8912 NuGet**:
  `src/Chips/RetroCore.Chips.GeneralInstruments/src/AY38910.cs:47`.
- **Canonical Z80 machine reference**:
  `src/Machines/Tiki/RetroCore.Machines.Tiki100/src/Tiki100Machine.cs`.
- **MAME reference**:
  `E:\Dev\Emulators\mame\src\mame\sinclair\spectrum.cpp`
  (per memory `reference_mame_location.md`).
- **FUSE (Free Unix Spectrum Emulator)** — open-source C reference
  for the ULA, contended memory, tape loaders. Cited at
  `SpeccyMachine.cs:51-58`. Repo:
  `https://sourceforge.net/projects/fuse-emulator/`.
- **floooh/chips `zx.h`** — single-file C reference for the whole
  Spectrum, cited at `SpeccyMachine.cs:34`. Useful for the bit-by-bit
  ULA port-decoding logic.
- **TomHarte/CLK Sinclair port** — modern C++ reference cited at
  `SpeccyMachine.cs:41-43`.
- **Memory entries to consult**:
  `feedback_never_subclass_isystembus.md`,
  `feedback_use_machinebuilder_for_all_machines.md`,
  `feedback_never_change_unit_tests.md`,
  `feedback_vram_fastpath_shadow.md`,
  `feedback_zero_alloc_hot_path.md`,
  `feedback_port_legacy_dont_invent.md`,
  `feedback_only_fix_new_nuget.md`,
  `feedback_preserve_comments_on_migration.md`,
  `feedback_analyse_reuse_before_coding.md`,
  `nuget_expansion_card_pattern.md`,
  `nuget_machine_file_drop.md`,
  `cpm80_machine_complete.md` (Z80 reference of complete-stack shape).
