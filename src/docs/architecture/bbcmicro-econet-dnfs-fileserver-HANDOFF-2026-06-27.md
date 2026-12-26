# Handoff — BBC Micro Econet: real DNFS ROM logs into a real file server (2026-06-27)

**Status: ✅ DONE + verified end-to-end.** The genuine Acorn **DNFS** ROM running on the
emulated BBC Model B now drives a full MC6854 four-way handshake, and `*I AM SYST <pass>`
logs into a **real RetroFS** file server over AUN/UDP. The whole "Line Jammed" saga is
resolved — it was four distinct bugs in the MC6854 ADLC HLE, found by tracing DNFS's
register accesses against BeebEm's `Econet.cpp`.

---

## 1. What works now

`RetroCore.Machines.BBCMicro/tests/BbcEconetFileServerTests.cs`
→ `RealBbc_DnfsIAm_ReachesTheRealFileServer` **PASSES** (`[Explicit]`+`[Category("Live")]`)
against a live RetroFS on `127.0.0.1:32768` (SYST / mypassword):

```
frames ROM->FS=4   frames FS->ROM=4   UDP datagrams from server=2
screen: ">*I AM SYST MYPASSWORD"   (no "Line Jammed", no "Not listening")
```

The real DNFS ROM does the whole sequence itself on the ADLC: line-claim → scout → scout-ack
→ data → data-ack. `EconetAunGateway` collapses that to one AUN DATA + ACK over UDP, RetroFS
replies, and the gateway synthesises the local halves back to the ROM.

### Verification (all green, zero regressions)
- BBC Micro: **181** tests
- Chips.Motorola: **150** tests (incl. **14** ADLC — 3 new: idle-poll, idle-ack-no-storm, flag-fill)
- Buses.Econet: **17** tests
- The live FS test (needs a running RetroFS — see §5)

---

## 2. Root causes (all in the MC6854 ADLC HLE)

"Line Jammed" was **not** primarily the idle line — the decisive bug was **CTS**. In order
of how DNFS hits them:

### 2.1 CTS (SR1 bit 4) — THE line-claim gate  ← the actual "Line Jammed" cause
The NFS ROM **spins waiting for CTS to go HIGH** before it will transmit
(BeebEm `Econet.cpp:2194-2227`, verbatim comment: *"nfs then loops waiting for CTS high!"*).
On Econet `/CTS` is a NAND of clock-present (DCD) and collision-detect; with the line up and
no collisions it follows `!RTS` — **CTS is HIGH while RTS is de-asserted**. We never set CTS
at all, so DNFS looped forever → "Line Jammed".

Fix (`MC6854ADLC.Recompute`): set SR1 CTS when `!RxReset && !RTS`. Cleared by the CPU via
Clear-Tx-Status. Computed **before** TDRA (TDRA is gated on `!CTS`).

### 2.2 TDRA must not be gated on accumulated FIFO length
Real hardware's 3-byte Tx FIFO drains as bytes serialise, re-asserting TDRA per byte. Our HLE
accumulates the **whole frame** and only emits on close, so a `_txLen < 2/3` space test made
TDRA latch low after the first/second scout byte → the driver stalled mid-scout. TDRA now only
needs `!CTS && !DCD` (transmitter ready); the HLE Tx buffer never blocks.

### 2.3 Inactive-idle (SR2 bit 2) is a free-running poll, not per-access
BeebEm recomputes status every `TimeBetweenBytes` = **128 CPU cycles**, NOT on CPU access
(`SHEILA_and_Econet.md` §2.2/2.3). DNFS clears Rx status then polls SR2, expecting the idle
bit to **toggle** (cleared by its write, re-asserted by the next poll). Our access-only model
made it a permanent level → DNFS read a "stuck/marking" line.

Fix: `MC6854ADLC.PollLine()` driven from the BBC `Run` loop every `EconetPollCycles = 128`
(`BBCMicroMachine.cs`). The idle **bit** toggles for the foreground poll; the idle **interrupt**
is one-shot per idle period (`_idleIrqArmed`) so the toggling bit can't storm the Econet NMI.

### 2.4 Synchronous gateway reply vs the RxReset turnaround
`EconetAunGateway.AunTx` synthesises the scout-ack the instant the scout is transmitted — while
the ADLC still holds **RxReset** (the CPU is mid-transmit, `CR1=44`). On real Econet the peer
would wait for the BBC to turn the line around; ours doesn't, so the ack was dropped, and DNFS
(now listening, `CR1=82`) waited for a reply that never came.

Fix (`MC6854ADLC.InjectFrame`): a frame arriving while RxReset is set is **held**, then delivered
the moment `WriteControl1` releases RxReset. One-deep is enough (the four-way is one txn in flight).

### 2.5 Supporting engine (same change-set)
A faithful BeebEm-aligned status engine in `Recompute()`: edge-derived IRQ with `_irqCause` /
`_sr1b2cause` memory + a pre-access `_evalPrevSr1/2` snapshot (so falling edges are seen);
**PSE** (CR2 b0) Rx-priority cycling advanced by Clear-Rx-Status; flag-fill set on transmit and
cleared on inbound reply. Plus public `[Flags]` enums `MC6854Control1Bits` / `MC6854Control2Bits`
(matching the existing Status enums) — every internal **and** test bit mask now derives from the
four enums (no magic numbers).

---

## 3. Files changed

| File | Change |
|------|--------|
| `Chips.Motorola/src/ADLC/MC6854/MC6854ADLC.cs` | New status engine: CTS, TDRA (un-gated), 128-cyc `PollLine()` idle + one-shot IRQ, edge-IRQ + PSE + flag-fill, held-frame `InjectFrame` turnaround, `OnRegisterAccess` debug hook, `MC6854Control1/2Bits` enums |
| `Chips.Motorola/tests/ADLC/MC6854ADLCTests.cs` | 3 new idle/CTS tests; `Ac_Multiplexes` re-pointed at frame-close; masks derive from the enums |
| `Machines.BBCMicro/src/BBCMicroMachine.cs` | `_adlc.PollLine()` every `EconetPollCycles=128` in `Run` |
| `Machines.BBCMicro/tests/BbcEconetFileServerTests.cs` | Removed the obsolete "Line Jammed" `Assert.Ignore`; now asserts success |

New permanent debug surface: **`MC6854ADLC.OnRegisterAccess(write, offset, value, sr1, sr2)`** —
fires after every CPU register access; how the DNFS handshake was traced. Keep it.

> Throwaway `BbcEconetTraceDiag.cs` was used to trace and has been **removed** (no standalone
> test programs left behind).

---

## 4. How DNFS drives it (reference trace, for the next person)

```
*NET:   CR1=C1 (reset) → CR1=82 (RxReset off, RIE on) → CTS+idle appear → CR2=67 (ack/PSE)
*I AM:  CR2=E7 (assert RTS + clear status)  → CR1=44 (TIE, receiver in reset, TDRA now ready)
        FIFO: FE 00 01 00 80 99             (scout: dst=254 net=0 src=1 net=0 ctrl=80 port=99)
        CR2=3F (TxLast → close scout)       → CR1=82 (turn line around to receive)
        ── held scout-ack [01 00 FE 00] delivered on the CR1=82 RxReset release ──
        → data frame → AUN DATA over UDP → RetroFS → AUN ACK → data-ack to ROM → logged in
```
Port `0x99` = Acorn file server. Scout = 6 bytes (ctrl bit 7 set), ack = 4 bytes (addresses
swapped), data = `dst,dstnet,src,srcnet,…`.

---

## 5. Running the live test / a real session

- **RetroFS** must be up on `127.0.0.1:32768` (user SYST / mypassword). Source at
  `E:\Dev\Ronny\RetroFS`. Override target via `ECONET_FS_HOST/PORT/USER/PASS`.
- Run the test:
  `dotnet test src\Machines\Acorn\RetroCore.Machines.BBCMicro\tests\...csproj --filter RealBbc_DnfsIAm_ReachesTheRealFileServer`
- Interactive (SDL2 host): `src\UI\RetroCore.UI.Sdl2\start-bbc.bat [variant] [fs-host]`
  (defaults `bbcmicro 127.0.0.1`; Econet is machine-owned via `[MachineOption]`s — see
  `[[project_bbcmicro_econet]]` "machine-owned" note). The BBC must be **station 1** so the FS,
  which derives the client station from the source IP's last octet, agrees (127.0.0.1 → 1).

---

## 6. What's NOT done / next

- **Only `*I AM` (login) is regression-locked.** `*CAT` / `*LOAD` / `*SAVE` / `*DIR` over the
  ROM were not driven here — the AUN FS protocol for all of these is already proven by
  `EconetFileTransferTests` (hand-built client), so the ADLC + gateway should carry them, but
  add ROM-driven coverage to be sure.
- **No HLE file server** — we talk to a real external RetroFS. An in-process HLE `EconetDevice`
  on port `0x99` is still a possible future (so the FS test needs no external server).
- **CTS / DCD are simplified**: the line/clock is always modelled present (`DCD=0`, CTS follows
  `!RTS`). No collision detection, no "no clock" state. Fine for a single client ↔ FS; revisit if
  modelling a clock box or multi-station contention.
- **Held-frame `InjectFrame` is one-deep.** Sufficient for the strictly-serial four-way; if a
  future path injects two frames during one RxReset window, it needs a small queue.
- The idle poll cadence is a constant 128 cycles in `BBCMicroMachine` — if another Econet machine
  reuses this ADLC, give it the same `PollLine()` cadence.

---

## 7. Memory / references

- Memory: `[[project_bbcmicro_econet]]` (updated 2026-06-27 with this resolution),
  `[[reference_beebem_econet]]`.
- BeebEm reference (authoritative, clean-room): `E:\Dev\Emulators\6502\beebem-windows\Src\Econet.cpp`
  (CTS @2194-2227, TDRA @2243-2283, idle @2104-2116/2306-2314, PSE @2338-2388, IRQ @2397-2485) and
  `Documents\SHEILA_and_Econet.md` (§2.2 the 128-cycle `TimeBetweenBytes` poll).
- This doc: `E:\Dev\Repos\Ronny\RetroCore\src\docs\architecture\bbcmicro-econet-dnfs-fileserver-HANDOFF-2026-06-27.md`
