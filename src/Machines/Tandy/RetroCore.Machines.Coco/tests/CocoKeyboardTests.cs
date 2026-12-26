//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;
using RetroCore.Machines.Coco.Keyboard;
using NUnit.Framework;

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>
    /// Keyboard-matrix / paste-queue tests for the CoCo. Simulates the guest's
    /// column-strobe scan (write a column to "Port B", read the row from
    /// "Port A") directly on <see cref="CocoKeyboardMatrix"/> to isolate the
    /// matrix from the PIA wiring.
    /// </summary>
    [TestFixture]
    [Category("Coco")]
    [Category("Keyboard")]
    public class CocoKeyboardTests
    {
        // 'D' lives at column 4, row 0 (PA0 = @ A B C D E F G).
        private const int DColumn = 4;
        private const int DRow = 0;

        /// <summary>Strobe one column (active-low) and read the row byte, exactly as the guest does.</summary>
        private static byte ScanColumn(CocoKeyboardMatrix kb, int col)
        {
            kb.SetKeyboardColumn((byte)~(1 << col));
            return kb.ReadKeyboardRow();
        }

        [Test]
        public void KeyDown_RegistersInTheMatrix()
        {
            CocoKeyboardMatrix kb = new CocoKeyboardMatrix();
            kb.KeyDown(HostKey.D);

            byte row = ScanColumn(kb, DColumn);
            Assert.That((row & (1 << DRow)), Is.Zero, "pressed key pulls its row bit LOW when its column is strobed");

            // A different column shows nothing pressed.
            byte other = ScanColumn(kb, 0);
            Assert.That((byte)~other, Is.Zero, "no key is pressed in column 0");
        }

        [Test]
        public void QueuedChar_RegistersAcrossScans()
        {
            CocoKeyboardMatrix kb = new CocoKeyboardMatrix();
            kb.QueueChar('D');

            // Scan all 8 columns repeatedly (the guest's poll loop). The queue
            // should press 'D' so that scanning column 4 reveals row 0 low.
            bool seen = false;
            for (int pass = 0; pass < 40 && !seen; pass++)
            {
                for (int col = 0; col < 8; col++)
                {
                    byte row = ScanColumn(kb, col);
                    if (col == DColumn && (row & (1 << DRow)) == 0)
                        seen = true;
                }
            }

            Assert.That(seen, Is.True, "a queued 'D' must register on the matrix while the guest scans");
        }

        [Test]
        public void Pia0_KeyboardScan_ThroughTheBus_SeesPress()
        {
            Coco3Machine m = new Coco3Machine();
            m.Keyboard.KeyDown(HostKey.D); // col 4, row 0

            RetroCore.Abstractions.ISystemBus bus = m.Bus;

            // PIA0 @ $FF00: PRA/DDRA, CRA, PRB/DDRB, CRB.
            // Port A = keyboard rows (input), Port B = columns (output).
            bus.WriteMemory(0xFF01, 0x00); // CRA: select DDRA
            bus.WriteMemory(0xFF00, 0x00); // DDRA = all input
            bus.WriteMemory(0xFF01, 0x04); // CRA: select PRA
            bus.WriteMemory(0xFF03, 0x00); // CRB: select DDRB
            bus.WriteMemory(0xFF02, 0xFF); // DDRB = all output
            bus.WriteMemory(0xFF03, 0x04); // CRB: select PRB

            bus.WriteMemory(0xFF02, 0xEF); // strobe column 4 (active low; bit 4 = 0)
            byte pra = bus.ReadMemory(0xFF00);        // read the rows

            Assert.That((pra & 0x01), Is.Zero,
                $"reading PIA0 Port A with column 4 strobed should show row 0 LOW for 'D'. PRA=${pra:X2}");
        }
    }
}
