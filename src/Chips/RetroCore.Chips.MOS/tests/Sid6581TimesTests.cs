//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.MOS.Sound.SID;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// How long the 6581R3 keeps what nothing drives: the noise register under the test bit, the output
    /// without a waveform and the data bus. The times are those named in <see cref="SidChipTimes"/>.
    /// </summary>
    [TestFixture]
    public class Sid6581TimesTests
    {
        private const uint Base = 0xD400;
        private const byte Test = (byte)SidVoiceControlBits.TEST;
        private const byte Noise = (byte)SidVoiceControlBits.NOI;
        private const byte Pulse = (byte)SidVoiceControlBits.PUL;

        /// <summary>
        /// The register is full 210 ms after the test bit (L. Nini, 2020, 6581R3), in the order of the wf12nsr
        /// program of the C64 test collection: 16, 80, 208, 216, 248, 252. When each step comes is our choice.
        /// </summary>
        [Test]
        public void TestBit_FillsTheNoiseRegisterInSteps_In210Milliseconds()
        {
            MOS6581 sid = WithEmptyNoiseRegister();
            Control(sid, Noise | Test);
            ExpectShown(sid, 250_000,
                new[] { 105_000, 120_000, 135_000, 150_000, 165_000, 180_000, 195_000, 210_000 },
                new[] { 16, 80, 208, 216, 248, 252, 254, 255 }, before: 0);
        }

        /// <summary>
        /// The test bit held for 34,700 clocks, as the oscsample programs of the C64 test collection do between two
        /// recordings of a 6581, leaves the register as it was.
        /// </summary>
        [Test]
        public void TestBit_HeldFor34700Clocks_ChangesNoBit()
        {
            MOS6581 sid = WithEmptyNoiseRegister();
            Control(sid, Noise | Test);
            ExpectShown(sid, 34_700, System.Array.Empty<int>(), System.Array.Empty<int>(), before: 0);
        }

        /// <summary>
        /// After a full reset the register makes one shift with a 0 coming in, so it starts with $FE (A. Alstrup,
        /// "Examination of SID noise waveform"; noisewriteback of the C64 test collection).
        /// </summary>
        [Test]
        public void TestBitOff_AfterFilling_StartsTheNoiseWithFe()
        {
            MOS6581 sid = WithEmptyNoiseRegister();
            Control(sid, Noise | Test);
            Run(sid, 210_000);
            Control(sid, Noise);
            Run(sid, 1);
            Assert.That(Shown(sid), Is.EqualTo(0xFE));
        }

        /// <summary>
        /// The time counts from the moment the test bit goes on (6581 data sheet: the bit holds the noise): off
        /// and on again starts it anew, a second write with the bit on does not. The shift in between brings a one
        /// into bit 0 (noisewriteback of the C64 test collection), which is bit 0 of $D41B.
        /// </summary>
        [Test]
        public void TestBit_OffAndOn_StartsTheTimeAgain()
        {
            MOS6581 sid = WithEmptyNoiseRegister();
            Control(sid, Noise | Test);
            Run(sid, 20_000);
            Control(sid, Noise);
            Control(sid, Noise | Test);
            Run(sid, 20_000);
            Control(sid, Noise | Test);
            Run(sid, 84_999);
            Assert.That(Shown(sid), Is.EqualTo(1));
            Run(sid, 1);
            Assert.That(Shown(sid), Is.EqualTo(17));
        }

        /// <summary>
        /// With no waveform selected the output is zero after 95 ms (L. Nini, 2020, 6581R3). The bits fall in the
        /// order and in the proportions measured on a 6581R4AR (L. Nini, 2016): 6, 7, 5, 4, 2, 3, 1, 0.
        /// </summary>
        [Test]
        public void NoWaveform_TheLinesFallOneByOne_In95Milliseconds()
        {
            MOS6581 sid = new MOS6581(Base);
            Control(sid, Pulse | Test);
            Run(sid, 2);
            Assert.That(Shown(sid), Is.EqualTo(0xFF));
            Control(sid, 0);
            ExpectShown(sid, 120_000,
                new[] { 9_688, 30_949, 41_444, 71_048, 87_733, 92_039, 92_577, 95_000 },
                new[] { 0xBF, 0x3F, 0x1F, 0x0F, 0x0B, 0x03, 0x01, 0x00 }, before: 0xFF);
        }

        /// <summary>
        /// A waveform selected again and taken away again starts the time anew (osc3-wave0 of the C64 test collection).
        /// </summary>
        [Test]
        public void NoWaveform_SelectedAgain_StartsTheTimeAgain()
        {
            MOS6581 sid = new MOS6581(Base);
            Control(sid, Pulse | Test);
            Run(sid, 2);
            Control(sid, 0);
            Run(sid, 50_000);
            Assert.That(Shown(sid), Is.EqualTo(0x1F));
            Control(sid, Pulse | Test);
            Run(sid, 2);
            Control(sid, 0);
            Run(sid, 9_687);
            Assert.That(Shown(sid), Is.EqualTo(0xFF));
            Run(sid, 1);
            Assert.That(Shown(sid), Is.EqualTo(0xBF));
        }

        /// <summary>
        /// The last byte stays on the data bus for $1D00 clocks (bitfade and delayfrq0 of the C64 test collection,
        /// 6581).
        /// </summary>
        [Test]
        public void DataBus_KeepsTheLastByte_For1D00Clocks()
        {
            MOS6581 sid = new MOS6581(Base);
            sid.WriteByte(AddressOf(SidRegister.PW3LO), 0xA5);
            Run(sid, 0x1D00 - 1);
            Assert.That(sid.ReadByte(Base), Is.EqualTo(0xA5));
            Run(sid, 1);
            Assert.That(sid.ReadByte(Base), Is.Zero);
        }

        /// <summary>
        /// The volume from 0 to 15 moves the output as far as one voice at full level does from end to end. This
        /// pins our choice; no document has a number.
        /// </summary>
        [Test]
        public void VolumeStep_IsAsHighAsAFullVoice()
        {
            MOS6581 step = new MOS6581(Base);
            float volume = LevelAfter(step, SidRegister.SIGVOL, 0x0F);

            MOS6581 voice = new MOS6581(Base);
            voice.WriteByte(AddressOf(SidRegister.SIGVOL), 0x0F);
            voice.WriteByte(AddressOf(SidRegister.PW1HI), 0x0F);
            voice.WriteByte(AddressOf(SidRegister.PW1LO), 0xFF);
            voice.WriteByte(AddressOf(SidRegister.SUREL1), 0xF0);
            voice.WriteByte(AddressOf(SidRegister.VCREG1), (byte)(SidVoiceControlBits.PUL | SidVoiceControlBits.GATE));
            Run(voice, 300_000);
            float pulse = LevelAfter(voice, SidRegister.VCREG1,
                (byte)(SidVoiceControlBits.PUL | SidVoiceControlBits.GATE | SidVoiceControlBits.TEST));

            Assert.That(volume / pulse, Is.EqualTo(1f).Within(0.01f));
        }

        private static uint AddressOf(SidRegister register) => Base + (uint)register;

        private static byte Shown(MOS6581 sid) => sid.PeekByte(AddressOf(SidRegister.OSC3));

        private static void Control(MOS6581 sid, int value) => sid.WriteByte(AddressOf(SidRegister.VCREG3), (byte)value);

        private static void Run(MOS6581 sid, int clocks)
        {
            for (int i = 0; i < clocks; i++)
            {
                sid.Tick();
            }
        }

        // Noise joined with a pulse that stays low writes zeros into the register until it holds no ones.
        private static MOS6581 WithEmptyNoiseRegister()
        {
            MOS6581 sid = new MOS6581(Base);
            sid.WriteByte(AddressOf(SidRegister.FREQ3HI), 0xFF);
            sid.WriteByte(AddressOf(SidRegister.PW3LO), 0xFF);
            sid.WriteByte(AddressOf(SidRegister.PW3HI), 0x0F);
            Control(sid, Noise | Pulse);
            Run(sid, 4000);
            sid.WriteByte(AddressOf(SidRegister.FREQ3HI), 0);
            Control(sid, Noise);
            Run(sid, 10);
            Assert.That(Shown(sid), Is.Zero, "the noise register is empty");
            return sid;
        }

        // Runs the chip and checks on every clock that $D41B shows the values, each from its clock on.
        private static void ExpectShown(MOS6581 sid, int clocks, int[] at, int[] values, int before)
        {
            int next = 0;
            int expected = before;
            List<string> wrong = new List<string>();
            for (int clock = 1; clock <= clocks; clock++)
            {
                sid.Tick();
                if (next < at.Length && at[next] == clock)
                {
                    expected = values[next++];
                }
                if (Shown(sid) != expected && wrong.Count < 5)
                {
                    wrong.Add($"clock {clock}: ${Shown(sid):X2}, not ${expected:X2}");
                }
            }
            Assert.That(wrong, Is.Empty);
            Assert.That(next, Is.EqualTo(at.Length), "all steps are inside the run");
        }

        // The output 60 samples (1.4 ms) after a write, when the ringing of the step is over.
        private static float LevelAfter(MOS6581 sid, SidRegister register, byte value)
        {
            LateSample mixer = new LateSample();
            sid.RegisterWithSoundMixer(mixer);
            sid.WriteByte(AddressOf(register), value);
            Run(sid, 2_000);
            return mixer.Level;
        }

        private sealed class LateSample : ISoundMixer
        {
            private int _samples;

            public float Level { get; private set; }

            public int SampleRate => 44100;

            public void PushSample(ISoundChip chip, float sample)
            {
                if (_samples++ == 60)
                {
                    Level = sample;
                }
            }

            public void Render(float[] outputBuffer, int offset, int frameCount)
            {
            }
        }
    }
}
