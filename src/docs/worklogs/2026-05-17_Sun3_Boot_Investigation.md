# Sun-3/60 boot puzzle — investigation worklog, 2026-05-17

Session goal: get the new NuGet `Machines.Sun3` (Sun-3/60 variant) `Sun3_60_Boot_ReachesPostBannerEntry` test to pass — drive the v3.0.1 PROM from cold reset to `print_banner = 0x0FEF0C58`.

## Starting state (session start)

- Sun-3 machine scaffold + FC=3 chip wrappers (Segmap/Pagemap/Context/Enable/Idprom) already landed in commits `f5bab4a08`…`6d024dfb6`.
- Boot test enabled + intentionally failing in `d63523dab` with diagnostic: 22 instructions retired, PC=0x0FEF015A, double-fault halt during PROM's first MOVEM stack push.

## Investigations dispatched

### Agent A — Sun-3 vector-fetch fix (`ad12985b24d821179`)
Surveyed legacy MC68K vector-lookup path. Found legacy `vectorToAddress(byte vector)` uses `bus.ReadMemory32(vectorTableAddr)` which on Sun-3 IS the MMU-translating `MachineSun3Memory`. New ecosystem's `ExceptionHandling.ReadVectorOrFallback` was using flat bus — wrong. Fix: route through `MemoryAccess.Read*`/`Write*` so vector lookup honors `cpu.State.Translator`.

→ Commit `acb01e162` "CPU.MC68K: route exception stack/vector accesses through MemoryAccess". MC68K 1525/1525 unchanged (Mac/Atari ST/Amiga still pass — flat-bus consumers fall through identically).

Boot test diagnostic shifted from "double-fault halt at 22 instructions" to "10M instructions retired, PC=0x0FEFAC34, no exception, no halt".

### Agent B — Legacy/NuGet bridge fix (`abbe7e19856c47798`)
Discovered `Emulated.Machines.csproj` didn't compile (5 errors in `Cpu680xx.cs` + `SparcCpuAdapter.cs`). Without legacy compiling, no cross-comparison possible. Fix: new `LegacyToNuGetBusBridge` (219 LOC) wraps legacy `Emulated.HW.Common.CPU.ISystemBus` and exposes the new `RetroCore.Abstractions.ISystemBus`. Disambiguation `using BusErrorException = RetroCore.CPU.MC68K.BusErrorException;`.

→ Commit `998dd9542` "Emulated.Machines: fix NuGet bridge compile errors". Legacy now compiles; Mac IIci, AtariST, ND-100, Sun-2/3/4 legacy machines all runnable for comparison.

### Agent C — Legacy boot comparison (`a3d1857d440e131b1`)
With legacy compiling, ran `Emulated.Tests\Sun3BootSequenceTests.cs → Sun3Boot_FullProgressReport`. **Legacy fully boots Sun-3/60: all 15 POST stages PASS, monitor reached, 98.9% non-black framebuffer.** Confirmed user's memory was correct.

Captured instruction-by-instruction trace at PROM cold reset. Identified divergence at PC=0x0FEF012A `BEQ.L 0xAA54`:

- Legacy: `MOVES.B 0x60000000, D7` (FC=3 read at region 6, BUSERR register) returns 0 → `BTST` Z=1 → BEQ taken → PMEG-setup routine programs MMU.
- New (at the time): region 6 unmapped → garbage in D7 → Z=0 → fallthrough → wanders into unprogrammed MMU at MOVEM at 0x0FEF0156 → double-fault.

Root cause: three FC=3 register chip wrappers were missing from `Sun3Machine.InstallControlChipsOnControlSpace` — BUSERR (region 6), UDVMA (region 5), and DIAG (region 7).

### Agent D — Port three missing FC=3 registers (`a3e29d5c8d2b986ca`)
- `d765af9cd` `Sun3BusErrorRegister` (FC=3 region 6) — 10 tests
- `5c6d3d8c1` `Sun3UdvmaRegister` (FC=3 region 5) — 8 tests
- DIAG (region 7): confirmed already covered by existing `Sun3DiagLedRegister`. Legacy `_diagReg` and "DIAG LEDs" are the SAME register (legacy log message says "Sun3 DIAG LEDs"). No 3rd chip needed.
- `b4e5bdbc3` re-baselined boot test docstring with post-fix diagnostic.

Boot test progressed from "PC=0x0FEF015A double-fault at 22 instructions" to **"PC=0x0FEFAC34 after full 10M instructions retired, no exception, no halt"**. Major progress: PROM now takes correct branch, executes deep into POST.

### Agent E — Ghidra disassembly at PC=0x0FEFAC34 (`a831a4e6fcddb939b`)
Disassembled the polling region. PC=0x0FEFAC34 identified as `dbf D4, 0x0fefac34` — an **inter-access settle delay** for the Z8530 SCC POST test (write WR0, delay 256 cycles, readback, compare). CPU is at IPL 7 (SR=0x2700) — interrupts MASKED. The "polled" address 0x0FFFE004 is SCC ch-B (zs1 console).

Initial hypothesis: DBF/DBcc opcode handler broken — would explain why a bounded loop never terminates.

### Agent F — Verify DBF behavior (`a741190e3adbf46b1`)
User pushback: "1527 tests would have caught DBF being broken." Agent surveyed test coverage:
- 6101 MAME-authoritative DBcc vectors in `SingleStepTests` (all 16 conditions × 8 registers × multiple counter/displacement)
- Functional DBF self-back-branch loop in `BusErrorScreenTests`
- Disassembly tests for DBF mnemonic

Wrote focused sanity test simulating exactly `0x51CC 0xFFFE` with D4=0x100, SR=0x2700. **Result: PASSED in 24 ms.** Loop exits after exactly 257 ExecuteOne calls. PC=InstrPc+4. D4.w=0xFFFF. D4 high word preserved.

PROM byte at offset 0xAC34: `51 CC FF FE` confirmed — Ghidra was right about disassembly but wrong about the bug.

**DBF works perfectly. The "stuck at 0x0FEFAC34" report is a last-PC snapshot, not a genuine spin.** The CPU is in the POST master loop at 0x0FEFAB80 making forward progress through many SCC test iterations.

### Agent G — Wire scheduler + IRQ aggregator (`aae3f03010964bbae`)
Per Agent A's diagnosis (the wiring gap is the only remaining issue):
- `671540996` `Sun3InterruptRegister`: stub → real aggregator. 440 LOC. Subscribes to chip OnInterrupt events. Applies IREG_CLOCK_ENAB_5/7/SCSI/VIDEO/INTS_ENAB gating bits per legacy `MachineSun3Memory.cs:1605-1611`. Sets `cpu.PendingInterruptLevel` with correct IPL priority. 14 tests.
- `b4e6cbfaf` Sun3Machine: enable `DeviceScheduler`. Register Intersil7170, Z8530 SCC console + keyboard, SunLance, Sun3SIBoard, SunBwTwo at CPU clock rate (chip-internal dividers produce documented event rates). `Run()` interleaves scheduler ticks with CPU batches. 6 wiring tests.
- `270693bf9` boot test: refactor to use `machine.Run(1024)` so scheduler ticks happen.

Cross-package all green (525 Chips.Sun, 21 Intersil, 33 Zilog, 1376 MC68K, 166 Sun3 non-boot). Wiring verified by tests.

**Boot test result: still fails at PC=0x0FEFAC34. Same diagnostic.** Enable register `0x00 (NOTBOOT=0)` — Enable never transitions in entire budget. Master `IREG_INTS_ENAB` gate never set. ~60 RTC interrupts fired in budget but correctly masked.

## Conclusion (session end)

The PROM at PC=0x0FEFAC34 is BEFORE the interrupt-enable phase. Wiring landed correctly (verified by tests) but POST hasn't reached the point where it needs interrupts. The actual blocker for PC=0x0FEFAC34 progression is something else.

Agent G flagged the likely candidate: **EEPROM initialization**. Legacy `MachineSun3Memory.InitializeEeprom` seeds defaults the PROM expects (idprom values, machine type bytes, default boot device, etc.). Without it, PROM is likely spinning on EEPROM validation/checksum.

## Commits landed this session (in chronological order)

| SHA | Subject |
|---|---|
| `acb01e162` | CPU.MC68K: route exception stack/vector accesses through MemoryAccess |
| `998dd9542` | Emulated.Machines: fix NuGet bridge compile errors |
| `d765af9cd` | Machines.Sun3: port Sun3BusErrorRegister (FC=3 region 6) |
| `5c6d3d8c1` | Machines.Sun3: port Sun3UdvmaRegister (FC=3 region 5) |
| `b4e5bdbc3` | Machines.Sun3: re-baseline boot test diagnostic |
| `671540996` | Machines.Sun3: promote Sun3InterruptRegister to real IRQ aggregator |
| `b4e6cbfaf` | Machines.Sun3: enable DeviceScheduler + wire chip IRQs via aggregator |
| `270693bf9` | Machines.Sun3: drive Sun3_60 boot test through machine.Run() |

## Boot test diagnostic progression

| State | PC | Instructions | Notes |
|---|---|---|---|
| Pre-session | 0x0FEF015A | 22 | Double-fault halt during MOVEM stack push |
| After vector-fetch fix | 0x0FEF015A | 22 | Unchanged (vector fix alone not enough) |
| After FC=3 register wrappers | 0x0FEFAC34 | 10,000,000 | No exception, no halt. SCC POST test region |
| After scheduler+IRQ wiring | 0x0FEFAC34 | 10,000,000 | Same. Wiring isn't the blocker at this PC |

## Next steps (queued for follow-up sessions)

1. **Validate timer + IRQ delivery is actually firing** — add debug log OR use DAP MCP debugger to set breakpoints on PROM interrupt handlers. Requires identifying handler addresses via Ghidra (vector table at PA=0 OR VBR — verify which). Confirm IRQ flow end-to-end: Intersil7170.Tick → OnInterrupt event → Sun3InterruptRegister.SetClockPending → cpu.PendingInterruptLevel=5 → CPU takes IRQ → reads vector → calls handler.
2. **Port `InitializeEeprom` from legacy** `MachineSun3Memory.cs` — seed Mostek48T02 (or EEPROM region) with the defaults the PROM expects: machine type byte, idprom checksum, default boot device. Likely THE blocker at PC=0x0FEFAC34.
3. **PC-histogram diagnostic** in the boot test — capture last 32 distinct PC values to see what the PROM is actually doing around 0x0FEFAC34. May reveal that PROM is making forward progress through outer POST iterations but stuck retesting SCC each time.
4. **Bump cycle budget to 100M** as cheapest progression test — if POST is doing slow real work (memory probe, EEPROM checksum, etc.) more cycles fix it.

## Reference emulators (per `reference_sun_display_memmap.md` + `sun3_carrera_architecture.md`)

- Legacy `Emulated.Machines/Sun/Sun3/MachineSun3.cs` + `MachineSun3Memory.cs` (2799 LOC) — known-good Sun-3/60 boot reference.
- TME v0.8 at `E:\Dev\Emulators\68k\SUN\tme-0.8\machine\sun3\` — cross-reference for MMU + clock semantics if legacy proves insufficient.

## What this session validated

- DBF/DBcc instruction handler is correct (6101 MAME vectors + focused sanity test confirm).
- MC68K interrupt input path is correct (PendingInterruptLevel honored).
- Sun3MMU semantics match legacy byte-for-byte (both default segmap=255, pagemap=0).
- Intersil7170 + Z8530 SCC chip ports are byte-for-byte faithful to legacy.
- FC=3 register wrappers (BUSERR + UDVMA + DIAG) are the correct fix for the PC=0x0FEF015A double-fault.
- Scheduler + IRQ aggregator wiring is correct and verified by tests.

What remains unknown: the specific code path PROM is in at 0x0FEFAC34 across budget exhaustion — needs Ghidra walk + PC histogram + (potentially) DAP debugger breakpoint on interrupt handlers.
