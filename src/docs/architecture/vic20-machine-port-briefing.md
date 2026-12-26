# Commodore VIC-20 Machine Port — LLM Briefing

Self-contained brief for porting the Commodore VIC-20 (1980/1981) into
the RetroCoreLabs NuGet ecosystem. Read this end-to-end before
writing any code. The companion skills and architecture docs cited
inline are authoritative — when this brief disagrees with a skill, the
skill wins.

> **Status when this brief was written (2026-05-17):**
> - `RetroCore.CPU.MOS6502` on master, used by Apple I /
>   Apple II / BBC Micro plans. Re-use as-is.
> - `RetroCore.Chips.MOS` exists with **MOS6522 VIA
>   already ported** at
>   `src/Chips/RetroCore.Chips.MOS/src/VIA/MOS6522/MOS6522VIA.cs`
>   (plus Registers, Timer, ShiftRegister, HelperEnum). The C64 brief
>   re-uses the same VIA family path indirectly via CIA but the VIC-20
>   uses **the VIA directly** (not CIA); the chip is already there.
> - **The VIC chip (MOS 6560 NTSC / 6561 PAL) is NOT yet ported.** The
>   legacy file at `Emulated.HW/MOS/Video/Vic-I/MOS6561.cs` is a 52-line
>   stub with `throw new NotImplementedException()` in every method
>   (verified: it has only one register-enum entry `reg1`, no actual
>   decode). **This is the headline blocker** — VIC-20 cannot reach
>   `READY.` without it, because BASIC ROM init writes to the VIC
>   chip's $9000-$900F registers and reads back raster lines.
> - The legacy `Vic20Machine.cs` at
>   `Emulated.Machines/Commodore/VIC20/Vic20Machine.cs:48-92` uses the
>   forbidden `SystemBusAdapter` + `Vic20Memory : MachineMemory` shape
>   (per `feedback_never_subclass_isystembus`). The port discards this
>   wiring and rebuilds via `MachineBuilder`.
> - The legacy machine has **no display**, no audio, no keyboard
>   matrix wired; console mode works via KERNAL ROM hooks at $FFCF /
>   $FFD2 / $F13E (see `Vic20Machine.cs:218-222`).
> - PORT-STATUS row for VIC-20 currently reads `Not started` — flip to
>   `In progress` when an agent picks this up.

## Hard rules — non-negotiable

1. **Use canonical `SystemBus` + `MachineBuilder` everywhere.** No
   `MyMemory : ISystemBus`. No `SystemBusAdapter`. The legacy
   `Vic20Memory.cs` is gone; the port composes the address map in the
   machine ctor via `MachineBuilder`. See
   `feedback_use_machinebuilder_for_all_machines`,
   `feedback_never_subclass_isystembus`, `feedback_always_use_isystembus`.
2. **Preserve every comment verbatim** when lifting code from
   `Emulated.Machines/Commodore/VIC20/`. Datasheet citations, address
   map comments, KERNAL hook lists, history all stay
   (`feedback_preserve_comments_on_migration`).
3. **Never modify existing MOS6502 / MC6522 VIA tests** to make this
   code compile. If a test would fail, the new code is wrong
   (`feedback_never_change_unit_tests`).
4. **No LINQ, no `foreach`, no closures on hot paths, no
   `Microsoft.Extensions.Logging`.** Use
   `RetroCore.Common.Logger`
   (`feedback_logger_not_console`, `feedback_no_ilogger_use_purpose_built_logger`).
5. **No Claude / AI attribution in git commits.** Repo-wide rule.
6. **VIC-20 BASIC `READY.` prompt is the regression gate.** The legacy
   emulator's console mode reaches the prompt by hooking KERNAL
   $FFCF / $FFD2 — that is the bar the port must match. Color text
   rendering through the real VIC chip is the longer-form goal; the
   PROM `READY.` milestone is the gate for "VIC-20 port done".
7. **No `event Action`.** Declare named delegates without `EventArgs`
   per repo-wide project rules.
8. **Use PowerShell on Windows for builds** — never bare bash with
   `cd /d`.

## Skills required reading (read in this order)

- `retrocore-machine-integration` — the canonical machine pattern,
  `[Machine]` attribute, debugger wiring, sound / display discovery,
  storage. VIC-20 has no MMU so the `retrocore-cpu-mmu` skill is NOT
  required.
- `retrocore-csharp` — coding standards, member ordering, naming,
  performance prohibitions, zero-alloc hot path.
- `retrocore-cpu-test` — instruction/disassembly/execution unit-test
  patterns (apply to any VIC-chip tests you add).
- `retrocore-debugger-spaces` — DAP wire protocol for memory spaces.
  VIC-20 needs only the default single physical space; no PIL, no
  ASI, no FC discriminator.

## What you're porting — the variant table

The VIC-20 ships in **two electrical variants** and several
RAM-expansion configurations. Use the **enum-variant** pattern per
`retrocore-machine-integration` §"Layer 6": ONE `[Machine]`-decorated
class with a configId selecting between them. The display chip is the
only piece that actually differs between PAL and NTSC.

| configId | VIC chip | Crystal | CPU clock | RAM (unexpanded) | Notes |
|---|---|---|---|---|---|
| `"ntsc"` | MOS 6560-101 | 14.31818 MHz | 1.022727 MHz | 5 KB | North America. 22×23 text, 176×184 pixels. 60 Hz |
| `"pal"`  | MOS 6561-101 | 17.734472 MHz | 1.108405 MHz | 5 KB | Europe. 22×23 text, 176×184 pixels. 50 Hz. **default for `new Vic20Machine()`** |

The 5 KB unexpanded RAM is the standard "user BASIC" footprint:
1 KB main RAM at $0000–$03FF + 4 KB block at $1000–$1FFF (BASIC
program area). Above that, the address map has gaps that RAM
expansion cartridges fill — see "RAM expansion handling" below.

Common configurations selected by a second optional `ramKb` ctor
argument (or rolled into a richer config struct — your call, the
struct shape is the cleaner one):

| ramKb | Effect | Common name |
|---|---|---|
| 5  | Unexpanded — $0000–$03FF + $1000–$1FFF |
| 8  | +3 KB RAM block at $0400–$0FFF | "Super Expander 3K" footprint |
| 13 | +8 KB at $2000–$3FFF | 8K cart, common |
| 21 | +16 KB at $2000–$5FFF | 16K cart |
| 29 | +24 KB at $2000–$7FFF | full RAM expansion |

Default for both PAL and NTSC = unexpanded 5 KB (matches legacy
`Vic20Memory.cs:55` — the `8*1024` value there is wrong vs the
comment claiming "4k is default"; verify in the period documentation
before locking the default).

> **PAL ↔ NTSC differs only in the VIC chip variant + crystal.** No
> separate MMU, no different chip set. The enum-variant pattern is
> correct here: one `[Machine]` class, one configId. Do NOT split into
> `Vic20NtscMachine` / `Vic20PalMachine` — that's the inheritance
> over-extension `retrocore-machine-integration` §"Layer 6" warns
> against.

## Package layout — one package, one `[Machine]` class

```
src/Machines/Commodore/RetroCore.Machines.Vic20/
  RetroCore.Machines.Vic20.sln
  Directory.Build.props
  global.json
  nuget.config
  src/
    RetroCore.Machines.Vic20.csproj
    docs/README.md
    Vic20Machine.cs              ← sealed, [Machine(Id="vic20")]
                                   MOS6502 + VIC + 2×VIA, 2 configIds, 5 ramKb tiers
    Vic20MachineConfig.cs        ← struct + Vic20VicChip enum (Ntsc6560 | Pal6561)
                                   + RAM-tier helper. Lifted shape from Dragon32.
    Roms/
      Vic20BasicRom.cs           ← lifted verbatim from legacy ROMChips/BasicChip.cs
      Vic20KernalRom.cs          ← lifted verbatim from legacy ROMChips/KernalChip.cs
      Vic20CharRom.cs            ← lifted verbatim from legacy ROMChips/ChargenChip.cs
    Cartridge/
      Vic20CartridgeFactory.cs   ← identify .crt / .prg / raw ROM by size+header
      Vic20RomCartridge.cs       ← IExpansionCard, RomCartridge-style overlay install
    Keyboard/
      Vic20KeyboardMatrix.cs     ← 8×8 matrix on VIA #1 PA / VIA #2 PB
  tests/
    RetroCore.Machines.Vic20.Tests.csproj
    Vic20MachineConstructionTests.cs   ← every configId + every ramKb constructs
    Vic20RomLoadingTests.cs            ← reset vector lands in KERNAL
    Vic20BasicReadyTests.cs            ← the regression gate fixture
    Vic20PerfTests.cs                  ← 1 M-instruction perf gate
```

The **VIC chip itself (6560/6561) does NOT belong in this package** —
it goes in `RetroCore.Chips.MOS/src/Video/VicI/MOS6561.cs`
alongside the existing VIA chip. Surveying first is mandatory; if
absent, port it as a separate commit BEFORE the machine work.

## Class hierarchy (1 class, not 4)

```
MachineBase                                    (existing, Machines.Base)
 └── Vic20Machine            sealed,
                             [Machine(Id="vic20", DisplayName="VIC-20")]
       — Single class covers PAL + NTSC + 5 RAM tiers.
       — Wires MOS6502, VIC (6560 or 6561 per config),
         VIA #1 (system / IRQ / restore key), VIA #2
         (keyboard scan + user port), keyboard matrix.
       — RAM layout depends on Config.RamKb (5/8/13/21/29).
       — ROM regions are fixed regardless of variant.
       — Default ctor = PAL, 5 KB unexpanded.
```

One class because every within-family difference (VIC chip variant,
CPU clock, RAM tier, cartridge content) is config-driven. No
`Vic20MachineBase` is needed — there's nothing to share with.

Host UI gets ONE entry ("VIC-20"); user picks NTSC / PAL and the RAM
tier from a variant dropdown the host catalogue surfaces from
`Vic20MachineConfig.ValidConfigIds`.

## Address map (the source of truth for `MachineBuilder`)

Verified against `Emulated.Machines/Commodore/VIC20/Vic20Memory.cs:24-37`
plus Commodore VIC-20 Programmer's Reference §"Memory Map". The
legacy file's constants are correct EXCEPT for `KernelRomSize`
which is misnamed (KERNAL, not KERNEL — preserve the historic
spelling in port comments anyway).

| Range | Size | Contents | Notes |
|---|---|---|---|
| `$0000-$00FF` | 256 B | Zero page | RAM, always present |
| `$0100-$01FF` | 256 B | CPU stack | RAM, always present |
| `$0200-$03FF` | 512 B | KERNAL/BASIC workspace | RAM, always present |
| `$0400-$0FFF` | 3 KB | RAM expansion block (3K) | Optional |
| `$1000-$1DFF` | 3.5 KB | Main BASIC user RAM | Always present (part of 5 KB unexpanded) |
| `$1E00-$1FFF` | 512 B | Screen RAM (default) | Always present |
| `$2000-$3FFF` | 8 KB | RAM/ROM expansion block 1 | Optional |
| `$4000-$5FFF` | 8 KB | RAM/ROM expansion block 2 | Optional |
| `$6000-$7FFF` | 8 KB | RAM/ROM expansion block 3 | Optional |
| `$8000-$8FFF` | 4 KB | Character ROM | Always present |
| `$9000-$900F` | 16 B | VIC chip registers (MOS 6560/6561) | Always present |
| `$9110-$911F` | 16 B | VIA #1 registers (6522) | Always present |
| `$9120-$912F` | 16 B | VIA #2 registers (6522) | Always present |
| `$9400-$95FF` | 512 B | Colour RAM (nibble-wide) | Always present |
| `$9600-$97FF` | 512 B | Screen RAM mirror (high resolution) | Conditional |
| `$9800-$9BFF` | 1 KB | I/O block 2 (user expansion) | Optional |
| `$9C00-$9FFF` | 1 KB | I/O block 3 (user expansion) | Optional |
| `$A000-$BFFF` | 8 KB | Cartridge ROM slot | Optional (auto-boots when bit pattern matches) |
| `$C000-$DFFF` | 8 KB | BASIC ROM | Always present |
| `$E000-$FFFF` | 8 KB | KERNAL ROM | Always present |

The legacy `Vic20Memory.cs` has `CartridgeAddress = 0xA000`,
`CartridgeSize = 0x1000` (4 KB) — **this is wrong**; the real
cartridge window is 8 KB `$A000-$BFFF`. Use 8 KB in the port.

**Auto-boot detection**: the KERNAL probes `$A004-$A009` at reset
for the signature `0x41 0x30 0xC3 0xC2 0xCD` (`"A0CBM"`); when
present, the KERNAL jumps to the address in `$A000-$A001` instead of
running BASIC.

## Bus composition — MachineBuilder

```csharp
// Inside Vic20Machine.ctor:
SystemBus bus = new MachineBuilder()
    .WithCpuType(CpuArchitecture.MOS6502)
    .Memory()
        // Always-present RAM blocks.
        .Ram(0x0000, 0x03FF, "ZeroPage_Stack_Workspace_RAM")
        .Ram(0x1000, 0x1FFF, "MainBASIC_RAM_4KB")

        // Colour RAM — nibble-wide; full byte slot, BASIC writes low nibble only.
        .Ram(0x9400, 0x95FF, "ColourRAM")

        // Character ROM (always installed; bytes lifted from legacy ChargenChip).
        .ROM(0x8000, 0x8FFF, "CharacterROM").LoadArray(Vic20CharRom.Bytes)

        // BASIC + KERNAL ROMs.
        .ROM(0xC000, 0xDFFF, "BASIC").LoadArray(Vic20BasicRom.Bytes)
        .ROM(0xE000, 0xFFFF, "KERNAL").LoadArray(Vic20KernalRom.Bytes)

        // Chips on the bus — IMemoryDevice slots, NOT separate space.
        .Chip(_vic,  "VIC")    // 0x9000..0x900F
        .Chip(_via1, "VIA1")   // 0x9110..0x911F (system VIA)
        .Chip(_via2, "VIA2")   // 0x9120..0x912F (keyboard / user port VIA)

        // RAM expansion blocks added conditionally per Config.RamKb.
        // (See InstallRamExpansion below.)
    .Build();
```

Notes:

1. **No `useFastPath:false` quirks needed** here because the VIC
   chip address range $9000-$900F does NOT overlap RAM — unlike
   the C64's VIC-II + RAM-under-IO case from
   `feedback_vram_fastpath_shadow`. The colour RAM at $9400 is
   its own region; verify it doesn't share with anything.
2. **Cartridge window** is installed via the
   `IExpansionCard.Install` push-model from
   `nuget_expansion_card_pattern.md` — NOT statically declared in
   the builder. See "Cartridge handling" below.
3. **RAM expansion** blocks are added at runtime by
   `InstallRamExpansion(Config.RamKb)` after `bus.Build()` returns —
   we DO need them visible to the BASIC ROM init path, so install
   them in the ctor before `Reset()`.

## RAM expansion handling

VIC-20 RAM expansion is famously the most complex part of the
machine — BASIC's start-of-program pointer (`$2B`-`$2C`) and
top-of-memory pointer (`$37`-`$38`) move depending on which blocks
are populated, because BASIC RAM and screen RAM relocate when an
8 KB+ expansion is present.

For the port, the **simplest correct model** is:

1. Always install the canonical 5 KB ($0000-$03FF + $1000-$1FFF).
2. Conditionally install $0400-$0FFF (3 KB block) when `ramKb >= 8`.
3. Conditionally install $2000-$3FFF / $4000-$5FFF / $6000-$7FFF
   for the 8K / 16K / 24K tiers.
4. Let the KERNAL probe RAM at boot — it walks memory looking for
   readable RAM and sets pointers automatically. **Do NOT** try to
   "help" the KERNAL by pre-setting zero-page pointers; let it
   discover the memory size itself.

Defer the screen-RAM-relocation logic (BASIC vs. expanded) to the
VIC chip port — when the VIC reads its video matrix from the
configured screen base, the KERNAL will have already set the right
base in `$0288`. The machine doesn't need special-case logic.

## CPU + chip wiring

```csharp
// Vic20Machine.ctor:
CpuMos6502 cpu = new CpuMos6502(bus);
cpu.ClockSpeed = _config.IsPal ? 1_108_405f : 1_022_727f;

_via1 = new MOS6522VIA(0x9110, 0x10, "VIA1");
_via2 = new MOS6522VIA(0x9120, 0x10, "VIA2");
_vic  = new MOS6561(0x9000, 0x10, _config.IsPal);   // PAL vs NTSC timing

// Interrupts:
//   VIA #1 IRQ output  -> CPU IRQ (system IRQ, jiffy timer, RESTORE key)
//   VIA #2 IRQ output  -> CPU IRQ (keyboard scan timer, cassette)
//   VIC raster interrupt -> CPU IRQ (verify in datasheet; some sources say no
//     IRQ from VIC-I, only the CIA equivalents — survey first)
//   Restore key (NMI on C64) -> CPU NMI via VIA #1 CA1
_via1.OnInterrupt += active => { if (active) cpu.SetIrqFlag(IrqType.IRQ);
                                  else cpu.ClearIrqFlag(IrqType.IRQ); };
_via2.OnInterrupt += active => { if (active) cpu.SetIrqFlag(IrqType.IRQ);
                                  else cpu.ClearIrqFlag(IrqType.IRQ); };

// Keyboard matrix: VIA #2 Port B = row scan output, Port A = column input.
_via2.OnPortWrite += (PortType pt, byte v) => { if (pt == PortType.PORT_B) _kbd.SetRow(v); };
_via2.OnPortRead  += (PortType pt, ref byte v) => { if (pt == PortType.PORT_A) v = _kbd.ReadColumn(); };
```

**DO NOT** add a `cpu.OnClockOut` handler that manually calls
`_vic.Tick()` / `_via1.Tick()` / `_via2.Tick()` — chip ticking is
automatic through `ChipBase`/`ISchedulableDevice` (per
`retrocore-machine-integration` §"Layer 7" anti-patterns and the
Dragon machine's `Run()` shape at
`src/Machines/DragonData/RetroCore.Machines.Dragon/src/Dragon32Machine.cs:242-270`).

## MOS6561 chip — the blocker, port it first

The legacy stub at `Emulated.HW/MOS/Video/Vic-I/MOS6561.cs` is
unusable (every method throws `NotImplementedException`). The chip
must be implemented from scratch in
`src/Chips/RetroCore.Chips.MOS/src/Video/VicI/MOS6561.cs`
using:

- **MAME reference**: `E:\Dev\Emulators\mame\src\devices\video\mos6560.cpp`
  (per `reference_mame_location.md`). MAME emulates both 6560
  (NTSC) and 6561 (PAL) in one file with timing constants
  selected by a constructor flag.
- **Commodore VIC-20 Programmer's Reference** — the canonical
  register documentation for the 16-byte register file at
  $9000-$900F.

Register layout (16 bytes, all read/write):

| Offset | Name | Description |
|---|---|---|
| 0  | HORIZ_ORIGIN | bits 0-6 = horizontal origin; bit 7 = interlaced |
| 1  | VERT_ORIGIN  | vertical origin (lines / 2) |
| 2  | NUM_COLS / VIDEO_ADDR | bits 0-6 = columns; bit 7 = bit 9 of video matrix address |
| 3  | NUM_ROWS / CHAR_SIZE | bit 0 = char size (8/16 lines); bits 1-6 = rows; bit 7 = raster bit 0 |
| 4  | RASTER | bits 0-7 = raster line bits 1-8 (read-only) |
| 5  | CHAR_ADDR / MATRIX_ADDR | bits 0-3 = char gen base; bits 4-7 = video matrix base |
| 6  | LIGHTPEN_X | light pen X (read) |
| 7  | LIGHTPEN_Y | light pen Y (read) |
| 8  | PADDLE1    | game paddle 1 (read) |
| 9  | PADDLE2    | game paddle 2 (read) |
| 10 | VOICE1     | bits 0-6 = freq voice 1; bit 7 = enable |
| 11 | VOICE2     | bits 0-6 = freq voice 2; bit 7 = enable |
| 12 | VOICE3     | bits 0-6 = freq voice 3; bit 7 = enable |
| 13 | NOISE      | bits 0-6 = noise freq; bit 7 = enable |
| 14 | AUX_COLOR  | bits 0-3 = volume; bits 4-7 = aux colour |
| 15 | BG_BORDER  | bit 0-2 = border; bit 3 = invert; bits 4-7 = background |

The chip needs to expose:

- `IMemoryDevice` surface (read/write the 16 registers) — already a
  base concept in `Chips.Base`.
- `IDisplayChip` for host framebuffer pulls (mirrors
  `MC6847VDG.OnReadMemory` pattern in the Dragon code).
- `OnVsync` event for IRQ wiring (PAL: 50 Hz, NTSC: 60 Hz) — declared
  delegate type per repo rule "never use `event Action`".
- `Tick(int cycles)` for raster line stepping via `ChipBase`.

For the **`READY.` prompt gate**, you can ship a **minimal stub**
that handles register read/write correctly and ticks raster without
producing a framebuffer. The KERNAL boot path doesn't depend on
visible output — it depends on `RASTER` being readable, `VSYNC`
firing periodically for the jiffy clock, and the registers being
non-zero after BASIC init writes its setup values. A fully-featured
display can land in a follow-up.

## ROM loading

The legacy ROM byte arrays are at:

- `Emulated.Machines/Commodore/VIC20/ROMChips/BasicChip.cs` —
  8 KB BASIC ROM
- `Emulated.Machines/Commodore/VIC20/ROMChips/KernalChip.cs` —
  8 KB KERNAL ROM
- `Emulated.Machines/Commodore/VIC20/ROMChips/ChargenChip.cs` —
  4 KB character generator ROM

Lift each verbatim into `Roms/Vic20*Rom.cs` in the new package as a
`public static readonly byte[] Bytes` constant. Preserve any
checksum / version comments at the top of each file.

ROM loading order during ctor (canonical):

1. Build the SystemBus with the three ROM regions declared and
   loaded from byte arrays.
2. Construct the MOS6502 CPU.
3. Wire the chips (VIA1, VIA2, VIC).
4. Call `cpu.Reset()` AFTER the ROMs are in place — Reset reads
   `$FFFC/$FFFD` for the initial PC, which is `$FD22` (KERNAL
   cold-start) on the unpatched VIC-20 KERNAL.

## Storage / cartridge handling

VIC-20 cartridges are passive ROM dumps that overlay either the
$A000-$BFFF window (most common, BASIC autostart via the `A0CBM`
signature) or one of the expansion blocks $2000-$3FFF / $4000-$5FFF
/ $6000-$7FFF / $A000-$BFFF (multi-bank carts).

Use the `IExpansionCard` push-model from
`nuget_expansion_card_pattern.md`. Reference implementation is in
Dragon (`src/Machines/DragonData/RetroCore.Machines.Dragon/src/Dragon32Machine.cs:209-453`):

```csharp
_expansionHost = new DefaultExpansionHost(
    bus: _bus,
    storage: Storage,
    raiseIRQ: asserted => { /* most VIC-20 carts don't drive IRQ; null OK */ },
    raiseFIRQ: null,    // no FIRQ on 6502
    raiseNMI:  asserted => { if (asserted) _cpu.SetIrqFlag(IrqType.NMI); });

Storage.RegisterSlot(
    new StorageSlotDescriptor("cart", MachineMediaType.Cartridges, 1,
        "VIC-20 cartridge slot", new[] { ".crt", ".prg", ".bin", ".rom", ".a0", ".40", ".60" }),
    mountHandler: (_, stream, name, _) =>
    {
        byte[] bytes = ReadAllBytes(stream);
        if (bytes.Length == 0) return false;
        _installedCart?.Uninstall();
        _installedCart = Vic20CartridgeFactory.Identify(bytes, name);
        _installedCart.Install(_expansionHost);
        return true;
    },
    unmountHandler: _ => { _installedCart?.Uninstall(); _installedCart = null; return true; });
```

The cartridge factory dispatches by filename extension or content:

- `.a0` → install at $A000-$BFFF
- `.20` / `.40` / `.60` → install at $2000 / $4000 / $6000
- `.crt` → has VIC20-CRT header; parse and install all chips
- `.prg` → load address from first two bytes; install RAM overlay at
  that address (not really a cartridge but support it for convenience)

Storage / disk drives (1541) are **out of scope for this port** —
the VIC-20 has serial-bus IEC peripherals but no integrated drive,
and the `Buses.SCSI` / IEC bus families per
`nuget_buses_namespace_family` aren't gating chips for the
`READY.` prompt regression gate.

## Variants — config-driven inside the `[Machine]` class

```csharp
[Machine(
    Id = "vic20",
    DisplayName = "VIC-20",
    FolderName = "VIC20",
    WindowTitle = "VIC-20 Emulator",
    Description = "Commodore VIC-20 — MOS6502 @ ~1 MHz, MOS6560/6561 VIC, 5 KB RAM (expandable to 32 KB). PAL + NTSC variants.",
    Family = "MOS6502",
    Vendor = "Commodore",
    ScreenWidth = 176, ScreenHeight = 184,
    XFactor = 4, YFactor = 4,
    Tags = new[] { "vic20", "commodore", "6502", "home-computer", "1981" })]
[MediaDirectory(MachineMediaType.Cartridges, "Cartridges", "VIC-20 cartridges (.crt, .a0, .20, .40, .60, .prg)")]
[MediaDirectory(MachineMediaType.Tapes,      "Tapes",      "Cassette tapes (.tap, .t64)")]
[MediaDirectory(MachineMediaType.Programs,   "Programs",   "Programs and BASIC source (.prg, .p00)")]
[CartridgeSupport(SupportsHotSwap = false, RequiresReset = true, FileExtensions = ".crt,.a0,.20,.40,.60,.prg")]
public sealed class Vic20Machine : MachineBase, IGraphicsMachine, IInputMachine
{
    /// <summary>Default = PAL, 5 KB unexpanded (the most common VIC-20 in Europe).</summary>
    public Vic20Machine() : this("pal", ramKb: 5) { }

    public Vic20Machine(string configId, int ramKb = 5)
        : base(BuildBus(configId, ramKb), BuildCpu(configId))
    {
        Config = Vic20MachineConfig.ForVariant(
            Vic20MachineConfig.ParseConfigId(configId), ramKb);

        // ... VIA / VIC / keyboard wiring as shown above ...
    }

    public Vic20MachineConfig Config { get; }
}
```

Notes:

- The `Vic20MachineConfig` struct + `Vic20VicChip` enum live in the
  `Machines.Vic20` package (not in `Chips.MOS`) because they're
  machine-port concerns, not chip concerns.
- 2 variants × 5 RAM tiers = 10 logical configurations. Construction
  smoke test covers all 10 combinations.
- The `IsPal` / `IsNtsc` discriminator on the config flows into both
  CPU clock and VIC chip construction.

This is the **enum-variant** pattern per
`retrocore-machine-integration` §"Layer 6 — Variant pattern".

## Tests required

### Construction smoke fixture

```csharp
[TestFixture]
public class Vic20MachineConstructionTests
{
    [TestCase("pal")]  [TestCase("ntsc")]
    public void Construction_BuildsBusAndCpuForEveryVariant(string configId)
    {
        Vic20Machine m = new Vic20Machine(configId);
        Assert.That(m.Bus, Is.Not.Null);
        Assert.That(m.Cpu, Is.Not.Null);
        Assert.That(m.Cpu, Is.InstanceOf<CpuMos6502>());
    }

    [TestCase("pal",  5)] [TestCase("pal",  8)] [TestCase("pal",  13)]
    [TestCase("pal",  21)] [TestCase("pal", 29)]
    [TestCase("ntsc", 5)] [TestCase("ntsc", 8)] [TestCase("ntsc", 13)]
    [TestCase("ntsc", 21)] [TestCase("ntsc", 29)]
    public void Construction_ResolvesRamTier(string configId, int ramKb)
    {
        Vic20Machine m = new Vic20Machine(configId, ramKb);
        Assert.That(m.Config.RamKb, Is.EqualTo(ramKb));
    }

    [TestCase("pal",   1_108_405f)]
    [TestCase("ntsc",  1_022_727f)]
    public void Construction_PicksCpuClockByVariant(string configId, float expected)
    {
        Vic20Machine m = new Vic20Machine(configId);
        Assert.That(m.Cpu.ClockSpeed, Is.EqualTo(expected).Within(0.5f));
    }

    [Test]
    public void Reset_LoadsInitialPcFromKernalResetVector()
    {
        Vic20Machine m = new Vic20Machine();
        m.Reset();
        // KERNAL cold-start at $FD22 on stock VIC-20.
        Assert.That(m.Cpu.State.PC, Is.EqualTo(0xFD22u));
    }
}
```

### `READY.` regression gate

```csharp
[TestFixture]
public class Vic20BasicReadyTests
{
    [Test]
    [Timeout(30_000)]
    public void Vic20_Pal_Boot_ReachesReadyPrompt()
    {
        Vic20Machine m = new Vic20Machine("pal", ramKb: 5);
        m.Reset();

        // Sniff the BASIC "READY." string out of either:
        //   (a) the CHROUT KERNAL hook ($FFD2) — by attaching a hook that
        //       accumulates bytes into a buffer, then checking for "READY.",
        //   (b) the screen-RAM at $1E00..$1FFF — read after N cycles and
        //       PETSCII-decode the first row.
        // (a) matches the legacy console-mode hook approach exactly.
        StringBuilder chrOutBuffer = new();
        m.AttachChrOutSpy(b => chrOutBuffer.Append((char)b));

        for (int i = 0; i < 50_000_000; i++)
        {
            m.Cpu.ExecuteOne();
            if (chrOutBuffer.ToString().Contains("READY.")) return;
        }
        Assert.Fail("BASIC READY. not seen within 50M instructions");
    }
}
```

### VIC chip unit tests

In `RetroCore.Chips.MOS.Tests`. One fixture covering:

- Read / write round-trip on every register
- RASTER register (offset 4) increments as `Tick(cycles)` is called
- VSYNC event fires at the configured frequency (50 / 60 Hz)
- VIC chip respects PAL vs NTSC mode in line count (312 PAL vs 261 NTSC)

### VIA wiring tests (re-use existing)

The MOS6522 VIA already has its own test suite in
`src/Chips/RetroCore.Chips.MOS/tests/` (verify location).
Don't duplicate.

### What you MUST NOT add as tests

- Tests that pin every BASIC token's behaviour — out of scope.
- Tests that depend on a real cartridge image dumping a specific
  screen — out of scope.
- Tests that depend on the Avalonia / SDL2 host or any UI.
- Tests that load .D64 disk images — IEC bus is out of scope.

## Per-machine perf gate

Per the canonical CPU-completion checklist
(`feedback_finish_cpu_before_next`), every machine package ships a
1 M-instruction perf gate. Mirror Dragon's
`Dragon32PerfTests` shape — running the VIC-20 BASIC inner idle
loop (KERNAL `$EAB1`-ish wait loop) rather than a synthetic NOP
window. Hard floor: `> 1,000,000 instr/sec`.

Records to
`src/Machines/Commodore/RetroCore.Machines.Vic20/perf/perf-history.jsonl`
per `nuget_perf_tracking_requirement.md`. Machine-local median from
committed JSONL history — no absolute-number `perf-baseline.json`
file (`feedback_perf_gate_machine_adaptive`).

## What you can defer

These are explicitly NOT in scope for the first port — leave them
for follow-up commits:

- **Fully-rendered VIC framebuffer**. A minimal-stub MOS6561 that
  handles registers + RASTER + VSYNC is enough for `READY.`; visible
  pixels can land in a follow-up.
- **Audio (the three VIC voices + noise)**. Stub the audio
  registers; no `ISoundMixer` integration in the first port.
- **IEC serial bus + 1541 disk drive**. Out of scope; the VIC-20
  emulator runs from cartridge / .prg loads.
- **Cassette (.tap / .t64) playback**. Out of scope; the legacy
  emulator doesn't fully support it either.
- **Lightpen / paddles**. Stub the input registers; host
  integration is a follow-up.
- **Multi-bank cartridges** (rare, but exist). The `Vic20RomCartridge`
  installs a single overlay; multi-bank carts can extend the
  factory in a follow-up.
- **RAM-expansion auto-detection from a `--ram=N` CLI flag**. The
  config struct already supports ramKb; CLI hook-up is host
  concern, not machine port.

## What you MUST NOT defer

- **MOS6561 chip port** (even if minimal). Without it the VIC
  registers throw and the KERNAL crashes during BASIC init. This is
  THE prerequisite that gates the entire port.
- **VIA #1 and VIA #2 wiring** with IRQ output → CPU IRQ. Without
  it the jiffy timer never fires and the KERNAL spins forever
  waiting for IRQs.
- **KERNAL cold-start PC = $FD22 after Reset**. Without it the
  test machine PCs into garbage and immediately faults.
- **The `IsPal` discriminator on the config struct.** Without it
  every NTSC user gets PAL clock and timing.

## Honest unknowns to flag before committing

Survey first, then ask the user if any of these block progress:

1. **MAME 6560 timing constants**. The MAME `mos6560.cpp` file is
   the canonical reference; I have NOT verified its exact path or
   that the constants are PAL-NTSC selectable in one struct. Verify
   in `E:\Dev\Emulators\mame\src\devices\video\mos6560.cpp` (or
   `mos6560.h`) and lift the dot-clock + total-cycles-per-frame
   values verbatim into MOS6561's PAL/NTSC tables. **STOP AND ASK
   if MAME's structure differs significantly from this brief.**

2. **Whether the VIC chip generates IRQs at all**. Some sources say
   VIC-20 IRQs all come from VIA #1's T1 jiffy timer (60 Hz); the
   VIC's raster IRQ is a C64-era VIC-II feature, not 6560/6561. I
   am NOT sure. Verify in the VIC-20 Programmer's Reference and
   MAME source; if the VIC doesn't IRQ, omit the `vic.OnRasterIrq`
   wiring entirely.

3. **Exact KERNAL cold-start PC**. I cited `$FD22` from memory of
   the C64 KERNAL — VIC-20 KERNAL is different. **Verify in the
   actual KERNAL ROM bytes** (`Vic20KernalRom.cs:Bytes[0x1FFC]` /
   `Bytes[0x1FFD]` are the reset vector, which gets installed at
   $FFFC/$FFFD). The smoke test should read whatever value is
   there, not assume $FD22.

4. **The C64 brief's KERNAL hook approach for `AttachChrOutSpy`**.
   I assumed `MachineBase` has a hook installation primitive
   (legacy `cpu.AddMemoryHook` in
   `Vic20Machine.cs:218` exists; whether the NuGet
   `CpuMos6502` exposes it is unverified). If not, the smoke test
   must read screen RAM at $1E00-$1FFF instead — slower / more
   brittle but always works.

5. **Whether the legacy `Vic20Memory.cs` default of 8 KB RAM at
   construction (line 50) is intentional**. The comment claims
   "4k is default", the code passes `8 * 1024`. I would default to
   **5 KB unexpanded** in the port (the real hardware default),
   not 8 KB.

6. **Cartridge .crt header format for VIC-20**. VICE supports a
   VIC20-CRT format but it's much less standardised than C64 CRT.
   Survey the legacy code and VICE source before assuming a header
   layout.

7. **Whether `MOS6522VIA`'s public surface in the new NuGet
   matches the legacy 6522 surface** (Port A / Port B / IRQ event
   shape). I read the file headers and saw `MOS6522VIA.cs` exists
   but did NOT verify its `OnInterrupt` / `OnPortWrite` /
   `OnPortRead` delegate types match what this brief assumes.
   **STOP AND ASK if the chip's API differs** — adjust the wiring
   shown above rather than the chip.

8. **Whether `[CartridgeSupport]` attribute exists in
   `Emulation.Abstractions`**. The Dragon machine uses it
   (`Dragon32Machine.cs:75`); confirm before adding to VIC-20.

## Stop and ask

Do not guess. Stop and ask when:

- The existing MOS6502 or MC6522 VIA tests fail after any of your
  commits — the new code is wrong
  (`feedback_never_change_unit_tests`).
- The MOS6561 chip implementation grows past ~500 lines while
  trying to render a framebuffer — that means scope is creeping
  beyond the "minimal-stub for `READY.` gate" plan. Cap the chip
  port at registers + raster timing + VSYNC; defer rendering.
- The `READY.` boot test fails persistently and you can't identify
  the divergence from KERNAL behaviour in 30 minutes of
  investigation. Compare against VICE's `xvic` trace if available.
- You find yourself wanting to subclass `ISystemBus` to handle
  RAM expansion — the answer is `MachineBuilder.Memory().Ram(...)`
  calls in the ctor with conditional dispatch on `Config.RamKb`.
- You find yourself wanting a `MachineMemory` class. The legacy
  `Vic20Memory : MachineMemory` shape is exactly what
  `feedback_never_subclass_isystembus` forbids. Stop and re-read
  Dragon's `BuildComponents` shape.

## Commit cadence

One commit per logical unit:

1. **MOS6561 chip port** into `Chips.MOS/src/Video/VicI/` (registers
   + raster + VSYNC; no framebuffer) + chip unit tests.
2. Package scaffolding (csproj, README, sln) — empty package builds.
3. ROM byte arrays lifted into `Roms/Vic20*Rom.cs` (verbatim from
   legacy `ROMChips/*.cs`).
4. `Vic20MachineConfig` struct + `Vic20VicChip` enum lifted from
   the variant table in this brief.
5. `Vic20Machine` sealed `[Machine]` class with construction smoke
   tests covering all PAL/NTSC × all 5 RAM tiers (10 combinations).
6. Cartridge support via `IExpansionCard` + `Vic20CartridgeFactory`
   + `Vic20RomCartridge` + tests with a trivial test cart (an
   $A000 ROM blob that writes a known byte to $1E00 and JMPs back).
7. Keyboard matrix wiring (`Vic20KeyboardMatrix`) + smoke test
   exercising VIA #2 row scan / column read.
8. `READY.` boot-to-prompt regression gate test (via `AttachChrOutSpy`
   or screen-RAM PETSCII decode — pick one based on unknown #4).
9. Per-machine perf gate.
10. README + CHANGELOG.

Status update after each commit — one-paragraph summary in chat:
what landed, test count + green/red, what's next. Don't push to
remote without explicit user authorization.

## Final deliverable

When you've completed the scope above:

1. Table of commits with SHAs and one-line subjects.
2. Test count across the new fixtures (MOS6561 chip + machine
   construction + boot-to-`READY.` + cart smoke + perf gate).
3. Boot-to-`READY.` result for PAL default (PASS expected).
4. Boot-to-`READY.` result for NTSC default (PASS expected).
5. Construction-only result for the 4 non-5KB RAM tiers
   (PASS expected — they should construct even if the KERNAL takes
   slightly different paths during memory probe).
6. Perf gate measurement on the VIC-20 BASIC idle loop.
7. Honest list of unknowns / blockers encountered (especially
   anything from the §"Honest unknowns" list that did not resolve).
8. Recommended next package / next port (likely C64 since the
   chip overlap is significant — CIA shares lineage with VIA,
   and BASIC ROM structure is similar).

## Cross-references

- **Companion brief** (similar shape, much bigger machine):
  `DOCS/Architecture/c64-machine-port-briefing.md`.
- **Canonical machine pattern with cartridge + matrix keyboard**:
  `src/Machines/DragonData/RetroCore.Machines.Dragon/src/Dragon32Machine.cs`
  (485 lines — read end-to-end before starting; this is the
  closest shape match in the new ecosystem).
- **MOS6522 VIA on master** (do NOT re-port):
  `src/Chips/RetroCore.Chips.MOS/src/VIA/MOS6522/MOS6522VIA.cs`.
- **MOS6502 CPU on master**:
  `src/CPU/RetroCore.CPU.MOS6502/`.
- **Legacy VIC-I stub to replace**:
  `Emulated.HW/MOS/Video/Vic-I/MOS6561.cs` (52 lines, all `NotImplementedException`).
- **Legacy machine wiring reference**:
  `Emulated.Machines/Commodore/VIC20/Vic20Machine.cs` (265 lines —
  read for the comment block on KERNAL hooks; DO NOT lift its
  `SystemBusAdapter` shape).
- **Legacy memory routing reference**:
  `Emulated.Machines/Commodore/VIC20/Vic20Memory.cs` (199 lines —
  read for the address-map constants; DO NOT lift its
  `: MachineMemory` shape).
- **Legacy ROM byte arrays to lift verbatim**:
  `Emulated.Machines/Commodore/VIC20/ROMChips/BasicChip.cs`,
  `KernalChip.cs`, `ChargenChip.cs`.
- **Cartridge IExpansionCard pattern**:
  `src/Core/RetroCore.Machines.Base/src/Expansion/` +
  `nuget_expansion_card_pattern.md` memory.
- **MAME reference** (port source for MOS6561):
  `E:\Dev\Emulators\mame\src\devices\video\mos6560.cpp` (per
  `reference_mame_location.md`).
- **VICE reference** (alternate VIC-20 emulator):
  `https://vice-emu.sourceforge.io/` — the `xvic` binary is the
  cross-check oracle for `READY.` timing.
- **Memory entries to consult**:
  `feedback_never_subclass_isystembus.md`,
  `feedback_use_machinebuilder_for_all_machines.md`,
  `feedback_never_change_unit_tests.md`,
  `feedback_preserve_comments_on_migration.md`,
  `feedback_vram_fastpath_shadow.md`,
  `feedback_analyse_reuse_before_coding.md`,
  `nuget_expansion_card_pattern.md`,
  `nuget_perf_tracking_requirement.md`,
  `nuget_cpu_base_architecture.md`,
  `reference_mame_location.md`,
  `dragon_nuget_port_complete.md`.
</content>
</invoke>