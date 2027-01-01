//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Machines.Dragon.Sound;
using NUnit.Framework;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// Tests for the Dragon sound output: the time-stamped level changes, the resampling to the
    /// host rate, the PIA lines that drive it, and the path into the mixer the host plays.
    /// </summary>
    [TestFixture]
    [Category("Dragon")]
    [Category("Sound")]
    public class DragonSoundChipTests
    {
        /// <summary>
        /// Every test here builds a Dragon, which holds no ROM bytes of its own: fail them with the
        /// standard text when a ROM file they need is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Dragon32Machine));
        }

        // Dragon CPU clock, as the machines declare it.
        private const long CpuHz = 894_886;
        private const int SampleRate = 44100;

        // Sound line levels as a part of the 5 V supply, from the resistors of the circuit diagram (Dragon Data drawing
        // SA 2120, sheet 2); the calculation is at DragonSoundChip.ComputeOutputLevel.
        private const float DacFullNoSingleBit = 0.9533295f;   // DAC 63, PB1 an input: 4.77 V
        private const float DacZeroNoSingleBit = 0.0463745f;   // DAC 0, PB1 an input: 0.23 V
        private const float SingleBitHigh = 4.0f / 5.0f;       // mux off, PB1 driven high

        // Collects every sample a chip pushes, in order.
        private sealed class CaptureMixer : ISoundMixer
        {
            public readonly List<float> Samples = new List<float>();

            public int SampleRate => DragonSoundChipTests.SampleRate;

            public void PushSample(ISoundChip chip, float sample) => Samples.Add(sample);

            public void Render(float[] outputBuffer, int offset, int frameCount)
            {
            }
        }

        // ── Resampler: the timing rule ─────────────────────────────────────

        [Test]
        public void Resampler_SampleIsTheTimeWeightedMeanOfItsSlice()
        {
            // 100 Hz "CPU", 10 Hz output: one sample is 10 cycles.
            List<float> output = new List<float>();
            AudioResampler resampler = new AudioResampler(100, 10, output.Add);

            resampler.AdvanceTo(3, 0.0f);    // level 0 for cycles 0..3
            resampler.AdvanceTo(10, 1.0f);   // level 1 for cycles 3..10
            resampler.AdvanceTo(14, 0.0f);   // level 0 for cycles 10..14
            resampler.AdvanceTo(15, 1.0f);   // a 1-cycle pulse
            resampler.AdvanceTo(20, 0.0f);

            Assert.That(output.Count, Is.EqualTo(2));
            Assert.That(output[0], Is.EqualTo(0.7f).Within(1e-6f), "7 of 10 cycles at level 1.");
            Assert.That(output[1], Is.EqualTo(0.1f).Within(1e-6f), "A 1-cycle pulse is kept, at 1/10 of the slice.");
        }

        [Test]
        public void Resampler_UnevenRatio_GivesExactSampleCountWithoutDrift()
        {
            // 30 cycles per 7 samples: no whole number of cycles per sample.
            List<float> output = new List<float>();
            AudioResampler resampler = new AudioResampler(30, 7, output.Add);

            long tick = 0;
            for (int i = 0; i < 3000; i++)
            {
                tick += 1;
                resampler.AdvanceTo(tick, 1.0f);
            }

            Assert.That(output.Count, Is.EqualTo(3000 * 7 / 30));
            for (int i = 0; i < output.Count; i++)
            {
                Assert.That(output[i], Is.EqualTo(1.0f).Within(1e-6f));
            }
        }

        [Test]
        public void Chip_DacChange_TakesEffectAtItsCycle()
        {
            // A DAC change half way through a sample slice gives a sample half old level, half new.
            DragonSoundChip chip = new DragonSoundChip(CpuHz);
            chip.SetSampleRate(SampleRate);
            CaptureMixer mixer = new CaptureMixer();
            chip.RegisterWithSoundMixer(mixer);

            chip.SetSoundEnable(true, 0);
            chip.WriteDac(63, 0);
            // Finish whole samples at the high level, then change the DAC 10 cycles into the next one.
            long sliceStart = 894_886;          // exactly 44100 samples: one second
            chip.Clock(new RetroCore.Abstractions.Scheduling.SchedulerTick(0, sliceStart));
            int before = mixer.Samples.Count;
            chip.WriteDac(0, sliceStart + 10);
            chip.Clock(new RetroCore.Abstractions.Scheduling.SchedulerTick(0, sliceStart + 2000));

            Assert.That(before, Is.EqualTo(SampleRate));
            // One slice is 894886 / 44100 = 20.292 cycles: 10 at the high level, 10.292 at the low.
            float expected = ((10.0f * DacFullNoSingleBit) + (10.2922f * DacZeroNoSingleBit)) / 20.2922f;
            Assert.That(mixer.Samples[before], Is.EqualTo(expected).Within(0.001f));
            Assert.That(mixer.Samples[before + 1], Is.EqualTo(DacZeroNoSingleBit).Within(1e-5f));
        }

        // ── Through the machine: a 6809 loop makes a tone ──────────────────

        [Test]
        public void DacToggleLoop_GivesToneAtLoopRateWithDacSwing()
        {
            Dragon32Machine m = BuildMachine(out CaptureMixer mixer);

            // DAC on, 1-bit pin an input, SOUND ENABLE high, mux on the DAC.
            SetUpPia1PortA(m);
            SetUpPia1PortB(m, ddr: 0x00, crbData: 0x3C);
            SelectMux(m, low: false, high: false);

            int cyclesPerPeriod = LoadToggleLoop(m, 0xFF20, 0xFC, 0x00, delayCount: 55);
            m.Run(60_000);

            float[] samples = mixer.Samples.ToArray();
            AssertTone(samples, CpuHz / (double)cyclesPerPeriod, DacZeroNoSingleBit, DacFullNoSingleBit);
        }

        [Test]
        public void SingleBitToggleLoop_GivesToneAtLoopRateWithSingleBitSwing()
        {
            Dragon32Machine m = BuildMachine(out CaptureMixer mixer);

            // PB1 an output, SOUND ENABLE low: only the 1-bit line drives the sound line.
            SetUpPia1PortB(m, ddr: 0x02, crbData: 0x34);
            SelectMux(m, low: false, high: false);

            int cyclesPerPeriod = LoadToggleLoop(m, 0xFF22, 0x02, 0x00, delayCount: 55);
            m.Run(60_000);

            float[] samples = mixer.Samples.ToArray();
            AssertTone(samples, CpuHz / (double)cyclesPerPeriod, 0.0f, SingleBitHigh);
        }

        [Test]
        public void DacToggleLoop_ReachesTheMixerTheHostPlays()
        {
            // The host's audio callback calls SoundMixer.Render, which plays only what the chip
            // pushed. Run the tone in short steps, as the host does, and render after each.
            Dragon32Machine m = new Dragon32Machine();
            SetUpPia1PortA(m);
            SetUpPia1PortB(m, ddr: 0x00, crbData: 0x3C);
            SelectMux(m, low: false, high: false);
            LoadToggleLoop(m, 0xFF20, 0xFC, 0x00, delayCount: 55);

            float[] buffer = new float[1024];
            float min = float.MaxValue;
            float max = float.MinValue;
            for (int step = 0; step < 20; step++)
            {
                m.Run(1_000);   // about 4000 cycles, about 200 samples
                m.Mixer.Render(buffer, 0, 150);
                for (int i = 0; i < 300; i += 2)
                {
                    if (buffer[i] < min) min = buffer[i];
                    if (buffer[i] > max) max = buffer[i];
                }
            }

            // The chip's default volume is 0.5, so the rendered swing is half the line swing.
            Assert.That(max - min, Is.EqualTo(0.5f * (DacFullNoSingleBit - DacZeroNoSingleBit)).Within(0.01f),
                "Rendered output must carry the DAC tone, not silence.");
        }

        // ── The PIA lines ──────────────────────────────────────────────────

        [Test]
        public void MuxSelectAndSoundEnable_FollowTheRightPiaLines()
        {
            Dragon32Machine m = new Dragon32Machine();
            DragonSoundChip sound = m.Sound;
            SetUpPia1PortA(m);
            m.Bus.WriteMemory(0xFF20, 0xFC);   // DAC 63
            SelectMux(m, low: false, high: false);

            // PIA1 CB2 is SOUND ENABLE. It does not change the mux source.
            SetUpPia1PortB(m, ddr: 0x00, crbData: 0x3C);
            Assert.That(sound.SoundEnabled, Is.True);
            Assert.That(sound.MuxSource, Is.EqualTo(DragonSoundChip.SourceDac));
            Assert.That(sound.OutputLevel, Is.EqualTo(DacFullNoSingleBit).Within(1e-5f));

            // PIA0 CA2 is the low select bit, PIA0 CB2 the high one.
            SelectMux(m, low: true, high: false);
            Assert.That(sound.MuxSource, Is.EqualTo(DragonSoundChip.SourceCassette));
            SelectMux(m, low: false, high: true);
            Assert.That(sound.MuxSource, Is.EqualTo(DragonSoundChip.SourceCartridge));
            SelectMux(m, low: true, high: true);
            Assert.That(sound.MuxSource, Is.EqualTo(DragonSoundChip.SourceNone));
            Assert.That(sound.OutputLevel, Is.EqualTo(0.0f), "Source 'none' puts nothing on the line.");

            // SOUND ENABLE low takes the mux off the line, whatever it selects.
            SelectMux(m, low: false, high: false);
            m.Bus.WriteMemory(0xFF23, 0x34);
            Assert.That(sound.SoundEnabled, Is.False);
            Assert.That(sound.MuxSource, Is.EqualTo(DragonSoundChip.SourceDac));
            Assert.That(sound.OutputLevel, Is.EqualTo(0.0f), "Mux off the line and PB1 not driven: nothing on the line.");

            // PB1 as an output, driven high, puts the 1-bit level on the line.
            SetUpPia1PortB(m, ddr: 0x02, crbData: 0x34);
            m.Bus.WriteMemory(0xFF22, 0x02);
            Assert.That(sound.SingleBitEnabled, Is.True);
            Assert.That(sound.SingleBitLevel, Is.True);
            Assert.That(sound.OutputLevel, Is.EqualTo(SingleBitHigh).Within(1e-5f));
        }

        // ── The tape on the sound line ─────────────────────────────────────

        [Test]
        public void CassetteSource_WithTapePlaying_CarriesTheTapeSignal()
        {
            Dragon32Machine m = BuildMachine(out CaptureMixer mixer);
            byte[] tape = new byte[512];
            for (int i = 0; i < tape.Length; i++) tape[i] = 0x55;
            m.Cassette.LoadFromBytes(tape);

            SetUpPia1PortA(m);
            m.Bus.WriteMemory(0xFF21, 0x3C);   // CA2 high: motor on
            SetUpPia1PortB(m, ddr: 0x00, crbData: 0x3C);
            SelectMux(m, low: true, high: false);

            // LDA $FF20 / BRA back: the program reads the tape, as the ROM does while loading.
            ushort at = 0x4000;
            m.Bus.WriteMemory(at, 0xB6);
            m.Bus.WriteMemory((uint)(at + 1), 0xFF);
            m.Bus.WriteMemory((uint)(at + 2), 0x20);
            m.Bus.WriteMemory((uint)(at + 3), 0x20);
            m.Bus.WriteMemory((uint)(at + 4), 0xFB);
            m.Cpu6809.Registers.State.PC = at;
            // 4 cycles an instruction on average: 0.9 s, past the half second the tape gives no signal after the motor starts.
            m.Cpu6809.TurboMode = true;
            m.Run(200_000);

            float min = float.MaxValue;
            float max = float.MinValue;
            for (int i = 0; i < mixer.Samples.Count; i++)
            {
                if (mixer.Samples[i] < min) min = mixer.Samples[i];
                if (mixer.Samples[i] > max) max = mixer.Samples[i];
            }

            Assert.That(mixer.Samples.Count, Is.GreaterThan(1000));
            Assert.That(max - min, Is.GreaterThan(0.01f), "The tape signal should reach the sound line.");
        }

        /// <summary>
        /// A tape of equal bits is heard as its own tone, 1200 Hz for 0 bits and 2400 Hz for 1 bits, while the program does
        /// not read the tape at all, and is not heard with the DAC on the sound line.
        /// </summary>
        /// <param name="value">
        /// The byte on the tape, eight equal bits.
        /// </param>
        /// <param name="hertz">
        /// The tone it plays.
        /// </param>
        /// <param name="selected">
        /// True with the multiplexer on the cassette.
        /// </param>
        [TestCase((byte)0x00, 1200, true)]
        [TestCase((byte)0xFF, 2400, true)]
        [TestCase((byte)0xFF, 2400, false)]
        public void CassetteSource_PlaysTheTonesOfTheBits_WithoutTheTapeBeingRead(byte value, int hertz, bool selected)
        {
            Dragon32Machine m = BuildMachine(out CaptureMixer mixer);
            byte[] tape = new byte[1000];
            System.Array.Fill(tape, value);
            m.Cassette.LoadFromBytes(tape);

            SetUpPia1PortA(m);
            m.Bus.WriteMemory(0xFF21, 0x3C);   // CA2 high: motor on
            SetUpPia1PortB(m, ddr: 0x00, crbData: 0x3C);
            SelectMux(m, low: selected, high: false);

            // BRA to itself, 3 cycles: past the half second the motor takes to start, then one second of tape.
            m.Bus.WriteMemory(0x4000, 0x20);
            m.Bus.WriteMemory(0x4001, 0xFE);
            m.Cpu6809.TurboMode = true;
            m.Cpu6809.Registers.State.PC = 0x4000;
            m.Run((int)(CpuHz * 6 / 10 / 3));
            Assert.That(m.Cassette.Position, Is.GreaterThan(0), "the tape moves without being read");
            mixer.Samples.Clear();
            m.Run((int)(CpuHz / 3));

            // One whole tone cycle to each upward crossing of the wave's middle: the 2.5 V of R30 and R31.
            const float Middle = 2.5f / 5.0f;
            int first = -1;
            int last = -1;
            int crossings = 0;
            for (int i = 1; i < mixer.Samples.Count; i++)
            {
                if (mixer.Samples[i - 1] < Middle && mixer.Samples[i] >= Middle)
                {
                    if (first < 0)
                    {
                        first = i;
                    }

                    last = i;
                    crossings++;
                }
            }

            if (!selected)
            {
                Assert.That(crossings, Is.EqualTo(0), "the tape is not on the sound line");
                return;
            }

            Assert.That(crossings, Is.GreaterThan(hertz * 9 / 10));
            double measured = (crossings - 1) * (double)SampleRate / (last - first);
            Assert.That(measured, Is.EqualTo(hertz).Within(hertz * 0.002));
        }

        // ── Helpers ────────────────────────────────────────────────────────

        private static Dragon32Machine BuildMachine(out CaptureMixer mixer)
        {
            Dragon32Machine m = new Dragon32Machine();
            mixer = new CaptureMixer();
            m.Sound.RegisterWithSoundMixer(mixer);
            return m;
        }

        // PIA1 port A: all of PA2-PA7 outputs, data register selected, CA2 (motor) low.
        private static void SetUpPia1PortA(Dragon32Machine m)
        {
            m.Bus.WriteMemory(0xFF21, 0x30);
            m.Bus.WriteMemory(0xFF20, 0xFC);
            m.Bus.WriteMemory(0xFF21, 0x34);
        }

        // PIA1 port B: set the data direction, then select the data register with the given
        // control value (0x3C = CB2 high, SOUND ENABLE on; 0x34 = CB2 low).
        private static void SetUpPia1PortB(Dragon32Machine m, byte ddr, byte crbData)
        {
            m.Bus.WriteMemory(0xFF23, (byte)(crbData & 0xFB));
            m.Bus.WriteMemory(0xFF22, ddr);
            m.Bus.WriteMemory(0xFF23, crbData);
        }

        // PIA0 CA2 / CB2 as set/reset outputs: the mux select bits.
        private static void SelectMux(Dragon32Machine m, bool low, bool high)
        {
            m.Bus.WriteMemory(0xFF01, low ? (byte)0x3C : (byte)0x34);
            m.Bus.WriteMemory(0xFF03, high ? (byte)0x3C : (byte)0x34);
        }

        // Loads, at $4000, a loop that writes `highValue` then `lowValue` to `port`, with a delay
        // loop after each write, and points the CPU at it. Returns the cycles per period, from the
        // MC6809 datasheet cycle counts:
        //   LDA #imm 2, STA extended 5, LDX #imm 3, LEAX -1,X 5, BNE 3, BRA 3.
        // One half: 2 + 5 + 3 + delayCount × (5 + 3). One period: two halves + the BRA.
        private static int LoadToggleLoop(Dragon32Machine m, ushort port, byte highValue, byte lowValue, int delayCount)
        {
            byte[] code =
            {
                0x86, highValue,                                  // 4000 LDA #high
                0xB7, (byte)(port >> 8), (byte)port,               // 4002 STA port
                0x8E, (byte)(delayCount >> 8), (byte)delayCount,   // 4005 LDX #delay
                0x30, 0x1F,                                        // 4008 LEAX -1,X
                0x26, 0xFC,                                        // 400A BNE $4008
                0x86, lowValue,                                    // 400C LDA #low
                0xB7, (byte)(port >> 8), (byte)port,               // 400E STA port
                0x8E, (byte)(delayCount >> 8), (byte)delayCount,   // 4011 LDX #delay
                0x30, 0x1F,                                        // 4014 LEAX -1,X
                0x26, 0xFC,                                        // 4016 BNE $4014
                0x20, 0xE6,                                        // 4018 BRA $4000
            };
            for (int i = 0; i < code.Length; i++)
            {
                m.Bus.WriteMemory((uint)(0x4000 + i), code[i]);
            }
            m.Cpu6809.Registers.State.PC = 0x4000;

            int half = 2 + 5 + 3 + (delayCount * (5 + 3));
            return (2 * half) + 3;
        }

        // Checks the samples hold a square tone at `expectedHz` swinging between `low` and `high`.
        // The frequency is measured from upward crossings of the midpoint.
        private static void AssertTone(float[] samples, double expectedHz, float low, float high)
        {
            Assert.That(samples.Length, Is.GreaterThan(5000), "The chip must push samples as machine time passes.");

            // Skip the first samples: they cover the time before the loop's first write.
            int start = 200;
            float min = float.MaxValue;
            float max = float.MinValue;
            for (int i = start; i < samples.Length; i++)
            {
                if (samples[i] < min) min = samples[i];
                if (samples[i] > max) max = samples[i];
            }

            Assert.That(max, Is.EqualTo(high).Within(0.002f), "High level of the tone.");
            Assert.That(min, Is.EqualTo(low).Within(0.002f), "Low level of the tone.");

            float mid = (low + high) * 0.5f;
            int firstCrossing = -1;
            int lastCrossing = -1;
            int crossings = 0;
            for (int i = start + 1; i < samples.Length; i++)
            {
                if (samples[i - 1] < mid && samples[i] >= mid)
                {
                    if (firstCrossing < 0) firstCrossing = i;
                    lastCrossing = i;
                    crossings++;
                }
            }

            Assert.That(crossings, Is.GreaterThan(50));
            double measuredHz = (crossings - 1) * (double)SampleRate / (lastCrossing - firstCrossing);
            Assert.That(measuredHz, Is.EqualTo(expectedHz).Within(expectedHz * 0.002),
                $"Tone frequency: measured {measuredHz:F2} Hz, loop rate {expectedHz:F2} Hz.");
        }
    }
}
