# MMU / Register Cross-Check: ND-5000 Microcode Emulator vs nd500x

Cross-check of this package's register file and memory-management model against the
C-language ND-500 emulator at `\\wsl$\...\home\ronny\repos\nd500x` (surveyed
2026-07-20; that emulator is a high-level ND-500 model, ported from the RetroCore
C# CpuND500). Evidence grades: [V] verified, [D] derived, [OPEN] unknown.

## 1. Register cross-check

nd500x architectural register set (its `struct Nd500Cpu`, cpu_protos.h:43-99) vs
this package's `Registers.cs`:

| nd500x register | Context-block number | This emulator | Status |
|---|---|---|---|
| PC (P) | 1 | `Regs.P` | present |
| L (link) | 2 | `Regs.L` | present |
| B (base) | 3 | `Regs.B` | present |
| R (record) | 4 | `Regs.R` | present |
| I1-I4 (integer) | 5-8 | `Wrf[0..3]` (X1-X4) | present |
| A1-A4 (float acc) | 9-12 | `Wrf[4..7]` (A1-A4) | present |
| E1-E4 (float ext) | 13-16 | `Wrf[12..15]` (E1-E4) | present |
| ST1/ST2 (status 64-bit) | 17-18 | main flags (Zro/Sgn/Cry/Ovfl/K) + `AluSts`/`IduSts`/`MicSts` split | partial - the packed 64-bit ST view is assembled by microcode, not a single register [D] |
| PS (process segment) | 19 | `Dmm[5]`/`Imm[5]` (`MM,PS` latch) | latched only |
| TOS | 20 | `Regs.Sp` | present [D naming] |
| LL / HL (stack limits) | 21-22 | `Regs.IduLl` / `Regs.IduHl` | present - the IDU limit registers |
| THA (trap handler addr) | 23 | in-memory context block (microcode reads it during TRAP_FIND) | by-design: microcode state, not a CPU register |
| CED / CAD (domains) | 24-25 | `MM,DOM` / `MM,ADOM` latches | latched only |
| mic1-mic4 (microcode scratch) | 26-29 | `Wrf[8..11]` (SC1-SC4) + SC5-SC14 | **present here, absent in nd500x** - the C emulator explicitly skips 26-29; the microcode-level model has the full SC bank natively |
| OTE/CTE/MTE/TEMM (trap enables) | 30-37 | `AluTe`/`MicTe`/`IduTe` + context block | partial split [D] |
| PSTP | - | `MM,PSTP` latch (boot writes 2) | latched only |
| DITBASE | - | not surfaced (microcode walks via SRF pointers) | [OPEN] |

Takeaways:
- Nothing in the nd500x architectural set is *missing* here; the differences are
  representational (microcode-level splits vs the high-level packed registers).
- The microcode-level model is a superset: SC1-SC14, Q, LC, IXC, RFA1/2, the SRF,
  and the MIC/IDU/DAC internals have no nd500x counterpart at all.
- nd500x's condition codes live in ST1 (Z bit5, C bit6, S bit7, K bit8, O bit9);
  our main flags map onto those when the microcode composes ST for SCNTXT [D -
  validate when CALL/context instructions are tested].

## 2. MMS latch banks vs the nd500x MMU

Our decode already names every MMS latch (generated from microcode-5000-def.json),
and they correspond 1:1 to the nd500x translation model:

| MMS latch (this emulator) | nd500x concept |
|---|---|
| `MM,PSTP` (DMM 80 / IMM 96 / both 112) | PSTP - physical segment table pointer |
| `MM,PUWP` | page-unit working pointer (WIP/PGU family) [D] |
| `MM,LA` | the logical address being translated |
| `MM,WR` | write-access flag for the protection check |
| `MM,CAP` | the 16-bit capability word (PC_*/DC_* bits) |
| `MM,PS` | process segment |
| `MM,PHS` | physical segment [D] |
| `MM,DOM` / `MM,ADOM` | CED / CAD - executing and alternative domain |
| `MM,MEM` | memory-side data latch [D] |
| `A,DMM,PHYS` / `A,IMM,PHYS` | the translated physical address result |
| `A,DMM,STS` / `A,IMM,STS` | MMS status (fault reason) |
| `D,DMM,WTSB` / `CTSB` | write / clear TSB entry - the TLB shadow bank |
| `D,IMM,CTRP` / `D,DMM,CTRPOCK` | translation-trap control |
| `D,DMM,DIRTY` | page dirty-bit maintenance |

The dual DMM/IMM banks are exactly nd500x's separate data/program MMUs
(DMON/DMOF vs PMON/PMOF), and the boot sequence's CLR_DTSB/CLR_ITSB are its
DCTSB/PCTSB operations (no-ops there, real TSB clears here once modeled).

## 3. The translation model to build (from the nd500x walker)

nd500x's walk (nd500_mmu.c:165-381), which the MMS hardware performs and the
microcode only *assists* on faults:

1. VA = [Segment(5) | L1(7) | L2(9) | Offset(11)] - 2 KB pages, 128 MB segments.
2. Capability = PCB.program_caps[seg] (fetch) or PCB.data_caps[seg] (data);
   0 =&gt; protect violation. Data writes need DC_WRP (0x8000).
3. PSN = cap &amp; 0x1FFF indexes the PST; entry = {index_mode, pfn}.
4. index_mode: AZI (direct, single page), ASI (one PTE level), ADI (two levels).
   PTE = 4 bytes BE: PFN[31:2], protection bit0 (1 = read-only); a PTE with
   PFN == 0 is not-present (nd500x divergence: no separate valid bit).
5. Physical = (pfn &lt;&lt; 11) | offset. Faults: page-not-present =&gt; PGF,
   protection =&gt; PV.
6. Trap numbers line up with what our trap tests already proved on the real
   microcode: PGF = octal 46 (0x26) is one of the three enable-bypassing traps
   (44/46/51 octal) - nd500x has TRAP_PGF in its non-ignorable mask, same
   semantics from the other side.

**Design decision for this package** [D]: unlike nd500x (which keeps PST/PCB in
host-side global arrays and ignores its own PSTP register - a documented
divergence), the MMS here must walk *guest physical memory* from the `MM,PSTP`
latch, because the real SINTRAN builds those tables in RAM and the microcode
reads them back (LOOK_SRF / WIP paths).

## 4. Gap list (the MMS milestone)

> **STATUS 2026-08-17: the `MmsUnit` EXISTS and the INSTRUCTION-FETCH path is WIRED + LIVE-VALIDATED.**
> `MmsUnit.cs` performs the capability -> PST -> PTE walk (PSTE decode = index-mode bits 31-30, PFN bits
> 29-0; leaf PTE write-protect = bit 31, "not present" = PFN 0 - CONFIRMED vs the real B30 PST, was
> previously inverted). `CpuND5000UC.ReadProgram` routes every P-relative fetch through it, gated on a
> program-MMS-enable flag that AUTO-ENABLES on the first virtual (segment != 0) fetch once the PST root is
> latched (Imm[0] != 0). Bases are snapshotted from the latches (PstBase = Imm[0]<<11, PcbBase from the
> CED_TO_DIT DPA, domain = Imm[7]). On a full live SINTRAN boot the swapper fetch at P=0x08000004 now
> TRANSLATES instead of throwing IndexOutOfRange (probe Drive_Nd500_RunThread_Capture). Tests:
> MmsFetchTranslationTests (3) + MmsUnitTests (12); full CPU suite green, 0 unexpected regressions.
> STILL OPEN below: DATA-path translation. The "opcode 0" stall is NOT a demand-paging boundary - see
> the ROOT-CAUSE box directly below.
>
> **ROOT CAUSE of the swapper "opcode 0" stall (2026-08-18, live SINTRAN boot + ND-05.020.01 ch.6
> Figure 31): the capability tables are addressed THROUGH the PROCESS SEGMENT register (PS), not a flat
> base.** The authoritative address (manual lines 5432-5472) is:
> `capBase = resolve(PS) -> process-segment physical base ; cap = capBase + CED*256 + (isInstr?0:64) + seg*2`.
> The 256-byte Domain Information Table (32 program caps THEN 32 data caps, 2 bytes each) lives ON the
> process segment named by PS; PS is itself a physical segment resolved via the PST. Live: PS=3, CED=0,
> PST[3]=0x000000E8 -> process seg 3 at phys page 0x2 (ram 0x421000, holds the real DIT). There
> program_cap[seg1] = 2 -> PST[2] -> the code (phys pages 0xE9..0xFB). BUT `MmsUnit` uses a FLAT
> `pcb_base = Dpa - DOM*256 - 0x80 = 0` (inherited from the nd500x/NDIX port, which hardcodes DITBASE and
> never resolves PS). Reading caps at physical page 0 yields the sparse `program_cap[seg1]=1 -> PST[1] ->
> the DATA/system-table region (phys 0x53, empty of code) -> "opcode 0"`. **FIX: resolve PS through the
> PST to get the process-segment base, then read the capability at `procSegBase + CED*256 + (isInstr?0:64)
> + seg*2`.** Validate by re-running Drive_Nd500_RunThread_Capture: the fetch at P=0x08000004 should read
> real code and the swapper advance. This is also why ADRZERO/relocation/segment/offset-swap theories were
> all refuted - the tables were correct all along; only the capability BASE was wrong.
>
> **✅ FIX LANDED + LIVE-VALIDATED 2026-08-18.** `MmsUnit.ResolvePhysicalSegmentBase` + `CpuND5000UC
> .EnableProgramMmsFromLatches` (resolves MM,PS through the PST) implemented; MMS tests 17/17, full suite
> 688 pass / 2 known-red / 0 unexpected regressions. Live boot (btrfiab1o): the swapper advanced from the
> old P=0x08000004 "opcode 0" stall to **P=0x08000011** - it now FETCHES + EXECUTES real code. **The NEXT
> boundary is the DATA-side MMS translation** (this section's still-open item): the swapper computed a
> virtual segment-1 data address (Dpa=0x08024254) and a physical read OOB'd. Data-side must route
> DOM-mapped RD/WR through `MmsUnit.Translate` (isInstruction=false -> the DATA capability) while keeping
> RD,POF/WR,POF/RD,PHYS/WR,PHYS physical (mailbox/RIOM/5MPM seam). Do it against the synthetic-domain test
> (plan Phase 6), not the 47-min boot.

- [~] Replace the identity Dmm/Imm latches with an `MmsUnit` that performs the
      capability -&gt; PST -&gt; PTE walk on `RD`/`WR` (DOM-mapped) accesses.
      **FETCH path DONE (see status banner above); DATA `RD`/`WR` still physical** - deliberately, because
      POF is also the mailbox->5MPM and RIOM->ND-100 path (see below), so data-side is its own careful step.
      **`RD,POF`/`WR,POF` are NOT untranslated** [V, corrected 2026-07-20]: the
      ND-5000 Microprogram Guide defines them as "PERFORM A PHYSICAL READ/WRITE
      **WITH MMS**" (`ND-05.022.1:2460,2467`), and the Hardware Description names
      the bus request `RPOFF`/`WPOFF` = "paging off read/write memory - physical
      address translation" (`ND-05.020.01:5777-5778`). So paging is off but the
      MMS stays in the path performing a physical translation - the `MmsUnit`
      must model that mode, not bypass it. `RD,PHYS`/`WR,PHYS` ("WRITE PHYSICAL
      SEGMENT") are the genuinely raw pair [D].
      This matters beyond the MMU: `RD,POF` is the mode the **RIOM** macro
      instruction uses to reach ND-100 memory (RIOM_3 @ CS 012270) and the mode
      the mailbox path uses for 5MPM message access, so getting POF wrong breaks
      the whole ND-100 seam, not just address translation.
- [ ] Fault path: MMS miss latches the fault reason in `MM,STS`, raises the
      micro trap (PGF 0o46 / PV 0o44 family) so the real TRAP_SAM microcode
      handles it - the trap plumbing is already proven by TrapTests.
- [ ] TSB shadow bank behind `WTSB`/`CTSB` (start with a no-cache model that
      walks every access; add the TSB when SINTRAN's clears matter).
- [ ] Wire `MM,DOM`/`MM,ADOM` selection (ALT-prefix data access uses ADOM).
- [ ] Cross-validate with nd500x's docs: `docs/AI_Generated/ND500_REGISTER_REFERENCE.md`,
      `nd500_mmu.h` (authoritative structs), `docs/ND-500-TRAPS.md`.

## 5. What is already right

- Register model: complete superset of the architectural set (section 1).
- Boot programs `MM,PUWP`/`MM,PSTP` through the real microcode [V].
- NEWCNTXT loads PS/DOM through the MM destination latches [V, engine no-op
  semantics pending the MmsUnit].
- Trap numbering and the bypass trio match the nd500x trap model [V].
