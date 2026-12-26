# Mac Classic Family Machine Port — LLM Briefing

Self-contained brief for finishing the port of the **Macintosh compact
("classic") family** — 128K, 512K, Plus, SE, SE/30, Classic — into the
RetroCoreLabs NuGet ecosystem. Read this end-to-end before writing
any code. The companion `mac-ii-machine-port-briefing.md` covers the
Mac II family (IIci and friends); the Sun briefings
(`sun2-/sun3-/sun4c-machine-port-briefing.md`) are the structural
template this brief mirrors.

> **Status when this brief was written (2026-05-17):**
> - `Machines.MacClassic` package is **partially scaffolded** on
>   master. `MacClassicMachine.cs` is a sealed `[Machine]` class with
>   four configIds (`"128"`, `"512"`, `"Plus"`, `"SE"`) wired via
>   canonical `SystemBus` + `MachineBuilder`. Construction smoke tests
>   land at `tests/MacClassicMachineTests.cs`. ROM loading is the
>   host's responsibility (`LoadRom(byte[])` / `LoadRomFromFile(path)`).
> - `Chips.Apple` exists with `MacKeyboard`, `MacRTC`, `MacVDC`, and
>   `IWMController` ported (commits `4ccb2ab1e`, `a96510fda`,
>   `6be3fe84e`, audit `7b5e88841`). `NCR5380` lives in `Chips.Ncr`,
>   `MOS6522VIA` in `Chips.MOS`, `Z8530SCC` in `Chips.Zilog`.
> - `MacClassicMachine` covers Mac 128/512/Plus/SE — it does **not**
>   yet model SE/30 (68030 + PMMU) or Classic (512 KB ROM). Adding
>   those is the work this brief plans.
> - No boot-to-Happy-Mac regression test exists yet. The package
>   currently ships only construction tests because real boot
>   requires a Mac ROM image supplied by the host.

## Hard rules — non-negotiable

1. **Use canonical `SystemBus` + `MachineBuilder` everywhere.** No
   `MyMemory : ISystemBus`. No `SystemBusAdapter`. The MMU (SE/30
   only) is plugged into the CPU via `cpu.State.Translator`, not
   built into the bus.
2. **Preserve every comment verbatim** when lifting code from
   `Emulated.Machines/Apple/Machintosh/` or `Emulated.HW/Apple/`.
   Memory-map tables, MAME cross-references, hardware citations,
   datasheet quotes — all stay.
3. **Never modify the existing MC68K test suite** to make this code
   compile. If a test would fail, the new code is wrong (memory
   `feedback_never_change_unit_tests`).
4. **No LINQ, no `foreach`, no closures on hot paths, no
   `Microsoft.Extensions.Logging`.** Use
   `RetroCore.Common.Logger`.
5. **No Claude / AI attribution in git commits.**
6. **Mac Plus boot-to-Happy-Mac + diskette-prompt is the regression
   gate.** The legacy emulator reaches this state today; the port
   must match. SE/30 booting to the same state with a real SE/30 ROM
   is the SE/30-specific gate (likely deferred — no SE/30 ROM in the
   archive yet, see "Honest unknowns").
7. **Use PowerShell on Windows for builds** — never bare bash with
   `cd /d`.

## Skills required reading (in this order)

- `retrocore-machine-integration` — the canonical machine pattern,
  `[Machine]` attribute, debugger wiring, sound / display discovery,
  storage. **§"Layer 6 — Variant pattern" is the rule that places
  this brief on the enum-variant track.**
- `retrocore-csharp` — coding standards, member ordering, naming,
  performance prohibitions, no LINQ / foreach / closures.
- `retrocore-cpu-mmu` — only relevant for the SE/30 variant; the
  68030 has an integrated PMMU. The `Mc68030Pmmu` plug-in was added
  in commit `5a3b2363b`.
- `retrocore-debugger-spaces` — DAP wire protocol for memory spaces.
  No specialized watchpoint manager needed (no PIL, no FC tagging
  beyond standard 68K function codes).
- `sun3-machine-port-briefing.md` — canonical Sun-machine template
  the layout below mirrors.

## What you're porting — variant table

**1 `[Machine]`-decorated class total** (`MacClassicMachine`) covering
6 silicon variants via configId. The Mac compact family shares one
memory architecture (24-bit address space, $40_0000 ROM, $E8_0000
VIA, $90_0000-or-$80_0000 SCC, $D0_0000-or-$C0_0000 IWM/SWIM,
$58_0000 NCR5380 on Plus+, $C0_0069 PV-SONY trap). The CPU and MMU
differ only on SE/30; the enum-variant pattern fits.

| configId | Model | CPU | Clock | RAM default | ROM size | ROM checksum | Display | SCSI | Disk controller | Notes |
|---|---|---|---|---|---|---|---|---|---|---|
| `"128"`   | Macintosh 128K     | MC68000 | 7.8336 MHz | 128 KB | 64 KB  | `0x28BA61CE` | 512×342 mono | none      | IWM  | The 1984 debut model; PV-SONY trap intercepts disk I/O |
| `"512"`   | Macintosh 512K     | MC68000 | 7.8336 MHz | 512 KB | 64 KB  | `0x28BA4E50` | 512×342 mono | none      | IWM  | "Fat Mac"; no on-board SCSI |
| `"Plus"`  | Macintosh Plus     | MC68000 | 7.8336 MHz | 4 MB   | 128 KB | `0x4D1F8172` (PV-patched V3) | 512×342 mono | NCR5380 | IWM  | **default for `new MacClassicMachine()`**; first SCSI-equipped Mac |
| `"SE"`    | Macintosh SE       | MC68000 | 7.8336 MHz | 4 MB   | 256 KB | `0xB2E362A8` | 512×342 mono | NCR5380 | IWM  | SE PDS expansion slot; write-to-RAM clears overlay |
| `"SE/30"` | Macintosh SE/30    | MC68030 + 68882 FPU | 16 MHz | 8 MB | 256 KB | TBD ("32-bit dirty") | 512×342 mono | NCR5380 | SWIM | **NOT YET WIRED** — SE PDS slot; integrated PMMU; can run A/UX |
| `"Classic"` | Macintosh Classic | MC68000 | 7.8336 MHz | 4 MB | 512 KB | `0xA49F9914` | 512×342 mono | NCR5380 | SWIM | **NOT YET WIRED** — 1990 successor to SE; budget compact |

All variants: 512×342 1-bit framebuffer (≈21888 bytes payload,
22784 bytes including slop), Sony 400K/800K/1.44M floppy, Apple
M0110/M0110A keyboard via VIA shift register, Mac quadrature
mouse via SCC.

> Classic II (`0x3193670E`) is a closer cousin to Mac LC than the
> compact line — it uses VIA2-style architecture and 16 MHz 68030.
> **Do not** add Classic II to this brief; if it's wanted later it
> belongs in a third briefing.

## Dependency status (as of 2026-05-17)

| Chip | Package | Status | Notes |
|---|---|---|---|
| MC68000 CPU | `RetroCore.CPU.MC68K` (CpuLevel.M68000) | ✅ | Used by 128/512/Plus/SE/Classic |
| MC68030 CPU | `RetroCore.CPU.MC68K` (CpuLevel.M68030) | ✅ | Used by SE/30 |
| MC68030 PMMU | `RetroCore.CPU.MC68K.Mc68030Pmmu` | ✅ landed `5a3b2363b` | SE/30 only |
| MC68882 FPU | `RetroCore.CPU.MC68K.MC68881/MC68882` | ✅ | Optional; SE/30 ships it |
| MOS 6522 VIA | `RetroCore.Chips.MOS.VIA.MOS6522` | ✅ | Audited port-fidelity `e0883755b` |
| Zilog Z8530 SCC | `RetroCore.Chips.Zilog.SCC.Z8530` | ✅ | Wave 3 step 1 (`d96746349`) |
| NCR 5380 SCSI | `RetroCore.Chips.Ncr.SCSI.NCR5380` | ✅ | Faithful port + 5380 SCSI bus variant (`9f89d3eeb`, audit `6eb2f6cbc`) |
| IWM (Integrated Woz Machine) | `RetroCore.Chips.Apple.FDD.IWM.IWMController` | ✅ | Stub-quality port (`4ccb2ab1e`) — real disk I/O still routes through `DiskEmu` PV trap |
| MacKeyboard (M0110/M0110A) | `RetroCore.Chips.Apple.Keyboard.MacKeyboard` | ✅ | `6be3fe84e`, audit `f63443bf2` restored keypad mappings |
| MacRTC | `RetroCore.Chips.Apple.RTC.MacRTC` | ✅ | `a96510fda`; serial pin protocol via VIA Port B |
| MacVDC (1-bit framebuffer) | `RetroCore.Chips.Apple.Video.MacVDC` | ✅ | `a96510fda`; pulls bytes from RAM via callback |
| DiskEmu (PV-SONY trap) | `Machines.MacClassic` (kept at machine layer, not a chip) | ✅ | Lifted into the NuGet package (`ce1b0b79c`) — not a real disk controller, but the path the PV-patched ROM exercises |
| **SWIM1 floppy controller** | not yet in `Chips.Apple` (legacy at `Emulated.HW/Apple/FDD/SWIM/SWIM1Controller.cs`, 160 LOC) | ❌ MISSING | Needed for SE/30 + Classic. Small port |
| Apple Sound Chip (ASC) | legacy at `Emulated.HW/Apple/Sound/AppleSoundChip.cs` (422 LOC) | ❌ MISSING in NuGet | Only Mac II uses this on the compact line none does — **defer**, compact Macs use VIA-driven PWM sound (not modelled) |
| Sun-2/3/Sun keyboard mapper | `Chips.Sun.SunKeyboardMapper` | n/a | Wrong family — Mac uses `MacKeyboard` |

**Net new chip ports needed for this brief: 1 (SWIM1)**, plus a
SE/30-specific MMU wiring step using the already-shipped
`Mc68030Pmmu`.

## Regression gate

**Mac Plus** is the primary gate:

1. CPU reaches the ROM monitor's "diskette icon" screen (the blinking
   floppy / question mark) within 60 seconds wall-clock. This proves:
   - ROM overlay flip from `$0$` to `$40_0000` works
   - VIA + SCC + IWM all initialise without bus errors
   - MacVDC framebuffer reads the correct base address
   - The PV-SONY trap responds when the ROM probes the disk
2. With a mounted boot floppy (System 6.0.x), the Happy Mac icon
   appears, the floppy is read, and the Finder splash renders.

**Mac SE** secondary gate: identical to Plus, plus the write-clears-
overlay behaviour on PA7-driven first-RAM-write.

**Mac SE/30** stretch gate (likely deferred until the SE/30 ROM image
is in the archive): reach the same diskette prompt with PMMU enabled.

**Mac 128K / 512K** smoke gate: construct + Reset() succeeds; PROM
diagnostic phase progresses past memory test. No Finder boot — the
PV-patched ROM is the same as Plus, so the test reuses Plus's
artefacts.

**Mac Classic** smoke gate: same shape as SE plus the 512 KB ROM
size handling.

The PC ranges that mark each milestone must be lifted from a real
boot trace of the legacy emulator at
`Emulated.Machines/Apple/Machintosh/MachineMachintosh.cs` running
`configID="PLUS"`. There are no existing memory entries pinning Mac
boot milestone PCs — first run produces the source-of-truth trace.

## Package layout — one package, one `[Machine]` class

Mirrors the Sun-4c shape (single architecture, enum-variant inside).
The existing `Machines.MacClassic` directory needs the additions
listed below to cover SE/30 and Classic.

```
src/Machines/Apple/RetroCore.Machines.MacClassic/
  RetroCore.Machines.MacClassic.sln
  Directory.Build.props
  global.json
  nuget.config
  Roms/                              ← directory exists, currently empty
  src/
    RetroCore.Machines.MacClassic.csproj
    docs/README.md
    AssemblyInfo.cs
    MacClassicMachine.cs             ← sealed, [Machine] (Id="macclassic")
                                       ALREADY EXISTS — extend with SE/30 + Classic configIds
    MacRomLoader.cs                  ← ALREADY EXISTS — checksums + dir-scan
    DiskEmu.cs                       ← ALREADY EXISTS — PV-SONY trap
    MacClassicVariant.cs             ← NEW: enum + ForVariant(...) resolver
                                       (replace the inline switch in BuildComponents)
    Floppy/
      SwimAdapter.cs                 ← NEW: thin wrapper around Chips.Apple.FDD.SWIM
                                       (SE/30 + Classic only)
  tests/
    RetroCore.Machines.MacClassic.Tests.csproj
    MacClassicMachineTests.cs        ← ALREADY EXISTS — add SE/30 + Classic cases
    MacClassicVariantTests.cs        ← NEW: per-variant smoke fixture
    MacPlusBootTests.cs              ← NEW: regression gate fixture (skipped when no ROM)
    MacSE30BootTests.cs              ← NEW: [Ignore] until SE/30 ROM appears
```

> `Chips.Apple` also needs the SWIM1 port added under
> `src/FDD/SWIM/SWIM1Controller.cs`. That's a `Chips.Apple` commit,
> not a `Machines.MacClassic` commit — list it as a prerequisite.

## Class hierarchy (1 [Machine] class, ≥6 within-family variants)

```
MachineBase                                       (Machines.Base)
 └── MacClassicMachine            sealed, [Machine(Id="macclassic", DisplayName="Macintosh Classic")]
       — Single class covers 128/512/Plus/SE/SE30/Classic.
       — CPU level selected from config: M68000 (128/512/Plus/SE/Classic)
         or M68030 (SE/30).
       — When CPU level == M68030, also installs Mc68030Pmmu as
         cpu.State.Translator (SE/30's PMMU). For everything else,
         Translator stays null (24-bit physical bus).
       — Disk controller selected from config: IWM (128/512/Plus/SE)
         or SWIM1 (SE/30, Classic). DiskEmu PV-SONY trap still
         attaches over the controller window when the ROM is the
         PV-patched Plus V3 (used by 128/512/Plus). SE/Classic/SE30
         ROMs implement real disk I/O — they may or may not still
         need the PV trap (verify).
       — SCSI: NCR5380 on every variant except 128/512.
       — Display: MacVDC on every variant.
       — Keyboard: MacKeyboard via VIA shift register.
       — RTC: MacRTC via VIA Port B.
       — Sound: not modelled (compact Macs use VIA PB7-driven PWM;
         out of scope for the boot gate).
       — Takes configId ∈ {"128","512","Plus","SE","SE/30","Classic"};
         resolved via MacClassicVariant.ForConfigId(...).
```

The SE/30 lives in the same `[Machine]` class because everything
except `(CpuLevel, has-PMMU, disk-controller-family, ROM-size)` is
shared with SE — the SE/30 retains the 512×342 mono framebuffer,
the NCR5380, the VIA, the SCC, the same I/O memory map. Per
`retrocore-machine-integration` §"Layer 6", a CPU/MMU switch driven
by config alone is the enum-variant pattern.

Host UI gets ONE entry ("Macintosh Classic"); user picks "Plus" /
"SE" / "SE/30" / "Classic" / "128" / "512" from a variant dropdown
the catalogue surfaces from the `MacClassicVariant` enum.

## Memory map per variant

The legacy memory-map tables at
`Emulated.Machines/Apple/Machintosh/MachineMac128Memory.cs:27-101`
are the source of truth and **already lifted verbatim** into the
header comment of `src/Machines/Apple/RetroCore.Machines.MacClassic/src/MacClassicMachine.cs:55-128`.
Three layouts cover all six variants:

### 128/512 layout

```
$00_0000 - $3F_FFFF   RAM/ROM (overlay)
$40_0000 - $4F_FFFF   ROM (always visible)
$60_0000 - $6F_FFFF   RAM mirror
$80_0000 - $9F_FFFF   SCC read
$A0_0000 - $BF_FFFF   SCC write
$C0_0000 - $DF_FFFF   IWM
$E8_0000 - $EF_FFFF   VIA (gap-decoded, stride 0x200)
$FF_FFF0 - $FF_FFFF   AutoVector
$C0_0069              PV-SONY trap (single byte inside IWM range)
```

### Plus layout

Same as 128/512 **minus** the RAM mirror at `$60_0000`, **plus**:

```
$58_0000 - $5F_FFFF   NCR5380 SCSI
```

### SE / SE/30 / Classic layout

Same as Plus, with **SCC compressed**:

```
$90_0000 - $9F_FFFF   SCC read (was $80_0000-$9F_FFFF on 128/512/Plus)
$B0_0000 - $BF_FFFF   SCC write (was $A0_0000-$BF_FFFF)
$D0_0000 - $DF_FFFF   IWM/SWIM (was $C0_0000-$DF_FFFF)
$60_0000 - $6F_FFFF   RAM mirror (back, like 128/512; not present on Plus)
```

Plus, on SE+ a write to RAM auto-clears overlay (the legacy
"first-RAM-write clears overlay" rule). SE/30 retains the same
physical memory map but reaches it through the 68030's PMMU when
the ROM enables paging.

The `MacClassicMachine` constructor already branches on model for
SCC / IWM addresses in `BuildComponents` — extend that switch to
cover the SE/30 + Classic SWIM addresses + ROM sizes.

## ROM loading

`MacRomLoader` (already shipped) knows 14 Mac ROM checksums and
scans a directory by big-endian uint32-at-offset-0. The host calls
`MacClassicMachine.LoadRom(byte[])` or `LoadRomFromFile(path)`. Sizes
accepted: 64 KB / 128 KB / 256 KB / 512 KB.

ROM files live under `Documents\RetroCore\Machines\Macintosh\ROMs\`
by convention. Naming is irrelevant — the loader matches on
checksum. Test fixtures pass ROM bytes inline (or skip when ROM is
unavailable).

**Per-variant expected checksum** flows from `MacClassicVariant`:

| Variant | Expected checksum const |
|---|---|
| 128 / 512 / Plus | `MacRomLoader.CHECKSUM_MAC_PLUS_V3` (`0x4D1F8172` — PV-patched) |
| SE              | `MacRomLoader.CHECKSUM_MAC_SE`  (`0xB2E362A8`) |
| SE FDHD         | `MacRomLoader.CHECKSUM_MAC_SE_FDHD` (`0xB306E171`) |
| SE/30           | **NO CHECKSUM IN LOADER YET** — add when ROM dump appears |
| Classic         | `MacRomLoader.CHECKSUM_MAC_CLASSIC` (`0xA49F9914`) |

Extending `MacRomLoader.GetExpectedChecksum` to map `"SE/30"` once
the checksum is known is a one-line follow-up.

## Storage / disk

Floppy I/O comes through `DiskEmu` (PV-SONY trap at `$C0_0069`) on
PV-patched Plus V3 ROMs. The trap reads parameter blocks from
A0/A1/A2 and writes the result into D0. For real SE / SE/30 /
Classic ROMs that implement real disk I/O, the trap is invisible
(the ROM never writes to `$C0_0069`); the real path goes through
the IWM/SWIM controller, which currently is stub-grade and will
fail real-floppy reads. **Boot-to-Happy-Mac on SE/Classic with a
real ROM requires either a working SWIM (port from legacy) or the
PV-trap-only Plus V3 ROM substituted as a workaround.**

SCSI: `NCR5380` already wires onto the bus at `$58_0000` on
Plus/SE/SE30/Classic. Mount disks via `StorageManager` per
`src/docs/storage.md`:

| Slot | Controller ID | Type |
|---|---|---|
| 0 | `floppy0` | Sony 400K / 800K / 1.44M (IWM or SWIM) |
| 0 | `scsi0`   | NCR5380 SCSI disk (Plus+) |

The legacy `MachineMachintosh.cs:152-159` already registers both
controllers — preserve that wiring shape when extending the NuGet
package's host-side hooks.

## Display, keyboard, mouse, sound, network

- **Display**: `MacVDC` (1-bit, 512×342). Reads via attached RAM-byte
  callback. `WireVideo()` in `MacClassicMachine.cs:565-590` already
  computes main / alt video base addresses (top of RAM, offset
  `0x5900` for main / `0xD900` for alt). VIA Port A bit 6 swaps
  pages. Identical wiring stays valid for SE/30 + Classic.
- **Keyboard**: `MacKeyboard` (M0110/M0110A protocol). VIA shift
  register sends bytes both ways; CB2 carries per-bit data. The
  `WireKeyboard()` method binds `_keyboard.OnByteSent` → VIA
  `QueueShiftInput`.
- **Mouse**: Mac quadrature mouse — SCC DCDA/DCDB pins carry X/Y
  movement, VIA PB3 carries the button. `MacClassicMachine` does
  **not** yet wire mouse delta plumbing — that's an `IInputMachine`
  + host bridge follow-up. Boot-to-Happy-Mac doesn't need it.
- **Sound**: VIA PB7-driven PWM audio out of the alt video buffer.
  **Not modelled** in the NuGet port. Defer.
- **Network**: AppleTalk over SCC channel B on Plus+. **Not in
  scope.** Defer.

## Variants — config-driven inside the `[Machine]` class

```csharp
[Machine(
    Id = "macclassic",
    DisplayName = "Macintosh Classic",
    FolderName = "Macintosh",
    WindowTitle = "Macintosh Classic Emulator",
    Description = "Apple Macintosh compact family — 128/512/Plus/SE/SE30/Classic, MC68000 or MC68030+PMMU, 512x342 1-bit.",
    Family = "MC68K",
    Vendor = "Apple",
    ScreenWidth = 512, ScreenHeight = 342,
    XFactor = 2, YFactor = 2,
    Mouse = MouseType.MacQuadrature,
    Tags = new[] { "apple", "macintosh", "mac128", "mac512", "macplus", "macse", "macse30", "macclassic", "mc68000", "mc68030", "compact-mac" })]
[MediaDirectory(MachineMediaType.Disks,     "Disks",     "Floppy disk images (.dsk, .img, .dc42, .2mg)")]
[MediaDirectory(MachineMediaType.HardDisks, "HardDisks", "Hard disk images (.img, .hfv)")]
public sealed class MacClassicMachine : MachineBase, IGraphicsMachine, IInputMachine
{
    /// <summary>Default = Mac Plus (the canonical boot target).</summary>
    public MacClassicMachine() : this("Plus") { }

    public MacClassicMachine(string configId)
        : this(BuildComponents(configId))
    {
        // SE/30: install Mc68030Pmmu as cpu.State.Translator.
        if (_model == MacClassicModel.MacSE30)
        {
            Mc68030Pmmu pmmu = new Mc68030Pmmu(_cpu);
            _cpu.State.PhysicalBus = _bus;
            _cpu.State.Translator  = pmmu;
        }
    }
}
```

`MacClassicModel` already exists; extend with `MacSE30` and
`MacClassic`. `BuildComponents` already switches on the uppercase
config string; extend the switch with two new branches.

## Tests required

### Variant-driven smoke fixture (extend existing)

```csharp
[TestFixture]
public class MacClassicVariantTests
{
    [TestCase("128",     CpuLevel.M68000,  128u  * 1024u,   false)]
    [TestCase("512",     CpuLevel.M68000,  512u  * 1024u,   false)]
    [TestCase("Plus",    CpuLevel.M68000,  4u    * 1024u * 1024u, true)]
    [TestCase("SE",      CpuLevel.M68000,  4u    * 1024u * 1024u, true)]
    [TestCase("SE/30",   CpuLevel.M68030,  8u    * 1024u * 1024u, true)]
    [TestCase("Classic", CpuLevel.M68000,  4u    * 1024u * 1024u, true)]
    public void Construction_ResolvesCpuRamScsiByConfig(
        string configId, CpuLevel expectedLevel, uint expectedRam, bool expectScsi)
    {
        MacClassicMachine machine = new MacClassicMachine(configId);
        Assert.That(machine.Cpu, Is.Not.Null);
        Assert.That(((MC68KCpu)machine.Cpu).Level, Is.EqualTo(expectedLevel));
        Assert.That(machine.RamBytes, Is.EqualTo(expectedRam));
        Assert.That(machine.SCSI is null, Is.EqualTo(!expectScsi));
    }

    [Test]
    public void Construction_SE30_PluginsPmmu()
    {
        MacClassicMachine m = new MacClassicMachine("SE/30");
        Assert.That(m.Cpu.State.Translator, Is.InstanceOf<Mc68030Pmmu>());
        Assert.That(m.Cpu.State.PhysicalBus, Is.SameAs(m.Bus));
    }

    [Test]
    public void Construction_NonSE30_NoTranslator()
    {
        MacClassicMachine m = new MacClassicMachine("Plus");
        Assert.That(m.Cpu.State.Translator, Is.Null);
    }
}
```

### Mac Plus boot regression gate

```csharp
[TestFixture]
public class MacPlusBootTests
{
    [Test]
    [Timeout(60_000)]
    public void Plus_BootsToDisketteIcon_WhenPlusV3RomAvailable()
    {
        byte[] rom = TryLoadPlusV3FromArchive();
        if (rom is null) Assert.Ignore("Mac Plus V3 ROM not present in archive");

        MacClassicMachine machine = new MacClassicMachine("Plus");
        Assert.That(machine.LoadRom(rom), Is.True);
        machine.Reset();

        // Lift these from a real legacy boot trace (`MachineMachintosh.cs`
        // with configID="PLUS" reaches the diskette icon today).
        const uint DisketteIconLoopLow  = /* TBD — capture from legacy */;
        const uint DisketteIconLoopHigh = /* TBD */;

        bool reached = false;
        for (int i = 0; i < 200_000_000 && !reached; i++)
        {
            machine.Run(1);
            uint pc = machine.Cpu.State.PC;
            if (pc >= DisketteIconLoopLow && pc <= DisketteIconLoopHigh) reached = true;
        }
        Assert.That(reached, Is.True,
            "Mac Plus PROM must reach the diskette-icon loop within 200 M instructions");
    }
}
```

### SE/30 boot regression gate

```csharp
[TestFixture]
public class MacSE30BootTests
{
    [Test, Ignore("SE/30 ROM not yet available in MacRomLoader.CHECKSUM_* table")]
    public void SE30_BootsToDisketteIcon_WhenSe30RomAvailable() { /* ... */ }
}
```

### What you MUST NOT add as tests

- Tests that pin Finder behaviour, Chooser, or any System Software
  beyond the diskette-icon prompt — out of scope.
- Tests that assume a specific Mac ROM file path on the host —
  always check the archive directory and skip if absent.
- Tests that rely on the Avalonia host or any UI.
- Modifications to the existing four `Construct_*` tests in
  `MacClassicMachineTests.cs` — those are fixed contracts. Add new
  cases instead.

## Per-machine perf gate

Mirror the Sun-3 brief shape: 1 M-instruction perf gate, hard floor
`> 1_000_000 instr/sec` on the Mac Plus boot inner loop. Records to
`src/Machines/Apple/RetroCore.Machines.MacClassic/perf/perf-history.jsonl`.

The MC68K dispatcher delivers ample headroom (memory entry
`feedback_perf_gate_machine_adaptive` covers the JSONL contract).
If the gate fails, suspect the `GappedAddressDecoder` wrapper that
re-translates every VIA access — a per-instruction allocation
there would cripple the boot loop.

## What you can defer

- **Mouse plumbing through SCC DCD pins + VIA PB3.** Boot-to-Happy-
  Mac doesn't need it.
- **PWM audio via VIA PB7 + alt video buffer.** Not modelled.
- **AppleTalk over SCC channel B.** Not modelled.
- **Real SWIM disk reads.** Either ship with PV-patched Plus V3 ROMs
  (uses DiskEmu instead) or accept that SE/Classic boot-to-Happy-Mac
  needs a real SWIM port first. Both options are valid for v1.
- **A/UX on SE/30.** PMMU is wired, but A/UX is a System 7-class
  boot test downstream.
- **SE/30 ROM checksum + LoadRom path.** Add once a dump appears.
- **Mac Classic-specific 512 KB ROM behaviours** beyond the size
  bump — Classic's ROM is mostly System 6.0.3 in ROM, which exercises
  paths the Plus V3 PV-patched ROM bypasses.

## What you MUST NOT defer

- **`SwimAdapter` port from legacy `SWIM1Controller.cs`.** Even a
  faithful stub-grade port is needed for SE/30 + Classic construction
  to succeed without bus errors on disk-controller probes.
- **The CPU/MMU branch in the ctor.** SE/30 without `Mc68030Pmmu`
  loaded means the 68030's PMMU instructions throw — the ROM's POST
  hits them in the first thousand instructions.
- **`MacClassicVariant` enum split**. Without it, adding two more
  configIds to the inline switch in `BuildComponents` makes the
  function ~80 lines and tangles future variant additions.

## Honest unknowns to flag before committing

1. **SE/30 ROM image.** The `MacRomLoader` table at
   `src/MacRomLoader.cs:31-63` lists 14 ROM checksums; SE/30 is not
   among them. The Internet Archive's `mac_rom_archive_-_as_of_8-19-2011`
   collection (cited in the loader's xml-doc) reportedly has SE/30 ROM
   data, but the file's exact name and checksum are unverified in
   this repo. **Verify the dump first; if absent, ship SE/30 as
   construction-only with the boot test `[Ignore]`d.**
2. **Whether the PV-SONY trap is needed on the SE / Classic / SE/30
   ROMs.** The legacy emulator wires it unconditionally (all
   configIds get `DiskEmu`). Real Plus V3 ROMs are PV-patched; real
   SE / SE/30 / Classic ROMs use the standard Disk Manager. If the
   trap address `$C0_0069` is never written by the SE-family ROMs,
   leaving it installed is harmless; if it's written by accident, it
   silently swallows the write. **Survey one boot trace per family
   to confirm before deciding to install conditionally.**
3. **Whether `SWIM1` belongs in `Chips.Apple` or in `Chips.Apple.FDD`.**
   The Apple chips package already has an `FDD/IWM/` subfolder for
   IWM — symmetric layout is `FDD/SWIM/SWIM1Controller.cs`. No
   user-visible difference; keep it parallel with IWM.
4. **The `GappedAddressDecoder` wrapper allocation profile.** Every
   VIA access constructs no garbage today, but the wrapper is a
   per-attach object — survey for allocation in
   `WriteByte` / `ReadByte` if perf gate is tight.
5. **`MacClassicMachine.Reset()` clears all RAM.** Mac ROMs probe
   memory size by scribbling pattern values; the cold-clear may
   interact with the probe. Verify against legacy boot trace
   that probe results match.
6. **Whether SE/30's PMMU needs configuration of the boot-mode
   redirect.** The 68030 boots with TC.E=0 (translation disabled),
   so the reset vector reads physical addresses — no redirect needed
   in the machine. PMMU translation kicks in only when the ROM
   writes TC.E=1 via `PMOVE TC,...`. Confirm this path is exercised
   by the SE/30 ROM's POST.
7. **VIA timer cascade behaviour during cold boot.** The compact-Mac
   ROM uses VIA Timer 2 free-running for the millisecond tick;
   compare interrupt rates against legacy traces.
8. **MAME's `mac128.cpp` is the cross-reference** for boot behaviour
   (per memory `reference_mame_location.md`).

## Stop and ask

- The full MC68K + MOS + Zilog + Ncr test suite fails after any of
  your commits — the new code is wrong.
- The Mac Plus boot test fails persistently and the divergence from
  legacy behaviour isn't obvious in 30 minutes of investigation.
- The SE/30 ROM isn't in the archive AND the user wants SE/30 boot
  proven — that's an ROM-acquisition blocker, not an emulator bug.
- You find yourself wanting to subclass `ISystemBus` or write a new
  `MacMemory : ISystemBus` to make anything work. The answer is
  always "use the canonical pattern".
- A PV-trap-related bug surfaces — that path is intricate (CPU
  register snapshot, OutputD0 write-back per
  `MacClassicMachine.cs:828-847`) and worth a focused study before
  changing.

## Commit cadence

A reasonable 7-commit sequence:

1. `Chips.Apple: port SWIM1 floppy controller from legacy` — adds
   `src/FDD/SWIM/SWIM1Controller.cs` + faithful-port unit tests.
2. `Machines.MacClassic: extract MacClassicVariant enum + ForConfigId
   resolver` — replaces the inline switch in `BuildComponents` with
   a typed lookup; adds tests.
3. `Machines.MacClassic: add SE/30 + Classic configIds with CPU /
   ROM size differences` — `MacSE30` / `MacClassic` enum entries +
   `BuildComponents` cases for SCC/SWIM addresses + extends
   `MacClassicMachineTests` with new cases.
4. `Machines.MacClassic: install Mc68030Pmmu on SE/30` — single-
   branch ctor extension + `MacClassicVariantTests` for translator
   presence/absence.
5. `Machines.MacClassic: SwimAdapter wires SWIM1 into bus on SE/30
   + Classic` — replaces the IWM attach on those two variants.
6. `Machines.MacClassic: Mac Plus boot-to-diskette-icon regression
   test + per-machine perf gate` — captures PC range from legacy
   trace, lands the gate, lands `perf-history.jsonl`.
7. `Machines.MacClassic: README + CHANGELOG` — documents the six
   configIds + the ROM-loading contract + the regression gate.

Status update after each commit — one-paragraph summary in chat:
what landed, test count + green/red, what's next. Don't push to
remote without explicit user authorization.

## Final deliverable

When you've completed the scope above:

1. Table of commits with SHAs and one-line subjects.
2. Test count across the new fixtures (per-variant smoke +
   PMMU-presence + boot-to-icon + perf gate).
3. Mac Plus boot-to-icon result (PASS expected).
4. Construction-only result for the other 5 variants (PASS, even
   without ROM images; construction must work).
5. SE/30 boot-to-icon result (likely deferred — cite ROM
   availability).
6. Perf gate measurement on the Mac Plus boot loop.
7. Honest list of unknowns / blockers encountered.
8. Recommended next package / next port — likely Mac SWIM hardening
   or the Mac II family (see `mac-ii-machine-port-briefing.md`).

## Cross-references

- **Companion brief**: `DOCS/Architecture/mac-ii-machine-port-briefing.md`
  — Mac IIci family (NuBus, RBV, dual-VIA, ASC, SWIM, ADB).
- **Variant table source of truth**:
  `Emulated.Machines/Apple/Machintosh/MachineMachintosh.cs:97-147`
  (the configID switch with per-model RAM + CPU + SCSI selection).
- **Legacy memory routing reference**:
  `Emulated.Machines/Apple/Machintosh/MachineMac128Memory.cs` (683
  lines) — read for the three memory layouts; DO NOT lift its
  `: MachineMemory` shape (that's the legacy pre-Option-E pattern).
- **Current NuGet machine**:
  `src/Machines/Apple/RetroCore.Machines.MacClassic/src/MacClassicMachine.cs`
  (938 lines as of `fc57075f6`).
- **Chip ports already landed**:
  `src/Chips/RetroCore.Chips.Apple/src/{Keyboard,RTC,Video,FDD/IWM}/`,
  `src/Chips/RetroCore.Chips.MOS/src/VIA/MOS6522/`,
  `src/Chips/RetroCore.Chips.Zilog/src/SCC/`,
  `src/Chips/RetroCore.Chips.Ncr/src/SCSI/NCR5380/`.
- **Mc68030 PMMU**:
  `src/CPU/RetroCore.CPU.MC68K/src/Mc68030Pmmu.cs`
  (commit `5a3b2363b`).
- **MAME cross-reference**: `src/mame/apple/mac128.cpp` per memory
  `reference_mame_location.md`.
- **SE/30 hardware specs**: memory entry `mac_se30_specs.md`
  (68030@16, 68882 FPU, 256 KB "32-bit dirty" ROM, 512×342 mono,
  NCR5380, SE PDS, ADB-only Mac in this brief — predates the IIci's
  CUDA, uses the older PIC1654S ADB modem on the VIA).
- **Memory entries to consult**: `feedback_never_subclass_isystembus`,
  `feedback_use_machinebuilder_for_all_machines`,
  `feedback_never_change_unit_tests`,
  `feedback_preserve_comments_on_migration`,
  `feedback_no_ilogger_use_purpose_built_logger`,
  `mac_se30_specs`, `reference_mame_location`.
