# MON / MICFU path ledger — who actually answers each message

When a program on an ND-500 or ND-5000 makes a SINTRAN monitor call, the ND-100 and the ND-500 exchange messages. This page says for
each message who answers it: the attached processor, real SINTRAN, or the emulator itself.

**The status that matters most is not FAKED. It is CONDITIONAL** — a path that is real when a CPU is
attached and a canned answer when it is not, because *from SINTRAN's side the two are
indistinguishable*. The servicer says so itself, at the 3MONCO arm:

> *"a restart that is DECLINED still gets answered below as though it succeeded, so from SINTRAN's
> side 'resumed' and 'quietly not resumed' look identical — it just sends another one."*

---

## 1. Vocabulary

| status | meaning |
|---|---|
| **REAL** | The servicer performs the hardware's actual work (a real memory copy, a real PST walk). |
| **FORWARDED** | Handed to the attached CPU or to real SINTRAN. This is the status the project goal is written in terms of. |
| **CONDITIONAL** | REAL on one path, canned on another — usually "if `ProcessHost != null` and the CPU accepts". **The dangerous class: indistinguishable from success at the caller.** |
| **DECLINED-BY-DESIGN** | Answers `5ERANSWER(4)`, because the real hardware also refuses. A refusal that matches hardware is correct behaviour, not a gap. |
| **ABSENT** | No arm and/or no enum member. The default arm **throws** rather than answering — deliberate, see §3. |
| **UNVERIFIED** | Listed for completeness; the arm was not read line by line. **Not a status claim.** *(No row carries this any more — all 22 were read on 2026-08-28. Kept in the vocabulary because the honest thing to do with a new MICFU is mark it UNVERIFIED rather than guess.)* |

Generation matters: several arms behave differently for `Nd500Generation.ND500` and the ND-5000, and
a status that is silent about generation is a status that is wrong for one of them.

---

## 2. The ledger

Keyed on **MICFU octal** and **enum member name**.

> `TestND500_MonPathLedgerIsComplete` checks that every `N5MicroFunction` has a row, that every row names a member that exists, and
> that every `case` arm of the servicer is declared here. It does not check that a status is true.

| MICFU | enum member | ND-500 | ND-5000 | status | who answers |
|---|---|---|---|---|---|
| `01` | `ReadMicroVersion` | yes | yes | **REAL** | servicer — answers version + CPU-parameter halfword. The watchdog heartbeat; a burst of these means time passed, nothing more. |
| `05` | `MessageToSwapper` | — | — | **DECLINED-BY-DESIGN** | answers `5ERANSWER`, matching the real microcode (dispatches to `MSG_ILLEG`). |
| `10` | `DataMemoryRead` | **REAL** | REAL | **REAL (both)** | ND-5000: `PerformOctobusBlockCopy`. **ND500: ALSO IMPLEMENTED** — `Nd500MicrocodeServicer.cs:2043`, the `3RMED` arm that reads ND-500 data memory in process context into the ND-100 com-buffer. **CORRECTED 2026-08-29:** this row said "NOT MODELLED / not handled / answers 5ERANSWER" and was stamped *Verified 2026-08-28*. It was already false when stamped — the arm's own comment describes the 5ERANSWER behaviour as the FIXED bug (*"measured 132,042 identical DMEMRD messages on LED-FORTRAN-A01, which is the whole MON 50B stall"*). Caught by a cross-lane MICFU census: the classic lane emits 132 DMEMRD in a run that COMPLETES, which a declined function could not do. |
| `11` | `DataMemoryWrite` | **REAL** | REAL | **REAL (both)** | mirror of `10` — `Nd500MicrocodeServicer.cs:2233`. **CORRECTED 2026-08-29** for the same reason as `10`; the previous "ND500 unmodelled, answers 5ERANSWER, Verified 2026-08-28" was stale. |
| `12` | `CacheControl` | yes | yes | **REAL** | servicer — answered; the hardware's cache op has no emulated state to change. |
| `13` | `ResidentRead` | yes | yes | **REAL** | servicer. |
| `14` | `ResidentWrite` | yes | yes | **REAL** | servicer. Previously DROPPED silently as an unknown MICFU — a fixed gap, kept here as the reason the default arm now throws. |
| `16` | `ExamineRegister` | yes | ERANSWER | **CONDITIONAL (generation)** | ND-500 answers; ND-5000 declines, matching hardware. |
| `17` | `DepositRegister` | yes | ERANSWER | **CONDITIONAL (generation)** | as above. |
| `20` | `RegisterRead` | — | — | **DECLINED-BY-DESIGN** | `5ERANSWER`, matching microcode A30 @014261. |
| `21` | `RegisterWrite` | — | — | **DECLINED-BY-DESIGN** | as above. |
| `22` | `StartProcessZero` | yes | yes | **REAL** | servicer. |
| `23` | `StartProcess` | yes | yes | **FORWARDED** | loads the process context into the attached CPU and runs it. Shares its arm with `TrapContinue`. |
| `24` | `MonitorCallContinue` | yes | yes | **CONDITIONAL** ⚠ | **`ProcessHost != null` AND `OnMonitorCallRestart` accepts → FORWARDED** (message stays WAITING, answered at the next stop, returns false). **Otherwise → `understood = true`, an immediate canned answer** marked in-source as `// pre-CPU placeholder`. Counters `MonitorCallRestartsSeen` / `MonitorCallRestartsTaken` exist precisely so the two can be told apart — **read both; `Seen > Taken` means restarts are being answered without running.** |
| `25` | `TrapContinue` | yes | yes | **FORWARDED** | shares the `StartProcess` arm `[V]`. |
| `26` | `WaitMonitorCall` | yes | yes | **CONDITIONAL** ⚠ | the 3MONCO restart plus a bounded block copy of answer data into process memory before EXECUTE. Same placeholder fallback as `24`, same indistinguishability. |
| `27` | `FileTransfer` | — | — | **DECLINED-BY-DESIGN** | `5ERANSWER`, matching hardware. |
| `30` | `PhysicalRead` | REAL | REAL | **REAL** | ND-500: real PST walk (microcode `011433B`, shares `TryResolvePhysicalSegmentAddress` with PHYSWR). ND-5000: `PerformOctobusBlockCopy`. |
| `31` | `PhysicalWrite` | REAL | REAL | **REAL** | mirror of `30` (microcode `011453B`). |
| `34` | `Mono` | ANSWER-ONLY | **REAL** | **CONDITIONAL (generation)** ⚠ | **A NAMESPACE COLLISION, verified 2026-08-28.** `3MONO` = 0o34 on the ND500 *and* `IMEMRD` = 0o34 in the B30 octobus copy family. ND-5000: dispatches to a real direction-fixed block copy (`PerformOctobusBlockCopy`, addrA -> addrB), proven byte-exact by the microword CPU's IMEMWR/IMEMRD round-trip. **ND500: `understood = true` and NOTHING ELSE — answered without any work done.** |
| `35` | `InstructionMemoryWrite` | not modelled | REAL | **CONDITIONAL (generation)** | ND-5000 real copy; ND-500 arm explicitly `understood = false` — *"IMEMRD and friends still unmodelled on classic"*. |
| `44` | `ReadPRegister` | stub | stub | **FAKED** ⚠ | **Verified 2026-08-28: the entire arm is `understood = true; break;`.** It is named "read the P register" and it reads nothing, returns nothing, and touches no message field — it just answers ANSWER(3). Any caller asking the ND-500 for its P register is told the request succeeded and gets whatever was already in the slot. This is the clearest FAKED path in the table. |
| — | *(no `InstructionMemoryRead` member)* | — | — | **not a hole** | **CORRECTION 2026-08-28.** An earlier version of this table claimed "36B IMEMRD is ABSENT and would throw". That was wrong twice over: IMEMRD is **0o34**, which IS handled — as the `Mono` member, above — and decimal 36 is `ReadPRegister` (0o44). I had read a decimal enum value as an octal MICFU. There is no missing instruction-memory-read path. |

### The two entries to check first when asking "who answered the MON calls?"

`24` **`MonitorCallContinue`** and `26` **`WaitMonitorCall`**. Everything else is either really doing
the work or really refusing. These two are the only paths that can *look* like a serviced MON call
while nothing ran.

**The check is already instrumented, so use it instead of reasoning:** `MonitorCallRestartsSeen`
versus `MonitorCallRestartsTaken`. Equal means every restart reached a CPU. `Seen > Taken` means the
difference was answered by the emulator.

---

## 3. Why the default arm throws instead of answering

An unknown MICFU answered with `5ERANSWER` is not a quiet gap —
SINTRAN retries it, so it becomes an infinite retry loop that burns a whole run and announces itself
as something else entirely. The throw is
deliberate; do not "fix" it into an answer.
