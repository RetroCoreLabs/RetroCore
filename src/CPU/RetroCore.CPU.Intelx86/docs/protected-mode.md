# Protected mode in RetroCore.CPU.Intelx86

This page describes what the package `RetroCore.CPU.Intelx86` does once a
program sets the PE bit of CR0: how protected mode is entered, how an address
is translated, how faults, interrupts, gates and task switches work, what is
not modelled, and what a machine has to wire. It is written for someone who
builds a machine around `Cpu8086` or who wants to know how far the processor
model goes. Real mode is not covered here.

File names on this page are relative to the package folder.

---

## 1. Which processor levels have protected mode

The level is chosen in the constructor: `new Cpu8086(bus, CpuLevel.Intel80386)`.

| Level                      | What it has                                                                 |
|----------------------------|-----------------------------------------------------------------------------|
| `Intel8086`, `Intel8088`, `Intel80186` | No protected mode. Opcode `0F` is not an escape on these levels. |
| `Intel80286`               | Protected mode through `LMSW`, descriptor tables, gates, task switching. 24-bit segment bases. No paging, no control-register moves. |
| `Intel80386`               | Adds `MOV` to and from CR0, CR2, CR3 and DR0-DR7, paging, FS and GS, 32-bit segments and gates, virtual-8086 mode. |
| `Intel80486`               | Adds `INVLPG`, the 32-entry TLB, CR0.WP, the alignment check, `MOV` to and from the test registers. No CR4. |
| `Intel80486DX`             | Adds CR4 (reached with `MOV CR4`), CPUID and the math unit.                  |

The instructions of each level are put in the dispatch table once, when the
CPU is constructed (`src/DispatchTable.cs`).

---

## 2. Entering and leaving protected mode

After reset CR0.PE is 0, GDTR is base 0 with limit `FFFF`, and IDTR is base 0
with limit `03FF`.

A program enters protected mode the way it does on the real processor:

1. It builds a GDT in memory, with at least a code descriptor and a data
   descriptor, and loads GDTR with `LGDT`. The limit is the size of the table
   in bytes minus one. On the 80286, and with a 16-bit operand size on later
   levels, `LGDT` and `LIDT` load a 24-bit base.
2. It loads IDTR with `LIDT`, so that interrupts and faults can be delivered.
3. It sets CR0.PE: with `LMSW` (80286 and later) or with `MOV CR0` (80386 and
   later).
4. It makes a far `JMP`, which loads CS from the GDT.

Both ways of writing CR0 end in `Cpu8086.OnCr0Changed()`. That method copies
the PE bit into the mode flag `CpuState8086.Pmode` and switches the address
translator: `RealModeSegmenter` while PE is 0, `ProtectedModeSegmenter` while
PE is 1.

Between step 3 and step 4 the CS register still holds what real mode loaded
into it. The processor keeps fetching through that cached base and limit, and
the privilege level stays 0 until CS is loaded with a protected-mode
descriptor.

A `MOV CR0` whose value has PG set and PE clear is refused with #GP(0) and
CR0 keeps its value; in real mode that is interrupt 13 without an error code.

`LMSW` can set PE but cannot clear it. `MOV CR0` can clear it, so an 80386 or
later goes back to real mode by clearing PE; the 80286 needs a processor
reset. On the 80386 and later a segment register keeps its cached base and
limit after PE is cleared, until the register is loaded again.

---

## 3. Segments

Files: `src/Translation/SegmentDescriptor.cs`, `src/Translation/SegmentLoader.cs`,
`src/Translation/DescriptorReader.cs`.

### 3.1 The cached descriptor of each segment register

Beside the 16-bit selector, `CpuState8086` holds for each of CS, DS, ES, SS,
FS and GS a cached base, limit and access word (`CsBase`, `CsLimit`,
`CsAccess` and so on). The limit is in bytes, with a page-granular limit
already expanded. The access word holds the access byte of the descriptor in
its low byte and the G, D/B, L and AVL bits in its high byte.

Address translation reads only these cached values. The descriptor tables are
read when a segment register is loaded, not on each memory access.

### 3.2 `SegmentDescriptor`

`SegmentDescriptor.Parse` turns the 8 bytes of a descriptor into a value with
these members:

| Member            | Meaning                                                    |
|-------------------|------------------------------------------------------------|
| `Base`            | Linear base address, 32 bits                               |
| `Limit`           | Limit in bytes (G bit already applied)                     |
| `AccessByte`      | P, DPL, S and the 4-bit type                               |
| `Flags`           | G, D/B, L, AVL                                             |
| `Present`, `Dpl`, `Type` | The fields of the access byte                       |
| `IsCodeOrData`    | The S bit: false for a TSS, an LDT or a gate               |
| `IsCode`, `IsData`, `Readable`, `Writable`, `IsConforming` | Decoded type bits |
| `Granular`, `DefaultIs32Bit` | The G bit and the D/B bit                        |

`PackAccess()` gives the access word of section 3.1 and `UnpackAccess` splits
it again.

### 3.3 Loading a segment register

`SegmentLoader.Load(ref cpu, segIndex, selector)` writes the selector and the
cached descriptor. The index is 0 = ES, 1 = CS, 2 = SS, 3 = DS, 4 = FS, 5 = GS.

- In real mode and in virtual-8086 mode the base is the selector times 16 and
  the access byte is `93`. The limit is set to `FFFF`, except in real mode on
  the 80386 and later, where the cached limit is kept.
- In protected mode the descriptor is read from the GDT, or from the LDT when
  bit 2 of the selector is set. A selector outside its table raises #GP with
  the selector as error code. A null selector is stored in DS, ES, FS or GS
  with an empty cached descriptor, so that a later access through it faults;
  in CS or SS it raises #GP(0). On the 80286 the base is cut to 24 bits.
- Loading a code or data descriptor sets its accessed bit in the table. The
  80286 and 80386 write the byte on every load, the 80486 only when the bit
  is still clear.

`SegmentLoader.LoadDataChecked` is the load used by `MOV` to a segment
register, `POP` of a segment register and `LDS`, `LES`, `LFS`, `LGS`, `LSS`.
In protected mode it first checks the descriptor:

- DS, ES, FS, GS: the descriptor must be data or readable code, else #GP.
  Unless it is conforming code, both the RPL of the selector and the current
  privilege level must not be above its DPL, else #GP. Not present is #NP.
- SS: the descriptor must be writable data with RPL and DPL equal to the
  current privilege level, else #GP. Not present is #SS. A null selector is
  #GP(0).

Far `CALL`, far `JMP`, far `RET`, `IRET`, interrupt delivery and task switches
make their own checks and then call `SegmentLoader.Load`.

The segment properties of `Intel8086Registers` (`cpu.Registers.CS = value`
and the others) write only the selector. They do not touch the cached
descriptor. Code that sets up a CPU by hand, such as a test, has to fill the
cached base, limit and access word itself or call `SegmentLoader.Load`.

### 3.4 Reading a descriptor without loading it

`DescriptorReader.TryRead` returns the parsed descriptor of a selector and
changes nothing. It returns false for a null selector and for a selector
outside its table. `LAR`, `LSL`, `VERR`, `VERW`, `LLDT`, `LTR`, the far
transfers, the gates and the task switch use it.

---

## 4. Address translation

File: `src/Translation/ProtectedModeSegmenter.cs`.

For each byte, or for a whole word or doubleword that lies on one page, the
translator does this:

1. It takes the cached descriptor of the segment register the access goes
   through.
2. Present bit clear: the access is refused.
3. Offset above the limit: refused. For an expand-down data segment the test
   is turned round: an offset at or below the limit is refused.
4. A write to a code segment, or to a data segment that is not writable, is
   refused. Read and execute rights are checked when the register is loaded,
   not on each access.
5. Linear address = base + offset.
6. With CR0.PG clear the linear address is the physical address. With CR0.PG
   set the page tables are walked (section 4.1).
7. The A20 line of the board is applied to the physical address.

A refused access in steps 1 to 4 raises #SS(0) when it went through SS and
#GP(0) otherwise.

### 4.1 Paging

Two-level 32-bit paging: CR3 names the page directory, bits 31-22 of the
linear address pick the directory entry, bits 21-12 the page-table entry,
bits 11-0 the offset in the page.

- The accessed bit is set in the directory entry and in the page-table entry.
  The dirty bit is set in the page-table entry on a write.
- The U/S and R/W bits of the two entries are combined, and the stricter one
  counts. An access at privilege level 3 to a supervisor page faults. A write
  at level 3 to a read-only page faults.
- At privilege levels 0 to 2 every present page can be read and written,
  except on the 80486 and later with CR0.WP set: there a write to a read-only
  page faults too.
- The processor's own reads and writes of the GDT, LDT, IDT and TSS go
  through the same page walk, always at supervisor level.
- **4 MB pages.** With CR4.PSE set, a directory entry with its PS bit set maps
  a 4 MB page by itself.
- **Global pages.** With CR4.PGE set, the G bit of an entry marks its cached
  translation as global.

A page fault sets CR2 to the linear address and raises #PF with this error
code:

| Bit | Set when                                                        |
|-----|-----------------------------------------------------------------|
| 0   | The page was present and the access broke its rights            |
| 1   | The access was a write                                          |
| 2   | The access was made at privilege level 3                        |

### 4.2 The TLB

- The 80486 and later have the 32-entry TLB of the i486 for 4 KB pages: 8 sets
  of 4 entries with the pseudo-LRU replacement of the data sheet.
- The 80386 has one cached translation, that of the page walked last.
- A 4 MB page uses that single cached translation on every level.

| Event                          | What is dropped                           |
|--------------------------------|-------------------------------------------|
| `MOV CR3`                      | Every cached translation                  |
| `MOV CR4`                      | Every cached translation                  |
| Task switch that changes CR3   | Every cached translation                  |
| `MOV CR0` or `LMSW` that changes PG or PE | Every cached translation       |
| Processor reset                | Every cached translation                  |
| `INVLPG`                       | The translation of that one page          |

The reset and the CR0 write are in Intel's manual of 1997 for the Intel486 and
later processors (Intel Architecture Software Developer's Manual, Volume 3,
order number 243192-001, Table 8-1 and section 9.9). The 80386 manuals name
only the load of CR3; the 80386 of this package does as the 80486. A new
`Cpu8086` starts with nothing cached.

A cached translation holds the R/W and U/S bits of its page, not the answer
to "may this be written". CR0.WP is looked at on every write, so setting or
clearing WP on the 80486 counts at once, also for a page that is cached.

---

## 5. Faults and interrupts

File: `src/Instructions/InstructionsInterrupts.cs`.

### 5.1 How a fault reaches its handler

A fault found in the middle of an instruction is thrown as
`Cpu8086FaultException`. `Cpu8086.ExecuteOne` catches it, puts EIP, ESP, the
other general registers and the flags back to what they were when the
instruction began, and delivers the fault. The handler therefore sees the
address of the instruction that faulted and can run it again.

`RaiseFault` delivers a fault. A second fault raised while the first one is
still being delivered (the IDT entry is bad, or a push of the frame faults) is
handled by the rule of the Intel manuals:

| While delivering            | New fault                          | Result            |
|-----------------------------|------------------------------------|-------------------|
| #DE, #TS, #NP, #SS or #GP   | #DE, #TS, #NP, #SS or #GP          | #DF, error code 0 |
| #PF                         | #PF, #DE, #TS, #NP, #SS or #GP     | #DF, error code 0 |
| #DF                         | any fault                          | shutdown          |
| anything else               | any fault                          | the new fault     |

A fault inside a handler that is already running is an ordinary fault.

When the handler is a task behind a task gate, the delivery lasts until the
selectors of the new task's TSS are checked (section 8). A fault of that
check is a new fault during the delivery and follows the same table: a #GP
whose handler task has a bad code segment selector becomes #DF, an invalid
opcode in the same place is followed by the #TS as itself.

On shutdown the CPU sets `CpuState8086.Shutdown`, stops running instructions
and calls `Cpu8086.OnShutdown`. Only `Cpu8086.Reset()` ends it.

### 5.2 Delivery through the IDT

With PE set, an interrupt or fault with vector `n` reads the 8-byte gate at
IDTR base + `n` * 8. These gate types are accepted:

| Type | Gate                    |
|------|-------------------------|
| `5`  | Task gate               |
| `6`  | 16-bit interrupt gate   |
| `7`  | 16-bit trap gate        |
| `E`  | 32-bit interrupt gate   |
| `F`  | 32-bit trap gate        |

The checks, in this order. The gate error code is `n` * 8 + 2, plus 1 for an
interrupt from outside the program (NMI or an interrupt request; on the 80286
also the single-step trap, vector 9 and vector 16).

1. Gate beyond the IDTR limit: #GP(gate error code).
2. Another gate type: #GP(gate error code). On the 80286 the 32-bit gates
   `E` and `F` are another type.
3. `INT n` in virtual-8086 mode with IOPL below 3: #GP(0).
4. For `INT n`, `INT 3` and `INTO`: gate DPL below the current privilege
   level: #GP(gate error code). An interrupt from outside and an exception
   are not checked against the gate DPL.
5. Gate not present: #NP(gate error code).
6. A task gate makes a task switch (section 8) and the steps below do not
   apply.
7. The code selector in the gate: null is #GP(0); not a code segment or
   outside its table is #GP(selector); not present is #NP(selector);
   non-conforming code with DPL above the current privilege level is
   #GP(selector). For an interrupt from outside the program 1 is added to
   these error codes too.

The handler runs at the DPL of a non-conforming code segment, and at the
current privilege level for a conforming one.

If that level is more privileged than the interrupted code, the stack is
switched first:

- SS and the stack pointer for the new level are read from the TSS that TR
  names, at the offsets of that TSS type: a 16-bit TSS has SP0 at offset 2
  and SS0 at offset 4, 4 bytes for each level; a 32-bit TSS has ESP0 at
  offset 4 and SS0 at offset 8, 8 bytes for each level. An entry beyond the
  TSS limit is #TS(TR selector); that is also what happens when no TSS is
  loaded.
- The new stack is checked before it is loaded: the selector, its RPL and
  DPL, a writable data segment, present, and room for 10 bytes (16-bit gate)
  or 20 bytes (32-bit gate).
- The old SS and stack pointer are pushed on the new stack.

Then the flags, CS and the instruction pointer are pushed, and the error code
when the fault has one. A 32-bit gate pushes doublewords, a 16-bit gate
pushes words. If one of these pushes faults after a stack switch, SS and ESP
are put back to the values of the interrupted code before that fault is
delivered.

An interrupt gate clears IF; a trap gate leaves it. Both clear TF, NT and RF.
CS is loaded with its RPL set to the new privilege level.

In real mode on the 80286 and later the interrupt table is at the IDTR base,
and a vector beyond the IDTR limit raises #GP.

### 5.3 Instructions that need privilege level 0

In protected mode at a privilege level other than 0, and in virtual-8086
mode, these raise #GP(0): `LGDT`, `LIDT`, `LLDT`, `LTR`, `LMSW`, `CLTS`,
`HLT`, `MOV` to and from the control, debug and test registers, `INVLPG`,
`INVD` and `WBINVD`.

`IN`, `OUT`, `INS` and `OUTS` are allowed when IOPL is not below the current
privilege level. Otherwise the 80286 raises #GP(0), and the 80386 and later
look the port up in the I/O permission bitmap of the TSS.

---

## 6. IRET and far RET

File: `src/Instructions/InstructionsControlFlow.cs`.

`IRET` works in this order:

1. In protected mode, outside virtual-8086 mode, with the NT flag set: a task
   return (section 8). Nothing is popped.
2. In virtual-8086 mode with IOPL below 3: #GP(0).
3. With a 32-bit operand size three doublewords are popped (EIP, CS, EFLAGS),
   otherwise three words.
4. A 32-bit `IRET` at privilege level 0 whose popped EFLAGS has VM set enters
   virtual-8086 mode: ESP, SS, ES, DS, FS and GS are popped as well.
5. If the RPL of the popped CS is above the current privilege level, the
   return goes to a less privileged level: the stack pointer and SS are
   popped too, and each of ES, FS, GS and DS that the new level may not use
   is loaded with the null selector.
6. The selectors are checked before anything is loaded (RPL, null, table
   limit, code segment, DPL, present, and the same for SS on a return to a
   less privileged level).
7. IOPL is taken from the popped flags only at privilege level 0, and IF only
   when the privilege level is not above IOPL.

A far `RET` makes the same selector checks and the same return to a less
privileged level.

---

## 7. Call gates

File: `src/Translation/CallGate.cs`.

A far `CALL` or far `JMP` whose selector names a call gate (type `4` 16-bit,
type `C` 32-bit) goes through the gate:

- Gate not present: #NP(gate selector).
- Gate DPL below the current privilege level or below the RPL of the
  selector: #GP(gate selector).
- The target must be a code segment, with DPL not above the current
  privilege level, and present: #GP or #NP with the target selector.
- A conforming target runs at the caller's privilege level. A non-conforming
  target runs at its DPL.
- A far `JMP` through a gate to a more privileged level is #GP.
- A far `CALL` to a more privileged level switches to the stack the TSS
  names for that level, after the same checks as in section 5.2. The old SS
  and stack pointer are pushed, then the parameters are copied from the
  caller's stack (the count is the low 5 bits of byte 4 of the gate), then
  the return address. A 32-bit gate uses doublewords, a 16-bit gate words.
  With no TSS loaded this is #TS(0).

The 32-bit call gate (type `C`) is a gate on the 80386 and later only. On
the 80286 a far `CALL` or `JMP` to it is #GP(selector), see section 8.

---

## 8. Task switching

File: `src/Translation/TaskSwitch.cs`.

| What starts it                                   | What happens                                                        |
|--------------------------------------------------|---------------------------------------------------------------------|
| Far `CALL` to a TSS or through a task gate        | The new TSS is marked busy, the old TR selector is written into its back link, NT is set. |
| Far `JMP` to a TSS or through a task gate         | The old TSS is marked not busy, the new one busy. No back link. The new task runs with NT clear, whatever the flags in its TSS hold. |
| Interrupt or fault through a task gate in the IDT | As a far `CALL`. An error code is pushed on the stack of the new task. |
| `IRET` with NT set                               | The back link of the current TSS names the task to return to, which must be busy; the current TSS is marked not busy and NT is cleared. |

The busy bit, the NT flag and the back link follow the table of the manual of
each processor (80286 manual, Table 8-2; 80386 and i486 manuals, Table 7-2).
For the NT flag of the new task after a far `JMP` these three manuals print
"cleared"; Intel's manuals for the Pentium and later print "no change". The
package has no such processor. After `IRET` the new task has the NT flag its
TSS holds.

Both TSS formats are handled: the 32-bit TSS (type `9`, busy `B`) and the
16-bit TSS of the 80286 (type `1`, busy `3`). The state of the task that
stops is saved in the format of its own TSS, and the new state is loaded in
the format of the new one.

The 80286 knows the 16-bit TSS only. Its manual says that the descriptor
types `8` to `F` cause a protection exception on the 80286, so the types the
80386 added are refused there with the fault the 80286 manual prints for a
descriptor of a wrong type:

| On the 80286                                              | Fault                    |
|-----------------------------------------------------------|--------------------------|
| Far `CALL` or `JMP` to a 32-bit TSS (`9`, `B`) or a 32-bit call gate (`C`) | #GP(selector) |
| A task gate that names a 32-bit TSS                        | #GP(TSS selector)        |
| `IRET` with NT set, back link to a 32-bit TSS              | #TS(back link)           |
| `LTR` with a 32-bit TSS                                    | #GP(selector)            |
| A 32-bit interrupt or trap gate (`E`, `F`) in the IDT      | #GP(vector * 8 + 2)      |

Who may switch, for a far `CALL` and a far `JMP`: the DPL of the descriptor
the selector names (the TSS, or the task gate) must not be below the current
privilege level and not below the RPL of the selector, else #GP(selector),
with the address of the `CALL` or `JMP` saved. Behind a task gate the DPL of
the TSS is not looked at. For a task gate in the IDT see section 5.2; `IRET`
is not checked. Intel's 386 and 486 manuals print #TS on the `CALL` page and
#GP on the `JMP` page and in the chapter on exceptions; #GP is used for both,
as the 80286 manual has it.

A task gate named by a far `CALL` or `JMP` must be marked present, else
#NP(gate selector). The privilege check comes first.

Checks on the new TSS, in this order. "Selector" is the selector of the new
TSS: the operand of the `CALL` or `JMP`, the selector in the task gate, or
the back link that `IRET` follows.

| Check                                                            | Fault                                   |
|------------------------------------------------------------------|-----------------------------------------|
| The selector has its local bit set (a TSS may only be in the GDT), is null, lies past the end of the GDT, or does not name a TSS | See the next table |
| The TSS is not present                                           | #NP(selector)                           |
| `CALL`, `JMP` or an interrupt to a TSS that is busy, the running task included | #GP(selector)             |
| `IRET` to a TSS that is not busy                                 | #TS(selector)                           |
| Limit below `67` (32-bit TSS) or below `2B` (16-bit TSS)         | #TS(selector)                           |

The fault for a selector that cannot be used is the one Intel's manuals print
on the page of the instruction:

| Way of switching                          | 80286          | 80386 and later |
|-------------------------------------------|----------------|-----------------|
| Far `JMP`                                 | #GP(selector)  | #GP(selector)   |
| Far `CALL`                                | #GP(selector)  | #GP(selector)   |
| `INT n`, exception or interrupt through a task gate | #GP(selector) | #TS(selector) |
| `IRET` with NT set                        | #TS(selector)  | #TS(selector)   |

For a far `CALL` on the 80386 and later Intel's page prints #TS; #GP is
used, as for the privilege check above. The same page and the `INT` page
print #TS for a busy TSS, while the chapters on multitasking and on
exceptions say a switch to a busy task is a general protection exception;
#GP is used. None of these choices is measured on a real processor.

All of these checks are made before anything of the running task is saved or
changed. A fault from one of them is taken in the running task, and for a
`CALL`, `JMP`, `INT n` or `IRET` the address saved for the handler is the
address of that instruction, so the handler can repair the cause and run the
instruction again. An interrupt from outside that goes through a task gate
keeps the address of the instruction that would have run next, and the error
code of its fault has the EXT bit (bit 0) set.

On the 80286 the EXT bit is also set when the event is the single-step trap,
vector 9 or vector 16: the 80286 manual counts these three as events from
outside the program. On the 80386 and later the bit is set for NMI and
interrupt requests only.

After these checks the switch is made. The state of the running task is saved
in its TSS. Every register in the new TSS is put in place, the segment
selectors as plain numbers with no descriptor behind them; TR names the new
task, its TSS is busy, and for a `CALL` or an interrupt the back link is
written and NT is set. Then the loaded selectors are checked, in the order
LDT, CS, SS, DS, ES, FS, GS, and each one that passes gets its descriptor:

| Check                                                       | 80286          | 80386 and later |
|-------------------------------------------------------------|----------------|-----------------|
| LDT selector: in the GDT, inside it, an LDT descriptor, present | #TS(LDT selector) | #TS(LDT selector) |
| CS: inside its table and a code segment                     | #TS(selector)  | #TS(selector)   |
| CS: present                                                 | #NP(selector)  | #NP(selector)   |
| CS: DPL equal to the RPL of the selector (conforming: not above it) | #TS(selector) | #TS(selector) |
| SS: inside its table                                        | #SS(selector)  | #TS(selector)   |
| SS: a writable data segment                                 | #GP(selector)  | #TS(selector)   |
| SS: present                                                 | #SS(selector)  | #SS(selector)   |
| SS: DPL equal to the privilege level of the new task        | #SS(selector)  | #TS(selector)   |
| SS: RPL equal to the DPL                                    | not checked    | #TS(selector)   |
| DS, ES, FS, GS: inside its table, and data or readable code | #GP(selector)  | #TS(selector)   |
| DS, ES, FS, GS: present                                     | #NP(selector)  | #NP(selector)   |
| DS, ES, FS, GS: DPL not below the privilege level of the new task, unless conforming | #GP(selector) | #TS(selector) |

The privilege level of the new task is the RPL of its CS selector. A null
selector is allowed in DS, ES, FS and GS. A null LDT selector is allowed too:
the task then has no local table, and a selector with the local bit set gives
#GP when it is loaded. A virtual-8086 task (VM set in the flags of its TSS)
loads its segment registers the real-mode way and only its LDT selector is
checked.

A fault from this second part is taken in the new task: the address saved for
the handler is the first instruction of the new task, which has not run, and
the handler's stack comes from the new task's TSS. Nothing is loaded after
the fault, so the registers that were not yet checked hold their selector and
cannot be used to reach memory. Intel's manuals say the handler of #TS must
be a task behind a task gate, so that it has registers it can trust.

The order in which a real processor checks the registers is not known: the
tables of the 80286 and the 80386 manuals list them in different orders, and
Intel's manual of 1997 calls the order model specific. It matters only when
more than one selector is wrong.

The entry point of the new task is not checked against the limit of its code
segment by the switch itself. The fetch of the first instruction does it, with
the same result: #GP(0) in the new task, its first instruction not run.
Intel's 386 manual prints #GP(0) for this on the pages of `JMP`, `INT` and
`IRET` and #TS(0) on the `CALL` page alone; the 80286 manual prints #GP(0) on
all four. #GP(0) is used for every way of switching.

Only the registers are saved. The static fields of the old TSS - the LDT
selector, CR3, the stacks of levels 0 to 2, the T bit and the I/O map base -
are read when a task is entered and never written.

What is saved and loaded:

- 32-bit TSS: EIP, EFLAGS, the eight general registers, ES, CS, SS, DS, FS,
  GS. The LDT selector and CR3 are loaded from the new TSS; a changed CR3
  drops the cached translations.
- 16-bit TSS: IP, FLAGS, the eight 16-bit registers, ES, CS, SS, DS, and the
  LDT selector on load. CR3 is left alone. FS and GS are loaded with the null
  selector and the upper halves of the general registers are set to `FFFF`;
  Intel's manuals do not say what a real processor puts there, and this has
  not been measured.

Every task switch sets CR0.TS.

---

## 9. Virtual-8086 mode

- It is entered by a 32-bit `IRET` at privilege level 0 whose EFLAGS image has
  VM set (section 6).
- The segment registers are loaded the real-mode way (base = selector times
  16, limit `FFFF`), the privilege level is 3, and addresses still go through
  paging.
- An interrupt or fault leaves virtual-8086 mode: the stack is switched to
  SS0:ESP0 of the TSS, then GS, FS, DS, ES, SS, ESP, EFLAGS, CS and EIP are
  pushed, and ES, DS, FS and GS are cleared. The handler's code segment must
  be non-conforming with DPL 0, else #GP.
- `INT n` and `IRET` raise #GP(0) when IOPL is below 3. `LAR`, `LSL`, `ARPL`
  and the instructions of group `0F 00` raise #UD, as in real mode.

---

## 10. What is not modelled

- **The 80386's TLB.** The 80386 has one cached translation, not 32.
- **CR4 below the later 486 DX.** `MOV CR4` raises #UD below
  `Intel80486DX`. On that level CR4 keeps every bit written; the page walk
  uses PSE (bit 4) and PGE (bit 7), and no other CR4 bit has an effect.
- **Global pages on a CR3 load.** A `MOV CR3` drops every cached translation,
  global ones included.
- **Hardware breakpoints.** DR0-DR7 are stored and read back. They cause no
  debug exception. The single-step trap (TF) works and sets bit 14 of DR6.
- **Test registers.** `MOV` from a test register reads 0; `MOV` to one is
  logged and dropped.
- **LOADALL** (`0F 05` on the 80286, `0F 07` on the 80386 and later) and
  **ICEBP** (`F1`) only write a line in the log.
- **Stack limit on a return.** Far `RET` and `IRET` do not check that the
  words they pop lie inside the stack segment before they pop them.
- **`IRET` with NT set and no TSS loaded** writes a line in the log and does
  nothing. "No TSS loaded" is TR with base 0 and limit 0, which is what a
  reset leaves here. Intel's manual of 1997 gives the task register of the
  Intel486 base 0 and limit `FFFF` after a reset; the 80286 and 80386
  manuals do not give it.
- **The EXT bit for processor exceptions.** Not set for vector 7 on the 80286
  (two pages of the 80286 manual do not agree on it) and for no processor
  exception on the 80386 and later (their manuals have no list).
- **The order of the busy check and the present check of a new TSS.** The
  tables of the manuals have present first, the pages of the instructions
  busy first. Present is checked first.
- **Leaving shutdown.** Only a reset ends shutdown.
- **CR0.WP on the 80486.** With WP set, a supervisor write to any read-only
  page faults. The i486 manual of 1992 can be read as protecting only user
  pages; which reading matches the real processor has not been measured.

---

## 11. Wiring a machine

Protected mode needs nothing from the machine beyond what the CPU needs in
real mode. The tables (GDT, LDT, IDT, TSS, page tables) are built by the
program that runs, in the machine's memory.

1. Construct the CPU at the level of the board:
   `new Cpu8086(bus, CpuLevel.Intel80286)` or higher. Every read and write of
   the CPU, the descriptor tables and page tables included, goes over that
   bus.
2. Interrupt requests: call `SetInterruptLine` from the interrupt controller
   and set `OnInterruptAcknowledge` to return the vector. `SetNmiLine` is the
   NMI input.
3. The A20 line: call `SetA20Line` whenever the board changes it. While it is
   low, bit 20 of every physical address is 0, in real and in protected mode.
4. Shutdown: set `OnShutdown`. An AT board resets the processor there, which
   is how 80286 software gets back to real mode.
5. On a 486 board, `FitMathUnit(true)` fits the math unit on `Intel80486`;
   `Intel80486DX` always has it.

`src/Machines/IbmPc/RetroCore.Machines.PCAT/src/PcAtMachineBase.cs` in the
RetroCore repository shows all of this for an AT board.

---

## 12. Files

| File                                            | What it holds                                              |
|-------------------------------------------------|------------------------------------------------------------|
| `src/CpuState.cs`                               | CR0-CR4, GDTR, IDTR, LDTR, TR, DR0-DR7, the cached descriptors of the six segment registers |
| `src/Cpu8086.cs`                                | `OnCr0Changed`, `OnCr3Changed`, `InvalidatePage`, `SetA20Line`, `OnShutdown`, `Reset` |
| `src/Translation/SegmentDescriptor.cs`          | The 8-byte descriptor                                      |
| `src/Translation/SegmentLoader.cs`              | Loading a segment register                                 |
| `src/Translation/DescriptorReader.cs`           | Reading a descriptor without loading it                    |
| `src/Translation/ProtectedModeSegmenter.cs`     | Segment checks, paging, the TLB                            |
| `src/Translation/SystemMemory.cs`               | The processor's own accesses to GDT, LDT, IDT and TSS      |
| `src/Translation/TssStack.cs`                   | The stack of a more privileged level, from the TSS         |
| `src/Translation/CallGate.cs`                   | Far `CALL` and `JMP` through a call gate                   |
| `src/Translation/TaskSwitch.cs`                 | Task switching                                             |
| `src/Instructions/InstructionsInterrupts.cs`    | Fault and interrupt delivery                               |
| `src/Instructions/InstructionsControlFlow.cs`   | Far `CALL`, `JMP`, `RET` and `IRET`                        |
| `src/Instructions/InstructionsSystem.cs`        | `SGDT`, `SIDT`, `LGDT`, `LIDT`, `SMSW`, `LMSW`, `SLDT`, `LLDT`, `STR`, `LTR`, `VERR`, `VERW`, `LAR`, `LSL`, `CLTS`, `ARPL`, `INVLPG` |
| `src/Instructions/InstructionsX386.cs`          | `MOV` to and from the control, debug and test registers    |
| `src/MemoryAccess.cs`                           | Turns a refused access into #PF, #GP or #SS                |

The tests are in `tests/Instructions/` and `tests/Smoke/`.
