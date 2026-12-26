//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Ibm.Sound;
using RetroCore.Chips.Intel.PIT;
using RetroCore.Machines.Base.Scheduler;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Golden diagnostic for the PC-speaker POST beep. Wires an 8254 PIT counter-2 +
    /// <see cref="PCSpeaker"/> + <see cref="DeviceScheduler"/> exactly as
    /// <c>PcAtMachineBase</c> does, programs counter-2 the way the Award BIOS does for
    /// its ~900 Hz POST beep (mode-3 square wave, reload 0x0500 = 1280), and captures
    /// the sample stream the speaker pushes into the mixer.
    /// <para>
    /// The user report is that the beep sounds like "static / noise for a short time"
    /// rather than a clean tone (and the same on the XT, which shares this speaker).
    /// This test isolates whether the CHIP path (PIT edges → speaker downsampler →
    /// pushed samples) produces a clean square wave. A clean result means the
    /// distortion is downstream (host real-time rate-matching in the mixer ring),
    /// not in waveform generation.
    /// </para>
    /// </summary>
    [TestFixture]
    public class PcAtSpeakerToneTests
    {
        /// <summary>Same PIT input clock the AT motherboard uses (1.193182 MHz).</summary>
        private const double PitClockHz = 1_193_182.0;

        /// <summary>286 AT CPU / device-scheduler clock (6 MHz), matching PcAtMachineBase.</summary>
        private const int Cpu286Hz = 6_000_000;

        /// <summary>Mixer / audio sample rate the machine renders at.</summary>
        private const int SampleRate = 44100;

        /// <summary>Mixer test double that records every pushed sample in order.</summary>
        private sealed class CapturingMixer : ISoundMixer
        {
            public readonly List<float> Samples = new List<float>();
            public int SampleRate => 44100;
            public void PushSample(ISoundChip chip, float sample) => Samples.Add(sample);
            public void Render(float[] outputBuffer, int offset, int frameCount) { }
        }

        [Test]
        public void PostBeep_counter2_mode3_produces_a_clean_square_tone()
        {
            // ── Build the chip path exactly like PcAtMachineBase ──────────────
            DeviceScheduler sched = new DeviceScheduler(Cpu286Hz);

            I8253 pit = new I8253(0x40, 4, "8254 PIT", is8254: true);
            PCSpeaker speaker = new PCSpeaker("PC Speaker");
            speaker.Initialize(cpuFrequencyHz: Cpu286Hz, audioSampleRate: SampleRate, magnitude: 0.25f);

            CapturingMixer mixer = new CapturingMixer();
            speaker.RegisterWithSoundMixer(mixer);
            speaker.SoundState.Enabled = true;
            speaker.SoundState.Muted = false;

            // PIT counter-2 OUT → speaker square-wave input (machine wiring).
            pit.OnClockOut += (counterId, state) =>
            {
                if (counterId == 2) speaker.SetSquareWaveInput(state);
            };

            // Scheduler ratios: PIT at 1.193182 MHz, speaker ticked at the CPU clock.
            sched.RegisterDeviceByFrequency(pit, PitClockHz, "8254 PIT");
            sched.RegisterDeviceByFrequency(speaker, Cpu286Hz, "PC Speaker");
            sched.ResetScheduling();

            // ── Program counter-2 the way the Award BIOS does for the POST beep:
            //   OUT 0x43,0xB6  → counter 2, LSB+MSB, mode 3 (square wave), binary
            //   OUT 0x42,0x00  → reload LSB
            //   OUT 0x42,0x05  → reload MSB  → reload 0x0500 = 1280 → 1193182/1280 ≈ 932 Hz
            pit.WritePort(0x43, 0xB6);
            pit.WritePort(0x42, 0x00);
            pit.WritePort(0x42, 0x05);
            // Port-61h bit0 = GATE2 enable, bit1 = speaker-data. BIOS sets both (0x03)
            // to route the tone; the gate is what lets counter-2 drive the cone.
            pit.SetGate(2, true);
            speaker.SetControlBits(0x03);

            // ── Run ~0.1 s of emulated time, feeding the scheduler in
            // instruction-sized chunks so PIT (every 5 ticks) and speaker (every
            // tick) interleave exactly as they do during a real run.
            const int totalTicks = Cpu286Hz / 10;   // 0.1 s
            int done = 0;
            while (done < totalTicks)
            {
                sched.ProcessTicks(50);   // ~one 50-cycle instruction's worth
                done += 50;
            }

            // ── Analyse the pushed sample stream ─────────────────────────────
            List<float> s = mixer.Samples;
            Assert.That(s.Count, Is.GreaterThan(3000),
                $"expected ~4410 pushed samples for 0.1 s at {SampleRate} Hz, got {s.Count}");

            // Count sign changes (the DC filter centres the square around zero, so a
            // clean tone crosses zero twice per period). A clean 932 Hz tone over 0.1 s
            // gives ≈ 186 positive-going crossings; noise gives far more/irregular.
            int positiveCrossings = 0;
            float min = float.MaxValue, max = float.MinValue;
            for (int i = 1; i < s.Count; i++)
            {
                if (s[i - 1] <= 0f && s[i] > 0f) positiveCrossings++;
                if (s[i] < min) min = s[i];
                if (s[i] > max) max = s[i];
            }

            double durationSec = s.Count / (double)SampleRate;
            double measuredHz = positiveCrossings / durationSec;

            System.Console.WriteLine(
                $"[PostBeep] samples={s.Count} dur={durationSec:F4}s crossings={positiveCrossings} " +
                $"measuredHz={measuredHz:F1} min={min:F4} max={max:F4}");

            // Expected tone 1193182/1280 = 932.2 Hz. Allow a generous band — this
            // asserts the CHIP path makes a periodic tone near the programmed pitch,
            // not broadband noise.
            Assert.That(measuredHz, Is.InRange(850.0, 1000.0),
                $"counter-2 mode-3 reload-1280 should yield ≈932 Hz; measured {measuredHz:F1} Hz " +
                "(far off ⇒ the speaker chip path is generating noise, not a tone).");

            // A driven square wave must actually swing (amplitude present).
            Assert.That(max - min, Is.GreaterThan(0.05f),
                "the beep produced almost no amplitude — the speaker is not being driven.");
        }
    }
}
