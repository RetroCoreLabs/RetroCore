# BBC Micro Machine Port — LLM Briefing

Self-contained brief for porting the **Acorn BBC Micro** family (Model A,
Model B, optional Master 128) into the RetroCoreLabs NuGet ecosystem.
Read this end-to-end before writing any code. The companion skills and
architecture docs cited inline are authoritative — when this brief
disagrees with a skill, the skill wins.

> **Status when this brief was written (2026-05-17):**
> - `RetroCore.CPU.MOS6502` on master — used by the
>   ported `Machines.C64`, `Machines.Vic20`, `Machines.AppleI`,
>   `Machines.AppleII`, `Machines.Dragon`. The CPU is a hard
>   prerequisite and is **ready**.
> - `MOS6522` VIA on master at
>   `src/Chips/RetroCore.Chips.MOS/src/VIA/MOS6522/`
>   (`MOS6522VIA.cs`, `Timer.cs`, `ShiftRegister.cs`, `Registers.cs`,
>   `HelperEnum.cs`). Used by `Machines.C64` (CIA = closely-related)
>   and AppleII. **Ready** for system + user VIA on BBC.
> - **6845 CRTC is NOT in `Chips.Motorola` on master** — the package
>   only ships `Video/MC6847` (used by Dragon / CoCo). The legacy
>   implementation lives at `Emulated.HW/Motorola/Video/MC6845CRT/`
>   (`MC6845.cs`, 747 lines, plus a C reference `mc6845.c`/`mc6845.h`
>   and `IBM_Fonts.cs`). Porting the 6845 into `Chips.Motorola/Video/`
>   is a hard prerequisite for THIS briefing.
> - **SAA5050 teletext, SN76489 sound, Intel 8271 floppy, WD1770 floppy
>   are NOT in the legacy emulator** — there are no source files for
>   any of them anywhere in `Emulated.HW/`. Bringing those chips up is
>   either (a) green-field development from datasheets / MAME / BeebEm
>   reference, or (b) deferral with stubs.
> - **Legacy `Emulated.Machines/AcornBBC/` is a partial skeleton** — it
>   constructs a 6502 + a 64 KB memory map + a `Sheila` I/O stub (93
>   lines, only the ROM-select register at $FE30 is implemented) + a
>   console hook (`ConsoleIO.cs`, 324 lines, traps `OSRDCH` / `OSBYTE`
>   / `OSWRCH` at `$FFF1` / `$FFF4` / `$FFEE` / `$E0A4`). It does NOT
>   run the BBC OS through CRTC video — it presents BASIC via OS ROM
>   traps to a VT100 console. **This is not a regression baseline;
>   it's a starting point.**
> - Embedded ROM byte arrays present in legacy:
>   `ROMS/BBC_OS_1_2.cs`, `ROMS/BBC_BASIC.cs`, `ROMS/BBC_DFS_0_9.cs`,
>   `ROMS/BBC_DFS_1_2.cs`. These cover Model B; Master 128 OS / MOS
>   3.20 is NOT present.
>
> **Net effect:** this port has **the most chip uncertainty of any
> Wave-1 machine.** Several chip ports must land BEFORE the machine
> port can be useful. The brief calls them out explicitly under
> "Stop and ask" and "Commit cadence — chip packages first, then
> machine".

## Hard rules — non-negotiable

1. **Use canonical `SystemBus` + `MachineBuilder` everywhere.** No
   `BBCMemory : ISystemBus`, no `SystemBusAdapter`. The legacy
   `BBCMemory : MachineMemory` + `BBCIODeviceMapping : IOMemoryBase`
   shape is **legacy** and must be redesigned around `MachineBuilder`
   + `IMemoryDevice` chips. See `retrocore-machine-integration`
   §"GOLDEN RULE".
2. **Preserve every comment verbatim** when lifting code from
   `Emulated.Machines/AcornBBC/` or `Emulated.HW/Motorola/Video/MC6845CRT/`
   or `Emulated.HW/Acorn/BBC/Sheila.cs`. Hardware citations
   (`tobylobster.github.io/mos`, `8bs.com/mag/32/bbcmemmap*.txt`,
   `jsbeeb/6502.js`, the `mc6845.h` original DocBlocks) all stay.
3. **Never modify existing CPU/chip tests** to make this code compile.
   If a test would fail, the new code is wrong. See
   `feedback_never_change_unit_tests`.
4. **No LINQ, no `foreach`, no closures on hot paths, no
   `Microsoft.Extensions.Logging`.** Use
   `RetroCore.Common.Logger`.
5. **No Claude / AI attribution in git commits.** Project rule.
6. **The "BBC Computer 32K" banner + `>` prompt is the regression
   gate.** A successful boot of OS 1.20 + BASIC II in `MODE 7` (or
   any MODE that the chosen video path renders to a framebuffer)
   producing the canonical sign-on string is the deliverable. NOT
   running BBC BASIC through OS hooks against a VT100 — that's the
   legacy hack and is OFF-PATTERN for the NuGet port.
7. **No `async` / `await` / `Task` anywhere.** Sync only. Project
   rule (`feedback_no_async`).
8. **Use PowerShell on Windows for builds** — never bare bash with
   `cd /d`.

## Skills required reading (read in this order)

- **`retrocore-machine-integration`** — the canonical machine pattern,
  `[Machine]` attribute, `MachineBuilder`, debugger wiring,
  display / sound discovery, storage. **Read Layer 7 (Path C
  composition) carefully** — sideways ROM and the BBC's interleaved
  RAM/ROM/IO between `$8000-$FFFF` is a textbook Path C case.
- **`retrocore-csharp`** — coding standards, member ordering, naming,
  performance prohibitions.
- **`retrocore-cpu-test`** — patterns for chip + machine unit tests.
- **`retrocore-debugger-spaces`** — DAP wire protocol. BBC has ONE
  flat 16-bit address space; no PIL, no ASI, no FC. The default
  `IWatchpointManager` is enough.

## What you're porting — the variant table

Authoritative source for what the **legacy** emulator covers: only
Model B (and even that is partial — the legacy uses OS-hook traps,
not CRTC video). Authoritative source for what the **port** should
cover: this brief.

| configId | Year | CPU | RAM | OS ROM | Notes |
|---|---|---|---|---|---|
| `"a"`     | 1981 | MOS6502 @ 2 MHz | 16 KB | OS 1.20 | Model A — entry-level, no user-port VIA, no Tube. **OUT of v1 scope** unless trivial to derive. |
| `"b"`     | 1981 | MOS6502 @ 2 MHz | 32 KB | OS 1.20 | Model B — **DEFAULT, REGRESSION GATE.** Two VIAs (system + user), 16 sideways ROM sockets (4 physical sockets, partial decoding gives 16 logical slots), 6845 CRTC, SAA5050 teletext, SN76489 sound, optional 8271/1770 floppy. |
| `"b+"`    | 1985 | MOS6502 @ 2 MHz | 64 KB | OS 1.20 (B+ variant) | Model B+ — 64 KB RAM via shadow memory, paged ROM extensions. **OUT of v1 scope.** |
| `"master"`| 1986 | 65C02 @ 2 MHz | 128 KB | MOS 3.20 | Master 128 — different memory map (16 banks via ROMSEL + ACCCON), 65C02 CPU (not 6502!), CMOS RAM, integral ADFS, real-time clock. **OUT of v1 scope** — needs 65C02 CPU variant + different OS ROM + ADFS support; treat as Wave 2. |

**v1 scope = `Model B` only.** Brief future iterations to add A / B+ /
Master once the Model B path runs and the chip dependencies are
solid. Model A is a cheap follow-up because it's a Model B with
half the RAM and no user-port VIA. B+ and Master are not cheap
follow-ups (B+ needs shadow-RAM toggling; Master needs 65C02 + new
OS ROM + ACCCON paging register + ADFS).

> **Why split Master from Model B at all?** Because Master uses the
> 65C02 (added BRA / STZ / PHX / etc. — superset of 6502). The MOS6502
> package may or may not expose a `CpuLevel.WDC65C02` enum value
> today; verify before quoting Master as in-scope. The variant table
> in this brief assumes Master is out for v1 — confirm before
> contradicting it.

## Package layout — one machine package, several new chip packages

**Sequential ordering of work.** The brief recommends one commit per
chip-package addition, all upstream of the `Machines.BBCMicro` package
work itself.

### New chip packages — decisions required

The brief takes a position; the user can override.

| Chip | Vendor | Proposed home | Status today | Rationale |
|---|---|---|---|---|
| **MC6845 CRTC** | Motorola | `Chips.Motorola/src/Video/MC6845/` (alongside `MC6847`) | **Missing in NuGet, present in legacy** (`Emulated.HW/Motorola/Video/MC6845CRT/MC6845.cs`, 747 lines) | Vendor is unambiguously Motorola. Package exists. **Port verbatim, comments intact.** |
| **MOS6522 VIA (×2)** | MOS | `Chips.MOS/src/VIA/MOS6522/` | **Present, ready** | One chip class, two instances — system VIA + user VIA. |
| **SAA5050 teletext** | Mullard / Philips | **NEW package `Chips.Philips/`** | Missing in both NuGet and legacy | Philips badged the Mullard SAA-series; alternative `Chips.Mullard` is equally defensible. **Stop-and-ask before creating.** |
| **SN76489 PSG** | Texas Instruments | **NEW package `Chips.TexasInstruments/`** | Missing in both NuGet and legacy | TI is the unambiguous vendor (used in SMS, ColecoVision, BBC). Package would only have one chip initially. **Stop-and-ask before creating** — alternative is a `Chips.PSG/` cross-vendor package. |
| **Intel 8271 FDC** | Intel | `Chips.Intel/` (exists) OR **NEW `Chips.Acorn/`** | Missing in both NuGet and legacy | The 8271 was an Intel part Acorn picked up cheap; vendor-wise it belongs in `Chips.Intel`. **Recommend `Chips.Intel/`** since the package already exists and the 8271 has no Acorn-specific behaviour. **Stop-and-ask if uncertain.** |
| **WD1770 FDC** | Western Digital | `Chips.WesternDigital/src/Floppy/` (package exists, has `FD179X` already) | Missing in NuGet, has cousin `WD17XXFDC` in legacy at `Emulated.HW/WesternDigital/Floppy/FD179X/` | WD1770 is closely related to WD179X; consider extending the existing `FD179X` family rather than a new folder. **v1 can defer WD1770** if 8271 covers DFS 0.9. |

**Brief's recommendation:** for v1, port **MC6845** (mandatory),
**SAA5050** in a new `Chips.Philips/` package (mandatory for MODE 7
banner), and **SN76489** in a new `Chips.TexasInstruments/` package
(stub OK — sound is not on the boot path). Defer **8271 / WD1770** —
the boot-to-banner gate runs from OS ROM + BASIC ROM only; no floppy
needed.

### Machine package layout

```
src/Machines/Acorn/RetroCore.Machines.BBCMicro/
  RetroCore.Machines.BBCMicro.sln
  Directory.Build.props
  global.json
  nuget.config
  src/
    RetroCore.Machines.BBCMicro.csproj
    docs/README.md
    BBCMicroMachineConfig.cs     ← struct + BBCMicroMachineVariant enum
                                   (Model A / B for v1; B+ / Master placeholders)
    BBCMicroMachine.cs           ← sealed, [Machine(Id="bbcmicro", DisplayName="BBC Micro")]
                                   MOS6502 + 6845 + 6522×2 + SAA5050 + SN76489 (stub)
    Sheila.cs                    ← IMemoryDevice chip wrapper for the $FE00-$FEFF
                                   memory-mapped IO range; dispatches to constituent
                                   chips by sub-page. Lifted from
                                   Emulated.HW/Acorn/BBC/Sheila.cs (and expanded —
                                   the legacy stubs everything except $FE30).
    SidewaysRomBank.cs           ← IMemoryDevice for the $8000-$BFFF paged ROM
                                   window; backed by 16 × 16 KB byte arrays plus
                                   a single `_activeBank` int driven by writes to
                                   $FE30 (ROMSEL). See "Sideways ROM mechanism".
    Roms/
      BBC_OS_1_2.cs              ← byte[]; lifted from Emulated.Machines/AcornBBC/ROMS/
      BBC_BASIC.cs               ← byte[]; lifted
      BBC_DFS_0_9.cs             ← byte[]; lifted
      BBC_DFS_1_2.cs             ← byte[]; lifted
  tests/
    RetroCore.Machines.BBCMicro.Tests.csproj
    BBCMicroMachineVariantTests.cs    ← variant smoke (Model B today)
    BBCMicroSidewaysRomTests.cs       ← bank switching via $FE30
    BBCMicroSheilaTests.cs            ← Sheila dispatch
    BBCMicroBootTests.cs              ← regression gate: banner + `>`
```

## Class hierarchy

```
MachineBase                                    (Machines.Base, existing)
 └── BBCMicroMachine            sealed,
                                [Machine(Id="bbcmicro", DisplayName="BBC Micro")]
       — Single class covers Model A + Model B in v1 (config-driven).
       — Owns: MOS6502 cpu, SystemBus bus, MC6845Crtc crtc,
         MOS6522Via systemVia, MOS6522Via userVia (Model B only),
         SAA5050Teletext teletext, SN76489Psg sound (stub allowed),
         Sheila sheila, SidewaysRomBank sidewaysRom.
       — Takes configId ∈ {"a","b"} (v1); maps via
         BBCMicroMachineConfig.ParseConfigId.
       — Default ctor = "b" (the regression-gate model).
```

No `BBCMicroMachineBase` is needed for v1. If Master / B+ land later,
extract a base then. The brief explicitly **does not** create a base
class speculatively (KISS).

## Bus composition — MachineBuilder

The BBC memory map (Model B):

```
$0000 - $00FF   Zero page
$0100 - $01FF   Stack
$0200 - $07FF   System workspace + language workspace + cassette/serial workspaces
$0800 - $0DFF   User workspace
$0E00 - $7FFF   BASIC user program (default PAGE = $0E00, $1900 with DFS)
$8000 - $BFFF   PAGED ROM window (sideways ROM, selected by $FE30 ROMSEL)
$C000 - $FBFF   OS ROM (OS 1.20, 16 KB)
$FC00 - $FCFF   FRED — 1 MHz bus external peripherals
$FD00 - $FDFF   JIM — 1 MHz bus paged RAM
$FE00 - $FEFF   SHEILA — internal memory-mapped IO (CRTC, SystemVIA, UserVIA, ACIA, etc.)
$FF00 - $FFFF   OS ROM (last 256 bytes — vectors)
```

SHEILA layout (the canonical chunks — see
`https://tobylobster.github.io/mos/mos/S-s3.html` and
`Emulated.HW/Acorn/BBC/Sheila.cs`):

| Range | Chip | Notes |
|---|---|---|
| `$FE00 - $FE07` | MC6845 CRTC | A0 selects register-select-vs-data |
| `$FE08 - $FE0F` | 6850 ACIA | Cassette / RS-423 serial. Defer / stub for v1. |
| `$FE10 - $FE17` | Serial ULA | Defer / stub for v1. |
| `$FE18 - $FE1F` | Video ULA (Model B uses custom Acorn ULA) | Controls palette + pixel rate. **Needed for any non-MODE-7 rendering.** v1 can fake this if MODE 7 is the only target. |
| `$FE20 - $FE2F` | (mirror Video ULA) | |
| `$FE30 - $FE3F` | ROMSEL | Writes drive `SidewaysRomBank._activeBank` (low 4 bits) |
| `$FE40 - $FE5F` | System VIA (MOS6522 #1) | Keyboard, sound, addressable latch, screen-start address |
| `$FE60 - $FE7F` | User VIA (MOS6522 #2) | Printer port + user I/O (Model B+ has more) |
| `$FE80 - $FE9F` | 8271 / 1770 FDC | Defer for v1 |
| `$FEA0 - $FEBF` | 68B54 ADLC (Econet) | Defer permanently. |
| `$FEC0 - $FEDF` | uPD7002 ADC | Defer / stub for v1. |
| `$FEE0 - $FEFF` | Tube (second processor) | Defer permanently for v1. |

Composition shape:

```csharp
// Inside BBCMicroMachine.ctor:
SystemBus bus = new MachineBuilder()
    .WithCpuType(CpuArchitecture.MOS6502)
    .Memory()
        // 0x0000-0x7FFF: 32 KB RAM, fast-path
        .Ram(0x0000, 0x7FFF, "Main RAM")

        // 0x8000-0xBFFF: sideways ROM bank (single 16 KB window into one
        // of 16 banked ROMs). MUST be `useFastPath: false` because we
        // need writes to hit the chip — although ROM, writes are
        // discarded by the chip itself, NOT by fast-path silently
        // swallowing them. See feedback_vram_fastpath_shadow.
        .Chip(_sidewaysRom, "SidewaysROM")

        // 0xC000-0xFBFF: OS ROM (16 KB minus the SHEILA hole at the end)
        // Two ROM regions because $FC00-$FEFF is SHEILA/FRED/JIM, not ROM:
        .ROM(0xC000, 0xFBFF, "OS_ROM_Low").LoadArray(osRomBytes, offset: 0x0000)

        // 0xFC00-0xFCFF: FRED (1 MHz bus external) — empty stub on v1
        // 0xFD00-0xFDFF: JIM (1 MHz paged RAM) — empty stub on v1
        // 0xFE00-0xFEFF: SHEILA — install the Sheila dispatcher chip
        .Chip(_sheila, "SHEILA")

        // 0xFF00-0xFFFF: OS ROM tail (vectors)
        .ROM(0xFF00, 0xFFFF, "OS_ROM_High").LoadArray(osRomBytes, offset: 0x3F00)
    .Build();

// CPU
_cpu = new Cpu6502(bus);

// Reset vector at $FFFC/$FFFD is in OS_ROM_High; CPU.Reset() reads from there.
```

Notes:

1. **RAM size by variant** — Model A = 16 KB (`0x0000..0x3FFF`),
   Model B = 32 KB (`0x0000..0x7FFF`). Defaults flow through
   `BBCMicroMachineConfig.RamSizeBytes`.
2. **OS ROM is split into two SystemBus regions** because the
   SHEILA / FRED / JIM I/O window punches a 768-byte hole at
   `$FC00-$FEFF`. The ROM image is contiguous in storage; the bus
   exposes the two unmapped slices. The byte array is sliced via the
   `offset` argument of `LoadArray` (verify the `MemoryBuilder`
   verb's exact signature — if it doesn't take an `offset`, lift
   into two separate byte arrays or use a thin `IMemoryDevice`
   wrapper).
3. **SidewaysROM** is a chip because the active bank changes at
   runtime; it cannot be a static `.ROM(...)` region.
4. **SHEILA** is one big `IMemoryDevice` that dispatches by
   `(address & 0xFF) >> 4` to its constituent sub-chips. Doing this
   in one place keeps the chip wiring tight (8 sub-chips behind one
   bus slot, vs 8 separate bus slots with overlapping ranges).

## CPU wiring — MOS6502

```csharp
// Verify the exact ctor on the MOS6502 NuGet package's Cpu6502
// class — Dragon and AppleII both call `new Cpu6502(bus)` with a
// single ISystemBus argument. If a CpuLevel.WDC65C02 enum is exposed,
// the Master 128 future-port uses it.
_cpu = new Cpu6502(bus);

// IRQ from the System VIA is the only IRQ source the OS ROM
// services on Model B. Wire it after both chips exist:
_systemVia.OnIrq += level => _cpu.SetIrqFlag(IrqType.IRQ, level);

// NMI from the User VIA (less common — usually the FDC raises NMI):
_userVia.OnIrq += level => _cpu.SetIrqFlag(IrqType.NMI, level);
```

> **VERIFY before coding** — the `Cpu6502` IRQ surface on the NuGet
> package may not be `SetIrqFlag(...)` exactly (the legacy used that
> name). Check `src/CPU/RetroCore.CPU.MOS6502/src/` for
> the canonical method. If the chip-level `MOS6522VIA` doesn't have
> an `OnIrq` event, port that surface too (it's on the chip-wiring
> Stop-and-Ask list below).

## Per-chip wiring

### MC6845 CRTC — video timing

- Memory-mapped at `$FE00-$FE07`. A0 selects register-pointer ($FE00,
  even) vs data ($FE01, odd). On the BBC, the upper address bits within
  this 8-byte stride mirror.
- The CRTC drives timing (display start address, cursor position, raster
  position). Pixel generation is done by the **Video ULA** (custom
  Acorn part at `$FE20`) and SAA5050 (MODE 7 teletext at
  `$FE00`–CRTC-driven addresses). MODE 0–6 = bitmapped via Video ULA;
  MODE 7 = character cells via SAA5050.
- Port from `Emulated.HW/Motorola/Video/MC6845CRT/MC6845.cs` into
  `src/Chips/RetroCore.Chips.Motorola/src/Video/MC6845/`.
  The 747-line legacy class plus `mc6845.h` / `mc6845.c` reference
  files plus `IBM_Fonts.cs` all come along. Preserve every comment.
- The legacy MC6845 was used in TDV2200 / IBM displays — verify it
  doesn't already pull in unwanted host-specific behaviour during the
  port. Strip any TDV2200-specific bits to TDV2200's machine package
  if they leaked.

### MOS6522 VIA × 2 — system + user

- **System VIA** at `$FE40-$FE5F` (CB1=keyboard interrupt, PA=keyboard
  row data + sound chip data bus, PB=addressable latch driving keyboard
  column select / sound chip enable / screen-start MSB / caps-lock LED).
- **User VIA** at `$FE60-$FE7F` (Centronics printer port on PA,
  user I/O on PB + handshake).
- Both are instances of the already-ported `MOS6522VIA` class at
  `src/Chips/RetroCore.Chips.MOS/src/VIA/MOS6522/MOS6522VIA.cs`.
  Construct two instances, install at the two sub-ranges via the
  Sheila dispatcher.
- The **addressable latch** behind System VIA PB is BBC-specific —
  PB bits 0–2 are a 3-bit address into an 8-output latch (controls
  sound chip /WE, speech chip, keyboard auto-scan disable, caps-lock
  LED, shift-lock LED, screen-start MSB bit 0, screen-start MSB bit 1,
  CRTC vertical sync to cassette). Implement as a `byte _latch`
  member on the machine plus a callback wired to System VIA's
  `OnPortBWrite` event. **VERIFY the event exists** on `MOS6522VIA`
  — if not, port that surface or add it.

### SAA5050 teletext — MODE 7 rendering

- **NEW chip, new package recommended (`Chips.Philips/`).**
- The SAA5050 is a character ROM + attribute decoder driven by the
  CRTC. In MODE 7, the framebuffer is `0x7C00-0x7FFF` (1000 bytes,
  40×25 character cells); each byte is either a character code or a
  control code (colour, double-height, separated-graphics, etc.).
- The chip is fed video addresses by the CRTC and reads RAM through
  the bus on the CPU's behalf (DMA-style, but actually time-shared).
  For the emulator, the chip exposes a `Tick()` that walks the
  display address range each frame and produces a framebuffer.
- v1 implementation can be a **single function** that, called once
  per frame, walks `RAM[0x7C00..0x7FFF]`, maps every byte to a
  bitmap glyph from the SAA5050 character ROM (lift from MAME), and
  blits into a 480×500 framebuffer. No need to model the chip's
  internal pipeline at cycle accuracy for the banner gate.
- Reference: MAME `src/devices/video/saa5050.cpp`; BeebEm
  `src/teletext.c`.

### SN76489 PSG — 3-channel sound + 1 noise channel

- **NEW chip, new package recommended (`Chips.TexasInstruments/`).**
- 4-bit data bus, written by System VIA PA when latched by the
  addressable latch's sound-enable line.
- v1 implementation can be a **no-op stub** that accepts writes and
  drops them. Sound is not on the boot path; banner gate doesn't
  require audio. Mark the class `[Obsolete("v1 stub — replace with
  audio engine integration")]` is too aggressive; instead leave a
  `TODO` comment and a unit test that asserts writes are accepted
  without throwing.
- Reference: MAME `src/devices/sound/sn76496.cpp`.

### Intel 8271 FDC — Acorn DFS

- v1 **DEFER**. Boot-to-banner gate runs from OS ROM + BASIC ROM
  only. The user can `*EXEC` from cassette (also stub) but cannot
  load disk content.
- When porting later: home in `Chips.Intel/` (the package exists),
  not in a new `Chips.Acorn/` — the 8271 is an Intel part Acorn
  bought cheap.
- Reference: MAME `src/devices/machine/i8271.cpp`.

### WD1770 FDC — ADFS

- v1 **DEFER**. Same reason as 8271.
- When porting later: extend `Chips.WesternDigital/src/Floppy/`
  (which already houses FD179X). The WD1770 is a close cousin.

## Sideways ROM mechanism — Path C composition candidate

The BBC has **16 paged 16 KB ROM slots** at `$8000-$BFFF`. The
**active bank** is selected by writing the low 4 bits of `$FE30`
(ROMSEL). Reads from `$8000-$BFFF` then come from `_banks[activeBank]`.

```csharp
public sealed class SidewaysRomBank : IMemoryDevice
{
    private readonly byte[][] _banks;   // 16 × 16 KB (some may be null = empty socket)
    private int _activeBank;

    public SidewaysRomBank()
    {
        _banks = new byte[16][];
        _activeBank = 0;
    }

    public void LoadBank(int slot, byte[] image)
    {
        if (slot < 0 || slot > 15) throw new ArgumentOutOfRangeException(nameof(slot));
        if (image == null || image.Length != 0x4000)
            throw new ArgumentException("ROM image must be exactly 16 KB", nameof(image));
        _banks[slot] = image;
    }

    public void SetActiveBank(int slot)
    {
        _activeBank = slot & 0x0F;
    }

    // IMemoryDevice — exact shape per the existing interface in Abstractions.
    // Verify member names against IMemoryDevice on master before adopting.
    public byte ReadByte(uint address)
    {
        byte[]? bank = _banks[_activeBank];
        if (bank == null) return 0xFF;
        return bank[(address - 0x8000) & 0x3FFF];
    }

    public void WriteByte(uint address, byte value)
    {
        // ROM: writes are silently dropped. The BBC OS does NOT write to
        // sideways ROM (unlike sideways RAM, which is a sub-variant where
        // a bank is RAM-backed — out of v1 scope).
    }

    // Plus AddressRange property reporting 0x8000..0xBFFF, etc.
}
```

The **ROMSEL write at $FE30** is handled inside `Sheila`, which holds
a reference to `SidewaysRomBank` and forwards:

```csharp
public void Write(uint address, byte value)
{
    int sub = (int)(address & 0xFF);
    switch (sub & 0xF0)
    {
        case 0x30:                        // ROMSEL
            _sidewaysRom.SetActiveBank(value & 0x0F);
            break;

        case 0x00:                        // CRTC
            _crtc.WriteRegister(sub & 0x01, value);
            break;

        case 0x40:                        // System VIA
        case 0x50:
            _systemVia.WriteRegister(sub & 0x0F, value);
            break;

        case 0x60:                        // User VIA
        case 0x70:
            _userVia.WriteRegister(sub & 0x0F, value);
            break;

        // ...etc per the SHEILA table above
    }
}
```

> **Layer 7 caveat from `retrocore-machine-integration`:** the skill
> calls out Path C only when (a) a chip's address ranges aren't
> contiguous and (b) the chip's surface logically owns multiple
> regions. Sheila qualifies (8+ sub-chips behind one $FE00-$FEFF
> window); SidewaysROM does NOT — it's a single contiguous 16 KB
> window with state-driven content, perfectly served by a single
> `IMemoryDevice`. **Don't over-engineer SidewaysROM into a Path C
> chip.** One `IMemoryDevice`, one `_activeBank` int, done.

### Sideways RAM (v1 OUT)

Some BBC expansions back one or more of the 16 slots with RAM
(`SOLIDISK Sideways RAM`, etc.). For v1, every slot is ROM (or
empty). If user requests sideways RAM, add it via a `bool[16]
_isRamBank` flag plus a writable `_banks[i]` path — small change,
defer until requested.

## Variants — config-driven

```csharp
[Machine(
    Id          = "bbcmicro",
    DisplayName = "BBC Micro",
    FolderName  = "BBCMicro",
    WindowTitle = "BBC Micro Emulator",
    Description = "Acorn BBC Micro (Model A / B). MOS6502 @ 2 MHz, 32 KB RAM, 16 sideways ROM slots.",
    Family      = "MOS6502",
    Vendor      = "Acorn Computers",
    ScreenWidth = 640, ScreenHeight = 512,   // BBC Mode 0 = 640×256, doubled vertically
    XFactor     = 1, YFactor     = 2,
    Tags        = new[] { "acorn", "bbc", "mos6502", "8-bit", "british" })]
[MediaDirectory(MachineMediaType.Disks,    "Disks",    "BBC disk images (.ssd, .dsd) — v1: not yet loaded")]
[MediaDirectory(MachineMediaType.Tapes,    "Tapes",    "Cassette images (.uef) — v1: not yet loaded")]
[MediaDirectory(MachineMediaType.Programs, "Programs", "BBC BASIC programs (.bas, .bin)")]
[MediaDirectory(MachineMediaType.Roms,     "Roms",     "Sideways ROM images")]
public sealed class BBCMicroMachine : MachineBase
{
    /// <summary>Default = Model B (the regression-gate variant).</summary>
    public BBCMicroMachine() : this("b") { }

    public BBCMicroMachine(string configId)
        : base(BuildBus(configId, out Cpu6502 cpu), cpu)
    {
        Config = BBCMicroMachineConfig.ForVariant(BBCMicroMachineConfig.ParseConfigId(configId));
        if (!Config.IsSupportedInV1)
            throw new ArgumentException(
                $"configId '{configId}' resolved to a variant not yet supported (B+/Master are post-v1).",
                nameof(configId));
        InstallChips();
        LoadDefaultRoms();
    }

    public BBCMicroMachineConfig Config { get; }
}
```

This is the **enum-variant** pattern per
`retrocore-machine-integration` §"Layer 6". One `[Machine]` class
covers Model A + Model B in v1; B+ / Master throw at construction
until a future commit adds their wiring.

## Tests required

### Chip-package tests (land BEFORE machine tests)

Each ported chip gets its own test fixture inside the chip package's
existing test project (or a new one if the package is brand-new). At
minimum:

- **MC6845**: register read/write round-trip, frame-callback fires,
  cursor advance, display-start-address propagation.
- **SAA5050**: character-decode for ASCII range, control-code
  recognition (colour switches, double-height), framebuffer
  produces correct bitmap for a known input.
- **SN76489**: stub test asserting writes are accepted.
- **MOS6522VIA** (already on master, but **wire the BBC-relevant
  surfaces** if any are missing): timer-1 interrupt latch, CB1 edge
  trigger, PA / PB read / write round-trip, port B addressable-latch
  callback for system VIA usage.

### Machine-level tests

```csharp
[TestFixture]
public class BBCMicroMachineVariantTests
{
    [TestCase("a")]
    [TestCase("b")]
    public void Construction_BuildsBusAndCpuForEverySupportedVariant(string configId)
    {
        BBCMicroMachine m = new BBCMicroMachine(configId);
        Assert.That(m.Bus, Is.Not.Null);
        Assert.That(m.Cpu, Is.Not.Null);
        Assert.That(m.Cpu, Is.InstanceOf<Cpu6502>());
    }

    [TestCase("b+")]
    [TestCase("master")]
    public void Construction_RejectsPostV1Variant(string configId)
    {
        Assert.Throws<ArgumentException>(() => new BBCMicroMachine(configId));
    }

    [Test]
    public void Construction_DefaultIsModelB()
    {
        BBCMicroMachine m = new BBCMicroMachine();
        Assert.That(m.Config.Variant, Is.EqualTo(BBCMicroMachineVariant.ModelB));
        Assert.That(m.Config.RamSizeBytes, Is.EqualTo(32u * 1024));
    }
}

[TestFixture]
public class BBCMicroSidewaysRomTests
{
    [Test]
    public void RomSelWrite_SwitchesActiveBank()
    {
        BBCMicroMachine m = new BBCMicroMachine();
        // Pre-load a recognisable byte in bank 1, then switch to bank 1
        // via $FE30 and read from $8000. (Use a TestHook on the machine
        // that exposes SidewaysRomBank.LoadBank for the test.)
        // ...
    }
}
```

### Regression gate — banner + `>` prompt

```csharp
[TestFixture]
public class BBCMicroBootTests
{
    [Test]
    [Timeout(60_000)]
    public void ModelB_Boot_ProducesBannerAndPrompt()
    {
        BBCMicroMachine m = new BBCMicroMachine("b");
        m.Reset();

        // Capture text from the SAA5050 framebuffer once per 50 ms of
        // emulated time, looking for "BBC Computer 32K" and then ">".
        // Implementation: walk the MODE 7 framebuffer at $7C00-$7FFF,
        // map character codes back to ASCII, scan for the strings.
        const string Banner = "BBC Computer 32K";
        const string Prompt = ">";
        bool sawBanner = false;
        bool sawPrompt = false;

        for (int i = 0; i < 200_000_000 && !(sawBanner && sawPrompt); i++)
        {
            m.Cpu.ExecuteOneSafe();
            if ((i & 0xFFFF) == 0)   // sample every ~64K instructions
            {
                string screen = ScanMode7Text(m);
                if (!sawBanner && screen.Contains(Banner)) sawBanner = true;
                if ( sawBanner && screen.Contains(Prompt)) sawPrompt = true;
            }
        }
        Assert.That(sawBanner, Is.True, "MODE 7 framebuffer never showed the 'BBC Computer 32K' banner");
        Assert.That(sawPrompt, Is.True, "MODE 7 framebuffer never showed the '>' prompt after the banner");
    }
}
```

> **Realism check:** the OS 1.20 sign-on string is actually
> "`BBC Computer 32K`" on Model B (with two spaces). Verify the
> exact bytes against the ROM image or a real-hardware photograph
> before pinning the test string.

### What you MUST NOT add as tests

- Tests that rely on a real disk image — defer the FDC; boot runs
  ROM-only.
- Tests that pin BASIC userland behaviour — out of scope.
- Tests that depend on the Avalonia host or any UI.
- Tests that exercise B+ / Master variants — they throw at
  construction; one rejection test is enough.

## Per-machine perf gate

Per the canonical CPU-completion checklist, every machine package
ships a 1 M-instruction perf gate. Mirror
`MC68KPerfTests.Perf_TightNopLoop_MeetsFloorAndRecordsHistory` but
running the BBC OS boot inner loop instead of a synthetic NOP
window. Hard floor: `> 1,000,000 instr/sec` on the boot inner
loop. Records to
`src/Machines/Acorn/RetroCore.Machines.BBCMicro/perf/perf-history.jsonl`.

MOS6502 baseline throughput on the existing Dragon32 machine is the
reference — measure first, set floor at half the measured number to
allow CRTC + Sheila dispatch overhead.

## What you can defer

- **Model A, Model B+, Master 128**. v1 = Model B only.
- **Intel 8271 / WD1770 floppy chips**. Banner gate runs ROM-only.
- **6850 ACIA / cassette / serial / RS-423**. Defer the entire
  serial / cassette path for v1.
- **uPD7002 ADC** (joysticks). Defer.
- **68B54 ADLC (Econet)**. Defer permanently — Econet is its own
  network stack.
- **Tube co-processor** ($FEE0-$FEFF). Defer permanently for v1.
- **Speech chip** (TMS5220, optional). Defer.
- **MODE 0–6 bitmap rendering via Video ULA**. v1 can render only
  MODE 7 (the OS sign-on uses MODE 7); modes 0–6 produce a black
  framebuffer with a TODO comment.
- **Sideways RAM** (writable banks). v1 = ROM banks only.
- **`*EXEC`, `*LOAD`, `*SAVE`** to cassette/disk media. v1 = ROM-only
  workflow.

## What you MUST NOT defer

- **MC6845 CRTC port** into `Chips.Motorola/Video/MC6845/`. The OS
  reads / writes CRTC registers during init; without it the boot
  hangs before the banner.
- **MOS6522 System VIA** wiring at `$FE40-$FE5F`. The OS waits for
  vsync via System VIA CA1 (vsync interrupt) before clearing the
  screen. Without it, no banner.
- **SAA5050 teletext** chip (any package home). MODE 7 is the only
  rendered mode in v1; without SAA5050 there's no framebuffer for
  the test to scan.
- **Sideways ROM mechanism** at `$8000-$BFFF` with `$FE30` ROMSEL.
  BASIC II lives in a sideways slot; the OS selects it after
  init. Without sideways ROM, no language ROM, no `>` prompt.
- **OS 1.20 ROM bytes** at `$C000-$FBFF` + `$FF00-$FFFF`. Lift from
  `Emulated.Machines/AcornBBC/ROMS/BBC_OS_1_2.cs` verbatim.
- **BASIC II ROM bytes** loaded into slot 15 (highest-priority
  language slot). Lift from `ROMS/BBC_BASIC.cs`.

## Honest unknowns — many

This brief has more unknowns than the Sun briefings. Survey first,
then ask the user before committing.

1. **Which vendor package gets SAA5050?** Recommendation:
   `Chips.Philips/` (new). Alternatives: `Chips.Mullard/`,
   `Chips.Acorn/`. **Stop and ask before creating a new vendor
   package** — the existing list (Amd, Apple, Atari, Base,
   GeneralInstruments, Intel, Intersil, MOS, Mostek, Motorola,
   NationalSemi, Ncr, Sun, Terminal, ThreeCom, WesternDigital, Zilog)
   suggests one-package-per-vendor is the established norm, so
   Philips fits — but the user may have a preference.

2. **Which vendor package gets SN76489?** Recommendation:
   `Chips.TexasInstruments/` (new). Alternatives: `Chips.PSG/`,
   `Chips.GeneralInstruments/` (where AY-3-8910 might land). **Stop
   and ask.**

3. **Which vendor package gets 8271?** Recommendation:
   `Chips.Intel/` (exists, and 8271 is an Intel part). User may
   prefer `Chips.Acorn/`. **Stop and ask** when 8271 work begins
   (v1 defers it entirely).

4. **Does `Cpu6502` expose `SetIrqFlag(IrqType, int level)` or some
   other shape for IRQ assertion from chips?** Verify against
   `src/CPU/RetroCore.CPU.MOS6502/src/` before wiring
   System VIA IRQ.

5. **Does `MOS6522VIA` (on master) already expose an `OnIrq` event
   and an `OnPortBWrite` event?** If not, those surfaces must be
   added to the chip class. Verify against
   `src/Chips/RetroCore.Chips.MOS/src/VIA/MOS6522/MOS6522VIA.cs`.

6. **Does `IMemoryDevice` expose `ReadByte(uint)` / `WriteByte(uint,
   byte)` exactly, or different names?** Verify against
   `src/Core/RetroCore.Abstractions/...` — the rest of
   this brief assumes those names but I have not opened the file.

7. **Does `MemoryBuilder.LoadArray(byte[], offset)` exist?** The
   brief assumes it does so the OS ROM can be sliced. If only
   `LoadArray(byte[])` exists, slice in C#: `osRomBytes.AsSpan(0,
   0x3C00).ToArray()` for the low region, etc. (Don't use LINQ.)

8. **What is the exact OS 1.20 sign-on string?** "BBC Computer
   32K" with how many spaces, where? Verify against a real-hardware
   ROM dump before pinning the regression-gate assert.

9. **MODE 7 framebuffer base** — `0x7C00-0x7FFF` is the standard for
   MODE 7 on Model B, but the OS may temporarily relocate during
   init. Sample the framebuffer at multiple timestamps in the
   regression test rather than once.

10. **Video ULA modelling** — even MODE 7 may require minimal Video
    ULA register acceptance to avoid an `*FX` command-line stall.
    Stub the Video ULA at `$FE20-$FE2F` to accept writes; investigate
    only if the OS hangs writing to it.

11. **Legacy `Emulated.Machines/AcornBBC/BBCHooks/ConsoleIO.cs` is
    NOT a port target.** It's an OS-trap hack that bypasses the
    CRTC entirely. The NuGet port renders through MODE 7 properly.
    Do not lift `ConsoleIO`.

12. **`MC6845` legacy class may have TDV2200-specific behaviour
    bolted on.** Verify the legacy `MC6845.cs` is BBC-agnostic
    (datasheet-pure) before lifting; strip anything machine-specific.

## Stop and ask

Do not guess. Stop and ask when:

- The existing MOS6502 / MOS6522 / Dragon / AppleII tests fail after
  any of your commits — the new code is wrong
  (`feedback_never_change_unit_tests`).
- The banner regression gate fails persistently and you can't
  identify the divergence from a real BBC sign-on trace in 30
  minutes of investigation.
- A new chip vendor package would be created (Philips,
  TexasInstruments, etc.) — get explicit go-ahead first.
- A chip you need (6845, 6522 surfaces, SAA5050, SN76489) is more
  than a one-day port. Stop, scope, ask.
- You find yourself wanting to subclass `ISystemBus` to make
  something work. The answer is always "use the canonical pattern;
  if the canonical pattern is missing a verb, extend it."
- The legacy `BBCMemory` shape pulls you toward porting it
  verbatim. **Do not.** It's `: MachineMemory` + `: IOMemoryBase`
  hybrid — that's legacy. Re-design around `MachineBuilder`.
- You discover OS 1.20 needs the Video ULA / ACIA / ADC at boot
  before reaching the banner.

## Commit cadence

**Chip-package work lands FIRST**, in dependency order, one commit
per chip. Then the machine port follows in small commits.

### Phase A — chip prerequisites (each commit independent)

1. **MC6845 port** into `Chips.Motorola/src/Video/MC6845/` with full
   unit tests. Lift `MC6845.cs` + `mc6845.h` + `mc6845.c` reference
   + `IBM_Fonts.cs` verbatim. Land alone; ensures `Chips.Motorola`
   builds cleanly with the new class. *Verify with `dotnet test`
   that nothing in `Chips.Motorola.Tests` regresses.*

2. **MOS6522 surface fixes (if any needed)** — add `OnIrq` / port
   write events / etc. to make BBC wiring possible without violating
   project standards (no `event Action`; use declared delegates).
   Land in `Chips.MOS` with regression tests for existing AppleII /
   Dragon / etc. consumers.

3. **`Chips.Philips/` package scaffolding** + SAA5050 implementation
   + unit tests. **Get user go-ahead before creating this package.**

4. **`Chips.TexasInstruments/` package scaffolding** + SN76489 stub
   + acceptance test. **Get user go-ahead before creating this
   package.** Or fold the stub into `Machines.BBCMicro/src/`
   temporarily and extract later.

### Phase B — machine port

5. `Machines.BBCMicro` package scaffolding (csproj, README, sln) —
   empty package builds.
6. `BBCMicroMachineConfig` struct + `BBCMicroMachineVariant` enum
   (Model A + Model B + B+/Master placeholders).
7. `SidewaysRomBank.cs` + `BBCMicroSidewaysRomTests`.
8. `Sheila.cs` (the dispatcher) + `BBCMicroSheilaTests`.
9. ROM byte arrays lifted from legacy: `Roms/BBC_OS_1_2.cs`,
   `Roms/BBC_BASIC.cs`, `Roms/BBC_DFS_0_9.cs`.
10. `BBCMicroMachine.cs` sealed `[Machine]` class +
    `BBCMicroMachineVariantTests`.
11. Banner-regression gate `BBCMicroBootTests`.
12. Per-machine perf gate.
13. README + CHANGELOG.

Status update after each commit — one-paragraph summary in chat:
what landed, test count + green/red, what's next. Don't push to
remote without explicit user authorization.

## Final deliverable

When you've completed the scope above:

1. Table of commits with SHAs and one-line subjects (Phase A +
   Phase B).
2. Test count across the new fixtures (chip tests + variant smoke +
   sideways-rom + Sheila dispatch + banner regression + perf gate).
3. Banner-regression result for Model B (PASS expected).
4. Construction-only result for Model A (PASS).
5. Rejection result for B+ / Master (`Assert.Throws<ArgumentException>`).
6. Perf gate measurement on the Model B boot loop.
7. Honest list of unknowns / blockers encountered — expect many
   given the chip uncertainty.
8. Recommended next BBC scope: Model A polish, then 8271 + DFS, then
   Video ULA + MODE 0–6, then Master 128 (separate effort —
   different CPU + OS).

## Cross-references

- **Variant table / OS reference**:
  `https://tobylobster.github.io/mos/mos/S-s3.html` (memory-mapped
  IO chapter — the canonical SHEILA dispatch reference).
- **Memory map**: `http://www.8bs.com/mag/32/bbcmemmap1.txt`,
  `http://www.8bs.com/mag/32/bbcmemmap2.txt`.
- **Legacy machine**: `Emulated.Machines/AcornBBC/BBCMachine.cs`
  (200 lines — the starting-point class) +
  `Emulated.Machines/AcornBBC/BBCMemory.cs` (235 lines — the legacy
  `MachineMemory` shape, **do not lift verbatim**, re-design via
  `MachineBuilder`) +
  `Emulated.Machines/AcornBBC/BBCIODeviceMapping.cs` (114 lines —
  the dispatcher to lift the structural shape from) +
  `Emulated.Machines/AcornBBC/BBCHooks/ConsoleIO.cs` (324 lines —
  **NOT** a port target; trap-based hack).
- **Legacy Sheila**: `Emulated.HW/Acorn/BBC/Sheila.cs` (93 lines —
  only $FE30 ROMSEL is implemented; expand massively).
- **Legacy MC6845**: `Emulated.HW/Motorola/Video/MC6845CRT/MC6845.cs`
  (747 lines) + `mc6845.h` / `mc6845.c` reference + `IBM_Fonts.cs`.
- **Already-ported reference machines (read for shape)**:
  `src/Machines/DragonData/RetroCore.Machines.Dragon/` (Dragon 32 —
  closest analogue: 6502/6809-family, similar memory layout,
  cartridge mechanism). `src/Machines/Apple/RetroCore.Machines.AppleII/`
  (6502-based, slot ROMs).
- **MAME reference**: `E:\Dev\Emulators\mame\src\mame\acorn\bbc.cpp`
  (per memory `reference_mame_location.md`).
- **BeebEm reference**: `https://github.com/stardot/beebem-windows`
  — the canonical open-source BBC emulator; mature CRTC + SAA5050 +
  Sheila implementations to cross-check against.
- **jsbeeb reference**: `D:\Dev\Repos\Emulators\jsbeeb\6502.js`
  (cited by legacy `Sheila.cs:11`).
- **Memory entries to consult**: `feedback_never_subclass_isystembus`,
  `feedback_use_machinebuilder_for_all_machines`,
  `feedback_never_change_unit_tests`,
  `feedback_vram_fastpath_shadow` (RAM/chip overlap rule —
  applies to sideways ROM at `$8000-$BFFF`),
  `feedback_zero_alloc_hot_path` (SAA5050 framebuffer scan must
  not allocate per-frame), `nuget_attribute_placement`,
  `nuget_machine_file_drop`, `dragon_nuget_port_complete` (closest
  precedent for a 6502/6809-class machine port).
