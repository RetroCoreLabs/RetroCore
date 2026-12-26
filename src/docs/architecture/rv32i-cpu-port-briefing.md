# RISC-V RV32I CPU Port — LLM Briefing

Self-contained brief for porting the RISC-V **RV32I** base integer
CPU from `Emulated.HW/RISC/CPU/RISC-V/` into a canonical NuGet CPU
package at `src/CPU/RetroCore.CPU.RiscV/`. Read this
end-to-end before writing any code. The companion skills cited
inline are authoritative — when this brief disagrees with a skill,
the skill wins.

> **Status when this brief was written (2026-05-17):**
> - Legacy implementation: `Emulated.HW/RISC/CPU/RISC-V/`
>   (`CpuRiscV.cs`, `Registers.cs`, `Instructions.cs`, the 39
>   `Instructions/*.cs` files for RV32I, plus `Instructions.CSR.cs`,
>   `Instructions.Privileged.cs`, `Instructions.RV32A.cs`,
>   `Instructions.RV32M.cs`, `Instructions.Trap.cs`,
>   `Instructions.RV32I.{Branch,Load,OP,Store}.cs`,
>   `CSRFile.cs`, `RiscVMmu.cs`, `RiscVTlb.cs`, `DisAssembler.cs`,
>   `FetchedInstruction.cs`, `Instruction.cs`,
>   `CpuRiscV.{Debug,Fetch,FetchCompressed}.cs`).
> - The legacy code claims full RV32I + partial RV32M + CSR + trap
>   + SBI + MMU + compressed (RVC) support. It is heavily annotated
>   but uses several anti-patterns the new ecosystem rejects:
>   `RegisterArray32` uses `ushort[32]` (wrong — 32-bit registers),
>   the bus is set to big-endian (`systemBus.SetEndian(Endian.BigEndian)`
>   in `CpuRiscV.cs:88`) which is wrong for the default RV32I target
>   and for the QEMU virt reference, the per-instruction handlers use
>   `Action` delegates with closures, and the CPU loop uses
>   `Action.Invoke()` dispatch via base-class indirection. The port
>   is not a verbatim lift.
> - Reference implementations: rvemu (Rust, https://book.rvemu.app/),
>   TinyEmu (Bellard, https://bellard.org/tinyemu/), official spec
>   https://riscv.org/wp-content/uploads/2019/06/riscv-spec.pdf,
>   riscv-tests official suite https://github.com/riscv/riscv-tests.
> - Option E MMU plug-in pattern is fully landed on master (see
>   SPARC `CpuState.cs:163-200` + `MemoryAccess.cs` — both quoted
>   below). The SPARC port retrofitted it after the fact and missed
>   the alt-space path; **this port must wire it from day one**.
> - Intel 8080 is the size/shape reference for a small CPU package
>   (`src/CPU/RetroCore.CPU.Intel8080/src/CpuState8080.cs`
>   is the canonical mutable-struct + public-fields shape). SPARC is
>   the freshest large-CPU reference with the dual-surface registers
>   and Option E wiring.

## Hard rules — non-negotiable (8)

1. **Option E plug-in ready from day 1.** Declare
   `CpuState.Translator` (typed
   `RetroCore.Abstractions.Cpu.IAddressTranslator?`)
   and `CpuState.PhysicalBus` (typed concrete
   `RetroCore.SystemBus.SystemBus?`) on the very first
   `CpuStateRiscV.cs` commit, even though RV32I has no architectural
   MMU. Wire `MemoryAccess.cs` three-tier dispatch (Translator →
   PhysicalBus → flat-bus fallback) from day 1, for every byte /
   half / word / instruction-fetch path. Do **NOT** repeat the SPARC
   half-retrofit pattern where the alt-space path was missed
   (commit `5612f450a` had to retrofit it). The Sv32 MMU port that
   follows (for Linux on RV32) will then drop in by setting
   `CpuState.Translator = new RV32Sv32Mmu(...)` with zero CPU-shell
   changes. Side-channel value for RV32I is the current privilege
   mode (0=U, 1=S, 3=M); pass that as `sideChannel` to
   `IAddressTranslator.Translate`.
2. **Use canonical `SystemBus` + `MachineBuilder` everywhere.** No
   `MyMemory : ISystemBus`. No `SystemBusAdapter`. The legacy
   `GenericRiscV` machine in `Emulated.Machines/RiscV/RV32I/
   MachineRiscV.cs:66` uses `SystemBusAdapter` — that is exactly
   what must NOT carry over.
3. **Little-endian.** RV32I is little-endian by default per the
   ratified spec. The legacy code sets big-endian
   (`CpuRiscV.cs:88`) — that is wrong. Use
   `cpu.Endian = Endian.LittleEndian` and `cpu.AddressMask =
   0xFFFFFFFFu`. Note: ND-500 in this repo is big-endian; do not
   confuse the two.
4. **No LINQ, no `foreach`, no closures on hot paths, no
   `Microsoft.Extensions.Logging`.** Use
   `RetroCore.Common.Logger`. The legacy file
   `Registers.cs:11` imports `System.Linq` and uses LINQ — strip it
   in the port.
5. **No Claude / AI attribution in git commits.** Per project
   `CLAUDE.md`, this is ABSOLUTE and NON-NEGOTIABLE.
6. **Preserve every comment verbatim when lifting code.** Spec
   citations, datasheet references, the long copyright/reference
   block at the top of legacy `CpuRiscV.cs:16-51`, all stay. CSR
   constant docstrings in `CSRFile.cs:37-200+` stay verbatim.
7. **All per-instruction unit tests pass + per-CPU completion
   checklist (8 points) before commit.** See "Completion checklist"
   below. No half-finished CPU port. No moving on to the machine
   port until all 8 are green.
8. **Use PowerShell on Windows for builds** — never bare bash with
   `cd /d`. The user's `CLAUDE.md` explicitly bans bash drive
   changes on Windows.

## Skills required reading (read in this order)

- `retrocore-cpu-design` — CpuState struct rules, OpADD handler
  naming, static partial class pattern, attribute-based metadata,
  delegate dispatch, 3-layer EA, purity for decode/disassembly,
  hot-path prohibitions, ref parameter pattern.
- `retrocore-cpu-porting` — the 12-phase porting sequence, file
  structure, base class contract, completion checklist, common
  pitfalls, migration mapping. **This brief follows that skill's
  structure.**
- `retrocore-cpu-test` — three-step setup/execute/assert, encoding
  helpers, per-opcode test fixture per category.
- `retrocore-cpu-mmu` — `IAddressTranslator` plug-in pattern. RV32I
  doesn't ship with an MMU but the plug-in surface MUST be wired
  on day 1 so Sv32 drops in later without touching the CPU shell.
  The 68K and SPARC ports are the canonical references.
- `retrocore-csharp` — coding standards, member ordering, naming,
  performance prohibitions, var policy, NRT, AggressiveInlining
  placement, ring buffers, no dynamic.

## ISA scope decision — RV32I v1

**In scope for the v1 port:**

| Extension | Decision | Why |
|---|---|---|
| **RV32I** base integer | ✅ MUST | 40 instructions; the ratified base. The whole point of the package. |
| Zicsr (CSR access) | ✅ MUST | CSRRW/CSRRS/CSRRC + immediate variants. Trap handling needs it. Legacy already has `Instructions.CSR.cs`. |
| Zifencei (FENCE.I) | ✅ MUST | Tiny — 1 instruction, NOP-equivalent in single-hart emulation. |
| Machine-mode privileged | ✅ MUST | mret, ecall, ebreak, mstatus / mtvec / mcause / mepc / mtval / mie / mip. Required to run anything but bare-metal toy code. The reference machine's UART test needs ecall. |
| **RV32M** mul/div | ⏳ DEFERRED to v2 | Legacy has structure-only stubs in `Instructions.RV32M.cs`. Add as one focused commit after v1 ships. Document the gap in README. |
| **RV32A** atomic | ⏳ DEFERRED to v2 | Legacy `Instructions.RV32A.cs` has partial. Only needed for SMP / Linux. |
| **RV32C** compressed | ⏳ DEFERRED to v2 | Halves the instruction stream when present (16-bit encodings). Legacy `CpuRiscV.FetchCompressed.cs` exists. Add when a target machine needs it. |
| **RV32F / RV32D** FP | ❌ NOT in v1 | No reference machine in this repo uses it. 30+ instructions + FP register file + FCSR + rounding modes is its own port. |
| **Supervisor mode** | ⏳ DEFERRED to v2 | sret, sstatus, stvec, satp, Sv32 paging. Needed for Linux but not for the Wave 2 reference machine. Add together with the Sv32 MMU plug-in. |
| **Hypervisor / Debug ext** | ❌ NOT in v1 | Out of scope. |

**Why this split:** the reference machine (`Machines.RiscV`) is a
minimal `hello.s` UART smoke target — RV32I + machine-mode + Zicsr
+ ecall is exactly enough to get that running. Adding M/A/C/F/D
balloons the test surface 4× and is not on the regression gate.
Per `feedback_finish_cpu_before_next`, ship v1 first, complete the
checklist, then iterate.

## Variant scope — one CpuLevel enum

Mirror SPARC's `CpuLevel.cs` pattern (`Nuget/RetroCoreLabs.
Emulation.CPU.SPARC/src/CpuLevel.cs:13-26`). Even though v1 only
implements one level, declare the enum from day 1 so future
extensions slot in without breaking ctors:

```csharp
namespace RetroCore.CPU.RiscV;

/// <summary>
/// RISC-V variant level for feature gating. Each level is a
/// concrete published combination (base + ratified extensions) so
/// instruction handlers can branch on it cheaply.
/// </summary>
public enum CpuLevel
{
    /// <summary>RV32I base + Zicsr + Zifencei + Machine-mode privileged. The v1 target.</summary>
    RV32I_MAFD_None = 0,

    /// <summary>RV32IM — adds RV32M mul/div. (Reserved for v2.)</summary>
    RV32IM = 1,

    /// <summary>RV32IMA — adds RV32A atomics. (Reserved for v2.)</summary>
    RV32IMA = 2,

    /// <summary>RV32IMAC — adds RV32C compressed. Common embedded target. (Reserved for v2.)</summary>
    RV32IMAC = 3,

    /// <summary>RV32GC = IMAFDC — full general-purpose. (Reserved for v3+.)</summary>
    RV32GC = 4,
}
```

Ship `RV32I_MAFD_None` only in v1. Document the deferred levels in
`CpuLevel.cs` xml-doc and `README.md` so the next agent knows where
to extend.

## Package layout

```
src/CPU/RetroCore.CPU.RiscV/
  RetroCore.CPU.RiscV.sln
  Directory.Build.props
  global.json
  nuget.config
  src/
    RetroCore.CPU.RiscV.csproj  ← see csproj template below
    docs/README.md
    CpuLevel.cs                  ← variant enum (above)
    CpuStateRiscV.cs             ← mutable struct, public fields, Translator + PhysicalBus from day 1
    RiscVRegisters.cs            ← dual-surface: [Register]-decorated properties + public CpuStateRiscV State field
    RV32IInstruction.cs          ← InstructionBase extension (opcode/funct3/funct7 metadata, cycle weight)
    RV32IFetchedInstruction.cs   ← decoded I/S/B/U/J + rs1/rs2/rd/imm/funct3/funct7 fields
    CpuRiscV.cs                  ← CpuBase + typed _regs/_inst/_disasm fields, ExecuteOne non-virtual
    CpuRiscV.Fetch.cs            ← partial: FetchInstruction, format decode
    CpuRiscV.Interrupts.cs       ← partial: CheckForInterrupt, ServiceTrap (mtvec dispatch)
    MemoryAccess.cs              ← three-tier dispatch (Translator → PhysicalBus → flat-bus) — Option E from day 1
    RiscVInstructionset.cs       ← dispatch table builder + main switch on opcode (7-bit major)
    RiscVInstructionset.OP.cs        ← OpADD, OpSUB, OpAND, OpOR, OpXOR, OpSLL, OpSRL, OpSRA, OpSLT, OpSLTU
    RiscVInstructionset.OPI.cs       ← OpADDI, OpANDI, OpORI, OpXORI, OpSLLI, OpSRLI, OpSRAI, OpSLTI, OpSLTIU
    RiscVInstructionset.Load.cs      ← OpLB, OpLH, OpLW, OpLBU, OpLHU
    RiscVInstructionset.Store.cs     ← OpSB, OpSH, OpSW
    RiscVInstructionset.Branch.cs    ← OpBEQ, OpBNE, OpBLT, OpBGE, OpBLTU, OpBGEU
    RiscVInstructionset.Jump.cs      ← OpJAL, OpJALR
    RiscVInstructionset.Upper.cs     ← OpLUI, OpAUIPC
    RiscVInstructionset.System.cs    ← OpECALL, OpEBREAK, OpFENCE, OpFENCE_I, OpMRET, OpWFI
    RiscVInstructionset.CSR.cs       ← OpCSRRW, OpCSRRS, OpCSRRC, OpCSRRWI, OpCSRRSI, OpCSRRCI
    RiscVInstructionset.Helpers.cs   ← sign-extend, format extractors (rs1/rs2/rd/funct3/funct7/imm decoders)
    CSRFile.cs                       ← M-mode CSR storage (mstatus/mtvec/mepc/mcause/mtval/mie/mip/mhartid/...)
    TrapHandling.cs                  ← RaiseException(cause, tval) / ServiceInterrupt — pure functions on CpuStateRiscV
    CpuRiscVDisassembler.cs          ← DisassemblerBase override, format-3 decoder + ABI register names
  tests/
    RetroCore.CPU.RiscV.Tests.csproj
    CpuRiscVTestFixture.cs            ← TestBus (flat 64K), LoadAndExecute helper, encoding helpers
    CpuRiscVInstructionTests.OP.cs    ← per-opcode tests for ADD/SUB/...
    CpuRiscVInstructionTests.OPI.cs   ← per-opcode tests for ADDI/...
    CpuRiscVInstructionTests.Load.cs
    CpuRiscVInstructionTests.Store.cs
    CpuRiscVInstructionTests.Branch.cs
    CpuRiscVInstructionTests.Jump.cs
    CpuRiscVInstructionTests.Upper.cs
    CpuRiscVInstructionTests.System.cs
    CpuRiscVInstructionTests.CSR.cs
    CpuRiscVDisassemblerTests.cs
    CpuRiscVExecutionTests.cs         ← multi-instruction programs (Fibonacci, sort) lifted from legacy
    CpuRiscVInheritanceTests.cs       ← CpuBase contract verification + reflection over [Register]
    CpuRiscVInterruptTests.cs         ← ecall/ebreak/mret round-trip, mtvec dispatch
    CpuRiscVPerfTests.cs              ← 1M-instruction perf gate via PerfHarness.RunAndRecord
  perf/
    perf-history.jsonl                ← committed, machine-local median compared on every run
```

Reference csproj (copy from
`src/CPU/RetroCore.CPU.SPARC/src/RetroCoreLabs.
Emulation.CPU.SPARC.csproj` — same structure, retarget the
`PackageId` / `Description` / `Tags` / `RepositoryUrl`):

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <PackageId>RetroCore.CPU.RiscV</PackageId>
    <Description>RISC-V RV32I (base integer) CPU emulator for the RetroCoreLabs emulation ecosystem.</Description>
    <RootNamespace>RetroCore.CPU.RiscV</RootNamespace>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <PackageReadmeFile>README.md</PackageReadmeFile>
    <PackageTags>emulation;cpu;riscv;rv32i;risc-v</PackageTags>
    <RepositoryUrl>https://github.com/RetroCoreLabs/Emulation.CPU.RiscV</RepositoryUrl>
    <NoWarn>CS1591;CS1570</NoWarn>
  </PropertyGroup>
  <ItemGroup>
    <InternalsVisibleTo Include="RetroCore.CPU.RiscV.Tests" />
  </ItemGroup>
  <ItemGroup>
    <None Include="docs\README.md" Pack="true" PackagePath="\" />
  </ItemGroup>
  <ItemGroup>
    <ProjectReference Include="..\..\RetroCore.Abstractions\src\RetroCore.Abstractions.csproj" />
    <ProjectReference Include="..\..\RetroCore.Common\src\RetroCore.Common.csproj" />
    <ProjectReference Include="..\..\RetroCore.CPU.Base\src\RetroCore.CPU.Base.csproj" />
    <ProjectReference Include="..\..\RetroCore.Debugger.Abstractions\src\RetroCore.Debugger.Abstractions.csproj" />
    <!-- Option-E MMU plug-in: CpuStateRiscV.PhysicalBus is typed against the concrete
         SystemBus so SystemBus.ReadPhysical*/WritePhysical* inline on the hot path. -->
    <ProjectReference Include="..\..\RetroCore.SystemBus\src\RetroCore.SystemBus.csproj" />
  </ItemGroup>
</Project>
```

The `SystemBus` `ProjectReference` is non-negotiable per the SPARC
csproj comment quoted above (`RetroCore.CPU.SPARC.
csproj:36-38`). The hot path needs the concrete type for the JIT to
inline `ReadPhysical*` / `WritePhysical*`.

## CpuState struct — mutable, public fields, packed

Follow the Intel 8080 shape (`Nuget/RetroCore.CPU.
Intel8080/src/CpuState8080.cs:39-110`) and the SPARC shape (`Nuget/
RetroCore.CPU.SPARC/src/CpuState.cs:27-247`). Pack
hot fields first for cache locality:

```csharp
using RetroCore.Abstractions;
using RetroCore.Abstractions.Cpu;

namespace RetroCore.CPU.RiscV;

/// <summary>
/// Mutable RV32I CPU state. Public fields — accessed by ref from
/// the dispatch loop and every instruction handler. No properties
/// on the hot path. No heap references other than Bus / Translator
/// / PhysicalBus (these are documented exceptions, see SPARC
/// CpuState.cs).
/// </summary>
public struct CpuStateRiscV
{
    // ── Integer register file ──────────────────────────────────
    // x0..x31. x0 is hardwired to zero; writes are silently
    // discarded by the OpXxx handlers, not enforced here.
    // (The handler checks rd == 0 before writing.) Storing the
    // bank as `fixed uint` keeps it cache-local with the rest of
    // the struct.
    public unsafe fixed uint X[32];

    // ── Program counter ─────────────────────────────────────────
    public uint PC;

    // ── Privilege mode ──────────────────────────────────────────
    // 0 = U, 1 = S, 3 = M. Side-channel for IAddressTranslator.
    public byte PrivMode;

    // ── Cycle counting ──────────────────────────────────────────
    public int Cycles;
    public long TotalInstructionsExecuted;

    // ── Halt / wait state ──────────────────────────────────────
    public StopMode stopMode;

    // ── Interrupt latches (set by external chips) ──────────────
    public int InterruptPending;
    public int InterruptMask;

    // ── Trap re-entry guard ─────────────────────────────────────
    // Set to non-zero while a trap is in flight to prevent
    // recursive trap-on-trap from the same instruction (matches
    // silicon: a fault during trap handler entry escalates to
    // double-fault behaviour; we Logger.Log and halt).
    public byte InTrap;

    // ── Currently-decoded instruction word ─────────────────────
    public uint IR;

    // ── Bus (single heap reference — documented exception) ────
    public ISystemBus Bus;

    // ── MMU plug-in (Option E, mandatory from day 1) ───────────
    // See SPARC CpuState.cs:163-200 and DOCS/Architecture/
    // sun4c-machine-port-briefing.md for the canonical shape.
    // RV32I machine-mode-only ships with Translator == null; the
    // future Sv32 MMU plug-in sets this without touching the CPU.
    public IAddressTranslator? Translator;

    // Concrete-typed for hot-path inlining of ReadPhysical*.
    public RetroCore.SystemBus.SystemBus? PhysicalBus;

    // ── Cached CSR file ────────────────────────────────────────
    // Reference-typed because CSRs are too many (4096) to inline
    // as fields. Single heap reference, allocated once.
    public CSRFile Csrs;

    // ── stopMode + SpcFlags bit definitions ─────────────────────
    public const int SPC_INTERRUPT = 1;
    public const int SPC_TRAP = 2;
}
```

Notes:

- `unsafe fixed uint X[32]` requires `<AllowUnsafeBlocks>true</AllowUnsafeBlocks>`
  in the csproj. Same pattern SPARC uses for `RegFile[MaxPhysicalRegs]`.
- `x0` enforcement lives in the handler (`if (rd != 0) State.X[rd] = v;`),
  NOT in the struct — keeps the struct branch-free.
- `PrivMode` is the side-channel for `IAddressTranslator.Translate`.
  RV32I has 3 architectural modes (0=U, 1=S, 3=M). v1 ships M only;
  S enabled when supervisor mode lands in v2.
- `CSRFile` is reference-typed because 4096 12-bit CSR addresses
  with sparse occupancy don't fit a packed struct. One heap
  reference is the documented exception.
- No `currentNumericPresentation` global — that legacy
  `Numeric.currentNumericPresentation = NumericPresentation.Hex`
  hack at `CpuRiscV.cs:83` is a process-global mutable; drop it.

## Registers class — dual-surface, [Register]-decorated

Per `nuget_dual_surface_registers.md` (memory) and SPARCRegisters
(`src/CPU/RetroCore.CPU.SPARC/src/SPARCRegisters.cs:
37-100`), expose every architectural register as a thin pass-
through property decorated with `[Register]`:

```csharp
using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;

namespace RetroCore.CPU.RiscV;

[RegisterGroup("Core", "== Program Counter ==", 1)]
[RegisterGroup("Integer", "== Integer Registers x0-x31 ==", 2)]
[RegisterGroup("CSR", "== Machine-Mode CSRs ==", 3)]
public class RiscVRegisters : RegistersBase
{
    /// <summary>Hot-path state — public mutable struct, public fields. See SPARC pattern.</summary>
    public CpuStateRiscV State;

    public RiscVRegisters() { }

    // ── Core ──────────────────────────────────────────────────
    [Register("PC", Group = "Core", DisplayOrder = 0,
             Description = "Program Counter",
             IsPC = true, IsAddressRegister = true, BitWidth = 32)]
    public override uint PC { get => State.PC; set => State.PC = value; }

    /// <summary>RISC-V has no flags register; alias FLAGS to mstatus for the generic debugger UI.</summary>
    public override uint FLAGS
    {
        get => State.Csrs.Read(CSRFile.MSTATUS);
        set => State.Csrs.Write(CSRFile.MSTATUS, value);
    }

    // ── Integer registers (ABI names per RISC-V spec) ─────────
    [Register("zero", Group = "Integer", DisplayOrder = 0, Description = "x0 — hardwired zero", IsReadOnly = true, BitWidth = 32)]
    public uint X0 { get => 0; set { /* discarded */ } }

    [Register("ra", Group = "Integer", DisplayOrder = 1, Description = "x1 — return address (link register)", BitWidth = 32)]
    public uint X1 { get => ReadX(1); set => WriteX(1, value); }

    [Register("sp", Group = "Integer", DisplayOrder = 2, Description = "x2 — stack pointer", BitWidth = 32)]
    public uint X2 { get => ReadX(2); set => WriteX(2, value); }

    [Register("gp", Group = "Integer", DisplayOrder = 3, Description = "x3 — global pointer", BitWidth = 32)]
    public uint X3 { get => ReadX(3); set => WriteX(3, value); }

    [Register("tp", Group = "Integer", DisplayOrder = 4, Description = "x4 — thread pointer", BitWidth = 32)]
    public uint X4 { get => ReadX(4); set => WriteX(4, value); }

    [Register("t0", Group = "Integer", DisplayOrder = 5, Description = "x5 — temporary t0", BitWidth = 32)]
    public uint X5 { get => ReadX(5); set => WriteX(5, value); }

    // ... x6..x31 with ABI names: t1 t2 s0/fp s1 a0..a7 s2..s11 t3..t6 ...

    // ── Machine-Mode CSRs ─────────────────────────────────────
    [Register("mstatus", Group = "CSR", DisplayOrder = 0, Description = "Machine status", IsFlagsRegister = true, BitWidth = 32)]
    public uint MStatus { get => State.Csrs.Read(CSRFile.MSTATUS); set => State.Csrs.Write(CSRFile.MSTATUS, value); }

    [Register("mtvec", Group = "CSR", DisplayOrder = 1, Description = "Machine trap vector base", BitWidth = 32)]
    public uint MTVec { get => State.Csrs.Read(CSRFile.MTVEC); set => State.Csrs.Write(CSRFile.MTVEC, value); }

    // ... mepc, mcause, mtval, mie, mip, mscratch, mhartid, misa ...

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private unsafe uint ReadX(int idx)
    {
        fixed (uint* p = State.X) { return p[idx]; }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private unsafe void WriteX(int idx, uint v)
    {
        if (idx == 0) return;  // x0 hardwired zero
        fixed (uint* p = State.X) { p[idx] = v; }
    }

    public override void ResetRegs()
    {
        State = default;
        State.Csrs = new CSRFile();
        State.PrivMode = 3;        // start in M-mode
        State.PC = 0;              // reset vector — overridden by machine if needed
    }
}
```

Notes on the dual-surface pattern:

- Hot path uses `State.X[i]` / `State.PC` directly (zero overhead).
- Debugger / DAP / reflection-based register UI uses the
  `[Register]`-decorated properties.
- The two surfaces stay in sync because the properties are
  pass-throughs. Per `feedback_release_jit_inlines_properties`
  (memory), .NET 9 Release JIT inlines auto-property get/set to
  identical machine code as direct field access. Don't refactor
  handlers from properties to fields without a Release benchmark
  proving the win.

## Instruction dispatch — small table on the 7-bit major opcode

RV32I encodings (from RISC-V Unprivileged ISA spec §2.2-2.6) all
fit one of 6 formats keyed on bits [6:0] (the 7-bit major opcode):

| Format | Major opcode patterns | Example instructions | Field layout |
|---|---|---|---|
| **R** | 0110011 (OP), 0111011 (OP-32 — RV64 only) | ADD, SUB, AND, OR, XOR, SLL, SRL, SRA, SLT, SLTU | funct7\|rs2\|rs1\|funct3\|rd\|opcode |
| **I** | 0010011 (OP-IMM), 0000011 (LOAD), 1100111 (JALR), 1110011 (SYSTEM), 0001111 (MISC-MEM) | ADDI, SLTI, ANDI, ORI, XORI, SLLI, SRLI, SRAI, SLTIU, LB, LH, LW, LBU, LHU, JALR, ECALL, EBREAK, CSRRW etc, FENCE | imm[11:0]\|rs1\|funct3\|rd\|opcode |
| **S** | 0100011 (STORE) | SB, SH, SW | imm[11:5]\|rs2\|rs1\|funct3\|imm[4:0]\|opcode |
| **B** | 1100011 (BRANCH) | BEQ, BNE, BLT, BGE, BLTU, BGEU | imm[12\|10:5]\|rs2\|rs1\|funct3\|imm[4:1\|11]\|opcode |
| **U** | 0110111 (LUI), 0010111 (AUIPC) | LUI, AUIPC | imm[31:12]\|rd\|opcode |
| **J** | 1101111 (JAL) | JAL | imm[20\|10:1\|11\|19:12]\|rd\|opcode |

**Dispatch strategy.** With only 11 distinct major opcodes, a small
switch keyed on `opcode = ir & 0x7F` is faster than a delegate
table and avoids the per-instruction `Action.Invoke()` overhead the
legacy uses (`CpuRiscV.cs:182`). For the OP / OP-IMM / SYSTEM /
MISC-MEM majors, sub-dispatch on `funct3` (and `funct7` for R-type
shifts and SUB/SRA). Two-level switch keeps the hot path in I-cache.

```csharp
// CpuRiscV.cs / RiscVInstructionset.cs (sketch only)
[MethodImpl(MethodImplOptions.AggressiveInlining)]
private static void DispatchOne(ref CpuStateRiscV cpu, uint ir)
{
    uint opcode = ir & 0x7Fu;
    switch (opcode)
    {
        case 0b0110011: DispatchOP(ref cpu, ir);     break;  // R-type ALU
        case 0b0010011: DispatchOPI(ref cpu, ir);    break;  // I-type ALU immediate
        case 0b0000011: DispatchLoad(ref cpu, ir);   break;
        case 0b0100011: DispatchStore(ref cpu, ir);  break;
        case 0b1100011: DispatchBranch(ref cpu, ir); break;
        case 0b1101111: OpJAL(ref cpu, ir);          break;
        case 0b1100111: OpJALR(ref cpu, ir);         break;
        case 0b0110111: OpLUI(ref cpu, ir);          break;
        case 0b0010111: OpAUIPC(ref cpu, ir);        break;
        case 0b0001111: DispatchMiscMem(ref cpu, ir); break;  // FENCE, FENCE.I
        case 0b1110011: DispatchSystem(ref cpu, ir);  break;  // SYSTEM (ECALL/EBREAK/CSR*/MRET/WFI)
        default:        TrapHandling.RaiseException(ref cpu, ExceptionCause.IllegalInstruction, ir); break;
    }
}
```

The second-level dispatchers (`DispatchOP`, `DispatchOPI`,
`DispatchSystem`) inline-switch on `funct3` and `funct7`. The
`OpXxx` handlers take `ref CpuStateRiscV cpu, uint ir` so the
handler does its own field-extract — no `FetchedInstruction` heap
object per instruction. Per `nuget_dual_surface_registers.md` and
the 8080 lesson (37 M instr/sec on packed struct, +66 % vs scattered
fields), pass `ref struct` everywhere.

For decode helpers (sign-extension, format-3 immediate assembly),
put pure static functions in `RiscVInstructionset.Helpers.cs`:

```csharp
internal static class FieldExtract
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ImmI(uint ir) => (int)ir >> 20;  // arithmetic shift sign-extends

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ImmS(uint ir)
        => (int)((ir & 0xFE000000u) | ((ir >> 20) & 0x1Fu) | (ir & 0xF80u) >> 7) >> 20;  // verify against spec — DO NOT trust this snippet without testing

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ImmB(uint ir)
        => ((int)((ir & 0x80000000u) >> 19)        // bit 12
         | (int)((ir & 0x00000080u) << 4)          // bit 11
         | (int)((ir >> 20) & 0x7E0)               // bits 10:5
         | (int)((ir >> 7)  & 0x1E))               // bits 4:1
         | (int)((int)ir >> 31 << 12);             // sign-extend bit 12 — verify
    // ... ImmU, ImmJ ...
}
```

> **Honest note — the immediate-decode snippets above are
> illustrative.** The RISC-V spec §2.4 has the exact bit layouts;
> implement each immediate by following the spec table literally and
> back the implementation with per-format unit tests using known
> bit patterns from the spec examples and from rvemu's test suite.

## Memory access — three-tier dispatch (mandatory day 1)

`src/MemoryAccess.cs` — verbatim port of the SPARC shape from
`src/CPU/RetroCore.CPU.SPARC/src/MemoryAccess.cs`
with RV32I particulars:

```csharp
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Cpu;
using RetroCore.Common;

namespace RetroCore.CPU.RiscV;

/// <summary>
/// Little-endian memory access for RV32I. Three-tier MMU dispatch
/// per the Option E architecture (see retrocore-cpu-mmu skill +
/// SPARC MemoryAccess.cs).
/// </summary>
internal static class MemoryAccess
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RaiseLoadFault(ref CpuStateRiscV cpu, uint vaddr, TranslationFault fault)
    {
        Logger.Log($"[RV32I MMU] Load fault VA=0x{vaddr:X8} fault={fault}", Logger.LogLevel.CPU);
        TrapHandling.RaiseException(ref cpu, ExceptionCause.LoadAccessFault, vaddr);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RaiseStoreFault(ref CpuStateRiscV cpu, uint vaddr, TranslationFault fault)
    {
        Logger.Log($"[RV32I MMU] Store fault VA=0x{vaddr:X8} fault={fault}", Logger.LogLevel.CPU);
        TrapHandling.RaiseException(ref cpu, ExceptionCause.StoreAccessFault, vaddr);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RaiseFetchFault(ref CpuStateRiscV cpu, uint vaddr, TranslationFault fault)
    {
        Logger.Log($"[RV32I MMU] Fetch fault VA=0x{vaddr:X8} fault={fault}", Logger.LogLevel.CPU);
        TrapHandling.RaiseException(ref cpu, ExceptionCause.InstructionAccessFault, vaddr);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint FetchInstruction(ref CpuStateRiscV cpu)
    {
        IAddressTranslator? t = cpu.Translator;
        if (t != null)
        {
            if (!t.Translate(cpu.PC, AccessKind.InstructionFetch, cpu.PrivMode,
                             out uint pa, out int space, out TranslationFault fault))
            {
                RaiseFetchFault(ref cpu, cpu.PC, fault);
                return 0;
            }
            return cpu.PhysicalBus!.ReadPhysical32(pa, space);
        }
        return cpu.Bus.ReadMemory32(cpu.PC);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte ReadByte(ref CpuStateRiscV cpu, uint address)
    {
        IAddressTranslator? t = cpu.Translator;
        if (t != null)
        {
            if (!t.Translate(address, AccessKind.Read, cpu.PrivMode,
                             out uint pa, out int space, out TranslationFault fault))
            { RaiseLoadFault(ref cpu, address, fault); return 0; }
            return cpu.PhysicalBus!.ReadPhysical(pa, space);
        }
        return cpu.Bus.ReadMemory(address);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteByte(ref CpuStateRiscV cpu, uint address, byte value)
    {
        IAddressTranslator? t = cpu.Translator;
        if (t != null)
        {
            if (!t.Translate(address, AccessKind.Write, cpu.PrivMode,
                             out uint pa, out int space, out TranslationFault fault))
            { RaiseStoreFault(ref cpu, address, fault); return; }
            cpu.PhysicalBus!.WritePhysical(pa, space, value);
            return;
        }
        cpu.Bus.WriteMemory(address, value);
    }

    // ... ReadHalf / WriteHalf / ReadWord / WriteWord mirror the
    // SPARC shape exactly. All little-endian by spec.
}
```

**Critical details that the SPARC port had to retrofit:**

- Every load / store / instruction fetch goes through the same
  dispatch. If you skip the translator for ANY path, the Sv32 plug-
  in won't work and you'll have to retrofit later (the SPARC alt-
  space mistake).
- `sideChannel` carries `cpu.PrivMode`. The `IAddressTranslator`
  contract (`Abstractions/Cpu/IAddressTranslator.cs:101`) explicitly
  documents this is "FC0-FC2 on 68K, ASI on SPARC, 0 elsewhere" — for
  RV32I we use 0..3 for privilege. Document this in the CpuState
  xml-doc.
- `Logger.Log` on fault (`NoInlining` to keep the slow path out of
  the hot one).
- Misaligned access is its own check: RV32I requires
  `LoadAddressMisaligned` / `StoreAddressMisaligned` /
  `InstructionAddressMisaligned` exceptions when the address isn't
  naturally aligned (spec §2.6). The handler that calls
  `MemoryAccess.ReadWord` is responsible for the alignment check
  before dispatch; `MemoryAccess` itself stays branch-minimal.

## Exception / interrupt model

RV32I uses CSR-based trap dispatch (spec Privileged ISA §3.1):

| CSR | Purpose |
|---|---|
| `mstatus` | Global interrupt enable (MIE), previous interrupt enable (MPIE), previous priv mode (MPP) |
| `mtvec`  | Trap vector base + mode (0=direct, 1=vectored) |
| `mepc`   | Exception PC (where the trap occurred) |
| `mcause` | Cause code: bit 31 = interrupt (1) vs exception (0); bits [30:0] = cause |
| `mtval`  | Trap value (faulting address, instruction bits, etc.) |
| `mie`    | Per-source interrupt enable bits (MTIE timer, MSIE software, MEIE external) |
| `mip`    | Per-source interrupt pending bits |

Trap flow in `TrapHandling.cs` (lift from legacy
`Instructions.Trap.cs:87-100+`):

```
1. Capture: mepc ← PC, mcause ← cause, mtval ← tval
2. mstatus.MPIE ← mstatus.MIE, mstatus.MIE ← 0, mstatus.MPP ← PrivMode
3. PrivMode ← M (trap always to M-mode in v1; supervisor delegation deferred)
4. PC ← mtvec.base (direct mode) or mtvec.base + 4*cause (vectored for interrupts only)
```

`MRET` reverses it:
```
1. PrivMode ← mstatus.MPP
2. mstatus.MIE ← mstatus.MPIE, mstatus.MPIE ← 1
3. PC ← mepc
```

`CheckForInterrupt()` (in `CpuRiscV.Interrupts.cs`):

```csharp
// Called at every instruction boundary. Sampling the latch here
// matches RISC-V trap-on-instruction-boundary semantics.
if ((cpu.Csrs.Read(MSTATUS) & MSTATUS_MIE) == 0) return;
uint pending = cpu.Csrs.Read(MIP) & cpu.Csrs.Read(MIE);
if (pending == 0) return;
// Priority: external > software > timer per spec §3.1.9
int cause = HighestPriorityBit(pending);
TrapHandling.ServiceInterrupt(ref cpu, (uint)cause | 0x80000000u);
```

External chips (UART, CLINT) raise interrupts by setting bits in
`mip` (CLINT writes MTIP for timer; PLIC writes MEIP for external).
The CSR write API lives in `CSRFile.cs`.

## Test pattern — three-step setup/execute/assert

Per `retrocore-cpu-test`, one test fixture per category. Test
helpers in `CpuRiscVTestFixture.cs`:

```csharp
[TestFixture]
public abstract class CpuRiscVTestFixture
{
    protected TestBus _bus = null!;        // flat 64 KB byte array : ISystemBus
    protected CpuRiscV _cpu = null!;

    [SetUp]
    public virtual void SetUp()
    {
        _bus = new TestBus(64 * 1024);
        _cpu = new CpuRiscV(_bus, CpuLevel.RV32I_MAFD_None);
        _cpu.Reset();
    }

    /// <summary>Encode an R-type instruction.</summary>
    protected static uint EncR(uint opcode, uint rd, uint funct3, uint rs1, uint rs2, uint funct7)
        => opcode | (rd << 7) | (funct3 << 12) | (rs1 << 15) | (rs2 << 20) | (funct7 << 25);

    /// <summary>Encode an I-type instruction.</summary>
    protected static uint EncI(uint opcode, uint rd, uint funct3, uint rs1, int imm)
        => opcode | (rd << 7) | (funct3 << 12) | (rs1 << 15) | ((uint)imm & 0xFFFu) << 20;

    /// <summary>Write a single instruction at address 0 and execute it.</summary>
    protected void LoadAndExecute(uint instructionWord)
    {
        _bus.WriteWord(0, instructionWord);
        _cpu.Registers.State.PC = 0;
        _cpu.ExecuteOne();
    }

    // ... EncS, EncB, EncU, EncJ ...
}
```

Per-opcode tests in `CpuRiscVInstructionTests.OP.cs`:

```csharp
[TestFixture]
public class CpuRiscV_OP_Tests : CpuRiscVTestFixture
{
    [Test]
    public void OpADD_AddsTwoRegisters_WritesRd()
    {
        // arrange
        _cpu.Registers.State.X[5] = 7;
        _cpu.Registers.State.X[6] = 35;
        // ADD x7, x5, x6 — opcode=0110011 funct3=000 funct7=0000000
        uint instr = EncR(0b0110011, 7, 0b000, 5, 6, 0b0000000);
        // act
        _bus.WriteWord(0, instr);
        _cpu.Registers.State.PC = 0;
        _cpu.ExecuteOne();
        // assert
        Assert.That(_cpu.Registers.State.X[7], Is.EqualTo(42u));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(4u));
    }

    [Test]
    public void OpADD_RdEqualsZero_IsDiscarded()
    {
        _cpu.Registers.State.X[5] = 7;
        _cpu.Registers.State.X[6] = 35;
        // ADD x0, x5, x6 — write to x0 must be discarded
        uint instr = EncR(0b0110011, 0, 0b000, 5, 6, 0b0000000);
        LoadAndExecute(instr);
        Assert.That(_cpu.Registers.State.X[0], Is.EqualTo(0u),
            "x0 must remain zero after attempted write");
    }

    // ... SUB, AND, OR, XOR, SLL, SRL, SRA, SLT, SLTU ...
}
```

Minimum per-category test counts (each must exist):

| Category | Min tests |
|---|---|
| OP (R-type ALU) | 10 instructions × 3 cases each = 30 |
| OPI (I-type ALU) | 9 instructions × 3 cases = 27 |
| Load | 5 × 3 (aligned, signed/unsigned, misaligned trap) = 15 |
| Store | 3 × 3 = 9 |
| Branch | 6 × 4 (taken, not-taken, forward, backward) = 24 |
| Jump | 2 × 3 (JAL, JALR, return-from-call round-trip) = 6 |
| Upper | 2 × 2 = 4 |
| System | ECALL/EBREAK/MRET round-trip, FENCE.I = 6 |
| CSR | 6 × 2 (read-modify-write semantics, x0 elision) = 12 |
| Disassembler | one per format = 6 |
| Inheritance | CpuBase contract + reflection = 6 |
| Interrupt | mtvec dispatch (timer + software + external) = 6 |
| Execution | multi-instruction Fibonacci + simple loop = 4 |
| Perf | 1 (the gate) |

Total floor: ~155 tests. The legacy `LoadMemoryTest` / `LoadFibonacciProgram` /
`LoadSortingProgram` programs in `MachineRiscV.cs:217-498` are pre-canned
multi-instruction sequences perfect for `CpuRiscVExecutionTests.cs` —
lift the byte patterns verbatim with their `// XX: instruction; comment`
annotations preserved.

### riscv-tests integration (optional, recommended)

The official https://github.com/riscv/riscv-tests suite provides
canonical per-instruction `.elf` tests. They're the gold standard
but require an ELF loader and a HTIF / `tohost` mechanism for
pass/fail reporting. **Defer to v2** — riscv-tests integration is
its own commit. For v1, the in-source per-opcode fixtures above are
sufficient.

## Disassembler

`CpuRiscVDisassembler.cs` extends `DisassemblerBase`. The legacy
`DisAssembler.cs` is ~600 lines and already handles all six formats
correctly; the port should preserve its formatting choices:

- ABI register names by default: `zero, ra, sp, gp, tp, t0..t6,
  s0..s11, a0..a7`. Provide a constructor flag to switch to
  numeric `x0..x31` when the user prefers.
- Memory operands: `lw a0, 8(sp)` — offset in decimal, base in
  parens.
- Branch targets: `bne x1, x2, +12` (PC-relative, signed decimal).
- LUI / AUIPC: print the immediate in hex (`lui sp, 0x1`).
- ECALL / EBREAK / FENCE: no operands.
- CSR instructions: `csrrw x0, mstatus, x1` — CSRs by symbolic name
  from `CSRFile.cs` constants.

`Disassemble(uint start, uint end)` returns a
`Dictionary<uint, string>` keyed on instruction address.
`DisassembleSingleInstruction(uint addr)` returns the formatted
line for one instruction.

Tests in `CpuRiscVDisassemblerTests.cs` — one per format with a
known bit pattern from the spec or rvemu.

## Performance gate — 1M instr/sec floor, JSONL history

Mirror `src/CPU/RetroCore.CPU.SPARC/tests/SPARCPerfTests.cs`
(or the canonical 8080 perf test) and the porting-skill template
verbatim:

```csharp
using RetroCore.CPU.Base.Perf;
using NUnit.Framework;
using System.IO;

namespace RetroCore.CPU.RiscV.Tests;

[TestFixture, Category("Performance")]
public class CpuRiscVPerfTests
{
    private const string CpuPackage = "RetroCore.CPU.RiscV";
    private const string CpuLevelName = "RV32I";
    private const int InstructionCount = 1_000_000;
    private const double AbsoluteFloor = 1_000_000.0;

    [Test]
    public void Perf_TightAddiLoop_MeetsFloorAndRecordsHistory()
    {
        TestBus bus = new TestBus(64 * 1024);
        CpuRiscV cpu = new CpuRiscV(bus, CpuLevel.RV32I_MAFD_None);
        cpu.Reset();

        // Fill the first 256 bytes with ADDI x1, x1, 1 ; PC wraps each cycle.
        uint addi = EncI(0b0010011, 1, 0b000, 1, 1);
        for (uint a = 0; a < 256; a += 4) bus.WriteWord(a, addi);

        string perfFolder = PerfRecorder.ResolvePerfFolder(
            Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..","..","..","..")));

        PerfRunOutcome outcome = PerfHarness.RunAndRecord(
            cpuPackage: CpuPackage,
            cpuLevel: CpuLevelName,
            benchmarkName: "TightLoopADDI",
            perfFolder: perfFolder,
            executeOne: () => { cpu.Registers.State.PC &= 0xFCu; cpu.ExecuteOne(); },
            instructionCount: InstructionCount);

        Assert.That(outcome.Result.InstructionsPerSecond, Is.GreaterThan(AbsoluteFloor),
            "RV32I CPU must sustain > 1M instr/sec on commodity hardware.");
    }
}
```

**Rules** (from `feedback_perf_gate_machine_adaptive` and the
porting skill):

- `PerfHarness.RunAndRecord` is mandatory. Do not roll your own
  `Stopwatch` loop.
- `CpuLevelName` is exactly `"RV32I"` (stable short string).
- Commit `perf/perf-history.jsonl` so future runs get a machine-
  local median to compare against.
- Only the absolute `> 1M instr/sec` floor is a hard gate;
  median-comparison outcome is informational because perf data is
  noisy.

## 8-point CPU completion checklist

Every point MUST be green before the port commit lands:

- [ ] **Build clean** — 0 errors, 0 warnings (SourceLink warning OK)
- [ ] **All per-instruction unit tests pass** — ~155 tests, zero
      regressions, no `[Ignore]` annotations on RV32I core opcodes
- [ ] **`CpuRiscV : CpuBase`** — typed fields (`_regs`, `_inst`,
      `_disasm`), `Reset()` calls `base.Reset()`, `ExecuteOne`
      non-virtual on the concrete class
- [ ] **`RiscVRegisters : RegistersBase`** — `[RegisterGroup]` on
      the class, `[Register]` on every architectural register
      (PC + x0..x31 + machine CSRs), `CpuRegisters` field set in
      the CPU ctor
- [ ] **`CpuRiscVInheritanceTests`** — `cpu is CpuBase`, `Bus`
      matches ctor arg, `Reset()` clears base state, `CpuRegisters`
      is concrete `RiscVRegisters`, reflection discovers every
      `[Register]` property, register groups are ordered, the
      Option E plug-in fields (`Translator`, `PhysicalBus`) exist
      on `State`
- [ ] **1M-instruction perf test** — `PerfHarness.RunAndRecord`,
      hard floor `> 1M instr/sec`, `perf-history.jsonl` committed
- [ ] **README + CHANGELOG** — list register groups, perf baseline,
      ISA scope (what's in v1, what's deferred), Option E status
      ("Translator plug-in surface present, no built-in MMU")
- [ ] **Single focused commit** — entire CPU port in one commit;
      no partial states; subject prefix `CPU.RiscV:`

## What you can defer

Out of scope for v1 — explicitly leave for follow-up commits:

- **RV32M / RV32A / RV32C / RV32F / RV32D extensions.** Legacy has
  partial M/A/C; lift them in dedicated follow-up commits, each as
  its own focused commit with its own per-instruction tests. v2
  adds RV32IMA, v3 adds RV32IMAC, v4+ adds FP.
- **Supervisor mode** (sret, sstatus, stvec, satp). Needed only
  for Linux. v2 ships it together with the Sv32 MMU.
- **Sv32 MMU.** v2 port lives in `Chips.RiscV` (a new package, if
  it doesn't exist yet) as `RV32Sv32Mmu : IAddressTranslator`. The
  CPU shell needs zero changes — that's the entire point of Option
  E. Survey first to see if `Chips.RiscV` already exists; if not,
  scaffold it as part of v2.
- **PLIC / CLINT chips.** These belong in `Chips.RiscV`, not in
  the CPU package. Legacy implementations in
  `Emulated.HW/RISC/CPU/RISC-V/RiscVPlic.cs` and `RiscVClint.cs`
  are good starting points but bundled with the CPU there —
  separate them on the port.
- **SBI** (Supervisor Binary Interface). Legacy `RiscVSbi.cs`
  intercepts S-mode ECALL for console / timer / shutdown. Needed
  for Linux but not for the v1 hello-world UART machine. v2 +
  supervisor mode.
- **VirtIO block device.** Legacy `RiscVVirtIOBlock.cs`. Out of
  scope.
- **Debug extension** (Sdext / Sdtrig). Out of scope.
- **riscv-tests official suite integration.** Optional; v2.

## What you MUST NOT defer

- **Any of the 8 completion-checklist points above.**
- **The Option E plug-in surface on `CpuState`.** Even without an
  MMU, declare `Translator` + `PhysicalBus` fields from the first
  commit. The cost is zero (null check on every access; one
  predicted branch) and it removes the future retrofit.
- **The three-tier dispatch in `MemoryAccess.cs`.** Wire all six
  paths (`ReadByte`, `WriteByte`, `ReadHalf`, `WriteHalf`,
  `ReadWord`, `WriteWord`, `FetchInstruction`) on day 1. The SPARC
  port's mistake was wiring only some; do not repeat it.
- **The little-endian setting.** RV32I is little-endian. The legacy
  big-endian setting in `CpuRiscV.cs:88` is a bug that masquerades
  as a configuration choice. Override it.
- **The CSR file.** Even though most CSRs are unused in v1, the
  ones the trap handler needs (`mstatus`, `mtvec`, `mepc`,
  `mcause`, `mtval`, `mie`, `mip`, `mhartid`, `misa`) MUST be
  present and readable / writable per spec.
- **The x0-write-discard discipline.** Every handler that writes
  rd must check `if (rd != 0)` before storing. Test it.

## Honest unknowns to flag before committing

Survey first; if any of these block progress, stop and ask the user:

1. **Whether `Chips.RiscV` exists on master.** The directory list
   command in this session failed for that path. If it doesn't
   exist, the v2 MMU / PLIC / CLINT port will scaffold it; v1 is
   not affected because the reference machine in
   `Machines.RiscV` will inline a minimal UART / CLINT
   implementation (see the machine briefing).
2. **Whether `RetroCore.CPU.Base.Perf.PerfHarness`
   accepts `void executeOne()` or a different signature.** The
   porting skill quotes `executeOne: () => cpu.ExecuteOne()`;
   verify by reading the actual class on master.
3. **Whether the immediate-decode helpers in the snippet above are
   bit-exact.** They are illustrative, not verified. Implement
   each by following spec §2.4 literally and test with known
   patterns. RV32I immediate encoding is one of the
   trickier-than-it-looks parts of the spec.
4. **Exact ECALL behaviour in M-mode.** Spec says it raises
   `EnvironmentCallFromMMode` (cause = 11). Legacy
   `Instructions.Trap.cs:97-101` short-circuits S-mode ECALL to
   the SBI handler; that's S-mode-only and not applicable in v1.
5. **WFI semantics.** Spec allows WFI to be implemented as NOP.
   Legacy has it; simplest v1 is `NOP + advance PC` and document
   it.
6. **FENCE / FENCE.I in single-hart emulation.** Both are NOPs in
   v1 (no concurrent accesses, no I-cache to invalidate). Document
   in the handler comment.
7. **`ExceptionCause` enum location.** Legacy nests it inside
   `partial class Instructions` (`Instructions.Trap.cs:46`).
   Hoist to a top-level enum in `TrapHandling.cs` per
   `retrocore-csharp` member ordering / nesting rules.
8. **Whether legacy `RiscText.cs` is needed.** Probably a string
   table for disassembly. Inspect; if it duplicates the
   disassembler's static format strings, drop it; otherwise lift
   verbatim.

## Stop and ask

Do not guess. Stop and ask when:

- Any existing CPU test fixture in the repo fails after your
  commit. The new code is wrong (memory
  `feedback_never_change_unit_tests`).
- You find yourself wanting to add Microsoft.Extensions.Logging
  or any other logger that isn't `Common.Logger`.
- You find yourself wanting to subclass `ISystemBus` or wrap it.
- The 1M instr/sec perf gate fails on commodity hardware. The
  hot path is likely allocating per instruction; profile with
  `dotnet-trace` before tuning.
- The spec disagrees with rvemu / TinyEmu / a legacy handler.
  Spec wins; cite the section number in the commit message.
- A previously-committed sibling package (`Chips.RiscV`,
  `Machines.RiscV`) starts referencing CPU.RiscV before v1 is
  shipped. The dependency direction is one-way.

## Commit cadence

Use **Intel 8080** as the reference cadence — small, focused CPU
port, one commit per logical unit, full checklist before next CPU:

1. Package scaffolding — sln, csproj, Directory.Build.props,
   README, CHANGELOG. Empty package builds.
2. `CpuLevel.cs` + `CpuStateRiscV.cs` (Translator + PhysicalBus
   fields on day 1) + `RiscVRegisters.cs` (dual surface, all
   `[Register]` properties for x0..x31 + PC).
3. `CSRFile.cs` lifted from legacy with verbatim XML comments.
4. `RV32IFetchedInstruction.cs` + `RV32IInstruction.cs` +
   `FieldExtract` helpers + `RiscVInstructionset.cs` dispatch
   skeleton (`DispatchOne` switch on opcode).
5. `MemoryAccess.cs` three-tier (Option E) — all six paths.
6. `CpuRiscV.cs` + `.Fetch.cs` + `.Interrupts.cs`. ExecuteOne
   non-virtual. `Reset()` calls `base.Reset()`.
7. `TrapHandling.cs` — RaiseException, ServiceInterrupt, MRET.
8. Instruction handlers in nine partial files (OP, OPI, Load,
   Store, Branch, Jump, Upper, System, CSR). Each commit MUST be
   accompanied by its matching `CpuRiscVInstructionTests.*.cs`
   fixture green.
9. `CpuRiscVDisassembler.cs` + `CpuRiscVDisassemblerTests.cs`.
10. `CpuRiscVInheritanceTests.cs` — CpuBase contract verification.
11. `CpuRiscVExecutionTests.cs` — multi-instruction Fibonacci +
    sort programs from legacy.
12. `CpuRiscVPerfTests.cs` + first `perf-history.jsonl` row.
13. README + CHANGELOG completed with perf baseline, ISA scope,
    Option E status.

If a step grows beyond ~30 minutes of work, sub-split. Status
update after each commit — one-paragraph summary in chat: what
landed, test count + green/red, what's next. Don't push to
remote without explicit user authorization.

If any of the 8 completion-checklist points slips, revert and
finish before continuing. Per `feedback_finish_cpu_before_next`,
no half-finished ports.

## Final deliverable

When v1 is on master:

1. Table of commits with SHAs and one-line subjects.
2. Test count across `Cpu*.Tests` (per-category + inheritance +
   interrupt + execution + perf gate).
3. Per-instruction coverage table: 40 RV32I + 6 CSR + 4 system =
   50 opcodes, each with N test cases.
4. Perf gate measurement (instr/sec, ns/instr) on the dev machine.
5. JSONL history file path
   (`src/CPU/RetroCore.CPU.RiscV/perf/perf-history.jsonl`).
6. Honest list of unknowns / blockers encountered.
7. Recommended next package — almost certainly
   `Machines.RiscV` (Wave 2 minimal reference machine, see
   companion brief `rv32i-machine-port-briefing.md`).

## Cross-references

- **Companion brief**: `DOCS/Architecture/rv32i-machine-port-briefing.md`
  — the minimal reference machine that depends on this CPU.
- **Spec**: RISC-V Unprivileged ISA v2.2
  https://riscv.org/wp-content/uploads/2017/05/riscv-spec-v2.2.pdf
  + Volume II Privileged ISA v1.12
  https://github.com/riscv/riscv-isa-manual/releases/download/Priv-v1.12/riscv-privileged-20211203.pdf
- **Legacy source**: `Emulated.HW/RISC/CPU/RISC-V/` (38 files,
  see status block above for the full inventory).
- **Legacy `.claude/CLAUDE.md`** inside the legacy folder claims
  the CPU is "production-ready"; treat with skepticism — the test
  suite is "TestRiscVBasic" only, not per-opcode (memory of the
  `.claude/CLAUDE.md` is in this session's system reminder).
- **Canonical CPU patterns**: Intel 8080 at
  `src/CPU/RetroCore.CPU.Intel8080/src/` (small),
  SPARC at `src/CPU/RetroCore.CPU.SPARC/src/`
  (large + Option E reference).
- **Option E contract**: `src/Core/RetroCore.Abstractions/
  src/Cpu/IAddressTranslator.cs:91-173`.
- **MMU plug-in skill**: `retrocore-cpu-mmu`.
- **Reference C emulator (annotated walkthrough)**:
  https://fmash16.github.io/content/posts/riscv-emulator-in-c.html
- **Reference Rust emulator (book)**: https://book.rvemu.app/
- **Reference C emulator (TinyEmu)**: https://bellard.org/tinyemu/
- **Official tests**: https://github.com/riscv/riscv-tests
- **Memory entries to consult**: `nuget_dual_surface_registers.md`,
  `nuget_cpu_base_architecture.md`, `nuget_cpu_construction_pattern.md`,
  `nuget_perf_tracking_requirement.md`,
  `feedback_release_jit_inlines_properties.md`,
  `feedback_perf_gate_machine_adaptive.md`,
  `feedback_finish_cpu_before_next.md`,
  `feedback_never_change_unit_tests.md`,
  `feedback_never_subclass_isystembus.md`,
  `feedback_no_ilogger_use_purpose_built_logger.md`,
  `feedback_cpu_hot_path_non_virtual.md`,
  `feedback_no_async.md`.
