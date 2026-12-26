# TODO — RetroCore.CPU.RiscV

```status
package: RetroCore.CPU.RiscV
phase: v1 done (8 / 8) + RV32M done + RV64I/M done + C done + Zba/Zbb/Zbs done + time CSR + A done + S-mode and Sv32/Sv39 MMU done
boots: N/A (CPU package)
tests: 1123 passed / 0 failed (all 569 official runs pass: rv32/rv64 ui/um/mi on IM and IMC, uc, uzba, uzbb, uzbs, ua, si, and the ui/um/ua/uc "v" tests under paging)
blocker: none
```

**Status:** **Done** (2026-05-17) — v1 RV32I + RV32M complete; shared decoder in place.
**Wave:** 2
**Briefing:** [`src/docs/architecture/rv32i-cpu-port-briefing.md`](src/docs/architecture/rv32i-cpu-port-briefing.md)
**Perf gate:** 30-32 M instr/sec (~32 ns/insn) on Intel i7-12700 — 30× the 1 M floor, matches v1 baseline.

## Completion checklist (8 / 8 green)

- [x] Build clean — 0 errors, 0 warnings
- [x] All per-instruction unit tests pass — 104 functional tests, zero regressions
- [x] `CpuRiscV : CpuBase` — typed `_regs`, `_disasm` fields, `Reset` calls `base.Reset()`, non-virtual `ExecuteOne`
- [x] `RiscVRegisters : RegistersBase` — `[RegisterGroup]` on the class, `[Register]` on every architectural register (PC + zero/ra/sp/gp/tp/t0..t6/s0..s11/a0..a7 + machine CSRs), `CpuRegisters` field set in the CPU ctor
- [x] Inheritance tests — `cpu is CpuBase`, `Bus` matches ctor arg, `CpuRegisters` is concrete `RiscVRegisters`, reflection discovers every `[Register]` property, register groups ordered, Option E plug-in fields (`Translator`, `PhysicalBus`) exist on `State`
- [x] 1 M-instruction perf test — `PerfHarness.RunAndRecord`, hard floor `> 1 M instr/sec` (achieved 30 M), `perf-history.jsonl` committed
- [x] README + CHANGELOG — list ISA scope (RV32I + Zicsr + Zifencei + M-mode), perf baseline, Option E status ("Translator plug-in surface present, no built-in MMU")
- [x] Single focused commit — entire CPU port lands together

## Honest unknowns resolved

- `PerfHarness.RunAndRecord` signature verified — takes `Action executeOne` (no parameters).
- Immediate-decode helpers verified against spec §2.4 and tested with concrete encodings (per-format tests in `CpuRiscVInstructionTests.*`).
- ECALL behaviour: caller PC subtracts 4 before raising trap so `mepc` holds the ECALL itself (matches spec §3.3.1).
- WFI implemented as NOP (spec §3.2.3 permits).
- FENCE / FENCE.I implemented as NOPs (single-hart in-order — no concurrent accesses, no I-cache).
- ExecuteOne returns immediately after interrupt service so a redirected PC doesn't execute the next instruction in the same call.
- `Chips.RiscV` package not yet present on master — out of scope for v1; v2 will scaffold it together with the Sv32 MMU plug-in.

## v2 progress

- [x] **RV32M** (mul/div) — landed via shared decoder + dispatch gating on
  `IsaExtensions.M`. 24 unit tests; misa CSR reflects M bit on `RV32IM`.
- [x] **One decode table** (2026-10-26) — `[Opcode(Mask, Match, …)]` on every
  handler, `RiscVInstructionset` builds the table; execute, disassembler and
  debugger share it. A new instruction is one attribute plus one method.
- [x] **C** (2026-10-28) — 16-bit expansion table built from `[Compressed]`
  expanders; rv32uc/rv64uc pass, and ui/um/mi pass on IMC as well as IM.
- [x] **Zba, Zbb, Zbs** (2026-10-28) — `Instructions/Bitmanip.cs`; all uzba/uzbb/uzbs
  riscv-tests pass.
- [x] **A** (2026-10-28) — `Instructions/Atomic.cs`; all ua riscv-tests pass.
- [x] **S-mode and the Sv32/Sv39 MMU** (2026-10-28) — `TrapHandling.cs`,
  `PageTranslation.cs`; all si and "v" riscv-tests pass. The MMU lives inside the CPU,
  not behind `State.Translator`: that interface carries 32-bit addresses only, and
  Sv39 virtual addresses are 39 bits.

## Deferred to follow-up agents

- F and D (FP). A new file of `[Opcode]` handlers under `src/Instructions/` with
  its `Ext` flag; the table builder needs no change. Order and detail: the RISC-V
  plan (`src/docs/architecture/riscv-cpu-and-machines-plan.md`).
- No SBI shim: the machines run the real OpenSBI firmware (plan decision).


## CallStackTracker wiring (deferred)

The CPU does not yet call `_cpu.CallStack?.OnCall(...)` / `OnReturn(...)` in its CALL/RET-equivalent handlers. The interface and tracker are live in `RetroCore.Debugger.Symbols.CallStackTracker` — see how Intel8080 / Z80 / MOS6502 / MC6809 are wired for the pattern. Without this hook DAP stack-trace + step-out are empty for CPU.RiscV.
