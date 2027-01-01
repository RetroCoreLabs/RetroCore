# RetroCore.CPU.S370

IBM System/360 and System/370 central processing unit for RetroCore, written
from IBM's manuals:

- IBM System/360 Principles of Operation, GA22-6821-8 (November 1970)
- IBM System/370 Principles of Operation, GA22-7000-4 (September 1975)
- IBM System/370 Reference Summary, GX20-1850-3 (opcode and format tables)

One core covers both machines. The model setting (`S370Model`) decides which instruction
groups exist, whether the 16 control registers exist, the power-on values and (for real
models, later) the instruction times.

## What is in it

- `S370Cpu` - the core: model, registers, main storage, power-on reset.
- `CpuStateS370` - the register state as plain fields for the fast path.
- MVC, XC, NC, OC, CLC, LM, STM and MVCL take an operand straight from main storage only when all of
  it lies in one 2K block, its translation and its storage key allow the access, and nothing has to
  see the single bytes (a bus watcher; for a store, program-event recording of storage alteration).
  Everything else goes byte by byte as before.

  | Instruction | Access exceptions (pages 80-82) | Overlap | Interruption points |
  |---|---|---|---|
  | MVC | second operand checked for fetch, then first for store, before any byte moves | byte by byte when the first operand begins inside the second, also through two logical pages on one frame (page 133) | none (not interruptible) |
  | XC, NC, OC | as MVC | always byte by byte, left to right | none |
  | CLC | both operands checked for all of their length, first one first; page 81 leaves open whether the part after the first unequal byte counts | fetches only | none |
  | LM, STM | the whole field checked before a register or a byte changes; off a word boundary the checked way (System/360: specification exception) | no second operand | none |
  | MVCL | both operands checked at the start of each unit; an exception ends only that unit, the registers stand at it | the destructive-overlap test is unchanged (condition code 3, nothing moved) | after every unit of at most 2,048 bytes, registers brought up to date first (pages 73-74) |
- `S370Registers` - the same state as described properties for debuggers, traces and
  front panels; packs and unpacks the 64-bit PSW (basic control mode layout).
- `S370MainStorage` - big-endian byte storage, 24-bit addresses, sized in 2,048-byte
  storage-key blocks.

- Multiprocessing feature for a one-CPU configuration: prefixing of every real address
  (`RealToAbsolute`), SET PREFIX / STORE PREFIX, SIGNAL PROCESSOR (other CPU addresses are
  not operational; orders to itself run as the manual defines), emergency-signal and
  external-call interruptions, the stopped state, CPU reset and initial CPU reset. The
  feature can be switched off with `S370ModelProfile.Without(S370Facility.Multiprocessing)`.

- Timing (GA22-7000-4 pages 46-49, 87-88): `S370TodClock`, the time-of-day clock (bit 51 =
  one microsecond, epoch 1900-01-01 GMT, set / not-set / stopped states, the TOD-clock switch,
  unique STORE CLOCK values); the clock comparator and CPU timer in the CPU (external
  interruptions 1004 and 1005, control register 0 bits 20 and 21; the CPU timer stands still
  in the stopped state); SCK, STCK, SCKC, STCKC, SPT, STPT; control register 0 bit 2 (TOD-clock
  sync control) holds a set clock stopped. The time base is injected: `S370MachineTimeSource`
  (emulated machine time, the default the machine uses) or `S370HostTimeSource` (the host's
  wall clock). The machine attaches the clock with `S370Cpu.TodClock`; with no clock the
  clock is not operational (STCK stores zeros, STCK and SCK give condition code 3, page 46), and
  the CPU timer keeps its value without counting (page 48 leaves that to the model; CHOSEN).
- Interval timer at real location 80 (GA22-7000-4 pages 49-50 and 86; System/360 A22-6821-7
  pages 81-82): one unit in bit 23 every 1/300 second on the injected time source
  (`S370Cpu.IntervalTimerSource`, else the clock's source), counted exactly (three periods to
  every 10 ms), not in the stopped state; external interruption code 0080, control register 0
  bit 24 on System/370. Facility `S370Facility.IntervalTimer`: on every System/370, optional on
  System/360. With no time source attached the timer does not count. In the wait state the
  word is updated late, as page 49 allows ("reduced by more than one unit in a single updating
  cycle"): the ended periods are subtracted at once when the CPU steps again or a channel
  touches the word (`IntervalTimerWordUse`: data bytes, CCW and IDAW fetches), and the wait
  sleeps to the period whose unit makes the count negative, so the interruption comes at the
  same machine time as with an update every period. A store to location 80 restarts the
  count from the stored value.
- Program-event recording (PER, GA22-7000-4 pages 39-44): control registers 9-11, EC PSW bit
  1, successful branching, instruction fetching (EXECUTE subject too), storage alteration and
  general-register alteration, PER code at 150 and address at 152, shared interruption with
  another program exception, after SVC, and at an MVCL/CLCL unit boundary. Part of the
  translation feature. With PER off the instruction pays one test.
- Store status (page 54): operator `S370Cpu.StoreStatus()` in the stopped state, and SIGNAL
  PROCESSOR stop-and-store-status. Absolute save area 216-511.
- SIGNAL PROCESSOR program reset and initial program reset to the CPU itself (pages 51 and
  97): I/O system reset through `IS370ChannelReset` on the channels, then CPU reset or initial
  CPU reset. Attached channels without that interface stop the CPU loudly.
- System/360 USASCII-8 mode, PSW bit 12 (A22-6821-7 page 71): signs 1010/1011 and zone 0101 in
  AP, SP, ZAP, MP, DP, CVD, UNPK, ED and EDMK.
- Machine checks: this core has no source of one (GA22-7000-4 page 172: "A machine check can
  be caused only by a machine malfunction"); PSW bit 13 and control registers 14-15 are kept
  as the manual gives them. See `S370Cpu.MachineCheckSources`.

- Instruction extensions, OFF by default (`S370ModelProfile.With(...)`): later IBM
  instructions that MVS 3.8J turnkey 5 switches on in System/370 mode, in three groups:
  `InstructionExtension` (general), `HexFloatExtension`, `BinaryFloatingPoint`. First pass
  runs 134 general instructions from SA22-7832-13 chapter 7 (immediate, relative branch and
  relative long, 20-bit displacement, distinct operands, load/store on condition, interlocked
  update, compare and branch, logical multiply/divide, add/subtract with carry, reversed
  load/store, storage-immediate, MVST, CLST, SRST, CKSM, TRTR). No row is
  without a handler. No crypto. See
  `s370-tk5-extra-instructions.md` in the shared architecture docs.
- BAS and BASR (BRANCH AND SAVE, GA22-7000-7 page 7-9) are in the `InstructionExtension` group:
  a System/370 feature that some models had (page D-4: standard on the 3081, not available on the
  3033). TK5's nucleus uses BAS.
- BSM, BASSM, TAM, SAM24, SAM31, EPSW, CRT, CLRT, CIT, CLFIT and CSST function code 1 run as
  the reference implementation runs them in System/370 mode (IBM defines no System/370 mode for
  them): always the 24-bit mode, no mode change; compare-and-trap is a data exception with code
  FF (stored at 144 in EC mode only). CSST function code 1 compares and swaps 64 bits made of a
  hidden high half (`GetGeneralHigh`) and the 32-bit register, which LLILF/LLILH/LLILL zero.

- Emulator-only extras, not IBM, OFF by default (`S370Cpu.ConfigureOptionalFacilities`):
  - `HostTcpIp` (+ `HostTcpIpProblemState`): operation code 75 gives the machine host sockets
    (`S370HostTcpIp`, 19 functions). Host sockets are never blocking; a call that must wait
    (send not finished, name lookup) runs the instruction again, so the machine thread never
    blocks and interruptions are taken between tries.
  - `HostCommandDiagnose`: DIAGNOSE code 8 passes a command line to `S370Cpu.HostCommands`
    (`IS370HostCommands`) when its first word is in `AllowedHostCommands` (empty by default:
    refused) and returns the answer in EBCDIC (IBM 1047). Every other DIAGNOSE code is a
    specification exception (reference behaviour, no IBM source found).
    The machine connects `HostCommands` to the host's command stack through the shared
    `IHostCommandMachine` (Emulation.Abstractions), which both hosts fill on attach.

- Hex floating-point group (`HexFloatExtension`), all 56 instructions from SA22-7832-13
  chapter 18 and the sign/zero loads of chapter 9: SQER/SQDR/SQXR/SQE/SQD, multiply and
  add/subtract (MAER..MSD), MEER/MEE, the unnormalized multiplies MY*/MAY*, extended loads
  (LPXR LNXR LTXR LCXR LXR), lengthen (LDER..LXE), LEXR, CXR, FIER/FIDR/FIXR, CEFR/CDFR/CXFR,
  CFER/CFDR/CFXR, LPDFR/LNDFR/LCDFR/CPSDR, LZER/LZDR/LZXR. All arithmetic is digit-exact
  integer work in `S370HexFloat` (no host floating point): the square root is taken digit by
  digit, multiply-and-add keeps the exact sum. Only registers 0, 2, 4, 6 exist; any other
  register number is a data exception with code 1 (as with the AFP-register control off),
  unless the binary floating-point group is also on.
- Binary floating-point group (`BinaryFloatingPoint`), all 100 rows: the IEEE instructions
  of SA22-7832-13 chapter 19 in short, long and extended (add, subtract, multiply, divide,
  square root, multiply and add/subtract, divide to integer, load FP integer, compare and
  compare and signal, sign loads, lengthen, round, convert to and from 32-bit fixed and
  logical, test data class), the FPC instructions (SFPC, EFPC, LFPC, STFPC, SRNM, SRNMB,
  LFAS, SFASR) and THDR/THDER/TBDR/TBEDR. `S370BinaryFloat` does all arithmetic as exact
  integer work (no host `float`/`double`): every FPC and M3/M4 rounding method, the five IEEE
  exceptions with their masks, flags, data-exception codes and scaled trap results, default
  NaN, NaN propagation, signed zeros and tiny results. With this group on, the 12 extra
  floating-point registers (1, 3, 5, 7-15, debugger names F1..F15) exist for every
  floating-point instruction, as if the AFP-register control were one; extended pairs are
  0, 1, 4, 5, 8, 9, 12, 13. Store status still saves only 0, 2, 4, 6. The DFP rounding bits
  of the FPC are not supported (no DFP).

## Not yet

Malfunction alert and TOD-clock sync check (need a second CPU; nothing here can request them).

Two host wiring mistakes still stop the CPU: channels without `IS370ChannelPrefixing` at a nonzero
SET PREFIX, and channels without `IS370ChannelReset` at a SIGP program reset. The channel subsystem
of `RetroCore.Buses.S370Channel` has both, so a machine never meets them.

Chosen or reference answers:
- DIAGNOSE codes other than the extras: specification exception (reference behaviour, no IBM
  source found). Searched: GA22-7000-4 page 103 ("The use depends on the model"), GA22-6942-1,
  GA22-7011-4, GA22-6935-0, GA22-7010-4.
- READ DIRECT with no equipment cabled: a byte of zeros (GA22-6845-3 page 14: an open-circuited
  input is a logical 0; hold-in is then down too).
- An interruption while the prefix block is outside storage (only after storage was made smaller
  with the prefix set): the CPU hangs, as GA22-7000-6 page 10-10 says; a reset ends that.

## Log

`S370Log` holds the on/off switches of every S/360 and S/370 log part (machine, cpu, channel,
dasd, tape, console, unitrecord, 3270, ctc), all off at start; the lines go through the shared
`Logger` at level Information with a `[S370 Part]` tag. A call site tests `S370Log.IsOn` before
it builds any text, so a part that is off costs one field read. The CPU's own lines (part `cpu`):
every interruption with its class, code (program-check name), ILC, old PSW and new PSW; wait state
entered; stop and start changes. Switched by the `s370.log` command (see the machine README).

## Framework

This package has no reference to the older framework packages. Debugger, trace and
speed-test integration follow when the renamed `RetroCore.*` base packages exist.

## License

MIT License — see [LICENSE](LICENSE).

Parts of this package come from [Hercules](https://github.com/SDL-Hercules-390/hyperion), each under its own licence: see
`THIRD-PARTY-NOTICES.txt`.
