# Changelog — RetroCore.CPU.Intelx86

All notable changes to this package will be documented in this file.

## [Unreleased]

### Changed — clock counts of the 8086, 80186 and 80286 from Intel's manuals (2027-01-01)

Every count is read from the printed page and names its manual, order number, year and page. On the 8086, 8088 and 80186 a
taken jump or loop and a repeated string instruction now cost what the page prints for them; until now they cost the count
of the jump not taken and of one plain string instruction. `CycleTiming.Timing` and the tables it read are gone.

### Added — options in the constructor

The constructor takes `CpuOptions` as its last parameter, as every CPU does. Every instruction counts one clock (`Fast`), and
there is no JIT.

### Changed — every access goes over the bus (2026-12-31)

`AttachPagedMemoryWindow` is gone: fetches, loads and stores call the bus, watched or not. The 486 reads the 16-byte
block of its prefetch unit as four 32-bit bus reads when it enters the block, and runs those bytes.

### Added — break points on a physical address and under one page directory

The debugger can stop at a physical address, and only while CR3 holds one page directory (`directory:0x1000`).

### Added — step over (2026-12-31)

The debugger steps over CALL and INT, with their prefixes: the subroutine runs to its end.

### Added — the start of a loaded program (2026-12-29)

`Cpu8086.TryStartAddress` sets CS and IP: from the code segment an Intel HEX file names, or from an address below
1 MB, where IP gets the low 16 bits and CS the rest.

### Added — the i486 DX floating-point unit (2026-11-18)

`Cpu8086.FitMathUnit(true)` fits the 486 DX's on-chip x87 unit (`src/MathUnit/`): every
ESC instruction D8-DF, WAIT with pending errors, the 80-bit registers and their tags, the
control, status and tag words, all load and store formats, the arithmetic with rounding and
precision control, the six exceptions, #MF with CR0.NE and FERR#/IGNNE# without it (i486 DX
data sheet 7.2.14), the environment and save layouts, and the 486 clock of each instruction
(i486 PRM Table 10.3). Values are computed by SoftFloat's 80-bit format, never by a host
`double`. The transcendental instructions do every documented part but not Intel's
unpublished algorithm. Tests: `tests/Instructions/X87MathUnitTests.cs`.

### Fixed — ENTER and LEAVE on a 32-bit stack use the whole ESP and EBP (2026-11-03)

ENTER and LEAVE decided everything by the operand size and always worked on
SP, so on a 32-bit stack (SS.B = 1) ENTER took a 16-bit frame pointer and LEAVE
copied only BP into SP. The 80386 Programmer's Reference Manual uses the
stack-address size for the frame pointer and for the locals (`frame-ptr := eSP`,
`ESP := ESP - ZeroExtend(imm16)`, LEAVE `ESP := EBP`). Measured on QNX 4.0:
with ESP = 0F7C0F48 ENTER left EBP = 00000F58, the next `[EBP-4]` read hit an
unmapped page and QNX stopped with `Proc fault 1 ... fault e+6`. Pinned by
`EnterLeave32BitStackTests` (three tests, all fail on the old code). The
16-bit-stack paths are unchanged.

### Fixed — the U/S bit of a page-fault error code is set only at CPL 3 (2026-11-03)

The data and instruction fault paths set U/S for any CPL other than 0. CPL 0, 1
and 2 are all supervisor level for paging (Intel SDM Vol 3A §4.6), so a fault in
QNX 4.0's ring-1 Proc was reported as a user fault. Pinned by
`SystemTablesThroughPagingTests.Page_fault_at_cpl_1_reports_supervisor_level`
(fails on the old code). The page walk itself still makes no U/S check.

### Fixed — a data read or write that faults abandons the instruction (2026-11-03)

A page fault or #GP on an ordinary data access (`MemoryAccess.RaiseDataFault`)
was delivered in the middle of the access, and the access then carried on:
a dword read that faulted on its first byte went on to read the other three
bytes with the fault handler's segments. Intel SDM Vol 3A §6.5: a fault is
reported before the instruction finishes and the instruction restarts from its
first byte. The fault is now thrown as a `Cpu8086FaultException`, as the
instruction-fetch fault already was, so `ExecuteOne` rewinds EIP and delivers it
once. Measured on SCO Xenix 386 2.3.4: `/etc/init` took a demand page fault on
`mov eax,[ebp+8]`, the kernel's handler then faulted three more times at
kernel-stack-base + the same offset + 1, + 2, + 3, and the kernel stopped with
`TRAP 0000000E in SYSTEM`. QNX 4.0 showed the same thing as
`kernel fault ldt 100 fault e+2`. Pinned by
`SystemTablesThroughPagingTests.Dword_read_from_a_page_that_is_not_present_raises_one_page_fault`
and `..._write_...`; both fail on the old code (CR2 came back as the LAST byte).

### Fixed — a fault inside a fault handler is an ordinary fault; only a fault during delivery escalates (2026-11-02)

`RaiseFault` had a "handler-nesting" rule on top of Intel's: any fault raised
while `FaultDepth` was 1 became #DF, and any fault at 2 shut the CPU down.
`FaultDepth` only comes back down on IRET, and operating systems leave fault
handlers in other ways (a task switch, a return to user mode through another
path), so it stayed up for good. The Intel manuals have no such rule: #DF is a
second exception raised while the processor is DELIVERING the first (80386
Programmer's Reference Manual, interrupt 8; Intel SDM Vol 3A §6.15 Table 6-5),
which `DeliveringFaultClass` already models, and shutdown is a fault while
delivering #DF. Measured on QNX 4.0 and SCO Xenix 386 2.3.4: an ordinary
demand page fault in user code was promoted to #DF, the #DF handler's own
page fault to a shutdown, and the machine reset. The rule is removed;
`FaultDepth` remains as a diagnostic count that decides nothing. The two tests
in `FaultDeliveryTests` that pinned the rule
(`DoubleFault_SecondFault_DuringFirst_PromotesToDf`,
`TripleFault_ThirdFault_HaltsCpu`) are replaced by tests of the manual's
behaviour for the same situations
(`SecondFault_AfterTheFirstWasDelivered_IsDeliveredAsItself`,
`Fault_inside_a_double_fault_handler_is_delivered_as_itself`). The real
during-delivery chain stays pinned by `IdtFaultEscalationTests`.

### Fixed — a 386 TSS gives its ring-0 stack at the 386 offsets, and a 32-bit gate pushes the whole ESP (2026-11-02)

Interrupt delivery and call gates read SS<n>:SP<n> from the TSS at the 80286
offsets (SP0 at +02, SS0 at +04) whatever the TSS type. A 386 TSS (type 9 / B)
has ESP0 at +04 and SS0 at +08 (80386 Programmer's Reference Manual, Figure
7-1), so the CPU took the low word of ESP0 as SS0. Measured on SCO Xenix 386
2.3.4: the first system call from the first user process raised #SS with
error code 0800. `Translation/TssStack` now reads the layout of the TSS type
in TR, loads the full ESP from a 386 TSS, and raises #TS (TSS selector) when
the entry lies past the TSS limit. Interrupt delivery through a 32-bit gate
also pushed only the low 16 bits of the old ESP; it now pushes all 32 (the
INT page: "push long pointer to old stack"). Tests:
`tests/Instructions/TssStackLayoutTests.cs`. The TSS data in the
CallGateTests, ConformingSegmentTests and CplTransitionTests fixtures was
seeded in the 286 layout for a type-9 (386) TSS to match the old code
(CplTransitionTests said so in a comment); it is now the 386 layout its type
declares. PrivilegeGateTests described a 16-bit TSS but set type B; it is now
type 3 (busy 286 TSS). No assertion in those tests changed.

### Fixed — GDT, LDT, IDT and TSS accesses go through the page tables when paging is on (2026-11-02)

GDTR, IDTR, LDTR and TR hold linear base addresses (Intel SDM Vol 3A §3.5.1,
§6.10, §7.2.1), but the processor's own accesses to those tables (descriptor
loads, LAR / LSL / VERR / VERW, the accessed and busy bits, interrupt gates,
call gates and their parameter copy, the TSS stack pointers, the I/O
permission bitmap, task switches) went to the bus at that number as if it
were physical. With CR0.PG = 1 they now walk the page tables
(`Translation/SystemMemory`), and a page that is not present raises #PF
(supervisor-level error code, CR2 = the linear address) with the instruction
abandoned. A #PF while delivering an NMI or IRQ is delivered on its own. Found
on SCO Xenix 386 2.3.4: its kernel loads a GDT at a paged address right after
turning paging on, then far-jumps; the code descriptor came from the wrong
physical page and the machine triple-faulted. Tests:
`tests/Instructions/SystemTablesThroughPagingTests.cs`.

### Fixed — string instructions with 32-bit addressing use the full ESI / EDI / ECX (2026-11-02)

MOVS, STOS, LODS, CMPS and SCAS cut ESI / EDI to 16 bits before the memory
access, so in a 32-bit protected-mode segment every element past 64 KB went
to the wrong address. INS and OUTS used SI / DI / CX whatever the address
size. They now go through the 32-bit-offset accessors above 0xFFFF (the rule
the ModR/M operand helpers already had) and count in ECX. Found on SCO Xenix
386 2.3.4: its kernel copies the boot information with MOVSD to EDI =
0x11624, the dword went to 0x1624, the kernel took 0 as its first free page,
ran its destructive memory test over its own code and returned into the
middle of an instruction. Tests: `tests/Instructions/StringOps32BitAddressTests.cs`.

### Fixed — the privilege level right after setting CR0.PE is 0, not the low bits of CS (2026-11-02)

The current privilege level was read from CS & 3. Between the write that sets
PE and the far jump that loads a protected-mode CS, CS still holds the
real-mode value, whose low bits are part of a paragraph number. IBM PC Xenix
2.00 runs LLDT in that gap with CS = 0DCF; the LLDT took #GP and the kernel
panicked ("TRAP 0008 in SYSTEM"). A CS that still holds what a real-mode load
put there (real-mode access byte 0x93, shadow written for this CS value) is
now CPL 0. All the places that read CS & 3 as the privilege level (IRET, far
RET, INT gate checks, call gates, privileged instructions, the page-fault U
bit, the alignment check) go through `CurrentCpl`. IBM PC Xenix 2.00 now
boots to its maintenance-mode shell on the 286 PC/AT. Tests:
`tests/Instructions/PrivilegeAfterProtectedModeSwitchTests.cs`, and
`Lldt_Cpl3_RaisesGp` in `PrivilegeGateTests.cs`.

### Fixed — ESC and WAIT raise the coprocessor-not-available fault (vector 7) (2026-11-02)

With CR0.EM or CR0.TS set, an ESC (D8-DF) is #NM, and WAIT is #NM when MP and
TS are both set (80386 Programmer's Reference Manual, interrupt 7; the 80286
MSW has the same bits). Before, ESC was always skipped. QNX 4 runs with EM = 1
and emulates the coprocessor in its #NM handler. Tests:
`tests/Instructions/CoprocessorNotAvailableTests.cs`.

### Fixed — LGDT / LIDT with a 16-bit operand on the 80386 keep a 24-bit base (2026-11-02)

The 80386 manual: with a 16-bit operand LGDT/LIDT load a 24-bit base and the
6th byte is not used. The emulator used all 32 bits, so the SCO Xenix 386
boot loader (6th byte 0x92) got GDT base 0x9209BE1A and triple-faulted on its
first far jump. The test that pinned the old 386 behaviour (written earlier
the same day) is replaced by one for each operand size in
`DescriptorTableRegister286Tests.cs`.

### Fixed — the 80286 SGDT/SIDT store 0xFF in the 6th byte; LGDT/LIDT keep a 24-bit base (2026-11-02)

On the 80286, SGDT and SIDT wrote the base's top byte (0x00) as the 6th
byte, as a 386 does. The 80386 Programmer's Reference Manual, SGDT/SIDT
compatibility note: "The 80286 stores 1's in these upper bits". MINIX 2.0's
getprocessor() tells a 286 from a 386 by that byte, so on the 80286 PC/AT
the MINIX boot monitor took the CPU for a 386, ran a 32-bit PUSHFD, and
looped for ever on the invalid-opcode exception with a blank screen. LGDT
and LIDT on the 80286 now drop the 6th byte (24-bit base, 24 address
lines). The 80386 and later are unchanged: they store all 32 bits. New
tests are in `tests/Instructions/DescriptorTableRegister286Tests.cs`.

### Fixed — LLDT now loads the LDT descriptor in protected mode (2026-11-02)

LLDT stored only the selector. The LDTR base and limit stayed 0, so every
selector with the TI bit set failed its limit check. MINIX 2.0.4 took a
general protection fault on its first `POP ES` of an LDT selector, at the
first return to a user process. LLDT now follows the Intel 80386
Programmer's Reference Manual:
 - a null selector marks the LDTR invalid;
 - a TI-bit selector, an index past the GDT limit or a descriptor that is
   not an LDT (system type 2) gives #GP(selector);
 - a descriptor that is not present gives #NP(selector);
 - otherwise the LDTR selector, base, limit and access are loaded.

Real mode keeps the old behaviour (store the selector). A real CPU raises #UD
there instead; that gap is open. New tests are in
`tests/Instructions/LldtProtectedModeTests.cs`.

### Phase C v2 COMPLETE — protected-mode finish line (2026-05-19)

All six v2 stretch items landed; the Intel x86 protected-mode CPU
is feature-complete for every architectural item in scope. Test
count **714** (+125 over the 589 Phase B baseline). Zero
SingleStepTests regressions — PE=0 hot path retained the flat-bus
shortcut throughout.

| Commit      | Phase  | What landed                                                                                                                                                                              |
|-------------|--------|-------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| `53a5b6a10` | C-11/12 | 32-bit IRET dword pop (width keyed off CS.D bit) + CPL restore (pop SS:(E)SP when popped CS RPL > current CPL).                                                                          |
| `abdf432a7` | C-13   | Conforming code segments. New `SegmentDescriptor.IsConforming` probe. INT into conforming target preserves caller's CPL (no stack switch); loaded CS RPL OR'd with caller's CPL.          |
| `feb96876e` | C-14   | Call gates (16-bit type 0x4 + 32-bit type 0xC). New `Translation/CallGate.cs`. DPL checks, TSS-based stack switch on CPL drop, parameter copy from caller stack, conforming-target rules. |
| `4a69995c3` | C-15   | TLB superpages (CR4.PSE + PDE.PS = 4 MB page) and global pages (CR4.PGE + PTE.G survives `FlushScope.NonGlobal`). TLB gained `_tlbPageMask` + `_tlbGlobal`.                                |
| `715f8281d` | C-16   | Hardware task switching (32-bit TSS, type 0x9/0xB). New `Translation/TaskSwitch.cs`. Triggers: far CALL/JMP, INT via IDT task gate (type 0x5), IRET-NT. Full Intel SDM Vol 3A §7.3 state. |

Sub-deferral: 16-bit TSS form (descriptor type 0x1/0x3) inside
C-16's task switch. Pick up when a target machine actually needs it.

See `docs/protected-mode.md` for the architectural overview that
downstream consumers / porting agents need to wire up a protected-
mode target machine.

### Phase C v1 — protected-mode core (2026-05-18)

C-1 through C-10 landed earlier: descriptor parser, GDT/LDT walk,
`ProtectedModeSegmenter`, 32-bit page walk with software TLB,
real fault delivery with #DF detection, IDT-based interrupt
delivery, CPL transitions, 32-bit gate push width.

### Phase 8 — Package rename `CPU.Intel8086` → `CPU.Intelx86` (2026-05-18)

Folder, csproj, sln, and root namespace renamed to reflect the family
scope now supported (8086 / 8088 / 80186 / 80286 / 80386 / 80486
selected via the `CpuLevel` ctor parameter). Silicon-specific type
names (`Cpu8086`, `Intel8086Registers`, `Intel8086Disassembler`,
`RealModeSegmenter`, `DecodedInstruction8086`, `Cpu8086Decoder`,
`Mnemonic8086`, `OperandKind8086`, `SingleStepTests8088Harness`) are
deliberately preserved — they each refer to specific silicon, the way
`Chips.MC68K` ships `CpuMc68000` and `CpuMc68020` and `Mc68030Pmmu`
side by side inside one family package. All 446 + SST harness tests
green post-rename; no behaviour change. See
`src/docs/architecture/intel8086-port-execution-plan.md` §"Phase 8" for
the full rationale.

### Phase 6b — SingleStepTests baseline measurement (2026-05-17)

Initial pass rate across all 323 opcode files at 100 cases / opcode
(`SSTEST_MAX_CASES=100`): **26 385 / 32 300 = 81.7 %**. Groups all-fail =
21. Groups perfect = 171.

Failure clusters (Phase 6c will fix these in order):

| Cluster                                  | Opcodes                                                                            | Symptom                                              | Suspected RCA                                                                                                              |
|------------------------------------------|------------------------------------------------------------------------------------|------------------------------------------------------|----------------------------------------------------------------------------------------------------------------------------|
| 8088 conditional-jump aliases            | 60-6F (15 opcodes), excluding 62                                                   | IP off-by-1 or wrong — every case fails              | 8088 silicon aliases 60-6F to 70-7F; dispatch table maps them to OpInvalid                                                 |
| 8088 RET aliases                         | C0, C1, C8, C9                                                                     | SP delta wrong — every case fails                    | C0/C1 alias RETN imm16/RETN; C8/C9 alias RETF imm16/RETF                                                                   |
| AF bit on logical ops                    | 08-0D OR; 20-25 AND; 30-35 XOR; A8 A9 TEST; 80/81/82/83 .1/.4/.6; 84 85 TEST       | FLAGS exp ...x02 got ...x12 (AF bit set wrongly)     | Logical ops should CLEAR AF; current FlagCompute logical helper preserves the previous AF                                  |
| Shift/Rotate flag oddities               | D0-D3 .0-.7 partially; SHL/SHR/SAR ~50 %                                           | FLAGS AF off-by-one + OF on count > 1                | 8088 leaves AF UNDEFINED but real silicon always sets AF in the documented pattern; the suite encodes that                 |
| BCD adjust opcodes                       | 27 DAA / 2F DAS / 37 AAA / 3F AAS / D4 AAM / D5 AAD                                | FLAGS / CF / AF wrong                                | Legacy uses Intel's published algorithm; new port likely diverges on AF/CF condition order                                  |
| MUL / IMUL / DIV / IDIV                  | F6.4-7, F7.4-7                                                                     | FLAGS undefined-bit handling                          | 8088 leaves PF/AF/ZF undefined for MUL family; real silicon sets them — suite encodes the silicon values                   |
| Segment-override applied to writes       | 88, 89, 8A, 8C, C4 LES, 8E MOV sreg, FF.2 CALL [m], FF.3 CALLF [m], FF.5 JMPF [m]  | mem[...] expected != written; sometimes register=0   | The CS:/SS:/ES: prefix is being applied to the SRC but not the DST OR is being cleared before the dispatch handler runs    |
| PUSH [m] width                           | FF.6, FF.7                                                                         | SP delta = 2 (should be 0 / wrong target)            | PUSH r/m16 width path                                                                                                       |
| INC/DEC byte AF                          | FE.0, FE.1                                                                         | AF bit off-by-one                                    | INC/DEC do not update CF but DO update AF; current code may swap                                                            |
| SALC / undocumented 0xD6                 | D6                                                                                 | AX expected differs                                  | Pre-Phase-6 dispatch table maps D6 to OpInvalid; legacy implements as SALC                                                 |

Perfect groups (no work needed): 01 04 05 06 07 0E 14 15 16 17 19 1B 1C
1D 1E 1F 2A 2C 2D 3C 3D 40-47 48-4F 50-57 58-5F 70-7F 90 91-97 98 99
9A 9B 9C 9D 9E 9F A0-A7 AA-AF B0-BF C2 C3 CA CB CC CD CE CF D7-DF
E0-E3 E4-EB EC-EF F0 F1 F4 F5 F8-FD plus dozens of group entries that
share their byte handler. (171 of 323.)

Report file path: ` Nuget/RetroCore.CPU.Intel8086/sstest-baseline.txt `
(generated via `SSTEST_REPORT_FILE`; checked in for cross-session
continuity).

### Phase 6a — SingleStepTests harness activated (2026-05-17)

- **Critical harness bug fixed**: `RegsDoc` in `SingleStepTests8088Harness.cs`
  used non-nullable `int` fields, so the JSON deserializer defaulted missing
  fields to `0`. The SingleStepTests v2 schema only lists CHANGED registers
  in `final.regs`; the old harness therefore compared every untouched
  register against `0` and reported 0 / 3 007 000 pass (groups-all-fail =
  323). Made every field `int?` and overlay `final` on `initial` before
  comparison. NOP / CLC / CLD / MOV reg, imm / INC reg now show ≥ 99 % pass
  on a 100-case spot-check.
- Harness now honours optional environment knobs:
  `SSTEST_MAX_CASES` (cap per opcode), `SSTEST_OPCODE_FILTER` (regex),
  `SSTEST_REPORT_FILE` (absolute path for the per-group report),
  `SSTEST_FIRST_FAIL_DETAIL=1` (emit the first failing case per group).
  Operators kick the harness with a small `SSTEST_MAX_CASES` for quick
  baselines and the full 10 000-per-file run for release validation.
- Spot-check baseline (100 cases / opcode across `00,40,90,B0,F8-FD`):
  `990 / 1000` pass = 99.0 %; the only failures are flag-table edges in
  the byte ADD path (opcode `00`) that Phase 6c will RCA.

### Added

- Package scaffolding: csproj, README, Directory.Build.props, global.json,
  nuget.config.
- `CpuState8086` mutable-struct fast surface (public fields,
  cache-locality packing, dual-surface companion to
  `Intel8086Registers`).
- `Intel8086Registers : RegistersBase` slow surface with `[Register]`-
  decorated properties for every architectural register (16-bit GPRs,
  8-bit halves AL/AH/BL/BH/CL/CH/DL/DH, segment registers CS/DS/ES/SS,
  IP, packed FLAGS).
- Option-E `IAddressTranslator` plug-in: `RealModeSegmenter` computes
  `(seg << 4) + off` and is wired by `Cpu8086` at construction so the
  translator is non-null from day one.
- `MemoryAccess` three-tier dispatch (Translator → PhysicalBus →
  flat-bus) mirroring the SPARC shape.
- `IOAccess` wrapper around `ISystemBus.ReadIO` / `WriteIO`.
- `FlagCompute` branch-free flag-bit helpers + 256-byte parity LUT.
- `Cpu8086` shell inheriting `CpuBase` with `[CpuDescription]` metadata
  (`endian=LittleEndian, addressBits=20`).
- Smoke tests, segmenter tests, inheritance test, perf-gate stub.
- SingleStepTests/8088 harness ported from `Emulated.Tests/I8088/` and
  flagged `[Explicit]`; data files at
  `Emulated.Tests/I8088/SingleStepTests/*.json`.
