# IBM System/360 and System/370 CPU - plan

**Next:** the debugger leftovers of step 9 below. The rest of this plan is built: `RetroCore.CPU.S370`
(on `CpuBase`, with the decoder, disassembler, every instruction group, interruptions, DAT,
clocks and timers), its tests and speed test, and the machines in `RetroCore.Machines.S370`.

This plan covers the CPU only: registers, instructions, the debugger, and small standalone
programs run from unit tests.

## Decisions (Ronny, 2026-12-01)

- **One package for both machines:** `RetroCore.CPU.S370`, with a model setting. Each
  instruction is marked with the models that have it; the lookup table is built for the
  chosen model when the CPU is created. An instruction the model does not have runs as an
  illegal operation, the same as on the real machine.
- **Each model starts up its own way.** A model is a small description: which instruction
  groups it has, which registers exist, and the value of every register after reset.
  `Reset()` applies the model's own values. Every start-up value is taken from the
  reset section of that model's Principles of Operation and cited in the code. None is
  written from memory.
- Package and class names follow `NAMING.md`: package `RetroCore.CPU.S370`, classes
  `S370Cpu`, `S370Registers`, `CpuStateS370`, `S370Disassembler`. Folder layout as
  `RetroCore.CPU.MCS51` (src, tests, perf, docs).
- **Base packages: the same as the 68K and 6809 CPUs (Ronny, 2026-12-01).** The rename of
  the framework to `RetroCore.*` has not been run, so every NuGet CPU (68K, 6809, MCS51, ...)
  still builds on the old-name base packages. The S/370 does the same: `CpuBase`,
  `RegistersBase` with `[Register]`, `DisassemblerBase`, `SystemBus`/`MachineBuilder`, the
  DAP debugger packages and `PerfHarness`. It is renamed with everything else when the
  rename runs. (An earlier instruction of the same day, "nothing from RetroCoreLabs", was
  replaced by this one after the comparison with the other CPUs.)

- **Character set: EBCDIC (Ronny, 2026-12-01).** System/360 and System/370 text is EBCDIC.
  One shared code-page table translates EBCDIC to and from ASCII/Unicode, both ways. It is used by
  the console, by the disassembler's character constants, by the debugger's storage dump and by
  the test programs. No part of the code may treat a storage byte as ASCII.
- **Decoder from metadata (Ronny, 2026-12-01).** Each row of the opcode table carries its handler.
  The per-model lookup arrays are built once from those rows, and the hot path decodes with one
  array index. There is never a switch on the mnemonic or the opcode.

- **Open: decimal operands that overlap in a way the manual forbids.** GA22-7000-4 page 148
  says such overlap is "recognized as a data exception" because the codes become invalid during
  the operation. This core reads both operands before storing anything, so such a program gets
  a result instead of the exception. This must be built digit by digit before phase 7 can close.

- **Speed idea for the performance phase (structure only; source: a description of another
  emulator, not proof of hardware behaviour).** Keep a pointer into the current instruction page
  so most fetches need no address check, and drop it on a branch out of the page, on LPSW and on
  storage-key changes. Measure with PerfHarness before and after; adopt it only if it wins.

- **Open: MVCL and CLCL are interruptible on the real machine** (GA22-7000-4 pages 127 and
  134). They run to completion in one step until the interruption system exists; then they
  must stop between units of operation with the registers updated so they resume.

- **Reference test programs (2026-12-01).** Four self-checking stand-alone programs from
  another emulator's test folder run in `S370ReferenceProgramTests` ([Explicit]; images in the
  S370 media folder, Downloads\hercules-tests, with a SOURCE note). float passes. Red until
  built, each with its stop reason: bc-ilc (needs program interruptions and the
  extended-control PSW check), skey370 (needs STIDP and storage keys), fix-page (needs the
  extended-control PSW and the model-dependent E502 assist). Their expected values are test
  material, not proof.

## Sources (the authority, in this order)

1. IBM System/360 Principles of Operation, GA22-6821-8 (November 1970).
2. IBM System/370 Principles of Operation, GA22-7000-4 (September 1975).
3. IBM System/370 Reference Summary, GX20-1850-3 - opcode and format tables.
4. Ronny's two research notes, "RetroCore IBM Mainframe Emulation" and "RetroCore IBM
   Instruction Set and Decoding" (kept outside the repository). They list every
   System/360 and System/370 opcode with its layout and the model groups from SATK.
   They are a map. The manuals decide.

**Clean room (Ronny, 2026-12-01).** The code is written from the manuals. Other
emulators and microcode projects (Hercules, the Cornwell S/370 emulator, MicroSim360 and
others) are NOT read while writing the CPU, so their style and layout do not shape ours.
They are opened only when we are stuck, or need something the manuals do not describe, and
then only as a spec: nothing is ported. Their test programs, test vectors and the SATK
assembler may be used as test material. Agreeing with another emulator is never proof;
the manual is.

## Models

| Model | What differs | When |
|---|---|---|
| System/360 (general) | Base, decimal, floating point, protection groups. No control registers. | first |
| System/370, 24-bit, basic control mode | Adds the 370 instructions (`MVCL`, `CLCL`, `ICM`, `STCM`, `CS`, `CDS`, shifts, ...), 16 control registers. | second |
| System/370 extended control mode | Different PSW layout. Needs interrupts to matter. | with the interrupt plan |
| System/360 Model 20, Model 67 | Different register count / own virtual memory. Separate models. | only if a program needs them |

Which optional groups a model has (decimal, floating point, protection) is part of the
model description, so a machine can say exactly what it has.

## Hot path design

- **`CpuStateS370`** - one plain struct with public fields, held as a field on
  `S370Registers` (never a property, it would copy):
  - `GPR0` .. `GPR15` as `uint`, side by side, read with `Unsafe.Add`.
  - floating-point registers 0, 2, 4, 6 as `ulong` raw bits.
  - control registers `CR0` .. `CR15` as `uint` (System/370 only).
  - the PSW kept as separate fields, not one packed word: instruction address,
    condition code, program mask, key, problem-state bit, wait bit, control mode,
    interrupt masks. A `PSW` property packs and unpacks the 64 bits for the
    debugger and for `LPSW` / `SPM` / `BALR`.
  - cycle and instruction counters, stop state.
- **Fetch:** read the first halfword from main storage (big-endian). The top two bits of the
  first byte give the length: 2, 4 or 6 bytes. Fetch the rest only when needed.
- **Dispatch:** a 256-entry table of static handlers indexed by the first byte, built
  once for the chosen model. Opcodes that use a second byte (System/370 `B2xx`) get a
  small second table. Handlers decode their own fields with shifts and masks; no
  object is created per instruction and no text is built.
- **Addresses:** base + index + 12-bit displacement, masked to 24 bits. Register 0 as base
  or index means "none".
- **Floating point:** IBM hexadecimal floating point is done with integer arithmetic,
  exactly as the manual describes: base-16 exponent, the guard digit, truncation. A host
  `double` is NEVER used for it (different base and different mantissa width; it would
  give wrong bits).
- **Decimal:** packed-decimal is done digit by digit as the manual says, with data
  exceptions and decimal overflow.
- **Exceptions before interrupts exist:** an instruction that should cause a program
  interruption (illegal operation, privileged operation, addressing, specification, data,
  overflow, divide) records the interruption code and the instruction length, and stops the
  CPU with a clear stop reason that names the code. When the interrupt plan is done, the
  same point delivers the real old/new PSW swap. Nothing is skipped silently.

## Cycle timing (planned from the start)

- The Principles of Operation defines WHAT an instruction does, never HOW LONG it takes.
  Timing belongs to each physical model (360/30, 360/65, 370/145, 370/158, 370/168 ...) and
  is published in that model's own timing manual (the "Functional Characteristics" or
  instruction timing manuals). Not yet found or read for any model.
- So timing is part of the model description: a per-model timing table that each handler
  charges from. The cost is not always a constant: `MVC`, `MVCL`, decimal and floating-point
  times depend on length, operand values and alignment, so a table entry can be a small
  formula, written as the model manual gives it.
- A model with no timing manual read yet (the general "System/360" and "System/370" models
  used for instruction tests) counts instructions only, and says so in its description. It
  never charges made-up numbers.
- The cycle count feeds the scheduler later (timers, TOD clock, CPU timer, device timing).
  Whether MVS needs exact timing is NOT known; this design allows both without rework.
- Work items: find the timing manual for the first real target model (for MVS 3.8J one of
  the 370/145, 155-II, 158, 165-II or 168 named in IBM's MVS program directory), and for
  one System/360 model. Search the internet (bitsavers first) and keep a source note.

## Metadata

- Every register has an `S370Register` attribute on its property (with group, display order and trace
  columns): GPRs, FPRs, CRs, the full PSW and each decoded PSW field.
- Every instruction handler has one attribute with: opcode, format (RR, RX, RS, SI, S,
  SS), mnemonic, the models and groups that have it, privileged yes/no, whether it sets
  the condition code, and flags for the debugger (branch, call, return, reads storage,
  writes storage).
- The disassembler reads the same attributes. It prints the IBM form (`BCR 15,14`) and
  the assembler short form (`BR 14`) as an option, and never changes the bytes.
- No architectural stack pointer exists. Call and return depend on the program's own
  convention (`BALR 14,15` / `BR 14`). The call-stack view is designed in step 9, not
  assumed.

## Steps (outstanding work)

9. **Debugger.** Follow the `retrocore-cpu-dap-validation` skill (DAP server and the
   Avalonia debugger): breakpoints at
   `ExecuteOne`, the shared trace ring with the register trace columns, stepping, memory
   read through the debugger path that changes nothing, PSW and condition code shown
   decoded, EBCDIC beside hex in memory views, and the generated `DAP.md`. Decide the call
   stack rule from `BAL`/`BALR`/`BAS` and the return through the link register, and test
   it.
   Not checked yet: whether the generated `DAP.md` and the call stack rule exist.

## After this plan

Built: interruptions, storage keys, EC mode, timers, DAT, channels, devices and IPL, the
generic machines, the console and the drawn front panels. Still open:

- **Machines (Ronny, 2026-12-01):** one or more machine packages for specific System/360
  and System/370 models (for example a 360/40 and a 370/158), built with the machine builder (under its new `RetroCore.*` name):
  memory and the CPU set to that model (its instruction groups, reset values and timing
  table). Interrupts, storage keys, timers, channels and devices are then added per model.
  Whether the models become one machine class with a model setting or one class per model
  is decided when the first two are known (rule in the `retrocore-machine-integration`
  skill: different chips or memory map = separate classes).
  Today the generic machines take the model and CPU id as settings (Machines.S370 TODO.md).

## Dynamic address translation (DAT) - design, 2026-12-02

Source: GA22-7000-4 "Dynamic Address Translation", pages 57-62.

**Built 2026-12-02** (`S370Cpu.Translation.cs`, tests `S370TranslationTests.cs`): the table
walk, translated operands, instruction fetch and EXECUTE subject, the three exceptions with
nullify/suppress and the address at 144-147, page-crossing operands checked whole before any
byte moves. LRA and PTLB built 2026-12-02; the translation-lookaside buffer too (`S370Cpu.Tlb.cs`, tests
`S370TlbTests`). Left: moving the walk behind the shared `IAddressTranslator` if its fault kinds can carry the 370's
three.

**What the manual says (read 2026-12-02):**
- Translation is on when the EC PSW bit 5 is one. Control register 0 bits 8-9 give the page
  size (01 = 2K, 10 = 4K), bits 11-12 the segment size (00 = 64K, 10 = 1M); any other code,
  or bit 10 one, is a translation-specification exception (suppressed).
- Control register 1: bits 0-7 segment-table length (in 64-byte units, minus one), bits 8-25
  the segment-table origin (six zeros appended).
- Segment-table entry: bits 0-3 page-table length (sixteenths, minus one), bits 8-28
  page-table origin (three zeros appended), bit 31 invalid. Bits 4-7 and 29-30 nonzero:
  translation-specification "normally" (model choice - this core checks them).
- Page-table entry (16 bits): page address in bits 0-11 (4K) or 0-12 (2K); invalid bit 12
  or 13; bits 13-14 (4K) or 14 (2K) must be zero; bit 15 is free for the program.
- Segment index outside the table length, or invalid segment: segment-translation exception
  (nullified). Page index (top four bits) outside the length, or invalid page:
  page-translation exception (nullified). A table entry outside storage: addressing
  (suppressed). Table fetches ignore protection.
- Translated: instruction addresses, branch targets, storage operands, LRA's operand.
  NOT translated: SSK/ISK/RRB operands, LA/MC/shift/I/O "addresses", interruption locations,
  channel addresses.

**Read 2026-12-02 (pages 63-64, 78-79, the interruption-code table):**
- Codes: segment translation 0x0010 and page translation 0x0011 (both nullified: the old PSW
  points AT the instruction), translation specification 0x0012 (suppressed: the old PSW
  points past it). ILC 1, 2 or 3 = the instruction's length.
- On a segment- or page-translation exception the logical address goes to locations 145-147
  and zero to 144 (the bits below the page are unpredictable - this core stores the whole
  address). Not for LRA, which sets a condition code instead.
- Causes 1-3 (control register 0) are checked on any translation; causes 4-5 only for table
  entries actually used.
- TLB: its size and structure depend on the model, and the CPU need not keep anything in it
  ("information is not necessarily retained in the TLB"). A table change only has to show
  after PTLB. This core keeps 1,024 valid translations (`S370Cpu.Tlb.cs`); PTLB, SET PREFIX and a
  CPU reset clear them. LRA never uses them.

**Design (to check against the reading above):**
- A sealed `S370Translator` in the CPU package, implementing the shared
  `IAddressTranslator` (RetroCore's one MMU interface), holding a small TLB array.
- Every storage access in the CPU goes through one place that translates logical to real
  BEFORE any byte moves: `CheckOperand` becomes "check and translate"; an operand that crosses
  a page boundary is checked page by page, so nothing is stored when the second page faults.
- With translation off the path costs one test of the PSW bit; no translator call.
- Tests: tables built in test storage from the manual's formats, one test per exception
  rule above, proven able to fail.

## Status 2026-12-02 (interruptions and leftovers)

Built (GA22-7000-4): external interruption (interrupt key, external signals 2-7; CR0 bits 25-26;
BC/EC code placement; external before I/O), restart interruption (old 8, new 0; System/360 has
none), SSM special-operation suppression (CR0 bit 1), READ DIRECT / WRITE DIRECT through
`IS370DirectControl`, STAP / STPX (prefix always 0), MVCL and CLCL stopping part-way in pieces of
2048 bytes (the piece size is a chosen value; the manual leaves it to the model). I/O
interruptions no longer clear the wait bit before storing the old PSW.

Open:
- interval timer (clock comparator and CPU timer are built, see the timing status below);
- SET PREFIX and prefixing of every real access (the channel package's CAW/CSW accesses too);
- SIGNAL PROCESSOR and the multiprocessor external sources;
- STORE CHANNEL ID: needs a new member on `IS370Channels`;
- machine checks: the emulator has no source of one;
- the machine must wire the interrupt key, external signals and restart (console/UI), and keep
  calling `ExecuteOne` while stopped in a wait so a key press or restart can end it;
- no test covers CLCL keeping its progress after an access fault part-way.

## Status 2026-12-02 (multiprocessing feature on one CPU)

Built (GA22-7000-4 chapter "Multiprocessing", pages 95-101, and pages 109-113):
- **Prefixing** (page 96): `S370Cpu.RealToAbsolute` exchanges real 0-4095 with the 4K block
  the prefix names. Applied to operands, instruction fetch (and EXECUTE's subject),
  segment- and page-table fetches, every interruption's old/new PSW and code fields, the CSW
  and I/O address the CPU stores on an I/O interruption, the translation-exception address
  (144), MONITOR CALL's 148/156, and the block addresses of SSK, ISK and RRB (keys belong to
  absolute storage). With a nonzero prefix an operand crossing a 4K boundary is split there.
  Prefix 0 costs one compare on the fast paths. The debugger's memory reads are absolute.
- **SET PREFIX** (page 109): word boundary, privileged, operand access checks; operation
  exception without the feature. GA22-7000-4 lists no check of the new value; GA22-7000-6
  page 10-10 makes it model dependent (test it and give an addressing exception, or "hang
  up" later). This core tests that the whole 4K block is installed. **STORE PREFIX** stores
  the real register.
- **SIGNAL PROCESSOR** (pages 97-100, 110-111): one CPU in the configuration. Any address
  other than `CpuAddress` (R3 bits 16-31) is not operational, CC 3. To itself: sense,
  external call (a second one refused with status bit 24), emergency signal, start (no
  effect: it is running), stop (stopped state at the end of the instruction, after pending
  interruptions), restart, CPU reset and initial CPU reset (CC 0, then the reset);
  unassigned orders and IMPL (no reloadable control store) store invalid-order status, CC 1.
  CC 2 (busy) cannot happen with one CPU: every order it accepts from itself is finished
  before its next instruction.
- **Emergency signal and external call** external interruptions (page 87): codes 1201 and
  1202, CR0 bits 17 and 18, the sender's address at 132-133 in BC and EC mode, below the
  timer/key/signal set and in that order.
- **Stopped state** (pages 30-31): `StopMode.STOP`, `S370Cpu.Stopped`; `Start()` and a
  restart leave it. `CpuReset()` and `InitialCpuReset()` (page 51) are public.
- **Feature setting:** `S370ModelProfile.Without(...)` and a CPU constructor taking a
  profile. Without `Multiprocessing`, SIGP, SPX, STPX and STAP are operation exceptions.
- **Channels:** they must apply the prefix to their own CAW (72), CSW (64) and channel ID
  (168) references, but not to I/O data, CCWs, IDAWs (page 96). New interface
  `IS370ChannelPrefixing.PrefixChanged`; channels that do not implement it make a nonzero
  SET PREFIX stop with "not modeled yet".

Still open:
- malfunction alert and TOD-clock sync check: need a second CPU or clock;
- the machine has to give the operator a start key (`S370Cpu.Start`) for the stopped state.

## Status 2026-12-02 (time-of-day clock, clock comparator, CPU timer)

Ronny decided (2026-12-02): the clock's time base is a setting with both choices built -
machine time (emulated machine time, the clock started from the host date and time at
power-on; the default) and host time (the host's wall clock).

Built (GA22-7000-4 "Time-of-Day Clock", "Clock Comparator", "CPU Timer" pages 46-49; external
interruptions pages 86-88; SCK, SCKC, SPT pages 108-109; STCKC, STPT pages 111-112; STCK page
141):
- `S370TodClock` (new file `S370TodClock.cs`): 64-bit integer counter, bit 51 = 1 microsecond
  (the manual's basic form), bits 52-63 not provided. States set, not set, stopped; error and
  not operational cannot happen (no clock malfunction, power always on). STORE CLOCK values
  are unique: when the clock has not stepped since the last store, the last value plus one is
  stored in bits 52-63 (page 47 allows those bits for this). TOD-clock switch
  (`SettingEnabled`, starts in enable-set, a chosen value). Not touched by any reset.
- Power-on: the manual gives zero, not set (`PowerOn`). The machines use
  `PowerOnFromHostDate(offset)`: host UTC date and time plus an offset, set state.
- Time zone: the architecture has none; the clock runs on GMT (page 47). The offset is a
  host-side setting that only moves the power-on value.
- Time sources (`IS370TimeSource.cs`): `S370MachineTimeSource` (a delegate the machine
  supplies; `BeforeTimeRestart()` must be called before the machine's time count restarts
  from zero, and a count that goes backwards without it throws) and `S370HostTimeSource`
  (DateTime.UtcNow as nanoseconds since 1900).
- Clock comparator and CPU timer (`S370Cpu.Timing.cs`): bits 0-51 (the comparator compares
  the 52 bits the clock provides; the manual's basic comparator is bits 0-47 and allows more).
  Requests are conditions, not latches; comparator ranks above CPU timer, both below
  emergency signal and external call. The CPU timer counts in the running and wait states,
  not in the stopped state (nor at a breakpoint or a crash stop). Power-on and initial CPU
  reset zero both. A wait enabled for either keeps the CPU running until it comes due.
- Control register 0 bit 2: with it one, SCK leaves the clock stopped (CC 3 from STCK) until
  LCTL or an initial CPU reset makes it zero. This core counts the clock-synchronization
  facility as part of the multiprocessing feature (my reading, not stated in the manual).
- Fast path: one test of the PSW external mask and control register 0 bits 20-21 per
  instruction; only when both are on is the source read and compared with the next due time.

The machine must add (another agent owns `RetroCore.Machines.S370`):
- setting `clock` = `machine` | `host` (default `machine`), .ini line `clock machine`, help
  line "clock machine|host - time base of the time-of-day clock and CPU timer: emulated
  machine time (default) or the host's real clock";
- at construction: `_cpu.TodClock = new S370TodClock(source)` then
  `PowerOnFromHostDate(TimeSpan.Zero)`; machine source =
  `new S370MachineTimeSource(() => DeviceScheduler!.CurrentTime.Nanoseconds)`;
- in `Reset()`: call `BeforeTimeRestart()` on the machine source before
  `DeviceScheduler.ResetScheduling()`;
- on a change of the setting: `_cpu.ChangeTimeSource(newSource)`.

Still open: the interval timer (location 80), store status (SIGP stop and store status), the
TOD-clock sync check interruption (needs a second clock).

## 2026-12-02: the "not modeled yet" stops the manuals define

Sources: GA22-7000-4 (System/370) and A22-6821-7 (System/360, December 1967). GA22-6821-8 is
not on bitsavers (the `princOps` folder has -0, -6 and -7 only), so the System/360 rules below
cite -7.

Done in `RetroCore.CPU.S370`:
- **Program-event recording** (`S370Cpu.ProgramEventRecording.cs`, pages 39-44). Control
  registers 9-11 and EC PSW bit 1 are copied when an instruction starts and used for the
  whole instruction (pages 40-41). Events are recorded where they happen: the eight branch
  handlers call `SuccessfulBranch`; `Write8/16/32` record stores into the area (implied stores
  for interruptions, the interval timer and store status go straight to the bus and are not
  monitored, page 43); `S370Registers.SetGeneral` ORs a bit into `AlteredGenerals` on every
  write, equal value or not (page 43). PER code at 150, PER address at 152 (EXECUTE's address
  for a subject), interruption code bit 8, shared with another program exception in one
  interruption (page 41), after the SVC interruption for SVC (page 41), with a concurrent
  specification exception for a PSW error that LPSW or SVC introduced (page 44, rule 5). At an
  MVCL or CLCL unit boundary a recognized event interrupts there (the model-dependent case page
  41 allows). MVCL now writes its count registers back unchanged at the start, because it is
  "always considered to alter" all four (page 43). PER is part of the translation feature
  (Appendix A, page 249). Cost with PER off: one test per instruction in `ExecuteOne`, one test
  per storage write, one OR per register write, one store per branch.
- **Store status** (`S370Cpu.StoreStatus.cs`, page 54): CPU timer 216, clock comparator 224,
  PSW 256 (BC: ILC 0, code 0), prefix 264, FP registers 352, general registers 384, control
  registers 448, all absolute; 268 left alone. Operator function `StoreStatus()` works only in
  the stopped state (page 247). SIGP stop-and-store-status (order 09, page 98) stops at the end
  of the SIGP, then stores. Installed with the translation or multiprocessing feature (pages 50
  and 249).
- **Interval timer** (`S370Cpu.IntervalTimer.cs`, pages 49-50 and 86; A22-6821-7 pages 81-82):
  basic form, one unit in bit 23 per 1/300 s on the injected time source, counted against an
  anchor that moves in exact 10 ms steps (three periods), so nothing is rounded; several
  periods at once after a delay (page 49 allows it); request 0080 on the step from zero or
  positive to negative; CR0 bit 24 submask; not counted in the stopped state; real location 80
  (prefixed), not protected, change bit set. New facility `S370Facility.IntervalTimer` (every
  System/370, page 249; optional on System/360, A22-6821-7 page 82).
- **USASCII-8 mode** (System/360 PSW bit 12, A22-6821-7 pages 36, 39, 58 and 71): signs 1010 /
  1011 and zone 0101 for AP, SP, ZAP, MP, DP, CVD (sign) and UNPK, ED, EDMK (zone). Removed in
  System/370 (GA22-7000-4 Appendix B, page 251).
- **SIGP program reset / initial program reset to itself** (pages 51 and 97): new optional
  channel interface `IS370ChannelReset.IoSystemReset()`, then CPU reset or initial CPU reset
  (`S370Cpu.ProgramReset`). No channels attached: CPU part only. Channels attached without the
  interface (a wiring mistake; the channel subsystem has it): loud stop, nothing changed.
- **Machine checks**: no source exists ("A machine check can be caused only by a machine
  malfunction", page 172). PSW bit 13, CR14 and CR15 are kept as the manual gives them; the
  machine-check new PSW at 112 is never loaded. `S370Cpu.MachineCheckSources` says so.

Needed outside this package:
- `RetroCore.Machines.S370`: a System/360 machine has no time-of-day clock, so it must set
  `S370Cpu.IntervalTimerSource` to its machine time source; a System/370 machine needs nothing
  (the timer follows `TodClock`'s source, also after `ChangeTimeSource`). A console key for the
  operator store-status function would call `S370Cpu.StoreStatus()` while the CPU is stopped.

Left, and why:
- **DIAGNOSE (83)**: model dependent; GA22-7000-4 page 103: "The CPU performs built-in
  diagnostic functions, or other model-dependent functions ... The use depends on the model",
  condition code unpredictable. The "Functional Characteristics" books do not
  define it either: the 370/155 (GA22-6942-1), /158 (GA22-7011-4), /165 (GA22-6935-0) and /168
  (GA22-7010-4), all on bitsavers under `pdf/ibm/370/funcChar/` and in the local downloads, were
  searched as text: the 155 and 158 mention it only as an instruction that is not retried, the
  165 and 168 not at all. The hardware functions would be in a model's customer-engineer
  maintenance library, which was not looked for in this pass. (Not checked here: the DIAGNOSE
  codes VM/370 guests use are, as far as I know, defined by VM/370's CP, not by a CPU.) It
  is a specification exception, the reference behaviour (no IBM source found).
- Malfunction alert and TOD-clock sync check: need a second CPU or clock.
