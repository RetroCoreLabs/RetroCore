# Changelog — RetroCore.CPU.Intelx86

All notable changes to this package will be documented in this file.

## [0.1.0-alpha.3]

Not released yet. It will be the first version of this package that is published.

### Added

#### Options in the constructor

The constructor takes `CpuOptions` as its last parameter, as every CPU does. Every instruction counts one clock (`Fast`), and
there is no JIT.

#### Break points on a physical address and under one page directory

The debugger can stop at a physical address, and only while CR3 holds one page directory (`directory:0x1000`).

#### Step over

The debugger steps over CALL and INT, with their prefixes: the subroutine runs to its end.

#### The start of a loaded program

`Cpu8086.TryStartAddress` sets CS and IP: from the code segment an Intel HEX file names, or from an address below
1 MB, where IP gets the low 16 bits and CS the rest.

#### The i486 DX floating-point unit

`Cpu8086.FitMathUnit(true)` fits the 486 DX's on-chip x87 unit (`src/MathUnit/`): every
ESC instruction D8-DF, WAIT with pending errors, the 80-bit registers and their tags, the
control, status and tag words, all load and store formats, the arithmetic with rounding and
precision control, the six exceptions, #MF with CR0.NE and FERR#/IGNNE# without it (i486 DX
data sheet 7.2.14), the environment and save layouts, and the 486 clock of each instruction
(i486 PRM Table 10.3). Values are computed by SoftFloat's 80-bit format, never by a host
`double`. The transcendental instructions do every documented part but not Intel's
unpublished algorithm. Tests: `tests/Instructions/X87MathUnitTests.cs`.

#### Protected mode: gates, privilege levels, large pages and task switching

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
- **Task switching** with the 32-bit TSS (type 9 and B) and the 16-bit TSS of the 80286 (type 1 and 3): a far CALL or
  JMP to a TSS or to a task gate, an interrupt through a task gate (type 5) in the IDT, and IRET with the NT flag set
  (`Translation/TaskSwitch.cs`).

`docs/protected-mode.md` describes how the parts work together and what a machine has to set up.

#### Protected mode: segments, paging and faults

Segment descriptors are read from the GDT and the LDT, and `ProtectedModeSegmenter` translates addresses while CR0.PE
is set. With CR0.PG set the 32-bit page tables are walked, and the result is kept in a TLB. Faults are delivered as the
processor does it, a double fault included. Interrupts go through the IDT, with the change of privilege level and of
the stack, and a 32-bit gate pushes doublewords.

#### The package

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

### Changed

#### Clock counts of the 8086, 80186 and 80286 from Intel's manuals

Every count is read from the printed page and names its manual, order number, year and page. On the 8086, 8088 and 80186 a
taken jump or loop and a repeated string instruction now cost what the page prints for them; until now they cost the count
of the jump not taken and of one plain string instruction. `CycleTiming.Timing` and the tables it read are gone.

#### Every access goes over the bus

`AttachPagedMemoryWindow` is gone: fetches, loads and stores call the bus, watched or not. The 486 reads the 16-byte
block of its prefetch unit as four 32-bit bus reads when it enters the block, and runs those bytes.

#### The package is named `RetroCore.CPU.Intelx86`

The package, its folder, its project and solution files and its root namespace were named `CPU.Intel8086`. The new
name says what the package holds: the 8086, 8088, 80186, 80286, 80386 and 80486, chosen with the `CpuLevel` parameter
of the constructor. The type names that name one chip (`Cpu8086`, `Intel8086Registers`, `Intel8086Disassembler`,
`RealModeSegmenter`, `DecodedInstruction8086`, `Cpu8086Decoder`, `Mnemonic8086`, `OperandKind8086`,
`SingleStepTests8088Harness`) are kept. Nothing behaves differently.

#### `DebugVectorRaised` has a delegate type of its own

The field `Cpu8086.DebugVectorRaised` was a `System.Action<byte>`. Its type is now the delegate
`DebugVectorHandler(byte vector)`. Code that sets it to a lambda, a method or null builds unchanged.

### Fixed

#### A task gate that is not present is refused with #NP

A far `JMP` or `CALL` through a task gate whose present bit is clear switched tasks. It now gets #NP with the selector
of the gate, after the privilege check (Intel 386 DX Programmer's Reference Manual, 1990, JMP page 17-89 and CALL page
17-44; 80286 manual of 1987, pages B-25 and B-57). Tests: `tests/Instructions/TaskGatePresentTests.cs`.

#### The TSS selector of a task switch must name a TSS in the GDT

A task gate whose TSS selector had the local bit set was followed into the LDT, and so was a far `JMP` or `CALL`
straight to such a selector and an `IRET` with NT set whose back link was local. A TSS descriptor may only be in the
GDT (Intel 386 DX Programmer's Reference Manual, 1990, section 7.2, page 7-4). The fault is the one printed on the page
of the instruction, with the TSS selector as error code: #GP for `JMP` (page 17-89), #TS for an interrupt through a
task gate (page 17-76) and for `IRET` (page 17-79); on the 80286 #GP for `CALL`, `JMP` and `INT` and #TS for `IRET`
(manual of 1987, pages B-25, B-57, B-49 and B-51). For `CALL` on the 80386 and later the page (17-44) prints #TS; #GP
is raised, the same as for the privilege check of `CALL`. The same fault is raised for a selector past the end of the
GDT and for one that does not name a TSS; both were #GP for every way of switching. A code or data segment is no
longer taken for a TSS: a data segment that had been loaded once has the type bits of a busy 16-bit TSS, and a task
gate that named it switched to it. Tests: `tests/Instructions/TaskGateTssSelectorTests.cs`.

#### A far JMP to a busy TSS is #GP, and IRET to a TSS that is not busy is #TS

A far `JMP` to a busy TSS, the running task itself included, switched tasks; only `CALL` and the interrupts were
checked. It now gets #GP with the TSS selector (Intel 386 DX Programmer's Reference Manual, 1990, Table 7-2 page 7-11,
section 7.6.1 page 7-12, JMP page 17-89; 80286 manual of 1987, Table 8-1 page 8-6). `IRET` with NT set returned to a
task whose TSS was not busy; it now gets #TS with the selector from the back link (IRET, page 17-79; 80286 manual,
page B-51), and the running task keeps its busy bit and its NT flag when the return is refused. Tests:
`tests/Instructions/TaskSwitchBusyTests.cs`.

#### A fault found before a task switch is taken on the instruction

When the new TSS was not present (#NP) or its limit was too small (#TS), the address saved for the handler was the
one after the far `JMP`, far `CALL` or `INT n`, so a handler that repaired the TSS and returned skipped the switch. The
saved address is now the instruction's, and the fault is taken in the old task with nothing saved into its TSS (Intel
386 DX Programmer's Reference Manual, 1990, section 7.5 step 2 page 7-9, Table 7-1 page 7-10, section 9.9.10 page
9-17). An interrupt from outside that goes through a task gate keeps the address of the next instruction. Tests:
`tests/Instructions/TaskSwitchFaultStageTests.cs`.

#### A task switch checks the state it loads from the new TSS

The LDT selector and the segment selectors of the new task were loaded with a routine that looks only at the bounds of
the descriptor table. Its #GP was raised in the middle of the load, and the switch then went on loading the other
registers and the stack pointer over the state of the handler, with TR still naming the old task. The switch now puts
every register of the new TSS in place, sets TR, the back link, NT and CR0.TS, and then checks the LDT selector, CS, SS,
DS, ES, FS and GS: inside the table, right type, present, right privilege level. A fault is taken in the new task with
the selector that failed as error code and the new task's first instruction as saved address, and nothing is loaded
after it (Intel 386 DX Programmer's Reference Manual, 1990, section 7.5 step 5 page 7-9, Table 7-1 page 7-10, Table 9-4
page 9-17: #TS, #NP for a code or data segment that is not present, #SS for a stack segment that is not present; 80286
manual of 1987, Table 8-1 page 8-6, which has #SS and #GP for the stack and data segments where the 386 has #TS). The
table of checks is in `docs/protected-mode.md`, section 8. Tests: `tests/Instructions/TaskSwitchLoadedStateTests.cs`.

#### A task whose TSS holds a null LDT selector has no local table

A task switch to a TSS with a null LDT selector kept the base and limit of the old task's LDT, so the new task could
load the old task's local segments. The LDT register is now left as `LLDT` with a null operand leaves it (Intel 386 DX
Programmer's Reference Manual, 1990, LLDT, page 17-102): a selector with the local bit set gives #GP. Tests:
`tests/Instructions/TaskSwitchNullLdtTests.cs`.

#### The error code of a fault inside a task switch has the EXT bit for an interrupt from outside

When an interrupt from outside went through a task gate and the task switch found a fault, the error code was the
selector alone. Bit 0, the EXT bit, is now set (Intel 386 DX Programmer's Reference Manual, 1990, section 9.8 page 9-12
and section 9.9.10 page 9-17). Tests: `tests/Instructions/TaskSwitchExternalErrorCodeTests.cs`.

#### An 80286 refuses the descriptor types that only the 80386 knows

An 80286 took a 32-bit TSS (types `9` and `B`) for a TSS, loaded one with `LTR`, and went through the 32-bit call gate
(`C`) and the 32-bit interrupt and trap gates (`E`, `F`). "Numeric values of 8-15 in bits 3-0 of the access byte for
control descriptors will cause a protection exception on the 80286" (80286 and 80287 Programmer's Reference Manual,
1987, 210498-005, Appendix D, page D-1). They now get the fault the 80286 manual prints for a descriptor of a wrong
type: #GP with the selector for far `JMP`, far `CALL`, `LTR` and a task gate, #TS for the back link of `IRET`, #GP with
the vector for a gate in the IDT. Tests: `tests/Instructions/DescriptorTypes386On80286Tests.cs`.

#### On the 80286 the single step, vector 9 and vector 16 set the EXT bit

The EXT bit of the error code of a fault found during a delivery was set for NMI and interrupt requests only. The
80286 manual also counts the single-step trap, the math unit protection fault (9) and the math fault (16) as events
from outside the program (80286 manual of 1987, INT, page B-50; section 9.4, page 9-5). On the 80286 the bit is now set
for these three. The 80386 and later are not changed. Tests: `tests/Instructions/ExtBitOfProcessorExceptions286Tests.cs`.

#### A task switch does not write the LDT selector into the TSS of the task that is left

The save into a 32-bit TSS wrote the selector of the LDT register into the LDT field, so a task whose system had loaded
another LDT with `LLDT` came back with that LDT. The field is static: "Static fields the processor reads, but does not
change" (Intel 386 DX Programmer's Reference Manual, 1990, section 7.1, page 7-2). Tests:
`tests/Instructions/TaskSwitchStaticTssFieldsTests.cs`.

#### A task switch allocates no memory

Each task switch made two new arrays of eight bytes for the descriptors it read. Tests:
`tests/Instructions/TaskSwitchNoGarbageTests.cs`.

#### A far JMP to a task clears the NT flag of the new task

After a far `JMP` to a TSS or through a task gate the new task ran with the NT flag that the flags in its TSS held. The
flag is now cleared, as the manual of each processor prints it for a jump: 80286 manual of 1987, Table 8-2, page 8-7
("NT bit in incoming task flag word: Cleared"); 386 DX manual of 1990, Table 7-2, page 7-11, and i486 manual of 1990,
Table 7-2, page 7-12 ("NT flag of new task: Flag is cleared."). Intel's manuals for the Pentium and later print "No
change" there; the package has no such processor. Tests: `tests/Instructions/TaskSwitchBusyNtLinkTableTests.cs`, which
pins every cell of that table for a jump, a `CALL` or interrupt, and `IRET`.

#### MOV CR0 with PG set and PE clear is refused with #GP

A value with the paging bit set and the protection bit clear was stored in CR0. `MOV CR0` now raises #GP with error
code 0 on the instruction and leaves CR0 as it was; in real-address mode that is interrupt 13 without an error code
(Intel 386 DX Programmer's Reference Manual, 1990, section 9.9.13, page 9-20; i486 Processor Programmer's Reference
Manual, 1990, page 9-21). `LMSW` cannot set PG or clear PE, so it is unchanged. Tests:
`tests/Instructions/Cr0PagingWithoutProtectionTests.cs`.

#### A reset and a CR0 write that changes PG or PE empty the TLB

A translation remembered before `Cpu8086.Reset()` was used after it, and a program that switched paging off, changed
its page tables and switched paging on again without loading CR3 went on with the old translations. A reset now
empties the TLB, and so does `MOV CR0` or `LMSW` when it changes PG or PE (Intel Architecture Software Developer's
Manual, Volume 3, 1997, order number 243192-001, Table 8-1 page 8-4 and section 9.9 page 9-16, for the Intel486 and
later). The 80386 manuals name only the load of CR3; the 80386 does the same here. A `Cpu8086` that was never reset
held "linear page 0 is at physical address 0" as a remembered translation; it now starts empty. Tests:
`tests/Instructions/TlbEmptiedByResetAndCr0Tests.cs`.

#### A task switch by far JMP, far CALL or INT n checks the privilege level

A far `JMP` or `CALL` to a TSS or through a task gate switched tasks whatever the privilege level of the program, and so
did `INT n`, `INT 3` and `INTO` through a task gate in the IDT. The DPL of the TSS or of the task gate must now be at
least the current privilege level and, for `JMP` and `CALL`, at least the RPL of the selector; otherwise the program
gets #GP with the selector (for an interrupt: vector number * 8 + 2) and the address of the refused instruction
(Intel 386 DX Programmer's Reference Manual, 1990, sections 7.4 and 7.5, pages 17-74 and 17-89; 80286 manual of 1987,
pages B-25 and B-57). An interrupt from outside and an exception still go through any task gate. Tests:
`tests/Instructions/TaskSwitchPrivilegeTests.cs`.

#### ENTER and LEAVE on a 32-bit stack use the whole ESP and EBP

ENTER and LEAVE decided everything by the operand size and always worked on
SP, so on a 32-bit stack (SS.B = 1) ENTER took a 16-bit frame pointer and LEAVE
copied only BP into SP. The 80386 Programmer's Reference Manual uses the
stack-address size for the frame pointer and for the locals (`frame-ptr := eSP`,
`ESP := ESP - ZeroExtend(imm16)`, LEAVE `ESP := EBP`). Measured on QNX 4.0:
with ESP = 0F7C0F48 ENTER left EBP = 00000F58, the next `[EBP-4]` read hit an
unmapped page and QNX stopped with `Proc fault 1 ... fault e+6`. Pinned by
`EnterLeave32BitStackTests` (three tests, all fail on the old code). The
16-bit-stack paths are unchanged.

#### The U/S bit of a page-fault error code is set only at CPL 3

The data and instruction fault paths set U/S for any CPL other than 0. CPL 0, 1
and 2 are all supervisor level for paging (Intel SDM Vol 3A §4.6), so a fault in
QNX 4.0's ring-1 Proc was reported as a user fault. Pinned by
`SystemTablesThroughPagingTests.Page_fault_at_cpl_1_reports_supervisor_level`
(fails on the old code). The page walk itself still makes no U/S check.

#### A data read or write that faults abandons the instruction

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

#### A fault inside a fault handler is an ordinary fault; only a fault during delivery escalates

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

#### A 386 TSS gives its ring-0 stack at the 386 offsets, and a 32-bit gate pushes the whole ESP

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

#### GDT, LDT, IDT and TSS accesses go through the page tables when paging is on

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

#### String instructions with 32-bit addressing use the full ESI / EDI / ECX

MOVS, STOS, LODS, CMPS and SCAS cut ESI / EDI to 16 bits before the memory
access, so in a 32-bit protected-mode segment every element past 64 KB went
to the wrong address. INS and OUTS used SI / DI / CX whatever the address
size. They now go through the 32-bit-offset accessors above 0xFFFF (the rule
the ModR/M operand helpers already had) and count in ECX. Found on SCO Xenix
386 2.3.4: its kernel copies the boot information with MOVSD to EDI =
0x11624, the dword went to 0x1624, the kernel took 0 as its first free page,
ran its destructive memory test over its own code and returned into the
middle of an instruction. Tests: `tests/Instructions/StringOps32BitAddressTests.cs`.

#### The privilege level right after setting CR0.PE is 0, not the low bits of CS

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

#### ESC and WAIT raise the coprocessor-not-available fault (vector 7)

With CR0.EM or CR0.TS set, an ESC (D8-DF) is #NM, and WAIT is #NM when MP and
TS are both set (80386 Programmer's Reference Manual, interrupt 7; the 80286
MSW has the same bits). Before, ESC was always skipped. QNX 4 runs with EM = 1
and emulates the coprocessor in its #NM handler. Tests:
`tests/Instructions/CoprocessorNotAvailableTests.cs`.

#### LGDT / LIDT with a 16-bit operand on the 80386 keep a 24-bit base

The 80386 manual: with a 16-bit operand LGDT/LIDT load a 24-bit base and the
6th byte is not used. The emulator used all 32 bits, so the SCO Xenix 386
boot loader (6th byte 0x92) got GDT base 0x9209BE1A and triple-faulted on its
first far jump. The test that pinned the old 386 behaviour is replaced by one
for each operand size in `DescriptorTableRegister286Tests.cs`.

#### The 80286 SGDT/SIDT store 0xFF in the 6th byte; LGDT/LIDT keep a 24-bit base

On the 80286, SGDT and SIDT wrote the base's top byte (0x00) as the 6th
byte, as a 386 does. The 80386 Programmer's Reference Manual, SGDT/SIDT
compatibility note: "The 80286 stores 1's in these upper bits". MINIX 2.0's
getprocessor() tells a 286 from a 386 by that byte, so on the 80286 PC/AT
the MINIX boot monitor took the CPU for a 386, ran a 32-bit PUSHFD, and
looped for ever on the invalid-opcode exception with a blank screen. LGDT
and LIDT on the 80286 now drop the 6th byte (24-bit base, 24 address
lines). The 80386 and later are unchanged: they store all 32 bits. New
tests are in `tests/Instructions/DescriptorTableRegister286Tests.cs`.

#### LLDT now loads the LDT descriptor in protected mode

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

#### The 8088 single-step test harness compares only what a test names

`SingleStepTests8088Harness` compared every register a test did not list with 0, so every case failed: the test files
list only the registers that CHANGED. The final values are now laid over the initial ones before the comparison.

The harness reads these optional environment variables:

- `SSTEST_MAX_CASES`: the most cases to run for each opcode (not set: all of them).
- `SSTEST_OPCODE_FILTER`: a regular expression; only the files whose name matches are run.
- `SSTEST_REPORT_FILE`: the absolute path of a file that gets the report for each group.
- `SSTEST_FIRST_FAIL_DETAIL=1`: the report shows the first failing case of each group.

### Removed

#### `AttachPagedMemoryWindow`

Gone with "Every access goes over the bus" under Changed: fetches, loads and stores call the bus.

#### `CycleTiming.Timing` and the tables it read

Gone with "Clock counts of the 8086, 80186 and 80286 from Intel's manuals" under Changed: each instruction carries its
clock counts with the manual and page they were read from.
