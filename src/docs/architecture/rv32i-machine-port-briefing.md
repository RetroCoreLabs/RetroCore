# RISC-V RV32I Reference Machine — LLM Briefing

Self-contained brief for porting a minimal RISC-V **RV32I** reference
machine from `Emulated.Machines/RiscV/RV32I/` into
`src/Machines/Generic/RetroCore.Machines.RiscV/`. Read this end-to-
end before writing any code. The companion skills cited inline are
authoritative — when this brief disagrees with a skill, the skill
wins.

> **Status when this brief was written (2026-05-17):**
> - **BLOCKED on `RetroCore.CPU.RiscV`.** That CPU
>   package is not yet on master (see `src/PORT-STATUS.md`
>   Wave 2). This brief is writeable now, but the porting agent
>   MUST wait until the CPU port completes its 8-point completion
>   checklist before scaffolding the machine.
> - Legacy machine: `Emulated.Machines/RiscV/RV32I/MachineRiscV.cs`
>   (class name `GenericRiscV`) and `MemoryRiscV.cs`. The legacy
>   uses `SystemBusAdapter` and a hand-rolled
>   `MachineMemory`-derived class — neither carries over per the
>   canonical pattern.
> - Legacy memory map (lifted from `MachineRiscV.cs:21-31`,
>   "QEMU virt-compatible"):
>
>   | Address | Device | Size |
>   |---|---|---|
>   | `0x02000000-0x0200BFFF` | CLINT (timer + IPI) | 48 KB |
>   | `0x0C000000-0x0FFFFFFF` | PLIC (interrupt ctrl) | 64 MB |
>   | `0x10000000-0x10000007` | UART0 (16550-compatible) | 8 B |
>   | `0x10001000-0x10001FFF` | VirtIO Block | 4 KB |
>   | `0x80000000+`           | RAM (Linux) | configurable |
>   | `0x00000000+`           | RAM (test programs) | 1 MB |
>
> - Scope decision for v1: **minimal reference machine**. Like
>   `Machines.Generic8080` is to CPU.Intel8080 — RAM, ROM, ONE
>   UART, optional CLINT for timer interrupts. PLIC and VirtIO are
>   v2. The regression gate is "a hello.s RV32I program prints
>   over the UART".

## Hard rules — non-negotiable (8)

1. **Use canonical `SystemBus` + `MachineBuilder` everywhere.** No
   `MyMemory : ISystemBus`. No `SystemBusAdapter`. Per memory
   `feedback_use_machinebuilder_for_all_machines` and
   `feedback_never_subclass_isystembus`. The legacy
   `GenericRiscV` uses `SystemBusAdapter(mem)` at
   `MachineRiscV.cs:66` — that is exactly what must NOT carry
   over.
2. **`hello.s` over UART is the regression gate.** A short RV32I
   assembly program that writes the bytes `H, e, l, l, o, \n` to
   the UART transmit register and halts via `ebreak` (or jumps to
   self) must run end-to-end under the machine's smoke test and
   produce exactly `Hello\n` on the connected sink. The test
   compares byte-for-byte. This is the analogue of the
   `Cpm80Runner` "Zork prints first banner line" gate for the
   CP/M-80 machine.
3. **Preserve every comment verbatim when lifting code.** The
   memory-map comment block at `MachineRiscV.cs:21-31` and the
   per-program annotations at `MachineRiscV.cs:218-499` stay.
4. **No LINQ, no `foreach`, no closures on hot paths, no
   `Microsoft.Extensions.Logging`.** Use
   `RetroCore.Common.Logger`.
5. **No Claude / AI attribution in git commits.** Per project
   `CLAUDE.md`, this is ABSOLUTE and NON-NEGOTIABLE.
6. **Never modify existing CPU tests** (or any other test) to
   make this code compile (memory
   `feedback_never_change_unit_tests`). If a test would fail, the
   new code is wrong.
7. **`[Machine]` attribute decorates the single sealed class.**
   Per `retrocore-machine-integration` §"Layer 1". One entry in
   the host catalogue, no variants in v1 (no configId).
8. **Use PowerShell on Windows for builds** — never bare bash
   with `cd /d`.

## Skills required reading (read in this order)

- `retrocore-machine-integration` — canonical machine pattern,
  `[Machine]` attribute, debugger wiring, MachineBuilder fluent
  API, scheduler / chip ticking, storage, display surfaces. The
  one-class pattern this brief uses is §"Layer 1".
- `retrocore-cpu-mmu` — even though v1 has no MMU, the machine
  brief documents the empty-translator wiring so a future Sv32
  machine can drop in. Read §"What machines that don't yet have
  an MMU should still do".
- `retrocore-csharp` — coding standards, member ordering, naming,
  performance prohibitions.
- `retrocore-debugger-spaces` — DAP wire protocol. RV32I v1 has
  one address space (no MMU, no privilege filtering on
  watchpoints in user-visible debug); the default
  `IWatchpointManager` suffices.
- `retrocore-cpu-test` — for the smoke / boot test pattern (the
  per-instruction tests live in the CPU package, not here).

## Variant scope — exactly one

v1 ships **one** machine. No configId. No within-family variants.
This is deliberately the minimum viable host for an RV32I program
+ UART. Hosts that want richer machines (Linux-on-RV32, the QEMU
virt full bus) wait for v2, which gets PLIC + Sv32 MMU + supervisor
mode + VirtIO and may justify a `[Machine(Id="rv32i-virt", ...)]`
sibling class.

If the user asks for a Linux-capable machine, refuse politely and
point them at the v2 roadmap in `src/PORT-STATUS.md` Wave 2.

## Package layout

```
src/Machines/Generic/RetroCore.Machines.RiscV/
  RetroCore.Machines.RiscV.sln
  Directory.Build.props
  global.json
  nuget.config
  src/
    RetroCore.Machines.RiscV.csproj
    docs/README.md
    RV32IRefMachine.cs           ← sealed, [Machine(Id="rv32i-ref")]
                                   The single class — RAM + ROM + UART + optional CLINT.
    Chips/
      RV32IUart.cs               ← ChipBase + IIODevice, tiny 16550-subset (8 byte regs).
                                   Probably the only chip we ship here — it doesn't
                                   warrant a separate Chips.RiscV package yet.
      RV32IClint.cs              ← ChipBase + IIODevice, CLINT (mtime + mtimecmp +
                                   msip). Optional in v1; gated by ctor flag.
                                   Survey legacy Emulated.HW/RISC/CPU/RISC-V/RiscVClint.cs
                                   first — likely just lift the field shape.
    Roms/
      HelloUartRom.cs            ← embedded byte[] of the hello.s assembly,
                                   used as the boot image by the regression test
                                   and as the default boot image for the host UI.
  tests/
    RetroCore.Machines.RiscV.Tests.csproj
    RV32IRefMachineTests.cs           ← construction / smoke
    RV32IRefMachineHelloBootTests.cs  ← the regression gate
    RV32IRefMachinePerfTests.cs       ← per-machine 1M-instr perf gate
    Chips/
      RV32IUartTests.cs
      RV32IClintTests.cs
  perf/
    perf-history.jsonl
```

> **Honest unknown:** the brief says "probably the only chip we
> ship here". If the user wants a separate `Chips.RiscV` package
> for the UART / CLINT / PLIC so they can be reused by the v2
> Linux machine and by a future BBC-Micro-style RV32 deriv, that
> is a reasonable alternate scoping. **Ask the user** before
> deciding. The v1 default is "chips bundled inside the machine
> package", same as how `Machines.Generic8080` bundles its tiny
> console-UART rather than spinning up `Chips.Intel`.

## Class hierarchy

```
MachineBase                                    (existing, Machines.Base)
 └── RV32IRefMachine            sealed,
                                [Machine(Id="rv32i-ref", DisplayName="RV32I Reference")]
       — Single class. No abstract base, no variants.
       — Composes:
           • Cpu = new CpuRiscV(bus, CpuLevel.RV32I_MAFD_None)
           • RAM (default 1 MB at 0x00000000)
           • ROM region pre-loaded with HelloUartRom (or user-supplied)
           • UART at 0x10000000 (8 byte regs)
           • CLINT at 0x02000000 (optional ctor flag, default true)
       — Cpu.State.Translator = null  (no MMU in v1)
       — Cpu.State.PhysicalBus = bus  (set anyway so v2 Sv32 plug-in works)
```

One `[Machine]`-decorated class because:

- No silicon variants to express.
- No competing memory maps in scope (the QEMU virt subset is the
  only target).
- A future Linux-capable machine will be a separate
  `[Machine(Id="rv32i-virt", ...)]` class because architecture
  genuinely differs (MMU, supervisor mode, PLIC, SBI).

## Bus composition — MachineBuilder

```csharp
using RetroCore.Abstractions;
using RetroCore.Common;
using RetroCore.CPU.RiscV;
using RetroCore.Machines.Base;
using RetroCore.SystemBus;

namespace RetroCore.Machines.RiscV;

[Machine(
    Id          = "rv32i-ref",
    DisplayName = "RV32I Reference",
    FolderName  = "RV32I",
    WindowTitle = "RV32I Reference Machine",
    Description = "Minimal RISC-V RV32I reference machine: RAM + ROM + 16550 UART + CLINT. Boots simple bare-metal programs and prints over the UART. No MMU (Option E surface present for future Sv32 plug-in).",
    Family      = "RISC-V",
    Vendor      = "RetroCore Labs",
    ScreenWidth = 0, ScreenHeight = 0,   // headless / UART-only
    XFactor     = 1, YFactor     = 1,
    Tags        = new[] { "riscv", "rv32i", "reference", "uart" })]
[MediaDirectory(MachineMediaType.Programs, "Programs", "RV32I program images (raw binary)")]
[MediaDirectory(MachineMediaType.Roms,     "Roms",     "Boot ROM images")]
public sealed class RV32IRefMachine : MachineBase
{
    private const uint RamBase    = 0x00000000;
    private const uint RamSize    = 0x00100000;  // 1 MB
    private const uint ClintBase  = 0x02000000;
    private const uint ClintSize  = 0x0000C000;
    private const uint UartBase   = 0x10000000;
    private const uint UartSize   = 0x00000008;

    private readonly RV32IUart  _uart;
    private readonly RV32IClint? _clint;
    private readonly CpuRiscV    _cpu;
    private readonly SystemBus  _bus;

    /// <summary>Default ctor — 1 MB RAM, CLINT enabled, no boot ROM (host loads program via TryLoadFile or via the smoke-test path).</summary>
    public RV32IRefMachine() : this(includeClint: true, bootRom: null) { }

    public RV32IRefMachine(bool includeClint, byte[]? bootRom)
    {
        _uart  = new RV32IUart(UartBase);
        _clint = includeClint ? new RV32IClint(ClintBase) : null;

        MachineBuilder b = new MachineBuilder()
            .WithCpuType(CpuArchitecture.RISCV32);

        var memBuilder = b.Memory()
            .Ram(RamBase, RamBase + RamSize - 1, "Main RAM")
            .Chip(_uart, "UART0");

        if (_clint != null) memBuilder = memBuilder.Chip(_clint, "CLINT");

        if (bootRom != null && bootRom.Length > 0)
        {
            // Boot ROMs in this minimal machine load directly into RAM at 0;
            // RV32I has no architectural ROM region. The boot test does the
            // same thing.
            memBuilder.LoadArray(RamBase, bootRom);
        }

        _bus = memBuilder.Build();

        _cpu = new CpuRiscV(_bus, CpuLevel.RV32I_MAFD_None);
        _cpu.State.PhysicalBus = _bus;   // Option E surface ready for v2 Sv32 plug-in
        _cpu.State.Translator  = null;   // no MMU in v1
        Cpu = _cpu;
        Bus = _bus;

        // Wire CLINT timer interrupt back into the CPU's mip register.
        if (_clint != null)
            _clint.MtipChanged += pending =>
                _cpu.State.Csrs.SetBit(CSRFile.MIP, CSRFile.MIP_MTIP, pending);

        // Wire UART transmit to the connected character sink (host fills this
        // in via ConnectionManager — see machine integration skill §Layer 4).
        _uart.OnTransmit = b => OnUartByteTransmitted?.Invoke(b);
    }

    /// <summary>Raised when the UART transmits a byte. The host UI or the boot test subscribes.</summary>
    public event System.Action<byte>? OnUartByteTransmitted;

    public CpuRiscV CpuTyped => _cpu;
    public RV32IUart Uart => _uart;
    public RV32IClint? Clint => _clint;

    public override void Reset()
    {
        base.Reset();
        _uart.Reset();
        _clint?.Reset();
        _cpu.Reset();
    }

    /// <summary>Drag-and-drop / `kb.load` support per nuget_machine_file_drop.md.
    /// Treats any file as a raw RV32I binary loaded at <see cref="RamBase"/>.
    /// </summary>
    public override bool TryLoadFile(string filePath)
    {
        if (string.IsNullOrEmpty(filePath)) return false;
        byte[] bytes = System.IO.File.ReadAllBytes(filePath);
        for (int i = 0; i < bytes.Length; i++) _bus.WritePhysical(RamBase + (uint)i, 0, bytes[i]);
        _cpu.Reset();
        _cpu.State.PC = RamBase;
        return true;
    }
}
```

Notes:

- **`CpuArchitecture.RISCV32`** — verify that enum value exists in
  `RetroCore.Abstractions`. If not, add it as part
  of the CPU port (it logically belongs there). Honest unknown
  flagged below.
- **CLINT MTIP wiring.** The CLINT raises the timer interrupt by
  setting `mip.MTIP`; the CPU samples `mip & mie` at instruction
  boundaries. The chip publishes a delegate-typed event
  `MtipChanged` so the machine wires it via lambda to the
  CPU's CSR file. Per project `CLAUDE.md`, "never use `event
  Action`" — declare a named delegate `delegate void
  MtipChangedHandler(bool pending);` instead. The snippet above
  is shorthand; the real chip MUST use a named delegate.
- **No MMU in v1.** `Translator = null` keeps the CPU's
  `MemoryAccess.cs` on the flat-bus fast path. `PhysicalBus` is
  still set so the v2 Sv32 plug-in works without touching the
  machine ctor.
- **No display.** Per the `[Machine]` attribute, `ScreenWidth =
  ScreenHeight = 0` declares headless. The host CLI overlay
  surfaces UART output as text. Per
  `feedback_zero_alloc_hot_path`, the UART transmit path must not
  allocate per byte; wire to a pre-cached `Action<byte>`
  delegate.

## CPU wiring

```csharp
_cpu = new CpuRiscV(_bus, CpuLevel.RV32I_MAFD_None);
_cpu.State.PhysicalBus = _bus;
_cpu.State.Translator  = null;       // v1: no MMU
_cpu.Reset();
_cpu.State.PC = RamBase;             // boot at RAM base (no ROM region in v1)
```

Per the CPU brief, `CpuRiscV` defaults `PrivMode = 3` (machine
mode) in `Reset()`. v1 stays in M-mode the entire time. No
supervisor / user mode transitions.

Per `retrocore-machine-integration` §"Layer 7", **do NOT** add a
`Cpu_OnClockOut` handler that manually ticks the UART or CLINT.
The `MachineBuilder.RegisterScheduledChip` path drives both
automatically via `DeviceScheduler`. The UART transmit register
write is the only direct CPU→chip path; that goes through
`SystemBus` and is already wired by the bus `Chip(_uart, ...)`
registration.

## Per-chip wiring

### RV32IUart (8 bytes, ~16550-subset)

Live in `Chips/RV32IUart.cs`. Minimal register map sufficient for
`hello.s`:

| Offset | Reg | Direction | Purpose |
|---|---|---|---|
| 0 | THR / RBR | W / R | Transmit holding / receive buffer |
| 5 | LSR       | R     | Line status — bit 5 (THRE, transmit holding empty) always 1; bit 0 (DR, data ready) reflects host input queue |

The other registers (IER 1, IIR/FCR 2, LCR 3, MCR 4, MSR 6, SCR 7)
return 0 on read and ignore writes in v1. That's exactly the
minimum to run the canonical `hello.s` program below:

```
li t0, 0x10000000   ; UART base
li t1, 'H'          ; sb t1, 0(t0)
li t1, 'e'          ; ...
...
ebreak              ; halt
```

The legacy `RiscVUart.cs` is fuller (FIFO + IRQ). Lift only what
the hello-test needs in v1; the full 16550 is its own follow-up.

Chip skeleton:

```csharp
public sealed class RV32IUart : ChipBase, IIODevice
{
    public delegate void UartByteHandler(byte value);
    public UartByteHandler? OnTransmit;

    private readonly uint _base;

    public RV32IUart(uint baseAddress)
    {
        _base = baseAddress;
        BaseAddress = baseAddress;
        Size        = 8;
    }

    public byte ReadByte(uint address)
    {
        uint offset = address - _base;
        switch (offset)
        {
            case 5: return 0b0010_0000;   // LSR: THRE always set; DR=0 (no input wired yet)
            default: return 0;
        }
    }

    public void WriteByte(uint address, byte value)
    {
        uint offset = address - _base;
        if (offset == 0) OnTransmit?.Invoke(value);
        // other writes ignored
    }

    // ReadHalf / ReadWord delegate to ReadByte for misaligned-aware accesses;
    // since our register layout is byte-only, sub-byte/super-byte accesses
    // just read the addressed byte and zero-extend.

    public override void Reset() { /* stateless in v1 */ }
}
```

`IIODevice` (or equivalent — verify exact interface on master) is
the bus-chip contract. `ChipBase` provides the scheduler hook.

### RV32IClint (optional, default on)

Three registers per hart (single hart in v1):

| Offset | Reg | Width | Purpose |
|---|---|---|---|
| `0x0000` | MSIP[0]    | 32-bit | Machine software interrupt pending (bit 0); writing 1 sets, 0 clears |
| `0x4000` | MTIMECMP[0]| 64-bit | Timer compare; MTIP fires when MTIME >= MTIMECMP |
| `0xBFF8` | MTIME      | 64-bit | Free-running 64-bit cycle counter (we increment per scheduler tick) |

Wire `MtipChanged(bool pending)` via a named delegate (project
rule: no `event Action`):

```csharp
public delegate void MtipChangedHandler(bool pending);
public event MtipChangedHandler? MtipChanged;
```

The CPU's CSR file gets a `SetBit(csrAddr, bitMask, value)` helper
so the chip raise + clear path is allocation-free.

If the user doesn't need a timer, pass `includeClint: false` to
the machine ctor — the chip simply isn't registered on the bus.

## Storage

None in v1. The Wave-1 reference machine is RAM-only — boot images
arrive via:

1. The `bootRom` ctor parameter (programmatic).
2. `TryLoadFile` (drag-drop / CLI `kb.load`), per memory
   `nuget_machine_file_drop`.
3. Direct test wiring (`_bus.WritePhysical(...)` in the smoke
   test).

VirtIO block + SD-card are v2 deferred — they don't belong in a
"reference" machine and require the supervisor-mode stack to be
useful anyway.

## Display / keyboard / sound

None. The machine is headless; the UART is the only I/O surface.
Host CLI presents the UART byte stream as text via
`ConnectionManager` (memory entry, in this session's CLAUDE.md
preamble).

## Tests required

### Construction smoke

```csharp
[TestFixture]
public class RV32IRefMachineTests
{
    [Test]
    public void Construction_DefaultCtor_BuildsBusAndCpuAndUart()
    {
        RV32IRefMachine m = new RV32IRefMachine();
        Assert.That(m.Bus, Is.Not.Null);
        Assert.That(m.Cpu, Is.Not.Null);
        Assert.That(m.Uart, Is.Not.Null);
        Assert.That(m.Clint, Is.Not.Null,         "default ctor enables CLINT");
        Assert.That(m.CpuTyped.State.Translator, Is.Null,
            "v1 has no MMU; Translator must be null");
        Assert.That(m.CpuTyped.State.PhysicalBus, Is.SameAs(m.Bus),
            "Option E PhysicalBus must be set even with no MMU so the v2 Sv32 plug-in drops in");
    }

    [Test]
    public void Construction_WithoutClint_OmitsChip()
    {
        RV32IRefMachine m = new RV32IRefMachine(includeClint: false, bootRom: null);
        Assert.That(m.Clint, Is.Null);
    }

    [Test]
    public void Reset_ResetsCpuToRamBaseAndMachineMode()
    {
        RV32IRefMachine m = new RV32IRefMachine();
        m.Reset();
        Assert.That(m.CpuTyped.State.PC, Is.EqualTo(0u));
        Assert.That(m.CpuTyped.State.PrivMode, Is.EqualTo((byte)3),
            "machine-mode-only in v1");
    }
}
```

### Hello-UART boot regression gate

```csharp
[TestFixture]
public class RV32IRefMachineHelloBootTests
{
    [Test]
    [Timeout(5_000)]
    public void Boot_HelloProgram_PrintsHelloOverUart()
    {
        // hello.s assembled to raw bytes (verbatim from Roms/HelloUartRom.cs).
        // Program: write 'H','e','l','l','o','\n' to the UART then ebreak.
        byte[] hello = HelloUartRom.Bytes;

        RV32IRefMachine m = new RV32IRefMachine(includeClint: false, bootRom: hello);

        StringBuilder sb = new StringBuilder();
        m.OnUartByteTransmitted += b => sb.Append((char)b);

        m.Reset();

        // hello.s should run in < 1000 instructions; allow 100_000 for safety.
        for (int i = 0; i < 100_000; i++)
        {
            if (sb.Length >= 6) break;
            m.CpuTyped.ExecuteOne();
            if (m.CpuTyped.State.stopMode != StopMode.None) break;
        }

        Assert.That(sb.ToString(), Is.EqualTo("Hello\n"),
            "Hello-UART program must transmit exactly the expected six bytes");
    }
}
```

### Per-chip tests

`RV32IUartTests.cs` covers:

- LSR reads return `THRE = 1` always.
- THR writes invoke `OnTransmit` exactly once with the written byte.
- Reads outside the 8-byte region return 0; writes are no-ops.

`RV32IClintTests.cs` covers:

- MTIMECMP write + subsequent MTIME-advance fires `MtipChanged(true)`.
- MTIMECMP write where MTIMECMP > MTIME fires `MtipChanged(false)`.
- MSIP write+1 raises MSIP; write+0 lowers.

### What you MUST NOT add as tests

- Tests that pin RV32I per-instruction semantics. Those live in
  the CPU package's test fixture. Don't duplicate.
- Tests that depend on Linux or the SBI. Out of scope in v1.
- Tests that depend on the Avalonia host or any UI.
- Tests against an actual riscv-tests `.elf`. v2 — the loader and
  HTIF logic don't exist in v1.

## Per-machine perf gate

Mirror the canonical per-machine perf gate (CPU brief §"Performance
gate") but instead of a tight NOP loop, run the hello-UART program
in a loop:

```csharp
[TestFixture, Category("Performance")]
public class RV32IRefMachinePerfTests
{
    private const string Package = "RetroCore.Machines.RiscV";
    private const string Bench = "HelloUartLoop";
    private const int InstructionCount = 1_000_000;
    private const double Floor = 1_000_000.0;

    [Test]
    public void Perf_HelloUartLoop_MeetsFloorAndRecordsHistory()
    {
        RV32IRefMachine m = new RV32IRefMachine(includeClint: false, bootRom: HelloUartRom.Bytes);
        m.OnUartByteTransmitted += _ => { };   // pre-cached no-op
        m.Reset();

        string perfFolder = PerfRecorder.ResolvePerfFolder(
            Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..","..","..","..")));

        PerfRunOutcome outcome = PerfHarness.RunAndRecord(
            cpuPackage: Package,
            cpuLevel: "RV32I-RefMachine",
            benchmarkName: Bench,
            perfFolder: perfFolder,
            executeOne: () =>
            {
                if (m.CpuTyped.State.stopMode != StopMode.None)
                {
                    m.Reset();
                }
                m.CpuTyped.ExecuteOne();
            },
            instructionCount: InstructionCount);

        Assert.That(outcome.Result.InstructionsPerSecond, Is.GreaterThan(Floor),
            "RV32I reference machine must sustain > 1M instr/sec on the hello-UART loop");
    }
}
```

Records to
`src/Machines/Generic/RetroCore.Machines.RiscV/perf/perf-history.jsonl`.
Per `feedback_perf_gate_machine_adaptive`, the hard gate is the
absolute floor; machine-local median comparison is informational.

## What you can defer

Out of scope for v1 — leave for follow-up commits or future
agents:

- **PLIC** (Platform-Level Interrupt Controller). v1 has UART
  with no IRQ — the UART boot test polls THRE.
- **VirtIO block / network.** v2.
- **Linux boot.** Requires Sv32 MMU + supervisor mode + SBI +
  PLIC + a Linux image. v2 (or v3).
- **Multi-hart / SMP.** v1 is single-hart. CLINT MSIP[0] only.
- **Real-time pacing of CLINT MTIME.** v1 increments MTIME per
  scheduler tick. Wall-clock pacing waits for the wider scheduler
  rework.
- **A separate `Chips.RiscV` package.** v1 bundles UART + CLINT
  inside the machine package. Extract on v2 when Linux machine
  needs them too.
- **Variant cataloguing** (`configId` ctor). Single class, no
  variants.
- **Riscv-tests integration.** CPU brief defers it; the machine
  brief inherits the deferral.
- **Display surface.** Headless. v2 may add a frame-buffer chip
  if a graphics-capable target lands.

## What you MUST NOT defer

- **The hello-UART regression test.** Without it there's no
  evidence the machine works end-to-end. The bytes-on-the-wire
  assert is the gate.
- **`[Machine]` attribute population.** All required fields
  (`Id`, `DisplayName`, `FolderName`, `WindowTitle`, `Description`,
  `Family`, `Vendor`, `Tags`). Missing fields break the host
  catalogue.
- **Setting `Cpu.State.PhysicalBus`.** Even with `Translator =
  null`, set `PhysicalBus = bus` from day 1. Zero cost; removes
  the v2 Sv32 retrofit step entirely.
- **Per-machine perf gate.** 1 M instr/sec floor on the
  hello-UART loop, committed JSONL history.
- **README + CHANGELOG** describing what's in v1, what's deferred,
  and how to load a program.

## Honest unknowns to flag before committing

Survey first; if any of these block progress, stop and ask the
user:

1. **Whether `CpuArchitecture.RISCV32` exists** in
   `RetroCore.Abstractions`. If not, the CPU port
   should add it; document the dependency in the machine's
   CHANGELOG.
2. **Whether `Chips.RiscV` is being scaffolded by the v2 effort
   in parallel.** If yes, the UART and CLINT belong there;
   adjust the v1 package to reference it. If no (the more
   likely case), bundle inside the machine package.
3. **Exact `ChipBase` / `IIODevice` shape on master.** This brief
   sketches them; verify the actual API names (Reset method
   signature, BaseAddress / Size properties, ReadByte / WriteByte
   vs ReadPhysical / WritePhysical) before implementing.
4. **Whether `MachineBase` exposes `Cpu` and `Bus` as
   protected-set properties** or requires a different
   construction pattern. The Generic8080 machine is the closest
   reference; survey it.
5. **`StopMode.None` enum value.** This brief assumes
   `StopMode.None` exists. Verify against `Emulated.Lib`'s
   `StopMode` enum (it's reused by the CPU base).
6. **CSR write helper signature** (`SetBit(csrAddr, bitMask,
   value)`). This is the brief's convention; verify against the
   CPU brief's `CSRFile.cs` shape and adjust the CLINT wiring
   sample.
7. **Whether `MachineBuilder.Chip(...)` accepts an `IIODevice`
   directly** or requires an `IMemoryDevice` wrapper. The
   canonical `Chip(...)` overloads are documented in the
   integration skill; verify.
8. **Whether `[Machine]` attribute supports a `Family` field**
   matching the brief's spelling. The Sun briefs use `Family =
   "MC68K"` / `"SPARC"`; verify the attribute exposes the same
   `Family` property.
9. **Whether the test project needs a direct `ProjectReference`
   to `RetroCore.CPU.Base`** so `PerfHarness`
   resolves. The CPU porting skill explicitly warns about this;
   the machine test project likely needs the same direct
   reference.

## Stop and ask

Do not guess. Stop and ask when:

- The CPU package `RetroCore.CPU.RiscV` is not on
  master with all 8 completion-checklist points green. **This
  blocks the machine port entirely.** Do not start scaffolding.
- The hello-UART boot test fails persistently and you can't
  identify the divergence from spec in 30 minutes. Compare
  instruction traces against rvemu's `--trace` output running the
  same hello.s.
- Any existing test in the repo fails after your commit. The
  new code is wrong.
- The user requests Linux-on-RV32 from this machine class.
  Refuse politely and point to v2 in
  `src/PORT-STATUS.md`.
- You find yourself wanting to subclass `ISystemBus` or wrap it
  in any adapter.
- You find yourself wanting to use `event Action<byte>` instead
  of a named delegate. Project rule: never `event Action`.

## Commit cadence

Once CPU.RiscV is on master:

1. Package scaffolding — sln, csproj, README, CHANGELOG. Empty
   package builds. Reference CPU.RiscV + SystemBus + Machines.Base.
2. `Chips/RV32IUart.cs` + `RV32IUartTests.cs`. One commit.
3. `Chips/RV32IClint.cs` + `RV32IClintTests.cs`. One commit.
4. `Roms/HelloUartRom.cs` — the assembled hello.s bytes.
   Document in the file how the bytes were generated (source `.s`
   listing in a comment, assembled with the canonical riscv-gnu
   toolchain). One commit.
5. `RV32IRefMachine.cs` sealed `[Machine]` class +
   `RV32IRefMachineTests.cs` construction smoke + reset test.
   One commit.
6. `RV32IRefMachineHelloBootTests.cs` — the regression gate.
   **This commit is the gate.** If it doesn't pass, fix the
   machine, don't fix the test.
7. `RV32IRefMachinePerfTests.cs` + first row of `perf-history.jsonl`.
   One commit.
8. README + CHANGELOG completed with the regression-gate
   description, scope statement, deferred items. One commit.

Status update after each commit — one-paragraph summary in chat:
what landed, test count + green/red, what's next. Don't push to
remote without explicit user authorization.

## Final deliverable

When v1 is on master:

1. Table of commits with SHAs and one-line subjects.
2. Test count across `*.Tests` (construction + hello-UART boot
   + per-chip + perf gate).
3. Hello-UART regression test: PASS / FAIL with the bytes
   produced.
4. Per-machine perf gate measurement (instr/sec, ns/instr).
5. JSONL history file path
   (`src/Machines/Generic/RetroCore.Machines.RiscV/perf/perf-history.jsonl`).
6. Honest list of unknowns / blockers encountered.
7. Recommended next package — if the v2 Linux machine is on the
   roadmap, the next steps are `Chips.RiscV` (extracted UART +
   CLINT + PLIC), then `CPU.RiscV` v2 (supervisor mode + Sv32
   MMU), then `Machines.RiscVVirt`.

## Cross-references

- **Companion brief**: `DOCS/Architecture/rv32i-cpu-port-briefing.md`
  — the CPU package this machine depends on.
- **Reference small machine**: `Nuget/RetroCore.
  Machines.Generic8080/src/` — analogous "minimal reference"
  shape; cadence + class structure template.
- **Reference machine integration skill**:
  `retrocore-machine-integration` (Layers 1, 4, 6, 7).
- **MachineBuilder fluent API**: `Nuget/RetroCore.
  SystemBus/src/MachineBuilder.cs` and `SpaceMemoryBuilder.cs`.
- **Legacy machine source**:
  `Emulated.Machines/RiscV/RV32I/MachineRiscV.cs` (~500 lines,
  the QEMU virt memory map and the test programs are the lift
  targets) + `MemoryRiscV.cs` (the `: MachineMemory` shape is
  what's NOT carried over).
- **Legacy chips** (lift only the byte-shape of each register,
  drop the rest):
  - `Emulated.HW/RISC/CPU/RISC-V/RiscVUart.cs`
  - `Emulated.HW/RISC/CPU/RISC-V/RiscVClint.cs`
  - `Emulated.HW/RISC/CPU/RISC-V/RiscVPlic.cs` (v2)
  - `Emulated.HW/RISC/CPU/RISC-V/RiscVVirtIOBlock.cs` (v2)
  - `Emulated.HW/RISC/CPU/RISC-V/RiscVSbi.cs` (v2)
  - `Emulated.HW/RISC/CPU/RISC-V/RiscVMmu.cs` + `RiscVTlb.cs` (v2)
- **PORT-STATUS**: `src/PORT-STATUS.md` Wave 2 row.
- **Memory entries to consult**:
  `nuget_machine_file_drop.md`,
  `nuget_cli_hosts_tier_structure.md`,
  `feedback_use_machinebuilder_for_all_machines.md`,
  `feedback_never_subclass_isystembus.md`,
  `feedback_never_change_unit_tests.md`,
  `feedback_zero_alloc_hot_path.md`,
  `feedback_perf_gate_machine_adaptive.md`,
  `feedback_no_async.md`,
  `feedback_no_ilogger_use_purpose_built_logger.md`.
- **Spec**: RISC-V Unprivileged + Privileged ISA, see the
  CPU brief's cross-references.
