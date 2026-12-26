# PC/XT Machine Port — LLM Briefing

Self-contained brief for porting the **PC/XT** machine (an
IBM-PC/XT-class reference machine) from
`Emulated.Machines/Intel/Generic8086/` into the RetroCoreLabs NuGet
ecosystem as `RetroCore.Machines.PCXT`. Read
this end-to-end before writing any code. The companion skills cited
inline are authoritative — when this brief disagrees with a skill,
the skill wins.

> **Status when this brief was written (2026-05-17):**
> - **BLOCKED on `RetroCore.CPU.Intel8086`.** That
>   package is currently scaffold-only — wait until it's on master,
>   tests green, perf gate passing. See
>   `intel8086-cpu-port-briefing.md` for the CPU side.
> - Target package `RetroCore.Machines.PCXT`
>   is an empty scaffold (`TODO.md` only).
> - **Chip prerequisite survey (verify on master before starting):**
>   - `RetroCore.Chips.Intel/src/` currently contains
>     **only `Intel82586`** (Ethernet). 8259 PIC, 8253 PIT, 8255 PPI,
>     8237 DMA are **NOT** on master yet — they exist in
>     `Emulated.HW/Intel/PIC/`, `Emulated.HW/Intel/PIT/`,
>     `Emulated.HW/Intel/PPI/I8255/`, `Emulated.HW/Intel/DMA/` and
>     must be ported into `Chips.Intel` first.
>   - `RetroCore.Chips.Motorola/src/Video/` contains
>     **only `MC6847`** (Dragon). **MC6845 CRTC is NOT on master** —
>     it exists in `Emulated.HW/Motorola/Video/MC6845CRTC/` and must
>     be ported into `Chips.Motorola/Video/`.
>   - **NEC uPD765A FDC** lives in `Emulated.HW/NEC/Floppy/` —
>     there is currently no `Chips.Nec` NuGet package. Decide:
>     create `Chips.Nec` or place under `Chips.Intel` (less
>     accurate; NEC made the chip).
>   - **MDA/CGA framebuffer chips** as RetroCore concepts likely
>     don't exist anywhere — flag as a NEW chip type that needs
>     designing during this port (or just port directly into the
>     machine package if a single-use chip).
>   - PC Speaker, POST diagnostic port (port 80h), keyboard scan
>     code mapper — all live in the legacy machine code and are
>     candidates for thin per-machine devices, not full chips.
> - Regression target: legacy `PcXtMachine` boots glaBIOS
>   through POST and intends to load DOS / Minix from floppy. The
>   reachable milestone in legacy at the time of writing needs
>   verification — see Honest Unknown #1.

## Hard rules — non-negotiable

1. **Use canonical `SystemBus` + `MachineBuilder` everywhere.** No
   `MyMemory : ISystemBus`. The 8086's `RealModeSegmenter` is plugged
   into the CPU via `cpu.State.Translator`, not built into the bus.
   See `feedback_never_subclass_isystembus`,
   `feedback_use_machinebuilder_for_all_machines`.
2. **Preserve every comment verbatim** when lifting code from
   `Emulated.Machines/Intel/Generic8086/`. MAME cross-references,
   IRQ tables, port maps, BIOS-quirk notes all stay. See
   `feedback_preserve_comments_on_migration`.
3. **Never modify existing CPU tests** (Intel8086, MC68K, SPARC,
   Intel8080) to make this code compile. If a test would fail, the
   new code is wrong. See `feedback_never_change_unit_tests`.
4. **No LINQ, no `foreach`, no closures on hot paths, no
   `Microsoft.Extensions.Logging`, no `async`/`await`/`Task`.** Use
   `RetroCore.Common.Logger`. See `feedback_no_async`.
5. **No Claude / AI attribution in git commits.**
6. **Regression gate: glaBIOS POST completes and either MINIX 1.x
   or DOS reaches its prompt from a floppy image.** Verify the legacy
   actually does this before committing the gate test — see Honest
   Unknown #1. Per `pc_xt_minix_hardware_spec.md` the minimum
   hardware for Minix boot is 8088/8086 + 8259 + 8253 + 8255-as-
   keyboard + uPD765 FDC + 640 KB RAM + 32 KB BIOS ROM + CGA/MDA.
7. **Use PowerShell on Windows for builds** — never bare bash with
   `cd /d`. See `CLAUDE.md`.
8. **All hardware ticking goes through `MachineBuilder.RegisterScheduledChip`
   / DeviceScheduler.** Do NOT add `Cpu_OnClockOut` handlers that
   manually call `_pit.Tick()` / `_fdc.Tick()` / `_display.Tick()`.
   See `retrocore-machine-integration` §"Layer 7" anti-patterns.

## Skills required reading (read in this order)

- `retrocore-machine-integration` — the canonical machine pattern,
  `[Machine]` attribute, debugger wiring, sound/display discovery,
  storage. Especially §"Layer 5" (bus composition), §"Layer 6"
  (variant pattern — PC/XT is a single-variant machine; no
  enum needed), §"Layer 7" (scheduled-chip wiring).
- `retrocore-csharp` — coding standards, member ordering, naming,
  performance prohibitions, delegate vs `event Action` rules.
- `retrocore-cpu-mmu` — the IAddressTranslator pattern (so you
  understand what `RealModeSegmenter` is doing inside the CPU; the
  machine doesn't construct one — the CPU does — but you need to
  understand the data flow).
- `retrocore-debugger-spaces` — DAP wire protocol for memory spaces.
  PC/XT does NOT need a specialised watchpoint manager (no
  PIL); the base manager filters by space automatically. The 8086's
  segmented addressing means watchpoints work in physical / linear
  space naturally.

## Variant scope — single variant, no enum

There is **ONE** `[Machine]`-decorated class: `PcXtMachine`.
No configId, no within-family variants. The legacy class is also
parameterless variant-wise.

Why not split MDA / CGA into separate `[Machine]` entries? Because
a real PC could have either (or both — MDA at 0xB0000, CGA at
0xB8000 are non-overlapping). The legacy installs both regions and
the BIOS / DOS picks one. Keep that shape.

Why not split with-FDC / without-FDC / with-HDC / without-HDC into
variants? Because the user attaches a disk image at runtime; the
machine always has the controller installed, the controller responds
"no drive" when nothing is mounted.

If a future use case demands an XT vs AT distinction (Slave PIC,
80286, 24-bit address), that becomes its own `[Machine]` class
(`PcAtMachine` in a separate package) — not a variant of this one.

## Package layout

```
src/Machines/IbmPc/RetroCore.Machines.PCXT/
  RetroCore.Machines.PCXT.sln
  Directory.Build.props
  global.json
  nuget.config
  TODO.md
  CHANGELOG.md
  README.md
  src/
    RetroCore.Machines.PCXT.csproj
    docs/README.md
    PcXtMachine.cs          ← sealed, [Machine(Id="pcxt")]
    Generic8086Keyboard.cs         ← IBM PC/XT keyboard controller logic
                                     (machine-specific, NOT in I8255 PPI)
    PostCodeTracker.cs             ← port 80h POST-card listener (machine device)
    PCSpeaker.cs                   ← gated PIT-ch2 → speaker (machine device)
    Roms/
      Bios.cs                      ← lifted from legacy ROMChips/Bios.cs
                                     (glaBios byte[] + bios8086 byte[])
  tests/
    RetroCore.Machines.PCXT.Tests.csproj
    PcXtSmokeTests.cs       ← construct, reset, FFFF:0000 fetch lands in BIOS
    Generic8086KeyboardTests.cs    ← reset sequence, scancode queue, IRQ1 path
    PcXtIoMapTests.cs       ← every port from PortList.txt reachable
    PcXtBootRegressionTests.cs ← glaBIOS POST + Minix prompt (the gate)
    PcXtPerfTests.cs        ← per-machine perf gate, JSONL history
  perf/
    perf-history.jsonl
```

## Class hierarchy (1 class, sealed)

```
MachineBase                                  (existing, Machines.Base)
 └── PcXtMachine        sealed, [Machine(Id="pcxt", ...)]
       — Constructs Cpu8086 (CPU.Intel8086) with a RealModeSegmenter
         installed at cpu.State.Translator.
       — Builds the SystemBus with one memory space (flat 1 MB physical)
         and a separate IO port space.
       — Owns the chip instances: I8259, I8253, I8255, I8237A,
         MC6845, UDP765, plus machine-local devices: keyboard
         controller, POST tracker, PC speaker.
       — Wires IRQ lines from chips → I8259 → CPU INTR via the CPU's
         OnInterruptAcknowledge delegate.
       — Default media slots: Disks (floppy), HardDisks, Programs,
         SaveStates, Screenshots.
```

No abstract base. No within-family variants. One class.

## Bus composition — MachineBuilder

Lifted and adapted from `Emulated.Machines/Intel/Generic8086/Generic8086Machine.cs:248-310`:

```csharp
SystemBus bus = new MachineBuilder()
    .WithCpuType(CpuArchitecture.Intel8086)
    .WithPathResolver(filename => Path.Combine(ROMsPath, filename))
    .Memory()
        // Single flat 1 MB physical space; the CPU's RealModeSegmenter
        // routes segmented VAs (CS:IP, DS:offset, etc.) here.
        //
        // PC/XT PC Memory Map (Port-mapped I/O architecture):
        //   0x00000 - 0x9FFFF (640 KB)  — Main RAM
        //   0xA0000 - 0xAFFFF (64 KB)   — EGA/VGA graphics memory (reserved)
        //   0xB0000 - 0xB0FFF (4 KB)    — MDA monochrome text (80×25×2 = 4000 bytes)
        //   0xB8000 - 0xBFFFF (32 KB)   — CGA color text/graphics memory
        //   0xC0000 - 0xC7FFF (32 KB)   — Video BIOS ROM (not implemented yet)
        //   0xD0000 - 0xFFFFF (192 KB)  — System BIOS ROM (glaBIOS load region)
        .Ram(0x00000, 0x9FFFF, "Main RAM 640KB")

        // Video RAM region. useFastPath:false because video writes
        // need to trigger display updates (per feedback_vram_fastpath_shadow:
        // when memory-mapped chip shares space with RAM, RAM MUST be
        // useFastPath:false or it silently swallows chip writes).
        .Ram(0xA0000, 0xBFFFF, "Video RAM (MDA/CGA/EGA/VGA)", useFastPath: false)

        // System BIOS — glaBIOS by default (open-source BIOS).
        // Survey legacy for whether bios8086 byte[] is also kept; if so,
        // expose as a constructor parameter or compile-time toggle.
        .ROM(0xD0000, 0xFFFFF, "System BIOS")
            .LoadArray(Bios.glaBios)

    .IO()
        // x86 uses a separate 64K I/O port space. MachineBuilder.IO()
        // registers chips in the IOPortMapper, NOT the MemoryMapper.
        //   0x0000-0x000F  8237A DMA Controller
        //   0x0020-0x0021  8259 Master PIC (only PIC on PC/XT)
        //   0x0040-0x0043  8253 PIT
        //   0x0060-0x0063  8255 PPI (keyboard/system control)
        //   0x0080         Port 80h POST diagnostic card
        //   0x00A0         NMI control (NOT a Slave PIC on XT!)
        //   0x03B0-0x03BF  MDA display registers (MC6845)
        //   0x03D0-0x03DF  CGA display registers (MC6845 again — verify mirror)
        //   0x03F0-0x03F7  NEC uPD765A FDC
        .Chip(_picMaster)
        .Chip(_ppi)
        .Chip(_dma)
        .Chip(_pit)
            .WithFrequency(1_193_182)   // 8253 PIT: 1.193182 MHz PC/XT standard
        .Chip(_fdc)
        .Chip(_display)
        .Chip(_postTracker)
    .Build();
```

**Notes:**
- The 8086 fast-path BIOS reset vector is at physical `0xFFFF0`
  (CS=0xFFFF, IP=0x0000). The BIOS ROM at 0xD0000-0xFFFFF covers
  that vector with a near jump to the actual entry point.
- **No Slave PIC** on PC/XT — port 0xA0 is NMI control, NOT a
  second 8259. Don't install one even out of misguided completeness.
- The legacy code uses `useFastPath: false` on video RAM specifically
  because the framebuffer chip mirrors and the page-table fast path
  would silently swallow video writes. Replicate exactly.

## CPU wiring

```csharp
// In PcXtMachine.ctor, after BuildBus():
Cpu8086 cpu = new Cpu8086(bus, CpuLevel.Intel8086);

// Install RealModeSegmenter as the translator (Option E).
// RealModeSegmenter ships INSIDE the CPU.Intel8086 package and is
// constructed automatically by the Cpu8086 ctor — the machine doesn't
// touch it. Verify in the CPU brief.

cpu.State.Bus         = bus;
cpu.State.PhysicalBus = bus;
// cpu.State.Translator is already set by Cpu8086 ctor; do NOT
// overwrite from the machine.

// IRQ acknowledge: machine asks PIC for vector when CPU does INTA.
cpu.OnInterruptAcknowledge = () => _picMaster.AcknowledgeInterrupt();

// PIC INTR line drives CPU.IntrPending.
_picMaster.OnInterruptRequest += level =>
{
    // PIC INTR is level-sensitive; set the latch, CPU clears on ack.
    cpu.State.IntrPending = (_picMaster.HasPendingInterrupt());
};
```

**Honest unknown:** verify the `OnInterruptAcknowledge` shape against
the CPU brief's final delegate signature. Per project rule "never
use `event Action`", this should be a typed delegate:
`public delegate byte InterruptAcknowledgeHandler();`.

## Per-chip wiring

### 8259 PIC (Master only — no slave on PC/XT)

- I/O ports: `0x0020-0x0021`
- IRQ inputs (from `PcXtMachine.cs` IRQ Layout comments):

| IRQ | Source | Notes |
|---|---|---|
| 0 | 8253 PIT channel 0 | System timer tick (~18.2 Hz from 1.193 MHz / 65536) |
| 1 | Keyboard controller | Scan code IRQ |
| 2 | (Cascade on AT) / available on XT | Leave unconnected |
| 3 | COM2 | Not in v1 |
| 4 | COM1 | Not in v1 |
| 5 | XT HDC (if installed) / LPT2 | Optional |
| 6 | uPD765 FDC | Floppy completion |
| 7 | LPT1 | Not in v1 |

Wire each chip's IRQ event → `_picMaster.SetIRQ(n, asserted)`.

### 8253 PIT

- I/O ports: `0x0040-0x0043`
- Input clock: 1.193182 MHz (`MachineBuilder.WithFrequency(1_193_182)`)
- Channel 0: ticks IRQ0 (system timer)
- Channel 1: DRAM refresh on real silicon — emulate as no-op, just
  let it count
- Channel 2: gated to PC speaker (driven by 8255 PPI bit) — wire
  via `PCSpeaker` device

### 8255 PPI

- I/O ports: `0x0060-0x0063`
- Port A: keyboard scancode (input from `Generic8086Keyboard`)
- Port B: system control (keyboard clock line bit 6, speaker gate, etc.)
- Port C: DIP switches (memory size, video mode at boot) — set
  defaults per IBM PC/XT BIOS expectations
- The PPI itself stays generic; all IBM PC/XT keyboard reset logic
  lives in `Generic8086Keyboard.cs` per the legacy
  `KeyboardImplementation.md` architecture constraint:

  > **CRITICAL**: The Intel 8255 PPI implementation (I8255PPI.cs)
  > MUST remain clean and generic. All IBM PC/XT-specific keyboard
  > logic belongs in PcXtMachine.cs.

  Preserve this. Subscribe to `_ppi.OnPortBChanged` from the
  machine; track the keyboard clock line; produce 0xAA self-test
  scancode after the 20 ms LOW + 1 ms delay timeout.

### 8237A DMA

- I/O ports: `0x0000-0x000F` (main registers), `0x0080-0x008F`
  (page registers — may overlap with POST port 0x80; verify)
- Channel 2: FDC DMA (used by uPD765 for sector reads)
- Channel 3: HDC DMA (XT hard disk if installed)
- Channels 0/1: refresh / spare

**Decision:** DMA is OPTIONAL for boot-to-glaBIOS-POST. Required for
floppy data transfer (sector reads). If Minix or DOS boot requires
actual sector data, DMA wiring is in scope. If just glaBIOS POST is
the gate, DMA can be a stub. **Lean: include it** — half-broken DMA
is worse than no DMA, and the legacy class already wires it.

### MC6845 CRTC + framebuffer

- I/O ports: `0x03B0-0x03BF` (MDA) and `0x03D0-0x03DF` (CGA — verify)
- The CRTC drives display timing (HSYNC, VSYNC, character row).
- The framebuffer is memory-mapped at `0xB0000` (MDA, 4 KB) and
  `0xB8000` (CGA, 32 KB). These regions are in the RAM space with
  `useFastPath: false`; a small framebuffer chip (one per mode)
  intercepts writes and updates the host display.

**Honest unknown:** MDA/CGA framebuffer renderers as RetroCore chips
do not exist on master. Either:
- (a) Port `Emulated.HW/Motorola/Video/MC6845CRTC/` plus the
  framebuffer renderer from the legacy machine code into
  `Chips.Motorola/Video/MC6845/` and a new
  `Chips.Pc/PcMdaFramebuffer.cs` / `PcCgaFramebuffer.cs`.
- (b) Port only the CRTC chip, leave the framebuffer renderer as
  a machine-local device for v1 (`PcMdaFramebuffer.cs` in this
  package, not in any chip package).
- Lean: **(b)** — the MDA/CGA framebuffer is tightly coupled to PC
  conventions (character ROM, attribute byte layout, blink rate);
  it's not a reusable chip.

### uPD765A FDC

- I/O ports: `0x03F0-0x03F7`
- DMA channel 2
- IRQ 6
- Drive geometry default: 360 KB 5.25" (40 cyl × 2 head × 9 sec ×
  512 byte) — per `pc_xt_minix_hardware_spec.md`
- Mount via `StorageManager.MountFromData(...)` using slot IDs from
  the storage contract `src/docs/storage.md`.

**Honest unknown:** controller ID naming for this machine. Per the
storage memory entry, candidates: `floppy0`, `floppy1`, `fd0`, `fd1`.
Survey the storage contract; legacy uses "FDD0"/"FDD1" in interactive
commands.

### Optional chips (out of v1 scope)

- Intel 8250 UART (COM1/COM2) — not needed for glaBIOS POST or Minix
  boot.
- WD1010 / WD1003 XT HDC — needed for Minix only if running from
  hard disk. Floppy boot works without it.
- NE2000 / NIC — networking is out of v1 scope.
- AdLib / Sound Blaster — sound is out of v1 scope. PC Speaker
  (PIT ch2-gated) is the only audio.

## BIOS handling

The legacy `Emulated.Machines/Intel/Generic8086/ROMChips/Bios.cs`
contains the BIOS as a `byte[]` constant. Lift verbatim into
`Roms/Bios.cs`.

The legacy code has two BIOS images visible in
`PcXtMachine.cs:284-291`:
- `Bios.bios8086` — original / unspecified BIOS
- `Bios.glaBios` — open-source glaBIOS

The active one is `glaBios` (per the `#else` branch). v1 ships
glaBIOS as the default; expose `bios8086` for legacy comparison if
present.

**License check:** verify glaBIOS license terms permit redistribution
inside the package. glaBIOS is GPLv3 — that may conflict with the
package's MIT license. **Stop and ask** before bundling.

If glaBIOS can't be bundled, two options:
- Ship the package without an embedded BIOS; require the user to
  supply a BIOS image file at runtime via `MediaDirectory(Roms)`.
- Use an MIT-compatible alternative (no obvious candidate exists
  for IBM PC/XT — most clean-room BIOSes are GPL).

This is a **must-resolve before commit 1**. See Honest Unknown #2.

## Keyboard implementation

Lift the entire `Generic8086Keyboard.cs` shape from the legacy
`PcXtMachine.cs:195-211` + the `KeyboardImplementation.md`
docstring. Key points:

- **SDL → PC scan code mapping** — a 256-entry lookup table from
  `SDL_Scancode` to IBM PC/XT scan code (per martypc Model F layout
  cited in legacy doc). 
- **Make/break codes** — key DOWN → scan code; key UP → scan code | 0x80.
- **Scan code queue** — 32-entry ring buffer holds pending codes
  until BIOS acknowledges via PPI Port A read.
- **Reset sequence detection** — monitor PPI Port B bit 6
  (keyboard clock); if LOW for ≥ 20 ms then released, wait 1 ms,
  send `0xAA` (self-test passed) via IRQ1.

**Constants** (from martypc + legacy):

```csharp
private const double KB_RESET_THRESHOLD_US = 20000.0;  // 20 ms minimum LOW per IBM PC XT spec
private const double KB_RESET_DELAY_US     = 1000.0;   // 1 ms post-release delay
private const int    KB_QUEUE_SIZE         = 32;       // Ring buffer size (power of 2)
```

The keyboard timer ticks in `PcXtMachine.ClockCycle()` (or
the equivalent scheduled-chip hook — verify which mechanism the
canonical pattern dictates). It should NOT subscribe to
`Cpu_OnClockOut` directly (anti-pattern per
`retrocore-machine-integration` §"Layer 7").

The SDL key event entry points: override
`MachineBase.OnKeyDown(SDLKey)` / `OnKeyUp(SDLKey)` — verify the
actual MachineBase method names; the legacy uses `SDLKeyDown` /
`SDLKeyUp` but the new ecosystem may use a different naming.

## Display (framebuffer renderer)

Per the legacy `ScreenDriver.cs`. The renderer:

1. Reads the 80×25 text buffer from physical `0xB0000` (MDA) or
   `0xB8000` (CGA).
2. Each character is two bytes: ASCII + attribute (foreground +
   background nibble for MDA; full color for CGA).
3. Applies a built-in 8×14 (MDA) or 8×8 (CGA text) character ROM.
4. Outputs to the display surface (1280×400 for default 80×25 MDA
   or 640×200 for CGA — verify what the legacy actually does).

The legacy uses SDL2 directly; the new ecosystem displays through
the machine-integration display abstraction (the
`retrocore-machine-integration` skill covers this). Survey
`src/Core/RetroCore.Machines.Base/src/` for the display
surface API before lifting.

**Honest unknown:** the new display API (host-side vs machine-side
rendering, palette handling, blink timing) — survey at the start of
the port.

## Tests

### Smoke test

```csharp
[TestFixture]
public class PcXtSmokeTests
{
    [Test]
    public void Construction_BuildsBusAndCpuAndChips()
    {
        var machine = new PcXtMachine();
        Assert.That(machine.Bus, Is.Not.Null);
        Assert.That(machine.Cpu, Is.InstanceOf<Cpu8086>());
        Assert.That(machine.Cpu.State.Translator, Is.Not.Null,
            "Cpu8086 must have RealModeSegmenter installed by its ctor");
    }

    [Test]
    public void Reset_LoadsResetVectorFromBios()
    {
        var machine = new PcXtMachine();
        machine.Reset();
        Assert.That(machine.Cpu.State.CS, Is.EqualTo((ushort)0xFFFF),
            "Reset vector CS must be 0xFFFF on 8086");
        Assert.That(machine.Cpu.State.IP, Is.EqualTo((ushort)0x0000),
            "Reset vector IP must be 0x0000 on 8086");
    }
}
```

### Chip unit tests

Per-chip tests for 8259/8253/8255/8237/MC6845/uPD765 live in their
own chip-package test fixtures (Chips.Intel.Tests, etc.), NOT here.
This package only tests **machine-level integration**:

```csharp
[TestFixture]
public class PcXtIoMapTests
{
    [TestCase((ushort)0x0020)] [TestCase((ushort)0x0021)]   // PIC
    [TestCase((ushort)0x0040)] [TestCase((ushort)0x0043)]   // PIT
    [TestCase((ushort)0x0060)] [TestCase((ushort)0x0063)]   // PPI
    [TestCase((ushort)0x0080)]                              // POST port
    [TestCase((ushort)0x03F0)] [TestCase((ushort)0x03F5)]   // FDC
    public void EveryDocumentedPort_RespondsViaSomeChip(ushort port)
    {
        var machine = new PcXtMachine();
        // Should not throw / return sentinel "no device" value.
        byte b = machine.Bus.ReadIO(port);
        // Any chip-defined response is OK; we just check the port is mapped.
    }
}
```

### Boot regression gate

The headline gate. Verify the LEGACY actually does this before
writing — see Honest Unknown #1:

```csharp
[TestFixture]
public class PcXtBootRegressionTests
{
    [Test]
    [Timeout(60_000)]
    public void GlaBios_Boot_ReachesPostComplete()
    {
        var machine = new PcXtMachine();
        machine.Reset();

        // POST tracker observes port 0x80 writes. glaBIOS POST writes
        // a sequence of codes; reaching code 0x00 (or the documented
        // "POST complete" code — verify against glaBIOS source) is
        // success.
        const byte PostCompleteCode = 0x00;  // VERIFY against glaBIOS POST table
        bool reached = false;

        machine.PostTracker.OnCodeWritten += code =>
        {
            if (code == PostCompleteCode) reached = true;
        };

        for (int i = 0; i < 100_000_000 && !reached; i++)
        {
            machine.Cpu.ExecuteOne();
        }
        Assert.That(reached, Is.True,
            "glaBIOS POST must complete within 100 M instructions");
    }

    [Test]
    [Timeout(120_000)]
    [Ignore("Pending Minix 1.x floppy image — supply via MediaDirectory(Disks).")]
    public void Minix_Boot_ReachesShellPrompt()
    {
        var machine = new PcXtMachine();
        machine.MountFloppy(0, TestData.Minix1xFloppy());
        machine.Reset();

        // Trace the console output buffer; look for "# " or "login:".
        // ...
    }
}
```

### What you MUST NOT add as tests

- Tests that pin DOS userland behaviour — out of scope.
- Tests that depend on the Avalonia / SDL2 host beyond what
  `MachineBase` already exposes for headless test mode.
- Tests that exercise NIC / sound / COM port — none of those are in
  v1.
- Tests that re-cover chip-internal behaviour (PIC priority, PIT
  count-down accuracy) — those belong in chip-package fixtures.

## Per-machine perf gate

Mirror Sun-3 / Sun-4c per-machine perf gate shape:

```csharp
[TestFixture]
public class PcXtPerfTests
{
    [Test]
    public void Perf_GlaBiosBootInnerLoop_MeetsFloorAndRecordsHistory()
    {
        var machine = new PcXtMachine();
        machine.Reset();

        // Warm-up: execute 1 M instructions of POST.
        for (int i = 0; i < 1_000_000; i++) machine.Cpu.ExecuteOne();

        // Measure next 1 M.
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < 1_000_000; i++) machine.Cpu.ExecuteOne();
        sw.Stop();

        double ips = 1_000_000.0 / sw.Elapsed.TotalSeconds;
        Assert.That(ips, Is.GreaterThan(1_000_000.0),
            "PC/XT machine floor: > 1 M instr/sec on glaBIOS POST loop");

        PerfHistory.Append(
            package: "RetroCore.Machines.PCXT",
            scenario: "GlaBiosPostLoop",
            instructions: 1_000_000,
            seconds: sw.Elapsed.TotalSeconds);
    }
}
```

Records to `src/Machines/IbmPc/RetroCore.Machines.PCXT/perf/perf-history.jsonl`.

## What you can defer

These are explicitly NOT in scope for v1:

- **Sound** beyond PC Speaker stub. AdLib (Yamaha YM3812), Sound
  Blaster (DSP + DMA), Roland MT-32 — all out of v1.
- **Serial ports** (Intel 8250 UART). COM1/COM2 don't ship in v1.
- **Hard disk controller** (WD1010 / WD1003 / XT-IDE). Minix can
  run from floppy; HDC is a follow-up.
- **Networking** (NE2000, WD8003, NIC). Out of scope.
- **EGA / VGA** display modes. MDA + CGA cover Minix and DOS text;
  graphics-mode DOS games are out of v1.
- **Mouse** (serial or PS/2 — PS/2 didn't exist on PC/XT anyway).
- **Real-time clock** (MC146818). PC/XT didn't have one as standard;
  AT did. Out of v1.
- **80186 / 80286 / 80386 instructions** — gated by the CPU package
  scope decision (see CPU brief). v1 is 8086-only.

## What you MUST NOT defer

- **8259 PIC + IRQ wiring** for IRQ0 (timer) and IRQ1 (keyboard).
  Without these, BIOS POST never completes.
- **8253 PIT channel 0** driving IRQ0. Without it, the BIOS tick
  count stays at zero, and timeout-based POST checks hang.
- **8255 PPI port reads/writes** for keyboard scancode and the
  keyboard-reset clock-line dance. Without it, glaBIOS keyboard
  test (POST 0x01) hangs forever.
- **Video text mode** (CGA at 0xB8000 OR MDA at 0xB0000 — either,
  not necessarily both). Without it, you can't see what's on screen
  and can't visually verify boot.
- **Keyboard scan code path** end-to-end (host key event → mapper
  → PPI port A → IRQ1 → INT 9h → BIOS keyboard buffer).
- **uPD765 FDC** for floppy boot. Without it, INT 13h disk reads
  return error and BIOS boot fails.
- **BIOS ROM** — at minimum glaBIOS or a verified replacement. INT
  10h (video), INT 13h (disk), INT 16h (keyboard), INT 19h (boot)
  must all return something sensible.

## Honest unknowns to flag before committing

1. **What does the legacy actually reach?** The legacy
   `PcXtMachine` has extensive POST-debugging infrastructure
   suggesting glaBIOS POST is at-best partially working. Run the
   legacy emulator first; observe how far it gets. Suggested smoke
   commands per legacy docstring:
   ```
   > 8086
   > ATTACH FDD0 E:\path\to\minix.img
   > EMU
   ```
   Document the actual milestone (POST code reached, BIOS messages
   printed, "Booting from floppy..." reached, kernel loader reached,
   shell prompt reached) before committing the regression test.
   Without this, the boot test gate is fictional.

2. **glaBIOS license bundling.** glaBIOS is GPLv3. The
   RetroCoreLabs packages are MIT. Bundling GPL inside MIT is
   a license conflict. Resolutions:
   - Ship without embedded BIOS; require user to supply file.
   - Verify glaBIOS exception clauses (some "BIOS exception"
     wording exists for some GPL BIOSes — check glaBIOS COPYING).
   - Use a permissively-licensed alternative (none obvious).
   - Stop and ask the user.

3. **`ISystemBus.ReadIO` / `WriteIO` API name.** Same unknown as
   in the CPU brief — survey
   `src/Core/RetroCore.Abstractions/src/Bus/ISystemBus.cs`
   for the actual I/O port method names. If absent, port needs
   coordinated extension (CPU + bus + machine).

4. **Whether the canonical machine-integration pattern places
   "scheduled chips" via `MachineBuilder.RegisterScheduledChip` or
   via per-chip ctor flags.** Read the
   `retrocore-machine-integration` skill at the start; do not
   guess. The legacy code uses `Cpu_OnClockOut` (anti-pattern in
   the new ecosystem).

5. **MDA vs CGA default on first boot.** The legacy installs both
   memory regions and lets the BIOS pick. Verify glaBIOS's
   equipment-byte default selects MDA or CGA; the PPI Port C DIP
   switches encode it. Set defaults to match what glaBIOS expects.

6. **Storage controller IDs.** Per the storage contract:
   - Candidates: `floppy0`, `floppy1`, `fdd0`, `fdd1`, `fd0`, `fd1`.
   - Hard disk (if added later): `hdd0`, `winchester0`, `hd0`.
   - Pick consistent with `src/docs/storage.md`.

7. **Whether the `MachineDescription` legacy attribute maps to the
   new `[Machine]` attribute cleanly.** Per `feedback_extend_machine_attribute`,
   extend the existing `[Machine]` attribute (in
   `Emulation.Abstractions`) for new fields rather than introducing
   a parallel `[MachineDescriptor]`. Legacy `MachineDescription`
   fields (FolderName, WindowTitle, ScreenWidth, etc.) map to
   `[Machine]` properties; verify exact names before lifting.

8. **POST port 0x80 collision with DMA page registers.** The 8237A
   page registers live at `0x0080-0x008F`. POST card also writes to
   `0x80`. Real hardware: DMA page register 0 IS port 0x80
   (same address). The legacy machine separates them as different
   chip instances at the same port; verify the bus dispatch handles
   "two chips at one port" correctly (it might not, in which case
   the POST tracker must subscribe to DMA writes instead).

9. **MC6845 ports `0x03B0-0x03BF` (MDA) vs `0x03D0-0x03DF` (CGA).**
   The legacy installs ONE `MC6845_CRTC(0x03B0, 0x10, "MDA/CGA")`
   covering MDA only. CGA's parallel port range is NOT installed.
   Either CGA mode doesn't actually work in legacy, or there's a
   second CRTC instance not shown in the snippet above. Verify and
   document.

10. **Whether the PC/XT was always intended to boot Minix or
    DOS or both.** The TODO says Minix; the legacy docstring focuses
    on DOS-from-floppy interactive workflow. Either is fine as a
    boot gate — pick one, document it, ship it.

## Stop and ask

Do not guess. Stop and ask when:

- glaBIOS license bundling decision (Honest Unknown #2). This is
  blocking commit 1.
- The legacy's actual boot milestone (Honest Unknown #1) is
  unclear after 30 minutes of investigation.
- Any Intel chip (8259, 8253, 8255, 8237) or the MC6845 CRTC or
  uPD765 FDC is still missing from `Chips.*` on master at the time
  you start. These chip ports are their OWN scope; coordinate.
- You find yourself wanting to subclass `ISystemBus` to handle
  port-mapped I/O. The answer is always "use the canonical pattern;
  if the canonical pattern is missing a verb, extend the interface."
- The user asks to widen scope to AT-class hardware (Slave PIC,
  80286, 24-bit address) — that becomes its own `PcAtMachine` in a
  separate package, not a variant of this one.
- The user asks for sound / networking / hard disk in v1. Push back;
  document as follow-up.

## Commit cadence

Strict ordering — chip prereqs first, then machine integration.

**Phase 0 — chip prereqs (separate packages, may already be in flight
by other agents):**

0a. Port `I8259` from `Emulated.HW/Intel/PIC/I8259.cs` into
    `Chips.Intel`. Full chip-package tests.
0b. Port `I8253` from `Emulated.HW/Intel/PIT/I8253.cs` into
    `Chips.Intel`. Full chip-package tests.
0c. Port `I8255PPI` from `Emulated.HW/Intel/PPI/I8255/` into
    `Chips.Intel`. Full chip-package tests.
0d. Port `I8237A` from `Emulated.HW/Intel/DMA/I8237A.cs` into
    `Chips.Intel`. Full chip-package tests.
0e. Port `MC6845_CRTC` from `Emulated.HW/Motorola/Video/MC6845CRTC/`
    into `Chips.Motorola/Video/MC6845/`. Full chip-package tests.
0f. Port `UDP765FDC` from `Emulated.HW/NEC/Floppy/` into either
    `Chips.Nec` (new package) or `Chips.Intel` (less accurate).
    Full chip-package tests.

Each of 0a–0f is its own briefing if not already covered; stop and
ask if the agent can't find an existing chip brief.

**Phase 1 — this package (after Phase 0 complete):**

1. Package scaffolding (csproj, README, sln) — empty package builds.
2. `Bios.cs` lifted from legacy `ROMChips/Bios.cs` + license
   resolution (Honest Unknown #2).
3. `PcXtMachine.cs` shell — ctor builds bus + CPU + chips
   via MachineBuilder, no IRQ wiring yet. Smoke tests (construction,
   reset, CS=0xFFFF / IP=0x0000).
4. IRQ wiring — chip IRQ events → PIC SetIRQ → CPU INTR
   acknowledgement. Test that timer / keyboard IRQs reach the CPU.
5. `Generic8086Keyboard.cs` — SDL→PC mapping, scan code queue,
   reset sequence. Keyboard test fixture.
6. `PostCodeTracker.cs` + `PCSpeaker.cs` — machine-local devices.
7. Display wiring — MDA framebuffer at 0xB0000 + CRTC port
   registration. Visual smoke test (manual: glaBIOS prints "GLABIOS"
   banner).
8. FDC mount path — `MountFloppy(slot, byte[] image)`. Floppy
   boot smoke test (reaches INT 13h read sector loop).
9. Boot regression gate — glaBIOS POST completes (Honest Unknown
   #1: verify reachable milestone first).
10. (Optional) Minix or DOS boot to prompt — `[Ignore]`'d if floppy
    image not bundled.
11. Per-machine perf gate.
12. README + CHANGELOG + PORT-STATUS.md row update.

Status update after each commit — one-paragraph summary in the chat.
Don't push to remote without explicit user authorization.

## Final deliverable

When you've completed the scope above:

1. Table of commits with SHAs and one-line subjects.
2. Test count across new fixtures (smoke + keyboard + IO map + boot
   + perf).
3. glaBIOS POST result — last POST code reached, pass/fail.
4. Minix or DOS boot result if floppy image available (pass /
   ignored / failed-and-documented).
5. Perf gate measurement on the glaBIOS POST inner loop.
6. License-resolution decision for glaBIOS.
7. Honest list of unknowns / blockers encountered.
8. Recommended next package — likely either the optional XT HDC
   (WD1010), or a follow-up `PcAtMachine` package, or sound
   (AdLib in `Chips.Yamaha`).

## Cross-references

- **Companion CPU brief**: `DOCS/Architecture/intel8086-cpu-port-briefing.md`
- **Variant-pattern reference**: `DOCS/Architecture/sun3-machine-port-briefing.md`
  §"Layer 6 — Variant pattern" (PC/XT uses single-variant case
  — no enum needed).
- **Single-variant pattern reference**: `DOCS/Architecture/sun4c-machine-port-briefing.md`
  (Sun-4c uses configId variants; PC/XT doesn't — same `[Machine]`
  attribute shape minus the configId).
- **Legacy machine**:
  - `Emulated.Machines/Intel/Generic8086/Generic8086Machine.cs`
    (~1000+ lines, full implementation).
  - `Emulated.Machines/Intel/Generic8086/ScreenDriver.cs`
    (framebuffer renderer reference).
  - `Emulated.Machines/Intel/Generic8086/KeyboardImplementation.md`
    (keyboard architecture constraints).
  - `Emulated.Machines/Intel/Generic8086/PortList.txt` (port map).
  - `Emulated.Machines/Intel/Generic8086/pc_xt_minix_hardware_spec.md`
    (Minix hardware requirements).
  - `Emulated.Machines/Intel/Generic8086/Doc/8086_Emulator_Minimal_PC_Platform_Plan.md`.
  - `Emulated.Machines/Intel/Generic8086/ROMChips/Bios.cs`
    (BIOS byte arrays).
- **Legacy chip sources**:
  - `Emulated.HW/Intel/PIC/I8259.cs`
  - `Emulated.HW/Intel/PIT/I8253.cs`
  - `Emulated.HW/Intel/PPI/I8255/` (folder)
  - `Emulated.HW/Intel/DMA/I8237A.cs`
  - `Emulated.HW/Intel/Diagnostics/PostCodeTracker.cs`
  - `Emulated.HW/Intel/Sound/PCSpeaker.cs`
  - `Emulated.HW/Motorola/Video/MC6845CRTC/` (folder)
  - `Emulated.HW/NEC/Floppy/` (uPD765A)
- **External reference**:
  - MAME `src/mame/ibmpc/pc.cpp` and `src/mame/ibmpc/pcxt.cpp` —
    cross-reference for behaviour.
  - MAME `src/devices/machine/pic8259.cpp`, `pit8253.cpp`,
    `i8255.cpp`, `am9517a.cpp`, `upd765.cpp`,
    `src/devices/video/mc6845.cpp`.
  - glaBIOS source: <https://github.com/640-KB/GLaBIOS>.
  - 8086tiny, MartyPC, Fake8086 — alternative emulators for behaviour
    cross-check.
- **Skills**: `retrocore-machine-integration`, `retrocore-csharp`,
  `retrocore-cpu-mmu`, `retrocore-debugger-spaces`.
- **Memory entries**: `feedback_never_subclass_isystembus`,
  `feedback_use_machinebuilder_for_all_machines`,
  `feedback_never_change_unit_tests`,
  `feedback_preserve_comments_on_migration`,
  `feedback_vram_fastpath_shadow`,
  `feedback_extend_machine_attribute`,
  `feedback_analyse_reuse_before_coding`,
  `nuget_machine_file_drop`,
  `feedback_clockspeed_zero_realtime_paced`.
