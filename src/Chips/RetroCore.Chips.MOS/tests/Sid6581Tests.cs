//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.MOS.Sound.SID;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// Validation of the MOS 6581 SID port: register read/write, mirrored
    /// decoding, the ADSR-gated voice producing audible output, waveform
    /// selection, master-volume gating, sample-rate / clock configuration, the
    /// pull-style Render path, and the push-style mixer path.
    /// </summary>
    [TestFixture]
    public class Sid6581Tests
    {
        private const uint Base = 0xD400;

        // One step of a 16-bit sample. Anything smaller is silence.
        private const float Silence = 1f / 32768;

        // ── Register file ──

        /// <summary>
        /// A peek shows the values stored in write-only registers.
        /// </summary>
        [Test]
        public void Peek_ShowsTheStoredValues()
        {
            MOS6581 sid = new MOS6581(Base);
            sid.Reset();
            sid.WriteByte(AddressOf(SidRegister.FREQ1LO), 0x34);
            sid.WriteByte(AddressOf(SidRegister.FREQ1HI), 0x12);
            Assert.That(sid.PeekByte(AddressOf(SidRegister.FREQ1LO)), Is.EqualTo(0x34));
            Assert.That(sid.PeekByte(AddressOf(SidRegister.FREQ1HI)), Is.EqualTo(0x12));
        }

        /// <summary>
        /// The 25 registers a program can only write are marked so, and a tool still shows the value last written in each;
        /// the four a program can read are not marked.
        /// </summary>
        [Test]
        public void WriteOnlyRegisters_ShowTheValueLastWritten()
        {
            MOS6581 sid = new MOS6581(Base);
            sid.Reset();
            ChipRegisterDescriptor[] registers = ChipRegisterInspection.DescribeRegisters(sid);
            Assert.That(registers.Length, Is.EqualTo(29));
            for (int i = 0; i < registers.Length; i++)
            {
                bool writeOnly = registers[i].Offset < (ulong)SidRegister.POTX;
                Assert.That(registers[i].Access == RegisterAccess.WriteOnly, Is.EqualTo(writeOnly), registers[i].Name);
                if (!writeOnly) continue;

                byte written = (byte)(0xA0 + i);
                sid.WriteByte(Base + (uint)registers[i].Offset, written);
                sid.WriteByte(Base + (uint)SidRegister.POTX, 0x11);
                Assert.That(ChipRegisterInspection.ReadRegister(sid, registers[i], 0, live: false), Is.EqualTo(written), registers[i].Name);
            }
        }

        /// <summary>
        /// The SID decodes only 5 address lines — registers mirror every 32 bytes.
        /// </summary>
        [Test]
        public void Registers_MirrorEvery32Bytes()
        {
            MOS6581 sid = new MOS6581(Base);
            sid.Reset();
            sid.WriteByte(Base + 0x00, 0xAB);
            Assert.That(sid.PeekByte(Base + 0x20), Is.EqualTo(0xAB), "offset 0x20 mirrors offset 0x00");
            Assert.That(sid.PeekByte(Base + 0x40), Is.EqualTo(0xAB), "offset 0x40 mirrors offset 0x00");
        }

        /// <summary>
        /// A read of a write-only register gives the last byte written to or read from the chip,
        /// whatever the register, until it fades (SID/busvalue of the C64 test programs). A peek
        /// leaves that byte alone.
        /// </summary>
        [Test]
        public void WriteOnlyRegister_ReadsTheLastByteOnTheDataLines()
        {
            MOS6581 sid = new MOS6581(Base);
            sid.Reset();
            sid.WriteByte(AddressOf(SidRegister.FREQ1LO), 0x34);
            sid.WriteByte(AddressOf(SidRegister.PW3LO), 0xA5);
            Assert.That(sid.ReadByte(AddressOf(SidRegister.FREQ1LO)), Is.EqualTo(0xA5), "last byte written");

            sid.PeekByte(AddressOf(SidRegister.POTX));
            Assert.That(sid.ReadByte(AddressOf(SidRegister.FREQ1LO)), Is.EqualTo(0xA5), "after a peek");
            sid.ReadByte(AddressOf(SidRegister.POTX));
            Assert.That(sid.ReadByte(AddressOf(SidRegister.FREQ1LO)), Is.EqualTo(0xFF), "last byte read");

            for (int i = 0; i < 20000; i++)
            {
                sid.Tick();
            }
            Assert.That(sid.ReadByte(AddressOf(SidRegister.FREQ1LO)), Is.EqualTo(0x00), "faded");
        }

        /// <summary>
        /// The chip maps a 32-byte window from its base address.
        /// </summary>
        [Test]
        public void AddressWindow_Is32Bytes()
        {
            MOS6581 sid = new MOS6581(Base);
            Assert.That(sid.StartAddress, Is.EqualTo(0xD400));
            Assert.That(sid.EndAddress, Is.EqualTo(0xD41F));
            Assert.That(sid.Size, Is.EqualTo(32));
            Assert.That(sid.IsMappedAddress(0xD400), Is.True);
            Assert.That(sid.IsMappedAddress(0xD41F), Is.True);
            Assert.That(sid.IsMappedAddress(0xD420), Is.False);
        }

        // ── Sound generation ──

        /// <summary>
        /// A gated, full-volume sawtooth voice with a fast attack produces a
        /// non-silent signal; with the gate never set it stays silent.
        /// </summary>
        [Test]
        public void GatedSawtooth_ProducesAudibleOutput()
        {
            MOS6581 sid = new MOS6581(Base);
            sid.Reset();

            // Master volume = 15, voice 1 mid frequency, fast attack/decay, full sustain.
            sid.WriteByte(AddressOf(SidRegister.SIGVOL), 0x0F);
            sid.WriteByte(AddressOf(SidRegister.FREQ1HI), 0x20);
            sid.WriteByte(AddressOf(SidRegister.ATDCY1), 0x00); // fastest attack + decay
            sid.WriteByte(AddressOf(SidRegister.SUREL1), 0xF0); // full sustain
            sid.WriteByte(AddressOf(SidRegister.VCREG1), (byte)(SidVoiceControlBits.SAW | SidVoiceControlBits.GATE));

            float peak = RunVoiceAndPeak(sid, 40000);
            Assert.That(peak, Is.GreaterThan(0.1f), "gated voice should be audible");
        }

        /// <summary>
        /// With master volume 0 the output is silent even when a voice is gated.
        /// </summary>
        [Test]
        public void ZeroMasterVolume_IsSilent()
        {
            MOS6581 sid = new MOS6581(Base);
            sid.Reset();

            sid.WriteByte(AddressOf(SidRegister.SIGVOL), 0x00); // volume 0
            sid.WriteByte(AddressOf(SidRegister.FREQ1HI), 0x20);
            sid.WriteByte(AddressOf(SidRegister.ATDCY1), 0x00);
            sid.WriteByte(AddressOf(SidRegister.SUREL1), 0xF0);
            sid.WriteByte(AddressOf(SidRegister.VCREG1), (byte)(SidVoiceControlBits.SAW | SidVoiceControlBits.GATE));

            float peak = RunVoiceAndPeak(sid, 20000);
            Assert.That(peak, Is.EqualTo(0.0f));
        }

        /// <summary>
        /// An ungated voice stays at zero amplitude (envelope never opens).
        /// </summary>
        [Test]
        public void UngatedVoice_StaysSilent()
        {
            MOS6581 sid = new MOS6581(Base);
            sid.Reset();

            sid.WriteByte(AddressOf(SidRegister.SIGVOL), 0x0F);
            sid.WriteByte(AddressOf(SidRegister.FREQ1HI), 0x20);
            sid.WriteByte(AddressOf(SidRegister.VCREG1), (byte)SidVoiceControlBits.SAW); // waveform but no GATE

            float peak = RunVoiceAndPeak(sid, 20000);
            Assert.That(peak, Is.LessThan(Silence));
        }

        /// <summary>
        /// Changing the volume makes a sound with no voice playing, which is how programs play
        /// samples through $D418. The level then fades in about 10 ms: 10 uF into 1 kOhm.
        /// </summary>
        [Test]
        public void VolumeStep_IsHeardWithoutAVoice()
        {
            MOS6581 sid = new MOS6581(Base);
            sid.Reset();
            LetTheClickFade(sid);
            CapturingMixer mixer = new CapturingMixer();
            sid.RegisterWithSoundMixer(mixer);
            sid.WriteByte(AddressOf(SidRegister.SIGVOL), 0x0F);
            for (int i = 0; i < 20000; i++)
            {
                sid.Tick();
            }

            // The step comes about 18 samples late and rings for as long again (BandLimitedConverter).
            float start = mixer.Samples[60];
            Assert.That(start, Is.GreaterThan(0.3f));
            Assert.That(mixer.Samples[501] / start, Is.EqualTo(0.368f).Within(0.01f), "10 ms later");
        }

        /// <summary>
        /// Three full voices that start together with the volume stay inside the range of a sample.
        /// </summary>
        [Test]
        public void ThreeFullVoices_AndTheVolumeStep_AreNotCutOff()
        {
            MOS6581 sid = new MOS6581(Base);
            sid.Reset();
            for (int voice = 0; voice < 3; voice++)
            {
                uint first = Base + (uint)(voice * 7);
                sid.WriteByte(first + 1, 0x20);
                sid.WriteByte(first + 6, 0xF0);
                sid.WriteByte(first + 4, (byte)(SidVoiceControlBits.SAW | SidVoiceControlBits.GATE));
            }
            LetTheClickFade(sid);
            CapturingMixer mixer = new CapturingMixer();
            sid.RegisterWithSoundMixer(mixer);
            sid.WriteByte(AddressOf(SidRegister.SIGVOL), 0x0F);
            for (int i = 0; i < 100000; i++)
            {
                sid.Tick();
            }

            float peak = 0f;
            for (int i = 0; i < mixer.Samples.Count; i++)
            {
                peak = Math.Max(peak, Math.Abs(mixer.Samples[i]));
            }
            Assert.That(peak, Is.InRange(0.7f, 1f));
        }

        /// <summary>
        /// Each waveform selection produces audible output when gated.
        /// </summary>
        [TestCase(SidVoiceControlBits.TRI)]
        [TestCase(SidVoiceControlBits.SAW)]
        [TestCase(SidVoiceControlBits.PUL)]
        [TestCase(SidVoiceControlBits.NOI)]
        public void EachWaveform_ProducesOutput(SidVoiceControlBits waveform)
        {
            MOS6581 sid = new MOS6581(Base);
            sid.Reset();

            sid.WriteByte(AddressOf(SidRegister.SIGVOL), 0x0F);
            sid.WriteByte(AddressOf(SidRegister.FREQ1HI), 0x20);
            sid.WriteByte(AddressOf(SidRegister.PW1HI), 0x08);  // 50% pulse width for the pulse case
            sid.WriteByte(AddressOf(SidRegister.ATDCY1), 0x00);
            sid.WriteByte(AddressOf(SidRegister.SUREL1), 0xF0);
            sid.WriteByte(AddressOf(SidRegister.VCREG1), (byte)(waveform | SidVoiceControlBits.GATE));

            float peak = RunVoiceAndPeak(sid, 60000);
            Assert.That(peak, Is.GreaterThan(0.1f), $"{waveform} should be audible");
        }

        // ── One clock at a time, read back through $D41B and $D41C ──

        /// <summary>
        /// $D41C shows the envelope of voice 3, which rises one step per rate period. The data
        /// sheet's 2, 8 and 100 ms attack settings are 9, 32 and 392 clocks a step.
        /// </summary>
        [TestCase(0x00, 9)]
        [TestCase(0x10, 32)]
        [TestCase(0x80, 392)]
        public void Envelope_Attack_TakesOnePeriodPerStep(int attackDecay, int period)
        {
            MOS6581 sid = new MOS6581(Base);
            sid.WriteByte(AddressOf(SidRegister.ATDCY3), (byte)attackDecay);
            sid.WriteByte(AddressOf(SidRegister.VCREG3), (byte)SidVoiceControlBits.GATE);

            ClocksUntilLevel(sid, 1, 2 * period + 10);
            Assert.That(ClocksUntilLevel(sid, 255, 255 * period), Is.EqualTo(254 * period));
        }

        /// <summary>
        /// The rate counter is never restarted: a period set below its value is met only after the
        /// counter has run through all its 32767 values.
        /// </summary>
        [Test]
        public void Envelope_ShorterRateThanTheCount_WaitsForTheCounterToWrap()
        {
            MOS6581 sid = new MOS6581(Base);
            sid.WriteByte(AddressOf(SidRegister.ATDCY3), 0xF0);   // 31251 clocks a step
            sid.WriteByte(AddressOf(SidRegister.VCREG3), (byte)SidVoiceControlBits.GATE);
            for (int i = 0; i < 1000; i++)
            {
                sid.Tick();
            }
            sid.WriteByte(AddressOf(SidRegister.ATDCY3), 0x00);   // 9 clocks a step

            int clocks = ClocksUntilLevel(sid, 1, 40000);
            Assert.That(clocks, Is.InRange(32767 - 1000, 32767 - 1000 + 20));
        }

        /// <summary>
        /// A sustain level raised while a note is held does not raise the envelope: it falls to zero.
        /// </summary>
        [Test]
        public void Envelope_SustainRaisedWhileHeld_FallsToZero()
        {
            MOS6581 sid = new MOS6581(Base);
            sid.WriteByte(AddressOf(SidRegister.SUREL3), 0x40);
            sid.WriteByte(AddressOf(SidRegister.VCREG3), (byte)SidVoiceControlBits.GATE);
            ClocksUntilLevel(sid, 0xFF, 5000);
            ClocksUntilLevel(sid, 0x44, 20000);
            sid.WriteByte(AddressOf(SidRegister.SUREL3), 0x80);
            ClocksUntilLevel(sid, 0x00, 20000);
        }

        /// <summary>
        /// $D41B shows the top eight bits of voice 3's waveform.
        /// </summary>
        [Test]
        public void Oscillator3_Sawtooth_ShowsThePhase()
        {
            MOS6581 sid = new MOS6581(Base);
            sid.WriteByte(AddressOf(SidRegister.FREQ3HI), 0x10);  // $1000 a clock: one step of $D41B in 16 clocks
            sid.WriteByte(AddressOf(SidRegister.VCREG3), (byte)SidVoiceControlBits.TEST);    // phase to zero
            sid.WriteByte(AddressOf(SidRegister.VCREG3), (byte)SidVoiceControlBits.SAW);
            for (int clock = 1; clock <= 4096; clock++)
            {
                sid.Tick();
                Assert.That(sid.ReadByte(AddressOf(SidRegister.OSC3)), Is.EqualTo((byte)(clock >> 4)), $"clock {clock}");
            }
        }

        /// <summary>
        /// Triangle and sawtooth together never raise the top bit on a 6581. Programs tell the two
        /// models of the chip apart by it (detect-1-old of the C64 test collection).
        /// </summary>
        [Test]
        public void Oscillator3_TriangleWithSawtooth_NeverRaisesTheTopBit()
        {
            MOS6581 sid = new MOS6581(Base);
            sid.WriteByte(AddressOf(SidRegister.FREQ3HI), 0x02);
            sid.WriteByte(AddressOf(SidRegister.VCREG3), (byte)(SidVoiceControlBits.TRI | SidVoiceControlBits.SAW));
            byte seen = 0;
            for (int i = 0; i < 40000; i++)
            {
                sid.Tick();
                seen |= sid.ReadByte(AddressOf(SidRegister.OSC3));
            }
            Assert.That(seen, Is.LessThan(0x80).And.GreaterThan(0));
        }

        /// <summary>
        /// Ring modulation turns the triangle over when the top bits of the voice and of its source are the same
        /// (the ringmod notes of the C64 test collection): $FF with both at zero.
        /// </summary>
        [Test]
        public void Oscillator3_RingModulation_BothTopBitsLow_TurnsTheTriangleOver()
        {
            MOS6581 sid = new MOS6581(Base);
            sid.WriteByte(AddressOf(SidRegister.VCREG2), (byte)SidVoiceControlBits.TEST);
            sid.WriteByte(AddressOf(SidRegister.VCREG3), (byte)SidVoiceControlBits.TEST);
            sid.WriteByte(AddressOf(SidRegister.VCREG3), (byte)SidVoiceControlBits.TRI);
            sid.Tick();
            Assert.That(sid.ReadByte(AddressOf(SidRegister.OSC3)), Is.EqualTo(0x00));
            sid.WriteByte(AddressOf(SidRegister.VCREG3), (byte)(SidVoiceControlBits.TRI | SidVoiceControlBits.RINGMOD));
            sid.Tick();
            Assert.That(sid.ReadByte(AddressOf(SidRegister.OSC3)), Is.EqualTo(0xFF));
        }

        /// <summary>
        /// Hard synchronization starts voice 3 again when the top bit of voice 2 rises, but not when voice 2 is
        /// itself started again by voice 1 in that clock.
        /// </summary>
        /// <param name="sourceIsSynchronized">
        /// Whether voice 2 has its synchronization bit set.
        /// </param>
        /// <param name="expected">
        /// What $D41B shows in that clock.
        /// </param>
        [TestCase(false, 0x00)]
        [TestCase(true, 0x10)]
        public void HardSync_IsLostWhenTheSourceStartsAgainToo(bool sourceIsSynchronized, int expected)
        {
            MOS6581 sid = new MOS6581(Base);
            sid.WriteByte(AddressOf(SidRegister.FREQ1HI), 0x80);      // the top bit rises in clock 256
            sid.WriteByte(AddressOf(SidRegister.FREQ2HI), 0x80);
            sid.WriteByte(AddressOf(SidRegister.FREQ3HI), 0x10);
            sid.WriteByte(AddressOf(SidRegister.VCREG1), (byte)SidVoiceControlBits.TEST);
            sid.WriteByte(AddressOf(SidRegister.VCREG2), (byte)SidVoiceControlBits.TEST);
            sid.WriteByte(AddressOf(SidRegister.VCREG3), (byte)SidVoiceControlBits.TEST);
            sid.WriteByte(AddressOf(SidRegister.VCREG1), 0);
            sid.WriteByte(AddressOf(SidRegister.VCREG2), (byte)(sourceIsSynchronized ? SidVoiceControlBits.SYNC : 0));
            sid.WriteByte(AddressOf(SidRegister.VCREG3), (byte)(SidVoiceControlBits.SAW | SidVoiceControlBits.SYNC));
            for (int clock = 1; clock <= 256; clock++)
            {
                sid.Tick();
            }
            Assert.That(sid.ReadByte(AddressOf(SidRegister.OSC3)), Is.EqualTo((byte)expected));
        }

        /// <summary>
        /// The pulse compare is heard one clock later: with a width of $010 and one step of the compare in a clock,
        /// the output goes high in clock 17. The test bit holds it high.
        /// </summary>
        [Test]
        public void Oscillator3_Pulse_FollowsTheCompareOneClockLater()
        {
            MOS6581 sid = new MOS6581(Base);
            sid.WriteByte(AddressOf(SidRegister.FREQ3HI), 0x10);
            sid.WriteByte(AddressOf(SidRegister.PW3LO), 0x10);
            sid.WriteByte(AddressOf(SidRegister.VCREG3), (byte)(SidVoiceControlBits.TEST | SidVoiceControlBits.PUL));
            sid.Tick();
            sid.WriteByte(AddressOf(SidRegister.VCREG3), (byte)SidVoiceControlBits.PUL);
            for (int clock = 1; clock <= 32; clock++)
            {
                sid.Tick();
                bool high = clock == 1 || clock >= 17;
                Assert.That(sid.ReadByte(AddressOf(SidRegister.OSC3)), Is.EqualTo((byte)(high ? 0xFF : 0)), $"clock {clock}");
            }
        }

        /// <summary>
        /// The noise register moves on while another waveform is selected.
        /// </summary>
        [Test]
        public void Noise_RunsWhileNotSelected()
        {
            MOS6581 sid = new MOS6581(Base);
            sid.WriteByte(AddressOf(SidRegister.FREQ3HI), 0x80);
            sid.WriteByte(AddressOf(SidRegister.VCREG3), (byte)SidVoiceControlBits.NOI);
            sid.Tick();
            byte first = sid.ReadByte(AddressOf(SidRegister.OSC3));
            sid.WriteByte(AddressOf(SidRegister.VCREG3), (byte)SidVoiceControlBits.SAW);
            for (int i = 0; i < 32 * 40; i++)   // the noise register shifts every 32 clocks
            {
                sid.Tick();
            }
            sid.WriteByte(AddressOf(SidRegister.VCREG3), (byte)SidVoiceControlBits.NOI);
            Assert.That(sid.ReadByte(AddressOf(SidRegister.OSC3)), Is.Not.EqualTo(first));
        }

        /// <summary>
        /// Noise joined with triangle wipes bits of the noise register, but only when triangle is
        /// still selected as the test bit lets go. The values are those of real 6581 chips, from
        /// the noise_writeback_check programs of the C64 test collection.
        /// </summary>
        [TestCase(SidVoiceControlBits.TRI, SidVoiceControlBits.TRI, 0x6C)]
        [TestCase(SidVoiceControlBits.TRI, SidVoiceControlBits.SAW, 0xFE)]
        [TestCase(SidVoiceControlBits.TRI, (SidVoiceControlBits)0, 0xFE)]
        [TestCase(SidVoiceControlBits.PUL, SidVoiceControlBits.PUL, 0xFE)]
        [TestCase(SidVoiceControlBits.PUL | SidVoiceControlBits.TRI, SidVoiceControlBits.PUL, 0xFC)]
        [TestCase(SidVoiceControlBits.PUL | SidVoiceControlBits.SAW, SidVoiceControlBits.PUL, 0xFC)]
        [TestCase(SidVoiceControlBits.PUL | SidVoiceControlBits.TRI | SidVoiceControlBits.SAW, SidVoiceControlBits.PUL, 0xFC)]
        [TestCase(SidVoiceControlBits.PUL | SidVoiceControlBits.TRI, SidVoiceControlBits.PUL | SidVoiceControlBits.SAW, 0xFC)]
        public void Noise_JoinedWaveforms_WipeTheNoiseRegister(SidVoiceControlBits before, SidVoiceControlBits after, int expected)
        {
            MOS6581 sid = new MOS6581(Base);
            sid.WriteByte(AddressOf(SidRegister.VCREG3), (byte)(SidVoiceControlBits.NOI | SidVoiceControlBits.TEST));
            for (int i = 0; i < 210000; i++)    // the noise register fills with ones
            {
                sid.Tick();
            }
            byte[] steps =
            {
                (byte)(SidVoiceControlBits.NOI | SidVoiceControlBits.TEST | before),
                (byte)(SidVoiceControlBits.NOI | after),
                (byte)(SidVoiceControlBits.NOI | SidVoiceControlBits.TEST),
                (byte)SidVoiceControlBits.NOI
            };
            for (int i = 0; i < steps.Length; i++)
            {
                sid.WriteByte(AddressOf(SidRegister.VCREG3), steps[i]);
                for (int clock = 0; clock < 6; clock++)
                {
                    sid.Tick();
                }
            }
            Assert.That(sid.ReadByte(AddressOf(SidRegister.OSC3)), Is.EqualTo((byte)expected));
        }

        /// <summary>
        /// A waveform joined with noise pulls the noise register low while the voice runs, pulse
        /// alone too: it does so in each shift of the register. The clocks between the steps and the values are those of the wf12nsr program
        /// of the C64 test collection, taken from a real 6581; they are the same for all seven.
        /// </summary>
        /// <param name="joined">
        /// The waveforms joined with noise.
        /// </param>
        [Test]
        public void Noise_JoinedWhileTheVoiceRuns_IsPulledLow([Range(0x10, 0x70, 0x10)] int joined)
        {
            MOS6581 sid = new MOS6581(Base);
            sid.WriteByte(AddressOf(SidRegister.VCREG3), (byte)(SidVoiceControlBits.NOI | SidVoiceControlBits.TEST));
            for (int i = 0; i < 210000; i++)    // the noise register fills with ones
            {
                sid.Tick();
            }
            sid.WriteByte(AddressOf(SidRegister.FREQ3LO), 0xFF);
            sid.WriteByte(AddressOf(SidRegister.FREQ3HI), 0xFF);

            sid.WriteByte(AddressOf(SidRegister.VCREG3), (byte)((int)SidVoiceControlBits.NOI | joined));
            Run(sid, 33);
            sid.WriteByte(AddressOf(SidRegister.VCREG3), (byte)((int)(SidVoiceControlBits.NOI | SidVoiceControlBits.TEST) | joined));
            Run(sid, 29);
            sid.WriteByte(AddressOf(SidRegister.VCREG3), (byte)SidVoiceControlBits.NOI);
            Run(sid, 4);
            byte[] expected = { 0x48, 0x00, 0x90, 0x00, 0x00, 0x21, 0x00, 0x02, 0x00, 0x41, 0x04 };
            byte[] seen = new byte[expected.Length];
            for (int i = 0; i < seen.Length; i++)
            {
                seen[i] = sid.ReadByte(AddressOf(SidRegister.OSC3));
                Run(sid, 16);   // one step of the noise register at this frequency
            }
            Assert.That(seen, Is.EqualTo(expected));
        }

        /// <summary>
        /// A sample is the mean over its clocks, so a pulse edge inside it gives a value between
        /// the two levels. Without that, high tones fold back into the audible range.
        /// </summary>
        [Test]
        public void Sample_WithAnEdgeInside_LiesBetweenTheTwoLevels()
        {
            MOS6581 sid = new MOS6581(Base);
            CapturingMixer mixer = new CapturingMixer();
            sid.RegisterWithSoundMixer(mixer);
            sid.WriteByte(AddressOf(SidRegister.SIGVOL), 0x0F);
            sid.WriteByte(AddressOf(SidRegister.FREQ1HI), 0xF0);
            sid.WriteByte(AddressOf(SidRegister.PW1HI), 0x08);
            sid.WriteByte(AddressOf(SidRegister.SUREL1), 0xF0);
            sid.WriteByte(AddressOf(SidRegister.VCREG1), (byte)(SidVoiceControlBits.PUL | SidVoiceControlBits.GATE));
            LetTheClickFade(sid);
            mixer.Samples.Clear();
            for (int i = 0; i < 40000; i++)
            {
                sid.Tick();
            }

            float high = 0f;
            for (int i = 1000; i < mixer.Samples.Count; i++)
            {
                high = Math.Max(high, mixer.Samples[i]);
            }
            int between = 0;
            for (int i = 1000; i < mixer.Samples.Count; i++)
            {
                if (Math.Abs(mixer.Samples[i]) < high * 0.9f)
                {
                    between++;
                }
            }
            // An edge every 136.5 clocks and a sample every 22.3: about one sample in six holds one.
            Assert.That(between, Is.GreaterThan((mixer.Samples.Count - 1000) / 10));
        }

        /// <summary>
        /// A sawtooth has overtones far above what a sample can hold. They must be taken out before the
        /// samples are made: otherwise they come back as tones the chip never played. All sound up to
        /// 18 kHz that is not on an overtone of the note must stay 60 dB below the note.
        /// </summary>
        /// <remarks>
        /// The two notes last a whole number of clocks (1024 and 512). The chip steps once a clock, so any
        /// other note has faint tones of its own beside the overtones, on a real chip too.
        /// </remarks>
        /// <param name="frequency">
        /// The high byte of the voice's frequency: 962 Hz and 1924 Hz.
        /// </param>
        [TestCase(0x40)]
        [TestCase(0x80)]
        public void HighNote_BringsNoToneTheChipDoesNotPlay(int frequency)
        {
            const int Rate = 44100;
            const int Count = 4096;
            const double PalClock = 985248;
            MOS6581 sid = new MOS6581(Base);
            sid.WriteByte(AddressOf(SidRegister.SIGVOL), 0x0F);
            sid.WriteByte(AddressOf(SidRegister.FREQ1HI), (byte)frequency);
            sid.WriteByte(AddressOf(SidRegister.SUREL1), 0xF0);
            sid.WriteByte(AddressOf(SidRegister.VCREG1), (byte)(SidVoiceControlBits.SAW | SidVoiceControlBits.GATE));
            LetTheClickFade(sid);
            CapturingMixer mixer = new CapturingMixer();
            sid.RegisterWithSoundMixer(mixer);
            Run(sid, 100000);

            // The strength at each step of 10.8 Hz, seen through a window that hides a tone from the steps
            // more than four away from it (Blackman-Harris, 92 dB).
            double note = (frequency << 8) * PalClock / 16777216 * Count / Rate;
            double played = 0;
            double foreign = 0;
            for (int step = 5; step < 18000 * Count / Rate; step++)
            {
                double real = 0;
                double imaginary = 0;
                for (int i = 0; i < Count; i++)
                {
                    double turn = 2 * Math.PI * i / Count;
                    double window = 0.35875 - (0.48829 * Math.Cos(turn)) + (0.14128 * Math.Cos(2 * turn)) - (0.01168 * Math.Cos(3 * turn));
                    real += mixer.Samples[i] * window * Math.Cos(step * turn);
                    imaginary += mixer.Samples[i] * window * Math.Sin(step * turn);
                }
                double power = (real * real) + (imaginary * imaginary);
                if (Math.Abs(step - (Math.Round(step / note) * note)) < 5)
                {
                    played += power;
                }
                else
                {
                    foreign += power;
                }
            }
            Assert.That(10 * Math.Log10(foreign / played), Is.LessThan(-60));
        }

        /// <summary>
        /// Bit 7 of the volume register silences voice 3, but not when it goes through the filter.
        /// </summary>
        [TestCase(0x00, 0x8F, false)]
        [TestCase(0x00, 0x0F, true)]
        [TestCase(0x04, 0x9F, true)]
        public void Voice3Off_SilencesOnlyTheDirectPath(int filter, int volume, bool heard)
        {
            MOS6581 sid = new MOS6581(Base);
            sid.WriteByte(AddressOf(SidRegister.FCHI), 0x80);
            sid.WriteByte(AddressOf(SidRegister.RESFILT), (byte)filter);
            sid.WriteByte(AddressOf(SidRegister.SIGVOL), (byte)volume);
            sid.WriteByte(AddressOf(SidRegister.FREQ3HI), 0x08);
            sid.WriteByte(AddressOf(SidRegister.SUREL3), 0xF0);
            sid.WriteByte(AddressOf(SidRegister.VCREG3), (byte)(SidVoiceControlBits.SAW | SidVoiceControlBits.GATE));
            Assert.That(RunVoiceAndPeak(sid, 40000) > Silence, Is.EqualTo(heard));
        }

        // ── Render (pull path) ──

        /// <summary>
        /// Render fills an interleaved stereo buffer and reports the frame count.
        /// </summary>
        [Test]
        public void Render_FillsStereoBuffer()
        {
            MOS6581 sid = new MOS6581(Base);
            sid.Reset();
            sid.WriteByte(AddressOf(SidRegister.SIGVOL), 0x0F);
            sid.WriteByte(AddressOf(SidRegister.FREQ1HI), 0x20);
            sid.WriteByte(AddressOf(SidRegister.SUREL1), 0xF0);
            sid.WriteByte(AddressOf(SidRegister.VCREG1), (byte)(SidVoiceControlBits.SAW | SidVoiceControlBits.GATE));

            float[] buffer = new float[256];
            int frames = sid.Render(buffer, 0, 128);
            Assert.That(frames, Is.EqualTo(128), "renders the requested frame count");
        }

        /// <summary>
        /// A muted chip renders nothing.
        /// </summary>
        [Test]
        public void Render_MutedReturnsZero()
        {
            MOS6581 sid = new MOS6581(Base);
            sid.Reset();
            sid.SoundState.Muted = true;
            float[] buffer = new float[16];
            Assert.That(sid.Render(buffer, 0, 8), Is.EqualTo(0));
        }

        // ── Sample rate / clock ──

        /// <summary>
        /// Setting the sample rate and CPU clock does not throw and is retained.
        /// </summary>
        [Test]
        public void SampleRateAndClock_Configurable()
        {
            MOS6581 sid = new MOS6581(Base);
            sid.SetSampleRate(48000);
            sid.CpuClockSpeed = 1022727.0f; // NTSC
            Assert.That(sid.CpuClockSpeed, Is.EqualTo(1022727.0f));
        }

        // ── Reset ──

        /// <summary>
        /// Reset clears the register file and silences any running voice.
        /// </summary>
        [Test]
        public void Reset_SilencesAndClears()
        {
            MOS6581 sid = new MOS6581(Base);
            sid.Reset();
            sid.WriteByte(AddressOf(SidRegister.SIGVOL), 0x0F);
            sid.WriteByte(AddressOf(SidRegister.VCREG1), (byte)(SidVoiceControlBits.SAW | SidVoiceControlBits.GATE));

            sid.Reset();
            Assert.That(sid.ReadByte(AddressOf(SidRegister.SIGVOL)), Is.EqualTo(0x00), "registers cleared");

            float peak = RunVoiceAndPeak(sid, 5000);
            Assert.That(peak, Is.EqualTo(0.0f), "no audio after reset (registers cleared)");
        }

        private static uint AddressOf(SidRegister register) => Base + (uint)register;

        // Setting the volume is a click by itself, which fades in about 10 ms. After this many clocks
        // (0.2 s) nothing of it is left.
        private static void LetTheClickFade(MOS6581 sid)
        {
            for (int i = 0; i < 200000; i++)
            {
                sid.Tick();
            }
        }

        // Let the click of the volume fade, run the voices for a number of ticks and return the
        // loudest sample of that time.
        private static float RunVoiceAndPeak(MOS6581 sid, int ticks)
        {
            LetTheClickFade(sid);
            float peak = 0f;
            CapturingMixer mixer = new CapturingMixer();
            sid.RegisterWithSoundMixer(mixer);
            for (int i = 0; i < ticks; i++)
            {
                sid.Tick();
            }
            for (int i = 0; i < mixer.Samples.Count; i++)
            {
                float magnitude = Math.Abs(mixer.Samples[i]);
                if (magnitude > peak)
                {
                    peak = magnitude;
                }
            }
            return peak;
        }

        // Runs voice 3 until $D41C shows a level, and returns the clocks that took.
        private static int ClocksUntilLevel(MOS6581 sid, byte level, int limit)
        {
            for (int clocks = 1; clocks <= limit; clocks++)
            {
                sid.Tick();
                if (sid.ReadByte(AddressOf(SidRegister.ENV3)) == level)
                {
                    return clocks;
                }
            }
            Assert.Fail($"level {level} not reached in {limit} clocks");
            return 0;
        }

        private static void Run(MOS6581 sid, int clocks)
        {
            for (int i = 0; i < clocks; i++)
            {
                sid.Tick();
            }
        }

        // A minimal mixer that captures every pushed sample.
        private sealed class CapturingMixer : ISoundMixer
        {
            public System.Collections.Generic.List<float> Samples { get; } = new System.Collections.Generic.List<float>();

            public int SampleRate => 44100;

            public void PushSample(ISoundChip chip, float sample) => Samples.Add(sample);

            public void Render(float[] outputBuffer, int offset, int frameCount)
            {
            }
        }
    }
}
