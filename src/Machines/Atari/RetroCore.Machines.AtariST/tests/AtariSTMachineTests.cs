//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// Lifecycle + wiring tests for the Atari ST machine. A real boot test
    /// requires a TOS ROM image; these run without one and verify the chip
    /// graph wires up cleanly and the public surface behaves as documented.
    /// </summary>
    [TestFixture]
    public class AtariSTMachineTests
    {
        [Test]
        [TestCase("520", 512u * 1024u)]
        [TestCase("1040", 1024u * 1024u)]
        [TestCase("MEGA2", 2u * 1024u * 1024u)]
        [TestCase("MEGA4", 4u * 1024u * 1024u)]
        [TestCase("garbage", 1024u * 1024u)]   // unknown id falls back to 1 MB
        public void Construct_WithConfigId_AssignsExpectedRamSize(string configId, uint expectedRamBytes)
        {
            AtariSTMachine machine = new AtariSTMachine(configId);
            Assert.That(machine.RamBytes, Is.EqualTo(expectedRamBytes));
        }

        [Test]
        public void Construct_DefaultCtor_Uses1MBConfiguration()
        {
            AtariSTMachine machine = new AtariSTMachine();
            Assert.That(machine.ConfigId, Is.EqualTo("1040"));
            Assert.That(machine.RamBytes, Is.EqualTo(1024u * 1024u));
        }

        [Test]
        public void Construct_AllChipsExposed()
        {
            AtariSTMachine machine = new AtariSTMachine();
            Assert.That(machine.Cpu68000, Is.Not.Null);
            Assert.That(machine.Shifter, Is.Not.Null);
            Assert.That(machine.MFP, Is.Not.Null);
            Assert.That(machine.KeyboardAcia, Is.Not.Null);
            Assert.That(machine.MidiAcia, Is.Not.Null);
            Assert.That(machine.PSG, Is.Not.Null);
            Assert.That(machine.FDC, Is.Not.Null);
            Assert.That(machine.DMA, Is.Not.Null);
            Assert.That(machine.IKBD, Is.Not.Null);
        }

        [Test]
        public void LoadTosRom_WithUnsupportedSize_ReturnsFalse()
        {
            AtariSTMachine machine = new AtariSTMachine();
            byte[] junk = new byte[1024];
            Assert.That(machine.LoadTosRom(junk), Is.False);
        }

        [Test]
        public void LoadTosRom_With192KB_AcceptsAsTos1()
        {
            AtariSTMachine machine = new AtariSTMachine();
            byte[] rom = new byte[192 * 1024];
            // Reset vector at $0 / $4 — non-zero so we can assert the overlay was installed.
            rom[0] = 0x00; rom[1] = 0xFC; rom[2] = 0x00; rom[3] = 0x00;   // SSP = $00FC0000
            rom[4] = 0x00; rom[5] = 0xFC; rom[6] = 0x00; rom[7] = 0x30;   // PC = $00FC0030
            Assert.That(machine.LoadTosRom(rom), Is.True);
        }

        [Test]
        public void LoadTosRom_With256KB_AcceptsAsTos2()
        {
            AtariSTMachine machine = new AtariSTMachine();
            byte[] rom = new byte[256 * 1024];
            Assert.That(machine.LoadTosRom(rom), Is.True);
        }

        [Test]
        public void Reset_DoesNotThrow_WithoutTosRom()
        {
            AtariSTMachine machine = new AtariSTMachine();
            Assert.DoesNotThrow(() => machine.Reset());
        }

        // ── Pointer input — host mouse forwards to the IKBD (accumulate-and-report) ──

        // ── Audio — end-to-end live path (PSG Tick → mixer → Render) ────────

        [Test]
        public void Machine_ImplementsAudio()
        {
            AtariSTMachine machine = new AtariSTMachine();
            Assert.That(machine, Is.InstanceOf<IAudioMachine>(), "the ST advertises audio");
            Assert.That(machine.Mixer, Is.Not.Null, "a sound mixer is wired");
        }

        [Test]
        public void Psg_LiveTickPath_FeedsMixer_ProducesSquareWave()
        {
            AtariSTMachine machine = new AtariSTMachine();
            global::RetroCore.Chips.GeneralInstruments.YM2149.YM2149 psg = machine.PSG;

            // Program a ~500 Hz tone on channel A: TP=250 → f = 2_000_000/(16·250).
            void Write(byte reg, byte val)
            {
                psg.WriteByte(0xFF8800, reg);   // address latch
                psg.WriteByte(0xFF8802, val);   // data
            }
            Write(0, 250 & 0xFF);
            Write(1, (250 >> 8) & 0x0F);
            Write(7, 0x3E);    // enable tone A only (tone B/C + all noise disabled)
            Write(8, 0x0F);    // channel A full fixed volume

            // Drive the LIVE path: the scheduler ticks the PSG at its 2 MHz clock;
            // every clock/sampleRate ticks it pushes one mono sample into the mixer
            // ring buffer (NOT via Render — the SoundMixer reads the ring buffer the
            // host audio callback later pulls through Mixer.Render). Tick enough to
            // fill ~6000 samples, then read back 5120 frames in 512-frame chunks.
            const double ticksPerSample = 2_000_000.0 / 44100.0;
            int ticks = (int)(6000 * ticksPerSample);
            for (int i = 0; i < ticks; i++) psg.Tick();

            int risingEdges = 0;
            bool wasHigh = false;
            bool anyNonZero = false;
            bool anyZero = false;

            float[] buf = new float[512 * 2];
            for (int chunk = 0; chunk < 10; chunk++)   // 5120 frames ≈ 0.116 s
            {
                machine.Mixer.Render(buf, 0, 512);
                for (int i = 0; i < buf.Length; i += 2)
                {
                    float s = buf[i];
                    if (System.Math.Abs(s) > 0.01f) anyNonZero = true;
                    else anyZero = true;
                    bool isHigh = s > 0.05f;
                    if (isHigh && !wasHigh) risingEdges++;
                    wasHigh = isHigh;
                }
            }

            Assert.That(anyNonZero, Is.True,
                "PSG audio reached the mixer through the live Tick → PushSample path");
            Assert.That(anyZero, Is.True, "output is a toggling square wave, not stuck DC");
            Assert.That(risingEdges, Is.InRange(40, 75),
                $"≈500 Hz over ~0.116 s ≈ 58 rising edges (got {risingEdges})");
        }

        [Test]
        public void Psg_LiveOutput_IsDcBlocked()
        {
            AtariSTMachine machine = new AtariSTMachine();
            global::RetroCore.Chips.GeneralInstruments.YM2149.YM2149 psg = machine.PSG;
            void Write(byte reg, byte val)
            {
                psg.WriteByte(0xFF8800, reg);
                psg.WriteByte(0xFF8802, val);
            }

            // DC path: a constant non-zero level on channel A (tone + noise gated
            // high → steady unipolar output). The live output stage AC-couples it,
            // so a HELD level must decay toward zero (no DC bias).
            Write(7, 0x3F);
            Write(8, 0x0F);

            // Push one big batch (~6000 samples, within the ring-buffer capacity),
            // THEN drain it linearly into one mono array — so index N is genuinely
            // the Nth output sample (no incremental push/render backlog).
            const double ticksPerSample = 2_000_000.0 / 44100.0;
            const int Frames = 5632;                 // 11 × 512, < the 6000 pushed
            for (int i = 0; i < (int)(6000 * ticksPerSample); i++) psg.Tick();

            float[] mono = new float[Frames];
            float[] buf = new float[512 * 2];
            for (int chunk = 0; chunk < Frames / 512; chunk++)
            {
                machine.Mixer.Render(buf, 0, 512);
                for (int i = 0; i < 512; i++) mono[chunk * 512 + i] = buf[i * 2];
            }

            // Early samples carry the DC level (the high-pass has not yet decayed it).
            float firstPeak = 0f;
            for (int i = 0; i < 512; i++) firstPeak = System.Math.Max(firstPeak, System.Math.Abs(mono[i]));

            // A late window (well past the ~11 ms time constant) must be silent and
            // zero-mean — the held DC has been removed.
            float lateMean = 0f, lateMax = 0f;
            for (int i = Frames - 512; i < Frames; i++)
            {
                lateMean += mono[i];
                lateMax = System.Math.Max(lateMax, System.Math.Abs(mono[i]));
            }
            lateMean /= 512f;

            Assert.That(firstPeak, Is.GreaterThan(0.1f),
                "the DC level is present before the high-pass settles");
            Assert.That(System.Math.Abs(lateMean), Is.LessThan(0.01f),
                "steady output is AC-coupled to ~0 mean (DC removed)");
            Assert.That(lateMax, Is.LessThan(0.02f),
                "a held DC level decays to near silence");
        }

        [Test]
        public void Psg_LowPass_AttenuatesHighFrequencies()
        {
            // The STF output low-pass must attenuate a high tone more than a low one.
            // Measure the live-output peak amplitude for ~500 Hz vs ~12.5 kHz.
            float lowPeak = MeasurePsgTonePeak(250);   // TP=250 → ~500 Hz
            float highPeak = MeasurePsgTonePeak(10);    // TP=10  → ~12.5 kHz

            Assert.That(lowPeak, Is.GreaterThan(0.05f), "low tone passes the filter");
            Assert.That(highPeak, Is.LessThan(lowPeak * 0.7f),
                $"high tone attenuated by the LPF (low {lowPeak:F3}, high {highPeak:F3})");
        }

        [Test]
        public void Psg_NearNyquistTone_IsSuppressed_NotAliased()
        {
            // A tone near the Nyquist limit must be SUPPRESSED by the box-average
            // decimation (+ LPF), not aliased down to a loud low tone the way naive
            // point-sampling would do. ~500 Hz vs ~20.8 kHz (TP=6).
            float lowPeak = MeasurePsgTonePeak(250);   // ~500 Hz
            float nyqPeak = MeasurePsgTonePeak(6);      // ~20.8 kHz, just under Nyquist

            Assert.That(nyqPeak, Is.LessThan(lowPeak * 0.3f),
                $"near-Nyquist tone suppressed, not aliased (low {lowPeak:F3}, nyq {nyqPeak:F3})");
        }

        /// <summary>
        /// Drive a single full-volume tone of the given 12-bit period through the
        /// machine's live audio path and return the peak output amplitude (after the
        /// DC-settle), so two frequencies' attenuation can be compared.
        /// </summary>
        private static float MeasurePsgTonePeak(int tonePeriod)
        {
            AtariSTMachine machine = new AtariSTMachine();
            global::RetroCore.Chips.GeneralInstruments.YM2149.YM2149 psg = machine.PSG;
            void Write(byte reg, byte val)
            {
                psg.WriteByte(0xFF8800, reg);
                psg.WriteByte(0xFF8802, val);
            }
            Write(0, (byte)(tonePeriod & 0xFF));
            Write(1, (byte)((tonePeriod >> 8) & 0x0F));
            Write(7, 0x3E);    // tone A only
            Write(8, 0x0F);    // full volume

            const double ticksPerSample = 2_000_000.0 / 44100.0;
            int ticksPerChunk = (int)(512 * ticksPerSample) + 50;
            float[] buf = new float[512 * 2];

            // Discard the first chunks while the high-pass DC transient settles.
            for (int chunk = 0; chunk < 4; chunk++)
            {
                for (int i = 0; i < ticksPerChunk; i++) psg.Tick();
                machine.Mixer.Render(buf, 0, 512);
            }

            // Measure the peak over the next few chunks.
            float peak = 0f;
            for (int chunk = 0; chunk < 4; chunk++)
            {
                for (int i = 0; i < ticksPerChunk; i++) psg.Tick();
                machine.Mixer.Render(buf, 0, 512);
                for (int i = 0; i < buf.Length; i += 2)
                {
                    float a = System.Math.Abs(buf[i]);
                    if (a > peak) peak = a;
                }
            }
            return peak;
        }

        [Test]
        public void Machine_ImplementsPointerInput()
        {
            AtariSTMachine machine = new AtariSTMachine();
            Assert.That(machine, Is.InstanceOf<IPointerInputMachine>(),
                "the ST takes host mouse input through IPointerInputMachine");
        }

        [Test]
        public void JoystickPort_ForwardsToIkbd_EmitsJoystickPacket()
        {
            AtariSTMachine machine = new AtariSTMachine();

            List<byte> sent = new List<byte>();
            machine.IKBD.OnSendByte += b => sent.Add(b);

            // Tick past the IKBD power-on self-test, then drop the reset byte(s).
            for (int i = 0; i < 600_000; i++) machine.IKBD.Tick();
            sent.Clear();

            // Joystick 1 (pad 1 by default, header 0xFF). After a joystick command its fire button
            // is its own (ikbd protocol, section 8). RIGHT and FIRE.
            machine.IKBD.ReceiveFromHost(0x14);
            ControllerPort joystick1 = machine.ControllerPorts.Find("joystick1")!;
            joystick1.Set(new ControllerPortState(ControllerDirections.Right, 1, short.MaxValue, 0));  // 0x08 | 0x80
            for (int i = 0; i < 80_010; i++) machine.IKBD.Tick();

            Assert.That(sent, Has.Count.EqualTo(2), "one coalesced joystick packet");
            Assert.That(sent[0], Is.EqualTo((byte)0xFF), "ST joystick 1 header");
            Assert.That(sent[1], Is.EqualTo((byte)0x88), "RIGHT (0x08) | FIRE (0x80)");
        }

        [Test]
        public void MovePointer_ForwardsToIkbd_EmitsRelativeMousePacket()
        {
            AtariSTMachine machine = new AtariSTMachine();

            List<byte> sent = new List<byte>();
            machine.IKBD.OnSendByte += b => sent.Add(b);

            // The machine PowerOn()s the IKBD, so it begins in its power-on
            // self-test delay (it answers 0xF0 once the self-test completes,
            // exactly like real silicon). Tick past that before testing the
            // mouse, then discard the reset-response byte(s).
            for (int i = 0; i < 600_000; i++) machine.IKBD.Tick();
            sent.Clear();

            // Host moves the mouse right+up with the left button held.
            IPointerInputMachine pointer = machine;
            pointer.MovePointer(5, -3, button1: true, button2: false);

            // Drive the IKBD scan past one report interval (and drain the queue).
            for (int i = 0; i < 80_010; i++) machine.IKBD.Tick();

            Assert.That(sent, Has.Count.EqualTo(3), "one coalesced relative-mouse packet");
            Assert.That(sent[0], Is.EqualTo((byte)0xFA), "$F8 | left button (EmuTOS LEFT_BUTTON_DOWN=0x02)");
            Assert.That(sent[1], Is.EqualTo((byte)5), "dx forwarded verbatim");
            Assert.That(sent[2], Is.EqualTo((byte)0xFD), "dy = -3 as a signed byte");
        }
    }
}
