# ACCP machine — forward plan, value-ordered

Successor to `ACCP-MACHINE-PLAN-2026-07-30.md`, which records phases 1-9 (all done except
phase 10) and stays the reference for what was already carved. **This file is only the work
that remains**, ordered so that the thing which unblocks the most comes first.

Ordering rule used here: a phase goes earlier if (a) later phases cannot be *trusted* without
it, or (b) later phases become materially cheaper after it. Raw "how interesting is it" does
not move a phase up.

Current state carried forward: boot reaches the `ACCP:` prompt on real `octo.bin`, MFbus
discovery completes (`CPU model: ND-5900`), 76 tests green when fixtures are run separately.

---

## Phase A — make the test suite trustworthy again

**Why first:** everything below is reported as "N/N green". One full-suite `dotnet test` run
crashed the host after 22 tests, and each fixture passes alone. Until that is understood, every
green number in this document is a claim about *fixtures run separately*, which is a weaker
statement than it sounds. This phase blocks the credibility of all the others, and nothing
else blocks it.

| # | Task | Done when | Status |
|---|---|---|---|
| A1 | Reproduce the crash deliberately — run all Accp fixtures in one invocation, repeatedly | A written yes/no, with the run count behind it | **DID NOT REPRODUCE** (see below) |
| A2 | If it reproduces: bisect by fixture pair | The minimal failing fixture set is named | not applicable yet — nothing to bisect |
| A3 | Identify the mechanism | Stated with evidence, or recorded as still unknown | **new evidence, old hypothesis weakened** |
| A4 | Fix, or record it in the fixture's doc comment | Full suite green twice in a row in one invocation | in progress |

### A1 result — it did not reproduce (2026-08-02)

One clean invocation of the whole fixture set: **82 passed, 0 failed, 9m20s, exit 0**. No
host crash. That is one run, so the honest statement is *"not deterministic"*, **not**
*"fixed"* — a single green run cannot distinguish "was never real" from "intermittent".

### A3 — the old hypothesis is weakened and a better-evidenced one appeared

The earlier plan's hypothesis was *memory pressure from many live `AccpMachine` instances*.
That was always untested, and nothing in these runs supports it: the suite constructs the
same number of machines in the green runs as it did in the crashing one.

What actually turned up, from `Win32_Process` while the suite was running:

```
testhost 84824  E:\Dev\Ronny\RetroFS\tests\RetroFS.Tests\...          09:09:35
testhost 66644  ...\Machines.Accp\tests\...   (parent 49088 ALIVE)    09:09:59
testhost 54048  E:\Dev\Repos\Ronny\RetroCore\Emulated.Tests.ND500\...09:11:08
```

**Three test hosts from three different projects were live at once, one of them a second,
concurrent run of the Accp test project itself.** A build issued during that window failed
with `MSB3027` / `MSB3021` — `bin\Debug\...Tests.dll` locked by the other run's testhost.

So the candidate mechanism is **concurrent invocations of the same test project contending
for the same `bin\Debug` output**, not memory. This box runs several agents and the user's
own work simultaneously, so that situation is normal here rather than exotic.

**Flagged as UNVERIFIED.** This explains the *lock* failures observed directly today. It is
a plausible but unproven explanation of the *original* host crash, which was not observed
again and whose conditions were never recorded. Do not write it up as the cause.

**Practical consequence regardless of the crash:** a full-suite timing claim is only
meaningful if nothing else is running against the same output directory. Worth checking
`Get-CimInstance Win32_Process -Filter "Name='testhost.exe'"` before trusting a
"76/76 in N minutes" number.

---

## Phase B — observability: make the card narrate itself

**Why second:** phases C, D and E are all "figure out what the firmware does with a message".
Every one of them is cheaper once the card can be watched from the outside and from the inside.
This is the biggest force multiplier left, and two of its three tasks are small.

| # | Task | Done when | Blocks |
|---|---|---|---|
| B1 | ~~Turn on the receive-path trace gated by the debug flag at `0x001143B4`.~~ **ALREADY DONE** — the phase-9 work built it. `AccpOctobusTraceTests` arms it via `TRACE-COMMUNICATION-DATA` / `YES`, asserts the flag at `0x001143B4`, and asserts the firmware's own `" to ACCP"` / `"from ACCP"` frame narration | done | — |
| B2 | ~~Wire `Machines.Accp` into `retrocore-cli`.~~ **ALREADY DONE** — the `<ProjectReference>` is line 68 of `src\Apps\RetroCore.Cli\RetroCore.Cli.csproj`, and the class carries `[Machine(Id = "accp", …)]` with a parameterless ctor | done | — |
| B3 | Decorate every chip on the ACCP bus and register it for discovery | see below | E (exploration) |

**Correction, 2026-08-02:** the plan overstated this phase. B1 and B2 were already
complete when it was written; only B3 was real. Checked, not assumed — the trace flag is
asserted in `AccpOctobusTraceTests.cs`, and the ProjectReference is in the runner csproj.

**What B3 actually needed, and why it was invisible.** Every device on this machine goes in
through `MemoryBuilder.Device(...)`, which installs it in the address mapper but — unlike
`MemoryBuilder.Chip<T>(...)` — does **not** call `RegisterChipForDiscovery`. So the card
compiled, booted and passed all 76 tests while reporting *"No chips on the attached machine"*
to anyone who opened it in the Cli. Nothing threw and nothing looked wrong; the capability
was simply absent.

Landed:

 - `[Chip]` identity on `AccpStatusPort`, `AccpSignatureReadPort` and `AccpLoggingStub`.
 - `[ChipRegisterMap]` on the two ports that have carved registers, wiring the existing
   `AccpTransactionStatus` / `AccpHandshakeStatus` `[Flags]` enums into `chip.read`'s
   bit decode. Register enums live in `AccpStatusPortRegisters.cs` and
   `AccpSignaturePortRegisters.cs`.
 - **No register map on `AccpLoggingStub`, deliberately.** A stub covers a 64 KB window for
   hardware nobody has carved; naming registers there would put invented names in front of a
   user and imply the window is understood. A test asserts the *absence*.
 - `PeekByte` overrides on both side-effecting devices, using the single-implementation
   `bool peek` pattern. This is not cosmetic: a live read of the signature port's low byte
   advances the burst index and can disarm it, so a `chip.read` during the sixteen-word burst
   would change the CPU model class the firmware derives *purely by being looked at*. The
   stub's ring is the raw material for the `0x220000` census, so a debugger read that
   appended an entry would corrupt that data invisibly.
 - `bus.RegisterDevice(...)` for the DUART, OBCON, status port, signature port and every stub.
 - `AccpChipDiscoveryTests` (6 tests) locking all of the above, including both
   peek-doesn't-mutate contracts.

---

## Phase C — CMD-3 traffic: make the card *do* something for SINTRAN

**Why third:** this is the first phase that extends what the machine can do rather than what we
know about it. The CMD-3 channel (SINTRAN → ACCP, the 319-byte buffer) is currently exercised by
**no test at all** — it is the largest untested surface on the card. Phase B makes each attempt
observable; without B1 a failure here is silent.

| # | Task | Done when |
|---|---|---|
| C1 | Model `CON5IDENT` ("alive" / connect-ident). Shortest of the two, targets `OMDACCP`, and a reply proves the whole path end to end | A test sends it and asserts the card's reply bytes |
| C2 | Model `XRS5CPU` ("Reset CPU"). Named, short, same target | A test sends it and asserts the observable effect, not just that it did not crash |
| C3 | Exercise the 319-byte buffer at its boundaries — empty content, maximum content, one byte over | Three tests; the over-length one asserts the firmware's own refusal, whatever that turns out to be |

**Do not** invent a reply the firmware does not produce in order to make a test pass. If the
card does not answer, the test asserts that it does not answer, and the gap stays visible.

---

## Phase D — close the `0x03` question

**Why fourth:** it is a single well-defined unknown, already substantially corroborated, and it
is *blocked on nothing but observability*. Doing it after B1 and after C1 means the frame path is
both traceable and exercised, so the experiment is cheap. Doing it now would mean re-deriving
that setup.

| # | Task | Done when | Status |
|---|---|---|---|
| D1 | Design an experiment that distinguishes the hypothesis from its alternatives | Written down with what each outcome would mean, *before* it is run | **done** — `AccpDiscoveryContentByteTests` |
| D2 | Run it | Recorded as PROVEN with evidence, or as still open with the surviving alternatives | **done — still open, field narrowed** |

### D1 — the three readings, and what each predicted

Written before running. The card's station number is the one genuinely configurable part of
its identity (`AccpMachineConfig.StationNumber`, standing in for the controller's WOI setup
write), so varying it separates the readings:

| Reading | Prediction if right |
|---|---|
| (a) the card's own OMD/CMD number | byte 0 stays `0x03` at every station; byte 1 tracks the station |
| (b) station-derived | byte 0 CHANGES with the station |
| (c) a per-message opcode | byte 0 differs BETWEEN the requests of one scan |

### D2 — result (2026-08-02)

Stations `0x10`, `0x15`, `0x1F` swept; the scan also observed in full with the peer silenced.

```
station 0x10  request 0  content=[ 03 10 ]
station 0x15  request 0  content=[ 03 15 ]
station 0x1F  request 0  content=[ 03 1F ]

discovery requests seen: 6      (peer not answering, so the card walks the whole range)
  request 0..5: [ 03 10 ]       all six identical
```

 - **(b) is eliminated.** Byte 0 held at `0x03` across all three stations while byte 1 tracked
   the configured station exactly (masked with `0x1F`, as firmware 0x1260 does).
 - **(c) is eliminated.** All six requests of one scan carry a byte-identical content. This
   agrees with the static fact that `move.b #imm,(0x16,A6)` has exactly one site in the whole
   ROM — one site with one immediate is not a vocabulary.
 - **Bonus, not planned for:** all six requests carry byte 1 = `0x10`, the card's OWN station —
   not the station being addressed, which varies in the frame header. So byte 1 is confirmed
   as the card announcing itself, which is what the `[0x03][station]` = "announcement" reading
   requires.

### It is STILL NOT PROVEN, and this must not be written up as if it were

The field is narrowed to (a) and left there. **Showing a byte is a fixed property of the card
does not show WHICH fixed property it is.** `0x03` being constant is equally consistent with
"the ACCP's OMD number", "a protocol version", "a message-class tag" and several other fixed
values that happen to equal 3.

Proving (a) needs something that observes an MFbus controller *parsing* the byte — the Octobus
Driver Programming Guide (DVT, 15 Oct 1986) or a second card's ROM. **Neither is in this
repository**; `OctobusAccp\eprom\51200J.bin` / `51201J.bin` are the two halves of `octo.bin`
itself, not another card. That is the honest ceiling of what this side can reach.

Corroboration accumulating is not proof. The peer continues to treat the byte as opaque, and
no code invents a purpose for it.

### A method note worth keeping

The first run of the constancy test failed, and **not because the byte varied** — with a peer
answering at station 2 the card sends exactly ONE request and stops, because the scan
short-circuits on the first controller that answers. The test had assumed six were always on
the wire. Silencing the peer made the card walk the whole range. A failing test whose premise
is wrong looks exactly like a failing test whose subject is wrong; the output has to be read
before the conclusion is drawn.

---

## Phase E — name the 46 CMD-3 commands

**Why fifth:** highest total effort, lowest blocking. Nothing waits on it, and it is the phase
that benefits most from B2/B3 being in place. Only `0x3E` (CPU-model converter) and `0x30` are
identified; the other 44 need their handlers carved individually.

**Phase E got much cheaper on 2026-08-02.** It was scoped as "carve 44 handlers one at a
time". Most of that work was already done — on the *other* side of the link.

### 16 of the 46 already have names, from an independent source

`E:\Dev\Ronny\NDInsight\SINTRAN\ND5000\CARVE-ANSWER-OCTOBUS-CSLOAD-MICROSTART-2026-07-18.md`
carries a command table drawn from SINTRAN's own `N500-SYMBOLS.SYMB` symbols and printed
manual ND-05.020.01 §5.3 — the ND-100 side, not the 68000 ROM:

| Cmd | Octal | Symbol | Name |
|---|---|---|---|
| `0x0E` | 016B | CMSYS | CMSYSPAR / LSYSPAR — load system parameters |
| `0x11` | 021B | CMLPA | LPARP — load parameter pointer |
| `0x12` | 022B | CMVER | VPARP — verify parameter pointer |
| `0x1B` | 033B | CMRUN | STARTMIC — start microprogram |
| `0x1C` | 034B | CMSTO | STOPMIC — stop microprogram |
| `0x1D` | 035B | CMCON | CONTMIC — continue microprogram |
| `0x1E` | 036B | CMRES | RESTMIC — restart microprogram |
| `0x1F` | 037B | CMALI | ALIVE |
| `0x2A` | 052B | CMLDC/CMLDM | LOCSM — load control store via memory |
| `0x30` | 060B | CMRSE | RTEST — read selftest status |
| `0x31` | 061B | CMENK | ENKICK — enable kicks |
| `0x32` | 062B | CMDIS | DISKICK — disable kicks |
| `0x39` | 071B | CMCPU | CPURES — reset the ND-5000 CPU |
| `0x3E` | — | — | CPU model converter (carved here, phase 9) |

plus the emergency frames 241B/242B/244B, which are not CMD-3 commands.

### This independently validates the 46-command carve

The 46-command set came from walking the 68000 dispatcher's compare chain — **one source,
one method**, and a method that had already been got wrong twice. The ND-100 table reaches
its numbers from a completely unrelated direction.

**Every command it names falls inside one of the three runs the chain walk produced**
(`0D-18`, `1B-2D`, `30-3E`), and none falls in a gap. Two independent methods agreeing is
worth more than either alone, so `AccpCommandChannelTests.CarvedCommandNumbersAgreeWithTheDispatcherChain`
asserts it rather than leaving it as a remark — if either carve ever drifts, that test fails.

| # | Task | Done when |
|---|---|---|
| E1 | ~~Carve the handlers phase C exercises~~ — **superseded**: names came from the ND-100 carve, and phase C confirmed four of them against the running card | done for 16 of 46 |
| E2 | Carve the remaining ~30 incrementally | The command table is complete, or the remainder is listed as explicitly not carved | **scaffolding done, semantics outstanding** |

### E2 — the 46 arm addresses, and a THIRD independent confirmation of the count

A byte search for the arm shape `cmpi.b #imm,D0` immediately followed by `bne`
(`0C 00 00 ?? 66`) over the whole ROM returns exactly **46 sites** between the chain head
and the last arm:

```
4d50 4edc 4fc0 519c 52c6 547e 558a 562e 568c 56bc 56ea 5736
57e8 583a 58a4 5980 59b6 5a46 5ab0 5b38 5bc8 5c44 5cc0 5d56
5dc0 5e64 5ece 5f38 5fd6 6016 608c 60f6 6178 61f4 6326 6390
63b8 6408 6438 6504 6534 6562 65b6 6616 6644 66b6
```

**46, matching the chain walk exactly.** This is a third method after the chain walk and the
ND-100 symbol table, and it is notable for getting right the two things the *original* flawed
scan got wrong:

 - It **includes `0x4D50`** — the `0x13` arm the first scan missed by guessing a search window
   starting at 0x4E00. This search covers the whole image, so there is no window to guess.
 - It **excludes `0x63DC`** — the `cmpi.b #0x01` that is an inner test inside another handler,
   not a chain node. Requiring the follower to be `bne` (`0x66`) filters it out, because that
   site uses `beq` (`0x67`).

Two known arms so far: `0x6616` = RTEST `0x30`, `0x66B6`/`0x66BE` = `0x3E` (CPU model).

**What is still outstanding, stated plainly:** these are arm *addresses*. Mapping each to its
command byte needs one read per site, and establishing what each handler *does* is the real
work — roughly 30 handlers with no name from either the ND-100 table or a carve here. E2 is
**not** done; what is done is the scaffolding plus a third confirmation that the set has
exactly 46 members and no more.
| E3 | ~~Settle the RTEST discrepancy~~ | **DONE — there was no discrepancy. See below.** |

### E3 — the RTEST "contradiction" was my own measurement error

**Resolved 2026-08-02. The card was self-consistent the whole time; the measurement was not.**

The reported conflict was: console prints `Selftest status: 077FH`, RTEST replies `00 00 00`.
Two possibilities were floated — RTEST reads a different word, or it reports the ND-5000's
status rather than the ACCP's. **Both were wrong**, and carving the ROM says so outright:

```
RTEST arm, 0x6616                     console selftest summary, 0xF1A4
  cmpi.b #0x30,D0                       move.w (0x001131e2).l,D0w
  clr.w  (0x001144ec).l                 andi.l #0xffff,D0
  clr.w  (0x001144ea).l                 tst.l  D0
  moveq  #0x0,D0                        bne.b  0xf1d0     -> "failed" + value
  jsr    0x6986          ; ack 0x00     lea    (0x11ae8).l,A0  -> the OK string
  move.w (0x001131e2).l,D0w
  jsr    0x69d0          ; emit word
```

**One word — `0x001131E2` — read by both paths.** So the question was never *which word* but
*when*.

The original measurement sent CMSYSPAR, CPURES and ALIVE **before** RTEST. Sent first, with
nothing in between:

```
console printed  : 0x077F
0x001131E2 before: 0x077F
RTEST reply      : [ 00 07 7F ]      <- ack + 0x077F
```

Exact agreement, and the shape matches ND-05.020.01 §5.3.54 (ack + 2-byte status).

### And which command cleared it — a real, undocumented side effect

| Command | `0x001131E2` |
|---|---|
| CMSYSPAR `0x0E` | `0x077F` → `0x0000` — **clears it** |
| CPURES `0x39` | `0x077F` → `0x0000` — **clears it** |
| ALIVE `0x1F` | `0x077F` → `0x077F` — leaves it |

Coherent: both clearing commands reconfigure or reset the machine, so discarding a stale
selftest result is the sensible thing for them to do. ALIVE is a pure query and leaves state
alone.

**The lesson is the transferable part.** A command with an undocumented side effect on a
status word will silently corrupt any later measurement in the same session — which is
exactly what it did. Probes that share one booted machine are only safe for commands proven
inert; `Cmd3_EveryUndefinedCommandIsRefusedIncluding0x03` gets this right for a different
reason (undefined commands are inert by definition), but the four-command diagnostic did not.

**Constraint carried forward:** do **not** name these from the console command table. That was
settled — console numbering and CMD-3 numbering are separate enums, proven by the `0x3C` probe.
A console name is not evidence for a CMD-3 command of the same number. The ND-100 symbol table
is a different matter: it names *this* namespace, and the four commands phase C drove confirm it
against the running firmware.

### The reply convention is now settled, not guessed

Phase C's measurements closed two things this plan previously carried as UNVERIFIED:

 - `0xFF` in content byte 0 **is** the nak marker. It was an explicit guess before.
 - Content byte 1 **is** the manual's Messnak code. ALIVE with a stopped microprogram
   answers `FF 07 10 11`, and ND-05.020.01 §5.3.26 documents exactly one nak for ALIVE:
   `7 = NOT alive (stopped)`. An undefined command answers `FF 06`. The card picks the
   right documented code for each case.
 - An ack is a single `0x00` with nothing following, matching the manual's "ack, none"
   for both CMSYSPAR and CPURES.
 - `10 11` is a constant trailer on nak replies. Still unexplained.

---

## Phase F — housekeeping

Small, independent, and blocking nothing. Listed so it does not get lost.

| # | Task | Note | Status |
|---|---|---|---|
| F1 | `StationNumber` 1 → 0x10 swept into commit `7f5362c83` | **Decision 2026-08-02: leave it.** Three commits now sit on top and interactive rebase is unavailable here, so splitting means a history rewrite for no behavioural gain. Validated 61/61 then, 101/101 now | closed |
| F2 | Nothing pushed on `ethernet-ii-controller-fixes` | **Decision 2026-08-02: pushed.** `2c7946001..46c0ca6a6` | closed |

---

## Where this plan ended (2026-08-02)

| Phase | Outcome |
|---|---|
| A — trust the suite | **closed.** Crash never reproduced. Four consecutive clean single-invocation runs: 82, 96, 98, 101. Old "memory pressure" hypothesis unsupported; concurrent same-project test runs contending for `bin\Debug` is the better-evidenced candidate, flagged UNVERIFIED |
| B — observability | **closed.** B1/B2 were already done before the plan was written; B3 was real and landed |
| C — CMD-3 traffic | **closed.** Real SINTRAN commands driven; ack/nak convention settled against the manual |
| D — the `0x03` byte | **closed as still open.** Two of three readings eliminated by experiment; the third narrowed to but NOT proven, and cannot be from this side |
| E1 — name the commands | **closed.** 16 of 46 named from the ND-100 carve, four confirmed against the running card |
| E2 — carve the rest | **OPEN.** 46 arm addresses enumerated and the count confirmed three ways; ~30 handlers still have no name. Deferred by decision — it is a large RE effort suited to a focused session |
| E3 — RTEST discrepancy | **closed.** There was no discrepancy; the measurement was contaminated |
| F — housekeeping | **closed.** Both decided above |

**The one open item is E2.** Everything else in this plan is finished and locked in by tests.

Commits: `7f0cd1901`, `ec14e98f6`, `fada03b85`, `46c0ca6a6`.

---

## Dependency summary

```
A (trust the suite)  ──> credibility of every claim below

B1 (firmware trace) ──┬─> C (CMD-3 traffic) ──> E1 (carve the exercised handlers)
                      └─> D (the 0x03 question)

B2 + B3 (CLI + chip decoration) ──> E (exploration is much cheaper)

F — independent, awaiting your decisions
```

The single most valuable next action is **A1**, and the single cheapest useful one is **B1**.
They are independent, so both can start immediately.
