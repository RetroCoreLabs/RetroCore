# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/).

## [0.1.0] - Unreleased

### Added

- `AttachBusClock(IZ80BusClock)`: a machine whose hardware holds the Z80 back is told of every bus cycle before it begins
  (`Z80BusCycle`: opcode fetch, refresh, memory read and write, the four T-states of a port cycle, interrupt acknowledge, T-states
  without data) and answers with T-states to wait. The CPU says `Accurate` timing is available. Without a clock nothing changes.

### Fixed

- A DD or FD prefix in front of a taken JR, DJNZ, CALL cc or RET cc lost its 4 T-states.
- EX (SP),HL and EX (SP),IX write the high byte first, as the Z80 does.
- An interrupt in mode 2 saves the program counter before it reads the address of the routine, as the Z80 does.

- The constructor takes `CpuOptions` as its last parameter, as every CPU does. The CPU counts its clocks from a table (`Normal`) and
  has no JIT.
- The debugger steps over CALL and RST: the subroutine runs to its end.

### Stage 1 — scaffolding

- Package scaffolded from `src\eng\_template`.
- `Z80Flags` enum — Z80 F-register bit layout (C, N, P, X, H, U, Z, S). X / U are the undocumented bits 3 and 5 that zexall validates.
- `InterruptMode` enum — Mode0 / Mode1 / Mode2 selected by the `IM n` instruction.
- `CpuStateZ80` mutable struct — hot-path state in one cache-line-friendly layout: main regs A/F/B/C/D/E/H/L, shadow bank A1/F1/B1/C1/D1/E1/H1/L1, index IX/IY, SP/PC, special I/R/MEMPTR/Q, interrupt state IFF1/IFF2/IsHalted/InterruptMode, cycle counters + stopMode.
- `Z80Registers : RegistersBase` — dual-surface wrapper with `[Register]` attributes on all six groups (Core / Main / Shadow / Special / Index / Control). Every property forwards to `State.X`. Composite 16-bit registers (AF, BC, DE, HL, AF', BC', DE', HL') read/write as word views.
- `Z80Instruction : InstructionBase` — prefix family, operand kind, undocumented flag.
- `Z80FetchedInstruction : FetchedInstructionBase` — OperandData, DisplacementOperand, HasPrefix, IsPrefixFallback.
- `CpuZ80 : CpuBase` shell — strongly-typed fields, no `CpuContext`, no generics per §6.12.
- 12 inheritance smoke tests + 12 fetch-pipeline tests.

### Stage 2 — fetch / decode pipeline

- Zero-allocation pooled `Z80FetchedInstruction` shared across every fetch.
- Every prefix path handled: main / CB / DD / ED / FD / DDCB / FDCB, plus DD/FD→DD/FD prefix chains and DD/FD fallback to root when the indexed opcode is unregistered.
- Operand pre-fetch driven by `Z80Instruction.OperandKind` — Immediate8, Immediate16, Relative8 (pre-computed branch target), Displacement8 (IX+d / IY+d), Address16.
- ExecuteOne — non-virtual per PACKAGE-STANDARD.md §6.9, AggressiveInlining, tracer fast-gate pattern, IsPrefixFallback cycle accounting.

### Stage 3a — load / exchange / stack / unconditional control

- NOP / HALT / DI / EI.
- EX AF,AF' / EXX / EX DE,HL / EX (SP),HL.
- LD rp,nn / LD (BC),A / LD (DE),A / LD A,(BC) / LD A,(DE) / LD (nn),A / LD A,(nn) / LD (nn),HL / LD HL,(nn) / LD SP,HL.
- LD r,n for all eight register slots (including (HL)).
- LD r,r' — all 49 combinations.
- PUSH / POP for BC / DE / HL / AF.
- JP nn / JR e / JP (HL).

### Stage 3b — arithmetic / logic / rotate

- ADD / ADC / SUB / SBC / AND / XOR / OR / CP — register (0x80-0xBF, 64 handlers) + immediate (0xC6, 0xCE, 0xD6, 0xDE, 0xE6, 0xEE, 0xF6, 0xFE).
- INC / DEC on every register + (HL).
- INC / DEC rp (16-bit, no flag touch).
- ADD HL,rp — all four rp.
- RLCA / RRCA / RL A / RR A / DAA / CPL / SCF / CCF.
- Flag semantics: S / Z / H / P-V / N / C / X / U (undocumented bits 3 and 5) computed per Zilog manual.

### Stage 3c — conditional control flow

- JP cc,nn × 8 conditions (NZ / Z / NC / C / PO / PE / P / M).
- JR cc,e × 4 (NZ / Z / NC / C) with 12/7 T-state branch-taken accounting.
- DJNZ e — 13/8 T-state accounting, B wraps from 0 → 0xFF.
- CALL nn / CALL cc,nn — 17/10 T-state conditional accounting.
- RET / RET cc × 8.
- RST n × 8 (0x00 / 0x08 / 0x10 / 0x18 / 0x20 / 0x28 / 0x30 / 0x38).

### Stage 3d — main-table port I/O

- IN A,(n) / OUT (n),A — 16-bit port address formed as `(A << 8) | n` per silicon behaviour.

### Stage 4 — CB prefix

- All 256 CB slots populated.
- RLC / RRC / RL / RR / SLA / SRA / SLL (undocumented) / SRL × 8 operands.
- BIT b,r × 8 bits × 8 operands.
- RES b,r / SET b,r × 8 bits × 8 operands.
- (HL) variants cost 12 T-states for BIT, 15 for rotate/shift/RES/SET.

### Stage 5 — DD / FD prefix

- ADD IX,rp / ADD IY,rp for all four rp.
- LD IX,nn / LD IY,nn / LD (nn),IX / LD IX,(nn) / LD (nn),IY / LD IY,(nn).
- INC / DEC IX / IY.
- PUSH / POP IX / IY.
- EX (SP),IX / EX (SP),IY.
- JP (IX) / JP (IY) / LD SP,IX / LD SP,IY.
- LD r,(IX+d) / LD (IX+d),r / LD (IX+d),n + IY equivalents.
- ADD / ADC / SUB / SBC / AND / XOR / OR / CP A,(IX+d) and IY equivalents.
- INC / DEC (IX+d) / (IY+d) with full flag set.
- Prefix fallback — DD/FD with unknown opcode pays 4 T-states then falls through to the root table (matches silicon behaviour).

### Stage 6 — ED prefix

- 16-bit LD (nn),rp / LD rp,(nn) for BC / DE / SP (HL uses the unprefixed 0x22 / 0x2A).
- SBC HL,rp / ADC HL,rp — the only 16-bit arithmetic with full flag set.
- NEG (all 8 slot aliases).
- LD I,A / LD R,A / LD A,I / LD A,R — with P/V from IFF2 on the reads.
- RRD / RLD — BCD rotate through A and (HL).
- IM 0 / IM 1 / IM 2 — with undocumented slot aliases.
- RETN / RETI.
- IN r,(C) / OUT (C),r — 8 of each, including undocumented 0x70 (IN flag-only) and 0x71 (OUT 0).
- Block transfer: LDI / LDD / LDIR / LDDR.
- Block compare: CPI / CPD / CPIR / CPDR.
- Block I/O: INI / IND / INIR / INDR / OUTI / OUTD / OTIR / OTDR.
- Unknown ED slots treated as 2-byte 8-cycle NOPs per Zilog spec.

### Stage 7 — DDCB / FDCB prefix

- All rotate / shift / bit-manipulation variants on (IX+d) / (IY+d).
- Undocumented register-copy variants (e.g., `RES 0,(IX+d),B` also writes result to B) supported.
- 23 T-states for rotate/shift/RES/SET; 20 for BIT.

### Stage 8 — interrupt-service pipeline

- NMI (always serviced) — copies IFF1→IFF2, clears IFF1, pushes PC, jumps to 0x0066. 11 T-states.
- INT (serviced only when IFF1 set) in three modes:
  - IM 0: Executes opcode the controller put on the data bus. 13 T-states + instruction cycles.
  - IM 1: Vectored RST 38H. 13 T-states.
  - IM 2: Vectored call through table at `(I << 8) | (dataBus & 0xFE)`. 19 T-states.
- HALT wake on either NMI or INT — PC advanced past HALT, IsHalted cleared.
- RETN restores IFF1 from IFF2 (for nested NMI handling).

### Stage 9 — disassembler

- `CpuZ80Disassembler : DisassemblerBase` using the CPU's own fetch pipeline as source of truth.
- Placeholder substitution per `Z80OperandKind` — `n` → `$XX`, `nn` → `$XXXX`, `e` → absolute branch target, `d` → `+n` / `-n` for indexed displacement.
- Unknown opcodes render as `DB $XX`.

### Stage 10 — performance

- 1M-NOP and 1M-mixed perf gates in CpuZ80PerfTests (>1M instr/sec floor; measured >30M on dev hardware in Release).

### Not yet in this release

- zexdoc / zexall validation via `Machines.CPMZ80` — depends on the CPM-Z80 machine port landing first.
- Machines.CPMZ80 migration (porting the existing `GenericZ80Machine` onto ISystemBus).
