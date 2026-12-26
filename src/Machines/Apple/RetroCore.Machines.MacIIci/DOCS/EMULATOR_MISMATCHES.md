# Emulator Mismatches — Mac IIci ROM vs RetroCore

Documented differences between **ROM expectations** and **current emulator behavior**. Do not patch ROM or inject fake SCC RX (per `feedback_no_rom_bypass_hacks`).

---

## 1. SCC monitor stall (symptom, not root cause)

| | ROM | Emulator |
|---|-----|----------|
| Behavior | Poll SCC ChA RR0 bit 0 until RX byte | RR0=0x56, RxReady=0 — **correct per Z8530** |
| PC | `0x40842AA4` (`SCC_SerialMonitor_StateMachine+4`) | Parked indefinitely in NUnit landmark test |
| Root cause | Should not enter monitor on healthy IIci | POST `0xFDxx` fault path taken (Phase 2.5/4) |

**CONFIDENCE: HIGH** — see `BIOS_POST_Walkthrough.md` Phase 5.

---

## 2. VIA1 I/O alias probe (Phase 2.5)

| | ROM | Emulator |
|---|-----|----------|
| Test | `POST_Test01_VIA1_DecodeAliasProbe` walks `0x20000` stride | May return matching VIA1 data at alias offsets |
| IIci hardware | **No** `0x20000` I/O mirroring | If VIA1 decoded at `0x50F20000`, test mis-classifies machine |
| Effect | Wrong POST continuation / fault descriptor | Enters SCC monitor |

**CONFIDENCE: MEDIUM-HIGH** — macemu `mac-memory-map-reference.md` §3.2, §6.

---

## 3. VIA1 Port A model ID straps

| | ROM | Real hardware |
|---|-----|---------------|
| Expected | `0xC7` on Port A read for IIci path | Documented in walkthrough |
| Emulator | If wrong, POST may fault earlier | User-confirmed: `0xC7` prevents monitor entry |

**CONFIDENCE: HIGH** (user observation).

---

## 4. Basilisk II reference (not RetroCore)

Basilisk NOPs/patches several ROM init sites (`0x50F1A101`, model ID, SCC/SCSI init). Useful for **known divergence**, not as IIci hardware truth.

---

## Tracking

When Phase 2.5 is fixed, landmark `POST_NormalBootEntry` (`0x40841118`) should flip in `RealRom_Boot_CompositeBootProgressLandmarks`.
