//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Intel.PPI;
using NUnit.Framework;

namespace RetroCore.Chips.Intel.Tests
{
    [TestFixture]
    public class I8255PPITests
    {
        private const uint A = 0x60;
        private const uint B = 0x61;
        private const uint C = 0x62;
        private const uint Ctrl = 0x63;

        [Test]
        public void Construction_maps_four_ports()
        {
            I8255PPI ppi = new I8255PPI(0x60, 4, "8255");
            Assert.That(ppi.StartPort, Is.EqualTo(0x60u));
            Assert.That(ppi.EndPort, Is.EqualTo(0x63u));
            Assert.That(ppi.IsMappedPort(0x63), Is.True);
            Assert.That(ppi.IsMappedPort(0x64), Is.False);
        }

        [Test]
        public void Reset_sets_control_word_to_0x9B()
        {
            I8255PPI ppi = new I8255PPI(0x60, 4, "8255");
            Assert.That(ppi.ReadPort(Ctrl), Is.EqualTo(0x9B));
        }

        [Test]
        public void Mode0_port_b_output_fires_event_and_reads_back()
        {
            I8255PPI ppi = new I8255PPI(0x60, 4, "8255");
            byte seen = 0;
            int fired = 0;
            ppi.OnPortBChanged += v => { seen = v; fired++; };

            ppi.WritePort(Ctrl, 0x99); // port B output (IBM PC config)
            ppi.WritePort(B, 0x42);

            Assert.That(fired, Is.EqualTo(1));
            Assert.That(seen, Is.EqualTo(0x42));
            Assert.That(ppi.ReadPort(B), Is.EqualTo(0x42), "Mode 0 output reads the latch");
        }

        [Test]
        public void Mode0_port_a_input_reads_external_value()
        {
            I8255PPI ppi = new I8255PPI(0x60, 4, "8255");
            ppi.WritePort(Ctrl, 0x99); // port A input
            ppi.SetPortAInput(0x1E);   // scan code

            Assert.That(ppi.ReadPort(A), Is.EqualTo(0x1E));
        }

        [Test]
        public void Port_c_input_reads_dip_switches()
        {
            I8255PPI ppi = new I8255PPI(0x60, 4, "8255");
            ppi.WritePort(Ctrl, 0x99); // port C upper + lower input
            ppi.SetPortCInput(0x30);   // MDA display select in bits 5-4

            Assert.That(ppi.ReadPort(C), Is.EqualTo(0x30));
        }

        [Test]
        public void Bsr_sets_and_resets_a_port_c_bit()
        {
            I8255PPI ppi = new I8255PPI(0x60, 4, "8255");
            ppi.WritePort(Ctrl, 0x80); // all ports output, Mode 0
            int changes = 0;
            ppi.OnPortCChanged += _ => changes++;

            ppi.WritePort(Ctrl, 0x01); // BSR: set PC0
            Assert.That(ppi.ReadPort(C) & 0x01, Is.EqualTo(0x01));

            ppi.WritePort(Ctrl, 0x00); // BSR: reset PC0
            Assert.That(ppi.ReadPort(C) & 0x01, Is.EqualTo(0x00));
            Assert.That(changes, Is.EqualTo(2));
        }

        [Test]
        public void Mode1_input_sets_ibf_raises_interrupt_and_read_clears_ibf()
        {
            I8255PPI ppi = new I8255PPI(0x60, 4, "8255");
            ppi.WritePort(Ctrl, 0xB0); // group A Mode 1, port A input
            ppi.WritePort(Ctrl, 0x09); // BSR set PC4 → INTE A
            bool irq = false;
            ppi.OnInterruptRequest += a => { if (a) irq = true; };

            ppi.SetPortAInput(0x55);
            Assert.That(irq, Is.True, "strobed input raises INTR when INTE is set");
            Assert.That(ppi.ReadPort(C) & 0x20, Is.EqualTo(0x20), "IBFA (PC5) is set");

            // Peek must not clear IBF.
            ppi.PeekPort(A);
            Assert.That(ppi.ReadPort(C) & 0x20, Is.EqualTo(0x20), "peek leaves IBF set");

            // Live read returns the data and clears IBF.
            Assert.That(ppi.ReadPort(A), Is.EqualTo(0x55));
            Assert.That(ppi.ReadPort(C) & 0x20, Is.EqualTo(0x00), "reading port A clears IBFA");
        }
    }
}
