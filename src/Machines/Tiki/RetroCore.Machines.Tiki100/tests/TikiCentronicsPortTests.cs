//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Tiki100.Peripherals;
using NUnit.Framework;

namespace RetroCore.Machines.Tiki100.Tests
{
    /// <summary>
    /// Covers the Tiki-100 Centronics HLE: data latched on PIO Port A (0x08), a byte
    /// captured on the Port B (0x09) /STROBE falling edge, and a ready status read.
    /// </summary>
    [TestFixture]
    public sealed class TikiCentronicsPortTests
    {
        // Present <data> on Port A, then pulse /STROBE (Port B bit 0) low and back high
        // — exactly how the firmware clocks one byte into the printer.
        private static void PrintByte(TikiCentronicsPort port, byte data)
        {
            port.Write(0x08, data);   // Port A data
            port.Write(0x09, 0x01);   // strobe idle high
            port.Write(0x09, 0x00);   // strobe asserted (falling edge -> latch)
            port.Write(0x09, 0x01);   // strobe released
        }

        [Test]
        public void Strobe_Falling_Edge_Captures_The_Latched_Data_Byte()
        {
            TikiCentronicsPort port = new TikiCentronicsPort();

            PrintByte(port, (byte)'H');
            PrintByte(port, (byte)'I');

            Assert.That(port.Printer.GetText(), Is.EqualTo("HI"));
        }

        [Test]
        public void A_Full_Line_With_Lf_Is_Captured()
        {
            TikiCentronicsPort port = new TikiCentronicsPort();

            string text = "TIKI\r\n";
            for (int i = 0; i < text.Length; i++) PrintByte(port, (byte)text[i]);

            Assert.That(port.Printer.Lines.Count, Is.EqualTo(1));
            Assert.That(port.Printer.Lines[0], Is.EqualTo("TIKI"));
        }

        [Test]
        public void No_Capture_Without_A_Strobe_Edge()
        {
            TikiCentronicsPort port = new TikiCentronicsPort();

            // Data presented but strobe never pulsed → nothing printed.
            port.Write(0x08, (byte)'X');
            Assert.That(port.Printer.GetText(), Is.EqualTo(string.Empty));

            // Holding strobe high (no falling edge) also captures nothing.
            port.Write(0x09, 0x01);
            Assert.That(port.Printer.GetText(), Is.EqualTo(string.Empty));
        }

        [Test]
        public void Port_B_Status_Read_Reports_Ready()
        {
            TikiCentronicsPort port = new TikiCentronicsPort();

            // BUSY (bit 5) and PERROR (bit 6) must be clear so a guest print loop proceeds.
            byte status = port.Read(0x09);

            Assert.That(status & 0x20, Is.EqualTo(0), "BUSY must be clear");
            Assert.That(status & 0x40, Is.EqualTo(0), "PERROR (no paper) must be clear");
        }

        [Test]
        public void Reset_Clears_Captured_Output()
        {
            TikiCentronicsPort port = new TikiCentronicsPort();
            PrintByte(port, (byte)'A');

            port.Reset();

            Assert.That(port.Printer.GetText(), Is.EqualTo(string.Empty));
        }
    }
}
