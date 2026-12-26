# RetroCore Intel 80286 / 80386 Mode-Handling — Critical Analysis vs dosbox-x

**Scope:** how the CPU *enters*, *leaves*, and *operates in* each processor mode (real, 286 protected, 386 protected, 386 virtual-8086), and the privilege / FLAGS "magic" that gates behaviour by **mode + CPL + IOPL**. **NOT** cycle timing.

**Method:** every claim below was validated by reading our source and the dosbox-x reference side-by-side. Our root: `src/CPU/RetroCore.CPU.Intelx86/src/`. Reference root: `E:\Dev\Emulators\x86\dosbox-x\src\cpu\` (`cpu.cpp`, `paging.cpp`, `include/regs.h`, `include/cpu.h`).

**Premise (from the user):** the *instruction* semantics are extensively validated (SingleStepTests). The *mode-dependent internal state machine* is not, and likely needs additional internal flags so the CPU can tell which mode it is in and behave accordingly.

---

## 0. Executive summary — the four load-bearing gaps

| # | Gap | Effect | AT-boot relevance |
|---|-----|--------|-------------------|
| **A** | **IOPL (bits 12-13) and NT (bit 14) are not modelled** — no fields; `PackFlags` can't emit them; `UnpackFlags` discards them; POPF/IRET have no CPL/IOPL mask; CLI/STI/IN/OUT have no IOPL `#GP` gate; the 9 bool flags and the `EFLAGS` dword are two un-synced copies (the IRET NT task-return branch is dead). | Wrong stacked-FLAGS image on every INT/exception; privilege I/O-flag tests can't fault. | **HIGH** — most likely cause of the Award POST "PROCESSOR EXCEPTION INTERRUPTS" FAIL. |
| **B** | **286 protected mode is essentially non-enforcing** — all CS/SS/DS loads go through `SegmentLoader.Load`, which checks only *null* + *table-range*; no type/DPL/RPL/CPL/present checks; far CALL/JMP/RETF do no privilege validation; RETF can't change rings; access-rights (R/W/X) + expand-down limits not enforced; `#GP`/`#NP`/`#SS` selector semantics largely absent. | Wrong-privilege transfers don't fault; CPL not maintained; protection self-tests pass illegal operations. | **HIGH** — the exception test probes `#GP`/`#NP`/`#SS`. |
| **C** | **386 D/B ("Big") bit doesn't drive default operand/address size; SS.B unmodelled** — `_defaultOperandSize`/`_defaultAddressSize` are constants `2`; `SegmentDescriptor.DefaultIs32Bit` is consumed nowhere except the IRET frame-width check; stack pushes use 16-bit `SP` only. | 32-bit protected-mode code runs with 16-bit defaults + 64 KB-wrapped stack → full 32-bit flat PM does not work (16-bit PM does). | **LOW** for AT boot (real mode + 16-bit PM excursions); **HIGH** for any 386 OS. |
| **D** | **Split "current-mode" source of truth** — mode is re-derived from `(CR0 & 1)` at some sites (`SegmentLoader`, 7 sites in `InstructionsSystem`) and from a swapped `Translator` pointer at others; the translator swap is even *skipped* when a custom translator is attached. dosbox-x funnels every decision through one `cpu.pmode` flag. | Segment-load path and memory-access path can disagree about the mode. | **MEDIUM** — structural hazard. |

**V86 mode is entirely absent** (VM bit not even stored). It is **NOT required** for AT BIOS POST/boot (that is real mode + brief PM excursions). Defer until a 386 OS / EMM386 / Windows-enhanced-mode is a target.

---

## PART 1 — The mode model and transitions (enter / leave)

### 1.1 How it SHOULD work (per dosbox-x + Intel)

- **One mode authority.** dosbox-x has a single `bool cpu.pmode`, written in exactly one function `CPU_SET_CRX(0,…)` (`cpu.cpp:2591` set, `:2630` clear) and read everywhere. The decode *core* (real vs protected) is selected from it. It is **never** re-derived from `cr0&1`.
- **Reset → real mode.** `CR0.PE=0`, `cpu.pmode=false`; **IDTR base=0, limit=0x3FF** (`cpu.cpp:3641-3642`); GDTR base=0, limit=0xFFFF; segment caches = real-mode `base=sel<<4, limit=0xFFFF`. (A real 286 additionally forces the CS cache base to `0xFF0000` so the first fetch is at `0xFFFFF0`; dosbox-x models neither and uses a callback BIOS at CS=0.)
- **Real → protected (LMSW, or MOV CR0 with PE 0→1 on 386+).** Set `CR0.PE`; set the single mode flag; enable paging iff PG. **Do not reload the segment caches** — they keep their real-mode `sel<<4` bases until the program executes a far `JMP` to reload CS from the GDT (the canonical "set PE then far-jmp" handshake).
- **Protected → real.** On a **286 this is impossible in software** — `LMSW` masks PE stuck-on (`word|=1`, `cpu.cpp:2788-2794`) and MOV CR0 does not exist on the 286; only a CPU **RESET** (8042 pulse / shutdown→reset) returns. The **386** added MOV CR0 with PE 1→0; LMSW still cannot clear PE on any CPU.

### 1.2 What we do — findings

| Item | Ours | dosbox-x | Verdict |
|------|------|----------|---------|
| Real→protected: caches retained until far-jmp | `LmswImpl` `InstructionsSystem.cs:541-555` / `OpMovCrFromReg_0F22` `InstructionsX386.cs:585-591` write CR0 + `OnCr0Changed()` which only swaps the `Translator` (`Cpu8086.cs:337-344`); shadows kept | `CPU_SET_CRX` `cpu.cpp:2590-2593` sets pmode, no cache reload | **MATCH** ✔ |
| LMSW cannot clear PE | `InstructionsSystem.cs:550-552` forces `PE = oldPe \| newPe` | `cpu.cpp:2788-2794` `if(PE) word\|=1` | **MATCH** ✔ |
| 286 has no MOV CR0 | `Secondary[0x22]` wired only `level>=Intel80386` (`DispatchTable.cs:240-291`) → 286 gets #UD | gate at instruction-decode level | **MATCH** ✔ (286 correctly cannot exit PM) |
| 386 MOV CR0 PE-clear allowed | `InstructionsX386.cs:585-591` + `OnCr0Changed` swaps translator back | `cpu.cpp:2629-2634` | **MATCH** ✔ |
| **Reset IDTR limit** | `Cpu8086.Reset()` never sets `IdtrLimit`/`GdtrLimit`; `ResetRegs()` → `State=default` ⇒ **IDTR limit = 0** | `cpu.cpp:3641-3642` IDTR limit = **0x3FF** | **DIVERGENCE 1** |
| Reset CS cache base | `SegmentLoader` real mode `CsBase=sel<<4=0xFFFF0`; `RealModeSegmenter.Translate` *ignores* `CsBase` and recomputes `(sel<<4)+off` (`RealModeSegmenter.cs:63-65`) → first fetch at `0xFFFF0` | computes `sel<<4` too (CS=0 via callback BIOS) | **DIVERGENCE 2** (vs real HW; dosbox is a weak reference) |
| **Single mode source** | re-derives `CR0&1` in `SegmentLoader.cs:81` + `InstructionsSystem.cs:79,236,260,346,378,449`, **plus** a swapped `Translator` pointer; the swap is *skipped* if a custom translator is attached (`Cpu8086.cs:340-344`) while `SegmentLoader` still flips on `CR0&1` | single `cpu.pmode` | **DIVERGENCE — Gap D (highest of this part)** |

**Reset-value fix (Divergence 1):** in `Cpu8086.Reset()` set `IdtrBase=0; IdtrLimit=0x3FF; GdtrBase=0; GdtrLimit=0xFFFF;` (matching `cpu.cpp:3641-3642`). Side effect today: a freshly-reset CPU's first exception takes the degraded "no IDT wired" fallback (`SegmentLoader.cs:151` / `InstructionsInterrupts.cs:384`) because `IdtrLimit==0`.

**Gap D fix:** add a single canonical `bool Pmode` (or `byte CpuMode { Real, Prot, V86 }`) field on `CpuState8086`, set in exactly one place (the CR0-changed handler), and read everywhere instead of `(CR0&1)`. Keep the translator swap as a *performance mirror* of that field, never a second authority.

---

## PART 2 — Real-mode operation (segment loads, addressing, FLAGS)

### 2.1 Segment loads + descriptor cache

- **Ours** (`SegmentLoader.LoadRealMode`, `SegmentLoader.cs:95-124`): every real-mode load sets `base=sel<<4`, **`limit=0xFFFF` (unconditional)**, `access=0x93`.
- **dosbox-x** (`CPU_SetSegGeneral` real branch, `cpu.cpp:2976-2991`; `regs.h:115-119`): `base=val<<4`; **does NOT touch the limit** (`/* real mode does not update limit */`); only vm86 forces `0xFFFF`. No access byte stored for real mode.
- **DIVERGENCE — DIV-1:** ours collapses the cached limit to 64 KB on every real-mode reload; dosbox-x preserves a previously-cached (e.g. 4 GB) limit. This is the **386 "unreal / big-real mode"** enabler. *Note:* a strict 80286 real-mode load probably DOES reset the limit to 0xFFFF (we are arguably faithful for a 286 but wrong for the 386 the same code path serves). Make the reset a **CPU-level choice**, not unconditional.

- **DIVERGENCE — DIV-2:** our real-mode *access* path ignores the cache entirely and recomputes `(sel<<4)+off` from the live selector (`RealModeSegmenter.cs:63-65`; flat-bus fallback `MemoryAccess.cs:242,289,374`). dosbox-x uses the cached base `SegPhys(seg)` (`table_ea.h:221`). Functionally identical in pure real mode, but we **structurally cannot** represent unreal mode or a base ≠ `sel<<4`, and the cached limit is never consulted on a real-mode access.

### 2.2 Real-mode limit / address

- **DIVERGENCE — DIV-3:** our real-mode limit check is a fixed 64 KB straddle (`MemoryAccess.GuardSegmentEndStraddle`, `MemoryAccess.cs:330-341` — faults only on a word/dword crossing offset `0xFFFF`, gated by `SegmentLimitFaults` 286+), never reading the cached limit and with **no expand-down** concept. dosbox-x checks `eaa+size-1 > SegLimit(seg)` against the cached limit (`table_ea.h:213`), supports expand-down, and is **off by default** (`do_seg_limits=false`).
- **DIV-4 (low):** we bake the 24-bit (286) / 32-bit (386) physical-bus mask into the CPU (`MemoryAccess.cs:61-65`, `RealModeAddressMask`); dosbox-x defers the 1 MB-wrap / A20 to the memory layer (`memory.cpp:201-203,313-319`). Same observable result; A20 must be modelled by the hosting machine (our CPU can't, by design — same as dosbox-x).

### 2.3 Real-mode FLAGS — see PART 6 (the IOPL/NT gap applies in real mode too: a 286 in real mode, CPL effectively 0, *can* set IOPL+NT via POPF; we drop them).

---

## PART 3 — 80286 protected mode (the validation gap)

**Structural root:** there is exactly one CS/SS/DS write path — `SegmentLoader.Load` (`SegmentLoader.cs:75`) — called identically by MOV-Sreg, POP-Sreg, far JMP/CALL/RET, IRET, call-gate, and interrupt delivery. It validates **only** null (CS/SS) + descriptor-table range. dosbox-x instead has **per-transfer validators** (`CPU_SetSegGeneral`, `CPU_JMP`, `CPU_CALL`, `CPU_RET`, `CPU_Interrupt`, `CPU_IRET`) that each enforce the rules appropriate to that transfer. This asymmetry is the source of almost every finding below.

### 3.1 Descriptor load validation (DS/ES/SS)
- **DIV-1a** (DS/ES/FS/GS): ours (`SegmentLoader.cs:135-205`) does no type/DPL/RPL/CPL/present check. dosbox-x (`cpu.cpp:3036-3072`) switches on `Type()`, requires data or readable-code, enforces `(RPL>DPL)||(CPL>DPL) → #GP`, `!P → #NP`.
- **DIV-1b** (SS): ours never enforces `RPL==CPL==DPL`, writability, or `#SS`. dosbox-x `cpu.cpp:2993-3035`: `#GP` if RPL/DPL≠CPL or not writable-data; `#SS` if not present.

### 3.2 Far transfers
- **DIV-3a (HIGH):** plain far JMP/CALL (`InstructionsControlFlow.cs:86-176`) do no DPL/RPL/conforming/present check and load the selector RPL verbatim instead of forcing CPL. dosbox-x `CPU_JMP` `cpu.cpp:1804-1835`, `CPU_CALL` `:1955-2002`.
- **DIV-3b (HIGH):** far **JMP through a call gate is unimplemented** — `OpJmp_EA_FarDirect` consults only `TaskSwitch.TryDispatchFar`, never `CallGate.TryDispatch`; a JMP to a call-gate selector parses the gate bytes as a code descriptor → garbage CS. dosbox-x `cpu.cpp:1846-1911`.
- **DIV-3c:** call-gate stack switch (`CallGate.cs:158-167`) trusts the TSS-supplied SS unconditionally (no null/limit/DPL/writable/present check). dosbox-x `cpu.cpp:2055-2075` raises `#TS`/`#SS`.
- **DIV-3d (HIGH):** **RETF to an outer ring doesn't restore SS:SP and does no RPL check** (`OpRet_CB_Far`/`OpRet_CA_FarImm16` `InstructionsControlFlow.cs:220-252` just pop IP/CS + load). dosbox-x `CPU_RET` `cpu.cpp:2244-2421`: `rpl<cpl → #GP`, separate same/outer-level handling, pops `n_esp:n_ss`, validates SS, `CPU_SetCPL(rpl)`. *This is the call-gate-return counterpart to the entry we do implement — it is the classic ring-3→ring-0 service return.*

### 3.3 Interrupt/exception delivery (16-bit gate) — mostly correct
- **CORRECT:** 2-byte FLAGS→CS→IP frame + error code (`InstructionsInterrupts.cs:553-559` vs `cpu.cpp:1450-1453`); IF cleared only by interrupt gate not trap gate (`:566` vs `:1467`); software-INT DPL check + `(vec<<3)|2` code (`:447-454` vs `:1317-1321`); inner stack from 16-bit TSS `TrBase+2+targetCpl*4` (`:512`). ✔
- **DIV-4a:** gate-not-present + IDT-range failures **log and return** instead of raising `#GP`/`#NP` (`InstructionsInterrupts.cs:384-390,404-410`). dosbox-x `cpu.cpp:1311-1314,1336-1338`. (Deliberate "no IDT wired" fallback — but it makes a not-present gate vanish and breaks `#DF` formation.)
- **DIV-4b:** the gate's target CS is not validated (null / out-of-range / `cs_dpl>cpl`) — `:472-484` only *adjusts* targetCpl. dosbox-x `cpu.cpp:1343-1353`.
- **DIV-4c:** NT/VM not cleared on entry (`:566-570` clears IF/TF only). dosbox-x `:1471-1472`.

### 3.4 Access-rights + limit enforcement
- **DIV-5a (HIGH):** read/write/execute rights **never enforced** — `ProtectedModeSegmenter.TranslateInner` (`ProtectedModeSegmenter.cs:164-237`) checks present + `addr>limit`, then `_ = kind`. Write to RO data / to code succeeds.
- **DIV-5b (HIGH):** expand-down (stack) limit semantics **absent** (`:213` uniformly `addr>limit`). dosbox-x tracks `Segs.expanddown[]` and inverts the compare.
- **DIV-5c:** segment resolved by **selector VALUE**, not register — `ProtectedModeSegmenter.cs:170-196` scans CS,DS,SS,ES,FS,GS for the first matching selector; when two registers hold the same selector (DS==ES, SS==DS) the wrong shadow can win (CS matched first). dosbox-x indexes `Segs[seg]` by the register.

### 3.5 386-on-286 leakage + missing helper checks
- **DIV-2:** `SegmentDescriptor.cs:126-146` always parses a **32-bit base + G-expanded limit**; on a 286, byte 7 / G are reserved (forced 0). dosbox-x `cpu.h:397-440` gates base_24_31 + G behind `>=386`.
- LAR/LSL/VERR/VERW (`InstructionsSystem.cs:241-394`) omit the `DPL<CPL || DPL<RPL` privilege gate + gate/system-type exclusions. dosbox-x `cpu.cpp:2847-2951`.

**Highest-impact (Part 3):** all CS/SS/DS writes route through a `SegmentLoader.Load` that performs **no descriptor type/DPL/RPL/CPL/present validation**, while access-time checks ignore the access kind — the 286 protection model is essentially non-enforcing. Fix by moving validation into per-transfer paths (or into a validating `SegmentLoader.Load` that takes the transfer kind + the privilege context).

---

## PART 4 — 80386 protected mode (deltas vs 286)

**Paging is implemented and largely correct** — `ProtectedModeSegmenter.cs:227-396` does the full CR0.PG / CR3 PD→PT walk, A/D bits, CR0.WP, CR4.PSE 4 MB pages, CR4.PGE + a 1-entry TLB; `#PF` sets CR2 + the 4-bit P/W/U(/I) error code (`MemoryAccess.cs:92-99`), matching `paging.cpp:654-687`. CR3 reload + INVLPG flush. ✔ **This is NOT the gap.**

| 286→386 delta | Ours | dosbox-x | Verdict |
|---------------|------|----------|---------|
| Descriptor parse (32-bit base, G) | correct (`SegmentDescriptor.cs:126-144`) | `cpu.h` GetBase/GetLimit | ✔ |
| **D/B bit drives default operand/addr size** | `_defaultOperandSize=2` / `_defaultAddressSize=2` are **constants** (`Cpu8086.cs:140-141`); `ExecuteOne` sets them every instr (`:580-581`); `0x66/0x67` only toggle; `DefaultIs32Bit` consumed **only** at `InstructionsControlFlow.cs:299` | sets `cpu.code.big=cs_desc.Big()` on every CS load (`cpu.cpp:1832,1696,1748,1464,2000,…`), driving the decoder default | **DIV (HIGHEST of Part 4)** — 32-bit code runs 16-bit |
| **SS.B (stack big)** | absent — `PushWord/PushDword` use 16-bit `SP` only (`InstructionsStack.cs:78-124`), 64 KB-wrapped | `cpu.stack.big` from SS, `stack.mask` (`cpu.cpp:1402,1764,2105`; pops use `reg_esp & stack.mask`) | **DIV** — 32-bit stack wraps at 64 KB |
| Gate width from gate type | correct — call gate `gate32 = type==0xC` (`CallGate.cs:74-76`); IDT `gate32=(type&8)` (`InstructionsInterrupts.cs:440`) | `DESC_386_*` dispatch | ✔ |
| PE-clear exit (386 only) | correct — MOV CR0 386+-gated; LMSW can't clear | `cpu.cpp:2630` | ✔ |
| EFLAGS 386 bits (VM/RF/AC/VIF/VIP/ID) | unmodelled (no fields) | `CPU_SetFlags` generation rules (`cpu.cpp:721-748`) | **DIV** — PUSHFD/POPFD/IRETD lossy; CPUID AC/ID-toggle won't work (see Part 6) |
| 32-bit vs 16-bit TSS | `TaskSwitch.cs:203-212` refuses 16-bit TSS — **backwards for a 286** | handles both `DESC_286_TSS`/`DESC_386_TSS` | DIV (low) |

**Fix (Part 4 headline):** on every CS load set a `code.big` from `CS.D`; on every SS load set a `stack.big` from `SS.B` and route pushes/pops through ESP + a `stack.mask`. Honour expand-down via `SS.ExpandDown`.

---

## PART 5 — 80386 virtual-8086 mode (V86)

**Entirely absent.** No VM-bit storage (explicitly "silently discarded", `InstructionsControlFlow.cs:357-362`), no IRET-into-V86, no IRET-from-V86, no V86 interrupt frame, no V86 addressing, no IOPL gating, no VIF/VIP. The *substrate* V86 needs already exists: protected mode, the IDT path, TSS stack switching, and **paging**.

**How it should work (dosbox-x):**
- **Enter:** 32-bit IRET with popped `FLAGS.VM=1` at `CPL==0` (`cpu.cpp:1608`) pops `ESP,SS,ES,DS,FS,GS`, `CPU_SetFlags(n_flags, FMASK_ALL|FLAG_VM)`, `CPU_SetCPL(3)`, loads 6 segs real-mode-style, `code.big=false`. Also via task switch (`cpu.cpp:1028,1044`).
- **Address model:** segment load `base=sel<<4`, `limit=0xFFFF`, **no descriptor lookup**, CPL forced 3 (`cpu.cpp:2976-2991`); the linear address is **still paged**.
- **Interrupt frame:** always a 32-bit DPL-0 gate; push `GS,FS,DS,ES` (then zero them), old `SS,ESP`, then `EFLAGS,CS,EIP(,err)`; load monitor SS:ESP from TSS; clear IF(int gate)/TF/NT/**VM** (`cpu.cpp:1414-1472`).
- **IOPL gating:** CLI/STI `#GP` if `VM && IOPL<3` (`cpu.cpp:757,766`); PUSHF/POPF `#GP` if `VM && IOPL!=3` (`:775,791`); software INT `#GP` if `VM && IOPL<3` (`:1302-1307`); IN/OUT consult the TSS I/O bitmap (`:1093-1103`).
- **Leave:** only via interrupt/exception (delivers to the CPL-0 monitor, clears VM) or task switch.

**Required for AT BIOS boot? NO.** AT POST/boot is real mode + brief PM excursions. V86 is entered only by post-boot 386 software (EMM386/QEMM, Windows enhanced mode, DPMI). **Defer** until that is a target, and do it **after** the IOPL/NT/VM FLAGS state lands (V86 entry depends on it).

---

## PART 6 — The IOPL / NT / EFLAGS caveat (the foundation fix)

### 6.1 The two-representation problem
We have two un-synced copies of the flags: the 9 `bool` fields (canonical, hot path; `CpuState.cs:197-213`) and the dead `EFLAGS` dword (`CpuState.cs:189`). There are **no** `Iopl`/`Nt`/`Vm`/`Cpl`/`Rf`/`Ac` fields. Consequences:
- `PackFlags` (`FlagCompute.cs:434-447`) can never emit IOPL/NT; `UnpackFlags` (`:451-462`) discards them. For a 286 `FlagsBaseline=0x0002`, so bits 12-14 are forced 0.
- `OpIret_CF` keys the **NT task-return** off `cpu.EFLAGS & 0x4000` (`InstructionsControlFlow.cs:287`), but nothing ever writes that bit → **the branch is dead**.
- The 32-bit INT push uses `cpu.EFLAGS != 0 ? cpu.EFLAGS : packedFlags` (`InstructionsInterrupts.cs:543`) → in practice always falls back to `packedFlags`, so the upper 16 bits pushed on a 32-bit gate are wrong.
- CLI/STI (`InstructionsFlags.cs:58,62`) and IN/OUT/INS/OUTS (`InstructionsIo.cs:44-232`) have **no IOPL `#GP` gate**.

### 6.2 dosbox-x rules (the reference to implement)
Masks (`regs.h:42-44`): `FMASK_NORMAL = CF|PF|AF|ZF|SF|OF|DF|TF|IF`; `FMASK_ALL = FMASK_NORMAL|IOPL|NT`.

`CPU_SetFlags(word,mask)` (`cpu.cpp:721-748`) is the single choke point and applies the generation reserved-bit rules: 8086/186 force 12-15 set; 286 real-mode force 12-15 zero; 386+ allow AC/ID toggle. Then `reg_flags = (reg_flags & ~mask) | (word & mask) | 2`.

- **POPF** (`cpu.cpp:774-788`): `if(pmode&&VM&&IOPL!=3)→#GP`; `mask=FMASK_ALL`; `if(pmode&&cpl>0) mask&=~IOPL`; `if(pmode&&!VM&&IOPL<cpl) mask&=~IF`; `SetFlags(pop, op32?mask:mask&0xffff)`.
- **PUSHF** (`cpu.cpp:790-800`): `if(pmode&&VM&&IOPL!=3)→#GP`; PUSHFD pushes `reg_flags & 0xfcffff` (clears RF+VM in the image).
- **IRET** (`cpu.cpp:1700-1702,1751-1753`): `mask = cpl ? (FMASK_NORMAL|NT) : FMASK_ALL; if(IOPL<cpl) mask&=~IF`. NT task-return at `:1587-1597`. Return-into-V86 (`VM&&cpl==0`): `FMASK_ALL|VM` (`:1622`). In-V86 IRET: `FMASK_NORMAL|NT` (`:1560,1572`).
- **CLI/STI** (`cpu.cpp:756-772`): `if(pmode && ((!VM && IOPL<cpl) || (VM && IOPL<3))) → #GP; else set/clear IF`.
- **IN/OUT** (`CPU_IO_Exception` `cpu.cpp:1093-1111`): pmode and `IOPL<cpl || VM` → consult TSS I/O bitmap at `TSS.base+0x66`; bit set → `#GP`. (286 has no bitmap → unconditional `#GP` when `IOPL<CPL`.)

### 6.3 Recommended design
**Keep the 9 bools as the single source of truth; ADD typed system fields (`Iopl`, `Nt`, and 386-only `Vm`/`Rf`/`Ac`); DERIVE the EFLAGS dword on demand; delete `EFLAGS` as an authoritative source.** Rationale: the entire branch-free ALU writes the bools; converting to a packed `reg_flags` would force a lazy-flag rewrite for zero correctness gain. The missing bits are *system* bits that change rarely (POPF/IRET/INT/task-switch), so plain fields cost nothing on the hot path.

**`CpuState8086` additions:** `byte Iopl;`, `bool Nt;` (+ later `bool Vm, Rf, Ac;`). A `byte Cpl` field is optional (dosbox uses `cpu.cpl`; we derive `CS&3`, valid for the non-conforming gates we have).

**`FlagCompute` additions:** `F_IOPL=0x3000`, `F_NT=0x4000`, `F_RF=1<<16`, `F_VM=1<<17`, `F_AC=1<<18`; `FMASK_TEST/NORMAL/ALL`; `PackEFlags`, `UnpackEFlags`, and the central `SetFlagsMasked(ref s, value, mask)` = `UnpackEFlags(s, (PackEFlags(s) & ~mask) | (value & mask))`. `PackFlags` becomes `(ushort)PackEFlags`.

**Call sites to change:** PUSHF/POPF/PUSHFD/POPFD (`InstructionsFlags.cs`), IRET (`InstructionsControlFlow.cs:287,362`), INT push (`InstructionsInterrupts.cs:543` → `PushDword(PackEFlags)`; clear NT+RF on entry; V86 software-INT IOPL gate), CLI/STI (`InstructionsFlags.cs:58,62`), IN/OUT/INS/OUTS (`InstructionsIo.cs`), task switch / CALL-through-task-gate (set NT + back-link; `TaskReturn` clears NT). SAHF/LAHF need **no** change (low byte only).

### 6.4 Why this is likely the Award POST failure
Award's "PROCESSOR EXCEPTION INTERRUPTS" runs in **protected mode** and triggers BOUND→**#BR (INT 5)** through a valid 16-bit trap gate (we verified the gate, the pushed return IP, and no fault loop are all correct) — yet it FAILs right after the single INT 5. The remaining variable is **the FLAGS *value* pushed/restored**: a 286 exception test compares the stacked CS:IP:**FLAGS** frame, and our pushed FLAGS is missing IOPL/NT and the IRET can't restore them. (Not yet *confirmed* the test reads the stacked FLAGS — can be confirmed by tracing the handler at `0008:2346` — but it is the single best-fit hypothesis, and the same test also probes CLI/STI/IN/OUT `#GP`, which we never raise.)

---

## PART 7 — Prioritized fix plan (for the AT-BIOS-boot goal first)

1. **Foundation — IOPL/NT FLAGS state + masked SetFlags** (Part 6). Add `Iopl`/`Nt` + `PackEFlags`/`UnpackEFlags`/`SetFlagsMasked`; route POPF + IRET through the dosbox mask ladder; revive the NT task-return; fix the INT-push `EFLAGS` hack. **Unblocks everything else; most-likely Award fix.**
2. **Privilege `#GP` gates** that the exception test probes: CLI/STI (`VM/IOPL/CPL`), IN/OUT/INS/OUTS (`IOPL<CPL → #GP`, 286 has no bitmap). Cheap once §1's CPL/IOPL data exists.
3. **286 protected-mode descriptor validation** (Part 3): give CS/SS/DS loads + far CALL/JMP/RETF + INT/IRET their per-transfer type/DPL/RPL/CPL/present checks and the correct `#GP`/`#NP`/`#SS` error codes; implement RETF-to-outer-ring SS:SP restore and JMP-through-call-gate; enforce access-rights + expand-down; fix the selector-value-vs-register shadow lookup.
4. **Reset values + single mode flag** (Part 1): IDTR limit 0x3FF on reset; collapse the dual mode source to one `Pmode`/`CpuMode` field.
5. **386 D/B + SS.B operand/stack size** (Part 4): only needed once a 386 32-bit OS is a target — not for AT boot.
6. **V86 mode** (Part 5): defer; build on §1 when EMM386/Windows-enhanced is a target.
7. **386-on-286 leakage** (Part 3.5 / Part 4): gate 32-bit descriptor base + G behind `>=386`; complete LAR/LSL/VERR/VERW privilege checks.

---

## APPENDIX A — Correctness test matrix (add as unit tests; each row cites the dosbox-x rule)

**POPF** (`cpu.cpp:774-788`): real-286 pop 0x3000 → IOPL stays 0 (reserved force); real-386 → IOPL=3; pmode CPL0/IOPL0 pop IOPL=3,IF=1 → both set; pmode CPL3/IOPL3 pop IOPL=0 → IOPL **unchanged**; pmode CPL3/IOPL0 pop IF=1 → IF **unchanged**; V86 IOPL2 → **#GP**.

**PUSHF** (`cpu.cpp:790-800`): PUSHFD with RF/VM set → those bits **clear** in image; pmode CPL0 IOPL2/NT1 → image shows them; V86 IOPL≠3 → **#GP**.

**IRET** (`cpu.cpp:1509-1768`): real restores all; pmode same-level CPL0 → IOPL+NT restored; CPL3 → IOPL frozen, NT restored; CPL3/IOPL0 IF in image → IF frozen; NT=1 preset CPL0 → **task-return** taken; popped VM=1 at CPL0 → enters V86.

**CLI/STI** (`cpu.cpp:756-772`): real toggles; pmode CPL3/IOPL2 → **#GP**; V86 IOPL2 → **#GP**; V86 IOPL3 → toggles.

**IN/OUT** (`cpu.cpp:1093-1111`): real proceeds; pmode IOPL≥CPL proceeds; pmode CPL3/IOPL2 + bitmap set → **#GP**; V86 always consults bitmap.

**Software INTn in V86** (`cpu.cpp:1302-1307`): IOPL3 delivered; IOPL2 → **#GP**.

(286 protected-mode descriptor tests — null/wrong-DPL/non-present selector into DS → `#GP`/`#NP`; SS RPL≠CPL → `#GP`; not-present SS → `#SS`; RETF rpl<cpl → `#GP`; RETF to outer ring restores SS:ESP — add per Part 3 against `cpu.cpp:2993-3076,2244-2421`.)

---

## APPENDIX B — Key reference file:line index

- Mode flag / transitions: `cpu.cpp` CPU_SET_CRX 2591/2630, CPU_LMSW 2788, CPU_Reset/Init 3641-3642.
- Real-mode seg load + addr: `cpu.cpp` 2976-2991; `include/regs.h` 115-119; `core_normal/table_ea.h` 203-221.
- Protected seg load: `cpu.cpp` CPU_SetSegGeneral 2992-3076; CPU_JMP 1804-1911; CPU_CALL 1955-2002; CPU_RET 2244-2421; descriptors `include/cpu.h` 336-440.
- Interrupt/IRET: `cpu.cpp` CPU_Interrupt 1286-1472, CPU_IRET 1509-1768.
- FLAGS/IOPL/NT: `cpu.cpp` CPU_SetFlags 721-748, CPU_POPF 774-788, CPU_PUSHF 790-800, CPU_CLI/STI 756-772, CPU_IO_Exception 1093-1111; `include/regs.h` FLAG_*/FMASK_* 24-51.
- Paging: `paging.cpp` 294-302,654-687.
- V86: `cpu.cpp` 1414-1472 (frame), 1599-1635 (enter), 1028-1047 (task-switch enter), 2976-2991 (addr).
