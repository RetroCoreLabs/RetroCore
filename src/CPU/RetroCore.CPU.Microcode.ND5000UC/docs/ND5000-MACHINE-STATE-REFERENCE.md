# ND-5000 Machine-State & Memory Model — emulator reference

**Scope:** the ND-500/5000 macro-visible state and memory-protection model as the RetroCore
`CpuND5000UC` (microword) emulator sees it — registers, ST1/ST2 status & trap bits, the Domain
Information Table (DIT == PCB), the Context Block (CXB), context load, the PIA privileged-instruction
gate, and the MMS. Per-instruction/opcode docs live elsewhere (`ORACLE-VALIDATION-PLAN-2026-07-21.md`,
`ORACLE-CORPUS-FINDINGS-2026-07-21.md`, nd500x `docs/instruction-reference/`).

**Grading:** [MANUAL] ND-500 Ref Manual ND-05.009.4 / ND-5000 HW Desc ND-05.020.01 · [NDIX] real
ND-500 Unix source (`E:\Dev\Ronny\NDIX-C\`, `verified-docs\*`) · [MICRO] B30 microcode decode ·
[EMU] our code/tests. Facts below are agreed by ≥2 of these unless marked ⚠️.

---

## 1. Register model

ND-500 register file, and where each lives in `Registers.cs`. (ND-500 names the index registers
"I1-I4"; the microword engine calls the same registers X1-X4. A = FP mantissa, E = FP exponent.)

| ND-500 | idx (reg.h) | C# location | notes |
|--------|-----------|-------------|-------|
| P | 0 | `Regs.P` | program counter. `Regs.Npc` = fetch/prefetch PC (one instr ahead at the macro boundary) |
| L | 1 | `Regs.L` | link/addressing |
| B | 2 | `Regs.B` | stack base. ⚠️ not written by INIT/ENT in our model — DAC B-update is unmodelled (§7) |
| R | 3 | `Regs.R` | record/work |
| I1-I4 (X1-X4) | 4-7 | `Regs.Wrf[0..3]` | index registers |
| A1-A4 | 8-11 | `Regs.Wrf[4..7]` | FP mantissa / double low half |
| E1-E4 | 12-15 | `Regs.Wrf[12..15]` | FP exponent / double HIGH half. Double reg = `(E<<32)|A` |
| ST1 | 16 | `Regs.MicSts` (bits 0-31, incl PIA) | see §2 |
| ST2 | 17 | (bits 32-63) | see §2 |
| PS | 18 | — | process-segment pointer (→ PST → process segment / DITs). MMS not wired (§6) |
| TOS/LL/HL | 19-21 | — | stack bounds; DIT-sourced, not ctx-loaded (§4/§5) |
| THA | 22 | — | trap handler address; DIT-sourced |
| CED / CAD | 23 / 24 | (SRF14 / SRF15) | current / alternative executing domain (8-bit) |
| OTE1/2 CTE1/2 MTE1/2 TEMM1/2 | 29-36 | — | trap enables; DIT-sourced, NOT context-switched |

Microword-only latches used in bring-up: `Regs.Dpa` (data-part / block pointer — also the DIT base
after CED_TO_DIT, §5), `Regs.La` (LA-latch), `Regs.Lc` (loop counter), `Regs.InstrDt` (current macro
datatype), `Regs.GoopsFlag` (macro-instruction boundary). SRF cells `Regs.Srf[4096]`; WRF `Wrf[24]`.

## 2. Status registers ST1 / ST2 — bits [MANUAL + NDIX trap.h + EMU, triple-confirmed]

**ST1 (bits 0-31), in `Regs.MicSts`:**

| bit | name | meaning |
|-----|------|---------|
| 1 | **PIA** | Privileged Instructions Allowed — the gate in §3 |
| 2 | PD | part done |
| 3 | IR (our "M") | instruction reference |
| 4 | PSD (our "T") | process switch disable |
| **5** | **Z** | zero flag |
| **6** | **C** | carry flag |
| **7** | **S** | sign flag |
| 8 | K | flag bit |
| **9** | **O** | overflow (trap bit T_O) |
| 11-29 | IVO/DZ/FU/FO/BO/IOV/SIT/BT/CT/BPT/ATF/ATR/ATW/AZ/DR/IX/STO/STU/PRT | ignorable-trap bits |
| 30-31 | DT / DE | non-ignorable trap bits |

**ST2 (bits 32-63):** XSE=32, **IIC=33** (Illegal Instruction Code — raised by `dctsb` on PIA-clear),
IOS=34, ISE=35, PV=36; fatal THM=37, PGF=38, PWF=39, PRF=40, HWF=41.

Oracle flag parity uses **Z=5, C=6, S=7, O=9** — identical on the microword engine and functional
`CpuND500` (`ReadBits/WriteBits`, Ref Manual 6.5.1 Table 7), and now confirmed a third time by NDIX
`trap.h` (`S_Z=5 S_C=6 S_S=7 O=9`). This was the oracle's historical top blocker; it is settled.

## 3. The PIA privileged-instruction gate [MICRO + NDIX]

Privileged instructions (e.g. `dctsb` 0xFF1D) check **ST1 bit 1 = PIA**; if clear the microcode traps
to ILLEG → DUMMY (a self-loop hang) and raises IIC. PIA is **NOT** taken from the loaded ST1 word:
CNTXTLOAD loads the full macrostatus into MIC,STS at WRITEST1 (0o15033), but the TRAPSET3 block
(0o15074-0o15102) **re-derives** PIA from the DIT and overwrites bit 1. So a privileged process must
have **`pcb_pia` set in its DIT** — the OS does this (NDIX `kpcbinit`: `pcb_pia=1` then `dctsb`).
Emulator: `MmsUnit.SetDomainPia(mem, pcbBase, domain)`; harness uses it in `SeedDomainInfoTablePia`.

## 4. Domain Information Table (DIT == Process Control Block)

256 bytes/domain, up to 256/process (the process segment), indexed by CED. Byte layout verified three
ways that agree — [MANUAL] Table 6, [NDIX] `struct pcb` (pcb.h, byte-packed), [MICRO] the reads.
Constants live in `MmsUnit.cs` (`Pcb*Offset`, `PcbStride`, `PcbPiaBit`).

| offset | field | offset | field |
|--------|-------|--------|-------|
| 0x00 | pcb_pc[32] program caps (2 B each) | 0xB6 | pcb_tha (trap handler addr) |
| 0x40 | pcb_dc[32] data caps | 0xBA/0xBB | pcb_md / **pcb_ith** (inside trap handler) |
| 0x80 | pcb_call (call_ce/ca/x, call_p@0x83, call_b@0x87) | 0xBC | pcb_tos |
| 0x8B | pcb_trap (trap_ce/ca/x, trap_st1@0x8E, trap_st2) | 0xC0/0xC4 | pcb_ll / pcb_hl |
| 0x96 | pcb_ote1/2 (own trap enable) | **0xC8** | **pcb_pia (PIA = bit 0)** |
| 0xA6 | pcb_cte1/2 (child trap enable) | 0xCC/0xCD | pcb_cad / pcb_ced |
| 0xAE/0xB6 | pcb_mte, pcb_temm | 0xCE.. | pad to 256 |

Capability bits [NDIX pcb.h]: program `PC_TYP=0x8000` (dir/ind), `PC_PSN=0x1FFF` (phys-seg no),
`PC_OMC=0x4000` (other machine), `PC_DOM=0x1FE0`, `PC_SEG=0x1F`; data `DC_WRP=0x8000` (write-permit),
`DC_PAC=0x4000` (parameter access), `DC_SHS=0x2000` (shared/no-cache). MAXSEG=32, KDOM=0.

## 5. Context load — CNTXTLOAD / CED_TO_DIT / TRAPSET [MICRO + carve]

On activation the microcode loads the process context, then reloads the domain state from the DIT:
1. **CNTXTLOAD** (0o14742+) sets `Regs.Dpa` = PCB/context-block base and loads P/L/B/R and the low
   registers from the **Context Block** (CXB, §4b), including the full ST1 word at WRITEST1 (0o15033).
2. **CED_TO_DIT** (0o12035-0o12043): `Dpa = pcb_base + CED*256 + 0x80` — re-points DPA at the current
   domain's DIT (at the pcb_call area). Stride **256** verified (`Probe_DitStride_PerDomain`). Base
   0x80 = BM07.
3. **TRAPSET3** (0o15072-0o15102): reads DIT bytes at DPA+offset and loads the domain regs / re-derives
   PIA. Each read maps to a real field: DPA+0x16 pcb_ote, +0x26 pcb_cte, +0x3B pcb_ith, +0x3C pcb_tos,
   +0x40/+0x44 pcb_ll/hl, **+0x48 = pcb_pia** (→ ST1 bit 1).

**CNTXMASK = 0x1c3ffff** [NDIX locore.h] — the context save/load mask: P..E4 + ST1/ST2 are
context-switched; **trap-enables OTE/CTE/MTE/TEMM are NOT** (they are DIT-sourced). Matches the carve.

### 4b. Context Block (CXB) — `struct cxb`, 256 bytes [NDIX cxb.h + carve]

The per-process register save block CNTXTLOAD reads (base 0o4000 in the harness). Byte-packed `long`
(offsets ×4), byte-confirmed against our carve:

| off | field | off | field | off | field |
|-----|-------|-----|-------|-----|-------|
| 0x00 | cx_p (P) | 0x30-0x3C | cx_e1-4 (E) | 0x5C/0x60 | cx_ced / cx_cad |
| 0x04/0x08/0x0C | cx_l/b/r | 0x40 | cx_st1 (ST1) | 0x74.. | ote/cte/mte/temm |
| 0x10-0x1C | cx_i1-4 (X) | 0x44 | cx_st2 (ST2) | 0x94/0x98 | cx_mic1/2 |
| 0x20-0x2C | cx_a1-4 (A) | 0x48 | cx_ps (PS) | 0x9C.. | cx_pmem[10] |
| | | 0x4C/0x50/0x54 | cx_tos/ll/hl | 0xC4.. | trapnum/bsp/trap_p/info/vaddr |
| | | 0x58 | cx_tha | 0xD8.. | cx_sftwbuffer[10] |

NB the CXB HAS tos/ll/hl/tha/trap-enable slots (0x4C-0x90), but CNTXTLOAD sources those from the DIT,
not here (they are the trap-save copies).

## 6. Memory Management System (MMS) — current state [EMU]

**Not yet wired.** `CpuND5000UC` uses identity/flat physical addressing; `MmsUnit.Enabled=false`.
`MmsUnit` models the PST/PCB walk (VA → capability → physical seg → PTE) and holds the PCB/DIT layout,
but is not on the fetch/data path. I-space and D-space alias in the single flat memory. Real VA→PA
(PST walk + capability checks) is unvalidated against hardware.

## 7. ⚠️ Still unverified / assumptions (do not treat as fact)

1. **~~SINTRAN sets PIA like NDIX~~ — RESOLVED (2026-07-23), no longer a silent risk.** PIA is set by
   the **ND-500-side domain-placement code**, NOT the ND-100 SINTRAN monitor and NOT the swapper:
   - ND-100 SINTRAN carve has NO DIT-builder / PIA write (only a per-process DIT *number*, default 0,
     and a commented-out `SETDIT`).
   - The swapper runs `dctsb` (privileged) but never writes domain-status/PIA; `STI:=` *cannot* change
     PIA (manual: "defined in the domain information table"). So the swapper assumes it is already
     privileged.
   - PIA can therefore only be written into the DIT in ND-500 memory by ND-500-side privileged code
     when the domain is placed/established — the `WRITE-DOMAIN-STATUS` path (ND-500-MON §6.1.6, NDIX
     `kpcbinit` equivalent), and at cold start the ACCP/microcode seed of the initial privileged domain.
   - **Our `SetDomainPia` seed is a faithful stand-in** for that ND-500-side setup (the harness skips
     domain placement and activates the swapper directly). Remaining precision: confirm the exact
     routine + timing on a real octobus boot (the real-boot observation task).
2. **PCB-table base.** Harness uses physical 0 (measured). The real base comes from PSTP→PS→CED /
   `MM,PUWP`; `MmsUnit.PcbBase` is `[OPEN]`.
3. **Full MMU/MMS** (§6) unvalidated; PST/PCB/PTE walk untested against hardware.
4. **`Regs.B` update** by INIT/ENT — DAC B-update microarchitecture unknown; deliberately NOT
   guess-implemented.
5. **Double AAP per-word ALTEN feed** — net 64-bit result oracle-validated; the per-word `ORA,ALTEN`
   (ORCON.A=3) bus routing is modelled as a black box.
6. **CPUPAR / model constants** default 0 / not yet model-driven from the loaded CS.

## Sources
- Code: `src/Registers.cs`, `src/MmsUnit.cs`, `src/OperandRouter.cs`; tests `MicrowordDecodeTests`
  (raw decode + DIT addressing), `SwapperStartDiagnosticTests` (DIT seed, stride probe).
- NDIX: `E:\Dev\Ronny\NDIX-C\verified-docs\{VERIFIED_SOURCE_CODE_REFERENCE, CPU_REGISTERS_MMS_COMPLETE_REFERENCE, DIT_DETAILED_STRUCTURES_AND_USAGE, ND500_PCB_MMU_VERIFIED}.md`.
- Synthesis: `NDInsight\SINTRAN\ND500\DOMAIN-INFORMATION-TABLE-SYNTHESIS-2026-07-23.md`,
  `CNTXT-BLOCK-DECODE-2026-07-17.md`.
- Microcode: `E:\Dev\Ronny\ND5000UC\microcode\MICRO-5800-B30.md` (⚠️ ORCON/MARG render bug — trust raw
  `new Microword(cs.Hi[a],cs.Lo[a])`).
- Manuals: ND-05.009.4 (Ref Table 6/7), ND-05.020.01 (HW Desc §4.3 Table 30).
