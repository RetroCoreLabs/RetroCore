//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using NUnit.Framework;

namespace RetroCore.Chips.TexasInstruments.Tests
{
    /// <summary>
    /// TMS9927 register decode against the data sheet tables and the TDV-2215 firmware's register set.
    /// </summary>
    [TestFixture]
    public class Tms9927Tests
    {
        private const uint Base = 0x30;

        /// <summary>
        /// The seven register loads the TDV-2215 firmware performs at power-on (ROM 0x01F6-0x0210):
        /// R0 = 0x6F, R1 = 0x6F, R2 = 0x6D, R3 = 0x18, R4 = 0x49, R5 = 0x20, R6 = 0x18.
        /// </summary>
        private static Tms9927 NewTdv2215Chip()
        {
            Tms9927 chip = new Tms9927(Base, 20_260_800.0 / 9.0);
            chip.WritePort(Base + 0x0, 0x6F);
            chip.WritePort(Base + 0x1, 0x6F);
            chip.WritePort(Base + 0x2, 0x6D);
            chip.WritePort(Base + 0x3, 0x18);
            chip.WritePort(Base + 0x4, 0x49);
            chip.WritePort(Base + 0x5, 0x20);
            chip.WritePort(Base + 0x6, 0x18);
            return chip;
        }

        /// <summary>
        /// A debug peek shows the loaded write-only registers; a real read of them still answers 0xFF.
        /// </summary>
        [Test]
        public void PeekPort_ShowsLoadedRegisters_ReadPortDoesNot()
        {
            Tms9927 chip = NewTdv2215Chip();
            IIODevice device = chip;
            byte[] loaded = { 0x6F, 0x6F, 0x6D, 0x18, 0x49, 0x20, 0x18 };
            for (uint r = 0; r < 7; r++)
            {
                Assert.That(device.PeekPort(Base + r), Is.EqualTo(loaded[r]), "peek R" + r);
                Assert.That(chip.ReadPort(Base + r), Is.EqualTo(0xFF), "read R" + r);
            }
        }

        [Test]
        public void Tdv2215RegisterSet_Decodes_80x25_14ScansPerRow()
        {
            Tms9927 chip = NewTdv2215Chip();
            Assert.That(chip.HorizontalCharacterCount, Is.EqualTo(112), "R0 0x6F + 1");
            Assert.That(chip.Interlaced, Is.False);
            Assert.That(chip.HsyncWidth, Is.EqualTo(14), "R1 bits 3-6 = 13, plus 1");
            Assert.That(chip.HsyncDelay, Is.EqualTo(8), "R1 bits 0-2 = 7, plus 1");
            Assert.That(chip.ScansPerDataRow, Is.EqualTo(14), "R2 bits 3-6 = 13, plus 1");
            Assert.That(chip.CharactersPerDataRow, Is.EqualTo(80), "R2 bits 0-2 = 5 -> 80 (the legacy chip read bits 5-7 and got 64)");
            Assert.That(chip.DataRowsPerFrame, Is.EqualTo(25), "R3 bits 0-5 = 24, plus 1");
            Assert.That(chip.SyncAndBlankDelay, Is.EqualTo(0));
            Assert.That(chip.ScanLinesPerFrame, Is.EqualTo(402), "2 x 0x49 + 256");
            Assert.That(chip.VerticalDataStart, Is.EqualTo(32));
            Assert.That(chip.LastDisplayedDataRow, Is.EqualTo(24));
            Assert.That(chip.IsConfigurationValid, Is.True);
        }

        [Test]
        public void Tdv2215RegisterSet_FrameRate_Is50Hz_AtNineDotCharacterClock()
        {
            Tms9927 chip = NewTdv2215Chip();
            // 20.2608 MHz / 9 dots = 2 251 200 character clocks per second; 112 x 402 per frame.
            Assert.That(chip.FrameRateHz, Is.EqualTo(50.0).Within(0.01));
        }

        [Test]
        public void CharactersPerRowCode_UsesTable3()
        {
            Tms9927 chip = new Tms9927(Base);
            int[] expected = { 20, 32, 40, 64, 72, 80, 96, 132 };
            for (int code = 0; code < 8; code++)
            {
                chip.WritePort(Base + 0x2, (byte)code);
                Assert.That(chip.CharactersPerDataRow, Is.EqualTo(expected[code]), $"code {code}");
            }
        }

        [Test]
        public void Interlaced_ScanLinesPerFrame_Uses513()
        {
            Tms9927 chip = new Tms9927(Base);
            chip.WritePort(Base + 0x1, 0x80);
            chip.WritePort(Base + 0x4, 6);
            Assert.That(chip.ScanLinesPerFrame, Is.EqualTo(525), "the data sheet's 525-line example: 2 x 6 + 513");
        }

        [Test]
        public void Cursor_LoadAtC_D_ReadsBackAt8_9()
        {
            Tms9927 chip = NewTdv2215Chip();
            chip.WritePort(Base + 0xC, 79);
            chip.WritePort(Base + 0xD, 0xC0 | 24);
            Assert.That(chip.ReadPort(Base + 0x8), Is.EqualTo(79));
            Assert.That(chip.CursorCharacterAddress, Is.EqualTo(79));
            Assert.That(chip.CursorRowAddress, Is.EqualTo(24), "bits 6-7 are not part of the row address");
            Assert.That(chip.ReadPort(Base + 0x0), Is.EqualTo(0xFF), "R0 is write-only");
            Assert.That(((RetroCore.Abstractions.Chips.IIODevice)chip).PeekPort(Base + 0x8), Is.EqualTo(79), "reads have no side effects");
        }

        [Test]
        public void UpScroll_AdvancesFirstDisplayedRow_ModuloRows()
        {
            Tms9927 chip = NewTdv2215Chip();
            Assert.That(chip.FirstDisplayedRow, Is.EqualTo(0), "(last row 24 + 1) mod 25");
            chip.WritePort(Base + 0xB, 0);
            Assert.That(chip.FirstDisplayedRow, Is.EqualTo(1));
            for (int i = 0; i < 24; i++)
            {
                chip.WritePort(Base + 0xB, 0);
            }
            Assert.That(chip.FirstDisplayedRow, Is.EqualTo(0), "wraps after 25 scrolls");
        }

        [Test]
        public void ResetHoldsTheTimingChain_StartReleasesIt_TickRaisesVSync()
        {
            Tms9927 chip = NewTdv2215Chip();
            int rising = 0;
            int falling = 0;
            chip.OnVSync += level => { if (level) rising++; else falling++; };

            chip.WritePort(Base + 0xA, 0);
            Assert.That(chip.TimingChainHeld, Is.True);
            chip.Tick();
            Assert.That(rising, Is.EqualTo(0), "no VSYNC while the chain is held");

            chip.WritePort(Base + 0xE, 0);
            Assert.That(chip.TimingChainHeld, Is.False);
            chip.Tick();
            Assert.That(rising, Is.EqualTo(1));
            Assert.That(falling, Is.EqualTo(1));
        }

        [Test]
        public void CursorBlink_TogglesEvery25Frames()
        {
            Tms9927 chip = NewTdv2215Chip();
            Assert.That(chip.CursorBlinkOn, Is.True);
            for (int i = 0; i < 25; i++)
            {
                chip.Tick();
            }
            Assert.That(chip.CursorBlinkOn, Is.False);
            for (int i = 0; i < 25; i++)
            {
                chip.Tick();
            }
            Assert.That(chip.CursorBlinkOn, Is.True);
        }

        [Test]
        public void PortWindow_Is16Ports()
        {
            Tms9927 chip = new Tms9927(Base);
            Assert.That(chip.StartPort, Is.EqualTo(0x30));
            Assert.That(chip.EndPort, Is.EqualTo(0x3F));
            Assert.That(chip.IsMappedPort(0x3F), Is.True);
            Assert.That(chip.IsMappedPort(0x40), Is.False);
        }
    }
}
