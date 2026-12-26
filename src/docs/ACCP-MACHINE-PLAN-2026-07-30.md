# ACCP machine (ND-324716 / PCB 5616) — working plan

**Updated**: 2026-07-30
**Package**: `src\Machines\NorskData\RetroCore.Machines.Accp`
**Branch**: `ethernet-ii-controller-fixes` (4 commits, not pushed)
**Goal**: boot the real `octo.bin` firmware, complete power-up MFbus discovery, and use the
firmware's own console output as the test oracle.

Firmware analysis lives in `E:\Dev\Ronny\NDInsight\SINTRAN\ND5000\` — this file is only the
RetroCore-side plan.

---

## Where we are

| | |
|---|---|
| Machines.Accp — boot fixture | **12 / 12 green** |
| Machines.Accp — console fixture | **26 / 26 green** |
| Machines.Accp — MFbus discovery fixture | **23 / 23 green** |
| Machines.Accp — signature-matrix fixture | **10 / 10 green** (fixed by another agent in `7e1862c48`) |
| Chips.NorskData tests | **35 / 35 green** |
| Firmware | in-repo as `src\Rom\AccpRom.cs`, SHA256-pinned by a test |
| MFbus discovery | **completes** — `CPU model: ND-5900`, complaint word `0x877F` → `0x077F` |

### Phase status

| Phase | What | Status |
|---|---|---|
| 1 | Machine skeleton, MC68K + bus + DUART, boots to console | done |
| 2 | Firmware shipped in-repo, no file on disk needed | done |
| 3 | OBCON protocol encode/decode (`ObconMessage.cs`) + 18 tests | done |
| 4 | MFbus controller peer replies to the six discovery frames | done |
| 5 | **Receive-path blocker** — interrupt presentation | **done (root cause below)** |
| 6 | Signature probe / model cross-check locked by tests | done |
| 7 | Interrupt presentation made edge-driven (perf) | **closed — premise was wrong, see below** |
| 8 | Remaining protocol unknowns carved | **done for bit 5 and the OMD reading; `0x03` still open** |
| 9 | CMD-3 command channel — the card's own tracer, and it answers | **done** |
| 10 | Wire into retrocore-cli, decorate chips for `chip.info` | not started |

---

## Phase 5 — the blocker, and what it actually was

Reported symptom ("only the first content byte of a reply reaches the driver buffer") was wrong
twice over. The write pointer was still at its initial value 5, so **zero** content bytes had been
appended; byte 5 read `0x00` only because the buffer was untouched. And end-of-run sampling is
meaningless anyway — the driver wipes all 64 station records and 16 registration entries at
`0xF4E6`.

**Root cause**: `UpdatePendingInterrupt()` ran once per 1024-instruction batch, behind an
`else if`. While the DUART asserted IRQ5 the OCTObus IRQ3 was never presented at all. The receive
ISR at `0x0510` takes **one frame per interrupt**, so a ten-frame reply needs ten interrupts, and
`MFCRECEIVE` gives up after 10000 poll iterations. Frames were simply dropped.

**Fix**: present the interrupt sources every instruction, inside the per-instruction loop in
`AccpMachine.Run()`.

**A reasoning error worth recording**: I earlier concluded "timing is ruled out" because paced and
burst replies behaved identically. That was wrong — pacing puts ~64K instructions between frames,
so paced mode *always* times out, and the agreement was coincidence. It was timing all along.

---

## Phase 7 — CLOSED. The premise was wrong, and the fix would have made things worse.

I planned to make interrupt presentation edge-driven because per-instruction presentation
appeared to have doubled the fixture's runtime. **Measured 2026-07-30/31, that is not true.**

First, there was never a per-instruction cost to remove. Everything `UpdatePendingInterrupt`
reads is a bare field:

 - `SCN2681Duart.InterruptAsserted` → `_irqAsserted`
 - `NDOBCON.ReceiveAvailable` → `_rxCount > 0`
 - `MC68KCpu.PendingInterruptLevel` → plain auto-property

Second, an A/B on the `AccpBootTests` fixture inverts the conclusion outright:

| Variant | Wall clock |
|---|---|
| call present in the inner loop | **18.3 s** |
| call removed from the inner loop | **50.8 s** |

Presenting the interrupt every instruction is a **~2.8x speedup**, not a cost. Without it the
firmware never makes progress, so every test that runs until a console condition appears burns
its whole instruction budget instead of finishing early.

Third, the real source of the wall-clock figures that started this: **contention between
fixtures**, not per-test work. `Boot_ReachesCommandPrompt` takes **4 s** run alone and **37 s**
inside the full run. Any future work on suite runtime should look there — parallelism, GC
pressure, live machine instances — not at the interrupt path.

The measurements and the "do not optimise this" warning are recorded in the comment at the call
site in `AccpMachine.Run()`, so the next person does not repeat the mistake.

**This is a correction to my own earlier reasoning, twice over on the same subject** — first
"timing is ruled out" (it was the cause), now "the timing fix is too expensive" (it pays for
itself). Both errors came from inferring performance instead of measuring it.

---

## Phase 8 — two carves landed, one unknown remains

### Flags-byte bit 5 = BROADCAST — CARVED, and locked by tests

The last uncarved bit of the driver flags byte is the START frame's broadcast bit (frame bit 14),
latched into the per-station record at +0x00 by the START handler (0x1098E-0x1099A) and stamped
onto the finished message at 0x106A4-0x106B8.

Independently corroborated on the SINTRAN side: every octobus builder in `MP-P2-N500.NPL` fills a
dedicated `X.MBROADCAST` header field, written `0` with the comment "Not broadcast". Both ends
model broadcast as a per-message property.

Landed as `ObconReceiveFlags.Broadcast` (was the placeholder `Conditional`), plus four new
per-station-record offsets, in
`src\Chips\RetroCore.Chips.NorskData\src\OBCON\ObconMessage.cs`. Locked by
`ReceiveFlags_Bit5IsTheBroadcastBitOfTheStartFrame` and
`StationRecord_LayoutMatchesTheStartHandler`. Full carve in section 1g of the protocol doc.

### `X.MOCTOMD` is the DESTINATION OMD — which reframes the `0x03` question

Reading all four NPL builders (not just MFPREPARE) shows `X.MOCTOMD` holds the OMD being
**addressed**: `OMDACCP` when SINTRAN talks to the ACCP (`XRS5CPU`, `CON5IDENT`), `MFOMDNO` when
it talks to the MF controller (`MFPREPARE` and line 3525). The sender's *own* OMD travels in the
payload (`X.MDP1`, `X.S5`).

That **removes the main counter-argument** recorded against the `0x03` hypothesis. Both ends do
the same thing: address the peer by OMD in the header, announce your own identity in the payload.
The ACCP's `[0x03][station]` is exactly that announcement.

It also lines the numbers up: `OMDAC=000003` is how SINTRAN addresses the ACCP, and the ACCP
connects a receive buffer on **CMD 3**. The card's acceptance gate (0x10934 / 0x10A12) admits only
CMD 0, 3 or 5.

### Content byte `0x03` — substantially corroborated, NOT proven

Hypothesis: it is the ACCP announcing **its own Access Processor OMD/CMD number**.

Evidence for:
 - `OMDAC=000003` in `N500-SYMBOLS.SYMB:6016`, documented as "ACCP OMD number".
 - `SUBR MFPREPARE` in `MP-P2-N500.NPL` (~line 3586) with ND's own comment
   *"Send OMD numer to mf-controller"* — so this is a real, named operation in the protocol family.
 - The ACCP connects exactly CMD 3 (319-byte buffer, `0x0CF8`) and CMD 5 (63-byte buffer, `0x0D56`).
 - `move.b #imm,(0x16,A6)` has exactly **one** site in the whole ROM — there is no CMD-5 opcode
   vocabulary, which is what an opcode reading would predict.

Evidence against / unexplained:
 - ~~MFPREPARE puts the own-OMD in DP1, so the message shapes differ.~~ **Withdrawn 2026-07-31** —
   `X.MOCTOMD` is the destination OMD, so the shapes actually agree. See above.
 - `MFOMD=000004` in the symbol table vs the ACCP's CMD **5**. Still unexplained. Either CMD is a
   per-station connection number that merely coincides with OMD for the ACCP, or `MFOMD` is not
   what `MFOMDNO` resolves to. Whether `MFOMD` is the same thing as `MFOMDNO` is **UNVERIFIED**.
 - Nobody has observed an MF controller *parsing* the byte. Every strand is about the sender.
 - `MBSEND` — which would show the header-to-wire mapping — is **not present** in the NPL sources
   available here, so the mapping cannot be carved from them.

Settling it needs the *Octobus Driver Programming Guide* (DVT, 15 Oct 1986) or an MFbus-controller
ROM. **Neither is in the repository** — `OctobusAccp\eprom\51200J.bin` / `51201J.bin` are just the
two EPROM halves of `octo.bin` itself, not a second card.

Until then the peer treats the byte as opaque. Do not invent a purpose for it in code.

### Smaller open items

 - ~~Receive-buffer flags byte, bit 5.~~ **Carved 2026-07-31** — broadcast. See above.
 - ~~Read the other NPL message builders.~~ **Done 2026-07-31** — all four read; see the OMD note.
 - New, from the bit-5 carve: a debug flag at `0x001143B4` gates a receive-path trace that prints
   the raw frame word and " to ACCP". Turning it on would make the card narrate its own octobus
   receive path — cheap and probably worth doing before the next protocol question.
 - The CMD-3 side (SINTRAN → ACCP command traffic, the 319-byte buffer) is still unexercised by
   any test. `XRS5CPU` ("Reset CPU") and `CON5IDENT` ("alive" / connect-ident) are the two concrete
   messages to model first — both are named, both target `OMDACCP`, and both are short.

---

## Phase 9 — the CMD-3 command channel, and the card's own tracer

The ROM has a console command that makes the card narrate its own octobus traffic:

```
TRACE-COMMUNICATION-DATA <Trace Octobus communication to consol? (y/n)>
```

YES sets `0x001143B4` (0x9D84), NO clears it (0x9D8E); eleven sites read it, covering both
directions. **This is the card describing itself rather than our instrumentation describing what
we chose to model** — it should be the first move on any future protocol question.

With it armed, sending `03 02` on CMD 3 produced:

```
8233 0203 0202 0203 0202 8223   to ACCP
    Undefined ACCP command received:
    Octal: 003B   Hexadecimal: 03H
8233 0203 0204 02FF 0206 0210 0211 8223   from ACCP
```

So **CMD 3 is a two-way command channel** and content byte 0 is an ACCP command number. Reply
shape is `[status][code][...]`, with `0xFF` the failure marker: `FF 06` undefined command,
`FF 0B` model unconfirmed, `FF 31` class 0.

### Command `0x3E` reconciles the two CPU-model encodings

Carved at 0x66BA-0x6712, the success arm builds `(class << 4) | (identityWord >> 8 & 0x0F)`.

The discovery reply carries the **bare digit**; SINTRAN's WRSYSINFO byte is **packed** (bits 0-3
digit, bits 4-5 type). `ANSWER-CPU-MODEL-ENCODINGS-2026-07-30.md` warned these must never be
plumbed into each other — and they need not be. **Command `0x3E` is the converter, and it lives on
the card.** The ACCP holds class and digit separately and packs them only when asked.

Also pinned: the class at `0x001131F6` is a **BYTE** (`move.b`), so reading it as a word gives
`0x0300` for class 3.

### What this does NOT settle

The `0x03` question in Phase 8 is about an **outbound** message on **CMD 5**. This is an
**inbound** message on **CMD 3**. Different channel, different direction; the two need not share a
content layout and nothing here shows they do. It does show `0x03` is not a *defined* ACCP
command, so if the discovery byte were an opcode in this namespace it would be an undefined one.

New peer capability: `AccpMfBusControllerPeer.SendMessage(destinationCmd, ownCmd, content)`.
Before this the peer could only answer the discovery scan, never start a conversation.

### The complete ACCP command set — 46 commands, enumerated and verified

Enumerated by **walking** the dispatcher chain (head `0x4D50`, following every `bne` target,
terminating at the default arm `0x6746`). Three contiguous runs:

```
0x0D-0x18 (12)   0x1B-0x2D (19)   0x30-0x3E (15)   = 46
```

Undefined in `0x00-0x3F`: `00-0C`, `19`, `1A`, `2E`, `2F`, `3F` — 18 values, and
**`0x03` is among them**. That is the hard fact this contributes to the `0x03` question: if the
discovery byte were an opcode in the CMD-3 namespace it would have an arm. It does not.

Verified against the running card: `Cmd3_EveryUndefinedCommandIsRefusedIncluding0x03` sends all 18
to a booted machine and requires the "Undefined ACCP command received" complaint for each. Only the
undefined ones are swept — the defined set includes microprogram start/stop and control-store
loads, which would hang the card partway through.

**Two methodology mistakes, both caught by the card rather than by reading:**

1. A byte-pattern scan over a *guessed* address window missed the `0x13` arm at `0x4D50`. The card
   caught it — `0x13` printed nothing at all where a refusal was expected, because it is a real,
   silently-handled command.
2. The cross-check that appeared to confirm that scan was worthless. 46 pattern hits were matched
   against 46 xrefs to the common exit `0x6878` and the agreement taken as proof. Arms reach the
   exit *indirectly*, so the counts can agree while the set is wrong — which is what happened.
   Only walking the chain is sound.

`0x01` is also not a command: the `cmpi.b #0x01`/`beq` at `0x63DC` is an inner test inside another
handler, not a chain node.

### Reply convention — confirmed by execution

| Command | Reply | Reading |
|---|---|---|
| `0x3E` | `00 39` | OK, then the **packed** model byte: class 3 + digit 9 = ND-5900 |
| `0x30` | `00 07 7F` | OK, then `0x077F` — the selftest status word |
| `0x1F` | `FF 07 10 11` | error, code `07` |
| undefined | `FF 06 10 11` | error, code `06` = undefined command |

Byte 0 is a status (`00` OK / `FF` error), byte 1 an error code, `10 11` a constant trailer on the
error replies. The `0x3E` carve is confirmed by execution — the card really does emit
`(class << 4) | digit`.

### Console numbering vs CMD-3 numbering — SETTLED: separate enums

**Do not use console command names to name ACCP octobus commands.**

I first hedged this by blaming my own console-table parse. That was wrong.
`ACCP-COMPLETE-REFERENCE.md` part 3 carries the same table as **VERIFIED**, same record layout,
with the proof `(0x13358 - 0x130FE) / 14 = 43` exactly. The parse was right; the mismatch is real.

Decisive probe — command **`0x3C`**, which is `TRACE-COMMUNICATION-DATA` on the console and whose
entire observable effect is one readable bit at `0x001143B4`:

```
--- ACCP command 0x3C ---   reply [ FF 01 10 11 ]
trace flag before : 0       trace flag after : 0
```

`0x3C` is a *defined* octobus command (inside the `0x30-0x3E` run, returns error code `01` rather
than the undefined-command complaint), it does something, and that something is **not** the trace
toggle. `0x3E` confirms it: `TEST-BUFFERS` on the console, packed CPU model over CMD 3.

`0x30` returning `0x077F` and matching console `READ-ACCP-STATUS` is either coincidence or two
related enums independently putting a status read at the same number. Not resolved; not worth
guessing about.

### This answers an open question in ACCP-COMPLETE-REFERENCE.md

Part 3 records the console codes as sparse (absent: `04, 05, 08, 0B, 0D-1E, 43, 44, 45`) and guesses
they are "a global ND command-code enum" shared with something else, "most likely the ACCP-ND100
command set" — marked **UNVERIFIED**.

The CMD-3 set (`0x0D-0x18`, `0x1B-0x2D`, `0x30-0x3E`) does cover the console's largest hole
(`0x0D-0x1E`), which is why that reading is attractive. But the `0x3C` probe rules it out for this
consumer. **The octobus command set is not what the console enum is shared with.** The holes stay
unexplained.

**Still open:** the 46 commands are enumerated but **not named**. Only `0x3E` (report CPU model) and
`0x30` (report status) are identified, and only the first is carved as well as observed. Naming the
rest means carving each handler, and first carving the console table's real structure.

## Carved firmware landmarks (reference)

| Address | What |
|---|---|
| `0x0510` | receive ISR — takes ONE frame per interrupt |
| `0x10832` | multibyte handler |
| `0x109CA` | data path |
| `0x10B82` | append path |
| `0x1080E` | ring wrap — `D0 >= size ? D0-size : D0`, size from `buffer+0x0A` |
| `0x10402-0x10464` | header writer — bytes 0-1 are the source station as a 16-bit word |
| `0x107F6-0x10804` | close / reset |
| `0x0011641C + station*0x20` | per-station record (+02 abandon, +06 flags/cmd, +07 own cmd, +08 write ptr, +0C base, +10 end ptr) |
| `0x0011635C` stride `0x0C` | registration table |
| `0x0CF8` / `0x0D56` | CMD 3 (buffer `0x00112C00`, size `0x13F`) / CMD 5 (buffer `0x00112D40`, size `0x3F`) |
| `0x110A` | `DetectCpuModelBySignature` — probes `0x7F55`, derives the class |
| `0x11DA` | writes the ND-5800 **default** |
| `0x12EC-0x12FA` | `model = 0x5000 \| (reply byte1 << 8)` |
| `0x1131FA` | model-confirmed flag; `0x1131E2` error word (bit 15 OR'd at `0x120C`) |

---

## Not mine — flagged, deliberately untouched (now RESOLVED)

Mid-session, two tests were RED in `AccpSignatureMatrixTests`
(`Nd5600_IsRefusedInClass2_DivergingFromWrsysinfo`,
`SignatureSequence_EstablishesClass2AndAcceptsNd5500`), both failing because the run reached
class 3 rather than the configured class 2. Those files were another agent's uncommitted
working-tree changes, so I left them alone. They landed their fix as `7e1862c48` ("model the
0x220000 signature port as armed/disarmed and invert phase 4") and the fixture is now **10/10**.

That same commit also swept in my then-uncommitted `ObconMessage.cs` / `ObconMessageTests.cs` /
`AccpMachine.cs` changes. Nothing was lost — the bit-5 carve and its tests are in the tree and
committed — but the Phase 8 work is recorded under their commit message rather than its own. Not
worth rewriting history over; noted so the history reads correctly later.

Separately: running **all** Accp fixtures in one `dotnet test` invocation crashed the test host
once ("Test host process crashed" after 22 tests). Each fixture passes when run on its own. Not
diagnosed; may be memory pressure from many live machine instances. Worth a look before anyone
trusts a single full-suite run.

## Housekeeping

 - Commit `7f5362c83` swept in another agent's `AccpMachineConfig.cs` change
   (`StationNumber` 1 → 0x10). Reported at the time; 61/61 verified with it. Splitting it out is
   still on offer, awaiting a decision.
 - Nothing pushed yet on `ethernet-ii-controller-fixes`.
