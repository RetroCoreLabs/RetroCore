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

        private static uint Reg(SidRegister r) => Base + (uint)r;

        // Drive a gated, full-volume voice 1 sawtooth for a number of ticks and
        // return the peak absolute sample the engine produced.
        private static float RunVoiceAndPeak(MOS6581 sid, int ticks)
        {
            float peak = 0f;
            CapturingMixer mixer = new CapturingMixer();
            sid.RegisterWithSoundMixer(mixer);
            for (int i = 0; i < ticks; i++)
            {
                sid.Tick();
            }
            for (int i = 0; i < mixer.Samples.Count; i++)
            {
                float a = Math.Abs(mixer.Samples[i]);
                if (a > peak) peak = a;
            }
            return peak;
        }

        // ── Register file ──

        /// <summary>Registers round-trip through the bus interface.</summary>
        [Test]
        public void Registers_RoundTrip()
        {
            MOS6581 sid = new MOS6581(Base);
            sid.Reset();
            sid.WriteByte(Reg(SidRegister.FREQ1LO), 0x34);
            sid.WriteByte(Reg(SidRegister.FREQ1HI), 0x12);
            Assert.That(sid.ReadByte(Reg(SidRegister.FREQ1LO)), Is.EqualTo(0x34));
            Assert.That(sid.ReadByte(Reg(SidRegister.FREQ1HI)), Is.EqualTo(0x12));
        }

        /// <summary>The SID decodes only 5 address lines — registers mirror every 32 bytes.</summary>
        [Test]
        public void Registers_MirrorEvery32Bytes()
        {
            MOS6581 sid = new MOS6581(Base);
            sid.Reset();
            sid.WriteByte(Base + 0x00, 0xAB);
            Assert.That(sid.ReadByte(Base + 0x20), Is.EqualTo(0xAB), "offset 0x20 mirrors offset 0x00");
            Assert.That(sid.ReadByte(Base + 0x40), Is.EqualTo(0xAB), "offset 0x40 mirrors offset 0x00");
        }

        /// <summary>PeekByte returns the register without side effects.</summary>
        [Test]
        public void PeekByte_MatchesRead()
        {
            MOS6581 sid = new MOS6581(Base);
            sid.Reset();
            sid.WriteByte(Reg(SidRegister.SIGVOL), 0x0F);
            Assert.That(sid.PeekByte(Reg(SidRegister.SIGVOL)), Is.EqualTo(sid.ReadByte(Reg(SidRegister.SIGVOL))));
        }

        /// <summary>The chip maps a 32-byte window from its base address.</summary>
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
            sid.WriteByte(Reg(SidRegister.SIGVOL), 0x0F);
            sid.WriteByte(Reg(SidRegister.FREQ1HI), 0x20);
            sid.WriteByte(Reg(SidRegister.ATDCY1), 0x00); // fastest attack + decay
            sid.WriteByte(Reg(SidRegister.SUREL1), 0xF0); // full sustain
            sid.WriteByte(Reg(SidRegister.VCREG1), (byte)(VoiceControlBits.SAW | VoiceControlBits.GATE));

            float peak = RunVoiceAndPeak(sid, 40000);
            Assert.That(peak, Is.GreaterThan(0.0f), "gated voice should be audible");
        }

        /// <summary>With master volume 0 the output is silent even when a voice is gated.</summary>
        [Test]
        public void ZeroMasterVolume_IsSilent()
        {
            MOS6581 sid = new MOS6581(Base);
            sid.Reset();

            sid.WriteByte(Reg(SidRegister.SIGVOL), 0x00); // volume 0
            sid.WriteByte(Reg(SidRegister.FREQ1HI), 0x20);
            sid.WriteByte(Reg(SidRegister.ATDCY1), 0x00);
            sid.WriteByte(Reg(SidRegister.SUREL1), 0xF0);
            sid.WriteByte(Reg(SidRegister.VCREG1), (byte)(VoiceControlBits.SAW | VoiceControlBits.GATE));

            float peak = RunVoiceAndPeak(sid, 20000);
            Assert.That(peak, Is.EqualTo(0.0f));
        }

        /// <summary>An ungated voice stays at zero amplitude (envelope never opens).</summary>
        [Test]
        public void UngatedVoice_StaysSilent()
        {
            MOS6581 sid = new MOS6581(Base);
            sid.Reset();

            sid.WriteByte(Reg(SidRegister.SIGVOL), 0x0F);
            sid.WriteByte(Reg(SidRegister.FREQ1HI), 0x20);
            sid.WriteByte(Reg(SidRegister.VCREG1), (byte)VoiceControlBits.SAW); // waveform but no GATE

            float peak = RunVoiceAndPeak(sid, 20000);
            Assert.That(peak, Is.EqualTo(0.0f));
        }

        /// <summary>Each waveform selection produces audible output when gated.</summary>
        [TestCase(VoiceControlBits.TRI)]
        [TestCase(VoiceControlBits.SAW)]
        [TestCase(VoiceControlBits.PUL)]
        [TestCase(VoiceControlBits.NOI)]
        public void EachWaveform_ProducesOutput(VoiceControlBits waveform)
        {
            MOS6581 sid = new MOS6581(Base);
            sid.Reset();

            sid.WriteByte(Reg(SidRegister.SIGVOL), 0x0F);
            sid.WriteByte(Reg(SidRegister.FREQ1HI), 0x20);
            sid.WriteByte(Reg(SidRegister.PW1HI), 0x08);  // 50% pulse width for the pulse case
            sid.WriteByte(Reg(SidRegister.ATDCY1), 0x00);
            sid.WriteByte(Reg(SidRegister.SUREL1), 0xF0);
            sid.WriteByte(Reg(SidRegister.VCREG1), (byte)(waveform | VoiceControlBits.GATE));

            float peak = RunVoiceAndPeak(sid, 60000);
            Assert.That(peak, Is.GreaterThan(0.0f), $"{waveform} should be audible");
        }

        // ── Render (pull path) ──

        /// <summary>Render fills an interleaved stereo buffer and reports the frame count.</summary>
        [Test]
        public void Render_FillsStereoBuffer()
        {
            MOS6581 sid = new MOS6581(Base);
            sid.Reset();
            sid.WriteByte(Reg(SidRegister.SIGVOL), 0x0F);
            sid.WriteByte(Reg(SidRegister.FREQ1HI), 0x20);
            sid.WriteByte(Reg(SidRegister.SUREL1), 0xF0);
            sid.WriteByte(Reg(SidRegister.VCREG1), (byte)(VoiceControlBits.SAW | VoiceControlBits.GATE));

            float[] buffer = new float[256];
            int frames = sid.Render(buffer, 0, 128);
            Assert.That(frames, Is.EqualTo(128), "renders the requested frame count");
        }

        /// <summary>A muted chip renders nothing.</summary>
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

        /// <summary>Setting the sample rate and CPU clock does not throw and is retained.</summary>
        [Test]
        public void SampleRateAndClock_Configurable()
        {
            MOS6581 sid = new MOS6581(Base);
            sid.SetSampleRate(48000);
            sid.CpuClockSpeed = 1022727.0f; // NTSC
            Assert.That(sid.CpuClockSpeed, Is.EqualTo(1022727.0f));
        }

        // ── Reset ──

        /// <summary>Reset clears the register file and silences any running voice.</summary>
        [Test]
        public void Reset_SilencesAndClears()
        {
            MOS6581 sid = new MOS6581(Base);
            sid.Reset();
            sid.WriteByte(Reg(SidRegister.SIGVOL), 0x0F);
            sid.WriteByte(Reg(SidRegister.VCREG1), (byte)(VoiceControlBits.SAW | VoiceControlBits.GATE));

            sid.Reset();
            Assert.That(sid.ReadByte(Reg(SidRegister.SIGVOL)), Is.EqualTo(0x00), "registers cleared");

            float peak = RunVoiceAndPeak(sid, 5000);
            Assert.That(peak, Is.EqualTo(0.0f), "no audio after reset (registers cleared)");
        }

        // A minimal mixer that captures every pushed sample.
        private sealed class CapturingMixer : ISoundMixer
        {
            public System.Collections.Generic.List<float> Samples { get; } = new System.Collections.Generic.List<float>();

            public int SampleRate => 44100;

            public void PushSample(ISoundChip chip, float sample) => Samples.Add(sample);

            public void Render(float[] outputBuffer, int offset, int frameCount) { }
        }
    }
}
