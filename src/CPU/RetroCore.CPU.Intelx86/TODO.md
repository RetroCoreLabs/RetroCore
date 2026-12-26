# TODO — RetroCore.CPU.Intelx86

> **Phase 8 (2026-05-18):** package renamed from
> `RetroCore.CPU.Intel8086` to
> `RetroCore.CPU.Intelx86` to reflect the family scope
> now supported (8086 / 8088 / 80186 / 80286 / 80386 / 80486 selected
> via the `CpuLevel` ctor parameter). Silicon-specific TYPE names
> (`Cpu8086`, `Intel8086Registers`, `Intel8086Disassembler`,
> `Cpu8086Decoder`, `Mnemonic8086`, etc.) are deliberately kept — the
> PACKAGE renames to reflect family scope; TYPES stay specific to
> their silicon, mirroring `Chips.MC68K` (`CpuMc68000` / `CpuMc68020`
> / `Mc68030Pmmu` in one package).

```status
package: RetroCore.CPU.Intelx86
phase: Phase C (protected mode) v2 COMPLETE 2026-05-19 — C-16 LANDED: hardware task switching for 32-bit TSS (type 0x9/0xB). Triggers wired into far CALL (0x9A + Group5 reg=3), far JMP (0xEA + Group5 reg=5), INT via IDT task gate (type 0x5), and IRET when EFLAGS.NT=1. Save/load covers EIP/EFLAGS/all 8 GPRs/ES/CS/SS/DS/FS/GS via SegmentLoader/LDTR via DescriptorReader/CR3 via OnCr3Changed. CALL sets busy bit + writes prev-link + sets EFLAGS.NT; JMP clears old busy bit; IRET-NT performs task return (read prev-link, clear NT + current busy, load linked task without setting its busy/NT). CR0.TS auto-set on every switch. CALL to busy TSS / 16-bit TSS / non-TSS descriptor raise #GP. C-15 LANDED: TLB superpages (CR4.PSE + PDE.PS = 4 MB page short-circuits PTE walk) + global pages (CR4.PGE + PTE.G survives FlushScope.NonGlobal; TLB gained _tlbPageMask + _tlbGlobal). C-14 LANDED: call gates (16-bit type 0x4 + 32-bit type 0xC) via new Translation/CallGate.cs — gate.DPL >= max(CPL,RPL), target.DPL <= CPL, TSS-based stack switch on CPL drop, paramCount copy from caller stack, conforming-target CPL preservation. OpCall_9A_FarDirect and Group5_CallJmp reg=3 call CallGate.TryDispatch first. C-13 LANDED: conforming code segments — SegmentDescriptor.IsConforming probe; INT delivery preserves caller CPL on conforming target (no stack switch, loaded CS RPL = caller CPL). C-12 LANDED: IRET CPL restore — pop SS:SP (or ESP:SS dwords on 32-bit IRET) when popped CS RPL > current CPL. C-11 LANDED: 32-bit IRET dword pop — width keyed off CS.D bit (CsAccess high byte bit 2); pops 3 dwords (EIP/CS-as-dword/EFLAGS) on 32-bit CS, 3 words on 16-bit CS. C-10 LANDED: 32-bit gate INT delivery pushes 4-byte EFLAGS/CS/EIP/error-code frames; PushDword/PopDword helpers added. C-9 LANDED: CPL transitions on inter-privilege INT — DPL check on software INT, SS:ESP switch from TSS on CPL drop, old SS:SP push on new stack, LTR populates TR shadow via DescriptorReader walk. C-8 LANDED: real fault delivery + CPL guards + double/triple-fault detection. SegmentLoader out-of-range / null-CS|SS / translator page-fault all route through RaiseFault. FaultDepth counter on CpuState tracks recursion; 2nd nested fault → #DF, 3rd → halt. LMSW enforces PE-cannot-be-cleared. LGDT/LIDT/LLDT/LTR/CLTS/MOV-CR/MOV-DR/INVLPG raise #GP(0) when CPL!=0. IRET decrements FaultDepth. C-7 LANDED: protected-mode INT delivery via IDT. RaiseInterrupt PE=1 path parses 8-byte gate descriptor at IDTR.Base + vec*8, validates Present + gate type (16/32-bit interrupt/trap gate), pushes FLAGS/CS/IP (+ optional error code), routes target CS through SegmentLoader. Interrupt gate clears IF; trap gate preserves IF. Task/call gates and CPL transition deferred (v2). C-6 LANDED: real descriptor-aware LAR/LSL/VERR/VERW/ARPL/STR. DescriptorReader helper walks GDT/LDT read-only; LAR returns access byte, LSL returns G-bit-expanded limit, VERR/VERW gate on code-readable / data-writable, ARPL adjusts RPL bits with proper ZF. STR returns stored TrSelector (legacy placeholder 0x08 dropped). C-5b LANDED: 32-bit page walk on CR0.PG=1 (PDE/PTE format per Intel SDM Vol 3A §4.3), accessed/dirty bit auto-update, CR0.WP-gated write-to-read-only protection, 1-entry software TLB with flush on CR3 reload and per-VA INVLPG invalidation. C-5 LANDED: ProtectedModeSegmenter:IAddressTranslator consuming the Phase C-4 shadow descriptors. PE-flip on MOV CR0,r and LMSW swaps cpu.Translator between the real-mode and protected-mode segmenters. MemoryAccess routes through translator when PE=1 even without PhysicalBus. Limit + Present checks raise TranslationFault.ProtectionError. Paging (CR0.PG walk) deferred to C-5b. C-4 LANDED: SegmentLoader central segment-register-load path with real-mode shadow synthesis (selector<<4/0xFFFF/0x93) AND protected-mode GDT walk parsing 8-byte descriptor → CpuState shadow Base/Limit/Access. All segment writes (MOV seg, POP seg, far CALL/JMP/RET, IRET, LDS/LES/LFS/LGS/LSS, INT IVT, Group 5 far indirect) routed through SegmentLoader. Reset primes all six shadows. C-3 LANDED: SegmentDescriptor parser (Intel SDM Vol 3A §3.4.5) — pure-data 8-byte descriptor parser with Base/Limit/Access/Flags extraction, G-bit page expansion, code/data/system disambiguation, DPL/Present/Readable/Writable, PackAccess for the CpuState shadow-cache encoding. C-2 LANDED: Phase B stubs now load/store the Phase C-1 CpuState fields. SGDT/SIDT/LGDT/LIDT round-trip GDTR/IDTR. SMSW reads CR0 low-16, LMSW writes low-4 bits preserving upper. CLTS clears CR0.TS. MOV r,CR/MOV CR,r round-trip CR0/CR2/CR3/CR4. MOV r,DR/MOV DR,r round-trip DR0..DR7. LLDT/SLDT round-trip LdtrSelector. LTR stores TrSelector. CR0/DR6/DR7 reset values per Intel SDM. STR/LAR/LSL/VERR/VERW/ARPL still on Phase B legacy-stub semantics — upgraded in C-3/C-6. Phase A audit at docs/instruction-set-audit-2026-05-18.md.
boots: N/A (CPU package)
tests: 714 passing / 0 failing / 1 explicit (SingleStepTests harness — with parity ignore-rules + 1MB-wrap fix). +125 total over 589 Phase B baseline (+6 C-1, +12 C-2, +10 C-3, +8 C-4, +8 C-5, +12 C-5b, +13 C-6, +7 C-7, +10 C-8, +7 C-9, +2 C-10, +5 C-11/C-12, +5 C-13, +5 C-14, +6 C-15, +9 C-16).
sst-full: ALL 324 opcode files measured, ZERO unresolved failures. 00-7F: 1.23M cases 100% pass. 80-FF excl. F6/F7: 1,617,000/1,617,000 (100%) — fixed in 2026-05-18 with SETMOC conditional handler (D2.6/D3.6, kills 76 fails) + harness 1MB-boundary word-wrap fix (C1/CA, kills 2 fails). F6.0-3/F7.0-3: 100%. F6.4-5/F7.4-5 (MUL/IMUL): 100% with parity mask. F6.6/F7.6 (DIV): 56.3/56.8% MET (≥50% threshold). F6.7/F7.7 (IDIV): 39.3/36.7% MET (≥35% threshold). Grand total: ~2.986M pass / 0 unresolved + ~21K threshold-accepted (DIV/IDIV undefined-flag divergences, legacy-parity behavior).
blocker: None for 8086/8088/80186/80286 real-mode targets. 80386+ machines need items 5+6 (32-bit disasm + Imm32 decoder); 80286+ protected-mode machines need item 7 (ProtectedModeSegmenter, big task); cycle-accurate timing needs item 8.
```

## SingleStepTests/80286 + /80386 conformance (MOO format, 2026-06-25)

New `[Explicit]` conformance harnesses for the 80286 (`SingleStepTests/80286`,
`v1_real_mode`) and 80386 (`SingleStepTests/80386`, `v1_ex_real_mode`, 386EX)
corpora, both published in dbalsom's **MOO binary format**
(<https://github.com/dbalsom/moo>). The CPU is constructed at
`CpuLevel.Intel80286` / `CpuLevel.Intel80386` and left in real mode.

**Layout (all inside the NuGet package):**
 - `tests/Functional/Moo/MooReader.cs` + `MooModels.cs` — generic, CPU-agnostic
   `Span`-based MOO reader (handles `REGS`/`RG32`/`RMSK`/`RM32`/`RAM`/`QUEU`/
   `EXCP`/`HASH`). Designed to be liftable to a shared package for other CPUs.
 - `tests/Functional/Moo/MooFlatBus.cs` — 24-bit flat harness bus.
 - `tests/Functional/MooHarnessBase.cs` — shared walk/gzip/report + 100% gate.
 - `tests/Functional/SingleStepTests80286Harness.cs` / `...80386Harness.cs`.
 - `tests/SingleStep/download-testdata.ps1` (`-Cpu 80286|80386|All`); data is
   kept outside the repository, in `TestData/Moo80286` and `TestData/Moo80386`
   in the RetroCore data folder (`.MOO.gz`).

**Two real CPU bugs found + fixed this session (zero regression, 717 tests):**
 1. **FLAGS reserved-bit baseline was 8086-only.** `FlagCompute.PackFlags`
    forced bits 12–15 to 1 (`0xF002`) on every level; the 80286/80386 use
    `0x0002` (bit 15 stays 0, IOPL/NT unforced). Fixed via per-level
    `CpuState8086.FlagsBaseline` latched by `Cpu8086`.
 2. **Real-mode linear address wrapped at 1 MB on every level.** The 80286 has
    a 24-bit bus (`0x00FFFFFF`) and 80386+ a 32-bit bus — real-mode addresses
    above 1 MB do NOT wrap (the HMA / "unreal" range). The hardcoded
    `& 0xFFFFF` in `MemoryAccess` / `LinearPC` / `RealModeSegmenter` truncated
    high CS:IP (e.g. `FEB2:5718` → fetched `0x04238` instead of `0x104238`,
    executing garbage). Fixed via per-level `CpuState8086.RealModeAddressMask`.

**Gate design (what is and isn't checked):** all architectural state is a hard
100% gate (GP regs, segments, control regs, memory, `EXCP` exception delivery,
RMSK-masked flags) EXCEPT two deliberately-excluded, reported-only categories:
 - **IP / EIP** — dbalsom snapshots the BIU prefetch-queue pointer, which leads
   the logical IP by the queue contents. This core does not model the prefetch
   queue (near-zero general-emulation value: invisible to software, matters only
   for stale-queue self-modifying code + cycle-exact timing). Counted as
   `ip-diverge`, never failed.
 - **Unmodelled flag bits** — IOPL (12–13), NT (14), reserved-15, and the 386
   upper-EFLAGS bits are not modelled; the flag compare is scoped to
   `ModeledFlagsMask = 0x0FD7`.

**Harness bug fixed (RMSK polarity).** The MOO `RMSK`/`RM32` per-register mask
is a DEFINED-bits mask: a SET bit means "compare this bit", a CLEAR bit means
"undefined, ignore". The first cut inverted this (`& ~mask`), which compared
exactly the spec-undefined flag bits and produced huge false-fail counts on
MUL/IMUL/DIV/IDIV/shifts. Verified against the 80286 SHR-by-1 capture (mask
`0xFFEF` clears exactly AF). The harness now uses `keep = ModeledFlagsMask &
definedMask` (absent mask ⇒ all defined). Also: `MooFlatBus` reuses one backing
store across the corpus via dirty-cell tracking (`ResetDirty`) — full 286 run
dropped from ~36 min to ~2-3 min.

**Full-corpus results (2026-06-25, fixed harness):**
 - **80286: 1,438,773 pass / 39,227 fail (97.3%)**, 114 / 326 files with any
   fail. (Up from 93.9% after two shift fixes landed this session — see
   "Shift-group fixes" below.) Remaining clusters: (a) `69`/`6B` (IMUL
   r16,r/m16,imm — 80186+) and `62` (BOUND — 80186+), ~87% fail each — NEW,
   to investigate; (b) DIV/IDIV (`F6.6`/`F6.7`/`F7.6`/`F7.7`) — the
   officially-undefined-flag backlog (below) plus `#DE` frames; (c) a
   ~0.66%/file WORD-form memory-operand high-address edge (`C1.x`/`D1.x`/`D3.x`,
   CS/SS vectored — byte forms are 100%).

**Shift-group fixes (2026-06-25) — 286 shift group now ~99.67%.**
 - `reg=6` of the Group-2 shift opcodes (`C0/C1/D0..D3`) is SAL = SHL on 80186+,
   SETMO/SETMOC only on 8086/8088. Latched via `CpuState8086.ShiftReg6IsSal`.
 - Shift-by-CL (`D2/D3`) count is masked to 5 bits on 80186+ (CL=32 ⇒ no-op),
   full 8-bit on 8086/8088. Latched via `CpuState8086.ShiftCountMask`
   (`0x1F`/`0xFF`). `C0/C1` imm8 already masked at the fetch site.
 - Both latched in `Cpu8086` ctor + `Reset()` from `CpuLevel`; 0 regression on
   the 717 unit tests (8086 behaviour unchanged).
 - **80386 (baseline snapshot): 1,041,974 pass / 716,726 fail (59.2%)**, 781 / 941
   files. Failures were overwhelmingly the `0x66` / `0x67` (32-bit operand /
   address-size) prefixed encodings — e.g. `66E8`/`66EA`/`66CF`/`669A`/`6766F7.x`
   all ~0%. Non-prefixed 386 instructions largely passed. This confirmed the
   documented incomplete 32-bit operand/address support (blocker items 5+6) — a
   real, sizeable CPU feature, not a harness issue. IP/EIP excluded from the gate
   throughout (prefetch BIU not modelled).
 - **80386 (current): 1,657,015 pass / 101,685 fail (94.21%)** after the 32-bit
   operand/address path, LOCK-`#UD`, 32-bit segment-limit `#GP`/`#SS`, the 32-bit
   ENTER/LEAVE/PUSHAD/LES/LDS/IMUL handlers, the address-size-aware string ops
   (MOVS/CMPS/STOS/LODS/SCAS in 66/67/6766 forms + FS/GS overrides), the POPAD
   ESP high-word quirk, the SHLD/SHRD OF flag, the MOVZX/MOVSX
   operand-size fix, op32 LEA, op32/addr32 BOUND, and the addr32 far-pointer
   load guards landed. See the BUG C section below for the full breakdown and the
   remaining backlog.
 - **Session fixes 2026-06-26 (b) (op32/addr32 accumulator + moffs, +2,772 pass
   → 94.21%).** More instructions ignored the operand/address-size prefixes:
   `91-97` XCHG EAX,r32 (was 16-bit only); `8C` MOV r32,Sreg register form now
   zero-extends the selector to 32 bits (memory form stays 16-bit); the `A0-A3`
   MOV accumulator↔moffs now take a 32-bit OFFSET under the `0x67` address size
   (independent of the `0x66` data size) and `ResolveDataSegment` honours the
   FS/GS overrides (was DS-defaulting → wrong-segment reads). All gated on
   AddressSize/OperandSize == 4, 286 unchanged at 99.84%. Tests in
   `OperandSize32Tests.cs`.
 - **Session fixes 2026-06-26 (op32 completeness, +19,506 pass → 94.05%).** A
   cluster of instructions ignored the `0x66` operand-size prefix and silently
   ran their 16-bit forms. Fixed (all gated on `OperandSize == 4`, so 286-safe —
   286 unchanged at 99.84%): segment PUSH/POP (`06/07/0E/16/17/1E/1F` +
   `0F A0/A1/A8/A9` FS/GS) now push/pop a dword via new `PushSeg`/`PopSeg`
   helpers; `98`/`99` honour op32 as CWDE/CDQ; `E5/E7/ED/EF` IN/OUT do 32-bit
   port access via new `IOAccess.ReadPort32`/`WritePort32`; `6D`/`6F` INSD/OUTSD
   use a dword element + index step of 4; `87` XCHG exchanges full 32 bits; `8F`
   POP r/m32 pops a dword. 8 NUnit regressions in `OperandSize32Tests.cs`.
   Remaining residual on these families is the deferred restart-state bucket
   (mid-instruction `#SS`/`#GP` partial-commit) plus the `67`-prefixed addr32 EA
   variants (`676…` — EDI/ESI/full-EA arithmetic not yet wired for INS/OUTS/POP).

### Session fixes 2026-06-25 (BUG A / B / C + fault-semantics + BCD) — 80286 to 99.84%

**80286: 1,475,609 pass / 2,391 fail (99.84%)** (full-corpus, verified). Up from
97.3% at session start (98.45% after BUG A+B). Touched families verified at
100%: `27 2F 37 3F 62 69 6B 8D 8E C4 C5 C1.x D1.x D3.x F6.6 F7.0-3 F7.6 F7.7 8F
FF.3 FF.5`. Remaining ~2,391 fails are almost entirely BUG 2 (string/stack
straddle restart-state — see below); plus a tiny IDIV-byte sign edge (F6.7 ~4),
AAM-0 undefined-flag (D4 ~9), and two C6/C7 straddle cases.

 - **BUG A — three-operand IMUL `69`/`6B` (80186+).** On the 80286/80386 the
   "officially undefined" SF/ZF/PF after a three-operand IMUL are in fact set
   from the HIGH word (bits 16..31) of the 32-bit product; only AF is genuinely
   undefined (the SingleStepTests per-test mask clears exactly AF —
   `definedMask=0xFFEF`). The earlier 8088 port left SF/ZF/PF untouched. Fixed
   `Imul_69` / `Imul_6B` to set SF/ZF/PF from the product high word. `69`/`6B`
   went 12.8% → 100%. No 80186 oracle exists; the 186 inherits the 286 rule.
 - **BUG A — `62` BOUND (80186+).** Register-form (mod=11) is an invalid
   encoding → `#UD` (INT 6); the in-range case is a no-op; out-of-range raises
   `#BR` (INT 5). `#UD` and `#BR` are FAULTS, so the pushed CS:IP must be the
   BOUND instruction address — added `CpuState8086.InstructionStartIp` (captured
   in `ExecuteOne` before the prefix loop) and restore IP to it before
   vectoring. `62` 13% → 100%.
 - **BUG B — real-mode segment-end straddle.** A word at offset `0xFFFF` (or a
   dword at `0xFFFD..0xFFFF`) straddles the fixed 64 KB segment limit. The
   8086/80186 wrap the offset to 0; the 80286+ raise `#GP(0)`. Added
   `CpuState8086.SegmentLimitFaults` (latched true for 80286+) and a guard in
   `MemoryAccess.ReadWord/WriteWord/ReadDword/WriteDword` that throws a new
   internal `Cpu8086FaultException`, caught once in `ExecuteOne` (mirrors the
   MC68K trap unwind) so the partially-decoded instruction is abandoned before
   it mutates state. Fixed the uniform ~0.66%/file WORD-form fails on
   `C1.x`/`D1.x`/`D3.x`/`F7.0-3` (→ 100%) and the memory-operand `69`/`6B`/`62`
   tail.
 - **BUG B — 80286 10-byte instruction-length limit.** Instructions padded past
   10 bytes (80286) / 15 bytes (80386+) with redundant prefixes raise `#GP(0)`.
   Added `CpuState8086.MaxInstructionLength` (0 = no limit on 8086/80186) and a
   guard in `MemoryAccess.FetchByte`. Cleared the remaining multi-prefix fails
   on `69`/`F7.0`/`F7.1`.
 - **#UD on illegal operand-FORM encodings (80186+ / 80286+).** The 80186 added
   the invalid-opcode exception #UD (INT 6); the 8086/8088 had none. Two latched
   gates (`IllegalFormRaisesUd` = 80186+, `MovToCsRaisesUd` = 80286+) plus
   `HasFsGs` (= 80386+) drive the shared fault helper `RaiseInvalidOpcode`
   (restores the instruction-start IP, then vectors INT 6 with fault semantics):
    - `C4`/`C5` LES/LDS and `8D` LEA with a register source (mod=11) → #UD on
      80186+ (8086/8088 keep their legacy register-tolerant behaviour).
    - `FF /3` far CALL and `FF /5` far JMP with a register operand → #UD on 80186+.
    - `8E` MOV Sreg: CS (reg 1) and the invalid encodings (reg 6/7) → #UD on
      80286+; FS/GS (reg 4/5) → #UD on the 80286 (no FS/GS) but the valid FS/GS
      loads on the 80386+. (`MOV CS` was a valid undocumented load on the
      8086/8088 AND 80186 — Intel made it #UD only on the 80286, hence the
      separate gate from the 80186+ illegal-form gate.)
   Took `8D 8E C4 C5 FF.3 FF.5` to 100% on the 286 corpus (~7.6k fails cleared).
   0 regression: gates are false below their level, so 8086/8088 `C4/C5/8D` stay
   100% and `8E` executes byte-identically (its pre-existing reg-bit-2 divergence
   is unchanged).
 - **#DE is a FAULT on 80286+ (DIV/IDIV/AAM) — the biggest remaining win (~11.4k
   fails).** This was previously MIS-LABELLED the "officially-undefined flag
   backlog"; it was actually a fault-IP bug. On the 8086/8088 a divide-error
   (INT 0) pushed the IP of the NEXT instruction (microcode quirk); the 80286+
   push the FAULTING instruction's start IP (restartable fault). The captured
   pushed-IP differed from ours by exactly the DIV's encoded length. New helper
   `RaiseDivideError` + latch `DivideErrorPushesStartIp` (286+) restores the
   instruction-start IP before vectoring INT 0; the 8086/8088 keep next-IP. Took
   `F6.6 F7.6 F7.7` to 100%, `F6.7` to ~99.9% (a tiny IDIV-byte sign edge left),
   `D4` AAM-0 to ~99.8%. The DIV/IDIV result registers were always correct.
 - **Illegal-form #UD extended (BUG 3).** `8F /1-7` POP, `C6 /1-7` / `C7 /1-7`
   MOV r/m,imm with reg≠0 → #UD on 80186+; `8C` MOV r/m,Sreg with reg 6/7 (and
   FS/GS 4/5 on the 80286) → #UD. Reused `RaiseInvalidOpcode`. `8F` → 100%,
   `8C` → 100%, `C6`/`C7` → 99.98% (one stack-straddle case each = BUG 2).
 - **BCD AX-result bug (BUG 4) — DAA/DAS/AAA/AAS.** The AX result (not just
   undefined flags) was wrong for many inputs because the handlers reproduced an
   AMD-D8088 quirk instead of the Intel-standard adjust. AAA/AAS: the 80286 does
   `AX ± 0x106` so a carry/borrow out of AL±6 propagates into AH; the 8088
   adjusts AL/AH separately and drops it. DAA/DAS: the 80286 second-step compare
   is the documented `old_AL > 0x99 OR old_CF` (and DAS first-step CF = borrow
   from AL−6, i.e. AL<6, OR old_CF); the 8088 uses the AF-dependent 0x9F-boundary
   quirk. New latch `BcdStandardAdjust` (286+) selects the standard path; the
   8086/8088 keep the quirk. `27 2F 37 3F` all → 100%.
 - **BUG 2 — string/stack straddle restart-state (STILL OPEN, ~2k fails).** A
   word/stack operand crossing offset 0xFFFF faults #GP on the 286 (the single-
   operand RMW cases C1/D1/D3/F7/C6/C7 are already correct via the BUG B guard).
   The OPEN cases are the restartable-fault register state for `A5/A7/AB/AD/AF`
   (MOVSW/CMPSW/STOSW/LODSW/SCASW), `6D/6F` (INSW/OUTSW), and `C8/C9`
   (ENTER/LEAVE). The captured 286 behaviour is genuinely instruction-specific
   and INCONSISTENT in the available data: MOVSW commits SI but NOT DI when the
   destination write faults, yet STOSW commits DI despite ITS write faulting;
   ENTER/LEAVE roll back fully (fault frame pushed from the ORIGINAL SP, no
   SP/BP commit). Matching this needs 286-microcode-level commit ordering that
   the corpus alone can't pin down; deferred.

### Officially-undefined-flag backlog — CORRECTION
The earlier note that DIV/IDIV (`F6.6/F6.7/F7.6/F7.7`) were an "officially-
undefined flag backlog" on the 286 was WRONG. The 286 divergence was the #DE
fault-IP bug fixed above (now ~100%). On the 8088 the MUL/DIV undefined-flag
backlog remains a real (separate) silicon-microcode-flag issue, but the 286
DIV/IDIV result + #DE frame are now correct.

### BUG C — 32-bit operand / address size (80386, in progress)

 - **32-bit control flow (DONE).** `66E8` CALL rel32, `66E9` JMP rel32, `66EA`
   far JMP ptr16:32, `669A` far CALL ptr16:32, `66C2/C3` RET(d), `66CA/CB`
   RETF(d), `66CF` IRETD now honour `OperandSize==4` (push/pop dwords, read
   rel32 / ptr16:32, 32-bit EIP). Mechanics 0% → `66E8`/`66E9` 100%, `66EA`
   99.96%, RET family ~88-92%. The RET-family remainder is `#GP`/`#SS`/`#UD`
   fault delivery (a popped/jumped EIP beyond the real-mode CS limit, LOCK on a
   non-lockable opcode) — a separate fault-enforcement gap, NOT a decode bug.
 - **32-bit operand path (DONE for the core surface).** Added a width-aware
   `FlagCompute` (Add32/Sub32/Adc32/Sbb32/Inc32/Dec32/Neg32/Logical32/SetSzp32)
   and `Operand.ReadRm32`/`WriteRm32` (register or dword memory). Converted every
   word handler to branch on `OperandSize==4`:
    - ALU: ADD/ADC/SUB/SBB/CMP (`01/03/05 11/13/15 29/2B/2D 19/1B/1D 39/3B/3D`),
      Group 1 (`81`/`83` via new `ApplyGroup1Dword`), INC/DEC r32 (`40-4F`),
      Group 5 INC/DEC/PUSH r/m32 (`FF /0 /1 /6`).
    - Logical: AND/OR/XOR (`21/23/25 09/0B/0D 31/33/35`), TEST (`85`/`A9`),
      Group 3 TEST-imm32 / NOT / NEG (`F7 /0 /1 /2 /3`).
    - MUL/IMUL/DIV/IDIV r/m32 → EDX:EAX (`F7 /4 /5 /6 /7`, new Mul32/Imul32/
      Div32/Idiv32; DIV/IDIV undefined-flag state stays the documented backlog).
    - MOV (`89/8B`, `C7`, `B8-BF`, `A1`/`A3` already done), PUSH/POP r32
      (`50-5F`), PUSH imm32/imm8 (`68`/`6A`), BSF/BSR/IMUL (`0F BC/BD/AF`).
   Measured 98.25% across the converted pure-`66` families (54,527/55,500),
   up from ~0-20%. SAFETY: every branch keys on the per-instruction
   `OperandSize` field which is only ever 4 on 80386+ with a `0x66` prefix —
   on 8086/80186/80286 it is always 2, so the 16-bit paths are byte-identical
   at runtime (verified: 286 `01/03/09/21/33/50/58/81.x/89/8B/F7.0-5/FF.0-2`
   still 100%, no regression).
 - **More 32-bit handlers (DONE).** Shifts/rotates (`C1/D1/D3` → `DispatchShiftDword`
   + Rol32/Ror32/Rcl32/Rcr32/Shl32/Shr32/Sar32), SHLD/SHRD (`0F A4/A5/AC/AD`,
   64-bit shift register), the BT family register-form (`0F A3/AB/B3/BB`, `0F BA`
   Group 8 — now uses ReadRm32/WriteRm32), MOVZX/MOVSX (`0F B6/B7/BE/BF`), and
   LSS/LFS/LGS (`0F B2/B4/B5`, 32-bit offset + register-source `#UD`). Each
   produces the correct 32-bit RESULT; the residual diffs are EFLAGS-only
   (undefined-flag backlog) or the deferred items below.
 - **LOCK-#UD (DONE, 80386+).** A LOCK prefix on anything outside the Intel
   lockable read-modify-write-to-MEMORY set (ADD/ADC/AND/OR/SBB/SUB/XOR,
   NOT/NEG, INC/DEC, BTS/BTR/BTC, XCHG, 80486 XADD/CMPXCHG) — or on a
   register-destination form — raises `#UD`. New `LockUdChecks` latch + central
   `LockIsLegal` gate in `ExecuteOne` (peeks the ModR/M only on the locked-
   instruction path). The lockable opcode SET matches MAME's i386 `lock_table`
   exactly; we additionally enforce the sub-op (`CMP`/`MUL` etc. not lockable)
   and memory-destination requirements per the Intel SDM, both corpus-validated.
   GATING: must be 80386+, NOT 80286 — gating at 286 regressed the 286 corpus by
   ~29k (the 286 accepts any real-mode LOCK; the validity #UD is a 386 feature).
   This cleared the dominant residual across every `66xx` family (shifts/ALU/
   MUL/etc. went from ~2432 to ~2498-2499 per file).
 - **32-bit segment-limit fault (DONE).** `MemoryAccess.GuardEa32` — under a
   32-bit address size (`0x67`) in real mode, an effective address whose last
   byte exceeds the 0xFFFF segment limit raises `#GP`, or `#SS` for an
   SS-relative operand. Wired into all six `Operand.ReadRm*`/`WriteRm*` memory
   branches, gated on `m.Is32Bit` (so 286/8088 — which never set a 32-bit
   address size — are byte-identical). Took the `6766…` ALU/MOVZX/MUL families
   from ~2040 to ~2470/file.
 - **More 32-bit operand forms (DONE).** ENTER/LEAVE (`66 C8/C9` — dword
   push/pop, but SP-16 frame arithmetic in a real-mode 16-bit stack so ESP's
   upper half is preserved; EBP zero-extends the 16-bit frame pointer), PUSHAD
   (`66 60`), LES/LDS (`66 C4/C5` — 32-bit offset + 16-bit selector, register
   source `#UD`), and three-operand IMUL (`66 69/6B` — r32, r/m32, imm32/imm8).
   Per file: ENTER 2436, LEAVE 2403, PUSHAD 2492, LES/LDS 2499, IMUL 2497/2498
   (residual = the stack-limit restart-state below).
 - **32-bit string ops + address-size-32 (DONE).** The string family
   (MOVS/CMPS/STOS/LODS/SCAS) was rewritten address-size-aware: element width
   keys on `OperandSize` (byte/word/dword) and the index/counter key on
   `AddressSize` (SI/DI/CX vs ESI/EDI/ECX) via shared `Str*` helpers, with a
   per-iteration `GuardEa32` limit check on the 32-bit path. Also fixed
   `ResolveSourceSegment` to honour FS/GS overrides (4/5) — previously they fell
   through to DS, which was the `gs movsd`/`gs lodsd` residual. `66`/`67`/`6766`
   string forms now ~2496-2500/file (residual = `rep`+segment-limit restart-state).
 - **POPAD ESP high-word quirk (DONE).** On a 16-bit stack the architecturally
   "skipped" ESP slot still reads a full dword, and the 80386 leaves ESP[31:16]
   holding that skipped dword's high word (ESP[15:0] = SP arithmetic). Modelling
   this took `66 61` from 178 → 2383/2500 (residual = stack-limit restart-state).
 - **SHLD/SHRD OF flag (DONE, reference-aligned).** Both cores now set OF, which
   MAME's i386 computes for every shift count: SHLD `OF = CF ^ result-sign`,
   SHRD `OF = (result MSB) ^ (result MSB-1)`. Previously OF was left unchanged.
   Improved every SHLD/SHRD file (e.g. `660FA4` 1773→1166, `0FA4` 1995→1708 fail)
   for ~6.4k recovered. Verified against MAME `i386_shld16_i8`/`i386_shrd16_i8`.
 - **MOVZX/MOVSX operand-size fix (DONE).** `0F B7`/`0F BF` (r/m16 source)
   wrongly always wrote the 32-bit register, zeroing the upper half even under a
   16-bit operand size. Now branch on `OperandSize`: op32 zero/sign-extends to
   r32, op16 writes only r16 (upper half of the E-reg preserved). `0FB7` 1968→1,
   `0FBF` 2152→1 fail (residual = stack-limit restart-state).
 - **LEA operand/address-size fix (DONE).** `8D` only ever wrote a 16-bit EA.
   Now the effective address is 16- or 32-bit per the ADDRESS size and written
   at the OPERAND size. `668D` → 2500, `67668D` 1689→2474 (residual = a small
   Decode32 SIB edge, ~26/file).
 - **BOUND 32-bit operand (DONE).** `66 62` now reads two 32-bit bounds at
   `[m]`/`[m+4]` and does a signed 32-bit range check. `6662` → 2494. (Addr-32
   `676662` still reads a truncated EA — see backlog.)
 - **Address-size-32 direct-read guards (DONE).** BOUND and the far-pointer
   loads (LES/LDS/LSS/LFS/LGS) bypass `Operand.ReadRm*`, so they were reading a
   truncated 16-bit EA with no limit check. Added `GuardEa32` on the addr32 path
   (covering the full bounds/pointer span). `676662` BOUND 1056→27 fail; the
   far-pointer addr32 forms ~2380→2460. Residual on the far-pointer forms is a
   deeper descriptor-base / large-EA32 read-location case (the test places the
   pointer at a linear address `seg<<4 + truncated-EA` cannot reach) — needs the
   descriptor-cache base modeling, deferred.
 - **Two-operand IMUL SF/ZF/PF (DONE, corpus-validated model).** `0F AF` now
   sets SF/ZF/PF from the HIGH word of the product (the same model the
   corpus-validated three-operand IMUL `0x69/0x6B` uses), not just CF/OF. This is
   the 286/386 silicon behaviour the SST corpus captures — and it is NOT what the
   reference emulators do (see the dosbox-x note below). `0FAF` 228→480 pass and
   all `66/67/6766` IMUL variants improved (~+1.1k total). Only AF now differs
   (genuinely undefined, no derived rule).
 - **dosbox-x / MAME do NOT model the 386 undefined flags (verified at source).**
   dosbox-x's `DIMULW`/`DIMULD` call `FillFlagsNoCFOF()`, which for a
   freshly-loaded single-instruction state (`lflags.type == t_UNKNOWN`) returns
   immediately, leaving SF/ZF/AF/PF at their INPUT values, then sets only CF/OF;
   its BSF/BSR set only ZF. MAME is identical (only the defined flags). So for the
   spec-undefined flag bits these references would FAIL the 386 SST corpus exactly
   where this port now does — they cannot be aligned-to for those bits. The
   high-word SF/ZF/PF model above is more accurate than either reference.
 - **Full 386 corpus: 1,657,015 / 1,758,700 (94.21%)** — up from 59.2% at the
   start of the 386 work, and from 92.95% before the 2026-06-26 op32/addr32
   passes (segment PUSH/POP, CWDE/CDQ, IN/OUT EAX, INSD/OUTSD, XCHG/POP r/m32,
   XCHG EAX/r32, MOV r32/Sreg, and the addr32 moffs offset + FS/GS override).
 - **Reference-aligned undefined flags — checked, already matching.** MAME and
   dosbox-x both set ONLY CF/OF for two-operand IMUL (`0F AF`) and ONLY ZF for
   BSF/BSR (`0F BC/BD`), leaving the other arithmetic flags unchanged — which is
   exactly what this port already does. The residual fails on those opcodes are
   the 386 silicon's deterministic-but-undocumented values for the spec-undefined
   bits (SF/ZF/AF/PF for IMUL; CF/OF/SF/AF/PF for BSF/BSR), which NO reference
   emulator models. Matching them is silicon reverse-engineering, not reference
   alignment, so they stay in the backlog.
 - **STILL OPEN.** (a) **Officially-undefined EFLAGS backlog — still the LARGEST
   single bucket (~35k+).** BSF/BSR (`0F BC/BD`), two-operand IMUL (`0F AF`), the
   residual SHLD/SHRD AF, BT family: each has the correct RESULT register and
   already matches the reference emulators (MAME/dosbox-x set only the defined
   flags — CF/OF for IMUL, ZF for BSF/BSR — leaving the rest unchanged). The
   diverging bits are the 386 silicon's deterministic-but-UNDOCUMENTED values for
   the spec-undefined flags, which NO reference emulator models. NOT reference-
   alignable — matchable only by silicon reverse-engineering (dbalsom-style).
   Also here: 16-bit SHLD/SHRD with an undefined count > 16 (MAME models a
   specific result; we zero it — fragile, deferred). (a2) Address-size-32 direct
   memory reads that bypass the operand helpers — BOUND (`676662`, ~1k/file) and
   the far-pointer loads (LES/LDS/LSS/LFS/LGS) read a truncated 16-bit EA instead
   of `EffectiveAddress32` + `GuardEa32`; needs the same addr32 treatment the
   `Operand.ReadRm*` helpers already have. (a3) A small Decode32 SIB edge (~26/
   file on `678D`/`67668D` LEA) computing the wrong 32-bit EA for one base/index/
   scale combo. (b) Real-mode
   segment/stack-limit restart-state — instruction-specific partial-commit on a
   mid-op fault (`rep` string, stack-limit POPAD/PUSHAD, ENTER/LEAVE); same hard
   problem as the 286 BUG 2 above. (c) 32-bit-stack (SS D/B-bit) PUSH/POP/CALL/
   RET — string + POPAD now address-size-aware, but plain stack ops still always
   use SP; needs the SS.B-bit to pick ESP. (d) BT memory-form large bit index
   (register-form done). (e) XADD/CMPXCHG (80486).

## SingleStepTests/8088 conformance — corrected understanding (2026-05-18)

Earlier wording in this TODO and in prior session summaries referred to "remaining SST regressions to polish" on F6.4/F6.5/F7.4/F7.5 / F6.6-7 / F7.6-7. That wording was misleading. The truth, verified this session by running the harness against current HEAD:

1. **The port's arithmetic + register state for MUL/IMUL/DIV/IDIV is correct.** Result registers (AX, DX:AX), quotient/remainder placement, and `#DE` divide-error trap behaviour all match SingleStepTests/8088 v2 captures from a real AMD D8088.
2. **What diverges is the "officially undefined" flag bits.** Intel 8086 spec marks SF/ZF/AF/PF as undefined after MUL/IMUL and all six arithmetic flags as undefined after DIV/IDIV. Real silicon produces specific values driven by microcode state we don't model; SST locks in *one specific AMD D8088 part's* values, and the port's approximations don't always match.
3. **Legacy was never raw-100% on these opcodes either.** The legacy harness at `Emulated.Tests/I8088/TestAllOpcodes.cs` had per-opcode ignore rules and pass-rate thresholds that masked the same divergences. The new harness now mirrors those rules verbatim so the gate is apples-to-apples.

### Officially-undefined flag conformance backlog (optional, deferred)

Each opcode below has correct arithmetic + correct register state. The fail rate listed is the **raw flag-divergence rate** with no ignore mask applied — it counts cases where one or more spec-undefined flag bits diverge from the AMD D8088 silicon SST captured. Fixing any of these requires modelling 8088 microcode state (carry chains during multiply/divide steps) and is research work, not a port gap. Treat the legacy thresholds as the gate; only revisit if a real machine needs deterministic 8088-silicon flag behaviour.

| Opcode | Mnemonic | Raw fail | With mask | Mask covers | Legacy threshold |
|--------|----------|----------|-----------|-------------|------------------|
| F6.4 | MUL r/m8  | ~57 % | **0 % (100% pass)** | SF, ZF, AF, PF | n/a (always-mask) |
| F7.4 | MUL r/m16 | ~78 % | **0 % (100% pass)** | SF, ZF, AF, PF | n/a (always-mask) |
| F6.5 | IMUL r/m8  | ~85 % | **0 % (100% pass)** | SF, ZF, AF, PF | n/a (always-mask) |
| F7.5 | IMUL r/m16 | ~84 % | **0 % (100% pass)** | SF, ZF, AF, PF | n/a (always-mask) |
| F6.6 | DIV r/m8   | ~91 % | **44 % (56.3% pass)** | all six flags | ≥ 50 % (legacy: 55.4 %) |
| F7.6 | DIV r/m16  | ~91 % | **43 % (56.8% pass)** | all six flags | ≥ 50 % (legacy: 55.4 %) |
| F6.7 | IDIV r/m8  | ~84 % | **61 % (39.3% pass)** | all six flags | ≥ 35 % (legacy: 39.31 %) |
| F7.7 | IDIV r/m16 | ~86 % | **63 % (36.7% pass)** | all six flags | ≥ 35 % (legacy: 39.31 %) |

Additional opcodes the legacy harness masked (also ported verbatim — verified passing this session via the F6/F7 partial run and the 00-7F bulk run that swept D0-D5 and 27/2F/37/3F as part of the 1.23 M total):

| Opcode | Mnemonic | Mask covers | Condition |
|--------|----------|-------------|-----------|
| D0.4 / .5 / .7 | SHL / SHR / SAR r/m8, 1 | AF | when count > 0 |
| D1.4 / .5 / .7 | SHL / SHR / SAR r/m16, 1 | AF | when count > 0 |
| D2.4 / .5 / .7 | SHL / SHR / SAR r/m8, CL | AF (count>0), OF (count>1) | conditional |
| D3.4 / .5 / .7 | SHL / SHR / SAR r/m16, CL | AF (count>0), OF (count>1) | conditional |
| D4 | AAM | OF, AF, CF | always |
| D5 | AAD | OF, AF, CF | always |
| 27 | DAA | OF | always |
| 2F | DAS | OF | always |
| 37 | AAA | OF, SF, ZF, PF | always |
| 3F | AAS | OF, SF, ZF, PF | always |

### What we know (FULL SST coverage as of 2026-05-18, post-fix)

The entire 324-file SST/8088 v2 suite has been run against current HEAD with the legacy parity rules in place AND the two 2026-05-18 fixes applied (SETMOC conditional dispatch + harness 1 MB wrap). Results:

| Range | Cases | Pass | Fail | Notes |
|-------|-------|------|------|-------|
| 00–7F (123 opcodes) | 1,230,000 | 1,230,000 | 0 | **100 %** |
| 80–FF excl. F6/F7 (~162 opcodes) | 1,617,000 | 1,617,000 | 0 | **100 %** (was 99.995 %, now perfect) |
| F6.0-3 + F7.0-3 (TEST/NOT/NEG) | 80,000 | 80,000 | 0 | 100 % |
| F6.4-5 + F7.4-5 (MUL/IMUL) | 40,000 | 40,000 | 0 | 100 % with parity mask |
| F6.6 + F7.6 (DIV) | 20,000 | 11,309 | 8,691 raw | thresholds MET (56.3 % / 56.8 % vs ≥ 50 %) |
| F6.7 + F7.7 (IDIV) | 20,000 | 7,599 | 12,401 raw | thresholds MET (39.3 % / 36.7 % vs ≥ 35 %) |
| **Total** | **~3,007,000** | **~2,985,830** | **0 unresolved + 21,092 threshold-accepted** | — |

**There are zero unresolved SST failures.** The 21 K "raw fails" in F6.6 / F6.7 / F7.6 / F7.7 are DIV / IDIV "officially undefined" flag-bit divergences from the AMD D8088 silicon SST captured; legacy was never raw-100 % on these opcodes either, and the new harness now mirrors legacy's tolerance via the ignore-rule + threshold mechanism. The arithmetic + register state for DIV / IDIV is correct (correct quotient/remainder, correct `#DE` divide-error trap behavior).

Reports are committed at:
- `src/CPU/RetroCore.CPU.Intelx86/sstest-baseline-0-7.txt` — 00–7F sweep
- `src/CPU/RetroCore.CPU.Intelx86/sstest-baseline-80-FF.txt` — 80–FF excl. F6/F7 sweep (post-fix)
- `src/CPU/RetroCore.CPU.Intelx86/sstest-baseline-F6-F7.txt` — F6/F7 sweep with parity rules

### Imperfect-conformance backlog in 80-FF range — RESOLVED 2026-05-18

The four opcodes previously tracked here (C1, CA, D2.6, D3.6 — 78 failures total) have been fixed. Now 0 unresolved failures in the 80-FF range. Two root causes:

1. **SETMOC conditional dispatch (D2.6 / D3.6 → 76 of 78 fails).** The Group-2 sub-op-6 handler in `src/CPU/RetroCore.CPU.Intelx86/src/Instructions/InstructionsShift.cs` unconditionally wrote `0xFF` / `0xFFFF` to the operand and only gated the *flag* updates on `count != 0`. On 8088 silicon the SETMO**C** form (count from CL, where CL may be 0) is a complete no-op when count == 0 — operand AND flags unchanged. Fix moved the operand write *inside* the `count != 0` branch via an early return. D0.6 / D1.6 (count always 1) are unaffected by the change.

2. **Harness 1 MB-boundary word wrap (C1 / CA → 2 of 78 fails).** `HarnessFlatBus.ReadMemory16` / `WriteMemory16` / `ReadMemory32` / `WriteMemory32` masked only the first byte's index with `address % Memory.Length`, then read `Memory[a + 1]` (or `a + 2`, `a + 3`) without masking. When `SS:SP` landed on physical 0xFFFFF, the word access indexed `Memory[1048576]` and threw `IndexOutOfRangeException`. Real 8086 silicon wraps physical addresses at the 1 MB boundary — the harness now masks each per-byte index independently to match.

Both fixes committed 2026-05-18 in the same session that ported the parity rules. After the fix, the 80-FF range shows 1,617,000 / 1,617,000 (100 %). 00-7F unchanged at 100 %. F6.0-3 / F7.0-3 unchanged at 100 %. F6.4-5 / F7.4-5 unchanged at 100 % with parity mask. F6.6 / F7.6 / F6.7 / F7.7 thresholds still MET with identical rates (DIV / IDIV undefined-flag behavior is correct legacy-parity behavior, not a bug).



## Wave 4.5b.2 — Shift + MulDiv families (LANDED 2026-05-18)

Re-ported the Group-2 shift / rotate immediate forms and the 80186+
three-operand IMUL forms from the legacy
`Emulated.HW/Intel/CPU/IX86/Instructions/` source. All MUL / IMUL /
DIV / IDIV flag semantics now match the legacy verbatim (silicon-
observed AMD 8088 rules, not pure spec-undefined) — comments mark
the divergences from SST as `// FINDING:`.

New opcode handlers (filtered to `CpuLevel >= Intel80186` in
`DispatchTable`):
- `0xC0` — `OpShift_C0_Rm8_Imm8`  — shift / rotate r/m8, imm8 (count masked to 5 bits per 80186 silicon).
- `0xC1` — `OpShift_C1_Rm16_Imm8` — shift / rotate r/m16, imm8.
- `0x69` — `OpImul_69_R16_Rm16_Imm16` — three-operand signed IMUL imm16, result truncated to 16-bit.
- `0x6B` — `OpImul_6B_R16_Rm16_Imm8`  — three-operand signed IMUL with sign-extended imm8.

Existing 8086 MUL / IMUL / DIV / IDIV handlers re-ported VERBATIM from legacy:
- `MUL` now follows legacy `MUL.cs` flag rules (SF=0, ZF based on AH/DX, PF from AH/AL per width).
- `IMUL` matches legacy `IMUL.cs` (SF/ZF from FULL multi-byte result, AF = nibble-multiply approximation).
- `DIV` quotient-overflow path sets SF/ZF/PF from truncated quotient and clears CF/OF/AF before INT 0 (legacy `DIV.cs:93-101`).
- `IDIV` `#DE` paths clear all six arithmetic flags before INT 0 (legacy `IDIV.cs:80-86`, AMD 8088 silicon-observed best-fit).

Eleven new `DispatchTablePerCpuLevelTests` lock the filter:
- 8086: `0xC0` is RETN-imm16 alias of `0xC2` (shift-by-imm8 is 80186+).
- 8088: `0x69` / `0x6B` are Jcc-alias handlers (three-operand IMUL is 80186+).
- 80186: `0xC0`/`0xC1`/`0x69`/`0x6B` wired to the real Wave 4.5b.2 handlers (not `Op186Placeholder`).
- 80286: handlers persist (NOT 80186-specific).

## Wave 4.5b — String + I/O families (LANDED 2026-05-18)

The String (`InstructionsString.cs` — MOVS/CMPS/SCAS/LODS/STOS) and I/O
(`InstructionsIo.cs` — IN/OUT byte+word, imm8+DX) handler bodies were
already re-ported in Wave 4.5b.1; Wave 4.5b adds the **80186+ block-I/O
opcodes 0x6C-0x6F** (INSB/INSW/OUTSB/OUTSW) and wires them in the
`DispatchTable` only when `CpuLevel >= Intel80186`. The handlers reuse
the existing `Step8` / `Step16` / `ResolveSourceSegment` helpers and
the `RepPrefix` loop pattern from MOVS / STOS. INS writes to ES (cannot
be overridden); OUTS reads from DS (segment-overridable).

Perf gate (Release tight-NOP): **101.9 M instr/sec** (vs 85.2 M Wave
4.5b.1 baseline, +19.6%).

Six new `DispatchTablePerCpuLevelTests` lock the filter:
- 8088: 0x6C..0x6F == 0x70 Jcc-alias handler (silicon-accurate).
- 80186: 0x6C = `OpIns_6C_Byte`, 0x6D = `OpIns_6D_Word`, 0x6E = `OpOuts_6E_Byte`, 0x6F = `OpOuts_6F_Word`.
- 80286: handlers persist (NOT 80186-specific).

## Wave 4.5b.1 — Per-instance dispatch tables (LANDED 2026-05-18)

`DispatchTable` refactored from static-shared to per-`Cpu8086`-instance,
populated for the requested `CpuLevel` at construction time. The hot path
now does `_table.Primary[opcode](ref state)` — one extra indirection vs
the previous shared-static load, but the JIT folds the field load into
the array addressing-mode so the perf gate actually IMPROVED:
**85.2 M instr/sec** Release (vs 46.5 M Release baseline — +83%).

Per-CpuLevel filtering wired:
- `0x60..0x6F` — 8088 Jcc aliases / 80186+ PUSHA/POPA/BOUND/PUSH-imm/IMUL-imm/INSB/INSW/OUTSB/OUTSW (placeholders).
- `0xC0/0xC1` — 8088 RETN aliases / 80186+ shift-by-imm8 (placeholders).
- `0xC8/0xC9` — 8088 RETF aliases / 80186+ ENTER/LEAVE (placeholders).
- `Primary[0x0F]` — only wired to `OpTwoByteEscape` for 80286+.
- `Secondary[0xA2]` (CPUID) — only populated for 80486+ (placeholder).
- `Secondary[0xC8..0xCF]` (BSWAP r32) — only populated for 80486+ (placeholders).

New tests: `tests/DispatchTablePerCpuLevelTests.cs` (17 cases) verify the
filter populates each slot for the correct CpuLevel set.

Wave 4.5b.2+ now ports the real handlers behind the `Op186Placeholder` /
`Op486Placeholder` slots, one family per agent session.

## Wave 4.5a — Framework expansion (LANDED 2026-05-18)

Sequence of commits delivered:
- 4.5a.1 — `CpuLevel` enum: Intel8086 / Intel8088 / Intel80186 / Intel80286 / Intel80386 / Intel80486 (monotonic ordering for >= comparisons).
- 4.5a.2 — `CpuState8086` extended via `[StructLayout(LayoutKind.Explicit)]`: EAX/EBX/ECX/EDX/ESI/EDI/EBP/ESP/EIP/EFLAGS overlap 16-bit fields at same byte offsets; FS/GS segment registers added; OperandSize/AddressSize fields added for prefix toggle state. Zero behavioural change on 8086 paths (347 tests pass).
- 4.5a.3 — `Decode/ModRm.cs`: SIB byte + 32-bit addressing modes wired (gated by `CpuState8086.AddressSize`); 10 new tests covering plain register EA, [disp32], [EBP+disp8], SIB plain / scaled / suppressed-base / SS-default cases.
- 4.5a.4 — 0x66 / 0x67 prefix loop in Cpu8086.ExecuteOne + Cpu8086Decoder.
- 4.5a.5 — Secondary[256] dispatch table + OpTwoByteEscape dispatcher (not yet wired to Primary[0x0F] — Wave 4.5b decision).
- 4.5a.6 — MemoryAccess.FetchDword / ReadDword / WriteDword (32-bit, byte-decomposed for translator-correctness).
- 4.5a.7 — Cpu8086Decoder 0x0F case fetches second byte (length-correct stub for Wave 4.5b mnemonic population).

Perf gate after Wave 4.5a: 46.5 M instr/sec (well above 1 M floor; tight-NOP scaffold).

## Wave 4.5b — TODO (current state 2026-05-18)

### Landed

1. ✅ **Per-CpuLevel dispatch tables** — Wave 4.5b.1, per-instance `DispatchTable` populated for the requested `CpuLevel` at construction.
2. ✅ **Re-ported handlers preserving CpuLevel branches** — Wave 4.5b / 4.5b.1 / 4.5b.2.
3. ✅ **80186+ handler files** — PUSHA/POPA (0x60/0x61), BOUND (0x62), PUSH-imm (0x68/0x6A), three-operand IMUL (0x69/0x6B), INSB/INSW/OUTSB/OUTSW (0x6C-0x6F), shift-by-imm8 (0xC0/0xC1), ENTER (0xC8), LEAVE (0xC9). All wired with CpuLevel guards.
4. ✅ **0x0F escape population** — `DispatchTable.cs`: Secondary[0x00] = Group 6 (SLDT/STR/LLDT/LTR/VERR/VERW, 80286+); Secondary[0xA2] = CPUID (80486+); Secondary[0xC8..0xCF] = BSWAP r32 (80486+). `OpTwoByteEscape` dispatcher in place.
9. ✅ **CPUID feature bits** — `InstructionsX486.OpCpuid_0FA2` returns 486DX vendor ID ("GenuineIntel") + version/feature flags (FPU bit). Function 0 + 1 + default return wired.

### Remaining

#### Landed 2026-05-18 — Wave 4.5b items 5+6 (mostly)

5a. ✅ **Disassembler 32-bit register names** — `Reg16` operand slots render as `EAX`/`EBX`/.../`EDI` when `OperandSizeOverride` is set; ModR/M register-direct slots (`mod==3`) likewise. `Reg32` enum kind added for explicit 32-bit register operands. Validated by 57/57 disassembler tests passing + 448/448 full Intelx86 test suite.

6. ✅ **Decoder Imm32 field** — `DecodedInstruction8086.Imm` widened from `ushort` to `uint`. When `0x66` operand-size override is observed and the opcode produced an `Imm16` / `Rel16` / `Moffs16` slot, the post-decode pass in `Cpu8086Decoder.Decode` reads two more bytes and promotes the operand kind to `Imm32` / `Rel32` / `Moffs32` via `WithImm32`. Disassembler emits `0xNNNNNNNN` 8-digit literals via new `AppendHexDword` helper.

Also exposed on the decoded struct: `OperandSizeOverride` + `AddressSizeOverride` booleans (formerly observed but discarded by the prefix loop). `WithPrefixOverrides` helper attaches them after `DecodeOpcode` returns.

#### Parked — pick up when a target machine actually needs them

7. **ProtectedModeSegmenter : IAddressTranslator** — plug-in that walks GDT/LDT, enforces ring-level + access-rights checks. Real-mode `RealModeSegmenter` already in place via the existing IAddressTranslator seam. **BIG architectural task; multiple sessions.** Blocked on: any in-queue Machines.* that targets 80286+ protected mode (currently none).

8. **Cycle timing — "good-enough" table-driven model.**
   AUTHORITATIVE doc: `docs/cycle-timing-good-enough.md`. **DECISION 2026-06-25:
   cycle-EXACT (BIU + prefetch queue) is DROPPED / PARKED** (docs
   `cycle-accurate-design.md` + `cycle-accurate-implementation.md` kept for
   reference) — the user chose the good-enough model to keep hot-path overhead
   minimal. We do NOT pursue per-cycle `CYCL` conformance.

   Model = published table-driven approach: per-CPU **named timing-slot tables** (5 profiles — 8086,
   8088, 80186, 80286, 80386; **8086 ≠ 8088** — 8088's 8-bit bus adds a 16-bit-
   memory-access penalty) + **register/memory form** selection (mod==3) + **EA
   cost** computed in `ModRm.Decode` into `CpuState8086.EaCycles` + runtime
   adjustment in the ~15 variable-cost handlers (shift-by-CL, REP string, Jcc
   taken/not, MUL/DIV). NOT a flat per-opcode scalar; NOT attribute-driven
   (dispatch is explicit assignment, no reflection) — a **sibling data table**
   filled like `Primary[]`. `ExecuteOne` returns the computed total via
   `AccountInstruction` so a machine scheduler can tick devices; unwired opcodes
   fall back to a `DefaultCycles` constant for incremental rollout.

   Validation: reuse Step-0 `MooCycleReadout` — compare computed total vs the
   captured **minimum/full-queue baseline** within a documented tolerance
   ("good enough" does NOT match the captured spread; opcode `01` has 22
   distinct totals). 717-test gate (no cycle asserts) must stay green.

   **Progress (2026-06-25):**
    - Step 0 DONE — `MooReader`/`MooModels` parse the `CYCL` chunk (`MooCycle` +
      per-CPU bus-status/queue-op decode); `MooCycleReadout` reads per-opcode
      cycle distributions (build clean; verified on 80286 set). Now repurposed
      as the good-enough validation oracle.
    - Foundation DONE (2026-06-25): `src/CycleTiming/CycleTables.cs` (`CycleSlot`
      enum + verified published 8086 instruction/EA timing data;
      `For`/`EaFor(level)` — 186/286/386 alias 8086 pending per-level ports),
      `src/CycleTiming/Timing.cs` (`Add`/`AddMem`/`AddRaw`), `CpuState8086.EaCycles`
      (0x83) + `Cycles` repurposed as accumulator, `DispatchTable.Timing`/`Ea`,
      `ModRm.Decode16` sets `EaCycles`, `ExecuteOne` resets + returns the total
      (+override surcharge) with `DefaultCycles=1` fallback. NOP wired as the
      first proof (returns 2 = NOP timing slot). Build clean 0 warnings; 717/717
      green. NB: the i8088 shares the i8086 table (8-bit-bus penalty is bus-
      width, not table) — recorded.
    - CENTRALIZED (2026-06-25): timing is applied in ONE place in `ExecuteOne`
      from a level-independent `opcode → {regSlot,memSlot}` map
      (`CycleTables.OpSlotReg/OpSlotMem`), NOT per-handler. Handlers carry no
      timing code. `ExecuteOne` picks reg/mem form from `s.EaCycles>0`, adds
      `Timing[slot] + EA + override`. Starter map filled (ALU strips, MOV r/m +
      imm, INC/DEC/PUSH/POP r16, XCHG AX,r16, NOP); groups + 0x0F escape left
      `Unmapped` → DefaultCycles. `Timing.AddRaw` reserved for the ~30 runtime-
      variable opcodes (branches taken/not, shift-by-CL, REP). Build clean;
      717/717 green.
    - CENTRAL MAP + GROUP SUB-MAP DONE (2026-06-25): flat map extended (ALU
      strips, MOV r/m + imm + moffs + sreg, TEST, XCHG, LEA, string singles,
      PUSH/POP seg, flag ops, adjusts, CBW/CWD, PUSHF/POPF, direct jmp/call/ret,
      Jcc not-taken base, port I/O, shift-by-1, FE byte inc/dec, LDS/LES). Group
      sub-map (`OpGroup`+`GroupSlotReg/Mem`, keyed on stashed `s.ModRmReg`@0x8E)
      for Group1(0x80-83), Group3(0xF6/F7), Group5(0xFF). `ExecuteOne` central
      block picks group vs flat. 7 new `CycleTimingTests` validate end-to-end
      (NOP=2, ADD r,r=3, ADD r,[BX]=14, MOV r,imm16=4, INC r=2, MUL r8=70 via
      group, seg-override +2). Build clean; 724/724 green.
    - PER-CPU TABLES DONE (2026-06-25): all 5 profiles ported —
      `I8086` (=8088), `I80186`, `I80286` (+ near-free `Ea286` EA model),
      `I80386` (= 286-seeded APPROXIMATION, flagged; 80486 shares it).
      `For`/`EaFor(level)` switch on `CpuLevel`. FIXED a real bug: form
      selection now uses an explicit `s.MemoryOperand` flag set by the decoder,
      NOT `EaCycles>0` — the 286 EA cost is legitimately 0 so the old inference
      mis-selected the register form. 3 new per-CPU tests
      (ADD r,r 8086=3/286=2; ADD r,[BX] 8086=14/286=7; MUL r8 8086=70/186=26/
      286=13). 727/727 green. All "MAME" references scrubbed from code + shipping
      docs per user instruction.
    - ACCURACY REPORT + SAFE WIRING (2026-06-25): `docs/cycle-accuracy-286-report.md`
      (fixture `MooCycleAccuracy286`) measured the good-enough model vs the
      dbalsom 286 CYCL totals: 0.10% exact, mean Δ −16.2 (we under-count). KEY
      FINDING: ~8–9 cyc/instruction of that is a UNIFORM FLOOR = the empty-queue
      prefetch fill the dbalsom captures include and the table model has no way
      to express (our EU numbers are correct for steady-state; the captures
      measure empty-queue-start). Initially thought the floor needed a full BIU;
      a CHEAP per-instruction approximation (`PrefetchBase + codeBytes*PerByte`,
      see the entry above) disproved that — it closed most of the gap with ~3
      ALU ops and no BIU. Also wired the 11 safe level-consistent unwired
      opcodes (HLT, WAIT, AAM, AAD, TEST imm A8/A9, POP r/m 8F, LOOP/LOOPE/LOOPNE
      E0-E2, JCXZ E3); 727/727 green.
      STILL UNWIRED (need a level-aware 80186+ overlay because they ALIAS other
      instructions on 8086): C0/C1 shift-imm, C8 ENTER, C9 LEAVE, 60 PUSHA,
      61 POPA, 62 BOUND, 68/6A PUSH-imm, 69/6B IMUL-imm, 6C-6F INS/OUTS. Plus
      INT/INTO (CC-CE — need exception-cost composition) and REP per-iteration
      deltas. (These are Unmapped→DefaultCycles, so they get NO floor either —
      wiring them will improve the remaining −4.6 mean.)
    - 80186+ OVERLAY + UNIVERSAL FLOOR + 386 FIXTURE (2026-06-25): extended
      `CycleSlot` with the 80186+ slots (INS/OUTS/PUSHA/POPA/PUSH-imm/IMUL-imm/
      ENTER/LEAVE/BOUND) + their I80186/I80286 values (I8086 padded 0). Opcode→
      slot map is now PER-LEVEL on `DispatchTable` (`OpReg`/`OpMem` via
      `BuildOpSlotMap(form,level)` + `ApplyLevelOverlay`) because 0x60-0x6F and
      0xC0/C1/C8/C9 alias different instructions on 8086 (Jcc/RET) vs 80186+.
      Prefetch floor now ALSO applies to unmapped opcodes (+ `DefaultEuCycles=3`)
      so every instruction is believable (helps 386 `0F` opcodes). Refactored the
      accuracy fixture into `MooCycleAccuracyBase` + `MooCycleAccuracy286`/`386`
      subclasses (386 loads the 32-bit RG32 register layout). Tuned 386 floor
      (base 15/perByte 2). RESULTS (capped samples): 286 exact **25.2%** / ±2
      66.6% / mean|Δ| **5.0**; 386 exact 2.9% / mean Δ −18.8→**−5.7** / |Δ| 13.1.
      727/727 green. 386 variance stays high — its EU table is a 286-seeded
      APPROXIMATION and the `0F` two-byte opcodes are unwired (no verified 386
      per-opcode timing source to wire them); documented as the remaining gap.
    - CORPUS AS A TIMING SOURCE (2026-06-25): the SingleStepTests captures ARE a
      verified per-opcode timing source. Added a "derived EU" column to the
      accuracy report = `min(captured) − floor(3-byte)` — the corpus-implied EU
      per opcode (incl. the 0F two-byte files, which are named `0Fxx`). Finding:
      the universal floor ALREADY brings most 386 0F opcodes to ~±5 (SETcc, Jcc-
      near, MOVZX/MOVSX, SHLD/SHRD, LSS/LFS/LGS all within a few cycles). The big
      remaining 0F outliers the corpus flags: 0FAF IMUL (Δ −18.8, derived EU ~7
      but the multiply makes sil ~45), 0FBC/BD BSF/BSR (Δ −10), BT-group ~−5. The
      bigger 386 gap is the ONE-BYTE 386 table (the 286-seeded approximation) +
      REP — both re-derivable from the same `min(captured)−floor` column. NEXT:
      (a) wire the few high-EU 0F outliers via a second-byte capture + secondary
      slot map; (b) regenerate the 386 (and refine 286) EU values from the
      derived-EU column instead of the approximation.
    - DECISION POINT — the cheap floor gets us to ~25% exact / ±2 67% / mean|Δ| 5
      (good-enough, believable). To match the dbalsom captures EXACTLY, the
      opt-in BIU / prefetch model (parked in `cycle-accurate-*.md`) is still the
      only path. It does not burden the cheap default hot path (Biu==null).
    - NEXT (refinements) — the ~30 runtime-VARIABLE deltas in-handler via
      `Timing.AddRaw`: Jcc/LOOP taken (+JccT−JccNt), shift-by-CL D2/D3
      (+RotBit×count), REP string (+count×per-iter); 8-bit/sign-extended Group1
      (0x80/0x82/0x83) + Group3 0xF7-16bit slot refinement; INT/INTO opcodes;
      LEA EA-suppression (clear EaCycles in LEA handler). Then port the
      80186/80286/80386 timing arrays into `CycleTables` (currently alias 8086).
      Validate against Step-0 `MooCycleReadout` baseline where meaningful.

#### Meta — audit before further investment

9. **Audit the wider Machines.* queue** before starting item 7 or 8. Walk `src/PORT-STATUS.md` + every `Nuget/RetroCore.Machines.*/TODO.md` that lists a target CPU in the x86 family. Confirm whether 80286+ protected mode or cycle-accurate timing is on anyone's roadmap. **If no machine needs them, items 7 and 8 remain parked indefinitely.** Items 5+6 stay valuable for 80386+ debugger UI even without a consumer machine.

## Phase B — Instruction-set gap-fill (NEW BACKLOG 2026-05-18)

The Phase A audit at `docs/instruction-set-audit-2026-05-18.md` produced the
authoritative gap table. **Key finding**: the legacy `Emulated.HW/Intel/CPU/IX86`
also never implemented 80386+ — so this is **new development**, not a port. The
audit doc covers ~55 instruction slots needing implementation across 80286 / 80386 / 80486.

### Gap summary

| CpuLevel | Status | Slots missing |
|---|---|---|
| Intel8086 / 8088 | ✅ 100% | 0 |
| Intel80186 / 80188 | ✅ 100% | 0 |
| Intel80286 | ⚠️ ~25% wired | ~18 (Group 7 SGDT/SIDT/LGDT/LIDT/SMSW/LMSW, LAR, LSL, CLTS, ARPL, LOADALL286) |
| Intel80386 | ❌ 0% wired | ~50 (MOVZX/MOVSX, SETcc, Jcc-near, SHLD/SHRD, BT family, BSF/BSR, FS/GS, LFS/LGS/LSS, MOV-CR/DR/TR, two-operand IMUL, LOADALL386, ICEBP) |
| Intel80486 | ⚠️ ~29% wired | 5 (XADD, CMPXCHG, INVD, WBINVD, INVLPG) |

### Phase B progress log (2026-05-18)

| Sub-phase | Commit | Families landed |
|---|---|---|
| B-1 | `4b9684df7` | MOVZX, MOVSX, SETcc, Jcc-near (4 families, 386) |
| B-2 | `6b25cb937` | 0x0F escape disasm (renders B-1 + retroactive CPUID/BSWAP/Group 6) |
| B-3 | `18123f667` | BT/BTS/BTR/BTC/Group 8, BSF, BSR, SHLD, SHRD (8 families, 386) |
| B-4 | `c2fba20e9` | Two-operand IMUL (1 family, 386). Bundled with unrelated Debugger.Symbols files due to a staging slip. |
| B-5 | `35a4417ca` | Group 7 SGDT/SIDT/LGDT/LIDT/SMSW/LMSW (6 families, 286 — real-mode stubs) |
| B-6 | `4c3a5c1a1` | XADD, CMPXCHG (2 families, 486 — locking primitives) |
| B-7 | `34dba0196` | INVD, WBINVD, INVLPG (3 families, 486). **80486 ISA complete after this** |
| B-8 | `fb48aea9e` ⚠️ | PUSH/POP FS, PUSH/POP GS, LFS, LGS, LSS (7 families, 386). **The B-8 code landed inside commit `fb48aea9e` whose title reads "Chips.Zilog: Z8530 SCC chip-browser metadata + debug-safe PeekByte" — another agent ran `git commit` while my B-8 changes were staged and bundled them in. The B-8 changes are listed in the commit's file stat.** |

### Phase B fill order (top-down by real-world compiler/OS frequency)

1. **MOVZX / MOVSX** (`0x0F 0xB6/B7/BE/BF`) — 80386 — every C compiler emits these
2. **SETcc** (`0x0F 0x90..9F`) — 80386 — boolean expression materialisation
3. **Jcc near rel16/32** (`0x0F 0x80..8F`) — 80386 — long-distance branches
4. **SHLD / SHRD** (`0x0F 0xA4/A5/AC/AD`) — 80386 — 64-bit shifts on 32-bit ints
5. **BT / BTS / BTR / BTC + Group 8** (`0x0F 0xA3/AB/B3/BB and 0x0F 0xBA`) — 80386 — bitmap / locks
6. **BSF / BSR** (`0x0F 0xBC/BD`) — 80386 — bit-scan for allocators
7. **PUSH/POP FS, PUSH/POP GS, LFS/LGS/LSS** (`0x0F 0xA0/A1/A8/A9/B2/B4/B5`) — 80386 — segmented OS code
8. **MOV r, CR/DR/TR** (`0x0F 0x20..0x26`) — 80386 — protected-mode init
9. **Group 7 SGDT/SIDT/LGDT/LIDT/SMSW/LMSW** (`0x0F 0x01`) — 80286 — protected-mode boot
10. **LAR / LSL** (`0x0F 0x02/03`) — 80286 — protected-mode segment ops
11. **CLTS** (`0x0F 0x06`) — 80286 — FPU/task-switch glue
12. **ARPL** (`0x63`) — 80286 — kernel-only
13. **80486 XADD / CMPXCHG** (`0x0F 0xC0/C1/B0/B1`) — locking primitives
14. **INVD / WBINVD / INVLPG** — 80486 — cache/TLB management
15. **80386 two-operand IMUL** (`0x0F 0xAF`)
16. **ICEBP** (`0xF1`) — 80386+ debugger trap
17. **LOADALL286 / LOADALL386** (`0x0F 0x05 / 0x07`) — single-use OS exotica

See `docs/instruction-set-audit-2026-05-18.md` for per-opcode detail tables.

### Phase C — Protected mode (in progress)

Wave 4.5b item 7 — `ProtectedModeSegmenter : IAddressTranslator`. GDT/LDT
walking, ring-level checks, access-rights enforcement. Plugs into the existing
`IAddressTranslator` seam that already hosts `RealModeSegmenter`. Real mode is
already in place; this is the unbuilt half. Big architectural task; multiple
sessions. Should NOT start until Phase B instruction-set is at least 80%
complete on 80286 (instruction set + protected mode are intertwined — many
80286 instructions ONLY do useful work in protected mode).

#### Phase C progress log

| Sub-phase | Commit | Scope landed |
|---|---|---|
| C-1 | `e258c861e` | `CpuState8086` storage fields for CR0/CR2/CR3/CR4, GDTR/IDTR (base+limit), LDTR/TR (selector + Base/Limit/Access shadow), DR0..DR7, per-segment shadow descriptors for CS/DS/ES/SS/FS/GS (Base32+Limit32+Access16 each). Reference-field offsets bumped from 0x60..0x78 to 0x100..0x118 to make room. 6 new tests in `tests/Smoke/ProtectedModeStorageTests.cs` lock the contract and explicit-layout independence (no aliasing collision between new value fields and the existing GPRs / segments / reference slots). Storage-only — no Phase B stub reads or writes these fields. |
| C-2 | `332537c15` | Phase B stubs wired to the C-1 storage: SGDT/SIDT/LGDT/LIDT round-trip GDTR/IDTR; SMSW reads CR0 low-16; LMSW writes low-4 bits of CR0 preserving the upper 28; CLTS clears CR0.TS (bit 3); MOV r,CR / MOV CR,r round-trip CR0/CR2/CR3/CR4 (other CR indices log+discard); MOV r,DR / MOV DR,r round-trip DR0..DR7; LLDT writes LdtrSelector and SLDT reads it back; LTR writes TrSelector when non-null (STR still pinned to legacy placeholder 0x08 — see StrImpl comment for cutover plan). `Cpu8086.Reset()` now sets CR0=0xFFF0 (preserves legacy MSW image used by SMSW + MOV r,CR0 tests) and DR6=0xFFFF0FF0 / DR7=0x00000400 (Intel SDM Vol 3B §17.2.4 silicon reset values). 12 new tests in `tests/Instructions/ProtectedModeStubsTests.cs` lock round-trip semantics; Phase C-1's reset-value tests updated to match. |

| C-3 | `339bcfed9` | `SegmentDescriptor` 8-byte parser (`src/Translation/SegmentDescriptor.cs`) — Base/Limit/Access/Flags extraction per Intel SDM Vol 3A §3.4.5, G-bit page expansion (raw 20-bit limit → 32-bit byte limit when G=1), helper properties for Present/DPL/IsCode/IsData/Readable/Writable/Granular/DefaultIs32Bit, PackAccess/UnpackAccess pair for the CpuState shadow-cache 16-bit Access encoding (low byte = AccessByte, high nibble = Flags). 10 new tests in `tests/Smoke/SegmentDescriptorTests.cs` covering 32-bit code segment, flat 4 GB data segment, available 32-bit TSS (system descriptor), null descriptor, 80286-compatible descriptor, short-buffer rejection, offset overload, and pack/unpack round-trip. |

| C-4 | `1db921595` | `SegmentLoader` central segment-load path (`src/Translation/SegmentLoader.cs`). Real-mode shadow = selector<<4/0xFFFF/0x93 (synthetic descriptor real silicon installs in the hidden register). Protected-mode walk reads 8 bytes from GDTR.Base + (selector & ~7) on TI=0 or LdtrBase + (selector & ~7) on TI=1, then SegmentDescriptor.Parse → shadow Base/Limit/PackAccess. Null selector clears Access (segment becomes not-present for the future segmenter). Out-of-range selector logs + leaves shadow unchanged (no #GP yet — Phase C-7). `Operand.WriteSeg` rewritten to dispatch through SegmentLoader and extended to indices 4 (FS) / 5 (GS). Direct segment writes in 9 call sites (`OpPop_07_Es`, `OpPop_1F_Ds`, `OpPop_0FA1_Fs`, `OpPop_0FA9_Gs`, `OpLfs_0FB4`, `OpLgs_0FB5`, `OpJmp_EA_FarDirect`, `OpCall_9A_FarDirect`, `OpRet_CB_Far`, `OpRet_CA_FarImm16`, `OpIret_CF`, `RaiseInterrupt`, Group-5 far CALL/JMP indirect, `OpLds_C5`, `OpLes_C4`) routed through SegmentLoader. `Cpu8086.Reset()` primes all six segment shadows for the reset selectors (CS=0xFFFF→CsBase=0xFFFF0, others=0). 8 new tests in `tests/Instructions/SegmentLoaderTests.cs`; Phase C-1 `SegmentShadows_DefaultZero_OnReset` test renamed to `SegmentShadows_PrimedToRealModeImage_OnReset` and updated to new contract. |

| C-5 | `96bc509d3` | `ProtectedModeSegmenter : IAddressTranslator` (`src/Translation/ProtectedModeSegmenter.cs`) consuming the Phase C-4 shadow descriptors. Resolves the active shadow by scanning CS/DS/SS/ES/FS/GS for the selector value passed as sideChannel (caller contract inherited from RealModeSegmenter). Applies present check (Access.P bit) and limit check (offset > shadow.Limit), both raising `TranslationFault.ProtectionError` for now; specific SegmentLimit / SegmentNotPresent enum values can be added in Phase C-7 when #GP delivery wants the distinction. Linear address = shadow.Base + offset; CR0.PG page walk is deferred to C-5b with a one-shot log warning. PE-flip dispatched via new `Cpu8086.OnCr0Changed()` invoked from `MOV CR0, r32` and `LMSW`; swaps `cpu.Translator` between the two built-in segmenters while leaving any third-party translator installed via `AttachTranslator` alone. `CpuState8086.OwningCpu` back-reference added at offset 0x120 so handlers can reach `OnCr0Changed` from `ref CpuState` paths. MemoryAccess (FetchInstruction / FetchInstructionAt / ReadByte / WriteByte / ReadWord / WriteWord) gate widened from `Translator + PhysicalBus` to `Translator + (PhysicalBus or PE=1)` so PE=1 always routes through the segmenter even on CPU-only tests; post-translation read/write falls back to cpu.Bus when PhysicalBus is null. 8 new tests in `tests/Instructions/ProtectedModeSegmenterTests.cs` covering PE flip on MOV CR0 / LMSW, PE clear swap-back, shadow-base lookup, limit fault, not-present fault, end-to-end ReadByte routing, and real-mode flat-bus shortcut preservation. Phase C-2 `MakeCpu386` in `ProtectedModeStubsTests.cs` updated to prime shadows via SegmentLoader so the `MovCr0_RoundTripsThroughCpuState` test continues to fetch correctly after the mid-test PE flip. |

| C-5b | `403fe4f13` | 32-bit page-table walk on `CR0.PG = 1`. PDE/PTE format per Intel SDM Vol 3A §4.3 — 10-bit dir index, 10-bit table index, 12-bit page offset, 4-byte entries with P/RW/US/A/D/PFN. CR2 set to faulting linear on PageFault. PTE.A set on every translation; PTE.D set on writes. `CR0.WP` (bit 16) gates the read-only write fault: WP=1 enforces, WP=0 allows supervisor writes (pre-80486 default). 1-entry software TLB caches the last (vpage → pframe + W + U) tuple; flushed on CR3 reload via new `Cpu8086.OnCr3Changed` (wired into MOV CR3 handler) and per-VA via INVLPG which now resolves the operand's linear address (through the active segment shadow if PE=1, else `seg<<4`) and calls `Cpu8086.InvalidatePage`. 12 new tests in `tests/Instructions/PageWalkTests.cs` covering happy path translation, A/D bit updates, PDE-not-present + PTE-not-present faults with CR2, write-to-read-only with/without WP, TLB caching (corrupting tables after first access still resolves via TLB), CR3-reload flush, INVLPG matching VA flush, INVLPG non-matching VA preserves cache. |

| C-6 | `ef9a4d7fd` | Real descriptor-aware LAR / LSL / VERR / VERW / ARPL / STR. New `DescriptorReader.TryRead` helper (`src/Translation/DescriptorReader.cs`) walks GDT or LDT (selector.TI bit) read-only and parses 8 bytes via `SegmentDescriptor.Parse`. LAR returns the access byte in bits 8..15 of dst, ZF=1 on success. LSL returns the G-bit-expanded limit, ZF=1 on success. VERR ZF=1 iff descriptor is present AND (data segment OR readable code segment). VERW ZF=1 iff present writable data segment. Both fall back to legacy ZF=non-null-selector in real mode (PE=0) since real silicon raises #UD there and we don't have #UD delivery yet. ARPL works in both modes (purely RPL bit math): if dst.RPL < src.RPL, raise dst.RPL to src.RPL and ZF=1; else ZF=0. STR returns cpu.TrSelector (legacy 0x08 placeholder dropped; System80286Tests.OpStr test updated to round-trip via LTR). 13 new tests in `tests/Instructions/DescriptorAccessTests.cs` covering LAR/LSL with present + not-present + null selectors, VERR code+data+not-present, VERW data+code, ARPL raise + no-raise, STR after LTR round-trip. |

| C-7 | `de5483544` | Protected-mode interrupt delivery via the IDT. `RaiseInterrupt(ref cpu, vector, errorCode, hasErrorCode)` overload added; existing single-arg overload remains for INT 3 / INT imm8 / INTO / DIV-error call sites. PE=1 path reads the 8-byte gate descriptor at `IdtrBase + vec*8`, validates Present (access bit 7) + gate type (16-bit interrupt 0x6, 32-bit interrupt 0xE, 16-bit trap 0x7, 32-bit trap 0xF; task gates and call gates not yet wired and fall back to log+continue), pushes FLAGS / CS / IP + optional error code, then routes the gate's target CS through `SegmentLoader.Load` so the CS shadow is correctly populated for the handler. Interrupt gates clear IF (mask further maskable interrupts); trap gates preserve IF; both clear TF. CPL transition and SS:ESP switch on inter-privilege transfer deferred — Phase C-7 v1 assumes CPL stays 0. Out-of-range vectors and not-present gates log and leave CPU state intact rather than raising recursive #GP / #DF — recursive fault delivery is a v2 scope item. Real-mode (PE=0) INT path is unchanged. 7 new tests in `tests/Instructions/ProtectedModeInterruptTests.cs` covering interrupt gate (clears IF) + trap gate (preserves IF) + stack frame layout + error-code push + not-present gate fallback + IDT-limit range check + real-mode IVT preserved. |

| C-8 | `c3d9f1c3e` | Real fault delivery + CPL guards + double/triple-fault detection. New fault-vector constants (#UD/#DF/#TS/#NP/#SS/#GP/#PF) in `InstructionsInterrupts.cs`. New `RaiseFault(ref cpu, vector, errorCode, hasErrorCode)` helper increments `CpuState.FaultDepth` at offset 0x4B; depth ≥ 2 promotes to #DF; depth ≥ 3 halts the CPU (silicon triple-fault). When IDT is not wired (IdtrLimit==0) RaiseFault logs and returns without incrementing depth so legacy test fixtures still pass. IRET decrements FaultDepth. SegmentLoader out-of-range → `#GP(selector & ~3)` (`#SS(selector)` if SS write); null CS/SS in PE → `#GP(0)`. Translator-fault → exception bridge in MemoryAccess.RaiseDataFault / RaiseInstructionFault: PageFault → `#PF(err)` (bit 0 P/protection, bit 1 W/R, bit 2 U/S, bit 4 I/D for fetch); other → `#GP(0)`. LMSW now enforces "PE bit cannot be cleared" (bit 0 is OR'd with old value, other low 3 bits replaced as before). New `RaiseGpIfCplNonZero` helper in InstructionsSystem.cs gates LGDT/LIDT/LLDT/LTR/CLTS/MOV-CR (0x20/0x22)/MOV-DR (0x21/0x23)/INVLPG against `(cpu.CS & 3) != 0` in PE mode — raises `#GP(0)`. 10 new tests in `tests/Instructions/FaultDeliveryTests.cs` covering LMSW-cannot-clear-PE, CPL!=0 LGDT/CLTS, SegmentLoader fault paths (out-of-range, null CS, null DS is legal), page-fault delivery, double-fault promotion, triple-fault halt, IRET fault-depth decrement. Phase C-4 `Load_ProtectedMode_OutOfRangeSelector_KeepsShadowUnchanged` test updated for silicon-correct "fault aborts load entirely" semantics. |

| C-9  | `417ecee67` | Inter-privilege CPL transitions on PM INT delivery. New `RaiseSoftwareInterrupt` overload distinguishes software INT (DPL check enforced) from hardware/fault entries (DPL bypass). When the target CS descriptor's DPL is lower (more privileged) than CPL, the delivery path reads SS<n>:SP<n> from the TSS at `TrBase + 2 + n*4` (16-bit TSS form), switches via `SegmentLoader.Load(SS)`, pushes old SS:SP on the new (kernel) stack before the standard FLAGS/CS/IP frame. Same-CPL INT does NOT switch stacks. LTR now walks the GDT via `DescriptorReader.TryRead` and populates `TrBase` / `TrLimit` / `TrAccess` so the inter-privilege transfer can read the TSS. 7 new tests in `tests/Instructions/CplTransitionTests.cs` covering DPL fail/pass on software INT, fault bypass, SS:SP switch values, old-frame push, same-level no-switch, LTR populating TR shadow. |
| C-10 | `417ecee67` | 32-bit gate push width. Gate type bit 3 distinguishes 16-bit (0x6/0x7) from 32-bit (0xE/0xF). 32-bit gates push 4-byte EFLAGS/CS/EIP frames (CS as dword with high-16 zero per silicon); 16-bit gates push 2-byte frames (the original Phase C-7 width). EIP is loaded from the full 32-bit `offHi:offLo` combination so 32-bit gates can target the full 4 GB linear range. New `PushDword`/`PopDword` helpers in `InstructionsStack.cs`. Existing Phase C-7/C-8/C-9 test setups updated from `access:0x8E/0x8F/0xEE` (32-bit gates) to `access:0x86/0x87/0xE6` (16-bit gates) — preserving the original 2-byte push assertions. 2 new tests in `tests/Instructions/Gate32PushTests.cs` cover 32-bit gate full-EIP load and 12-byte dword frame. |

#### Phase C remaining (rough order)

Phase C v2 is COMPLETE — all original stretch items have landed. The Intel x86 protected-mode CPU package now supports every architectural feature in scope for protected-mode targets: descriptor-walking segmentation, paging with PSE / PGE / TLB, fault delivery with #DF detection, CPL transitions and conforming segments, 16- and 32-bit interrupt/trap/call/task gates, full 32-bit IRET, and hardware task switching. The only remaining v1 v2 deferral is the 16-bit TSS form (descriptor type 0x1/0x3) inside C-16's task switch implementation; add when a target machine actually needs it.

| C-11 / C-12 | `53a5b6a10` | 32-bit IRET dword pop + CPL restore. IRET width keyed off CS.D bit (Phase C-3 stored in CsAccess high-byte bit 2); 32-bit IRET pops 3 dwords (EIP/CS-as-dword/EFLAGS), 16-bit pops 3 words. When popped CS RPL > current CPL the handler is returning to a less-privileged ring: additionally pop ESP/SS (or SP/SS as words) from the same frame and switch SS via SegmentLoader. Same-CPL IRET leaves SS:SP untouched. 5 new tests in `tests/Instructions/IretProtectedModeTests.cs` covering 32-bit/16-bit width, CPL restore on both widths, same-CPL no-pop. |
| C-13 | `abdf432a7` | Conforming code segments. New `SegmentDescriptor.IsConforming` probe (true only for code segments with type bit 2 set). INT delivery into a conforming target with DPL ≤ CPL preserves caller's CPL (no TSS stack switch, no privilege change); loaded CS RPL OR'd with caller's CPL so the visible CS reflects the preserved privilege. Non-conforming targets keep the C-9 CPL-drop behaviour. 5 new tests in `tests/Instructions/ConformingSegmentTests.cs`. |
| C-14 | `feb96876e` | Call gates (16-bit type 0x4 + 32-bit type 0xC). New `Translation/CallGate.cs` (≈250 LOC). Width keyed off gate type bit 3. Privilege: gate.DPL ≥ max(CPL, RPL) else #GP; target.DPL ≤ CPL else #GP; conforming target preserves CPL per C-13. CPL drop reads SS:SP from TSS, switches via SegmentLoader, pushes old SS/(E)SP, copies `paramCount` items (words or dwords) from the caller stack physical address (oldSsBase + oldEsp + i*size), then pushes return CS:(E)IP. Same-CPL just pushes return CS:(E)IP. OpCall_9A_FarDirect and Group5_CallJmp reg=3 call `CallGate.TryDispatch` first; on false (non-gate) they fall through to the legacy push/load path. 5 new tests in `tests/Instructions/CallGateTests.cs`. |
| C-16 | `715f8281d` | Hardware task switching (32-bit TSS, type 0x9/0xB). New `Translation/TaskSwitch.cs` implements full Intel SDM Vol 3A §7.3 save/load state machine. Triggers: far CALL (0x9A + Group5 reg=3 indirect), far JMP (0xEA + Group5 reg=5 indirect), INT via IDT task gate (type 0x5), IRET when EFLAGS.NT=1. CALL writes prev-link + sets new busy + sets NT; JMP clears old busy + no NT; IRET-NT clears NT/busy and loads linked task. CR0.TS set on every switch. CALL to busy TSS / 16-bit TSS / non-TSS raises #GP. OpIret_CF gains a short-circuit guard so the C-11/C-12 pop path stays byte-for-byte identical when NT=0. 9 new tests in `tests/Instructions/TaskSwitchTests.cs`. |
| C-15 | `4a69995c3` | TLB superpages + global pages. CR4.PSE (bit 4) + PDE.PS (bit 7) → 4 MB superpage short-circuits PTE walk (`phys = (PDE & 0xFFC00000) | (linear & 0x3FFFFF)`); honours CR0.WP R/W check and sets PDE.D on write. CR4.PGE (bit 7) + PTE.G (bit 8) or 4MB-PDE.G (bit 9) tags TLB entry global; `FlushScope.NonGlobal` preserves global entries. TLB extended with `_tlbPageMask` (0xFFF / 0x3FFFFF) and `_tlbGlobal` flag. 6 new tests in `tests/Instructions/PageWalkPsePgeTests.cs`. |

The original Phase 6 RCA loop for 8086 SST conformance is **COMPLETE** — 100 % on every byte-arithmetic and control opcode, 100 % with parity mask on MUL/IMUL, thresholds met on DIV/IDIV. No regression risk for Wave 4.5b items 1-4 + 9 (they didn't touch arithmetic).

## Phase 6c — pending RCA queue — SUPERSEDED 2026-05-18

The Phase 6c list below predates the SST/8088 conformance run that confirmed all seven items are either resolved (1-6) or are correct-behavior legacy-parity tolerance (7, the DIV/IDIV undefined-flag divergences). See § *What we know* above for the full SST coverage table.

1. ✅ 8088 alias opcodes (60-6F, C0/C1, C8/C9) — wired in Wave 4.5b
2. ✅ Logical-op AF bit — confirmed by 100 % pass on AND/OR/XOR/TEST opcodes
3. ✅ Segment-override on r/m write target — confirmed by 100 % pass across all r/m write paths
4. ✅ BCD: DAA/DAS/AAA/AAS/AAM/AAD/SALC — 100 % pass with parity mask (OF / SF / ZF / PF / CF / AF undefined bits ignored, defined bits all match)
5. ✅ INC/DEC byte AF — confirmed by 100 % pass on FE.0 / FE.1 / 4x INC/DEC opcodes
6. ✅ Shift/rotate AF semantics — confirmed by 100 % pass on D0-D3 with parity mask (AF marked undefined per spec when count > 0)
7. Threshold-accepted (not a fix-needed item): MUL/IMUL/DIV/IDIV undefined-flag-bit divergences from the AMD D8088 silicon captured by SST. Legacy parity reached via the ignore-rule + threshold mechanism (see § *Officially-undefined flag conformance backlog*).

**Status:** **Scaffolded** (2026-05-17) — Option-E shape, dual-surface registers, perf gate green, SingleStepTests harness wired and marked `[Explicit]`.
**Wave:** 2
**Briefing:** [`src/docs/architecture/intel8086-cpu-port-briefing.md`](src/docs/architecture/intel8086-cpu-port-briefing.md)
**Execution plan (authoritative — agent runs this end-to-end):** [`src/docs/architecture/intel8086-port-execution-plan.md`](src/docs/architecture/intel8086-port-execution-plan.md)
**Port strategy (decided 2026-05-17):** **Option A — port legacy dispatch wholesale.** The scaffold's `OpHandler(ref CpuState)` static-delegate dispatch is architecturally incompatible with the legacy's `InstructionSet` instance methods + pre-decoded `regs.CurrentInstruction.CpuInstruction` + `GetOperand8(Opr1)` operand framework — they cannot be bridged by text transforms. The legacy code is validated against SingleStepTests/8088; correctness wins over scaffold aesthetics. The bulk-port agent will DELETE the scaffold's `DispatchTable.cs`, `MemoryAccess.cs`, `FlagCompute.cs`, `IOAccess.cs`, and `Disassembler/*.cs` where they conflict, then bring forward legacy's `InstructionSet` + `Instruction` + `X86InstructionDecoder` + operand framework + flag helpers wholesale. The 88 instruction files then port mechanically using a 14-transform recipe (namespace rename, `CpuType`→`CpuLevel`, `cpu.regs`→`_cpu._regs`, `bus.ReadMemoryByte`→`Bus.ReadMemory`, drop 80286+ branches, stub debugger helpers, etc.).

## Future performance improvements (after correctness ships)

> **Cross-CPU roadmap (2026-05-18):** the function-pointer-dispatch refactor
> (item 3 below) was measured at **+18.5 % to +22.5 %** per dispatch in a
> head-to-head microbenchmark on .NET 9 / RyuJIT. Findings, per-CPU TODO
> blocks, caveats, and the explicit deferral decision live in
> `E:\Dev\Repos\Ronny\RetroCore\src\docs\architecture\cpu-dispatch-perf-roadmap.md`
> with the benchmark at
> `E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.Intelx86\tests\Perf\DispatchPatternBenchmark.cs`.
> Status: **optional, deferred** — no CPU is currently perf-constrained in
> real machine use. Pick up when needed; the roadmap doc has a
> copy-pasteable per-CPU prompt for a future agent.

The legacy dispatch shape — `Dictionary<byte, Instruction>` lookup + boxed `Instruction.Execute` action delegate per dispatch — is correct but not the fastest possible. **Land correctness first** (target: SingleStepTests pass-rate ≥ legacy's pass-rate against the same suite), THEN optimize:

1. **Array-indexed dispatch table.** Replace `Dictionary<byte, Instruction>` with `Instruction[256]` (and `Instruction[][]` per Group). O(1) lookup, predictable cache, zero hash overhead. Compatible with existing handler shape — just swap the collection type.

2. **Struct `Instruction` instead of class.** Avoids per-dispatch reference-dereferencing pressure. `Instruction` carries `Action Execute`, `byte Cycles`, `Mnemonic`, etc. — all value-typed already except the delegate. Convert to `readonly struct Instruction` with the same fields.

3. **Static-function-pointer dispatch via `delegate*<...>`.** Once handlers are stabilised, replace `Action Execute` with C# function pointers (`delegate*<ref CpuState8086, void>`). Removes the boxed delegate's virtual call. Requires `unsafe` context for the table, but the call site stays the same. Measure first — JIT may already devirtualise on a sealed `InstructionSet` with `[MethodImpl(AggressiveInlining)]`.

4. **Fused decode-and-dispatch for the hot path.** Legacy splits `FetchInstruction()` (populates `regs.CurrentInstruction.CpuInstruction`) from `Execute()` (consumes it). The handler then reads back `Opr1`/`Opr2`/`DataSize` from that structure. For straight-line code (no branches), the two phases can be fused: a single pass that decodes operands inline and immediately consumes them, eliminating the round-trip through `regs.CurrentInstruction`. Keep the structured form for debugger / disassembler.

5. **Devirtualise the operand-framework switch.** `GetOperand8(OperandType)` is currently a 50-case switch evaluated per operand access. The two most common cases (`R8`, `RM8`) account for the vast majority of dispatches. A two-level approach — fast inline path for `R8`/`RM8`, fall-through to the switch for everything else — can shave 1-2 ns per access. Profile before applying.

6. **Pack `CpuState8086` for cache locality.** The dual-surface pattern (struct field on Registers + `[Register]` property wrappers) gave the 8080 port a **+66% throughput** boost in Release builds (per memory `nuget_dual_surface_registers.md`). Verify the 8086 port's `Intel8086Registers` follows this pattern with all hot fields packed into a single contiguous struct, no scattered auto-property backing fields.

7. **Branch-free flag computation on hot paths.** Legacy `SetArithmeticFlags8/16` likely uses branches per flag. Musashi-style branch-free flag computation (bit-position encoding so testing is `(flag & 0x80) != 0`) is described in `retrocore-csharp` §10. The scaffold's `FlagCompute.cs` already implemented this for 8086 — if it's being deleted, port its branch-free helpers back over the legacy's branch-based ones as a focused optimization commit AFTER correctness is verified.

8. **Cycle-accurate vs Fast-mode split.** Ship `.MC68K`-style two-NuGet-package separation: `RetroCore.CPU.Intel8086` (cycle-accurate, conditional compilation `#if CYCLE_ACCURATE`) + `RetroCore.CPU.Intel8086.Fast` (drops cycle counting in the inner loop). For machines that don't need cycle accuracy (most users), Fast mode runs ~10-20% faster.

9. **Hot-path `AggressiveInlining`.** Every helper called per-instruction in the hot path — `MemoryAccess.ReadByte`, `GetOperand8`, `Registers.SetFlag*`, `FlagCompute.*` — annotate with `[MethodImpl(MethodImplOptions.AggressiveInlining)]`. Measure: this alone often gives 10-20% in non-virtual hot paths.

10. **Profile-guided opcode ordering in the table.** If the array-indexed table (item 1) is hot, ensure the most-frequently-executed opcodes (MOV, ADD, JMP variants, JCC, CALL, RET, INT, PUSH/POP) are near each other in opcode space so they share cache lines. The 8086 opcode map is already heavily MOV-dominated near `0x88-0x8F` and `0xB0-0xBF`; the table layout is naturally favourable.

**Order to apply:** 1 → 6 → 9 → 7 → 2 → 3 → 5 → 4 → 10 → 8. Each is independently measurable; commit per change with before/after `perf-history.jsonl` entries.

**Baseline to beat:** the scaffold measured 30.4 M instr/sec on a tight NOP loop (Intel i7-12700, Release). The legacy-shape port should aim to match this within the first three optimization passes. The eventual target is 40-50 M instr/sec — that's 50-66% above the floor and competitive with mature open-source 8086 emulators.

## What landed in the initial scaffold (2026-05-17)

- Package scaffolding (csproj, README, Directory.Build.props, global.json, nuget.config, CHANGELOG)
- `CpuLevel` enum (Intel8086, Intel8088 only)
- `CpuState8086` mutable struct (public fields, cache-locality packing, Option-E `Translator` + `PhysicalBus` from day one)
- `Intel8086Registers : RegistersBase` slow surface — all 16-bit GPRs, 8-bit halves, segments, IP, FLAGS, individual flag bool pass-throughs; `[Register]`-decorated; reflection-discoverable
- `Translation/RealModeSegmenter : IAddressTranslator` — `(seg << 4) + off` masked to 20 bits, never faults
- `MemoryAccess` — three-tier dispatch (Translator+PhysicalBus → flat-bus fallback), fetch+byte+word, 0xFFFF wrap split for word access
- `IOAccess` — ReadIO / WriteIO / ReadIO16 / WriteIO16 wrappers
- `FlagCompute` — branch-free Add8/Add16/Sub8/Sub16/Logical8/Logical16, parity LUT, PackFlags/UnpackFlags with 8086 reserved-bit baseline (0xF002)
- `OpHandler` typed delegate + `DispatchTable` (Primary[256] + Groups[5][8]) — all default to `OpInvalid`, NOP (0x90) wired
- `Cpu8086 : CpuBase` shell with `[CpuDescription(endian=LittleEndian, addressBits=20, ...)]`; constructor installs `RealModeSegmenter`; `ExecuteOne` does prefix loop + primary dispatch; `ExecuteMany` for tight loops
- `Disassembler/Intel8086FetchedInstruction` + `Intel8086Disassembler` stub (every byte → `DB 0xNN` until the full port lands)
- Smoke + segmenter + inheritance tests — 21 passing
- Perf gate — 1 M-instruction tight-NOP loop, 30.4 M instr/sec measured on the porting machine
- SingleStepTests/8088 v2 conformance harness ported into `tests/Functional/SingleStepTests8088Harness.cs`, marked `[Explicit]`; auto-discovers the data set at `Emulated.Tests/I8088/SingleStepTests/*.json`

## What is NOT yet done

1. **Per-opcode handlers** for the ~256 primary + ~32 group encodings.
   Lift from `Emulated.HW/Intel/CPU/IX86/Instructions/*.cs` (88 files,
   ~10500 lines). Per the briefing, prefer to lift verbatim with
   comments preserved, then prune 80286+ baggage.
2. **ModR/M decoder** (no SIB on 8086) — `ModRm.Decode` with 8 EA modes,
   handling the `[BP]`-defaults-to-SS rule and segment-override prefix
   interaction.
3. **Disassembler** — port `Emulated.HW/Intel/CPU/IX86/DisAssembler.cs`
   (1148 lines), drop 80286/80386/80486 formatting paths, preserve
   every comment.
4. **Interrupts** — INT/IRET, IVT lookup at segment 0, INTA delegate,
   NMI, divide-by-zero (#0), INTO (#4), software INT 3 (#3).
5. **String ops with REP/REPE/REPNE** — MOVS / CMPS / SCAS / LODS /
   STOS, segment-override interaction with default DS/ES segments.
6. **Per-instruction unit tests** — one fixture per opcode group
   (Arithmetic, Logical, Shift, DataTransfer, String, ControlFlow,
   Flags, IO, BCD, Misc). The briefing references ~25 fixtures.
7. **SingleStepTests/8088 pass-rate** — running the `[Explicit]`
   harness today produces ~all-fail because only NOP is wired. Target:
   ≥ 99 % across all 324 opcode JSON files before declaring v1 done.
8. **CHANGELOG entry** for each subsequent commit milestone.

## Blockers

None — the scaffold compiles clean, all non-explicit tests pass. The
remaining work is well-bounded per the briefing's commit-cadence list
(items 5..18).

## Quick start for the next porting session

1. Read `src/docs/architecture/intel8086-cpu-port-briefing.md` end-to-end.
2. Implement `ModRm.cs` per the briefing's EA-mode table.
3. Port handlers in the briefing-suggested order:
   MOV → PUSH/POP → ADD/SUB/ADC/SBB/INC/DEC/CMP/NEG → AND/OR/XOR/NOT/TEST →
   SHL/SHR/SAR/ROL/ROR/RCL/RCR → JMP/CALL/RET/Jcc/LOOP/JCXZ → MOVS/CMPS/SCAS/LODS/STOS →
   IN/OUT/INS/OUTS → INT/INTO/IRET → MUL/IMUL/DIV/IDIV → AAA/AAS/AAM/AAD/DAA/DAS.
4. After each handler family, run the SingleStepTests harness against
   the relevant opcode JSON files and record the pass rate.
5. Port the disassembler from the legacy code, dropping 80286+ paths.
6. Re-run the perf gate after every commit to ensure no regression.


## CallStackTracker wiring (deferred)

The CPU does not yet call `_cpu.CallStack?.OnCall(...)` / `OnReturn(...)` in its CALL/RET-equivalent handlers. The interface and tracker are live in `RetroCore.Debugger.Symbols.CallStackTracker` — see how Intel8080 / Z80 / MOS6502 / MC6809 are wired for the pattern. Without this hook DAP stack-trace + step-out are empty for CPU.Intelx86.
