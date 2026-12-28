//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Machines.MacIIci;

namespace RetroCore.Machines.MacIIci.Tests
{
    /// <summary>
    /// End-to-end audio tests for the Mac IIci: the Apple Sound Chip (ASC) must be wired into the
    /// machine's <see cref="RetroCore.Chips.Base.SoundMixer"/> and produce real
    /// samples that a host audio driver can pull. The deterministic tests prove the machine's
    /// ASC → mixer → host-pull path without depending on guest software; the explicit boot diagnostic
    /// reports how the real ROM / System drives the ASC during boot.
    /// </summary>
    [TestFixture]
    public class MacIIciSoundTests
    {
        private static readonly string RomRoot = RetroCore.Abstractions.Paths.RetroCorePaths.GetMachineHome(typeof(MacIIciMachine));
        private static readonly string FwPath = Path.Combine(RetroCore.Testing.RepoFolders.Package("RetroCore.Chips.Apple"), "tests", "Harness", "Firmware", "342s0440-b.bin");

        // ASC register window on the IIci bus (0x50F14000, per maciici.cpp:416).
        private const uint AscBase = 0x50F14000u;
        private const uint AscFifoA = AscBase + 0x000u;
        private const uint AscMode = AscBase + 0x801u;
        private const uint AscVolume = AscBase + 0x806u;
        private const uint AscClock = AscBase + 0x807u;

        private static bool RomAvailable() => Directory.Exists(Path.Combine(RomRoot, "ROMs"));

        /// <summary>
        /// The mixer must exist and have the ASC registered. This is the wiring contract the generic
        /// SDL host relies on (it discovers <c>IAudioMachine.Mixer</c> and pulls <c>Render</c>).
        /// </summary>
        [Test]
        public void Machine_exposes_a_mixer_with_the_asc_registered()
        {
            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig());
            Assert.That(machine.Mixer, Is.Not.Null, "machine must expose a SoundMixer");
            Assert.That(machine.Mixer.ChipCount, Is.EqualTo(1), "the ASC must be registered with the mixer");
            Assert.That(machine is RetroCore.Machines.Base.IAudioMachine, Is.True,
                "the IIci must advertise IAudioMachine so the SDL host plays its audio");
        }

        /// <summary>
        /// Feed a PCM square wave to the machine's ASC through its bus-mapped FIFO, advance the ASC
        /// the way the scheduler does, and assert the audio comes back out of the machine's own mixer.
        /// This proves the full machine-level ASC → mixer → host-render path end-to-end, deterministically.
        /// </summary>
        [Test]
        public void Machine_asc_feeds_audio_through_its_mixer()
        {
            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig());

            // Program the ASC for FIFO playback at full volume, native rate = output rate (1:1 drain).
            machine.Asc.WriteByte(AscVolume, 7 << 2); // ASC volume bits 2-4 = 7
            machine.Asc.WriteByte(AscClock, 3);       // 44.1 kHz native (matches the mixer rate)
            machine.Asc.WriteByte(AscMode, 1);        // FIFO playback

            // 256-byte square wave (offset-binary: 0xC0 = +half, 0x40 = -half).
            const int Samples = 256;
            for (int i = 0; i < Samples; i++)
            {
                machine.Asc.WriteByte(AscFifoA, (i & 16) != 0 ? (byte)0xC0 : (byte)0x40);
            }

            // Advance the ASC one output frame at a time, exactly as the device scheduler does at the
            // audio sample rate — each tick drains one sample and pushes it into the machine's mixer.
            for (int i = 0; i < Samples; i++) machine.Asc.Tick();

            float[] outBuf = new float[Samples * 2];
            machine.Mixer.Render(outBuf, 0, Samples);

            float peak = 0f;
            for (int i = 0; i < outBuf.Length; i++)
            {
                float a = Math.Abs(outBuf[i]);
                if (a > peak) peak = a;
            }
            Assert.That(peak, Is.GreaterThan(0.1f),
                "the machine's mixer must output the PCM square wave fed into the ASC FIFO");
        }

        /// <summary>
        /// Diagnostic: capture the RAW ASC sample stream during boot (independent of the mixer / host
        /// audio thread) to a WAV, and report peak / RMS / zero-crossing frequency. This decides
        /// whether the "garbled chime" is a CHIP problem (the captured waveform is noise) or purely a
        /// HOST audio-rate problem (the captured waveform is a clean chord).
        /// </summary>
        /// <summary>
        /// Diagnostic: trace the ASC control state (mode, per-voice increments, volume) over the chord
        /// window to find WHY the chord does not sustain — does the ROM clear the wavetable shortly after
        /// the onset (a boot divergence) or does our chip stop producing on its own?
        /// </summary>
        [Test]
        [Explicit("Traces ASC mode/increment/volume changes across the chord to locate why it stops sustaining.")]
        [Timeout(300_000)]
        public void RealRom_Boot_ChordSustainTimeline_Diagnostic()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }

            MacIIciMachine machine = new MacIIciMachine(new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = File.ReadAllBytes(FwPath),
            });
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();

            // Run until the wavetable chord first becomes active, then trace state CHANGES for a while.
            const long Budget = 120_000_000L;
            long step = 0; long armStep = 0; bool armed = false;
            int lastMode = -1; uint lastMax = 0xFFFFFFFF; int lastVol = -1; int changes = 0;
            while (step < Budget)
            {
                int mode = machine.Asc.Mode;
                uint mx = 0;
                for (int v = 0; v < 4; v++) { uint iv = machine.Asc.WavetableIncrement(v); if (iv > mx) mx = iv; }
                if (!armed)
                {
                    if (mode == 2 && mx > 0) { armed = true; armStep = step; TestContext.Out.WriteLine($"chord armed @ step {step:N0}"); }
                }
                else
                {
                    // The delay loop is `tst.b (A5)` at ROM+0x7116 (live 0x40807116). Capture A5 the first
                    // time we land on it — its target region tells us whether the ROM is timing the chord
                    // off a slow I/O register (VIA/RBV) whose access wait-states we may not be modelling.
                    if (machine.Cpu68030.State.PC == 0x40807116u)
                    {
                        uint a5 = machine.Cpu68030.State.A5;
                        TestContext.Out.WriteLine($"  DELAY LOOP tst.b (A5): A5=0x{a5:X8}  (chord-duration timing source)");
                        break;
                    }
                    int vol = machine.Asc.PeekByte(AscVolume);
                    if (mode != lastMode || mx != lastMax || vol != lastVol)
                    {
                        uint pc = machine.Cpu68030.State.PC;
                        uint off = (pc - 0x40000000u) & 0x7FFFFu;
                        TestContext.Out.WriteLine(
                            $"  +{step - armStep,9:N0}  mode={mode} maxIncr=0x{mx:X6} vol=0x{vol:X2} " +
                            $"v=[{machine.Asc.WavetableIncrement(0):X6} {machine.Asc.WavetableIncrement(1):X6} " +
                            $"{machine.Asc.WavetableIncrement(2):X6} {machine.Asc.WavetableIncrement(3):X6}]  " +
                            $"PC=0x{pc:X8} (ROM+0x{off:X5})");
                        lastMode = mode; lastMax = mx; lastVol = vol;
                        if (++changes > 60) { TestContext.Out.WriteLine("  (60 changes logged — stopping)"); break; }
                    }
                    // Trace ~8 M instructions past arm (≈ 0.3 s emulated, well past the 0.1 s where it dies).
                    if (step - armStep > 8_000_000L) { TestContext.Out.WriteLine("  (8M instr traced)"); break; }
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }
            if (!armed) Assert.Ignore("chord never armed in budget.");
            Assert.Pass("chord sustain timeline captured");
        }

        [Test]
        [Explicit("Captures the raw ASC output during boot to a WAV + reports waveform stats.")]
        [Timeout(300_000)]
        public void RealRom_Boot_CaptureChordWav()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }

            MacIIciMachineConfig config = new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = File.ReadAllBytes(FwPath),
            };
            MacIIciMachine machine = new MacIIciMachine(config);
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();

            const int CaptureSamples = 44100; // 1 s, started AT chord-detect
            const long Budget = 120_000_000L;
            long step = 0;

            // Phase 1: run until the wavetable chord is active (mode 2 + a non-zero increment), THEN
            // turn on capture so the buffer holds the chord, not the boot-up DC.
            uint bestIncr = 0; long bestStep = 0;
            long firstIncrStep = 0;        // when the FIRST voice increment appeared
            bool armed = false;
            // Arm a fixed settle-delay AFTER the first increment so all 4 voices are configured before
            // we snapshot — the ROM programs the voices over several thousand instructions, so arming on
            // the very first incr would catch a half-built chord (one voice live, the rest still flat).
            const long SettleSteps = 40_000L;
            while (step < Budget)
            {
                int mode = machine.Asc.Mode;
                uint incr = 0;
                for (int v = 0; v < 4; v++) { uint iv = machine.Asc.WavetableIncrement(v); if (iv > incr) incr = iv; }
                if (firstIncrStep == 0 && mode == 2 && incr > 0) firstIncrStep = step;
                if (!armed && firstIncrStep != 0 && step >= firstIncrStep + SettleSteps)
                {
                    armed = true;
                    bestIncr = incr; bestStep = step;

                    // Dump ALL 4 voices: increment (0 = silent voice) + table peak-to-peak (0 = flat table).
                    // A real Mac chord drives MULTIPLE voices; one live voice = a thin single tone, not a chord.
                    int liveVoices = 0;
                    System.Text.StringBuilder vs = new System.Text.StringBuilder("  per-voice @arm:");
                    for (int v = 0; v < 4; v++)
                    {
                        uint iv = machine.Asc.WavetableIncrement(v);
                        int pk = machine.Asc.DbgWavetablePkPk(v);
                        if (iv > 0) liveVoices++;
                        vs.Append($"  v{v}: incr=0x{iv:X6} tablePkPk={pk}");
                    }
                    TestContext.Out.WriteLine(
                        $"  chord armed @ step {bestStep:N0} (first incr @ {firstIncrStep:N0}): mode=2 liveVoices={liveVoices}");
                    TestContext.Out.WriteLine(vs.ToString());

                    machine.Asc.DbgCaptureBuf = new float[CaptureSamples];
                    machine.Asc.DbgCapturePos = 0;
                }
                if (armed && machine.Asc.DbgCapturePos >= CaptureSamples) break;
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }
            if (machine.Asc.DbgCaptureBuf == null) { Assert.Ignore("wavetable chord (mode 2 + incr) never became active in budget."); }

            int n = machine.Asc.DbgCapturePos;
            float[] buf = machine.Asc.DbgCaptureBuf;

            // Dump the first 48 captured samples (right at chord-detect) so we can SEE the waveform —
            // constant = wavetable not oscillating; varying = a real tone.
            System.Text.StringBuilder head = new System.Text.StringBuilder("  first 48 samples:");
            for (int i = 0; i < Math.Min(48, n); i++) head.Append($" {buf[i]:F3}");
            TestContext.Out.WriteLine(head.ToString());

            // Stats over the captured stream + over just the loudest 0.25 s window (the chord).
            float peak = 0f;
            double sumSq = 0;
            int loudCenter = 0; float loudPeak = 0f;
            for (int i = 0; i < n; i++)
            {
                float a = Math.Abs(buf[i]);
                if (a > peak) peak = a;
                sumSq += buf[i] * buf[i];
                if (a > loudPeak) { loudPeak = a; loudCenter = i; }
            }
            double rms = n > 0 ? Math.Sqrt(sumSq / n) : 0;

            // Scan every 0.05 s window for the one with the most oscillation (highest zero-crossing
            // frequency among windows that are not silent) — i.e. is there a real tone anywhere?
            int win = 44100 / 20; // 0.05 s
            double approxFreq = 0;     // freq of the loudest window
            double maxFreq = 0;        // highest freq of any non-silent window
            int maxFreqAt = 0;
            for (int w = 0; w + win <= n; w += win / 2)
            {
                int cr = 0; float wpk = 0f;
                for (int i = w + 1; i < w + win; i++)
                {
                    float a = Math.Abs(buf[i]); if (a > wpk) wpk = a;
                    if ((buf[i - 1] <= 0f && buf[i] > 0f) || (buf[i - 1] >= 0f && buf[i] < 0f)) cr++;
                }
                double f = cr / 2.0 / (win / 44100.0);
                if (wpk > 0.05f && f > maxFreq) { maxFreq = f; maxFreqAt = w; }
                if (w <= loudCenter && loudCenter < w + win) approxFreq = f;
            }

            // Write a 16-bit mono WAV so the chord can be listened to / inspected.
            string wav = Path.Combine(TestContext.CurrentContext.WorkDirectory, "_maciici_chord.wav");
            WriteWav16(wav, buf, n, 44100);

            TestContext.Out.WriteLine(
                $"ASC raw capture: samples={n:N0} peak={peak:F4} rms={rms:F4} " +
                $"loudestAt={loudCenter} (~{loudCenter / 44100.0:F2}s) loudWinFreqHz={approxFreq:F0} " +
                $"maxOscFreqHz={maxFreq:F0} @~{maxFreqAt / 44100.0:F2}s steps={step:N0}");
            TestContext.Out.WriteLine($"  WAV: {wav}");
            Assert.Pass("raw ASC capture complete — listen to the WAV / read the stats");
        }

        /// <summary>
        /// Diagnostic: drive the boot chord through the REAL <see cref="RetroCore.Chips.Base.SoundMixer"/>
        /// with a balanced SDL-style 512-frame pull, and report under/over-runs + the rendered (post-mixer)
        /// waveform. This isolates the mixer round-trip from real-time pacing: if the chord survives the
        /// mixer cleanly when push and pull are balanced (0 drops), the live garble is purely a real-time
        /// rate problem (the SDL host's job); if it corrupts here, the mixer/ring/Render path has a logic bug.
        /// </summary>
        [Test]
        [Explicit("Drives the boot chord through the real SoundMixer with a balanced pull and reports drops.")]
        [Timeout(300_000)]
        public void RealRom_Boot_ChordThroughMixer_BalancedPull_Diagnostic()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }

            MacIIciMachineConfig config = new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = File.ReadAllBytes(FwPath),
            };
            MacIIciMachine machine = new MacIIciMachine(config);
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();

            RetroCore.Chips.Base.SoundMixer mixer = machine.Mixer;
            const int RenderChunk = 512;                 // SDL pulls 512-frame chunks
            float[] stereo = new float[RenderChunk * 2]; // interleaved L,R from Render
            const int CaptureMono = 44100;               // 1 s of rendered mono output
            float[] rendered = new float[CaptureMono];
            int renderedPos = 0;

            const long Budget = 120_000_000L;
            long step = 0;
            bool armed = false;
            long armStep = 0;

            // Run to the chord, then drain the mixer at the balanced rate (whenever >= one chunk is buffered),
            // capturing the LEFT channel of the rendered output — exactly what SDL would copy to the device.
            while (step < Budget)
            {
                if (!armed)
                {
                    uint incr = 0;
                    for (int v = 0; v < 4; v++) { uint iv = machine.Asc.WavetableIncrement(v); if (iv > incr) incr = iv; }
                    if (machine.Asc.Mode == 2 && incr > 0) { armed = true; armStep = step; }
                }
                else
                {
                    // SDL-style pull: drain whole chunks as they become available (balanced with production).
                    while (mixer.BufferedSamples >= RenderChunk && renderedPos < CaptureMono)
                    {
                        mixer.Render(stereo, 0, RenderChunk);
                        for (int f = 0; f < RenderChunk && renderedPos < CaptureMono; f++)
                            rendered[renderedPos++] = stereo[f * 2]; // left channel
                    }
                    if (renderedPos >= CaptureMono) break;
                }
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }

            if (!armed) { Assert.Ignore("wavetable chord never became active in budget."); }

            // Stats over the rendered (post-mixer) stream.
            float peak = 0f; double sumSq = 0;
            for (int i = 0; i < renderedPos; i++) { float a = Math.Abs(rendered[i]); if (a > peak) peak = a; sumSq += rendered[i] * rendered[i]; }
            double rms = renderedPos > 0 ? Math.Sqrt(sumSq / renderedPos) : 0;

            string wav = Path.Combine(TestContext.CurrentContext.WorkDirectory, "_maciici_chord_mixed.wav");
            WriteWav16(wav, rendered, renderedPos, 44100);

            TestContext.Out.WriteLine(
                $"MIXER round-trip: armed@{armStep:N0} renderedSamples={renderedPos:N0} peak={peak:F4} rms={rms:F4}");
            TestContext.Out.WriteLine(
                $"  mixer stats: underruns={mixer.UnderrunCount} overruns={mixer.OverrunCount} " +
                $"generated={mixer.SamplesGenerated} consumed={mixer.SamplesConsumed} buffered={mixer.BufferedSamples}");
            TestContext.Out.WriteLine($"  WAV (post-mixer): {wav}");
            TestContext.Out.WriteLine("  READING: underruns>0 → production lags the pull (would gap live); " +
                "overruns>0 → ring dropped samples (would buzz live); both 0 + clean rms → mixer is fine, live garble is real-time pacing.");
            Assert.Pass("chord-through-mixer capture complete — read the drop counters");
        }

        /// <summary>
        /// Diagnostic: compare OUR generated startup chord against a real Mac II recording, reporting
        /// the dominant frequency peaks of each so the wavetable synthesis can be validated against
        /// ground truth (do the chord's fundamentals match the real hardware?).
        /// </summary>
        [Test]
        [Explicit("Compares our captured chord WAV against a real Mac II startup recording (frequency peaks).")]
        public void Compare_OurChord_Vs_RealMacII_Recording()
        {
            string realPath = Path.Combine(RetroCore.Abstractions.Paths.RetroCorePaths.GetTestDataRoot(), "MacII", "StartupMacII.wav");
            string oursPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "_maciici_chord.wav");
            if (!File.Exists(realPath)) { Assert.Ignore($"File not installed. Wanted: {realPath}. Put the recording there to run this test."); }
            if (!File.Exists(oursPath)) { Assert.Ignore($"our captured chord not found at {oursPath} — run RealRom_Boot_CaptureChordWav first."); }

            (float[] real, int realRate) = ReadWav16Mono(realPath);
            (float[] ours, int oursRate) = ReadWav16Mono(oursPath);

            // Loudness comparison: RMS + peak of each (the "far away vs orchestra" level gap).
            double realRms = Rms(real), oursRms = Rms(ours);
            double realPk = Peak(real), oursPk = Peak(ours);
            TestContext.Out.WriteLine($"REAL  : {real.Length:N0} samples @ {realRate} Hz ({real.Length / (double)realRate:F2} s)  rms={realRms:F4} peak={realPk:F3}");
            TestContext.Out.WriteLine($"OURS  : {ours.Length:N0} samples @ {oursRate} Hz ({ours.Length / (double)oursRate:F2} s)  rms={oursRms:F4} peak={oursPk:F3}");
            TestContext.Out.WriteLine($"LOUDNESS gap: real is {(oursRms > 0 ? realRms / oursRms : 0):F1}x our RMS " +
                $"(≈ {(oursRms > 0 ? 20 * Math.Log10(realRms / oursRms) : 0):F1} dB louder)");
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("REAL Mac II startup — dominant peaks:");
            System.Collections.Generic.List<double> realPeaks = ReportPeaks(real, realRate);
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("OUR emulated chord — dominant peaks:");
            System.Collections.Generic.List<double> ourPeaks = ReportPeaks(ours, oursRate);

            // ── OBJECTIVE SIMILARITY ────────────────────────────────────────────────────────────────
            // Compute each chord's magnitude spectrum on the SAME absolute-Hz grid (220-2000 Hz) and
            // report the cosine similarity (1.0 = identical timbre, 0 = nothing in common) plus which
            // frequencies the real chord has that we are MISSING and which we ADD that it does not.
            const double fLo = 220, fHi = 2000, fStep = 2.0;
            double[] rs = BandSpectrum(real, realRate, fLo, fHi, fStep);
            double[] os = BandSpectrum(ours, oursRate, fLo, fHi, fStep);
            double dot = 0, nr = 0, no = 0;
            for (int i = 0; i < rs.Length; i++) { dot += rs[i] * os[i]; nr += rs[i] * rs[i]; no += os[i] * os[i]; }
            double cosine = (nr > 0 && no > 0) ? dot / (Math.Sqrt(nr) * Math.Sqrt(no)) : 0;
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine($"SPECTRAL SIMILARITY (cosine, 1.0 = identical timbre): {cosine:F3}");

            // Strong real bins we are missing (real loud, ours quiet) and spurious bins we add.
            System.Text.StringBuilder missing = new System.Text.StringBuilder();
            System.Text.StringBuilder spurious = new System.Text.StringBuilder();
            for (int i = 0; i < rs.Length; i++)
            {
                double f = fLo + i * fStep;
                if (rs[i] > 0.45 && os[i] < 0.20) missing.Append($"{f:F0} ");
                if (os[i] > 0.45 && rs[i] < 0.20) spurious.Append($"{f:F0} ");
            }
            TestContext.Out.WriteLine($"  REAL has, we LACK : {(missing.Length == 0 ? "(none)" : missing.ToString())}");
            TestContext.Out.WriteLine($"  WE add, real LACKS: {(spurious.Length == 0 ? "(none)" : spurious.ToString())}");

            // PITCH-OCTAVE regression: our chord must sit in the SAME octave as the real Mac II chord,
            // not one octave low. The bug had our voices at ~130/174/261 Hz (the wavetable advancing at
            // the 22 kHz FIFO rate instead of the output rate); the fix doubles them to ~258/344/517 Hz.
            // Assert the dominant peak is well above the octave-low band, and that we have real energy at
            // the chord's strongest fundamental (~522 Hz) — both fail if the octave bug ever returns.
            double ourTop = ourPeaks.Count > 0 ? ourPeaks[0] : 0;
            Assert.That(ourTop, Is.GreaterThan(400.0),
                $"octave-low regression: our chord's dominant peak is {ourTop:F0} Hz — the real Mac II " +
                "chord lives at 260-1564 Hz; a peak near ~130 Hz means the wavetable is advancing at the " +
                "FIFO native rate again instead of the output rate.");
            bool near522 = false;
            for (int i = 0; i < ourPeaks.Count; i++) if (Math.Abs(ourPeaks[i] - 522.0) <= 35.0) near522 = true;
            Assert.That(near522, Is.True,
                "our chord must have a dominant peak within ~35 Hz of the real chord's 522 Hz fundamental " +
                $"(voice 3, incr 0x030000 at the output rate = ~517 Hz). Our peaks: [{string.Join(", ", ourPeaks.ConvertAll(p => $"{p:F0}"))}]");
        }

        /// <summary>
        /// Find and print the top frequency peaks in the loudest ~0.37 s window via a magnitude DFT
        /// over a candidate band (40–2000 Hz, where the Mac chord lives).
        /// </summary>
        private static System.Collections.Generic.List<double> ReportPeaks(float[] x, int rate)
        {
            // Pick the loudest window (the sustained chord, not the attack/decay tails).
            int win = Math.Min(8192, x.Length);
            int bestStart = 0; double bestEnergy = -1;
            for (int s = 0; s + win <= x.Length; s += win / 2)
            {
                double e = 0;
                for (int i = 0; i < win; i++) e += x[s + i] * (double)x[s + i];
                if (e > bestEnergy) { bestEnergy = e; bestStart = s; }
            }

            // Hann-window the analysis frame to suppress spectral leakage (a rectangular window on the
            // chord onset produced a ~22 Hz sidelobe comb that masked the true peaks).
            double[] xw = new double[win];
            for (int i = 0; i < win; i++)
            {
                double h = 0.5 - 0.5 * Math.Cos(2.0 * Math.PI * i / (win - 1));
                xw[i] = x[bestStart + i] * h;
            }

            // Goertzel magnitude at 2 Hz resolution across the Mac-chord band. Start at 220 Hz: the
            // real chord's lowest fundamental is ~260 Hz, and our captured WAV carries a sub-260 Hz
            // comb that is the DC-blocker's start-of-capture settling transient (an analysis artifact,
            // not chip output) — excluding it lets the actual chord peaks dominate for both files.
            const double fLo = 220, fHi = 2000, fStep = 2.0;
            int bins = (int)((fHi - fLo) / fStep) + 1;
            double[] mag = new double[bins];
            for (int b = 0; b < bins; b++)
            {
                double freq = fLo + b * fStep;
                double w = 2.0 * Math.PI * freq / rate;
                double cw = Math.Cos(w), coeff = 2.0 * cw;
                double s1 = 0, s2 = 0;
                for (int i = 0; i < win; i++)
                {
                    double s0 = xw[i] + coeff * s1 - s2;
                    s2 = s1; s1 = s0;
                }
                mag[b] = Math.Sqrt(s1 * s1 + s2 * s2 - coeff * s1 * s2);
            }

            // Find local-maxima peaks, report the strongest 8 by magnitude.
            System.Collections.Generic.List<(double f, double m)> peaks = new System.Collections.Generic.List<(double, double)>();
            for (int b = 1; b < bins - 1; b++)
            {
                if (mag[b] > mag[b - 1] && mag[b] >= mag[b + 1])
                    peaks.Add((fLo + b * fStep, mag[b]));
            }
            peaks.Sort((a, c) => c.m.CompareTo(a.m));
            double top = peaks.Count > 0 ? peaks[0].m : 1.0;
            System.Collections.Generic.List<double> topFreqs = new System.Collections.Generic.List<double>();
            int shown = 0;
            for (int i = 0; i < peaks.Count && shown < 8; i++)
            {
                if (peaks[i].m < top * 0.12) break; // ignore noise floor
                TestContext.Out.WriteLine($"    {peaks[i].f,7:F1} Hz   (rel {peaks[i].m / top:F2})");
                topFreqs.Add(peaks[i].f);
                shown++;
            }
            return topFreqs;
        }

        private static double Rms(float[] x)
        {
            double s = 0;
            for (int i = 0; i < x.Length; i++) s += x[i] * (double)x[i];
            return x.Length > 0 ? Math.Sqrt(s / x.Length) : 0;
        }

        private static double Peak(float[] x)
        {
            double p = 0;
            for (int i = 0; i < x.Length; i++) { double a = Math.Abs(x[i]); if (a > p) p = a; }
            return p;
        }

        /// <summary>
        /// Hann-windowed magnitude spectrum of the loudest analysis frame, on an absolute-Hz grid,
        /// normalised so the strongest bin is 1.0. Same grid for any sample rate, so two files'
        /// spectra are directly comparable bin-for-bin.
        /// </summary>
        private static double[] BandSpectrum(float[] x, int rate, double fLo, double fHi, double fStep)
        {
            int win = Math.Min(8192, x.Length);
            // Search the SUSTAINED region (skip the first 0.12 s so the attack/DC-blocker onset transient
            // does not dominate the analysis) for the loudest steady window.
            int searchFrom = Math.Min(x.Length / 8, (int)(0.12 * rate));
            int bestStart = searchFrom; double bestEnergy = -1;
            for (int s = searchFrom; s + win <= x.Length; s += win / 4)
            {
                double e = 0;
                for (int i = 0; i < win; i++) e += x[s + i] * (double)x[s + i];
                if (e > bestEnergy) { bestEnergy = e; bestStart = s; }
            }
            if (bestEnergy < 0) bestStart = 0; // file shorter than searchFrom+win
            double[] xw = new double[win];
            for (int i = 0; i < win; i++)
            {
                double h = 0.5 - 0.5 * Math.Cos(2.0 * Math.PI * i / (win - 1));
                xw[i] = x[bestStart + i] * h;
            }
            int bins = (int)((fHi - fLo) / fStep) + 1;
            double[] mag = new double[bins];
            double max = 0;
            for (int b = 0; b < bins; b++)
            {
                double w = 2.0 * Math.PI * (fLo + b * fStep) / rate;
                double coeff = 2.0 * Math.Cos(w);
                double s1 = 0, s2 = 0;
                for (int i = 0; i < win; i++) { double s0 = xw[i] + coeff * s1 - s2; s2 = s1; s1 = s0; }
                mag[b] = Math.Sqrt(s1 * s1 + s2 * s2 - coeff * s1 * s2);
                if (mag[b] > max) max = mag[b];
            }
            if (max > 0) for (int b = 0; b < bins; b++) mag[b] /= max;
            return mag;
        }

        /// <summary>
        /// Read a 16-bit PCM mono (or first-channel-of-stereo) WAV into normalised floats.
        /// </summary>
        private static (float[] samples, int sampleRate) ReadWav16Mono(string path)
        {
            byte[] b = File.ReadAllBytes(path);
            int channels = b[22] | (b[23] << 8);
            int rate = b[24] | (b[25] << 8) | (b[26] << 16) | (b[27] << 24);
            // Find the 'data' chunk (it may not be at offset 36 for all writers).
            int p = 12;
            int dataOff = 44, dataLen = b.Length - 44;
            while (p + 8 <= b.Length)
            {
                int id = b[p] | (b[p + 1] << 8) | (b[p + 2] << 16) | (b[p + 3] << 24);
                int len = b[p + 4] | (b[p + 5] << 8) | (b[p + 6] << 16) | (b[p + 7] << 24);
                if (id == 0x61746164) { dataOff = p + 8; dataLen = len; break; } // 'data'
                p += 8 + len + (len & 1);
            }
            int frameBytes = 2 * channels;
            int frames = dataLen / frameBytes;
            float[] s = new float[frames];
            for (int i = 0; i < frames; i++)
            {
                int off = dataOff + i * frameBytes;
                short v = (short)(b[off] | (b[off + 1] << 8)); // first channel
                s[i] = v / 32768f;
            }
            return (s, rate);
        }

        private static void WriteWav16(string path, float[] samples, int count, int sampleRate)
        {
            int dataBytes = count * 2;
            using FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write);
            using BinaryWriter w = new BinaryWriter(fs);
            w.Write(new char[] { 'R', 'I', 'F', 'F' });
            w.Write(36 + dataBytes);
            w.Write(new char[] { 'W', 'A', 'V', 'E' });
            w.Write(new char[] { 'f', 'm', 't', ' ' });
            w.Write(16);            // fmt chunk size
            w.Write((short)1);      // PCM
            w.Write((short)1);      // mono
            w.Write(sampleRate);
            w.Write(sampleRate * 2); // byte rate
            w.Write((short)2);      // block align
            w.Write((short)16);     // bits
            w.Write(new char[] { 'd', 'a', 't', 'a' });
            w.Write(dataBytes);
            for (int i = 0; i < count; i++)
            {
                int s = (int)(Math.Clamp(samples[i], -1f, 1f) * 32767f);
                w.Write((short)s);
            }
        }

        /// <summary>
        /// Diagnostic: trace which PRAM registers the ROM reads during early boot (before/around the
        /// startup chord) and the values returned. The sound-volume byte that returns 0 from our
        /// all-zero PRAM is the one to default. Empirical — no offset guessing.
        /// </summary>
        [Test]
        [Explicit("Traces RTC/PRAM reads during early IIci boot to locate the startup-sound volume byte.")]
        [Timeout(300_000)]
        public void RealRom_Boot_PramReadTrace()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }

            MacIIciMachineConfig config = new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = File.ReadAllBytes(FwPath),
            };
            MacIIciMachine machine = new MacIIciMachine(config);
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();

            // (addr -> count, lastValue) for every PRAM register the ROM reads.
            var readCount = new System.Collections.Generic.Dictionary<int, int>();
            var lastVal = new System.Collections.Generic.Dictionary<int, byte>();
            long firstWavetableStep = -1;
            machine.Rtc.OnRegisterRead += (addr, value) =>
            {
                readCount.TryGetValue(addr, out int c); readCount[addr] = c + 1;
                lastVal[addr] = value;
            };

            const long Budget = 120_000_000L;
            long step = 0;
            while (step < Budget)
            {
                if (firstWavetableStep < 0 && machine.Asc.Mode == 2) firstWavetableStep = step;
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.AppendLine($"PRAM reads during boot ({step:N0} steps); ASC wavetable mode first at step {firstWavetableStep:N0}:");
            var addrs = new System.Collections.Generic.List<int>(readCount.Keys);
            addrs.Sort();
            foreach (int a in addrs)
            {
                sb.AppendLine($"  reg 0x{a:X2} ({a,2}) : read {readCount[a]}x, last value 0x{lastVal[a]:X2} (low3={lastVal[a] & 7})");
            }
            TestContext.Out.WriteLine(sb.ToString());
            Assert.Pass("PRAM read trace complete — see output for the volume byte candidate.");
        }

        /// <summary>
        /// Boot the real ROM and assert the IIci STARTUP CHORD is audible through the mixer. The ROM
        /// plays the chord via the ASC wavetable at ~1.05M instructions; this drains the mixer while
        /// booting and asserts a varying (AC) signal reaches the output — the end-to-end proof that the
        /// boot chime actually sounds.
        /// </summary>
        [Test]
        [Explicit("Boots the real IIci ROM and asserts the startup chord is audible through the mixer (needs ROM + PIC firmware).")]
        [Timeout(900_000)]
        public void RealRom_Boot_PlaysStartupChord()
        {
            if (!RomAvailable()) { Assert.Ignore($"ROM directory not present at {RomRoot}\\ROMs."); }
            if (!File.Exists(FwPath)) { Assert.Ignore($"ADB PIC firmware not found at {FwPath}."); }
            string scsiImg = Path.Combine(RomRoot, "Media", "HardDisks", "hd1.img");
            if (!File.Exists(scsiImg)) { Assert.Ignore($"SCSI image not present: {scsiImg}"); }

            MacIIciMachineConfig config = new MacIIciMachineConfig
            {
                AdbModem = AdbModemImplementation.PicFirmware,
                AdbPicFirmware = File.ReadAllBytes(FwPath),
            };
            MacIIciMachine machine = new MacIIciMachine(config);
            Assert.That(machine.TryLoadRomFromDirectory(RomRoot), Is.True, "real IIci ROM must load");
            machine.Reset();
            Assert.That(machine.Storage.MountFile(MacIIciMachine.ScsiSlotId, 0, scsiImg, readOnly: true), Is.True, "SCSI image must mount");

            const long Budget = 900_000_000L;
            const long DrainEvery = 4_000L;
            float[] block = new float[512 * 2];
            float peak = 0f;
            int maxMode = 0;
            int maxFifoA = 0;
            int maxFifoB = 0;
            byte maxVolBits = 0;
            uint maxIncr = 0;               // largest wavetable increment seen (non-zero = a tone was set up)
            bool sawModeVolIncr = false;    // mode 2 AND volume>0 AND a non-zero increment, simultaneously
            // AC detection: a real tone/chord VARIES; a configured-but-silent ASC emits constant DC.
            // Track the per-block peak-to-peak swing — the largest is the audible-signal evidence.
            float maxBlockPkPk = 0f;

            long step = 0;
            long sinceDrain = 0;
            while (step < Budget)
            {
                int mode = machine.Asc.Mode;
                if (mode > maxMode) maxMode = mode;
                if (machine.Asc.FifoACount > maxFifoA) maxFifoA = machine.Asc.FifoACount;
                if (machine.Asc.FifoBCount > maxFifoB) maxFifoB = machine.Asc.FifoBCount;
                byte volBits = (byte)((machine.Asc.PeekByte(AscVolume) >> 2) & 7);
                if (volBits > maxVolBits) maxVolBits = volBits;
                uint incr = 0;
                for (int v = 0; v < 4; v++) { uint iv = machine.Asc.WavetableIncrement(v); if (iv > incr) incr = iv; }
                if (incr > maxIncr) maxIncr = incr;
                if (mode == 2 && volBits > 0 && incr > 0) sawModeVolIncr = true;

                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
                sinceDrain++;

                if (sinceDrain >= DrainEvery)
                {
                    sinceDrain = 0;
                    machine.Mixer.Render(block, 0, 512);
                    float blockMin = float.MaxValue;
                    float blockMax = float.MinValue;
                    for (int i = 0; i < block.Length; i++)
                    {
                        float s = block[i];
                        if (s < blockMin) blockMin = s;
                        if (s > blockMax) blockMax = s;
                        float a = Math.Abs(s);
                        if (a > peak) peak = a;
                    }
                    float pkpk = blockMax - blockMin;
                    if (pkpk > maxBlockPkPk) maxBlockPkPk = pkpk;
                    if (maxBlockPkPk > 0.05f) break; // captured a varying (audible) signal — done
                }
            }

            bool audible = maxBlockPkPk > 0.05f;
            TestContext.Out.WriteLine($"ASC boot usage: maxMode={maxMode} maxFifoA={maxFifoA} maxFifoB={maxFifoB} " +
                $"maxVolumeBits={maxVolBits} maxWtIncr=0x{maxIncr:X6} sawMode2+Vol+Incr={sawModeVolIncr} " +
                $"peakAmplitude={peak:F4} maxBlockPeakToPeak={maxBlockPkPk:F4} steps={step:N0}");
            // The IIci ROM plays the startup chord through the ASC wavetable at ~1.05M instructions.
            // A real (varying) signal is the proof the chord is audible through the mixer.
            Assert.That(audible, Is.True,
                $"the IIci startup chord must produce an audible (varying) signal through the mixer " +
                $"(peak {peak:F4}, peak-to-peak {maxBlockPkPk:F4})");
        }
    }
}
