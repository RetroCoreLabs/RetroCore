# Mac IIci ROM — Decoding Briefing (for a reverse-engineering LLM)

**ROM:** `368CADFE - Mac IIci.ROM`, 512 KB. Ghidra image base **`0x40000000`**.
**Date:** 2026-06-08. Status: boot is deterministic and reaches a dead-end SCC
"Test-Manager" monitor at exactly **14,434,727** instructions. This doc gives you
the verified ROM-level map and data-flow so you can continue the decode without
re-deriving it.

---

## 1. Address mapping (READ THIS FIRST)

- The 512 KB ROM **mirrors** across `0x40000000–0x4FFFFFFF`. The 68030 reset vector
  puts PC in the **upper mirror at `0x40800000`** (`PC = 0x4080002A` at reset).
- **Live PC = Ghidra address + 0x800000.** e.g. live `0x4084134E` == Ghidra
  `0x4004134E`. All Ghidra addresses below are **`0x4000xxxx`-base**.
- **Data** (descriptor tables etc.) is referenced at the same `0x4000xxxx` base.
- Symbol map note: the loaded `.symmap` is based at `0x40000000`, so live PCs in the
  `0x40800000` mirror render with a large `DISPTABLE+0x7Exxxx` offset — ignore that
  label noise; use the numeric address − 0x800000.

---

## 2. The POST is a threaded-code interpreter, and **USP is its state register**

POST does **not** use conventional subroutines for the hardware-bring-up phase.
It is an **A6/A5-chained threaded-code interpreter**: each fragment is entered via
`LEA (6,PC),A6` + `JMP target`, does its work, and returns to the chain via
`JMP (A6)` / `JMP (A5)` / `JMP (A4)`. Consequences for decoding:

- **`USP` is repurposed as a "machine-state" word**, not a user stack. The whole
  boot runs in supervisor mode (`S=1`); `USP` is free, so the ROM uses it to carry
  a 32-bit machine-capability/mode bitfield across interpreter fragments.
- The bitfield **looks like an I/O address** (`USP = 0x50000204`) but it is NOT a
  pointer — bits 28 and 30 happen to be set. Don't be fooled.
- Ghidra's decompiler **cannot follow** the A6-jump chains; you must read these as
  raw disassembly, not decompiled functions.

---

## 3. Where the machine-state word (USP) comes from — full data flow

### 3a. GETHARDWAREINFO selects a descriptor (`0x40002F18`)
- Both POST callers execute **`moveq #0,D2`** immediately before calling
  GETHARDWAREINFO (callers at `0x40002E20`→`0x40002E26`, and `0x400000B8`→`0x400000C2`).
- `0x40002F18`: `BSET #27,D7` (this is the "**no-match**" flag — stays set on the
  default path). Then `TST.B D2` (`0x40002F1E`); with `D2==0` it `BEQ`s to the
  **default-descriptor path** at `0x40002F52`.
- `0x40002F54`: `LEA (0x35E,PC),A1` → A1 = **`HwDescriptorOffsetTable` @ `0x400032B4`**.
- `0x40002F5A`: `ADDA.W (A1)+,A0` → A0 = `0x400032B4 + word[0x400032B4]`(=0x134) =
  **`0x400033E8`** (the selected descriptor; table entry [0]).
- The D2≠0 "hardware-match" path (which scans `[A1+0x12]` for a model selector and
  can `BCLR #27,D7` on a match) is **never reached from POST** because D2 is hardcoded 0.

### 3b. Descriptor struct (`HwDescriptor_Default_IIci` @ `0x400033E8`)
Relative to the descriptor pointer A0:
| offset | value | meaning |
|---|---|---|
| `[-0x14]` | **`0x00001F3F`** | **flags word** (read into D0 at `0x40002F66`) |
| `[-0x08]` | `0xFFFFFC7C` | self-relative code pointer (`JMP (0,A0,A2)` @ `0x40002F60`) |
| `[+0x00]` | `0x40800000` | ROM mirror base |
| `[+0x04]` | `0x58000000` | |
| `[+0x08]` | **`0x50F00000`** | Mac-II/IIci I/O decode base (RBV/VIA/SCC/SCSI) |
| `[+0x0C]` | `0x50F04000` | SCC |
| `[+0x14]` | `0x50F16000` | SWIM |

**`HwDescriptorOffsetTable` @ `0x400032B4`** = 18 self-relative WORD offsets:
`0x134, 0x1D4, 0x274, 0x084, 0x2FC, 0x338, 0x374, 0x3B0, 0x3EC, 0x428, 0x524,
0x4E0, 0x45C, 0x498, 0x554, 0x590, 0x5CC, 0x608`.

**Per-model descriptor records** at `0x400035C0–0x400038FF` (0x40-byte each, a
`dc 00 XX YY` box-ID prefix, flags at record+0x18). Their flags:
`0x1F3F` (×4), `0x773F` (×4), `0x000F9007`, `0x00039807`, `0` (stubs).
**No descriptor anywhere in the ROM sets flags bit 17 (`0x20000`).**

### 3c. Flags → machine-state (USP) bit permutation (`MachineState_BuildFromDescriptorFlags` @ `0x4004133E`)
`ANDI.L #0x0000FFFF,D2` (keep the classifier-seeded low word `0x0204`), then a chain
of `BTST #b,D0 / BEQ / BSET #c,D2`, then `MOVEA.L D2,A1 / MOVE A1,USP / JMP (A4)`:

| descriptor flag bit (D0) | → machine-state bit (D2/USP) |
|---|---|
| 12 | 28 |
| **17** | **27** |
| 13 | 29 |
| 18 | 26 |
| 1 | 30 |

With `D0 = 0x1F3F`: bits 12,1 set → USP bits 28,30 set; bits 17,13,18 clear → USP
bits 27,29,26 clear. Result **`USP = 0x50000204`**.

### 3d. The monitor decision (live-traced)
At `0x40042E76` (`SerialDispatch_OnUspBit27`): `MOVE USP,A0 / MOVE A0,D2 /
BTST #27,D2 / BEQ 0x40042E8A`. **USP bit 27 == 0 → BEQ taken → SCC register-init
loop (`0x40042E92`) → SCC monitor poll (`TestMgr_SccReadCharA` @ `0x40042F6A`,
terminal loop around `0x40042AA4`).** The bit27-SET path jumps to
**`0x400416C0`** (`PostInterp_RomScanContinuation_UspBit27Set` — the normal POST
ROM-scan continuation).
The same USP-bit-27 test recurs at the master gate `0x4004115A` (`BTST #27,D2 /
BEQ 0x4004117A`, preceded by `BCLR #27,D7` @ `0x40041152`).

---

## 4. The central unsolved question (please focus here)

**No descriptor sets flags bit 17, so `MachineState_BuildFromDescriptorFlags`
*always* produces USP bit 27 = 0** — yet a real IIci boots normally. Therefore one
of these must be true; determining which is the key open problem:

1. **USP bit 27 is SET later** by a *hardware-gated* `BSET #27` somewhere between the
   descriptor build (~instruction 500) and the monitor branch (~14.4M). Our boot
   fails that hardware test (a chip reads wrong) so bit 27 stays clear. **Find that
   conditional `BSET #27,<USP-source>` and what hardware input gates it.**
2. **The monitor is reached via an earlier wrong branch** — i.e. a real IIci never
   reaches `0x40042E76` with this USP; an upstream POST decision (a chip read)
   diverts us there. Find the earliest branch where our boot diverges from a real IIci.

Also reconcile a static-vs-live discrepancy: a static consumer at **`0x40041094`**
gates on `D7 bit 27` (no-match flag) **and USP bit 29** (= descriptor bit 13, clear
in `0x1F3F` → an error path `ORI.W #0x1600,D7 / BSET #25,D7`), **not** USP bit 27.
The live trace shows the *monitor* gated on USP **bit 27** at `0x40042E80`. These may
be two different decisions — map both.

**Unknown semantics to resolve:** what capability does descriptor-flags **bit 17**
(→ machine-state/USP bit 27) actually represent? (FPU present? 32-bit-clean? a
specific box-ID / "continue normal boot vs enter test manager"?) The code treats it
as opaque. The other translated bits (12→28, 13→29, 18→26, 1→30) likely name the
same capability family — decoding any one names the rest.

---

## 5. Other verified landmarks

- `0x400008EE` — **`POST_RouteResult`**: `btst D3,D4` with `D3=5`, `D4=0x3900` →
  bit 5 of `0x3900` clear → **NORMAL** (machine class 2). This diag-vs-normal gate is
  **passed correctly** (the classifier-fix work landed; class 2 = NORMAL). It is NOT
  the divergence.
- `0x40004C1E` — the `rts` ending the **68030 PMMU-enable** routine (`pmove CRP/TC`
  ~`0x40004C02`). In some pre-determinism runs the return faulted under the freshly
  loaded page tables (the "PMMU stall"); with the RTC pinned the boot deterministically
  takes the monitor path and does **not** execute this rts. Revisit once the monitor
  divergence is fixed.
- The boot **classifier** earlier builds `D2 = 0xDC000204` (class-2 signature) via a
  VIA1 IER walking-bit probe (`~0x40003124`) + signature builder (`~0x4000321A`) +
  descriptor match (`~0x40002F72`) — but note §3a: the USP-descriptor path uses the
  hardcoded **default**, not this signature.

---

## 6. Chip-emulation audit results (our side, vs MAME — for context)

We audited the IIci's Mac-II-unique I/O chips against MAME for any read bit the POST
classifier could consume:
- **VIA1 (6522):** clean. IER bit-7-always-set-on-read ✓, IFR gate ✓, Port A strap
  `0xC7` ✓, Port B (RTC/ADB) ✓ — all bit-for-bit vs MAME.
- **ASC + SWIM:** clean. ASC version reg `0x00` (correct for `asc_type::ASC`) ✓,
  SWIM IWM↔mode-detect ✓.
- **RBV pseudo-VIA:** **one divergence** — registers `0x00` (Port B) and `0x01`
  (Config) should return **0** (handlers unbound on the real IIci, MAME
  `pseudovia.cpp:192-194`) but our emulator returns the **stale last-written value**
  (incl. bit 7, the NuBus-overlay bit). If POST folds RBV Port B into a signature,
  this feeds flipped high bits. (This is an emulator bug we may fix; mentioned so you
  know our reads of `0x50F26000` offset 0/1 are currently non-authoritative.)

If you can identify **which exact chip register/bit the boot reads to gate USP bit 27**
(per §4 option 1), that pins both the ROM semantics and the emulator fix.

---

## 7. Already-annotated Ghidra symbols (in the live DB)

`GETHARDWAREINFO` region, `HwDescriptorOffsetTable` @ `0x400032B4`,
`HwDescriptor_Default_IIci` @ `0x400033E8`, `HwDescriptor_Default_Flags_1F3F` @
`0x400033D4`, `MachineState_BuildFromDescriptorFlags` @ `0x4004133E`,
`SerialDispatch_OnUspBit27` @ `0x40042E76`,
`PostInterp_RomScanContinuation_UspBit27Set` @ `0x400416C0`,
`TestMgr_SccReadCharA` @ `0x40042F6A`, `POST_HardwareDetect` @ `0x4004142C`,
plus EOL comments on the `BTST #17 → BSET #27` boot-mode pair and the
`moveq #0,D2` default-path forcing.

---

## 8. How to live-verify on the emulator (tooling)

- Run: `dotnet … retrocore-cli --mcp --dap --machine macIIci` → DAP on `:4711`, CLI MCP on `:46000`.
- Boot is **deterministic** (RTC pinned). Monitor terminal at instruction
  **14,434,727**, `D7=0x01020104 D6=0x00007FA0`, PC `0x40842AA4`.
- **CPU trace ring** works but only on the **first DAP attach after a fresh host
  launch** — it does NOT survive `machine.reset` or reconnect (a known tracer-binding
  limitation). To trace from boot: launch host, connect, `setCpuTracing(enabled,ring)`,
  set a breakpoint, `continue`; the per-instruction lines stream as DAP `output` events
  (fine for short runs; a long unfiltered run floods/kills the socket — use a `pcFilter`).
- The captured 519-instruction boot-prologue trace (reset → first USP-build → master
  gate) was the source for §3; the USP build chain is:
  `0x40802F66 MOVE.L (-0x14,A0),D0`=0x1F3F → `0x4084134A..78` permute → `0x40841378
  MOVE.L A1,USP`=0x50000204.

---

## 9. §4 RESOLVED — it is the descriptor selection, NOT a later BSET (2026-06-08, session 2)

**Verified on real instructions (disassembled the gate regions) + an exhaustive
byte search for every static bit-27 op (`08 ?? 00 1B`, 36 hits):**

1. **Boot-vs-monitor polarity (both gates agree):** USP **bit 27 SET → normal
   boot** continuation (`0x416C0`); **CLEAR → serial monitor**.
   - `0x42E7C`: `btst #27,D2 ; beq 0x42E8A` — clear → SCC register-init → monitor;
     set → `jmp 0x416C0`.
   - `0x4115A` (master gate): `btst #27,D2 ; beq 0x4117A`. **Clear** falls through
     to `0x41160 move.w #0x12,D7w ; jmp 0x42E48` → display/monitor path; **set**
     takes `0x4117A` → `0x42E48` helper → `0x416C0` normal.

2. **There is NO hardware-gated `BSET #27` on the machine-state word.** The only
   writer of USP/machine-state bit 27 is the descriptor permutation at
   **`0x41354`** (`btst #17,D0 → bset #27,D2`). Every *other* `bset #27` in the
   ROM targets **D7** (the no-match / bus-error-trap-armed flag — `0x2F18`,
   `0x41138`, `0x41398`, and the DiagPOST NuBus probes), a different register.
   → **§4 option 1 is FALSE.** The fix is **not** a missing chip-gated `BSET #27`.

3. **→ It is the descriptor selection (§4 option 2 / the original "wrong
   classifier signature" theory).** Boot requires a descriptor whose flags set
   **bit 17**. Only two records have it:
   - `HwDescriptor_BootCapable_flags000F9007` @ **`0x37C0`** — flags `0x000F9007`,
     model-selector `[+0x12] = 0x0706`.
   - `HwDescriptor_BootCapable_flags00039807` @ **`0x3800`** — flags `0x00039807`.
   The four `0x1F3F` records (`0x35C0/3600/3640/3680`) have selector
   `[+0x12] = 0x0004`; the default `0x33E8` has flags `0x1F3F`. **None of the
   selected/default descriptors set bit 17 → USP bit 27 = 0 → monitor.**

4. **The pinned question (new focus):** the classifier builds signature
   **`D2 = 0xDC000204` (D2.w = `0x0204`)**, which matches the `0x1F3F` family —
   **not** the boot-capable `0x0706` record. So either:
   - (a) the IIci's correct signature is `0x0706` (→ record `0x37C0`, bit 17,
     boot) and our chip reads produce `0x0204` instead — i.e. a **classifier
     input bit is wrong** (build site: VIA1 IER walking-bit probe `~0x3124` →
     signature builder `~0x321A` → match `cmp.w [0x12,A1],D2w` `~0x2F30`). The
     **RBV pseudo-VIA stale-read bug (§6)** is the prime suspect feeding flipped
     high bits into the signature; OR
   - (b) `0x0204` is correct and the bit-17/boot path is selected by the D2≠0
     **hardware-match** branch in GETHARDWAREINFO that the `moveq #0,D2` default
     path bypasses — in which case find why the match path isn't taken.
   **Next step:** trace the live `D2.w` at the descriptor match (`~0x2F30`) and
   at the GETHARDWAREINFO that feeds the USP build, and compare to a real-IIci /
   MAME signature. Whichever chip bit makes our `D2.w` ≠ the boot-capable
   selector is the bug.

> **Caveat (per the "not all disassembled" warning):** large stretches of this
> path are still raw bytes in the DB (the classifier `0x3124`/`0x321A`, much of
> `0x41000–0x41400`, the descriptor records). This session disassembled the
> `0x4115A`/`0x42E76` gate fragments and `0x42E48`; the classifier and the
> descriptor-record internals still need `disassemble` passes before they can be
> read as instructions rather than hand-decoded bytes.

### 9.1 Classifier + descriptor record table fully decoded (session 2 cont.)

**Signature builder `0x321A`** (called from the default path at `0x2F66`):
builds `D1` = a hardware signature by reading **VIA1 Port A/B** (descriptor[+0x08]
= `0x50F00000`: vBufA `+0x1E00`, vDirA `+0x600`, vBufB `+0x00`, vDirB `+0x400`)
**and a second device at descriptor[+0x2C]** (= `0x50F02000` for the default
descriptor — a VIA-style port block), masked by descriptor bytes `[-0x0C..-0x09]`
(default = `10 00 C0 00` → VIA1 Port-A bit4, device-2 Port-A bits6-7).

**Selection `0x2F8A`:** `D0 = D1 & record[+0x20]; if (D0 == record[+0x24])` →
match → load `D2 = record[+0x10]`, `BCLR #27,D7`, dispatch.
Records are matched only when `record[+0x13] == D2.b` (class byte).

**Decoded record table @ `0x35C0` (0x40-byte records):**
| rec | class[+0x13] | flags[+0x18] | bit17 | mask[+0x20] | exp[+0x24] |
|---|---|---|---|---|---|
| 0x35C0 | 0x04 | 0x1F3F | no | 0x40000008 | 0x00000008 |
| 0x3600 | 0x04 | 0x1F3F | no | 0x40000008 | 0x00000000 |
| 0x3640 | 0x04 | 0x1F3F | no | 0x40000008 | 0x40000000 |
| 0x3680 | 0x04 | 0x1F3F | no | 0x40000008 | 0x40000008 |
| 0x36C0/3700/3740/3780 | 0x05 | 0x773F | no | 0x56000000 | 0x46/56/16/06000000 |
| **0x3800** | **0x05** | **0x00039807** | **YES** | 0x56000000 | 0x54000000 |
| **0x37C0** | **0x06** | **0x000F9007** | **YES** | 0x56000000 | 0x52000000 |

**KEY CORRECTION to §9.4:** the *default path* hardcodes the class byte
`D2.b = default-descriptor[-0x04] = 0x04`, and **every class-0x04 record has flags
0x1F3F (bit17 clear)**. So no matter what the signature is, the default path can
ONLY pick a bit17-clear descriptor → **USP bit27 clear → monitor**. A
boot-capable (bit17) descriptor is **class 0x05 (`0x3800`, box-ID `[+0x12]=0x0605`)
or class 0x06 (`0x37C0`, box-ID `0x0706`)** and is reachable ONLY via the
**first-level match** at `0x2F30` (`cmp.w (0x12,A1),D2w`) — i.e. when the **caller
enters GETHARDWAREINFO with `D2.w` = the IIci box-ID**, not `moveq #0,D2`.

**→ The real fork is the caller's D2 (box-ID) at GETHARDWAREINFO entry.** Our boot
enters with D2 = 0 (default class 0x04 → 0x1F3F → monitor). **Find the upstream
code that sets D2 = the IIci box-ID (likely `0x0605`/`0x0706`) and the hardware it
reads to compute it.** That box-ID/machine-identity read is the prime RBV suspect
(monitor-sense + machine-config bits live on the RBV on the IIci); device-2 in the
signature builder is also a VIA/RBV-style block at `0x50F02000`.

### 9.2 CONVERGENCE — USP bit 27 is a symptom; the real bug is Phase-14a MMU init

Traced **all three** callers of GETHARDWAREINFO (`0x2F18`): `0x2E26` (POST_Main),
`0x000000C2` (HW_Init_Phase2), `0x41436` (POST_HardwareDetect wrapper). **Every one
does `moveq #0,D2` (or re-enters with `D2 = USP`, whose low byte is `0x04`).** So
the classifier is *deterministically* class-04 → flags `0x1F3F` → **USP bit 27 = 0
is the NORMAL IIci state**, not a fault. The bit-17 descriptors (`0x3800`/`0x37C0`,
classes 0x05/0x06) are for *other* boxes and are unreachable on this path. The
bit-27 gates (`0x42E76`, `0x4115A`) live in the **test-manager / crash sub-path**,
which a normal boot does **not** traverse. **§3d/§4's "set bit 17 to boot" framing
is therefore a dead end — retract it.**

**What actually happens:** `HW_Init_Phase2` (`0x000000B8`) is the normal boot path.
Right after the (harmless) class-04 `GETHARDWAREINFO`, it runs the real init via
`bsr`: `0x0FE` ReadCPUType, `0x102` ReadBoardRevision, `0x106` slot-mgr,
**`0x10A bsr.w 0x400042FE` = Phase-14a MMU init**, … `0x42FE` does the 68030
`pmove CRP/TC` and ends with the **`rts` at `0x4C1E`**. That `rts` faults under the
freshly-loaded page tables → exception → crash/test-manager handler
(`SadMac_EarlyPostCrash` `0x42922`) → SCC monitor (`0x42AA4`). I.e. the monitor is
**where the MMU fault lands**, not a classification decision.

**→ CORRECTED ROOT-CAUSE FOCUS: the 68030 PMMU translation set up at
`0x400042FE` (Phase 14a), specifically the return through `rts` @ `0x4C1E`.** Our
page-table walk mistranslates the supervisor return address (or the stack), so the
`rts` faults. This is the same "PMMU stall" the checkpoint tracer flagged at the
very start. Fix the MMU emulation / the page tables the ROM installs there; the
descriptor/USP/RBV-signature thread is not the boot blocker.

(The RBV pseudo-VIA stale-read bug from §6 is still a real emulator bug worth
fixing — it corrupts the class-04 signature record selection — but it does NOT
change boot-vs-monitor.)

### 9.3 LIVE deterministic path traced — corrects §9.2 (RBV is on the critical path)

A live distinct-PC trace from `POST_RouteResult` (`RealRom_PostRoute_To_Stall_DistinctPcPath`)
shows the **deterministic** (RTC-pinned) boot does **NOT** reach `HW_Init_Phase2`
(`0xB8`) or the MMU enable (`0x4C00`). **§9.2's "MMU init is the root cause" is
therefore wrong for the deterministic boot** — the `0x4C1E` MMU `rts` fault is a
*separate, non-deterministic* mode (RTC-pinning avoids it). Actual path:

```
0x8E0 POST_RouteResult → NORMAL branch (0x8FA/0x900, computed jmp)
  → 0x41118  (moveq#0 D7/D6; set VBR; A5=SP)
  → 0x4132E  SysInit_ConfigFromHW
  → 0x4142C  POST_HardwareDetect  → computed jmp →
  → 0x2F18   GETHARDWAREINFO (D2.b==0 → default path 0x2F52)
  → 0x2F60   computed jmp → 0x3064 → 0x3124 POST_WalkingBitProbe
  → 0x321A   POST_BuildHardwareSignature   ← reads VIA1 (0x50F00000) + device-2 RBV (0x50F02000)
  → 0x3266…  signature match → USP built (class-04, bit27=0)
  → 0x4115A  master gate (USP bit27=0) → 0x4117A
  → 0x411B0  btst #0,(RBV+0x1E00)  ← RBV MONITOR-SENSE
  → 0x411E0  move.w #1,D7w; jmp 0x44690 (ROM checksum = DiagPOST test 0x01)
  → DiagPOST gauntlet → SCC Test-Manager monitor (0x42AA4) @ ~14.4M instr.
```

**Note:** this path enters the test machinery via `0x411E0 → 0x44690` (the
`0x41xxx` route), **not** via `DiagMonitor_Entry` (`0x434E4`). That is why
`MacIIci_POST_Checkpoints.md`'s gauntlet checkpoints (keyed to the `0x434E4`
dispatch PCs) showed all-`[ ]` even though the boot does run the checksum — there
are two entries to `0x44690`; the deterministic boot uses the `0x41xxx` one.

**RBV is on the deterministic critical path in TWO places:**
1. `0x321A` `POST_BuildHardwareSignature` reads the RBV (device-2 @ `0x50F02000`,
   Port-A bits 6-7) into the classification signature.
2. **`0x411B0` reads the RBV monitor-sense bit (`RBV+0x1E00` bit 0)**, which (with
   the class byte) decides whether boot enters the DiagPOST gauntlet.

**→ Corrected next step:** trace/verify these RBV reads live vs MAME — the
monitor-sense value at `RBV+0x1E00` bit 0 (consumed at `0x411B0`) and the device-2
reads at `0x50F02000` (consumed at `0x321A`). Fix the RBV pseudo-VIA stale-read
(should return 0 / authoritative values). Separately, the `0x4C1E` MMU `rts` fault
and the RTC/ADB non-determinism are their own bugs.

### 9.4 LIVE: the PA0 gate is NOT the divergence — ROM checksum PASSES (corrects §9.3 / kernel-team "one bit")

`RealRom_Capture_Pa0Gate_And_RomChecksumResult` captured the actual values:

```
PA0 gate @0x411B0: 0x50F01E00 = 0xC7 (PA0=1), DDRA = 0xC0 → bne 0x411E0
ROM checksum @0x411FC: D6 = 0x00000000 → PASS → continue normally at 0x41202
```

- `0x50F01E00` decodes to **VIA1 Port A** in MAME too (`maciici.cpp` map line 411;
  RBV is at `0x50024000`), and MAME's `via_in_a` = `0xC7` (PA0=1). Our MOS6522
  Port-A read is correct (`(DDRA&ORA)|(~DDRA&PortAInput)`, `MOS6522VIA.cs:313-319`),
  DDRA=`0xC0` so PA0 (bit0) is an input reading the strap `1`. **MAME reads the
  same `0xC7`/PA0=1 here and boots → PA0=1 → `0x411E0` is the NORMAL path.**
  **Do NOT change the strap to `0xC6`** — it would diverge from real hardware.
- `0x411E0` enables cache + runs the **ROM checksum** (`0x44690`); it **PASSES**
  (`D6=0`) and execution continues normally at **`0x41202`** (not the monitor).

**→ The monitor divergence is DOWNSTREAM of `0x41202`.** The whole PA0 / USP-bit27
/ descriptor thread is *not* the boot blocker. Next: PC-trace from `0x41202`
forward to the first instruction whose behaviour depends on a chip read we get
wrong, comparing branch-for-branch against the MAME 0.244 IIci oracle
(`F:\Prog\Mame_0244`, `-debug -debugscript`; same `368CADFE` ROM).

### 9.5 LIVE: monitor entry is the `0x42E76` USP-bit27-CLEAR gate (after checksum passes)

`RealRom_TraceLastPcsBefore_SccMonitorEntry` (deterministic, monitor reached at
exactly **14,434,726** instr) shows the PCs immediately before the monitor are all
inside **`SerialDispatch_OnUspBit27` (`0x42E76`)**: the `0x42E92→0x42E9E` SCC
register-init loop (writes the init table to SCC `(0x2,A3,D3)`), then `0x42EA0`
`bset #17,D7`, then `TestMgr_SccReadCharA` (`0x42F6A`) — i.e. the **USP bit27 = 0
arm** (`0x42E80 beq 0x42E8A`).

So the full deterministic chain is now end-to-end:
```
… checksum @0x44690 PASSES (D6=0) → continue @0x41202
   → (≈13M instr of further POST) →
   0x42E7C btst #27,D2(=USP) ; USP bit27 = 0  → 0x42E8A SCC-init loop → SCC monitor (0x42AA4)
```
USP bit 27 = 0 is the deterministic class-04 result (every GETHARDWAREINFO caller
does `moveq #0,D2`; §9.1/§9.2). **So if MAME runs the same ROM and also computes
bit27 = 0, the only way MAME avoids the monitor is by NOT REACHING `0x42E76` on the
boot path** — i.e. a real IIci diverges from our path somewhere between `0x41202`
and the entry to `0x42E76`, onto the OS-boot path, while ours falls into the
test-manager. **That divergence (a chip read between `0x41202` and `0x42E76`) is the
bug.** This is the region to diff against MAME. Reference script:
`DOCS/mame_iici_branch_trace.md`.
