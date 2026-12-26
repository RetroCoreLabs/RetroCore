# Atari ST Successor Machines — Phased Port Plan

**Goal:** extend the working Atari ST emulation up the practical successor line:

```
ST (DONE) → Mega ST → STE → Mega STE → TT030          [Falcon030: OUT OF SCOPE]
```

**Falcon030 is deliberately excluded.** Its 56001 DSP alone is ~13,400 lines in
Hatari (a complete second CPU core), plus VIDEL (~1.2k) and the audio crossbar
(~2.2k) — the single hardest ~17k lines of the whole Atari line, and even Hatari's
Falcon is incomplete (VIDEL/SCSI/SCC). Skipping it removes all of that and leaves
a line with **no new CPU core and no exotic video chip**.

Reference emulator: **Hatari** at `E:\Dev\Emulators\68k\hatari` (src). Align every
hardware behaviour to its source; do NOT copy GPL code or measured data into this
MIT repo — reimplement the algorithm/registers. Memory: `reference_atarist_code`.

---

## What we already have (reuse inventory)

| Component | Status | Package |
|---|---|---|
| MC68000 core | ✅ | `CPU.MC68K` |
| MC68030 + 68882 FPU + 68030 PMMU | ✅ (Mac IIci) | `CPU.MC68K` |
| YM2149 PSG (full synth, Hatari-aligned) | ✅ | `Chips.GeneralInstruments` |
| WD1772 FDC + ACSI/DMA | ✅ | `Chips.WesternDigital` / `Chips.Atari` |
| MC68901 MFP (+ forward-compat hook) | ✅ | `Chips.Motorola` |
| MC6850 ACIA (RS=A1 board decode) | ✅ | `Chips.Motorola` / `Machines.AtariST` |
| Shifter video (3 ST modes, runtime switch) | ✅ | `Chips.Atari` |
| IKBD (kbd/mouse/joystick) | ✅ | `Chips.Atari` |
| SCSI bus + NCR5380 controller | ✅ (Mac IIci) | `Buses.SCSI` / `Chips.Apple`→generalise |
| MachineBuilder / scheduler / storage / capability ifaces | ✅ | `Machines.Base*` |

**Genuinely new across the whole remaining line:** the **BLiTTER** and the **STE
DMA sound**. Build each once; every later machine inherits it.

---

## Hatari source map (what to port each piece from)

| Piece | Hatari file | Lines | Notes |
|---|---|---|---|
| BLiTTER | `blitter.c` | 1,696 | block copy + 16 logic ops + halftone + HOG/shared bus |
| Video (ST/STE/TT modes + timing) | `video.c` | 6,139 | ST done; STE+TT additions are slices of this |
| STE/TT DMA sound + microwire LMC1992 | `dmaSnd.c` | 1,493 | 8-bit stereo PCM DMA replay |
| RTC | `rtc.c` | 305 | Mega ST RP5C15 / TT MC146818 |
| SCSI (NCR5380) | `ncr5380.c` | 1,163 | reuse ours |
| IDE | `ide.c` | 2,834 | Mega STE/TT optional; basic ≈ 400 |
| Per-model I/O register maps | `ioMemTab{ST,STE,TT}.c` | 195/291/274 | authoritative register addresses per model |
| Machine-type config | `configuration.c` | — | single `nMachineType` enum branched everywhere |

**Architectural lesson from Hatari:** it is ONE codebase with a single
`nMachineType` enum (MACHINE_ST/MEGA_ST/STE/TT/FALCON) — `video.c` and `sound.c`
handle ST, STE *and* TT in the same files via mode flags. The machines share ~90%.

---

## Architecture decisions (OO mapping of Hatari's machine-type model)

1. **ST family = one package, base + thin subclasses.** STF/STFM/Mega ST/STE/Mega
   STE all run 68000 + the same Shifter-derived video + YM2149 + MFP + WD1772.
   They live in `Machines.AtariST`:
   - `AtariSTMachine` stays the base (520/1040/Mega RAM configs).
   - `AtariSTEMachine` is a sibling/subclass adding the STE chips.
   - Mega ST / Mega STE are subclasses/config of the above.
   - **Chips are mode-flagged, not forked:** the Shifter gains STE/TT palette +
     scroll modes; do NOT create a second Shifter class. Mirrors Hatari's `video.c`.
2. **TT030 = a new machine class / package** (`Machines.AtariTT`), like
   `Machines.MacIIci` vs `Machines.MacClassic`. 68030-based, new video + memory
   map, but **reuses every chip + the 68030 core**.
3. **New chips land in `Chips.Atari`** (BLiTTER, STE DMA sound, RTC) so all Atari
   machines share them. SCSI reuse: generalise the Mac `MacScsiController`
   (NCR5380 wrapper) or add an `AtariScsiController` over the shared `Buses.SCSI`.
4. **Follow the standards every step:** MachineBuilder-only (never subclass
   ISystemBus), scheduler-registered chips at sensible (NOT per-instruction)
   rates, capability interfaces, `[Chip]`/`[ChipRegisterMap]` decoration,
   per-machine README + TEST-PLAN, `sync-port-status.ps1` after any `Machines.*`
   change, no LINQ/foreach, full XML docs.

---

## TOS ROM pairing (for a bootable config)

| Machine | TOS | EmuTOS |
|---|---|---|
| ST / Mega ST | 1.x | ✅ (default, free) |
| STE / Mega STE | 2.06 | ✅ |
| TT030 | 3.x | ✅ |

EmuTOS gives a free, redistributable bootable path for every model. Stage the
matching ROM under `%MyDocuments%\RetroCore\Machines\<Model>\ROMs\`.

---

## PHASE 0 — STF / STFM (≈ free)

A 1040STF/STFM is the machine we already emulate (integrated floppy; the RF
modulator is host output, N/A). Pure naming/config.

- [ ] Add `[Machine]` ids/display names for `520stf` / `1040stfm` (or document the
      existing `atarist` covers them) — or expose via the config id.
- [ ] Note in README that `atarist` = 1040STF.
- [ ] (Optional) expose the BLiTTER on a late-STF config once Phase 1 lands it.

**Done when:** the catalogue shows the STF/STFM variants and they boot identically.

---

## PHASE 1 — Mega ST (BLiTTER + RTC) — ✅ COMPLETE

Mega ST = ST + BLiTTER + RTC (separate keyboard / Mega bus = no emulation impact).
Both subsystems landed + boot-verified on real EmuTOS; next is Phase 2 (STE).

### 1A. BLiTTER chip (`Chips.Atari/src/Blitter/`) — ✅ DONE
Ported the algorithm from Hatari `blitter.c`. Register window `$FF8A00–$FF8A3D`.
- [x] `[Chip]` + `[ChipRegisterMap]` decorated `AtariBlitter : ChipBase, IMemoryDevice`
      (`AtariBlitter.cs` + `AtariBlitterRegister.cs` with control/skew bit-decode enums).
- [x] Registers: halftone RAM (`$FF8A00–$FF8A1E`, 16 words), source X/Y increment,
      source address, endmask 1/2/3, dest X/Y increment, dest address, X/Y count,
      blit control (HOP/OP), skew/NFSR/FXSR, line number / busy / HOG / SMUDGE.
      Offsets confirmed against `blitter.c`; byte-level big-endian assembly.
- [x] 16 logic operations (OP field, with need_src/need_dst flags) + 4 halftone
      operations (HOP field), SMUDGE source-indexed halftone.
- [x] Source/dest read-modify-write with endmasks, FXSR/NFSR skew handling
      (32-bit skew shift buffer, direction-aware shift/fetch).
- [~] Bus-arbitration: run-to-completion ("instant") timing — pixel-exact, BUSY
      clears on completion, GPU_DONE drives MFP GPIP3. Cycle-exact HOG/non-HOG
      bus-steal timing NOT modelled (only affects CPU↔blitter parallelism, not
      pixels); deferred until a timing-sensitive title needs it.
- [x] RAM read/write via an injected word read/write callback (like the Shifter),
      NOT a held bus reference.
- [x] Unit tests vs `blitter.c` behaviour: each logic op (clear/set/copy/AND/XOR/
      OR/~D/~S), endmask edges, halftone, multi-word line, multi-line copy with
      Y-increments, skew+FXSR, BUSY/OnDone, halftone-line rotation. 21 tests,
      deterministic, no host (`AtariBlitterTests.cs`).

### 1B. RTC (`Chips.Atari/src/Rtc/`) — ✅ DONE
Mega ST uses the Ricoh RP5C15. Ported from Hatari `rtc.c`.
- [x] `[Chip]` + `[ChipRegisterMap]` decorated `AtariMegaStRtc : ChipBase, IMemoryDevice`
      at `$FFFC21-$FFFC3F` (odd bytes only; 4-bit BCD digits on D0-D3). The window is
      already acknowledged by `AtariSTAddressTranslator` (a plain ST floats it $FF),
      so no decoder change — the Mega ST just installs the chip there.
- [x] Time/date registers backed by an injectable host-clock provider (read-only,
      like Hatari); year reported as GEMDOS-epoch (years since 1980); BANK=0 normal
      mode + BANK=1 fake-AM/AMZ minute latches (TOS 1.0x) + mode-register bank bit.
- [x] Tests: BCD digit decode (time + date), weekday, even-byte open bus, mode
      register high-nibble read, BANK=1 fake latches, host-clock-write-ignored (11
      unit tests). **Boot-verified: `MegaST_EmuTos_ReadsTheRtc_DuringBoot` proves
      EmuTOS reads the RP5C15 registers during boot to seed the GEMDOS clock.**

### 1C. Machine wiring (`Machines.AtariST`) — ✅ DONE (RTC pending)
- [x] `AtariMegaSTMachine` (subclass of `AtariSTMachine`) — same chip graph + the
      blitter installed/decoded/IRQ-wired on the bus. The base machine grew a
      `protected virtual bool HasBlitter` (false on a plain ST); the subclass flips
      it true and the base constructor does the rest (construct → AttachRam to the
      physical space → `AtariSTAddressTranslator.SetBlitterPresent(true)` →
      `GetSpaceMapper().InstallDevice` → GPU_DONE → MFP GPIP3).
- [~] Bus-arbitration hook — run-to-completion (instant); see 1A. Cycle-exact
      bus-steal deferred.
- [x] `[Machine]` id `megast`; capability interfaces unchanged (graphics/input/audio);
      shares the `AtariST` media folder.
- [x] README + TEST-PLAN entries; `sync-port-status.ps1` in sync.

**Done when:** Mega ST boots TOS/EmuTOS to the GEM desktop; a blitter test program
(or GEM blit-accelerated draw) produces correct pixels; blitter unit tests green.
**Status:** BLiTTER + AtariMegaSTMachine landed AND boot-verified. The Mega ST
boots EmuTOS to the GEM desktop with the blitter actively rendering (EmuTOS detects
it and routes GEM/VDI blits through it); `AtariMegaSTBlitterBootTests` runs that real
boot headless and asserts the blitter is used without flooding the framebuffer or
derailing the CPU. Two blitter bugs were found via that real boot and fixed:
 - x/y count 0=65536 must convert at REGISTER-WRITE time, not at blit start — a
   counted-down leftover 0 must stay 0 (do-while loop exits) or EmuTOS's degenerate
   y=0 blits flood 65536 lines and corrupt RAM (the "black desktop + Address Error on
   menu select" the first interactive run hit).
 - the NFSR weird case must reuse the last bus word (read OR write) and is gated on
   the NFSR register bit, fixing cursor/menu save-restore corruption.
The RP5C15 RTC (1B) is also done + boot-verified (EmuTOS reads it for the clock), so
**Phase 1 is COMPLETE**. ~45 new blitter + RTC + Mega-ST tests green. Next: Phase 2 STE.

---

## PHASE 2 — STE (DMA sound + 4096 palette + hardware scroll; BLiTTER reused)

STE = ST + BLiTTER (from Phase 1) + STE palette + hardware scroll/split + DMA
stereo sound + enhanced joypad ports.

### 2A. Shifter STE extensions (mode-flag the existing `AtariSTShifter`)
- [ ] **4096-colour palette:** 4 bits/channel with the STE bit order (the extra LSB
      is the *high* bit rotated in — verify the exact bit packing vs `video.c`).
      Make `PaletteToArgb` STE-aware via a mode flag; keep ST mode unchanged.
- [ ] **Hardware fine scroll:** HSCROLL (`$FF8264/$FF8265`) + line-width/offset
      (`$FF820E`, `$FF820F`) + the prefetch behaviour. Render with the horizontal
      pixel offset + per-line stride.
- [ ] **Split-screen / line-width** rendering.
- [ ] Tests: STE palette round-trip (4-bit), a scrolled render produces the shifted
      image, line-width changes the stride.

### 2B. STE DMA sound (`Chips.Atari/src/DmaSound/`)
Port from Hatari `dmaSnd.c`. New `ISoundChip` alongside the YM2149.
- [ ] `[Chip]` `SteDmaSound : ChipBase, IMemoryDevice, ISoundChip`.
- [ ] DMA replay: control (`$FF8901`), frame start/current/end address
      (`$FF8903–$FF890F`), mode (`$FF8921` — mono/stereo, 6.25/12.5/25/50 kHz).
- [ ] Microwire LMC1992 (`$FF8922` data / `$FF8924` mask) — master volume, tone,
      L/R mix (model the bits even if you approximate the analog filter).
- [ ] Reads 8-bit signed PCM from RAM via the DMA, replays at the selected rate,
      pushes into the `SoundMixer` (Tick→PushSample like the YM2149).
- [ ] Wire into the machine mixer alongside the PSG (two `ISoundChip`s mixed).
- [ ] Tests: a known PCM buffer replays at the right rate/amplitude; stereo split;
      microwire volume scales output; end-of-frame + loop behaviour.

### 2C. Enhanced joypad ports (optional, lower priority)
- [ ] The STE's two enhanced controller ports (`$FF9200+`) — directional + fire +
      paddle/lightgun. Map host gamepad; reuse the IKBD joystick host plumbing.

### 2D. Machine wiring
- [ ] `AtariSTEMachine` (sibling of `AtariSTMachine`) — ST chip graph + blitter +
      STE Shifter mode + DMA sound, via MachineBuilder.
- [ ] `[Machine]` id `ste` (+ `1040ste`/`520ste` configs); `IAudioMachine` mixer now
      has PSG + DMA sound.
- [ ] README + TEST-PLAN; `sync-port-status.ps1`.

**Done when:** STE boots TOS 2.06/EmuTOS; a 4096-colour picture displays correctly;
hardware-scroll demo scrolls smoothly; a DMA-sound sample plays at the right pitch.

---

## PHASE 3 — Mega STE (STE + 16 MHz + SCSI + UART)

Mega STE = STE in a desktop case + 16 MHz 68000 (with a 16-byte cache) + SCSI +
16550 UART + RTC + VME stub.

- [ ] `AtariMegaSTEMachine` (subclass of `AtariSTEMachine`).
- [ ] CPU clock 16 MHz (the cache is optional for correctness — model the clock).
- [ ] **SCSI:** reuse `Buses.SCSI` + a NCR5380 controller (generalise the Mac
      `MacScsiController` or add `AtariScsiController`) at the Mega STE SCSI window
      (`$FF8780`, verify vs `ioMemTab`). Wire a SCSI hard-disk image (drive C:).
- [ ] **16550 UART** (`$FF8C80`) — extra serial; reuse/extend the console plumbing.
- [ ] RTC (reuse Phase 1B or the MC146818 variant — verify which the Mega STE uses).
- [ ] `[Machine]` id `megaste`; README + TEST-PLAN; `sync-port-status.ps1`.

**Done when:** Mega STE boots TOS 2.06; SCSI hard disk mounts as a GEMDOS drive;
runs at the faster clock.

---

## PHASE 4 — TT030 (68030 + TT video + 2nd MFP + SCSI)

TT030 = 68030@32 MHz (reuse Mac IIci core) + TT video + second MFP + SCSI + TT-RAM.
**New package `Machines.AtariTT`.**

### 4A. CPU + memory
- [ ] Reuse `MC68KCpu` at `CpuLevel.M68030` + the 68030 PMMU/TTR (from Mac IIci).
- [ ] TT memory map: ST-RAM + **TT-RAM** (fast 32-bit RAM region) + ROM + I/O via
      MachineBuilder spaces. (Verify the TT memory map / `$FF8000`+ I/O vs Hatari.)

### 4B. TT video (extend the Shifter or a `TtShifter`)
Port the TT modes from `video.c`.
- [ ] TT shifter mode register (`$FF8262`) + the new modes: 320×480×256,
      640×480×16, 1280×960 mono, plus ST-compatible modes.
- [ ] **256-entry TT palette** (`$FF8400–$FF85FE`, 12-bit) — separate from the ST
      palette; 8-bit (256-colour) chunky/planar decode.
- [ ] Per-mode capabilities + the host scaling (reuse the dynamic XFactor/YFactor).
- [ ] Tests: each TT mode renders a known pattern; 256-colour palette mapping.

### 4C. Second MFP + SCSI
- [ ] Second MC68901 MFP (`$FFFA80+`) — reuse the MFP chip, second instance, wire
      its IRQs into the 68030 interrupt path.
- [ ] SCSI (reuse from Phase 3).

### 4D. Machine wiring
- [ ] `AtariTTMachine : MachineBase` in `Machines.AtariTT` — 68030 + TT video +
      YM2149 + DMA sound + 2× MFP + ACIAs + WD1772 + SCSI, via MachineBuilder.
- [ ] `[Machine]` id `tt030`; capability interfaces; README + TEST-PLAN; PORT-STATUS.

**Done when:** TT030 boots TOS 3.x/EmuTOS; a 256-colour mode displays; SCSI disk
mounts.

---

## Cross-cutting (every phase)

- [ ] MachineBuilder-only bus composition; never subclass `ISystemBus`.
- [ ] Schedule chips at sensible rates (NOT per-instruction — see the IKBD/FDC
      throughput lesson; the scheduler has a fast-path that pays off when the
      shortest interval is > 1).
- [ ] `[Chip]` + register-map + bit decoration so the `chip.*`/`video.*`/`sound.*`
      CLI surfaces light up; `display.info` already consolidates display info.
- [ ] Unit tests FIRST per component (deterministic, no host), then a machine boot
      fixture, then a manual TEST-PLAN pass.
- [ ] `pwsh src\eng\scripts\sync-port-status.ps1` after any `Machines.*` change.
- [ ] Per-machine `README.md` (standard template) + `docs/TEST-PLAN.md`.
- [ ] Update `RetroCore.Cli.csproj` ProjectReference for each new machine package so
      the catalogue discovers it.
- [ ] No LINQ / no `foreach`; full XML docs + inline comments; never mention AI in
      commits.

## Risks / unknowns to verify against Hatari before coding

- BLiTTER cycle/bus-arbitration accuracy (run-to-completion vs cycle-steal) —
  `blitter.c`. Most software only needs correct pixels + "not instant".
- STE palette bit packing (the rotated LSB) — `video.c` / `ioMemTabSTE.c`.
- STE DMA-sound replay timing + microwire — `dmaSnd.c`.
- TT video mode decode + the TT memory map / TT-RAM location — `video.c` /
  `ioMemTabTT.c` / `stMemory.c`.
- Exact register addresses per model — always confirm against `ioMemTab{STE,TT}.c`.

## Suggested execution order

```
Phase 0 (STF/STFM)  → Phase 1 (Mega ST: BLiTTER + RTC)
  → Phase 2 (STE: DMA sound + palette + scroll)
    → Phase 3 (Mega STE: SCSI + 16 MHz)
      → Phase 4 (TT030: 68030 + TT video)
```

Highest user-visible payoff: **STE** (4096 colours + smooth scroll + stereo sound).
The Mega ST is a "plumbing" milestone that lands the shared BLiTTER cheaply and
testably first. If you want the payoff sooner, fold the BLiTTER straight into the
STE and skip the separate Mega ST stop — same total work, one fewer milestone.
