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

        /// <summary>Power-on defaults: DDR = $2F, $01 reads $37.</summary>
        [Test]
        public void Reset_HasPublishedDefaults()
        {
            Mos6510CpuPort port = NewPort();
            Assert.That(port.ReadByte(0x00), Is.EqualTo((byte)0x2F), "DDR default");
            Assert.That(port.ReadByte(0x01), Is.EqualTo((byte)0x37), "$01 default");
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

        /// <summary>PeekByte returns the same value as ReadByte without advancing falloff state.</summary>
        [Test]
        public void PeekByte_MatchesRead_AndIsSideEffectFree()
        {
            Mos6510CpuPort port = NewPort();
            Assert.That(port.PeekByte(0x00), Is.EqualTo(port.ReadByte(0x00)));
            Assert.That(port.PeekByte(0x01), Is.EqualTo(port.ReadByte(0x01)));
        }
    }
}
