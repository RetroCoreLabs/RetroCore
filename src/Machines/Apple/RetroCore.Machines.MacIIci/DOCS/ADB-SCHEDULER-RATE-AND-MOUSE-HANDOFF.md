# Mac IIci — ADB Modem Scheduler Rate Fix + Open Mouse-Jitter — Handoff

**Date:** 2026-06-26
**Commit:** `9c65da22d` — "MacIIci ADB: run the modem scheduler at the real PIC rate, not every CPU cycle"
**Status:** Cursor tracks; boot + run are no longer "insane slow". One cosmetic open item (mouse jitter).
**Full path:** `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Apple\RetroCore.Machines.MacIIci\DOCS\ADB-SCHEDULER-RATE-AND-MOUSE-HANDOFF.md`

Read this alongside `ADB-REALRATE-HANDOFF.md` (the ADB line-level / InitADB story). This file is
specifically about the **host-side scheduling rate** of the ADB PIC modem and the **remaining mouse
jitter**.

---

## 0. TL;DR

The machine ran far below real time ("insane slow" boot and live run) because the ADB modem scheduler
shim was being **fired every single 68030 cycle (25M times/second)**. It is now fired at the **real PIC
instruction rate (921.6 kHz)** — ~27x fewer firings — with **identical firmware behaviour**, because the
shim now advances the modem by the real elapsed-cycle delta instead of a hardcoded `1`.

The System cursor still **tracks** correctly after this change (verified). There is one **open, cosmetic**
issue: live dragging is slightly **juggly** — the pointer occasionally moves the wrong way (e.g. up while
dragging down). That is a **separate** mouse delta/decode/jitter problem, NOT the scheduler rate, and is
**not yet diagnosed**.

---

## 1. Root cause of the slowness (what was actually wrong)

`AdbModemSchedulerShim` (nested class in `MacIIciMachine.cs`) is the device the scheduler ticks to advance
whichever ADB modem is installed (HLE `AppleADBModem` or firmware-backed `AppleADBModemPic`). It used to do:

```csharp
public void Clock(in SchedulerTick tick)
{
    _machine._adbModem.Clock(1);   // <-- hardcoded 1, ignores how many cycles actually elapsed
}
```

`AppleADBModemPic.Clock(int elapsedTicks)` advances the PIC via a fractional accumulator:

```csharp
_picInstrAccum += elapsedTicks * _picInstrPerHostTick;   // _picInstrPerHostTick = AdbPicInstrHz / CpuClockHz ≈ 0.0369
while (_picInstrAccum >= 1.0) { _picInstrAccum -= 1.0; _adbBusRef.Clock(1); _pic.ExecuteOne(); }
```

So **one** `Clock(1)` call only advances the PIC by ~0.0369 of an instruction. To reach the real
**921.6 kHz** firmware rate the shim therefore had to be **registered at `CpuClockHz` (25 MHz)** — i.e.
fired on **every** CPU cycle. Each firing runs a full device-scan pass in the scheduler. 25M scans/second,
just to nudge the PIC a fraction of an instruction, dropped the machine well below real time.

The code's own comment near the registration even said ticking every cycle was "pure waste" that "dropped
the machine below real time (audio under-runs)" — but the prescribed fix was only ever in the comment, never
in the code.

### Why the naive fix fails (don't repeat this)

Simply lowering the registration Hz **without** changing the shim **breaks the cursor**: the shim still
passes `Clock(1)`, so at, say, 1.84 MHz the firmware runs ~13.5x slower and the boot never reaches mouse
enumeration (`MouseTalks=0`, `RawMouse` never leaves its resting value). This was empirically confirmed and
reverted. The firmware rate and the firing rate must be **decoupled** first.

---

## 2. The fix (reference-aligned)

Two changes, both in `MacIIciMachine.cs`:

### 2a. Shim advances by the REAL elapsed-cycle delta

```csharp
private int _lastCpuTick;

public void Clock(in SchedulerTick tick)
{
    int elapsed = tick.CpuTick - _lastCpuTick;   // host cycles since the previous firing
    if (elapsed <= 0) elapsed = 1;               // clamp first-call / post-reset (CpuTick rewinds to 0)
    _lastCpuTick = tick.CpuTick;
    _machine._adbModem.Clock(elapsed);
}
```

Both modems already integrate `elapsedTicks` correctly:
* HLE `AppleADBModem.Clock` → `_adbBus.Clock(elapsedTicks)`
* PIC `AppleADBModemPic.Clock` → `_picInstrAccum += elapsedTicks * _picInstrPerHostTick`

So the **firmware rate is now independent of the firing rate** — fewer firings, each carrying proportionally
more cycle credit, integrate to the same total.

### 2b. Default firing rate = real PIC instruction rate (MAME-faithful)

```csharp
double adbModemHz = _config.AdbModemSchedulerHz > 0.0 ? _config.AdbModemSchedulerHz : AdbPicInstrHz;
```

`AdbPicInstrHz = 3_686_400 / 4 = 921_600` Hz. This matches MAME's reference model exactly:
`apple/adbmodem.cpp:50` instantiates `PIC1654S(config, m_maincpu, 3.6864_MHz_XTAL)`; the PIC executes at
XTAL/4 = 921.6 kHz, **one instruction per device step**, on the shared timeline with **no host
oversampling**. ADB line timing in MAME is measured in PIC cycles (`adbmodem.cpp:168`,
`m_maincpu->total_cycles()`). The earlier "2x for fine sync" idea was a guess MAME does not make — 1x is the
faithful value.

### ⚠️ Gotcha for future readers

`config.AdbModemSchedulerHz == 0` (the default) **now means 921.6 kHz**, NOT the old every-cycle
`CpuClockHz` lockstep. Any test or doc that says "Hz=0 = per-instruction lockstep at the CPU clock" is now
stale (see §4).

---

## 3. Verification done

* `RealRom_Boot_LiveMouse_MovesCursor_RealRate` — **PASS** at the new default
  (`RawMouse=0x007B006C`, `MouseTalks=3`, settles at 320M steps). Needs `MACIICI_RUN_REAL=1`.
* Full **non-explicit** MacIIci suite — **56/56 PASS**.
* `AdbPicFirmware_InPlaceSwap_ClearsAdbStall` — **PASS**, InitADB drains unchanged
  (last ADB-wait step = 318,669,465).
* `pwsh src\eng\scripts\sync-port-status.ps1` — in sync (code-only change; boot anchor unchanged).
* `dotnet format --verify-no-changes` on the changed file — clean.

Run the explicit ones with (Windows PowerShell):

```powershell
$env:MACIICI_RUN_REAL='1'
dotnet test src\Machines\Apple\RetroCore.Machines.MacIIci\tests\RetroCore.Machines.MacIIci.Tests.csproj `
  -c Debug --no-build --filter "FullyQualifiedName~RealRom_Boot_LiveMouse_MovesCursor_RealRate"
```

---

## 4. Now-stale diagnostic (not a regression, but misleading)

`Diag_AdbHandshake_LockstepVsRealRate` (`tests\MacIIciMilestoneSequenceTests.cs:3442`) was built to localise
the **rate-coupling** that this fix removes. Its premise — "lockstep (Hz=0) works, the real PIC rate stalls
InitADB" — no longer holds: the firmware is now rate-invariant, so no rate stalls. Its per-rate budget
(120M) is also smaller than the real ~318M enumeration, so all rates would now read "STUCK" misleadingly. It
is `[Explicit]` and ends in `Assert.Pass`, so it is **not a CI regression**. Left as-is to avoid scope creep;
if you touch it, rewrite the description/budget to reflect the rate-invariant model (or retire it).

---

## 5. OPEN: live mouse jitter ("goes up when I drag down")

**Symptom (user-reported, live UI):** dragging is slightly juggly; the pointer sometimes steps the wrong
direction, e.g. moves up while the mouse is dragged down. Tracking overall works — this is cosmetic.

**Not yet diagnosed. Do NOT guess — align with reference.** Candidate causes, in rough priority:

1. **Mouse delta sign / two's-complement decode.** ADB Talk-R0 mouse format: bit15 = button (~down),
   bits 14-8 = Y delta (7-bit signed, two's complement), bit7 = button2/reserved, bits 6-0 = X delta
   (7-bit signed). Verify our injection→register packing and the sign extension against MAME
   `apple/macadb.cpp` (mouse device `adb_mouse` poll/`talk` handler). A wrong sign bit or a missing
   two's-complement extension on one axis would invert that axis intermittently (only when the delta
   crosses the sign boundary), which matches "sometimes goes up".
2. **Delta accumulation / coalescing.** If host motion is accumulated between autopolls and the per-poll
   delta is clamped to ±63 or split incorrectly, a large drag could wrap and momentarily reverse. Check the
   `IPointerInputMachine` motion path → ADB mouse register feeding.
3. **Timing jitter from §2.** At 1x firing the PIC instruction phase is quantised to ~27-cycle firing
   boundaries. This should be within the calibration windows (the response-bit widths are tens of ticks),
   but if a poll's delta byte is occasionally sampled a frame early/late it could drop or duplicate a step.
   Lower priority — rule out 1 and 2 first.

**Suggested approach (reference-first):**
* Read `E:\Dev\Emulators\mame\src\mame\apple\macadb.cpp` mouse `talk`/poll: exact bit layout, sign handling,
  and how MAME clamps/accumulates host motion into the 7-bit deltas.
* Compare against our ADB mouse register packing (search the Chips.Apple ADB + the IIci pointer-input wiring)
  and the `mouse.*` CLI command path (`MouseCommandModule`, `IPointerInputMachine`).
* Add a deterministic regression that injects a **known monotonic** drag (steady +dx,+dy and steady -dx,-dy)
  and asserts `RawMouse`/`Mouse` move **monotonically** in the correct direction with no reversals — the
  current cursor test only asserts it leaves the resting value, so it cannot catch a sign/jitter reversal.
* Only after the decode is confirmed correct, investigate timing jitter.

**Files most likely involved:**
* `src\Chips\RetroCore.Chips.Apple\src\ADB\ADBBus.cs` — `HandleMouseTalk` (byte-identical to MAME
  macadb today per the prior session; re-verify the delta sign path specifically).
* `src\Chips\RetroCore.Chips.Apple\src\ADB\AppleADBModemPic.cs` — port hooks / line decode.
* The IIci pointer-input wiring in `MacIIciMachine.cs` and the `mouse.*` CLI module.

---

## 6. Hard rules (carry forward)

* No ROM patches / fake values / error-swallowing — fix the producer.
* No Claude attribution in commits; commit straight to master.
* C#: no LINQ, no `foreach` in hot paths, named delegates, keep comments.
* Windows PowerShell for builds/tests (the Bash tool is POSIX-only and can't `cd` across drives).
* Any change under `Nuget\...Machines.*\` → run `pwsh src\eng\scripts\sync-port-status.ps1` before reporting
  done. Other packages (AtariST, Coco, C128, PCAT, …) may have **unrelated** uncommitted drift from other
  sessions — do **not** `-Sync` blindly and do **not** sweep their files into a MacIIci commit.
