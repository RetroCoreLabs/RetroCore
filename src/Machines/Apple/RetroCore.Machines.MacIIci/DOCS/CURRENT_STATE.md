# MacIIci Port — Current State

**Snapshot date:** 2026-06-06  
**HEAD:** `bfc10f64b` (master)

This file is the **two-minute read** that tells you where the MacIIci port is and what to attack first. For depth, follow the pointers in §7.

---

## 1. Snapshot at a glance

| | |
|---|---|
| Boot anchor reached | Phase 4 chip-init entry (~ROM+0x44690) |
| ROM instructions executed naturally | **18,146,624** |
| Documented landmarks reached | **14 / 35** |
| First non-ROM PC after stall | `0x000040A4` (uninitialised low RAM) |
| Current blocker | `SlotVInstall` A-line trap returns a handle whose master pointer was never written → `JSR (A2)` into garbage |
| Default-suite fast regression gate | ✅ green (Phase 1 → Phase 2.5) |
| Slow exploration fixture | `[Explicit]`, would time out at Phase 4 if run |
| Boot patches | **Disabled** — `feedback_no_rom_bypass_hacks` |
| ROM bypass / trap interception | **None** — boot runs the real ROM end-to-end up to the stall |

---

## 2. What works (cited)

Concrete checklist. Every item has either a passing test or a code line you can grep.

- **ROM loads by checksum (`368CADFE`)** — `RealRom_LoadsByChecksum` in `tests/MacIIciBootExplorationTests.cs`.
- **Reset vector lands at `0x4080002A`, SSP = `0x368CADFE`** — `RealRom_ResetVector_PointsIntoRomSpace`.
- **Boot overlay disables on first ROM read** — `BootOverlay_FirstRomRead_DisablesOverlay_WithoutPcReachingRom` in `tests/MacIIciMachineTests.cs`.
- **Phase 1 `POST_Main` reached (`0x40802E00`)** — asserted by the fast gate, `tests/MacIIciMachineTests.cs:238`.
- **Phase 2 `POST_DispatchTests` entry reached (`0x40802F18`)** — same gate, `:239`.
- **Phase 2.5 `POST_Test01_VIA1_DecodeAliasProbe` reached (`0x40803064`)** — `:240`.
- **Phase 2.5 `POST_Test01_Classifier_VIARegisterRMW` reached (`0x4080321A`)** — `:241`.
- **Phase 3 `POST_RouteResult` + Phase 4 entry + normal-boot dispatch** — `BootProgressLandmarks` table in `tests/MacIIciBootExplorationTests.cs`.
- **RAM walking-bit pattern test executes natively** (~5 M instructions) — `DOCS/HANDOFF.md`.
- **ROM checksum computes natively** at `STARTUPROMTEST` (ROM+0x44690).
- **VIA1 Port A model-ID strap = `0xC7`** — `src/MacIIciMachine.cs:776`, commit `eda7c60fe`. This is the single fix that unlocked Phase 2.5 passage.
- **Z8530 SCC complete per Zilog datasheet** — `src/Chips/RetroCore.Chips.Motorola/src/Z8530SCC.cs`.
- **MacRTC (343-0042-B) complete** — bit-serial protocol on VIA1 PB0-PB2, 256-byte PRAM with checksum, host-clock pass-through. `src/Chips/RetroCore.Chips.Apple/src/MacRTC.cs`.
- **AppleADBModem (342S0440-B) class built, 25 unit tests, wired into the machine** — commit `a1c3573df`. **Not yet exercised by boot** (boot doesn't reach Phase 10 ADB init).
- **MC68030 + MC68882 FPU validated by 100k+ single-step tests** — `src/CPU/RetroCore.CPU.MC68K/tests/`.

---

## 3. The exact stall

Source: `DOCS/HANDOFF.md:127–159` + `project_maciici_slotvinstall_handle` memory entry.

| | |
|---|---|
| Last ROM PC executed | `0x40805C58` |
| Jumps to | `0x000040A4` (uninitialised low RAM) |
| Instruction at the trap site | `A06E` — `SlotVInstall` A-line trap, at `0x40805C44` |
| Register state at the trap return | `A0 = 0x003D7C64` (System Heap handle), `A2 = 0x000040A4` (master pointer dereferenced from `(A0)`) |
| Instruction at the failure site | `JSR (A2)` at `0x40805C58` |
| Root cause | The IIci built-in **NuBus pseudo-slot 0 declaration ROM** is not emulated. On real hardware that ROM contains the VBL task handler code `SlotVInstall` installs. Our emulator allocates the handle but the master pointer is never populated, so the ROM jumps into garbage. |

Disassembly trace from `HANDOFF.md:148–152`:

```
40005c44: A06E                            ; SlotVInstall A-line trap
40005c48: movea.l (A0), A2                ; A2 = master pointer (= 0x000040A4)
40005c58: JSR (A2)                        ; jump into uninitialised RAM
```

---

## 4. Hardware gap audit (full)

One row per chip / subsystem.

| Chip | Status today | Gap to boot completion | File path | Blocker? |
|---|---|---|---|---|
| MC68030 + MC68882 | Complete, 100k+ test cases | — | `src/CPU/RetroCore.CPU.MC68K/` | No |
| VIA1 (MOS6522) | Complete; PA strap `0xC7` wired | — | `src/Chips/RetroCore.Chips.Motorola/src/VIA6522.cs` + `MacIIciMachine.cs:776` | No |
| RBV (Mac ASIC) | Wired — framebuffer + pseudo-VIA + BT478 RAMDAC | **ScrnBase polling** (low-mem `0x0824` / `0x02F4`) not ported. Display won't paint until that lands. | `src/Chips/RetroCore.Chips.Apple/src/RBV.cs` | Post-boot |
| RBV pseudo-VIA offset `0x01` | Returns `_monitorType`; MAME-correctness not audited | MAME audit, low priority | `RBV.cs::Read(0x01)` | Low |
| Z8530 SCC | Complete per datasheet | — | `src/Chips/RetroCore.Chips.Motorola/src/Z8530SCC.cs` | No |
| MacRTC (343-0042-B) | Complete (bit-serial protocol, PRAM, checksum, host-clock) | — | `src/Chips/RetroCore.Chips.Apple/src/MacRTC.cs` | No |
| AppleADBModem (342S0440-B) | Class + 25 unit tests + wired into `MacIIciMachine` | Not exercised yet (Phase 10 not reached) | `src/Chips/RetroCore.Chips.Apple/src/AppleADBModem.cs` | No (deferred validation) |
| NCR5380 SCSI | Partial — register decode + DRQ pseudo-DMA in legacy package | IIci-specific DRQ window not analysed | legacy `Emulated.HW` | Post-boot |
| ASC (Apple Sound Chip) | Stub in legacy | Full implementation deferred | (TBD `Chips.Apple/`) | Post-boot |
| SWIM / IWM (floppy) | Stub; IWM wired but TODO at `MacIIciMachine.cs:36` | Full implementation deferred | (TBD) | Post-boot |
| **NuBus pseudo-slot 0 declaration ROM** | **Missing** | **Implement as a memory-mapped region with byte sequences sourced from MAME `maciici.cpp` slot_rom / Basilisk `slot_rom.cpp` / NetBSD `mac68k/nubus/`** | (new — does not exist) | **YES — current blocker** |

---

## 5. Recommended next action — T1–T5

Distilled from `TODO.md:24–45`. Follow in order.

1. **T1 — Identify** what the IIci built-in pseudo-slot 0 declaration ROM contains. Primary sources: MAME `maciici.cpp` slot_rom, Basilisk `slot_rom.cpp`, NetBSD `mac68k/nubus/`, Inside Macintosh: Slot Manager.
2. **T2 — Disassemble** ROM around `0x00186` (the saved return PC in A6 at the failing trap) to find the slot iterator loop that called `SlotVInstall`.
3. **T3 — Empirical trace** — instrument the SystemBus (or the existing `IMemoryStreamer` per the streamer contract documented in `Abstractions/src/Diagnostics/IMemoryStreamer.cs`) to log the **first write** to physical address `0x000040A4`. If nothing writes there before the trap, that confirms the slot 0 ROM gap. If something does, follow that thread.
4. **T4 — Implement** the IIci slot 0 declaration ROM as a real memory-mapped region on the system bus, populated with byte sequences extracted from MAME. **No trap interceptor, no boot patch** — `feedback_no_rom_bypass_hacks`.
5. **T5 — Re-run** the regression tests. The fast gate stays green (Phase 1–2.5 doesn't depend on the slot ROM). The exploration fixture should advance past `0x40805C58`; document the next stall.

---

## 6. Regression coverage today

Two layers — keep both as you iterate on T1–T5.

**Default-suite fast gate (always runs, ~80 ms):**

- `tests/MacIIciMachineTests.cs::RealRom_Boot_ReachesPhase1Through2_5_Landmarks_FastRegressionGate` (committed in `bfc10f64b`)
- Single-step Run(1) loop, 5000-step hard cap.
- Per-landmark `Assert.That` so a failure points at the **specific phase** that regressed plus the **last successful step**, not a vague "boot didn't progress".
- Mutation-tested.

**Slow exploration fixture (`[Explicit]`, ~10 min if not stalled):**

- `tests/MacIIciBootExplorationTests` (whole class marked `[Explicit]` in commit `f0e213384`).
- Walks the 35-landmark `BootProgressLandmarks` table.
- Times out at Phase 4 (the `SlotVInstall` stall). Run explicitly via `dotnet test --filter ClassName=MacIIciBootExplorationTests` when iterating on the slot 0 ROM.

---

## 7. Document references (depth)

In rough order of "where to start":

| Document | When to read |
|---|---|
| `TODO.md` | The authoritative status fence + T1–T10 tracker. Update its fence after every iteration. |
| `DOCS/HANDOFF.md` | Most detailed step-by-step trap analysis. The `SlotVInstall` PC chain is at `:127–159`. |
| `DOCS/BIOS_POST_Walkthrough.md` | POST sequence reverse-engineered. Phase 4 chip-init depth still needs work (T7). |
| `DOCS/ROM_ANALYSIS_EVIDENCE.md` | High-confidence symbol renames. Use when cross-referencing PCs to symbolic names. |
| `DOCS/SCC_DIAGNOSTIC_MONITOR.md` | The SCC monitor state machine, in case the slot 0 fix surfaces SCC follow-ups. |
| `DOCS/MMIO_MAP.md` | Canonical IIci MMIO layout. The pseudo-slot 0 ROM has to land somewhere not in this map. |
| `DOCS/UNRESOLVED_ANALYSIS.md` | Known unknowns (descriptor `0xFDxx`, D7 bit 22, per-command SCC handlers). |
| `DOCS/ROM_SYMBOL_MAP.md` | 2081 Apple symbols catalogued. Use for naming new functions found during T2. |
| `DOCS/EMULATOR_MISMATCHES.md` | VIA alias + RBV aliasing notes. |
| Memory: `project_maciici_slotvinstall_handle.md` | The current blocker's working analysis. |
| Memory: `project_maciici_scc_post_probe_hypothesis.md` | RESOLVED (kept for the worked-example value — VIA1 PA strap unlock). |

---

## 8. Open questions / risks

- **MAME slot ROM extraction.** Byte sequences may not be cleanly extractable from MAME (license / format). Fall back to NetBSD `mac68k/nubus/` source or hand-author from Inside Macintosh: Slot Manager.
- **The next stall after T4.** Phase 4 chip-init has a lot of unresolved depth (`UNRESOLVED_ANALYSIS.md`). T7 (extend `BIOS_POST_Walkthrough.md`) is the likely gate after T4 lands.
- **ADB modem validation.** Wiring landed in `a1c3573df` but boot hasn't reached Phase 10 yet, so no real ADB key event has flowed through. Flag for post-boot validation.
- **No DRQ-window analysis for NCR5380 SCSI.** The legacy chip has the bones; the IIci-specific DRQ window is unanalysed. Deferred until SCSI probe actually runs in Phase 4.
