//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using NUnit.Framework;

namespace RetroCore.Chips.GeneralInstruments.Tests
{
    /// <summary>
    /// Functional tests for the AY-3-8910 port — register round-trip, I/O port
    /// dispatch, Port A write callback (Tiki-100 scroll pattern), mixer
    /// integration. Sample-generation correctness is validated against the
    /// MAME reference at the machine integration level.
    /// </summary>
    [TestFixture]
    public class AY38910Tests
    {
        [Test]
        public void Construct_StartsInKnownState()
        {
            AY38910 ay = new AY38910(startPort: 0x14, name: "AY", cpuFrequencyHz: 4_000_000);
            Assert.That(ay.StartPort, Is.EqualTo(0x14u));
            Assert.That(ay.EndPort, Is.EqualTo(0x16u));
            Assert.That(ay.Name, Is.EqualTo("AY"));
            Assert.That(ay.IsEnabled, Is.True);
        }

        [Test]
        public void IsMappedPort_CoversThreeConsecutivePorts()
        {
            AY38910 ay = new AY38910(0x14, "AY", 4_000_000);
            Assert.That(ay.IsMappedPort(0x14), Is.True);
            Assert.That(ay.IsMappedPort(0x15), Is.True);
            Assert.That(ay.IsMappedPort(0x16), Is.True);
            Assert.That(ay.IsMappedPort(0x17), Is.False);
            Assert.That(ay.IsMappedPort(0x13), Is.False);
        }

        [Test]
        public void RegisterWrite_RoundTripsThroughAddressLatchAndData()
        {
            AY38910 ay = new AY38910(0x14, "AY", 4_000_000);
            // Select register 0 (PeriodAFine), write 0xAB.
            ay.WritePort(0x14, 0x00);
            ay.WritePort(0x15, 0xAB);
            // Read it back.
            ay.WritePort(0x14, 0x00);
            Assert.That(ay.ReadPort(0x15), Is.EqualTo((byte)0xAB));
        }

        [Test]
        public void RegisterWrite_MasksToChipsValidBits()
        {
            AY38910 ay = new AY38910(0x14, "AY", 4_000_000);
            // Register 1 (PeriodACoarse) is 4-bit on the real chip → mask 0x0F.
            ay.WritePort(0x14, 0x01);
            ay.WritePort(0x15, 0xFF);
            Assert.That(ay.ReadPort(0x15), Is.EqualTo((byte)0x0F), "Upper nibble should be masked off.");
        }

        [Test]
        public void PortA_Output_FiresOnPortWrite()
        {
            AY38910 ay = new AY38910(0x14, "AY", 4_000_000);
            byte capturedPort = 255;
            byte capturedValue = 0;
            ay.OnPortWrite = (port, value) => { capturedPort = port; capturedValue = value; };

            // Set Enable register (7) bit 6 — Port A output mode.
            ay.WritePort(0x14, 0x07);
            ay.WritePort(0x15, 0x40);
            // Write to Port A (register 14).
            ay.WritePort(0x14, 0x0E);
            ay.WritePort(0x15, 0x5A);

            Assert.That(capturedPort, Is.EqualTo((byte)0));
            Assert.That(capturedValue, Is.EqualTo((byte)0x5A));
        }

        [Test]
        public void PortA_Input_CallsOnPortRead()
        {
            AY38910 ay = new AY38910(0x14, "AY", 4_000_000);
            ay.OnPortRead = port => (byte)(port == 0 ? 0x77 : 0x00);

            // Enable register (7) bit 6 — Port A output mode → reads still fire OnPortRead in the legacy impl.
            ay.WritePort(0x14, 0x07);
            ay.WritePort(0x15, 0x40);
            ay.WritePort(0x14, 0x0E);
            byte v = ay.ReadPort(0x15);
            Assert.That(v, Is.EqualTo((byte)0x77));
        }

        [Test]
        public void Tick_NoMixerAttached_DoesNotCrash()
        {
            AY38910 ay = new AY38910(0x14, "AY", 4_000_000);
            for (int i = 0; i < 100; i++) ay.Tick();
            Assert.Pass("100 ticks without crash.");
        }

        [Test]
        public void RegisterWithMixer_PushesSamples_OnTick()
        {
            AY38910 ay = new AY38910(0x14, "AY", 4_000_000);
            SoundMixer mixer = new SoundMixer(44100, 128);
            mixer.AddChip(ay);

            // Program a tone on channel A and enable it.
            ay.WritePort(0x14, 0x00); ay.WritePort(0x15, 0x10); // fine period
            ay.WritePort(0x14, 0x01); ay.WritePort(0x15, 0x00); // coarse
            ay.WritePort(0x14, 0x07); ay.WritePort(0x15, 0x3E); // enable: tone A on, others off
            ay.WritePort(0x14, 0x08); ay.WritePort(0x15, 0x0F); // max volume

            // Tick for a while — at CPU/2 = 2 MHz and 44100 Hz sample rate, one sample every ~45 ticks.
            for (int i = 0; i < 5000; i++) ay.Tick();

            Assert.That(mixer.SamplesGenerated, Is.GreaterThan(50), "Should have produced samples by now.");
            mixer.Dispose();
        }

        [Test]
        public void Reset_ClearsRegisters()
        {
            AY38910 ay = new AY38910(0x14, "AY", 4_000_000);
            ay.WritePort(0x14, 0x00);
            ay.WritePort(0x15, 0xAB);
            ay.Reset();
            ay.WritePort(0x14, 0x00);
            Assert.That(ay.ReadPort(0x15), Is.EqualTo((byte)0x00), "Reset clears all register contents.");
        }

        /// <summary>
        /// A look by the debugger shows what a read gives, without asking the part on port A or B.
        /// </summary>
        [Test]
        public void PeekPort_DoesNotAskThePartOnThePort()
        {
            AY38910 ay = new AY38910(0x14, "AY", 4_000_000);
            IIODevice device = ay;
            ay.WritePort(0x14, 0x07);
            ay.WritePort(0x15, 0x40);
            Assert.That(device.PeekPort(0x14), Is.EqualTo((byte)0x07), "the selected register");
            Assert.That(device.PeekPort(0x15), Is.EqualTo((byte)0x40), "its value");

            ay.WritePort(0x14, 0x0E);
            Assert.That(device.PeekPort(0x15), Is.EqualTo(ay.ReadPort(0x15)), "port A with nothing on it");

            int asked = 0;
            ay.OnPortRead = port => { asked++; return 0x77; };
            ay.WritePort(0x15, 0x5A);
            Assert.That(device.PeekPort(0x15), Is.EqualTo((byte)0x5A), "the register behind port A");
            Assert.That(asked, Is.Zero, "a peek does not ask the part on the port");
        }
    }
}
