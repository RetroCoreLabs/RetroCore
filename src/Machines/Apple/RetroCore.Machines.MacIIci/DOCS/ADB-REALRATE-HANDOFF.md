# Mac IIci — ADB Real-Rate Boot Fix — HANDOFF

**Full path:** `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Apple\RetroCore.Machines.MacIIci\DOCS\ADB-REALRATE-HANDOFF.md`

This is a self-contained handoff so a fresh LLM can resume the Mac IIci ADB real-rate fix cold,
without re-deriving anything. Read this top-to-bottom first; the package `TODO.md`
"SESSION HANDOVER 2026-06-17" section has the same material in more detail.

---

## 0. ✅ RESOLVED (2026-06-18) — the IIci BOOTS AT THE REAL 921.6 kHz PIC RATE

The InitADB real-rate deadlock is FIXED and the real rate is now the **shipping default**
(`MacIIciMachine` no longer hard-codes the over-tick 4.0). Verified end-to-end:
`Diag_FullBoot_PicFirmware_WithScsi` (now real-rate) AND `Diag_FullBoot_PicFirmware_WithScsi_RealRate`
both reach the Finder desktop — **2462 SCSI reads, non-gray display, 0 F-Line traps** — and the InitADB
device-scan drains at the real rate (`busyClear 0xA96E = 1`). Regression-clean: Chips.MOS 310, Chips.Apple
335, MacIIci non-Explicit 56.

**The three bugs, in the order they had to be fixed (full detail in §4b/§4c below):**
1. **Host→firmware byte delivery never happened** — the VIA shift-out "Mac shortcut" only delivered the byte
   on an IFR-write ack the ROM never issues. (Fixed first; commit "deliver the host shift-out command byte".)
2. **The modem mis-modelled the GI wired-AND CB2 port** — it decided send-vs-receive from the PIC TRIS, but
   the PIC1654S passes `trisMask=0x00` (no TRIS), so the firmware never received the host's command bits and
   bit-banged a bogus 0xFF. Fixed by making the **host VIA's SR mode** the discriminator and reading the
   command LIVE off the VIA SR (`ExternalShiftOutBit` / `OnPullHostBit`). (Commit "model the GI wired-AND CB2".)
3. **The host's shift-out WINDOW closed before the slow firmware read** — the instant SR interrupt let the
   host race past after ~38 cycles, long before the 108×-slower firmware reached `function_011`. THE FINAL
   FIX: defer the SR interrupt until the firmware has actually clocked all 8 bits out of the VIA SR
   (`ShiftRegister.ExternalShiftOutBit` raises the SR IFR on its 8th bit; the enabled shift-out `Write` no
   longer fakes it). Now the host waits for the firmware → the window stays open → the firmware reads the real
   command → the keyboard/mouse are probed → the scan drains. (This commit.)

Everything below is the investigation trail that led here; kept for context.

**✅ LIVE MOUSE/KEYBOARD — WORKING at the real rate (2026-06-18).** The full ADB chain now lights up
(`RealRom_Boot_LiveMouse_RealRate_Works`, regression-asserted): the host's Talk-R3 device scan DECODES exactly
(`DbgCommands=267`, `lastCmd=0x3C` = Talk mouse reg0), the mouse RETURNS movement packets (`MouseTalks=76`),
and those are CLOCKED BACK to the firmware (`ResponseBits=1264`) — all 0 before. Boot still reaches the desktop
(2462 reads, non-gray, 0 F-Line); Chips.Apple 335 / MacIIci 56 green.

THE FIX (in `MacIIciMachine.ApplyFirmwareRateAdbCalibration`): two things, both verified by
`RealRom_Boot_HostVsDecodedCommand_RealRate_Diagnostic` decoding the host's exact `0x0F 0x1F .. 0xFF` scan:
  1. **The firmware encodes the bit in the LOW**, not the high (short low ≈11 = "1", long low ≈20 = "0"; the
     high is a near-constant inter-bit gap). New opt-in `ADBBus.CalBitDecodeOnLowEdge`/`CalBitLowTicks=16`.
  2. **The sync HIGH is only ≈22 steps** — the old `CalTsyncTicks=90` MISSED it, so `LineChangeW` stayed in
     the `Attention` state through the real command's bit cells and framed a later idle gap as the sync,
     slipping the frame and dropping a bit. Set `CalTsyncTicks=5` (the first high after the attention is the
     sync; any small value catches it). The firmware frame is: ≈247 LOW attention → ≈22 HIGH sync → 8
     low-encoded bit cells → stop.
The response/send path (`CalShortTicks=11`/`CalLongTicks=22`/`CalSrqTicks=247`) was already right — once the
command decoded, the mouse responded and the firmware read it back. The new `mouse.*` CLI commands
(mouse.move/down/up/click) drive this live path for scripted testing.

**✅ RESOLVED (2026-06-24) — the System CURSOR now TRACKS.** `RawMouse`(0x082C) / `Mouse`(0x0830) move with
injected motion (regression `RealRom_Boot_LiveMouse_MovesCursor_RealRate`: RawMouse leaves its resting value;
under steady positive deltas the cursor drifts to the screen corner and clamps, e.g. `Mouse=(479,639)`).

THE PRIOR "host-side ADB Manager" THEORY WAS WRONG. It was based on `DbgHostBytesOut` growing — but that is
the MODEM-side bit assembler in `AppleADBModemPic`, NOT what the host CPU actually latches. New diagnostic
`Diag_LiveMouse_ReplyByteFraming_RealRate` added two side-effect-free VIA counters (the byte the host SR
*actually* latched + a dropped-reply-bit counter) and proved: the transport is fine (modem byte count and
host-VIA latched-byte count track in lockstep; dropped bits are a fixed early-boot artifact, not per-reply),
but **the bytes the host CPU latched were ALL 0xFF** even while the ADB-bus mouse generated real responses
(`MouseTalks`→2690, `RespBits`→43k). I.e. the firmware never read the device response back — it timed out and
forwarded "no data" (0xFF) for every poll. The System wasn't ignoring mouse bytes; it never received any.

ROOT CAUSE: the ADB **stop-to-start delay (Tlt)** in `ADBBus.cs` — how long after the host command the device
drives its response start bit — was the ONE send timing never recalibrated to the firmware rate. It stayed at
the 2 MHz-era `324/4 = 81`, which lands JUST past the firmware's RA3 read window (`function_065/067`), so the
firmware gave up before the response began. FIX: made it a calibration knob (`ADBBus.CalTltTicks`, default 81 so
every other caller is unchanged) and set `CalTltTicks = 50` in `MacIIciMachine.ApplyFirmwareRateAdbCalibration`.
The working window is wide and flat (measured 20/50/70 all track identically; only 81 fails) — 50 is central.

SIDE EFFECT (expected + healthy): InitADB now performs the REAL device enumeration (the keyboard/mouse respond,
the scan assigns + services addresses) instead of the old buggy fast-but-false drain (every device read as
EMPTY because the firmware never got a response). So the ADB-init wait loop clears later than before (was <60M):
measured 2026-11-23 by running `AdbPicFirmware_InPlaceSwap_ClearsAdbStall` by name, the last step in the loop
was 94,269,637 (this line said ≈319M earlier; that figure was not reproduced);
the full boot is unchanged (`Diag_FullBoot`: 2462 SCSI reads, non-gray, 0 F-Line). `AdbPicFirmware_InPlaceSwap_
ClearsAdbStall` budget was bumped 60M→450M accordingly. POSSIBLE FOLLOW-UP: InitADB enumeration is slow in
PIC-step time (many polls); it completes correctly (not a deadlock), but could be profiled later.

LESSON: the old `RealRom_Boot_LiveMouse_RealRate_Works` regression only checked the SEND path (`MouseTalks`/
`ResponseBits > 0` = the device is addressed + responds) and stayed green throughout — it could NOT catch this
bug because the device responding ≠ the firmware reading the response ≠ the host latching real bytes. The new
regression asserts the END-TO-END result (RawMouse actually moves).

---

## 1. The goal (one sentence)

Make the Mac IIci boot **with the ADB transceiver firmware running at its true speed (921.6 kHz)**, so
the machine runs at real-time (audio doesn't under-run) and the **mouse and keyboard work**.

## 2. What works / what doesn't

- ✅ The IIci **boots to the System 7 Finder desktop** — but only via a **band-aid**: the ADB PIC runs
  ~100× too fast (`picInstrPerHostTick: 4.0`, the "over-tick"). That boots, but it's accidental, the machine
  is sub-real-time (audio under-runs), and **mouse/keyboard do NOT work** (no genuine ADB exchange happens).
- ❌ Running the ADB PIC at its **real rate** (`921600 / 25e6 ≈ 0.0369` instr per host tick) → the boot
  **hangs** in ADB initialisation (`InitADB`). This is a **genuine deadlock**, not slowness (verified: 300 M
  steps, never advances).

## 3. Architecture (what this is)

The IIci has a tiny microcontroller (Apple **342S0440-B**, a **PIC1654S**) between the 68030 and the
keyboard/mouse. We run its **real firmware** on a `Pic16C5xCpu` core (LLE). The firmware bit-bangs the ADB
bus (RA2/RA3) and talks to the host over VIA1: **newaction** (PB4/PB5), the **shift register** (CB1/CB2),
and **IRQ** (PB3). The host ROM's ADB Manager queues commands and runs an interrupt-driven state machine to
exchange bytes with the firmware.

Key files:
- `src\Chips\RetroCore.Chips.Apple\src\ADB\AppleADBModemPic.cs` — the LLE modem (PIC core + the
  CB1/CB2/IRQ/newaction bridge to VIA1).
- `src\Chips\RetroCore.Chips.Apple\src\ADB\ADBBus.cs` — HLE keyboard/mouse + the line-level
  decode (`LineChangeW`); thresholds (`AdbShort=85/AdbLong=157/attention=1200/Tsync=90`) are 2 MHz-derived.
- `src\CPU\RetroCore.CPU.PIC16C5x\` — the PIC core.
- `src\Chips\RetroCore.Chips.MOS\src\VIA\MOS6522\` — VIA1 (`MOS6522VIA.cs` + `ShiftRegister.cs`).
- `src\Machines\Apple\RetroCore.Machines.MacIIci\src\MacIIciMachine.cs` — wiring (search "ADB", "OnCb2Output",
  "OnShiftBitToHost", "ExternalShiftInBit", "SetViaState").

## 4. The deadlock, fully traced (host 68030 side, ROM = `368CADFE - Mac IIci.ROM`)

```
ROM+0xA8E6   InitADB busy-wait:  btst #5,(0x15D,A3) ; bne self   ← spins forever at real rate
   ▲ released only by ▼
ROM+0xA96E   bclr #5,(0x15D,A3)  inside ADB_ServiceDeviceScan (0xA8F8/0xA906) when the pending mask
             (0x14C,A3) drains. Builds the mask from addresses that respond, services them; an address is
             removed only when its poll returns "EMPTY".
   ▲ each device poll goes through ▼
ROM+0xAA1A/0xAA22 → 0xAA36  build "Talk R3 addr" command; jsr (A1), A1 = *(0x5F0)
ROM+0xA3DC   ADB_EnqueueCommand (= *(0x5F0)) — ASYNC: enqueues into the ring (tail 0x148 / head 0x144 /
             bounds 0x13C-0x140, A3 = *(0xCF8)), sets (0x15D) bit2 queue-lock, kicks the state machine,
             returns immediately. (Measured: it RETURNS, it does NOT hang.)
ROM+0xA42C   kicker → jmp (0x130,A3)
ROM+0xA5AA   ADB_StateHandler_Initial — the SINGLE state handler (A0 always 0x4080A5AA). Reentrancy-guarded
             (bset #4,(0x15E,A3)). Runs the transaction as SYNCHRONOUS bit-shift spin loops:
                 do  FUN_4000a68e()  while ((0x163,A3) < 8)     // shift 8 command bits
                 while ((0x163,A3) != 0) FUN_4000a6e6()         // drain
             (0x163,A3) = bit counter. FUN_4000a656 / a5f6 / a67c / a68e / a6e2 / a6e6 = the low-level
             VIA-SR / newaction PER-BIT primitives that exchange bits with the PIC firmware.
```

Invocations of 0xA5AA: **~1176× at over-tick (completes → boots)** vs **~1523× and counting at the real rate
(never finishes)**. **The deadlock is one of these per-bit spin loops/phases not converging at the real PIC
rate** — i.e. the per-bit firmware↔host shift timing is wrong.

## 4b. SESSION 2 UPDATE (2026-06-18) — host→firmware byte delivery FIXED; real-rate still hangs on a SECOND bug

**What was found and fixed this session (committed, fully regression-clean):**

- **ROOT CAUSE #1 (FIXED): the host→firmware command byte was NEVER delivered — at EITHER rate.**
  Measured: `DbgHostBytes = 0` (over-tick AND real). The IIci ROM sends each ADB command by writing the
  VIA1 shift register in **shift-out-under-external-clock** mode (ACR=`0x1C`, set by ROM `a656`); the PIC
  firmware reads it bit-by-bit in `function_011` (0x077: drive CB1 RB2, sample CB2 RB3). But the VIA's
  "Mac-compatibility shortcut" only delivered the whole byte to the modem on an **IFR-write ack**
  (`IrqAcked → OnShiftOutput → OnByteFromHost`) — which the ROM **never issues for a shift-out** (it clears
  the SR flag by *reading* the SR, not by writing IFR). So the firmware's `function_011` read **stale CB2**
  forever. The over-tick boot only "worked" by accident: the fast PIC sits in its idle/timeout path
  (`function_005/007`) and the host reads the idle autopoll bytes as "no device" → scan drains.
- **FIX:** new opt-in `MOS6522VIA.ExternalShiftOutEnabled` (set true only for the IIci LLE modem). When set,
  a shift-out SR write delivers the byte to the modem **immediately** (`OnShiftRegisterTX` at write time)
  **in addition** to the instant SR IFR the ROM relies on. The byte now reaches the firmware's RX queue and
  `function_011` reads the real command. `DbgHostBytes` is now 343 (over-tick) / 428 (real).
  Files: `Chips.MOS/.../ShiftRegister.cs` (+flag, Write), `MOS6522VIA.cs` (+property),
  `Machines.MacIIci/src/MacIIciMachine.cs` (set the flag in both wiring sites).
- **DEAD END (do NOT retry): deferring the SR IFR until 8 real CB1 edges REGRESSES the over-tick boot.**
  Tried first; over-tick `busyClear` went 1→0, `newactionChanges` 1696→2 (host hangs immediately). The ROM
  does NOT wait per-bit for the PIC after a shift-out — `a656`→`a5dc-a5ea` is a **timed** delay loop
  (`dbf D0` for `*(0xcea)>>4` iterations polling PB0), NOT an IFR wait. Removing the instant IFR desyncs it.
  The instant IFR is load-bearing; keep it. (This is why the previous session declined the "full bit-level
  CB2" option — it's correct to decline the *deferral*; the right move was to keep instant IFR AND deliver
  the byte.)

**ROOT CAUSE #2 (STILL OPEN — this is now the EXACT next blocker): the ADB line-level decode is mis-calibrated
for the firmware's real bit-bang rate.** With byte delivery fixed, the real-rate macro behaviour is unchanged
(`busyClear` still 0; deadlock confirmed). The newaction timeline shows WHY:
  - **Over-tick:** the PIC idles in `function_005/007` (PC 0x059/0x05A/0x05B/0x091/0x092) → host reads
    "empty" → scan drains → boots.
  - **Real rate:** the PIC ENGAGES the real transaction in `function_060/061` (PC 0x194 = right after
    `call function_011`; then 0x039/0x011/0x01C) and cycles forever.
  At BOTH rates the ADB funnel is `Attentions=0 Commands=0` — `ADBBus.LineChangeW` **never frames an
  attention or decodes a command** from the firmware's RA2 bit-banging. Over-tick masks this (firmware idles,
  never needs the ADB bus); real rate exposes it (firmware engages, bit-bangs the command to absent devices,
  but the bus never decodes it → the firmware can't report "no device" correctly → host never drains).
  The `ADBBus` thresholds (`AdbShort=85/AdbLong=157/attention=1200/Tsync=90`) are **2 MHz-derived** but the
  firmware now runs at 921.6 kHz and `ADBBus` measures dtime in **PIC-step units** (1 PIC step = 1 ADB tick).
  Measured real-rate RA2 edge stream: idle-low dtime ≈ 1.6 M steps; bit cells ≈ `0:22 1:11` steps — these do
  not match the `attention≥1200` / bit-cell windows, so nothing frames.

**MEASURED (new diag `RealRom_Boot_EngagedAdbEdgeWidths_RealRate_Diagnostic`, real rate, armed @ 28.4 M):**
the firmware's ENGAGED RA2 waveform is a tight REPEATING frame (dtime in PIC-step units):
```
[0:489][1:247]  then ~10× [0:22 1:11]  then [0:21 1:21]   ... repeat
```
`Att=0 Cmd=0`. Two things this proves:
  - **No low pulse is ≥1200** (widest low = 489), so the `attention≥1200` gate in `LineChangeW` can never fire
    at the firmware's real rate — the 2 MHz-tick thresholds don't fit the PIC-step timebase the modem feeds.
  - **BUT the bit cells are all IDENTICAL (22-low / 11-high).** A real ADB *Talk* command encodes the device
    ADDRESS in varying bit widths; uniform cells mean **this is NOT an ADB command** — it is the firmware's
    idle/poll-loop `PORTA` writes (`0xfb`=line high / `0xf7`=line low in `function_004`/main loop), NOT a real
    `function_063` ADB-send. This matches the host side: at the real rate the firmware is stuck cycling the
    host-read path (`function_060/061`, PC 0x194) and **never dispatches a real ADB Talk to the bus**.

### 4c. CORRECTION + deeper characterization (2026-06-18, later) — the firmware DOES emit ADB; it bit-bangs a DEFAULT 0xFF

The "firmware never emits a real ADB command" claim two paragraphs up is **WRONG** — disproved by the new
`RealRom_Boot_FirmwarePcHistogram_RealRate_Diagnostic` (real rate, engaged window). The firmware DOES dispatch
the ADB send and bit-bang commands:
```
mainPoll(0x00E-064)=43k  shiftOut(fn_009)=103k  shiftIn(fn_011)=54k  bitBang(fn_022/023)=88k
adbRecv(fn_029)=0  adbSend(fn_057/063 @0x164/0x1A0)=66k  reset=0
```
`function_022/057/063` run heavily. But `function_029` (ADB-line RECEIVE) = **0**: the hot loop is
`function_067` @0x1CB which counts down 0x11=26 iterations waiting for RA3 to go low (a device response) and
always times out → the firmware reports "no device" for every address.

**The decode itself works once calibrated.** `ADBBus`'s thresholds are now instance-configurable
(`Cal*Ticks` fields, defaults reproduce the old 2 MHz constants exactly — regression-clean). With
`CalAttentionTicks=200 / CalTsyncTicks=60 / CalBitTicks=16` the new
`RealRom_Boot_AdbCommandDecodeTrace_RealRate_Diagnostic` frames cleanly: `Attentions=10 Commands=10`, full
attention→sync→8 bits→TStop progression. **BUT every command decodes to `0xFF`** because the firmware's bit
cells are all identical (HIGH≈22 / LOW≈11 PIC-steps → all bits "1").

**ROOT CAUSE #2a (FOUND + FIXED): the modem mis-modelled the GI wired-AND CB2 port.** `function_011` was
reading `0xFF` because the modem decided "firmware sending vs receiving" from the PIC port direction
(`_cb2IsOutput = (trisMask & 0x08)==0`). But the PIC1654S is a **GI NMOS wired-AND port with no real TRIS** —
`Pic16C5xCpu.RegFile.cs:247` passes `trisMask = 0x00` for every GI PortB write ("GI drives full 8 bits, no
tris"), so `_cb2IsOutput` was **always true** → the modem always took the SEND branch and NEVER presented the
host's command bits during `function_011`, so the firmware sampled the idle-high CB2 = `0xFF` and bit-banged a
bogus "Talk addr 15". FIX: the authoritative sender/receiver discriminator is the **host VIA's shift-register
MODE** (the host puts its SR in shift-OUT to send a command, shift-IN to read a reply), not the PIC port. New
`MOS6522VIA.ExternalShiftOutBit()` returns the next live, recirculating SR bit when the VIA is in shift-out
mode or `-1` otherwise; `AppleADBModemPic` pulls it on every firmware CB1 edge (`OnPullHostBit`) and uses the
`-1` result to know the firmware is the sender this edge. This models the real wired-AND CB2 line exactly and
drops the out-of-band RX queue. Regression-clean (Chips.MOS 310 / Chips.Apple 335 / MacIIci 56 / full-boot
2462 reads, non-gray, 0 F-Line). Files: `ShiftRegister.cs`, `MOS6522VIA.cs`, `AppleADBModemPic.cs`,
`MacIIciMachine.cs`.

**ROOT CAUSE #2b (STILL OPEN — the real-rate blocker): the host's shift-out WINDOW closes before the slow
firmware reads.** With #2a fixed, `DbgHostBytes` (host→fw bits actually pulled) is **342 at over-tick but 0 at
the real rate** — `OnPullHostBit` returns `-1` every time the firmware clocks CB1, i.e. **the VIA is never in
shift-out mode at the instant the real-rate firmware reaches `function_011`**. The host writes the command
(ACR=shift-out, a656), gets its instant SR interrupt, runs its timed PB0 delay (a5dc–a5ea), and switches the
VIA to shift-IN to read the reply — all BEFORE the 108×-slower firmware dispatches through newaction to
`function_011` and clocks its 8 CB1 edges. At over-tick the firmware is fast enough to read inside the window;
at the real rate it is not. So the command-send (host VIA shift-out) and command-read (firmware `function_011`)
do not overlap in time at the real rate. This is a genuine host↔firmware TIMING/handshake mismatch, NOT a
content or threshold problem.

**EXACT NEXT STEP (MAME oracle now genuinely needed):** on real hardware these DO overlap (it boots). So the
window sizing is the question: does the host hold the VIA in shift-out until the firmware signals it read the
byte (the SR interrupt the firmware raises by clocking 8 CB1 edges), or does the timed delay (a5dc–a5ea,
`*(0xcea)>>4` iterations) span long enough for the firmware? Capture in MAME 0.244 (`F:\Prog\Mame_0244`):
(a) how long the VIA stays in ACR=shift-out (0x1C) per command, vs how long the firmware takes to reach +
finish `function_011`; (b) whether MAME's firmware actually reads inside that window. Candidate fixes to weigh
once the MAME timing is known: the host's VIA-access E-clock penalty (which paces a5dc–a5ea) may be undercharged
so the delay is too short in firmware-time; OR `function_011` should be driven by the SR-IFR handshake (firmware
clocks 8 edges → IFR → host proceeds) rather than the timed delay — but note the deferred-IFR experiment in
§4b regressed the boot, so any IFR-gating must keep the host's instant completion for the OTHER paths. Reusable
tools now in place: `RealRom_Boot_FirmwarePcHistogram_RealRate_Diagnostic`,
`RealRom_Boot_EngagedAdbEdgeWidths_RealRate_Diagnostic`, `RealRom_Boot_AdbCommandDecodeTrace_RealRate_Diagnostic`
(+ the `ADBBus.Cal*Ticks` knobs and `DbgEdgeLineState`/`DbgEdgeCommand` trace, + the `OnPullHostBit`/
`ExternalShiftOutBit` live CB2 model). Section 5 below stays ruled out.

## 5. Ruled OUT (do NOT re-chase these — each disproven with data this session)

- **Clock rate** — CONFIRMED correct vs MAME: `PIC1654S(...,3.6864_MHz_XTAL)` ÷4 = 921.6 kHz, 68030 = 25 MHz
  (27:1) = our `_picInstrPerHostTick`. (Shipping machine still hard-codes the over-tick 4.0; real rate is
  test-only.)
- **ADB line polarity** — was inverted vs MAME `porta_w` (`write_linechange(BIT(data,2)^1)`); FIXED.
- **SR byte delivery** — replaced the assemble-8-bits-and-inject hack with a faithful bit-level external SR
  clock (`MOS6522VIA.ExternalShiftInBit` + `AppleADBModemPic.OnShiftBitToHost`). Made the real-rate numbers
  byte-identical → SR delivery is NOT the divergence.
- **CB2 line** — modeled the VIA→modem CB2 direction with MAME's `set_via_data` clock-phase race-fix
  (`AppleADBModemPic.SetVia1Cb2`, gated on `!_cb1Out`) + idle-high `_cb2In`. Regression-clean but INERT here
  (the VIA SR is in shift-in mode → `OnCb2Output` never fires during the handshake).
- **The scan / queue / service logic** — fine; it simply never gets its transactions back.

## 6. EXACT next step

Instrument the real-rate run to find **which spin loop the state handler 0xA5AA sits in and the stuck
`(0x163,A3)` bit-count value**:
1. Force-disassemble + decompile `FUN_4000a68e`, `FUN_4000a6e6`, `FUN_4000a656` in Ghidra (uncarved). These
   are the per-bit VIA-SR/newaction primitives. Find exactly what VIA register / CB1 / CB2 / IRQ / SR-IFR
   condition each one polls to advance `(0x163,A3)`.
2. At the real rate, trace where the CPU spins inside 0xA5AA (which sub-primitive PC, what `(0x163,A3)` is
   stuck at, what VIA1 IFR/IER/SR/ACR state is at that moment).
3. Compare against what the **PIC firmware** is delivering per bit at that instant (the modem's
   `DbgCb1Rising`, the VIA SR `_data`/`_extBitCount`, the firmware PC). The mismatch IS the bug.
4. **MAME oracle** (strongly recommended): MAME 0.244 (staged at `F:\Prog\Mame_0244`) runs this exact
   firmware at the real rate and BOOTS. Breakpoint the same ROM addresses there
   (`bp 4080A5AA`, `bp 4080A8E6`, watch `(0x163)`/`(0x15D)`) and diff the per-bit VIA/SR sequence vs ours.
   MAME wires the modem CB1/CB2 straight to the VIA (`via_clock/data_callback → write_cb1/cb2`) and the
   VIA CB2 back (`cb2_handler → set_via_data`) — that bidirectional bit-level CB2 may need the
   "full VIA bit-level CB2" change (the MOS6522 SR driving `OnCb2Output` per shifted bit), which was the
   declined option this session and may be what's actually required.

## 7. Diagnostics already built (all `[Explicit]`, in `tests\MacIIciMouseBringupTests.cs`)

Run any with (replace the test name):
```
dotnet test E:/Dev/Repos/Ronny/RetroCore/src/Machines/Apple/RetroCore.Machines.MacIIci/tests/RetroCore.Machines.MacIIci.Tests.csproj --filter "FullyQualifiedName~<TestName>" --configuration Release --nologo --logger "console;verbosity=detailed"
```
- `RealRom_Boot_LleAdbRealRate_InitAdbStall_Diagnostic` — over-tick vs real-rate bridge counters + RA2 edges.
- `RealRom_Boot_PicPcHistogram_WhileLineLow_Diagnostic` — proves the over-tick "attention" is an idle artifact.
- `RealRom_Boot_LleAdbRealRate_BigBudget_SpeedVsDeadlock` — proves it's a deadlock (300 M steps).
- `RealRom_Boot_NewActionHandshakeTimeline_Diagnostic` — newaction transition timeline both rates.
- `RealRom_Boot_Cpu68030PcHistogram_RealRate_Diagnostic` — 68030 PC histogram (find the ISR/primitive).
- `RealRom_Boot_AdbScanCompletionCounters_Diagnostic` — scan-entry 0xA8F8 / busy-clear 0xA96E counts.
- `RealRom_Boot_AdbScanFlow_OrderedTrace_Diagnostic` — ordered first-hit/count of the scan-flow PCs.
- `RealRom_Boot_AdbTransactionPrimitive_Locate_Diagnostic` — captures A1=*(0x5F0)=0x4080A3DC, proves it returns.
- `RealRom_Boot_AdbStateMachine_Trajectory_Diagnostic` — captures the state handler (A0 at 0xA45C = 0xA5AA).
- `RealRom_Boot_AdbPollResponseByte_Diagnostic` — INCONCLUSIVE (the `(A3+...)` reads hit fill RAM; needs the
  real `A3` ADB-globals base = `*(0xCF8)` resolved first).

**Regression gates (must stay green after any change):**
```
dotnet test .../RetroCore.Chips.Apple/tests/...    (335 pass)
dotnet test .../RetroCore.Chips.MOS/tests/...      (304 pass)
dotnet test .../RetroCore.Machines.MacIIci/tests/... --filter "TestCategory!=Explicit"  (56 pass)
```
**Full-boot validator** (proves the over-tick desktop boot still works — ~4 min):
`Diag_FullBoot_PicFirmware_WithScsi` in `tests\MacIIciMilestoneSequenceTests.cs` — expect SCSI reads = 2462,
NON-GRAY display, 0 F-Line traps. The milestone gate stops BEFORE InitADB, so it does NOT catch ADB
regressions — always run the full-boot validator after ADB changes.

## 8. Tools / references

- **Ghidra MCP** — DB `368CADFE - Mac IIci.ROM` is open and annotated at ROM+0xA3DC, 0xA5AA, 0xA984, 0xA96E.
  Base 0x40000000; the running ROM mirror is 0x40800000 (mask offsets with `& 0x7FFFF`).
- **PIC firmware** — `E:\Dev\Repos\Ronny\RetroCore\src\Chips\RetroCore.Chips.Apple\tests\Harness\Firmware\342s0440-b.bin`;
  annotated disassembly (macseadb88) at `C:\Users\ronny\Downloads\adb\342s0440-b.s`.
- **MAME** — `E:\Dev\Emulators\mame\src\mame\apple\maciici.cpp` + `adbmodem.cpp` (the `set_via_data` race-fix
  comment is the key clue); oracle build staged at `F:\Prog\Mame_0244`.
- **ROMs** — `C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\Macintosh\Roms`.
- **CPU register read** in tests: `machine.Cpu68030.State.A0/.A1/.A3/.PC`; CPU-visible byte read:
  `machine.Cpu68030.ReadByteForDebugger(addr)` (NOTE: low-mem logical reads can hit fill RAM — the live CPU
  register is the source of truth, as for A1=*(0x5F0)).

## 9. Commits from the investigation session (on `master`)

```
b462de0cb  locate the ADB Manager state handler (ROM+0xA5AA) - deadlock is its bit-shift phase
b0a024cab  identify *(0x5F0) as async ADB_EnqueueCommand; deadlock is the state machine
96017e02f  resolve scan-flow contradiction - first transaction never completes at real rate
9bcc9ef61  model bidirectional CB2 line (MAME set_via_data race-fix) + scheduler/MAME compare notes
1ca973a60  pin exact InitADB deadlock mechanism (host scan service loop)
a674fe224  fix line polarity + faithful bit-level VIA SR clock; pin InitADB deadlock
```

## 10. Hard rules (from CLAUDE.md — non-negotiable)

- NO boot patches / ROM bypass / fake values / error-swallowing. Fix the producer, never fool the consumer.
- NO Claude attribution in git commits. Commit straight to `master` (never create a branch).
- Any change under `Nuget\RetroCore.Machines.*\` → run `pwsh src\eng\scripts\sync-port-status.ps1`
  before reporting done.
- C#: no LINQ, no `foreach` in hot paths, named delegates (no `event Action`), keep comments.
- Windows: use PowerShell (the Bash tool is POSIX-only); cannot `cd X:` across drives.
