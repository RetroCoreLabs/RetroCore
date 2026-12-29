# RetroCore NuGet Package Standard

**Authoritative document.** Every package under `Nuget\RetroCore.*\` must conform to this standard. Reviewers reject PRs that violate it.

This standard codifies:
- How a package is named, laid out, and built.
- Which packages may depend on which other packages.
- The coding conventions the source inside every package must follow.
- The mechanical checklist for porting code from `Emulated.HW` / `Emulated.Lib` into a new NuGet package.

Full C# rules and CPU-specific rules live in:
- `DOCS\CSharp_Coding_Standards.md`
- `DOCS\CpuEmulation_CodingStandards.md`

The load-bearing rules are reproduced inline here so a reviewer can enforce without jumping files.

---

## 1. Naming

| Level | Pattern | Example |
|-------|---------|---------|
| NuGet Package ID | `RetroCore.{Category}.{Name}` | `RetroCore.CPU.MC68K` |
| Root C# namespace | same as Package ID (mandatory) | `RetroCore.CPU.MC68K` |
| Assembly name | same as Package ID | `RetroCore.CPU.MC68K.dll` |
| Local folder | same as Package ID | `src\CPU\RetroCore.CPU.MC68K\` |
| GitHub repo (after extraction) | `Emulation.{Category}.{Name}` | `github.com/RetroCoreLabs/Emulation.CPU.MC68K` |

### Valid Categories

| Category | Description | Examples |
|----------|-------------|----------|
| `Abstractions` | Pure contracts, zero deps | `Abstractions` |
| `Common` | Shared utilities (Logger, Numeric) | `Common` |
| `CPU` | Processor infrastructure and emulators | `CPU.Base`, `CPU.MC68K`, `CPU.SPARC`, `CPU.PowerPC` |
| `Chips` | Support-chip infrastructure and per-vendor packages | `Chips.Base`, `Chips.Zilog`, `Chips.Motorola` |
| `Machines` | Complete machine emulations | `Machines.C64`, `Machines.Amiga`, `Machines.ND100` |
| `Formats` | File format parsers | `Formats.D64`, `Formats.AOUT` |
| `Storage` | Storage backends and controllers | `Storage.FileSystem`, `Storage.SMD` |
| `Diagnostics` | Debug/diagnostic tools | `Diagnostics.Profiler`, `Diagnostics.Tracer` |

**Per-domain base packages** use the name `RetroCore.{Domain}.Base`:
- `RetroCore.CPU.Base` — infrastructure shared by every CPU package.
- `RetroCore.Chips.Base` — infrastructure shared by every chip package.

### Naming Rules

- Block-scoped namespaces only (`namespace Foo { ... }`). File-scoped namespaces banned.
- PascalCase, no underscores. `AY38910`, not `AY_3_8910`. `TikiData.Peripherals`, not `TikiData.Periperhals`.
- One primary public type per file, file name matches type.

---

## 2. Mandatory Folder Layout

Every package has this layout, obtained by copying `src\eng\_template\`:

```
Nuget\RetroCore.{Category}.{Name}\
├── src\
│   ├── RetroCore.{Category}.{Name}.csproj      ← IsPackable=true
│   ├── docs\
│   │   ├── README.md                                          ← packed into the .nupkg
│   │   └── CHANGELOG.md                                       ← keep-a-changelog format
│   └── *.cs                                                   ← source
├── tests\
│   ├── RetroCore.{Category}.{Name}.Tests.csproj ← IsPackable=false
│   └── *.cs                                                   ← NUnit tests
├── benchmarks\                                                ← optional
│   ├── RetroCore.{Category}.{Name}.Benchmarks.csproj
│   └── Program.cs
├── RetroCore.{Category}.{Name}.sln
├── Directory.Build.props                                      ← chains to parent
├── global.json
├── nuget.config
├── LICENSE
└── README.md
```

**Do not reinvent.** Copy `src\eng\_template\` and rename `TEMPLATE` throughout.

---

## 3. Build Contract (Non-Negotiable)

The shared build config at `src\eng\build\` enforces these already. Do not override per-package.

Inherited from `src\eng\build\Directory.Build.props`:
- `<TargetFramework>net9.0</TargetFramework>`
- `<LangVersion>latest</LangVersion>`
- `<Nullable>enable</Nullable>`
- `<ImplicitUsings>enable</ImplicitUsings>`
- `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`
- `<Deterministic>true</Deterministic>`
- `<ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>`
- `<IncludeSymbols>true</IncludeSymbols>` with `<SymbolPackageFormat>snupkg</SymbolPackageFormat>`
- SourceLink enabled via `Microsoft.SourceLink.GitHub`.

Inherited from `src\eng\build\src.Directory.Build.props` (source projects):
- `<IsPackable>true</IsPackable>`
- `<GenerateDocumentationFile>true</GenerateDocumentationFile>` — XML docs required on every public API.
- `<AllowUnsafeBlocks>true</AllowUnsafeBlocks>`

Inherited from `src\eng\build\tests.Directory.Build.props` (test projects):
- `<IsPackable>false</IsPackable>` + test SDK + NUnit + NUnit.Analyzers + coverlet.

### csproj Requirements

Each source `.csproj` must set:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <PackageId>RetroCore.{Category}.{Name}</PackageId>
    <RootNamespace>RetroCore.{Category}.{Name}</RootNamespace>
    <Description>Meaningful description.</Description>
    <PackageReadmeFile>README.md</PackageReadmeFile>
    <PackageTags>emulation;relevant;tags</PackageTags>
  </PropertyGroup>
  <ItemGroup>
    <None Include="docs\README.md" Pack="true" PackagePath="\" />
  </ItemGroup>
</Project>
```

Test projects are minimal — only a `ProjectReference` to the src project; NUnit/SDK are inherited. Same for benchmarks.

### Central Package Management

Never write `Version=` on a `<PackageReference>`. Add new versions to `src\eng\build\Directory.Packages.props`.

### Zero-Warning Policy

No `#pragma warning disable`, no `<NoWarn>` in `.csproj`. Fix the warning. `dotnet format --verify-no-changes` must pass before commit.

---

## 4. Dependency Rules — The Hybrid Tier Graph

```
              RetroCore.Abstractions          Tier 0 — pure contracts, zero internal deps
                          │
              RetroCore.Common                Tier 1 — shared utilities (Logger, Numeric)
                          │
        ┌─────────────────┼────────────────────┐
        │                 │                    │
  .Emulation.CPU.Base  .Emulation.Chips.Base   (future: .Formats.Base, .Storage.Base)
        │                 │
  .Emulation.CPU.*    .Emulation.Chips.{Vendor}               Tier 2 — domain packages
        │                 │
        └────────┬────────┘
                 │
        .Emulation.Machines.*                                 Tier 3 — machine compositions
                                                              (stays in monorepo for now)
```

**Rules:**
1. A package may only depend on packages in a layer strictly below its own.
2. No sideways dependencies within a layer.
3. No package may depend on `Emulated.HW` or `Emulated.Lib`. The whole point of this effort.
4. External NuGet dependencies are restricted to:
   - `Microsoft.SourceLink.GitHub` — inherited via `eng/build`, do not re-reference.
   - `NUnit`, `NUnit3TestAdapter`, `Microsoft.NET.Test.Sdk`, `NUnit.Analyzers`, `coverlet.collector` — test layer only.
   - `BenchmarkDotNet` — benchmarks layer only.
   - **Note:** `Microsoft.Extensions.Logging.Abstractions` is *not* allowed. The hardware/CPU debug logger lives in `RetroCore.Common` and has different requirements (hardware-specific level categories, address context, partial-line writes, branch-predictable hot-path filter) than ILogger's web-app structured-logging model.
5. Any new external dependency requires updating `eng\build\Directory.Packages.props` and explicit approval.

During monorepo development, inter-package references are `<ProjectReference>`. After a package is extracted to its own repo, references convert to `<PackageReference>`.

---

## 5. Public API — Load-Bearing Rules

### 5.1 Absolute prohibitions (whole codebase)

- **No LINQ.** Use explicit `for` loops, `Span<T>`, `ArrayPool<T>`.
- **No `foreach`.** Enumerators allocate. Use index-based `for`.
- **No `dynamic`.**
- **No bare `Action<>` / `Func<>` for events.** Declare named delegates with direct parameters.
- **No `EventArgs`-derived classes.** Named delegate with direct parameters only.
- **No FluentAssertions** in tests. NUnit `Assert` directly.
- **No `#pragma warning disable`** in hand-written code.

### 5.2 Member ordering (every class, top to bottom)

Fields → constants → delegates → events → constructors → finalizers → properties → indexers → public methods → protected methods → internal methods → private methods → nested types.

Static members precede instance members within each group. Use `#region` only to group interface implementations that span many methods.

### 5.3 Naming

| Element | Casing | Prefix | Example |
|---|---|---|---|
| Classes, structs, enums | PascalCase | — | `DeviceControllerBase` |
| Interfaces | PascalCase | `I` | `IIODevice16` |
| Public fields, properties | PascalCase | — | `ControllerId` |
| Private/internal instance fields | camelCase | `_` | `_memoryName` |
| Private/internal static fields | camelCase | `s_` | `s_instance` |
| Constants | PascalCase | — | `MaxRetryCount` |
| Method parameters, locals | camelCase | — | `deviceNum` |
| Type parameters | PascalCase | `T` | `TSession` |

CPU instruction handlers: `Op` prefix + uppercase hardware mnemonic. `OpADD`, `OpMOVE`, `OpDIVS`.

### 5.4 `var` policy

Prefer explicit types. `var` only when the RHS has an obvious `new` expression.

```csharp
DeviceInfo result = GetDeviceInfo();          // GOOD
var list = new List<string>();                // ACCEPTABLE — obvious from new
var result = GetDeviceInfo();                 // BAD — type hidden
```

Use explicit `new TypeName()`, not target-typed `new()`.

### 5.5 Using directives

`System.*` first, then project namespaces alphabetically, then `using static` last.

### 5.6 Formatting

- 4 spaces, Allman braces.
- Block-scoped namespaces only.
- `.editorconfig` at repo root is the single authoritative config. No per-package `.editorconfig`.
- `dotnet format` before every commit.

### 5.7 Nullable reference types

Enabled project-wide. Never disabled. `null!` acceptable only after a null-check proof, guaranteed-init fields (`= null!`), or event invocation patterns.

### 5.8 Async

- `async void` banned except for UI event handlers.
- Method suffix: `Async`.
- `ConfigureAwait` not required (libraries consumed by emulation, not UI).

### 5.9 String-to-int parsing

Use `RetroCore.Common.Numeric.ParseIntValue` once `Common` is published. Never `int.Parse` or `Convert.ToInt32` directly.

### 5.10 Endianness

MC68K, SPARC, PowerPC, ND-100, ND-500 are **big-endian**. Byte order must always be explicit in code; comment where non-obvious.

```csharp
// big-endian word read
ushort word = (ushort)((block[offset] << 8) | block[offset + 1]);
```

### 5.11 Hardware register enums

- `[Flags]` enums for I/O register bits.
- Plain enums (not `[Flags]`) for register address offsets. PascalCase names, no underscores.
- ND device naming convention: Receiver/Transmitter for channel direction, Status/Control for read/write direction.

### 5.12 Error handling

- Throw for programming errors / invariant violations (`InvalidOperationException`, `ArgumentException`).
- Try/catch for runtime failures — always log, never silently swallow.
- In CPU code: exceptions only on error paths (bus error, address error, illegal instruction) — never for control flow.

---

## 6. Hot-Path Rules (specific to `CPU.Base` and all `CPU.*` packages)

The instruction fetch → decode → execute → memory-access path runs tens of millions of times per second. These rules **override** §5 defaults.

### 6.1 Banned on hot path

LINQ, `foreach`, `Action<>` / `Func<>`, nullable-propagation (`?.`), property accessors on state, reflection, `dynamic`, closures, boxing, `string` operations, `new` on reference types.

### 6.2 Allowed on hot path

- Static methods with `[MethodImpl(MethodImplOptions.AggressiveInlining)]`.
- Direct delegate dispatch via array: `_dispatchTable[opcode](ref state, opcode)`.
- Public fields on mutable `CpuState` struct accessed via `ref`.
- `Unsafe.Add` for contiguous register indexing. `unsafe fixed` arrays for register files with windows (SPARC).
- `Span<T>` / `ReadOnlySpan<T>`, `stackalloc`, `ArrayPool<T>`.
- Branch-free bitwise flag computation (Musashi-style individual flag fields).

### 6.3 `CpuState` shape (overrides "prefer properties" and "prefer readonly struct")

- Mutable struct with **public fields** — property accessors add per-register overhead.
- Multiple declarations per line allowed for register banks: `public uint D0, D1, D2, D3, D4, D5, D6, D7;`.
- No heap references except `ISystemBus` — prevents GC scanning of hot-path state.
- Not `readonly struct` — registers must be mutable.
- `CpuState` lives in each concrete CPU package (`CPU.MC68K`, `CPU.SPARC`, etc.), not in `CPU.Base`, because the field layout is architecture-specific.

### 6.4 Dispatch tables

- Named delegate types. `Action<>` / `Func<>` banned.
- Static handlers only — no instance-bound delegates.
- All entries initialised to `OpILLEGAL` before registration.
- `[Opcode]` attribute metadata consumed once at startup, never at execution.
- Flat 65536-entry table for 16-bit opcode CPUs (MC68K); two-level tables for variable-length opcodes (SPARC, PowerPC).

### 6.5 Multi-CPU level resolution

`CpuLevel` checks resolved at **registration time** (which handlers populate the table for a given chip variant), never at **execution time** (no per-instruction branching).

```csharp
[Opcode(Cpu = CpuLevel.M68000)]   // 68000 only
[Opcode(Cpu = CpuLevel.M68020)]   // 68020+
```

### 6.6 Exceptions

Error paths only — bus error, address error, illegal instruction. **Never for control flow.**

### 6.7 Instruction handler pattern

One static method per logical instruction, grouped into a static partial class with one file per instruction group:

```csharp
// File: Instructions.OpADD.cs
internal static partial class Instructions
{
    [Opcode(Mask = 0xF1C0, Match = 0xD000, Mnemonic = "ADD",
            Cpu = CpuLevel.M68000, BaseCycles = 4)]
    internal static void OpADD(ref CpuState cpu, ushort opcode)
    {
        int regNum = (opcode >> 9) & 7;
        OperationSize size = (OperationSize)((opcode >> 6) & 3);
        // No allocation, no branches on metadata.
    }
}
```

No class-per-instruction. No metadata objects inside the handler body — metadata lives on the `[Opcode]` attribute only.

### 6.8 Effective Address (EA) three-layer architecture

For CPUs with complex addressing (68K, x86, ND-100):
- **Layer 1 — Structural decode (pure).** Reads mode/reg bits and extension words, computes length. No CPU state mutation. Shared by execution and disassembly.
- **Layer 2 — Execution resolution.** Reads operand, applies pre-dec / post-inc, adjusts cycles. Execution only.
- **Layer 3 — Formatting (disassembly).** Produces text. No CPU state mutation, no memory writes.

### 6.12 CPU construction pattern (no casts, no generics)

Every concrete CPU holds its Registers / Instructionset / Disassembler as **strongly-typed fields**. No `CpuContext` indirection, no generic type parameters, no runtime casts.

```csharp
public partial class Cpu8080 : CpuBase
{
    private readonly Intel8080Registers _regs;
    private readonly Intel8080Instructionset _inst;
    private readonly Cpu8080Disassembler _disasm;
    private readonly CpuType _type;

    public Cpu8080(ISystemBus bus, CpuType type = CpuType.Cpu8080)
        : base(bus)
    {
        _type = type;
        _regs = new Intel8080Registers(this);
        _inst = new Intel8080Instructionset(this, _regs, bus, type);   // typed params
        _disasm = new Cpu8080Disassembler(this, _regs, bus);           // typed params
        CpuRegisters = _regs;    // implicit upcast (not a cast operator)
    }

    public Intel8080Registers Registers => _regs;                      // typed accessor
}
```

Concrete `Instructionset` takes exactly the references it needs:

```csharp
public sealed class Intel8080Instructionset : IInstructionset
{
    private readonly Cpu8080 _cpu;
    private readonly Intel8080Registers _regs;
    private readonly ISystemBus _bus;
    private readonly Cpu8080.CpuType _type;

    public Intel8080Instructionset(Cpu8080 cpu, Intel8080Registers regs, ISystemBus bus, Cpu8080.CpuType type)
    { _cpu = cpu; _regs = regs; _bus = bus; _type = type; initializeInstructions(); }
}
```

**Forbidden** (removed from the design):
- `CpuContext` / `CpuContext<TCpu, TRegs, TInstructionset>`.
- `InstructionsetBase` abstract class with `Initialize(CpuContext)`.
- Generic base classes on the CPU hierarchy.
- Runtime casts in the CPU / Instructionset / Disassembler constructors.

Reviewer check: grep the CPU package for `CpuContext`, `as Cpu`, or `(CpuType)`. None allowed.

#### 6.12a Dual register surface — public mutable struct + property wrappers

Every concrete CPU's `Registers` class holds a **public mutable struct field** `public CpuStateXxxx State` containing all hot-path state (A/B/C/… registers, flags, cycles, stop-mode, interrupt latch). The `[Register]`-decorated properties on the class are thin pass-throughs that read and write `State.X`. Same public surface, one packed cache-line-friendly layout.

```csharp
public struct CpuState8080
{
    public byte A, B, C, D, E, H, L;            // public fields, not properties
    public ushort SP, PC;
    public bool SF, ZF, AC, PF, VF, CF, UIF;    // individual bool flags
    public int Cycles;
    public long TotalInstructionsExecuted;
    public StopMode stopMode;
    public int InterruptMask, InterruptPending;
    public bool InterruptEnable, InterruptEnablePending;
    public byte INTR_Opcode;
    // NO heap references — struct must stay GC-root-free.
}

public class Intel8080Registers : RegistersBase
{
    public CpuState8080 State;              // FIELD, not property (property returns a copy)

    [Register("A", Group = "Main", DisplayOrder = 0)]
    public byte A { get => State.A; set => State.A = value; }

    [Register("FLAGS", Group = "Core", DisplayOrder = 1, IsFlagsRegister = true, BitWidth = 8)]
    public override uint FLAGS { get => getFlagsAsByte(); set => setFlags((ushort)value); }
    // …one property per architectural register, each with [Register].
}
```

**Why this pattern**. The Registers class MUST expose `[Register]` properties so `GetRegisterInfo()` / `GetRegisterLayout()` reflection can enumerate every architectural register for the debugger UI. But the hot path wants accessor-free storage. The dual surface gives both audiences what they need. Reference impl: `src\CPU\RetroCore.CPU.Intel8080\src\CpuState8080.cs` + `Intel8080Registers.cs`.

**Measured impact on the Intel 8080 port** (i7-12700, Release):

| Scenario | Before dual surface | After dual surface |
|---|---:|---:|
| 1M NOP dispatch | 22.3M instr/sec (45 ns) | **37.1M instr/sec (27 ns)** |
| Property access isolated | — | 2.17 ns/op |
| Field access isolated | — | 1.35 ns/op |

The **+66% dispatch throughput** is NOT from `State.A` vs `A` access overhead — Release-mode JIT inlines auto-property accessors to identical machine code. The win comes from **cache locality**: all register state packed into one struct field vs. scattered per-property backing fields.

**Don't refactor handlers from `_regs.A` to `_regs.State.A`**. The JIT already makes them equivalent in Release. Run `Cpu8080RegisterAccessBenchmark` to verify on your hardware before proposing any such refactor. Debug builds show a 4× property penalty, but that's irrelevant to production.

**Rules:**

1. The `State` member must be a **field**, not a property. A property getter returns a struct copy; `_regs.State.A = x` on a property-backed State would silently mutate the copy.
2. The struct must NOT be `readonly` — registers mutate every instruction.
3. No heap references inside the struct (except `ISystemBus` on architectures that absolutely need it; prefer to keep that on the CPU class).
4. `Reset` via `State = default` — one JIT-able block zero.
5. Every `[Register]`-decorated property on the Registers class forwards to `State.X` — no auto-properties with their own backing fields.

Reviewer check:
- Grep the Registers class for `public byte A { get; set; }` (auto-property) — the type's primary register properties must forward to `State.X`, not have their own backing fields.
- Grep for `public CpuStateXxxx State` — must be a field, never a property.
- Run the paired Release benchmark — state-packed CPU should clock above 20M instr/sec on commodity hardware.

### 6.13 CPU tracer pattern

Every CPU exposes **one** canonical trace hook — not hand-coded inline `Logger.IsLogEnabled(...)` checks scattered through each CPU. The tracer is split into two phases (Before / After the instruction executes) so the formatter can diff post-execute state against a pre-execute snapshot — this is how the trace lines highlight which registers changed.

**Public surface on `CpuBase`:**

```csharp
public ICpuTracer? Tracer;                     // attach/detach at runtime
public bool TracingEnabled;                    // pause without detaching
public bool TraceActive { get; }               // fast inline gate: Tracer != null && TracingEnabled

// Line sinks — owned by CpuBase, fed by the bound tracer
public void SetTraceHeader(string header);     // header for ring-buffer dump + trace file
public void EnableTraceRingBuffer(int capacity);
public void DisableTraceRingBuffer();
public void EnableTraceFile(string path, bool append = false);
public void DisableTraceFile();
public void PrintTraceRingBuffer(int maxEntries = 0);  // dump header + last-N to Logger.Dbg
public bool IsAnyTraceOutputEnabled { get; }   // ring buffer || file || Opcodes log level
```

**Tracer interface** (`ICpuTracer`):

```csharp
void Trace(in CpuTraceEvent evt, CpuTraceStage stage, StringBuilder output);
```

`BeforeExecution` → tracer snapshots registers internally; leaves `output` empty.
`AfterExecution` → tracer appends the formatted line to `output`. A non-empty builder is routed by CpuBase to ring buffer + trace file + (if enabled) `Logger.Log(..., LogLevel.Opcodes)`. Empty builder suppresses emission for that instruction.

**Hot-path gate — mandatory shape at the concrete CPU call site:**

```csharp
bool trace = TraceActive;                       // one field read + AND + branch-predictable
CpuTraceEvent evt = default;
if (trace)
{
    evt = new CpuTraceEvent(pc, opcode, size, flags, this);
    TraceInstruction(in evt, CpuTraceStage.BeforeExecution);
}
// dispatch instruction (no duplication, no overhead when trace is off)
_inst.LookupInstruction(opcode).Execute();
if (trace) TraceInstruction(in evt, CpuTraceStage.AfterExecution);
```

Cost when tracing is **off**: one field read, one AND, one predictable branch. No event construction. No tracer invocation. No allocation.
Cost when tracing is **on**: event construction (stack, ~5 mov's), tracer virtual call ×2, `StringBuilder.Clear` + append, `ToString` on the retained line, routing to enabled sinks. The After-stage emission itself sits behind `[MethodImpl(NoInlining)]` inside `EmitTraceLine` so the hot body stays compact and the JIT can keep the branch-predictable off-path inlined.

**Per-CPU formatting:**

Each CPU package ships its own `DisassemblyTracer` subclass (the abstract base is in `CPU.Base`):

```csharp
public sealed class Cpu8080DisassemblyTracer : DisassemblyTracer
{
    // snapshot A/B/C/D/E/H/L/SP/flags here for later diffing
    protected override void CaptureBefore(in CpuTraceEvent evt) { /* copy state into fields */ }

    // append the final line — with change markers — to output
    protected override void FormatAfter(in CpuTraceEvent evt, StringBuilder output) { /* build line */ }
}
```

Consumers attach it once and set a CPU-specific header:

```csharp
cpu.Tracer = new Cpu8080DisassemblyTracer(cpu);
cpu.SetTraceHeader("_FLAGS_ __PC__ _OPCODE_ _ASSEMBLY_ | CPU REGISTERS | Interrupt");
cpu.EnableTraceRingBuffer(capacity: 256);  // optional — console dump of last N on demand
cpu.EnableTraceFile(@"C:\temp\trace.log");  // optional — continuous file
cpu.TracingEnabled = true;
```

**Wrong patterns (do not reintroduce):**
- Hand-coded `if (Logger.IsLogEnabled(Logger.LogLevel.Opcodes)) { ... }` inside the CPU's execute loop.
- Pre-execute-only tracing (loses register-diff markers).
- Per-CPU ring buffer / file writer / header storage — infrastructure lives once on `CpuBase`.
- Returning a `string` from the tracer call (allocates in the hot loop even when routing elides it).

### 6.14 Debugger integration layering

- **Code breakpoints**: CPU layer via `CpuBase.Debugger : IDebuggerHost?`. Check `Debugger?.ShouldBreak(pc)` before fetching each instruction.
- **Physical watchpoints**: bus layer via `ISystemBus.MemoryAccessed` event. `IWatchpointManager.OnPhysicalMemoryAccessed` is the subscriber.
- **Virtual watchpoints** (the address the program uses): the CPU reports each data access through `CpuBase.WatchLogicalAccesses` while a debugger holds one, at no cost otherwise. `IWatchpointManager.OnVirtualMemoryAccessed` is told. A CPU that cannot report them returns false, and the debugger refuses the data breakpoint.
- **Tracer**: CPU layer via `ICpuTracer` (§6.10).
- **Call-stack tracker**: invoked from CALL / RET instruction handlers identified by `[InstructionMetadata]`.
- **Machine wiring**: `MachineBase.AttachDebugger(IDebuggerHost)` is the single point where bus event / CPU hook / MMU event get wired.
- `IBreakpointManager`, concrete DAP code, JSON-RPC plumbing live in `RetroCore.Debugger.Dap` — **never** in `CPU.Base` or `Debugger.Abstractions`.

### 6.9 Base-class inheritance (the load-bearing rule)

Every concrete CPU in the ecosystem **must** inherit from `RetroCore.CPU.Base.CpuBase`, and its register container **must** inherit from `RetroCore.CPU.Base.RegistersBase`.

**Non-negotiable shape:**

```csharp
public partial class PowerPCCpu : CpuBase
{
    public PowerPCCpu(ISystemBus bus) : base(bus) { /* init */ }

    public override void Reset()           // virtual: called once per power-on
    {
        base.Reset();                      // clears base StopMode/counters/IRQ latch
        /* architecture-specific reset */
    }

    // ExecuteOne / ExecuteMany / FetchInstruction / flag helpers stay NON-virtual
    // on the concrete class so the JIT can inline through them.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int ExecuteOne() { /* ... */ }

    public long ExecuteMany(int cycles) { /* ... */ }
}
```

**Why ExecuteOne is NOT abstract / virtual:**
Adding a virtual `ExecuteOne` to the base would cost ~1–2 ns per virtual call. For a CPU retiring 10⁷–10⁸ instructions per second that is measurable overhead for no gain — polymorphic "iterate over all CPUs" use cases happen at ExecuteMany granularity, not per-instruction. Keep ExecuteOne concrete on the derived class. This is enforced by the perf test in §7.

**Registers side:**

```csharp
[RegisterGroup("Core",    "== Core ==",    1)]
[RegisterGroup("GPR",     "== GPR ==",     2)]
[RegisterGroup("FPR",     "== FPR ==",     3)]
[RegisterGroup("SPR",     "== SPR ==",     4)]
public sealed class PowerPCRegisters : RegistersBase
{
    private readonly PowerPCCpu _cpu;
    public PowerPCRegisters(PowerPCCpu cpu) => _cpu = cpu;

    [Register("GPR0", Group = "GPR", DisplayOrder = 0, BitWidth = 32)]
    public override uint PC { get => _cpu.State.PC; set => _cpu.State.PC = value; }

    [Register("GPR0", Group = "GPR", DisplayOrder = 0, BitWidth = 32)]
    public uint GPR0 { get => _cpu.State.GPR0; set => _cpu.State.GPR0 = value; }
    // …one property per architectural register, each with [Register]
}
```

The concrete CPU's constructor assigns `CpuRegisters = new PowerPCRegisters(this);` so `GetRegisterInfo()` / `GetRegisterLayout()` reflect over the `[Register]` attributes and produce the debugger/UI-facing snapshot. Reflection happens only at CPU construction time and at debugger-refresh time — never on the hot path.

### 6.10 Debugger hook — keep CPU.Base free of DAP

`CpuBase` holds `IDebuggerHost? Debugger`. Concrete CPUs check `Debugger?.ShouldBreak(pc)` inside their execute loop. When no debugger is attached the null-check is branch-predictable.

The concrete `IBreakpointManager`, `IDisassembler`, `DisassemblyResult`, and `AdvancedBreakpoint` types live in (future) `RetroCore.Debugger.Abstractions`. DAP transport goes in `RetroCore.Debugger.DAP`. **CPU.Base must not take dependencies on either.**

### 6.11 Logging — use the purpose-built logger, NOT Microsoft.Extensions.Logging

`RetroCore.Common.Logger` is the only logger allowed in CPU / chip / machine code. It is **not** an ILogger, and **not bridged to one**. Hardware debug logging has different requirements than web-app structured logging:

| Requirement | `Common.Logger` | `Microsoft.Extensions.Logging.ILogger` |
|---|---|---|
| `Opcodes` / `CPU` / `Device` / `Machine` / `Trace` level categories | ✓ | ✗ (string categories are code-location, not hardware) |
| Zero-overhead-when-disabled filter on hot path | ✓ (single `int` compare) | ✗ (virtual `IsEnabled` + possible boxing) |
| Address context (`Logger.Log(msg, level, address)`) | ✓ native | via custom scopes + message templates |
| Partial-line writes (`LogC`, `DbgC`) for byte-stream tracing | ✓ | ✗ |
| Separate `Dbg` channel for interactive debugger output | ✓ | ✗ |
| Opcodes-level logging at millions/sec | ✓ | Measurable overhead |

Do not add `Microsoft.Extensions.Logging.Abstractions` as a dependency. Do not write an ILogger adapter/bridge. If a host application wants ILogger integration, that's its job — hook `Logger.OnLogDebugMessage` and translate to ILogger there, outside this ecosystem.

---

## 7. Testing

- **NUnit only.** No FluentAssertions ever.
- Tests in `tests/` project must pass before `dotnet pack`.
- Test project name: `{PackageId}.Tests`.
- **CPU instruction tests.** Each instruction covered by a single-step test that verifies register state, memory diffs, full SR/flag comparison, exact cycle count, and exception stack frame when applicable.
- No batch test rewrites — one instruction at a time, test-first.
- Advisory coverage target: ≥80% for `Abstractions` / `Common` / `*.Base` packages.

### 7.1 Performance gate — 1-million-instruction test (CPU packages)

Every CPU package must include a NUnit test that executes exactly **1,000,000 instructions** of a representative tight-loop program (e.g., `ADDI r3, r3, 1; B -4` for PowerPC, `addcc %g1, 1, %g1; BA back` for SPARC, `ADD.L #1, D0; BRA -4` for MC68K) and records wall-clock time, instructions-per-second, and nanoseconds-per-instruction. Example signature:

```csharp
[TestFixture, Category("Performance")]
public class OneMillionInstructionsPerfTests
{
    [Test]
    public void ExecuteOneMillion_MeasuresThroughput()
    {
        TestBus bus = new TestBus();
        BuildTightLoopProgram(bus);           // addi r3,r3,1; b -4
        PowerPCCpu cpu = new PowerPCCpu(bus);
        cpu.Reset();
        cpu.State.PC = 0x1000;

        Stopwatch sw = Stopwatch.StartNew();
        for (int i = 0; i < 1_000_000; i++) cpu.ExecuteOne();
        sw.Stop();

        double ips = 1_000_000.0 / sw.Elapsed.TotalSeconds;
        TestContext.Out.WriteLine($"1M instr in {sw.Elapsed.TotalMilliseconds:F1} ms = {ips:N0} instr/sec ({sw.Elapsed.TotalMilliseconds / 1000.0:F1} ns/instr)");
        Assert.That(ips, Is.GreaterThan(1_000_000), "CPU must hit >1M instr/sec on commodity hardware.");
    }
}
```

The `>1M instr/sec` assertion is the **only** failing assertion — it is machine-agnostic (every commodity PC exceeds it by ≥50×). Machine-local regression is reported via `TestContext.Out` but does NOT fail the test; perf data is noisy and hard-failing on one unlucky sample creates flaky gates. **Absolute-number `perf-baseline.json` files are forbidden** — they false-fail on slower CI runners.

`PerfHarness` measures five windows and gives the middle one as `PerfRunOutcome.MiddlePerSecond`, by the processor time of the thread; the assertion uses that figure, so time in which another program had the processor does not count. The history keeps the wall-clock figure of the whole run. Where the processor time of a thread cannot be read (neither Linux nor Windows), the wall clock is used.

The real gate is `PerfHarness.RunAndRecord(...)`, which:
1. Appends the run to `<package>/perf/perf-history.jsonl` (committed — enables cross-commit regression detection across the whole CPU matrix).
2. Computes a **processor-local median** over the last N matching entries in the same file (matched by `processorId` + `cpuPackage` + `cpuLevel` + `benchmark`). Falls back to `InsufficientHistory` when <3 matching entries exist for the current processor.
3. Returns a `PerfRunOutcome { Result, Outcome, MachineLocalMedian }` the test prints for humans.
4. Uses `ProcessorInfo.GetIdentifier()` (registry / `/proc/cpuinfo` / sysctl) as the filter key — NOT hostname. Hostnames change when a laptop is renamed or a CI VM is reimaged; CPU models do not.

Top-level cross-CPU gate at `RetroCore.Diagnostics.Perf` produces a consolidated report by walking every `perf/perf-history.jsonl`. That gate is **report-only** — it never fails the build, only surfaces outlier CPUs for investigation.

Run only this category when measuring: `dotnet test --filter Category=Performance`.

### 7.2 Debugger + tracer overhead matrix (CPU packages)

Every CPU package must additionally include a `PerfTests` fixture that runs the **eight-scenario attachment matrix** below. Purpose: prove the off-path gates are zero-cost and quantify exactly what each debugger/tracer feature adds when switched on. This catches accidental regressions where a future change converts a predictable branch into a virtual call, or reintroduces allocation on the hot path.

Each scenario runs a tight instruction loop (reuse the §7.1 tight-loop program) for 1,000,000 iterations, times with `Stopwatch`, and prints `iter/sec` and `ns/iter` via `TestContext.Out`. Use a warmup pass of ~200K iterations so JIT tiering and branch-predictor training do not skew the first run.

| # | Scenario | Cpu.Debugger | Cpu.Tracer | TracingEnabled | Sinks | Absolute floor |
|---|----------|:------------:|:----------:|:--------------:|:-----:|---:|
| 1 | Baseline — clean hot path | null | null | false | — | >1M |
| 2 | Debugger attached, `ShouldBreak=false` | ✓ | null | — | — | >1M |
| 3 | Tracer attached but disabled (gate check only) | null | ✓ | **false** | — | >1M |
| 4 | Tracer enabled, empty formatter (dispatch-only) | null | ✓ | true | none | >1M |
| 5 | Tracer enabled, formats (no routing) | null | ✓ | true | none | >1M |
| 6 | Tracer enabled + ring buffer | null | ✓ | true | ring | >1M |
| 7 | Debugger + tracer + ring buffer | ✓ | ✓ | true | ring | >1M |
| 8 | Tracer + ring buffer + trace file (disk-bound) | null | ✓ | true | ring + file | **>100K** |

Reference numbers measured on the CPU.Base package's `TracerOverheadPerfTests` on a 12th-gen i7-12700 (use these as a sanity check, not a gate — actual numbers vary by hardware):

| Scenario | ns/iter (reference) | Overhead vs baseline |
|----------|--------------------:|---------------------:|
| 1 Baseline | ~5.5 | — |
| 3 Tracer disabled | ~5.5 | ≈0 ns (**fast gate really is free**) |
| 2 Debugger, no-break | ~9 | +3 ns (one virtual call) |
| 4 Tracer, empty formatter | ~25 | +20 ns (struct + 2 virtuals) |
| 5 Tracer, formats | ~75 | +70 ns (ToString + logger check) |
| 6 Tracer + ring buffer | ~110 | +105 ns |
| 7 Full in-memory | ~85 | +80 ns |
| 8 Ring buffer + file | ~2000 | orders of magnitude — debug-only |

If a CPU package ports the tracer correctly, scenarios 1 and 3 should land within ±30% of baseline — anything larger means the gate isn't actually free and the implementation needs review.

Gate rules:
- **In-memory scenarios (1–7)**: absolute floor `>1M iter/sec`. Machine-agnostic — every modern PC clears this by 10× or more.
- **File I/O scenario (8)**: absolute floor `>100K iter/sec` — disk-bound, so expect 100K–1M lines/sec depending on drive speed.
- **Report-only**: print all eight ns/iter values to `TestContext.Out` so the reviewer can compare the shape of the matrix against the reference above.
- **No machine-local median.** Unlike §7.1, this matrix is about feature overhead (relatively stable across commits) not sustained CPU throughput (which tracks dispatch-table + register-handling changes). A one-shot sanity floor is sufficient.

---

## 8. Versioning

- SemVer 2.0 (`MAJOR.MINOR.PATCH`). Breaking change = major bump.
- Independent versioning per package — per-domain base packages evolve on their own clock.
- `VersionPrefix` is centralised in `src\eng\build\Directory.Version.props`. Override locally only when a package actually diverges from the default.

---

## 9. Porting Checklist — use for every chip/CPU migration

Every migration from `Emulated.HW` into a new NuGet package follows this checklist exactly. **Do not start the next CPU port until the current one ticks every box below.** "Half a CPU × N" is worse than "one finished CPU + N-1 untouched ones" — solid completion of one CPU teaches the pattern for the rest.

1. **Copy** `src\eng\_template\` to `Nuget\RetroCore.{Category}.{Name}\`.
2. **Rename** `TEMPLATE` in all file names, folder names, and file contents. Generate new GUIDs for the `.sln`.
3. **Edit** `src\*.csproj`:
   - `<PackageId>` = `RetroCore.{Category}.{Name}`
   - `<RootNamespace>` = same
   - `<Description>`, `<PackageTags>`
   - No `<RepositoryUrl>`, `<PackageProjectUrl>`, `<Authors>`, `<Company>`, licence or icon lines: `eng\build\Directory.Build.props` sets them once for every package (one repository, `https://github.com/RetroCoreLabs/RetroCore`). A package sets a repository address of its own only when it is split out into its own repository (section 10).
   - Add minimum `ProjectReference`s per §4.
4. **Move** source files from `Emulated.HW\...` into `src\`. Rewrite namespaces to the new root. **Preserve every comment verbatim.**
5. **Inherit from CpuBase** (§6.9): `ConcreteCpu : CpuBase`, `Reset` overrides, `ExecuteOne`/`ExecuteMany` stay non-virtual.
6. **Wire Registers** (§6.9): `ConcreteRegisters : RegistersBase` with `[Register]`/`[RegisterGroup]` attributes covering every architectural register (GPR, FPR, SPR, flags). Assign `CpuRegisters = new ConcreteRegisters(this)` in the CPU constructor.
7. **Add unit tests** to `tests\`:
   - Existing per-instruction test suite (zero regressions — `Passed: N/N`).
   - `CpuBaseInheritanceTests` class asserting `cpu is CpuBase`, `cpu.Bus` matches constructor arg, `cpu.Reset()` clears base-level `StopMode` / `TotalCycles`, `cpu.CpuRegisters.GetRegisterInfo()` discovers every declared register.
8. **Add the 1-million-instruction performance test** (§7.1). Non-negotiable. Catches perf regressions from inheritance/register wiring/dispatch changes.
8a. **Add the debugger + tracer overhead matrix** (§7.2). One `PerfTests` fixture with the eight attachment scenarios below, each running a 1M-iteration measurement and reporting ns/iter to `TestContext.Out`. Gate every in-memory scenario at `>1M iter/sec` absolute floor (machine-agnostic); gate the file-I/O scenario at `>100K iter/sec`. No machine-local median comparison here — this matrix is about feature-overhead cost, not CPU throughput, so it is a sanity-floor gate, not a baseline tracker.
9. **Fill in** `src\docs\README.md` (description + install command) and `src\docs\CHANGELOG.md` (`[0.1.0] - Unreleased`) describing the base-class inheritance and register wiring.
7. **Build and verify** (PowerShell):
   ```powershell
   cd Nuget\RetroCore.{Category}.{Name}
   dotnet build
   dotnet test
   dotnet format --verify-no-changes
   dotnet pack src\RetroCore.{Category}.{Name}.csproj -c Release
   ```
   Zero warnings (enforced by `TreatWarningsAsErrors`).
8. **Update `Emulated.HW`** to consume the new NuGet package, remove the moved files. Keep the monorepo build green. (Deferred for the initial four foundation packages — see project plan.)
9. **Update** `src\docs\package-catalog.md` with the new entry.

---

## 10. Repository Extraction (later, once a package is stable)

Full steps in `src\docs\getting-started.md`. Summary:

1. Create `github.com/RetroCoreLabs/Emulation.{Category}.{Name}`.
2. Copy the package folder to the new repo root.
3. Inline the shared build config — copy `eng\build\*` and `eng\nuget-icon.png` into the repo's own `build\` folder. Update the package's `Directory.Build.props` to import from local `build\` instead of the monorepo `eng\build\`.
4. Convert every `ProjectReference` to a `PackageReference`. Requires the dependency to already be published.
5. Update `<RepositoryUrl>` in the csproj.
6. Push, set up `.github/workflows/publish.yml`, tag `v0.1.0` to trigger publishing to nuget.org.

---

## 11. Enforcement

- A PR that violates any rule in §3, §4, §5.1–5.3, or §6 is rejected.
- Reviewers may ask for `dotnet format --verify-no-changes` output.
- Reviewers may require `dotnet list package --include-transitive` output to confirm the dependency graph matches §4.
