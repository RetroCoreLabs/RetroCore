# MMU vs. Canonical SystemBus — Pattern Review

Scope: resolve the contradiction between the "GOLDEN RULE — never subclass `ISystemBus`,
always use `MachineBuilder`" and the same skill's "Pattern B — Memory implements ISystemBus
directly" for MMU machines.

---

## 1. Verified findings

- **Golden rule wording exists and is explicit.** "NEVER subclass `ISystemBus`" and "If
  the builder cannot express what the machine needs, **extend the builder**" — verified at
  `C:\Users\ronny\.claude\skills\retrocore-machine-integration\skill.md:18-27` and again at
  the DO-NOT summary `skill.md:282`.
- **Pattern B is documented in the same file as a "VALID IMPLEMENTATION".** Verified at
  `C:\Users\ronny\.claude\skills\retrocore-machine-integration\skill.md:636-661`,
  describing `public partial class MyMachineMemory : MachineMemory, ISystemBus` and naming
  Sun-2 and ND-100 as canonical examples.
- **MachineBuilder already supports memory-spaces.** Verified at
  `src\Core\RetroCore.SystemBus\src\MachineBuilder.cs:59-61` (per-space
  dictionaries) and the public verb chain `.Memory().Space(int,string).Ram/.Rom/.Device/.Chip`
  on `src\Core\RetroCore.SystemBus\src\SpaceMemoryBuilder.cs:32-105`.
- **`SystemBus` exposes a post-translation physical API.** `ConfigureMemorySpaces`,
  `InstallSpaceFastMemory`, `GetSpaceMapper`, and the inlined fast-path
  `ReadPhysical/WritePhysical/ReadPhysical16/WritePhysical16/ReadPhysical32/WritePhysical32`
  are all `public` on `SystemBus`. Verified at
  `src\Core\RetroCore.SystemBus\src\SystemBus.cs:683-907`.
- **A working hybrid already exists in Sun-2.** `MachineSun2Memory` is declared
  `partial class MachineSun2Memory : MachineMemory, ISystemBus` at
  `Emulated.Machines\Sun\Sun2\MachineSun2Memory.cs:315`. It holds a `SystemBus? _physicalBus`
  field at `:339`, set from `MachineSun2.ConfigurePhysicalBus` which uses
  `new MachineBuilder().WithMachine(this).Memory().Space(0,"OBMEM")...Build()` — verified at
  `Emulated.Machines\Sun\Sun2\MachineSun2.cs:317-371`. Post-MMU dispatch goes through
  `_physicalBus.ReadPhysical/ReadPhysical16/WritePhysical/WritePhysical16` —
  `MachineSun2Memory.cs:914-1099`.
- **`SystemBus` is `public class`, not sealed.** Verified at
  `src\Core\RetroCore.SystemBus\src\SystemBus.cs:37` ("`public class SystemBus : ISystemBus`").
  The golden rule therefore forbids _subclassing_ by convention; the compiler allows it.
- **Sun-3 currently uses `SystemBusAdapter`.** Verified at
  `Emulated.Machines\Sun\Sun3\MachineSun3.cs:265` (`ISystemBus bus = new SystemBusAdapter(_mem);`).
- **Sun-4 uses `SystemBusAdapter`.** Verified at
  `Emulated.Machines\Sun\Sun4\MachineSun4.cs:361`.
- **Atari ST uses `SystemBusAdapter`.** Verified at
  `Emulated.Machines\Atari\AtariST\AtariSTMachine.cs:116`.
- **Mac 128 / Macintosh uses `SystemBusAdapter`.** Verified at
  `Emulated.Machines\Apple\Machintosh\MachineMachintosh.cs:162`.
- **Mac IIci uses `SystemBusAdapter`.** Verified at
  `Emulated.Machines\Apple\MacII\MachineMacIIci.cs:134`.
- **ND-100 is Pattern B (no adapter).** `public class ND100Memory : MachineMemory, ISystemBus`
  at `Emulated.Machines\ND\ND100\ND100Memory.cs:69`, full ISystemBus surface implemented at
  `:428-540`. ND-100 does not use 8-bit IO; it throws `NotSupportedException` for
  `ReadIO/WriteIO` and uses 16-bit word IO instead — `:476-479`.
- **Sun-3 uses 68K FunctionCode side-channel.** Code comment at
  `Emulated.Machines\Sun\Sun3\MachineSun3Memory.cs:57-77` enumerates FC=1..6 behaviour and
  states "FC=3 (Control Space) → Bypasses MMU — direct access to MMU/control registers".
- **Sun-4 has a real two-level MMU.** `byte[,] _segmap` and `uint[,] _pagemap` declared at
  `Emulated.Machines\Sun\Sun4\MachineSun4Memory.cs:195-196`, allocated at `:282-283`.
- **`SystemBusAdapter` is marked `[Obsolete]`.** Verified statement at
  `skill.md:590` ("`SystemBusAdapter` is deprecated (`[Obsolete]` in
  `Emulated.HW/Common/Chips/SystemBusAdapter.cs`)"); I did not open that file to re-check
  the attribute, so the obsolescence itself is "documented" rather than "code-verified".
- **MachineBase debugger contract carves out a virtual hook.** "MMU-equipped machines ...
  override to also wire the MMU's virtual-memory pre-translation event into
  `IWatchpointManager.OnVirtualMemoryAccessed`" — `skill.md:131-134`, matched by
  `MachineBase.AttachDebugger` being `public virtual` per
  `src\Core\RetroCore.Machines.Base\src\MachineBase.cs:504`.

## 2. Assumptions / open questions

- I assume the canonical example machines listed in `skill.md` (`Tiki100Machine`,
  `AppleIIMachine`, `Dragon32Machine`) compile and run today — needs confirmation if
  they're load-bearing for the recommendation.
- I assume the 1500+ MC68K test claim from the prompt is accurate — I did not run the
  test suite. The number is used qualitatively only.
- I assume `[Obsolete]` on `SystemBusAdapter` produces a warning, not an error, in the
  current repo — based on the fact that 17 machines still compile while using it. Not
  re-verified in code.
- I did not open `Emulated.HW\Sun\MMU\Sun3\Sun3MMU.cs` end-to-end; the FC mapping is
  taken from the file header comment block in `MachineSun3Memory.cs`.
- I did not exhaustively read all 2799 lines of `MachineSun3Memory.cs` nor the 1018-line
  Sun-3x partial — the MMU-vs-bank-switcher classification below is based on file-header
  documentation + the file count / type evidence (e.g. PMMU mention for Sun-3x).
- I did not verify whether the existing `MachineBuilder.Space()` path is currently used
  by any machine other than Sun-2 — Sun-2 is the only `.Space(` hit in
  `Emulated.Machines\Sun`.
- The 68K NuGet's actual call site setting `cpu.FunctionCode` before each bus access
  (quoted in `skill.md:556`) I did not re-verify in CPU source.

## 3. Machine survey

**Sun-2 (MC68010 + Sun-2 MMU).** (a) Real MMU — context segment maps with 4 memory
spaces (OBMEM/OBIO/MBMEM/MBIO). (b) **Hybrid**: the memory class is Pattern B
(`MachineSun2Memory : MachineMemory, ISystemBus` — `MachineSun2Memory.cs:315`) **but**
the post-translation physical side is a canonical `SystemBus` built through
`MachineBuilder.Memory().Space(...)` — `MachineSun2.cs:317-371`. (c) Intercept is
inside the memory class on every access: MMU produces `(physicalAddr, memSpace)`, then
`_physicalBus.ReadPhysical(physAddr, memSpace)` dispatches —
`MachineSun2Memory.cs:914-1099`. (d) Yes, FC side-channel — `MachineSun2Memory.cs`
contains `CpuGetFunctionCode() => _cpuRegs!.FunctionCode` per `skill.md:559`.

**Sun-3 (MC68020 + Sun-3 custom MMU, 28-bit VA, FC=3 control space).** (a) Real MMU
with context/segment/PMEG/page maps in `Sun3MMU` (`Emulated.HW\Sun\MMU\Sun3\Sun3MMU.cs:89`).
(b) Pattern A-but-legacy — `MachineSun3Memory : MachineMemory` (not ISystemBus), wrapped
by `SystemBusAdapter` at `MachineSun3.cs:265`. (c) Intercept inside `MachineSun3Memory`
on every access; FC=3 bypasses translation, FC=6 may bypass during boot
(`MachineSun3Memory.cs:57-77`). (d) Yes — reads `_cpu.FunctionCode` (per file-header
contract).

**Sun-3x (MC68030 + integrated PMMU, 32-bit VA).** (a) Real MMU — uses the 68030's
on-chip PMMU programmed via `PMOVE`/`PFLUSH`. (b) Same as Sun-3 — `partial class
MachineSun3Memory` in `MachineSun3Memory.Sun3x.cs:155`, behind the same
`SystemBusAdapter`. (c) Intercept inside the memory class; PMMU is disabled at reset
so early boot is direct physical (`MachineSun3Memory.Sun3x.cs:22-28`). (d) Yes —
FC=5/6/7 still distinguished, no FC=3 control space.

**Sun-4 (SPARC + Sun-4c MMU, two-level seg/page).** (a) Real MMU — `_segmap[context,
seg]`, `_pagemap[pmeg, page]` at `MachineSun4Memory.cs:195-196,282-283`. (b) Pattern
A-but-legacy — `MachineSun4Memory : MachineMemory` (`:141`), wrapped by
`SystemBusAdapter` at `MachineSun4.cs:361`. (c) Intercept inside the memory class; ASI
selects translation mode or bypass (skill.md SPARC table at lines 471-484). (d) Yes —
SPARC `ActiveASI` side-channel.

**ND-100 (Norsk Data custom paging).** (a) Real MMU — custom paging system referenced
extensively in the file header. I did not verify the page-table layout in code. (b)
Pattern B — `ND100Memory : MachineMemory, ISystemBus` (`ND100Memory.cs:69`), all 16/32
methods implemented as explicit interface methods at `:428-540`. (c) Intercept inside
the memory class; ND-100 uses 16-bit word IO via `_ioPortMapper16`. (d) No FC/ASI
analogue; mode bits are read from CPU state but not through the side-channel pattern
documented for 68K/SPARC.

**Atari ST (MC68000 + Glue/MMU memory controller).** (a) **Not a real MMU** — only a
memory controller that decodes regions to RAM/ROM/IO; there is no virtual-to-physical
translation, no page table, no TLB. Verified: `MMU|TLB|PageTable|Translate` returns 3
hits in `AtariSTMemory.cs`, all in comment/identifier strings (not translation code);
the class is just `AtariSTMemory : MachineMemory` (`:68`) with a `_busAddressMask =
0x00FFFFFF` (`:77`). (b) Pattern A-but-legacy — `SystemBusAdapter` at
`AtariSTMachine.cs:116`. (c) N/A. (d) No FC consumption verified.

**Macintosh (Mac 128 / SE / SE/30 family).** (a) Mixed — Mac 128/Plus/SE = 68000 with
NO MMU; SE/30 = 68030 with on-chip PMMU. `MachineMachintosh.cs:113` confirms SE/30
has "built-in PMMU, 68882 FPU". The current `MachineMac128Memory` (`:140`,
`MachineMac128Memory : MachineMemory`) handles all variants. **I did NOT verify
whether the PMMU is actually exercised** — it may be stubbed; needs confirmation. (b)
Pattern A-but-legacy — `SystemBusAdapter` at `MachineMachintosh.cs:162`. (c) Unknown
for SE/30 path. (d) Probably FC reads for supervisor/user distinction; not verified.

**Mac IIci (MC68030 + PMMU, RBV chipset).** (a) Has a 68030 PMMU; runtime usage not
verified in code from this audit. (b) Pattern A-but-legacy — `MacIIciMemory :
MachineMemory` (`MacIIciMemory.cs:29`) wrapped by `SystemBusAdapter` at
`MachineMacIIci.cs:134`. (c) Unknown — needs read. (d) Likely FC.

## 4. Options

### Option A — Strict golden rule (extend builder, ban Pattern B)

Make `MachineBuilder` install the MMU at the top of a translator chain:

```csharp
.Mmu(new Sun3MMU(...))   // new verb on MachineBuilder
    .Memory().Space(0,"OBMEM").Ram(...).Chip(...)
    .Space(1,"OBIO").Rom(...).Chip(...)
.Build();
```

The MMU would be an `IMemoryDevice`-like object the bus consults first; on a miss it
calls `bus.ReadPhysical(pa, space)` (which already exists, see §1).

**Pros.** One mental model. No `partial class : ISystemBus` anywhere. Watchpoint
wiring is uniform (physical at the bus, virtual at the new MMU interface). Sun-2's
existing `_physicalBus` design generalises naturally — it's effectively this with the
glue still living in the memory class.

**Cons.** Requires a new `IMmu` (or `IAddressTranslator`) abstraction in `Abstractions`
that exposes "translate(va, accessKind) → (pa, space, fault?)". Every existing MMU
implementation (`Sun3MMU`, Sun-4 segmap/pagemap, 68030 PMMU, ND-100 paging) must be
rewritten against that interface. **Cost: I/F + builder verb ≈ 1 commit, 200-400 LOC;
per-MMU port ≈ 5-7 commits, hundreds of LOC each.** The MMU still has to read FC/ASI
out of CpuState — interface needs a "current side-channel" view. Risk to MC68K test
suite: low (CPU unchanged) but risk to each Sun machine's boot: high until proven on
post.

### Option B — Codify Pattern B as a second golden path

Drop "NEVER subclass" from the skill, replace with: "Subclass-via-implements only for
machines with an MMU; the canonical `MachineBuilder` path is for everything else."
ND-100 stays. Sun-2 stays (already hybrid). Sun-3/3x/4/Mac SE-30/Mac IIci migrate to
the Sun-2 hybrid (Pattern B for ISystemBus surface, `MachineBuilder.Space()` for the
post-translation physical bus).

**Pros.** **Smallest delta — the infrastructure already exists** (`SpaceMemoryBuilder`,
`SystemBus.ReadPhysical*`). Sun-2 is the proof. No new abstraction. The 4 still-legacy
MMU machines port by following Sun-2 verbatim. Estimated cost per machine: 1-3 commits
to add the `ConfigurePhysicalBus()` method and replace `SystemBusAdapter` with
`this`. Side-channel pattern unchanged: memory class still has `_cpuRegs.FunctionCode`
/ `_cpuRegs.ActiveASI` references. Debugger story unchanged (Sun-2 already works).

**Cons.** Two ways to build a machine. The skill's "NEVER" wording must be rewritten;
contributors who skim only the GOLDEN-RULE box may still try Option C-style adapter
classes. Pattern B requires the memory class to implement ~30 interface methods
(many `NotSupportedException` for ND-100 IO).

### Option C — Hybrid wrapper (`Mmu : ISystemBus` that wraps `SystemBus`)

Machine builds a vanilla `SystemBus` (or per-space `SystemBus`) via
`MachineBuilder`. Then constructs an `MmuBus : ISystemBus` (lives in a per-machine or
shared `Machines.MMU.*` package) that holds a reference to the underlying physical
`SystemBus`, performs translation, and forwards to `_phys.ReadPhysical(pa, space)`.
The CPU receives the wrapper.

**Pros.** Honours the letter of the golden rule ("don't subclass `SystemBus`" — the
wrapper implements `ISystemBus` but doesn't extend `SystemBus`). Separates MMU code
from bus topology. Watchpoint layering is clean (physical at inner bus,
virtual at wrapper).

**Cons.** The "NEVER subclass `ISystemBus`" wording forbids implementing `ISystemBus`
too (`skill.md:22-23`: "Never write a `FlatMyMachineBus : ISystemBus` or
`MyMachineMemory : ISystemBus`"). To make Option C legitimate the skill still has to
be reworded — at which point the gain over Option B is mostly aesthetic. Adds an
extra virtual call per memory access (the wrapper's `ReadMemory` calls the inner's
`ReadPhysical`); inlining behaviour across the wrapper boundary is **not verified** —
needs Release-build benchmark on the 68K hot path.

### Option D — Pure side-channel + Pattern A (no MMU object at all)

Push MMU translation into the **CPU**: CPU emits already-translated `(pa, space)` to a
plain MachineBuilder-built `SystemBus.ReadPhysical/WritePhysical`. The MMU state
becomes a CpuState struct field, like FC/ASI.

**Pros.** Zero MMU classes. Bus is dumb. Best inlining: the CPU calls
`ReadPhysical(pa, space)` directly with both already in registers.

**Cons.** Mixes CPU and machine concerns — the Sun-3 MMU is **not** a CPU feature, it's
a Sun board. Putting it in CpuBase pollutes every other 68020 machine that has no
Sun-3 MMU. Sun-3x/Mac SE-30 fit better (PMMU **is** on-chip) but the same code path
must handle both. **I refuse to recommend this without confirmation that the legacy
MMU classes can be cleanly relocated.**

## 5. Recommendation

**Adopt Option B.** Sun-2 has already executed it; the rest of the work is replication.
The `SpaceMemoryBuilder` and `SystemBus.ReadPhysical*` API are not theoretical — they
ship, they have working callers, and they were clearly designed for this. The
"NEVER subclass `ISystemBus`" wording must be amended to: **"For machines without an
MMU, never subclass `ISystemBus`. For MMU machines, the memory class MAY implement
`ISystemBus` provided its physical side is built via `MachineBuilder.Memory().Space(...)`
and dispatched through `SystemBus.ReadPhysical*`."** Sun-3, Sun-3x, Sun-4, Mac IIci,
and any future Mac SE/30 port follow Sun-2's template; Atari ST and Mac 128 (no MMU)
go to plain Pattern A.

Concrete next-step plan:

1. **First package to extend:** `RetroCore.SystemBus` — add no API; only
   the XML doc on `SystemBus.ReadPhysical` should reference the canonical Sun-2 example.
2. **Documentation change:** rewrite `skill.md:18-27` and `skill.md:282` per the
   recommendation above, and elevate the Pattern B section from "VALID
   IMPLEMENTATIONS" to "GOLDEN PATH B — MMU machines".
3. **First migration target:** Sun-3. The gate is **the existing Sun-3/60 boot-to-SunOS
   POST sequence** — measured against the same milestones used during the legacy
   `SystemBusAdapter` boot. The fact that Sun-2 still boots is the regression gate for
   the builder itself.
4. **Per-CPU regression gate:** the 68K test suite must pass before and after each
   migration; this is a pure CPU test corpus and unaffected by the bus topology change.

## 6. What I refuse to recommend without more info

- **Pulling MMU code into `CpuBase`** (Option D) until someone confirms whether the
  Sun-3 MMU class would fit cleanly as a 68020 CPU plug-in, and whether the 68030
  on-chip PMMU implementation in the NuGet 68K already exists.
- **Sealing `SystemBus`.** I did not look for downstream subclasses of `SystemBus`
  beyond `SystemBusAdapter`; sealing is a separate audit.
- **Whether the Mac SE/30 PMMU and Mac IIci PMMU code is actually exercised today** —
  the audit table in `skill.md:850-873` lists both as "Needs Migration", but the prompt
  itself asks to "verify whether the PMMU is wired or stubbed before claiming 'uses MMU'".
  I did not open those files deeply enough to make the call.
- **Deleting `SystemBusAdapter` after Option B lands.** 100+ test files still depend on
  it per `skill.md:874`; that deletion is its own multi-day migration and outside this
  review's scope.
