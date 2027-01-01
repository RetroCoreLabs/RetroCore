# Mac IIci — Unit & Diagnostic Test Guide

The test project is `tests/RetroCore.Machines.MacIIci.Tests.csproj`
(NUnit). Tests fall into two kinds:

- **CI gates** — fast, deterministic, run on every build. They assert a known-good
  prefix of behaviour and fail loudly on regression.
- **`[Explicit]` diagnostics** — heavier, real-ROM-driven probes that you run by
  name when investigating a specific area. They print analysis and rarely hard-assert.

Most real-ROM tests are gated on the presence of the IIci ROM (and, for the ADB /
boot paths, the proprietary `342s0440-b.bin` PIC firmware). When those are absent the
test calls `Assert.Ignore` rather than failing — so a clean checkout without the
copyrighted ROM still goes green.

Run everything:

```
dotnet test tests/RetroCore.Machines.MacIIci.Tests.csproj -c Release
```

Run one test (or a family) by name:

```
dotnet test tests/RetroCore.Machines.MacIIci.Tests.csproj -c Release `
    --filter "FullyQualifiedName~RealRom_Boot_CaptureChordWav"
```

> `[Explicit]` tests do **not** run with the unfiltered suite — you must name them
> with `--filter`.

---

## Boot / POST regression

| File | Covers |
|------|--------|
| `MacIIciMachineTests.cs` | Core machine construction, the bus/memory map, reset behaviour, and `RealRom_Boot_ReachesPhase1Through2_5_Landmarks_FastRegressionGate` — the fast (~5000-step) gate that asserts the early-POST landmark sequence. |
| `MacIIciMilestoneSequenceTests.cs` | The **ordered cold-boot milestone table** (`MilestoneSequence_GreenPrefixGate` is the CI gate; `MilestoneSequence_FullDiagnostic` dumps every milestone reached + the first deviation). Also the `Diag_AdbHandshake_*` probes that compare the VIA1 CB1/CB2 shift handshake across modem tick rates. |
| `MacIIciBootExplorationTests.cs` | The large `[Explicit]` exploration suite (PC/landmark tracing, composite boot-progress landmarks, memory-progress landmarks, the classifier-is-not-diagnostic regression, ROM checksum capture). |
| `MacIIciBootPatchTests.cs` | Verifies boot proceeds with **no** ROM patches / bypass hacks (the project hard rule). |
| `MacIIciClassifierTraceTests.cs` | Traces the machine-ID classifier path (CPU.ID strap → model). |
| `MacIIciSymbolProviderTests.cs` | The DAP symbol provider for the ROM (name ↔ address resolution). |
| `MacIIciRomMap.cs` | Shared landmark/offset constants (`MacIIciRom.Live(offset)`), not a test fixture. |

## Sound / ASC — `MacIIciSoundTests.cs`

End-to-end audio: the Apple Sound Chip → `SoundMixer` → host pull. The deterministic
tests prove the path without the ROM; the `[Explicit]` diagnostics drive the real boot
chord and compare it against a reference recording.

| Test | What it checks |
|------|----------------|
| `Machine_exposes_a_mixer_with_the_asc_registered` | The `IAudioMachine.Mixer` wiring contract the SDL host relies on. |
| `Machine_asc_feeds_audio_through_its_mixer` | Deterministic FIFO-PCM → mixer → render path (square wave in, audio out). |
| `RealRom_Boot_CaptureChordWav` *(Explicit)* | Boots the real ROM, captures the raw ASC startup-chord stream to `Nuget/_maciici_chord.wav`, reports peak/RMS/zero-crossing frequency. **This is the WAV to listen to.** |
| `Compare_OurChord_Vs_RealMacII_Recording` *(Explicit)* | Hann-windowed Goertzel spectral compare of our chord vs a real Mac II recording — dominant-peak list, **cosine similarity**, RMS/peak loudness gap, and the octave-regression asserts (dominant peak > 400 Hz + a peak within 35 Hz of the real 522 Hz). |
| `RealRom_Boot_ChordThroughMixer_BalancedPull_Diagnostic` *(Explicit)* | Drives the chord through the real `SoundMixer` with a balanced SDL-style pull and reports under/over-runs — proves the mixer round-trip is lossless. |
| `RealRom_Boot_ChordSustainTimeline_Diagnostic` *(Explicit)* | Traces the ASC mode/increments/volume across the chord (and captures the delay-loop `A5`=VIA1) — this is what found the **VIA E-clock** chord-duration cause. |
| `RealRom_Boot_AscUsage_Diagnostic`, `RealRom_Boot_PramReadTrace` *(Explicit)* | ASC register-usage + PRAM-read traces during boot. |

> Background: the chord required four hardware-accuracy fixes — the ADB-PIC real-rate
> clock (real-time throughput), the wavetable output-rate fix (pitch), the VIA E-clock
> access penalty (chord duration), and the analog output stage (loudness + fade-out).

## Performance / real-time — `MacIIciMmuPerfTests.cs`

| Test | What it measures |
|------|------------------|
| `Perf_MmuEnabledExecutionThroughput` *(Explicit)* | Sustained MIPS with the 68030 PMMU on (the before/after gauge for the software-TLB and the scheduler tick-rate fixes). |
| `Perf_AdbSchedulerRate_ThroughputSweep` *(Explicit)* | Throughput vs the ADB-PIC scheduler rate (every-cycle ticking vs ~1.84 MHz), plus whether the boot still reaches MMU-on at each rate. |
| `PicFirmware_RunsAtRealSiliconRate_NotOverTicked_Regression` *(Explicit)* | **Machine-independent** gate (PIC vs CPU instruction ratio in emulated time) that the ADB PIC runs at its real rate of 459 000 instruction cycles a second (3.672 MHz, eight clocks for a cycle), not ~100× too fast; the cycles are compared with the machine's own time. The real-time regression gate that was previously missing. |

## ADB / input

| File | Covers |
|------|--------|
| `MacIIciAdbModemBootDiffTests.cs` | `BootDiff_Hle_Vs_PicFirmware_AdbInitProgress` *(Explicit)* — boots once with the HLE modem and once with the real PIC firmware and diffs how far the InitADB shift handshake gets (ACR→0x0C, ADB-region hits, final PC). |
| `MacIIciKeyboardInputTests.cs` | Host → ADB keyboard path (`IInputMachine` → `ADBBus.EnqueueKey`). |
| `MacIIciMouseBringupTests.cs` | `RealRom_Boot_MousePathFunnel_Diagnostic` *(Explicit)* — the LLE ADB **mouse** funnel (firmware RA2 → `LineChangeW` → command decode → `HandleMouseTalk` → response bits), with raw RA2-edge capture for timing calibration. **(Mouse bring-up in progress.)** |

## Persistence — `MacIIciPramPersistenceTests.cs`

Battery-backed PRAM save/load and the debounced tick-autosave (the generic
`IBatteryBackedMemory` framework).

---

## Notes

- Real-ROM tests use a fixed deterministic RTC where reproducibility matters.
- Paths to the ROM directory and the firmware are constants at the top of each fixture
  (`RomRoot`, `FwPath`); they `Assert.Ignore` when not present.
- The captured artifacts (`Nuget/_maciici_chord.wav`, `_maciici_chord_mixed.wav`) are
  diagnostic outputs, not committed.
