//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.GeneralInstruments.YM2149;
using NUnit.Framework;

namespace RetroCore.Chips.GeneralInstruments.Tests.YM2149
{
    /// <summary>
    /// Tests for the YM2149 PSG sound synthesis (ISoundChip): tone-channel square
    /// generation + frequency, the mixer/volume gate, the hardware envelope, and
    /// the stereo / pan / mute output path.
    /// </summary>
    /// <remarks>
    /// "Yamaha" in the comments is the YM2149 catalog LSI-2121492 of September 1992, "GI" the AY-3-8910/8912 Data Manual
    /// of February 1979.
    /// </remarks>
    [TestFixture]
    public class YM2149SoundTests
    {
        private const uint BaseAddress = 0xFF8800;
        private const uint AddressPort = BaseAddress + 0;
        private const uint DataPort = BaseAddress + 2;
        private const int SampleRate = 44100;

        private global::RetroCore.Chips.GeneralInstruments.YM2149.YM2149 _psg = null!;

        [SetUp]
        public void SetUp()
        {
            _psg = new global::RetroCore.Chips.GeneralInstruments.YM2149.YM2149(BaseAddress, 4, "TestPSG");
            _psg.Reset();
            _psg.SetSampleRate(SampleRate);
        }

        private void WriteReg(byte reg, byte value)
        {
            _psg.WriteByte(AddressPort, reg);
            _psg.WriteByte(DataPort, value);
        }

        /// <summary>
        /// Render <paramref name="frames"/> stereo frames into a fresh buffer.
        /// </summary>
        /// <param name="frames">
        /// How many stereo frames to render.
        /// </param>
        /// <returns>
        /// The samples, left and right in turn.
        /// </returns>
        private float[] Render(int frames)
        {
            float[] buf = new float[frames * 2];
            int got = _psg.Render(buf, 0, frames);
            Assert.That(got, Is.EqualTo(frames), "Render returns the frame count");
            return buf;
        }

        /// <summary>
        /// Count rising edges (silence → tone) on the LEFT channel.
        /// </summary>
        /// <param name="interleaved">
        /// The samples, left and right in turn.
        /// </param>
        /// <returns>
        /// How many times the left channel goes from silence to tone.
        /// </returns>
        private static int CountRisingEdges(float[] interleaved)
        {
            int edges = 0;
            bool wasHigh = false;
            for (int i = 0; i < interleaved.Length; i += 2)
            {
                bool isHigh = interleaved[i] > 0.05f;
                if (isHigh && !wasHigh) edges++;
                wasHigh = isHigh;
            }
            return edges;
        }

        // ── Silence ─────────────────────────────────────────────────────────

        [Test]
        public void Render_AfterReset_IsSilent()
        {
            // All registers 0 → volumes 0 → no output even though channels are enabled.
            float[] buf = Render(1024);
            for (int i = 0; i < buf.Length; i++)
                Assert.That(buf[i], Is.EqualTo(0f), "reset PSG renders silence");
        }

        [Test]
        public void Render_Muted_IsSilent()
        {
            // Full-volume tone A, then mute via SoundState.
            WriteReg(0, 0x80);          // tone A period low
            WriteReg(1, 0x00);
            WriteReg(7, 0x3E);          // enable tone A only
            WriteReg(8, 0x0F);          // channel A full volume
            _psg.SoundState.Muted = true;

            float[] buf = Render(1024);
            for (int i = 0; i < buf.Length; i++)
                Assert.That(buf[i], Is.EqualTo(0f));
        }

        // ── Tone generation + frequency ─────────────────────────────────────

        [Test]
        public void Render_ToneA_ProducesSquareWaveAtExpectedFrequency()
        {
            // Tone period 250 → f = clock/(16*TP) = 2_000_000/(16*250) = 500 Hz.
            // Over one second the square has ~500 high pulses → ~500 rising edges.
            const int TP = 250;
            WriteReg(0, (byte)(TP & 0xFF));        // fine
            WriteReg(1, (byte)((TP >> 8) & 0x0F)); // coarse
            WriteReg(7, 0x3E);                     // tone A only (noise + B/C off)
            WriteReg(8, 0x0F);                     // channel A full fixed volume

            float[] buf = Render(SampleRate);      // one second
            int edges = CountRisingEdges(buf);

            Assert.That(edges, Is.InRange(450, 550),
                $"expected ~500 Hz square (got {edges} edges)");
        }

        [Test]
        public void Render_LongerTonePeriod_LowerFrequency()
        {
            // Period 500 → 250 Hz, half the edges of period 250 (500 Hz).
            WriteReg(0, 244); WriteReg(1, 0x01);   // TP = 0x1F4 = 500
            WriteReg(7, 0x3E);
            WriteReg(8, 0x0F);

            int edges = CountRisingEdges(Render(SampleRate));
            Assert.That(edges, Is.InRange(200, 300), $"expected ~250 Hz (got {edges})");
        }

        // ── Mixer gate ──────────────────────────────────────────────────────

        [Test]
        public void Render_ToneDisabledAndNoiseDisabled_HoldsDcAtVolume()
        {
            // "Disabling noise and tone does not turn off a channel" (GI page 22): it stays at the
            // level of its volume register, the way programs play recorded sound.
            WriteReg(7, 0x3F);          // ALL tone + noise disabled
            WriteReg(8, 0x0F);          // channel A full volume

            float[] buf = Render(256);
            // Every left sample should be the same non-zero DC level.
            float first = buf[0];
            Assert.That(first, Is.GreaterThan(0.1f), "DC level present");
            for (int i = 0; i < buf.Length; i += 2)
                Assert.That(buf[i], Is.EqualTo(first).Within(1e-6f), "constant DC, no toggling");
        }

        [Test]
        public void Render_HigherVolume_LouderOutput()
        {
            // Same DC path, compare volume 0x08 vs 0x0F — higher register = louder.
            WriteReg(7, 0x3F);
            WriteReg(8, 0x08);
            float lo = Render(64)[0];

            _psg.Reset();
            _psg.SetSampleRate(SampleRate);
            WriteReg(7, 0x3F);
            WriteReg(8, 0x0F);
            float hi = Render(64)[0];

            Assert.That(hi, Is.GreaterThan(lo), "0x0F is louder than 0x08");
        }

        [Test]
        public void Render_FixedVolume_MonotonicAcrossAll16Levels()
        {
            // Yamaha page 8, Fig. 1: the 16 fixed levels are steps of the same curve, each higher than
            // the one before; GI page 23: "the all zeroes code is used to turn a channel off".
            float prev = -1f;
            for (int v = 0; v <= 15; v++)
            {
                _psg.Reset();
                _psg.SetSampleRate(SampleRate);
                WriteReg(7, 0x3F);          // DC path (tone+noise gated high)
                WriteReg(8, (byte)v);       // channel A fixed volume
                float level = Render(16)[0];

                if (v == 0) Assert.That(level, Is.EqualTo(0f), "volume 0 is silent");
                else Assert.That(level, Is.GreaterThan(prev), $"volume {v} louder than {v - 1}");
                prev = level;
            }
        }

        [Test]
        public void Render_Noise_IsDeterministicFromSeed()
        {
            // The noise is pseudo-random (GI page 19) and starts at the same place after each reset, so a
            // run of the machine can be repeated.
            WriteReg(6, 0x03); WriteReg(7, 0x37); WriteReg(8, 0x0F);
            float[] a = Render(2048);

            _psg.Reset();
            _psg.SetSampleRate(SampleRate);
            WriteReg(6, 0x03); WriteReg(7, 0x37); WriteReg(8, 0x0F);
            float[] b = Render(2048);

            for (int i = 0; i < a.Length; i++)
                Assert.That(b[i], Is.EqualTo(a[i]), "noise sequence is reproducible from the seed");
        }

        // ── Envelope ────────────────────────────────────────────────────────

        [Test]
        public void Render_EnvelopeMode_ProducesVaryingOutput()
        {
            // Channel A in envelope mode (volume bit 4 set), fast saw-up envelope.
            WriteReg(7, 0x3F);          // tone+noise off → pure envelope DC ramp
            WriteReg(8, 0x10);          // channel A uses the envelope
            WriteReg(11, 0x01);         // envelope period low (fast)
            WriteReg(12, 0x00);
            WriteReg(13, 0x0C);         // shape: continue+attack → repeating ramp up

            float[] buf = Render(SampleRate / 2);

            // The envelope must move: distinct min and max levels across the render.
            float min = float.MaxValue, max = float.MinValue;
            for (int i = 0; i < buf.Length; i += 2)
            {
                if (buf[i] < min) min = buf[i];
                if (buf[i] > max) max = buf[i];
            }
            Assert.That(max - min, Is.GreaterThan(0.1f), "envelope sweeps a range of levels");
        }

        [Test]
        public void Render_Envelope_CompletesInExpectedTime_NotThirtyTwoTimesTooSlow()
        {
            // The envelope advances one step every EP internal (clock/8 = 250 kHz)
            // ticks. Shape 0x00 = ramp down (31→0) then hold 0. With EP=16 the 31-step
            // ramp takes 31×16 = 496 ticks ≈ 87 output samples at 44.1 kHz, then it is
            // silent. A 32×EP bug would stretch that to ~2800 samples (a ~5 s "bell"),
            // so the late window below would still be loud.
            WriteReg(7, 0x3F);          // DC path → hear only the envelope
            WriteReg(8, 0x10);          // channel A uses the envelope
            WriteReg(11, 16);           // EP low byte = 16
            WriteReg(12, 0);            // EP high byte = 0
            WriteReg(13, 0x00);         // ramp down, then hold 0

            float[] buf = Render(220);

            Assert.That(buf[0], Is.GreaterThan(0.1f), "envelope starts at full level");
            for (int i = 180; i < 220; i++)
                Assert.That(buf[i * 2], Is.LessThan(0.02f),
                    "envelope must finish in ~87 samples — a 32x-too-slow envelope would still be ringing here");
        }

        // ── Noise generator ─────────────────────────────────────────────────

        [Test]
        public void Render_Noise_ProducesAperiodicToggling()
        {
            WriteReg(6, 0x05);          // noise period
            WriteReg(7, 0x37);          // channel A: noise ON, tone OFF; B/C silent
            WriteReg(8, 0x0F);          // channel A full volume

            float[] buf = Render(SampleRate / 10);   // 0.1 s

            bool anyHigh = false, anyLow = false;
            int edges = CountRisingEdges(buf);
            for (int i = 0; i < buf.Length; i += 2)
            {
                if (buf[i] > 0.05f) anyHigh = true; else anyLow = true;
            }
            Assert.That(anyHigh && anyLow, Is.True, "noise produces both high and low samples");
            Assert.That(edges, Is.GreaterThan(100), $"noise toggles frequently (got {edges} edges)");
        }

        // ── Per-channel tone routing ────────────────────────────────────────

        [Test]
        public void Render_ToneB_ProducesSquareWave()
        {
            WriteReg(2, 250 & 0xFF); WriteReg(3, (250 >> 8) & 0x0F);   // channel B period
            WriteReg(7, 0x3D);          // tone B only
            WriteReg(9, 0x0F);          // channel B volume
            Assert.That(CountRisingEdges(Render(SampleRate)), Is.InRange(450, 550));
        }

        [Test]
        public void Render_ToneC_ProducesSquareWave()
        {
            WriteReg(4, 250 & 0xFF); WriteReg(5, (250 >> 8) & 0x0F);   // channel C period
            WriteReg(7, 0x3B);          // tone C only
            WriteReg(10, 0x0F);         // channel C volume
            Assert.That(CountRisingEdges(Render(SampleRate)), Is.InRange(450, 550));
        }

        [Test]
        public void Render_ThreeChannels_MixSubLinearly()
        {
            // DC path (all tone+noise gated high): one channel at full volume...
            WriteReg(7, 0x3F);
            WriteReg(8, 0x0F);
            float one = Render(32)[0];

            // ...vs all three at full volume. The ST ties the three outputs together over one
            // resistor (Mega ST drawing C100166, sheets 2 and 3), so three voices are louder than
            // one and less than three times as loud.
            WriteReg(9, 0x0F);
            WriteReg(10, 0x0F);
            float three = Render(32)[0];

            Assert.That(three, Is.GreaterThan(one), "three voices are louder than one");
            Assert.That(three, Is.LessThan(one * 3f), "but compress sub-linearly (resistor-divider mix)");
        }

        [Test]
        public void Render_ThreeOutputsOnOneWire_FollowTheVoltageDivider()
        {
            // One output makes V volts over 1 kilohm, so it conducts V / (5 - V) millisiemens from the 5 V
            // supply: 2 V in silence (Yamaha page 8) is 0.6667, and 2 + 1.155 V at the highest level (page 9,
            // the middle of 0.96 to 1.35 V) is 1.7100. Together they give 5 S / (1 + S) volts over 1 kilohm:
            // 3.3333 V in silence, then 0.4301, 0.6837 and 0.8510 V above it for one, two and three voices.
            // One voice is 0.25 by choice, so two are 0.3974 and three 0.4947. The second sample is looked at,
            // because the first still has a piece of the step before the change.
            WriteReg(7, 0x3F);
            WriteReg(8, 0x0F);
            Assert.That(Render(16)[2], Is.EqualTo(0.25f).Within(0.0005f), "one voice");

            WriteReg(9, 0x0F);
            Assert.That(Render(16)[2], Is.EqualTo(0.3974f).Within(0.0005f), "two voices");

            WriteReg(10, 0x0F);
            Assert.That(Render(16)[2], Is.EqualTo(0.4947f).Within(0.0005f), "three voices");
        }

        /// <summary>
        /// The levels of one output are the ones of Yamaha's Fig. 1 (page 8): 1 V, .707, .5, .354, .25, .177 and .125 for
        /// the fixed levels 15 down to 9.
        /// </summary>
        [Test]
        public void FixedLevels_AreTheOnesOfTheFigure()
        {
            double[] figure = { 1.0, 0.707, 0.5, 0.354, 0.25, 0.177, 0.125 };
            WriteReg(7, 0x3F);
            for (int i = 0; i < figure.Length; i++)
            {
                WriteReg(8, (byte)(15 - i));

                // Back from the sample to the volts of the one output, by the divider of the test above.
                double together = (10.0 / 3) + (Render(16)[2] / 0.25 * 0.430071);
                double conducts = (together / (5 - together)) - (2 * 2.0 / 3);
                double volts = 5 * conducts / (1 + conducts);
                Assert.That((volts - 2) / 1.155, Is.EqualTo(figure[i]).Within(0.001), $"level {15 - i}");
            }
        }

        /// <summary>
        /// The frequencies of Yamaha pages 5 to 7 at a 2 MHz clock: tone f / 16 TP, envelope f / 256 EP.
        /// </summary>
        [Test]
        public void ToneAndEnvelope_TurnOverOnTheStepTheFormulaGives()
        {
            // At 250 000 samples a second one sample is one eighth of the 2 MHz clock.
            _psg.SetSampleRate(250_000);
            WriteReg(0, 5);
            WriteReg(7, 0x3E);
            WriteReg(8, 0x0F);
            float[] tone = Render(1000);
            int turns = 0;
            for (int i = 1; i < 1000; i++)
            {
                if (tone[2 * i] == tone[2 * (i - 1)]) continue;
                turns++;
            }

            Assert.That(turns, Is.EqualTo(199).Within(1), "one turn every 5 eighths, 100 waves in 1000");

            _psg.Reset();
            _psg.SetSampleRate(250_000);
            WriteReg(7, 0x3F);
            WriteReg(8, 0x10);
            WriteReg(11, 3);
            WriteReg(13, 0x08);
            float[] saw = Render(3 * 32 * 4);
            for (int i = 0; i < 3 * 32 * 3; i++)
                Assert.That(saw[2 * (i + (3 * 32))], Is.EqualTo(saw[2 * i]), $"sample {i}: 32 levels of 3 eighths each");
            Assert.That(saw[2 * 40], Is.Not.EqualTo(saw[0]), "and it moves in between");
        }

        /// <summary>
        /// The ten shapes of Yamaha's Table 4 (page 8), looked at in the middle of the first four periods.
        /// </summary>
        /// <param name="shape">
        /// Register 13.
        /// </param>
        /// <param name="picture">
        /// For each period: \ down, / up, _ held at the lowest level, ~ held at the highest.
        /// </param>
        [TestCase(0x00, "\\___")]
        [TestCase(0x03, "\\___")]
        [TestCase(0x04, "/___")]
        [TestCase(0x07, "/___")]
        [TestCase(0x08, "\\\\\\\\")]
        [TestCase(0x09, "\\___")]
        [TestCase(0x0A, "\\/\\/")]
        [TestCase(0x0B, "\\~~~")]
        [TestCase(0x0C, "////")]
        [TestCase(0x0D, "/~~~")]
        [TestCase(0x0E, "/\\/\\")]
        [TestCase(0x0F, "/___")]
        public void EnvelopeShapes_AreTheOnesOfTheTable(byte shape, string picture)
        {
            _psg.SetSampleRate(250_000);
            WriteReg(7, 0x3F);
            WriteReg(8, 0x10);
            WriteReg(11, 4);
            WriteReg(13, shape);
            const int Period = 4 * 32;
            float[] sound = Render(4 * Period);

            string seen = "";
            for (int period = 0; period < 4; period++)
            {
                float early = sound[2 * ((period * Period) + (Period / 4))];
                float late = sound[2 * ((period * Period) + (3 * Period / 4))];
                seen += early > late ? "\\" : early < late ? "/" : late > 0.2f ? "~" : "_";
            }

            Assert.That(seen, Is.EqualTo(picture));
        }

        /// <summary>
        /// A mixer gets the samples after the capacitors of the board: a level that stands still fades out, and a tone
        /// far above 4.8 kHz comes out weaker than a low one.
        /// </summary>
        [Test]
        public void BoardFilter_TakesAwayTheSteadyLevelAndTheHighestTones()
        {
            _psg.SetSampleRate(48_000);
            IStereoFilter filter = _psg.SoundState.OutputFilter!;
            float left = 0;
            for (int i = 0; i < 48_000 * 4; i++)
            {
                left = 0.25f;
                float right = left;
                filter.Process(ref left, ref right);
                if (i == 100) Assert.That(left, Is.EqualTo(0.25f).Within(0.01f), "the level comes through at first");
            }

            Assert.That(left, Is.EqualTo(0f).Within(0.001f), "and is gone after 4 seconds");

            Assert.That(PeakAfterFilter(filter, 200), Is.GreaterThan(0.95));
            Assert.That(PeakAfterFilter(filter, 4_775), Is.EqualTo(0.707).Within(0.02), "1 / (2 pi 333 ohm 0.1 uF)");
            Assert.That(PeakAfterFilter(filter, 15_000), Is.LessThan(0.35));
        }

        private static double PeakAfterFilter(IStereoFilter filter, double hz)
        {
            double peak = 0;
            for (int i = 0; i < 96_000; i++)
            {
                float left = (float)System.Math.Sin(2 * System.Math.PI * hz * i / 48_000);
                float right = left;
                filter.Process(ref left, ref right);
                if (i > 48_000) peak = System.Math.Max(peak, System.Math.Abs(left));
            }

            return peak;
        }

        [Test]
        public void Render_TwoChannels_BetweenOneAndThree()
        {
            WriteReg(7, 0x3F);
            WriteReg(8, 0x0F);
            float one = Render(32)[0];

            WriteReg(9, 0x0F);
            float two = Render(32)[0];

            WriteReg(10, 0x0F);
            float three = Render(32)[0];

            // Monotonic, compressive: 1 < 2 < 3 voices, each step smaller than the last.
            Assert.That(two, Is.GreaterThan(one));
            Assert.That(three, Is.GreaterThan(two));
            Assert.That(three - two, Is.LessThan(two - one), "diminishing returns per added voice");
        }

        // ── Envelope shapes ─────────────────────────────────────────────────

        [Test]
        public void Render_EnvelopeShape09_RampDownThenSilent()
        {
            WriteReg(7, 0x3F);          // DC path so we hear only the envelope
            WriteReg(8, 0x10);          // channel A uses the envelope
            WriteReg(11, 0x01); WriteReg(12, 0x00);   // fast envelope
            WriteReg(13, 0x09);         // continue+hold, attack=0 → ramp down, hold 0

            float[] buf = Render(SampleRate);   // 1 s — long after the single ramp
            // The last 256 samples must be silent (held at 0).
            for (int i = buf.Length - 512; i < buf.Length; i += 2)
                Assert.That(buf[i], Is.EqualTo(0f).Within(1e-4f), "shape 0x09 holds at silence");
        }

        [Test]
        public void Render_EnvelopeShape0B_RampDownThenHoldMax()
        {
            WriteReg(7, 0x3F);
            WriteReg(8, 0x10);
            WriteReg(11, 0x01); WriteReg(12, 0x00);
            WriteReg(13, 0x0B);         // continue+alternate+hold, attack=0 → hold at MAX

            float[] buf = Render(SampleRate);
            // The last samples must be held high, near the 0.25 of one voice at its highest level.
            for (int i = buf.Length - 512; i < buf.Length; i += 2)
                Assert.That(buf[i], Is.GreaterThan(0.2f), "shape 0x0B holds at maximum");
        }

        [Test]
        public void Render_EnvelopeRestartsOnShapeRewrite()
        {
            WriteReg(7, 0x3F);
            WriteReg(8, 0x10);
            WriteReg(11, 0x01); WriteReg(12, 0x00);
            WriteReg(13, 0x09);         // ramp down then silence
            Render(SampleRate);         // let it decay to 0

            // Rewriting R13 must restart the envelope — output rises from 0 again.
            WriteReg(13, 0x09);
            float[] buf = Render(64);
            bool rose = false;
            for (int i = 0; i < buf.Length; i += 2)
                if (buf[i] > 0.05f) rose = true;
            Assert.That(rose, Is.True, "writing R13 restarts the envelope from the top");
        }

        // ── Stereo / pan ────────────────────────────────────────────────────

        [Test]
        public void Render_PanHardLeft_RightChannelSilent()
        {
            WriteReg(7, 0x3F);
            WriteReg(8, 0x0F);
            _psg.SoundState.Pan = -1.0f;   // hard left

            float[] buf = Render(64);
            Assert.That(buf[0], Is.GreaterThan(0.1f), "left has signal");
            Assert.That(buf[1], Is.EqualTo(0f).Within(1e-6f), "right is silent");
        }

        [Test]
        public void Render_PanCentre_BothChannelsEqual()
        {
            WriteReg(7, 0x3F);
            WriteReg(8, 0x0F);

            float[] buf = Render(64);
            Assert.That(buf[1], Is.EqualTo(buf[0]).Within(1e-6f), "centre pan = equal L/R");
        }
    }
}
