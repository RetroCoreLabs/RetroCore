# Changelog — RetroCore.CPU.Intelx86

All notable changes to this package will be documented in this file.

## [Unreleased]

### Fixed — a reset and a CR0 write that changes PG or PE empty the TLB

A translation remembered before `Cpu8086.Reset()` was used after it, and a program that switched paging off, changed
its page tables and switched paging on again without loading CR3 went on with the old translations. A reset now
empties the TLB, and so does `MOV CR0` or `LMSW` when it changes PG or PE (Intel Architecture Software Developer's
Manual, Volume 3, 1997, order number 243192-001, Table 8-1 page 8-4 and section 9.9 page 9-16, for the Intel486 and
later). The 80386 manuals name only the load of CR3; the 80386 does the same here. A `Cpu8086` that was never reset
held "linear page 0 is at physical address 0" as a remembered translation; it now starts empty. Tests:
`tests/Instructions/TlbEmptiedByResetAndCr0Tests.cs`.

### Fixed — a task switch by far JMP, far CALL or INT n checks the privilege level

A far `JMP` or `CALL` to a TSS or through a task gate switched tasks whatever the privilege level of the program, and so
did `INT n`, `INT 3` and `INTO` through a task gate in the IDT. The DPL of the TSS or of the task gate must now be at
least the current privilege level and, for `JMP` and `CALL`, at least the RPL of the selector; otherwise the program
gets #GP with the selector (for an interrupt: vector number * 8 + 2) and the address of the refused instruction
(Intel 386 DX Programmer's Reference Manual, 1990, sections 7.4 and 7.5, pages 17-74 and 17-89; 80286 manual of 1987,
pages B-25 and B-57). An interrupt from outside and an exception still go through any task gate. Tests:
`tests/Instructions/TaskSwitchPrivilegeTests.cs`.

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
first far jump. The test that pinned the old 386 behaviour is replaced by one
for each operand size in `DescriptorTableRegister286Tests.cs`.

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

### Added — protected mode: gates, privilege levels, large pages and task switching

The protected mode of the 80286, 80386 and 80486 has these parts:

- **IRET** in protected mode pops doublewords with a 32-bit operand size, and on a return to a less privileged level
  it pops SS:(E)SP as well.
- **Conforming code segments.** An interrupt into a conforming segment keeps the privilege level of the interrupted
  code and does not switch the stack. `SegmentDescriptor.IsConforming` tells whether a descriptor is one.
- **Call gates**, 16-bit (type 4) and 32-bit (type C): the privilege checks, the change to the inner stack the TSS
  names, the copy of the parameters from the caller's stack, and the rules for a conforming target
  (`Translation/CallGate.cs`).
- **4 MB pages** (CR4.PSE with the PS bit of the page directory entry) and **global pages** (CR4.PGE with the G bit of
  the page table entry).
- **Task switching** with the 32-bit TSS (type 9 and B): a far CALL or JMP to a TSS or to a task gate, an interrupt
  through a task gate (type 5) in the IDT, and IRET with the NT flag set (`Translation/TaskSwitch.cs`). The 16-bit TSS
  of the 80286 (type 1 and 3) was not part of this change.

`docs/protected-mode.md` describes how the parts work together and what a machine has to set up.

### Added — protected mode: segments, paging and faults

Segment descriptors are read from the GDT and the LDT, and `ProtectedModeSegmenter` translates addresses while CR0.PE
is set. With CR0.PG set the 32-bit page tables are walked, and the result is kept in a TLB. Faults are delivered as the
processor does it, a double fault included. Interrupts go through the IDT, with the change of privilege level and of
the stack, and a 32-bit gate pushes doublewords.

### Changed — the package is named `RetroCore.CPU.Intelx86`

The package, its folder, its project and solution files and its root namespace were named `CPU.Intel8086`. The new
name says what the package holds: the 8086, 8088, 80186, 80286, 80386 and 80486, chosen with the `CpuLevel` parameter
of the constructor. The type names that name one chip (`Cpu8086`, `Intel8086Registers`, `Intel8086Disassembler`,
`RealModeSegmenter`, `DecodedInstruction8086`, `Cpu8086Decoder`, `Mnemonic8086`, `OperandKind8086`,
`SingleStepTests8088Harness`) are kept. Nothing behaves differently.

### Fixed — the 8088 single-step test harness compares only what a test names

`SingleStepTests8088Harness` compared every register a test did not list with 0, so every case failed: the test files
list only the registers that CHANGED. The final values are now laid over the initial ones before the comparison.

The harness reads these optional environment variables:

- `SSTEST_MAX_CASES`: the most cases to run for each opcode (not set: all of them).
- `SSTEST_OPCODE_FILTER`: a regular expression; only the files whose name matches are run.
- `SSTEST_REPORT_FILE`: the absolute path of a file that gets the report for each group.
- `SSTEST_FIRST_FAIL_DETAIL=1`: the report shows the first failing case of each group.

### Added

- The package: project file, README, Directory.Build.props, nuget.config.
- `CpuState8086`, a struct with public fields that the instruction code works on, and
  `Intel8086Registers : RegistersBase`, which shows the same registers as properties marked `[Register]` (the 16-bit
  registers, the 8-bit halves AL/AH/BL/BH/CL/CH/DL/DH, the segment registers CS/DS/ES/SS, IP and the packed FLAGS).
- `RealModeSegmenter`, an `IAddressTranslator` that computes `(seg << 4) + off`. `Cpu8086` installs it in its
  constructor, so the translator is never null.
- `MemoryAccess` for memory and `IOAccess` for ports (`ISystemBus.ReadIO` / `WriteIO`).
- `FlagCompute`: flag bits computed without branches, and a 256-byte parity table.
- `Cpu8086`, which inherits `CpuBase` and carries `[CpuDescription]` (`endian=LittleEndian, addressBits=20`).
- Tests: smoke tests, segmenter tests, an inheritance test and a speed test.
- The SingleStepTests/8088 harness, marked `[Explicit]`.
