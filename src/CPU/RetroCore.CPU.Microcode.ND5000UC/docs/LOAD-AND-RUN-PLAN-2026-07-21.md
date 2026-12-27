# ND-5000 load-and-run over octobus — implementation plan (2026-07-21)

Goal: the end-to-end demonstration the whole microcode-CPU effort is aiming at — **load a macro
program into the ND-5000 over the octobus mailbox, then START it and watch it execute**, all by
ticking the real B30 microcode. This is the natural next milestone now that the block-copy family
is done (see `PLAN-PHASES-2026-07-21.md` Phase C update + memory `nd5000-mailbox-copy-engine.md`).

Evidence grades: **[V]** verified/executed, **[M]** manual, **[D]** derived, **[OPEN]** unknown.

---

## What already works (the two halves that must meet)

1. **Load** — the copy handlers (RESIWR/IMEMWR/DMEMWR) move real guest memory byte-exact `[V]`.
   A macro program (bytes) can be written into ND-5000 memory by sending copy messages.
2. **Boot + mailbox servicer** — cold boot to IDLE, ACTIVATE walk, MICFU dispatch, answer+doorbell
   all tick clean `[V]` (`BootTests`, `MailboxIdleTests`).

The missing seam between them is the **process context-load**: `MSG_START` (0o23) →
`CPU_AVAIL?` → `NEWCNTXT` → `EXECUTE`. Today START throws only "opcode 0 at P=0" because no valid
context/PCB is configured, so `EXECUTE` fetches from empty memory.

---

## The context path — decoded from B30 (read 2026-07-21)

- `NEWCNTXT` (014660): `SC12 := SRF11` (current context id); `SRF17` = requested context id.
  If unchanged → `NEWCNTXT2` (skip). If changed → `CNTXTSAVE` (dump old) then `CNTXTLOAD` (load
  new). `[V read of the microcode; D for the SRF11=current / SRF17=target naming]`
- `CNTXTSAVE` (014666-…): scales the context id `×256` via four `ALU,A+B,*2` steps (→ **PCB is
  256 bytes per domain** `[D, matches ND500 MMU spec]`); PCB base `= ctx×256 + SC13` where SC13 is
  a global PCB-area base loaded from an SRF cell `[D — cell OPEN]`; `D,DAC,DPA` sets the pointer.
  Then `WR,POF` writes, in order, at word offsets 0x04,0x08,0x0C,0x10,0x14…: `P, L, SC5, SC6,
  X1, X2, X3, X4, A1, …` `[V write order; D for which saved reg is which]`.
- `CNTXTLOAD` (inverse): `RD,POF` reads the same PCB layout back into `IAC,P`, `IAC,L`, the X/A
  registers, etc. `[to be read in detail — same offsets expected]`
- `EXECUTE` (014636): `AAP1/AAP2,CLEAR`; `SET_RUNNING`; load IC / `SPEC,MOD` (cache-inhibit and
  mode from the domain); `LOADLA` at `IAC,P` to prime the look-ahead; `G,TOOPS` / `G,OOPS` fetch
  the first instruction; `ENA_IC`. Then the normal macro fetch/dispatch loop runs the loaded code.
  `[V read]`

Everything reads/writes the PCB through the **same `RD,POF`/`WR,POF` physical path the copy engine
already exercises** — so no new memory machinery is needed, only the correct PCB geometry + the
global base cell.

---

## STATUS 2026-07-21 — LR-1/LR-2/LR-3 DONE. Load-and-run WORKS.

Achieved and validated (`MailboxStartTests.Start_LoadsContext_AndExecutesLoadedProgram`, 116/116
green): a `MSG_START` (0o23) message loads a process context from a hand-built PCB and EXECUTE runs
the loaded macro program — X1 preset to 0xDEADBEEF in the PCB is cleared to 0 by the loaded `1 CLR`.
This is the full path: **octobus START → NEWCNTXT → CNTXTLOAD → EXECUTE → macro execution.**

Pinned geometry [V, both from microcode read and confirmed by the passing test]:
- **PCB base = SRF17 × 256 + 0x800** — the `×256` is four `A+B,*2` in CNTXTLOAD; `0x800` is the
  `OFFSET` constant (`000020`, `LARG 0o4000`). NOT an SRF cell (that open item is resolved).
- **SRF17 = X5CPU + 1** (dispatch prologue `015211`, `SRF17 := SC4+1`, SC4 = X5CPU message field).
- **PCB word offsets (byte, via ORCON-4 convention):** +0x00 P, +0x04 L, +0x08 SC5, +0x0C SC6,
  +0x10..0x1C X1..X4, +0x20..0x2C A1..A4, +0x30..0x3C E1..E4, then the PS/DOM/MOD block.
- **Offset convention:** an ADACT read/write with `ORCON=n` targets `EA + (n-4)` bytes — verified
  against both the copy engine (RESIWR `ORCON=0x12` → msg+14) and CNTXTLOAD.
- Set `SRF11` sign bit (no current process) to skip CNTXTSAVE on the first START.
- The demo program is POF-reachable (physical P), so LR-4 (MMS) was NOT needed to run it.

Remaining: **LR-4** is evidence-blocked (below); **LR-5** (oracle API) needs a design decision on
transport/protocol — a separate effort, not autonomously completable.

## Phases

### LR-1 — Pin the PCB geometry + the global base cell  [DONE]
- Read `CNTXTLOAD` and the rest of `CNTXTSAVE` fully; tabulate every PCB word offset ↔ register.
- Identify the SRF cell that feeds `SC13` (the global PCB-area base). Empirically: trace a START
  with a hand-set SRF17 and watch where `D,DAC,DPA` points (the calibration-instrument method that
  pinned the copy geometry).
- Deliverable: a byte-exact PCB layout table `[V]` + the base cell `[V]`.

### LR-2 — Build a valid PCB by hand + drive CNTXTLOAD  [DONE]
- Subsumed by LR-3: `MailboxStartTests` builds the PCB and drives CNTXTLOAD; X1 loads from the PCB.

### LR-3 — First instruction executes  [DONE]
- `MailboxStartTests.Start_LoadsContext_AndExecutesLoadedProgram`: START → context-load → EXECUTE
  runs a loaded `1 CLR`, clearing the PCB-loaded X1. Terminated with a NOOP (0x03) field.
- Follow-up DONE: `MailboxStartTests.Load_ProgramViaImemwr_ThenStart_RunsIt` chains the two
  milestones — a real **IMEMWR octobus message** block-copies the program from a staging buffer
  into I-space (no direct memory write), then a **MSG_START** loads context and EXECUTE runs it.
  This is the full ND-100 → ND-5000 path: LOAD over octobus, then RUN over octobus. 117/117 green.
- Follow-up (optional, still open): add a clean stop via the MON/soft-OCB path instead of a NOOP field.

### LR-4 — MMS wiring for real addressing (may be required by LR-3)  [M/OPEN]
- If the loaded program uses virtual addresses, `EXECUTE`'s fetch needs the `MmsUnit` wired into
  the tick (Phase A). Depends on the `MM,PSTP`/`MM,PUWP` root semantics `[OPEN]`. If the demo
  program uses only physical/POF-reachable addresses, LR-3 can land before LR-4.

### LR-5 — Oracle API surface  [M-L]
- With execution working, expose a step/execute API so the ND-5000 microcode CPU can be used as an
  instruction oracle over a transport (the nd500x telnet/DAP frontend is the precedent — see
  `~/repos/nd500x/src/frontend/nd500x/nd500x_telnet.c`, `src/debugger/dap_adapter.c`), mirroring
  the ND-100-vs-ND-110-microcode validation setup.

---

## Risks / open items
- **[OPEN]** the global PCB base SRF cell (LR-1) — pin empirically before building the PCB.
- **[OPEN]** `MM,PSTP`/`MM,PUWP` MMS root semantics (LR-4) — only blocks virtual-addressed programs.
- **[OPEN]** `CPU_AVAIL?` gate — START first checks CPU availability (015671-73); confirm the
  emulator satisfies it (it reached MSG_START in the sweep, so the gate likely passes, but verify).
- Keep the loaded demo program POF-reachable to decouple LR-3 from LR-4.

## Method
Same empirical loop that landed the copy engine: drive the real message through the mailbox harness,
trace reads/writes + registers, root-cause each throw/silent-wrong against the microcode, fix,
validate with an asserting test. Never guess undocumented fields — mark `[OPEN]` and pin by trace
or manual.
