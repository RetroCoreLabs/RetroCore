//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.MMU.MOS6510;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// Validation of the 6510/8502 CPU I/O port ($00 DDR / $01 data), checked
    /// against the published register description (sta.c64.org / c64os.com): the
    /// power-on defaults, DDR-masked read-back, the LORAM/HIRAM/CHAREN bank-control
    /// output, the datasette button input on bit 4, and the unused-bit (6/7)
    /// capacitor falloff. The port is mapped at $00-$01.
    /// </summary>
    [TestFixture]
    public class Mos6510CpuPortTests
    {
        private static Mos6510CpuPort NewPort()
        {
            Mos6510CpuPort port = new Mos6510CpuPort("CpuPort-Test");
            port.SetAddressRange(0x00, 0x01);
            port.Reset();
            return port;
        }

        /// <summary>
        /// After a reset all pins are inputs, and $01 shows the board: pull-ups on bits 0-2, no
        /// datasette button (CPU/cpuport/initvalue of the C64 test programs). $2F/$37 come from the
        /// KERNAL.
        /// </summary>
        [Test]
        public void Reset_LeavesAllPinsAsInputs()
        {
            Mos6510CpuPort port = NewPort();
            Assert.That(port.ReadByte(0x00), Is.EqualTo((byte)0x00), "direction register");
            Assert.That(port.ReadByte(0x01), Is.EqualTo((byte)0x17), "pins");
        }

        /// <summary>By default all three bank-control lines are high (ROM + I/O visible).</summary>
        [Test]
        public void Reset_BankControlLinesAllHigh()
        {
            Mos6510CpuPort port = NewPort();
            Assert.That(port.Loram, Is.True);
            Assert.That(port.Hiram, Is.True);
            Assert.That(port.Charen, Is.True);
        }

        /// <summary>Clearing LORAM updates the output and fires the change event.</summary>
        [Test]
        public void WriteData_ClearLoram_RaisesEventAndUpdatesLine()
        {
            Mos6510CpuPort port = NewPort();
            port.WriteByte(0x00, 0x2F);     // the bank lines are outputs, as the KERNAL sets them
            byte notified = 0xFF;
            port.OnPortOutputChanged += v => notified = v;

            // Clear bit 0 (LORAM) while leaving the rest of $37 intact.
            port.WriteByte(0x01, 0x36);

            Assert.That(port.Loram, Is.False, "LORAM should be low");
            Assert.That(port.Hiram, Is.True);
            Assert.That(notified, Is.EqualTo(port.PortOutput), "event should carry the new output");
        }

        /// <summary>DDR reads back exactly what was written.</summary>
        [Test]
        public void Ddr_ReadsBackWrittenValue()
        {
            Mos6510CpuPort port = NewPort();
            port.WriteByte(0x00, 0x00);
            Assert.That(port.ReadByte(0x00), Is.EqualTo((byte)0x00));
            port.WriteByte(0x00, 0xFF);
            Assert.That(port.ReadByte(0x00), Is.EqualTo((byte)0xFF));
        }

        /// <summary>The datasette button input pulls bit 4 low when pressed.</summary>
        [Test]
        public void CassetteButton_PullsBit4Low()
        {
            Mos6510CpuPort port = NewPort();
            Assert.That(port.ReadByte(0x01) & 0x10, Is.EqualTo(0x10), "bit 4 high when no button pressed");

            port.SetCassetteButtonPressed(true);
            Assert.That(port.ReadByte(0x01) & 0x10, Is.EqualTo(0), "bit 4 low when a button is pressed");
        }

        /// <summary>
        /// Unused bit 6: when driven high then switched to input it reads 1, and
        /// decays to 0 after the falloff window.
        /// </summary>
        [Test]
        public void UnusedBit6_ChargesThenDecays()
        {
            Mos6510CpuPort port = NewPort();

            // Make bit 6 an output and drive it high.
            port.WriteByte(0x00, 0x40);   // bit 6 output, rest input
            port.WriteByte(0x01, 0x40);   // drive bit 6 = 1

            // Switch bit 6 to input — the charge is held briefly.
            port.WriteByte(0x00, 0x00);
            Assert.That(port.ReadByte(0x01) & 0x40, Is.EqualTo(0x40), "freshly-charged bit 6 reads 1");

            // Advance past the falloff window; the floating bit decays to 0.
            for (int i = 0; i < 350001; i++) port.Tick();
            Assert.That(port.ReadByte(0x01) & 0x40, Is.EqualTo(0), "bit 6 decays to 0 after falloff");
        }

        /// <summary>
        /// What $01 reads with every pin an input: bits 0, 1, 2 and 4 are pulled high, bit 5 is pulled low by
        /// the motor circuit, bits 3, 6 and 7 keep the value last driven (cpuport program of the C64 test suite).
        /// </summary>
        /// <param name="driven">The value driven on all eight pins before they become inputs.</param>
        /// <param name="expected">What $01 then reads.</param>
        [TestCase(0xFF, 0xDF)]
        [TestCase(0x00, 0x17)]
        [TestCase(0x08, 0x1F)]
        [TestCase(0x40, 0x57)]
        public void AllInputs_ReadThePinsOfTheBoard(int driven, int expected)
        {
            Mos6510CpuPort port = NewPort();
            port.WriteByte(0x00, 0xFF);
            port.WriteByte(0x01, (byte)driven);
            port.WriteByte(0x00, 0x00);
            Assert.That(port.PeekByte(0x01), Is.EqualTo((byte)expected));
            Assert.That(port.ReadByte(0x01), Is.EqualTo((byte)expected));
        }

        /// <summary>PeekByte returns the same value as ReadByte without advancing falloff state.</summary>
        /// <summary>
        /// A bit 6 that a machine has wired to a line (the C128's CAPS LOCK key, "Mapping the
        /// Commodore 128" location $01) reads that line while it is an input, at once and for
        /// as long as the line holds: it never fades like the unconnected 6510 bit, and a reset
        /// does not take the wiring away.
        /// </summary>
        [Test]
        public void Bit6WiredToALine_ReadsTheLine_AndDoesNotFade()
        {
            Mos6510CpuPort port = NewPort();
            Assert.That(port.ReadByte(0x01) & 0x40, Is.EqualTo(0), "unconnected bit 6 reads 0 after reset");

            port.SetBit6Input(true);
            Assert.That(port.ReadByte(0x01) & 0x40, Is.EqualTo(0x40), "line high reads 1");
            for (int i = 0; i < 400000; i++) port.Tick();
            Assert.That(port.ReadByte(0x01) & 0x40, Is.EqualTo(0x40), "still 1 long after the fade time");
            Assert.That(port.PeekByte(0x01) & 0x40, Is.EqualTo(0x40), "the debugger read agrees");

            port.SetBit6Input(false);
            Assert.That(port.ReadByte(0x01) & 0x40, Is.EqualTo(0), "line low reads 0");

            port.SetBit6Input(true);
            port.Reset();
            Assert.That(port.ReadByte(0x01) & 0x40, Is.EqualTo(0x40), "a reset keeps the wiring and the level");

            // As an output the bit reads back its own latch, whatever the line does.
            port.WriteByte(0x00, 0x6F);
            port.WriteByte(0x01, 0x37);
            Assert.That(port.ReadByte(0x01) & 0x40, Is.EqualTo(0), "output bit 6 reads the latch (0)");
        }

        [Test]
        public void PeekByte_MatchesRead_AndIsSideEffectFree()
        {
            Mos6510CpuPort port = NewPort();
            Assert.That(port.PeekByte(0x00), Is.EqualTo(port.ReadByte(0x00)));
            Assert.That(port.PeekByte(0x01), Is.EqualTo(port.ReadByte(0x01)));
        }
    }
}
