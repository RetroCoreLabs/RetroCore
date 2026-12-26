//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.CommodoreLCD.Roms;
using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// Validation of the LCD gate array: graphics-mode bit-to-pixel mapping, character-mode
    /// rendering through the character ROM, and the MMU-to-LCD control-register plumbing.
    /// </summary>
    [TestFixture]
    public class CommodoreLcdDisplayTests
    {
        /// <summary>
        /// The machine holds no ROM bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when a required ROM file is not
        /// installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(CommodoreLcdMachine));
        }

        private const uint PenOff = 0xFF7C958F;
        private const uint PenOn = 0xFF364041;

        [Test]
        public void GraphicsMode_MapsBitsToPixels_MsbFirst()
        {
            byte[] ram = new byte[0x20000];
            CommodoreLcdDisplay lcd = new CommodoreLcdDisplay(CommodoreLcdTestRoms.CharacterRomU16, ram);
            lcd.WriteRegister(2, 0x02);   // mode = GRAPH

            // First byte of the frame = 0b10000001 → pixels: on, off,off,off,off,off,off, on.
            ram[0] = 0x81;

            uint[] fb = lcd.GetDisplayBuffer()!;
            Assert.That(fb[0], Is.EqualTo(PenOn));
            Assert.That(fb[1], Is.EqualTo(PenOff));
            Assert.That(fb[6], Is.EqualTo(PenOff));
            Assert.That(fb[7], Is.EqualTo(PenOn));
        }

        [Test]
        public void GraphicsMode_ScrollY_OffsetsScanBase()
        {
            byte[] ram = new byte[0x20000];
            CommodoreLcdDisplay lcd = new CommodoreLcdDisplay(CommodoreLcdTestRoms.CharacterRomU16, ram);
            lcd.WriteRegister(2, 0x02);   // GRAPH
            lcd.WriteRegister(1, 1);      // scrollY = 1 → scan base = 128

            ram[128] = 0xFF;              // first visible byte now comes from offset 128

            uint[] fb = lcd.GetDisplayBuffer()!;
            for (int x = 0; x < 8; x++)
                Assert.That(fb[x], Is.EqualTo(PenOn), $"pixel {x} should be on");
        }

        [Test]
        public void CharacterMode_RendersGlyphFromCharRom()
        {
            byte[] charRom = CommodoreLcdTestRoms.CharacterRomU16;
            byte[] ram = new byte[0x20000];
            CommodoreLcdDisplay lcd = new CommodoreLcdDisplay(charRom, ram);
            lcd.WriteRegister(2, 0x00);   // character mode
            lcd.WriteRegister(3, 0x00);   // 6 px cells

            byte ch = 0x41;               // arbitrary glyph
            ram[0] = ch;

            uint[] fb = lcd.GetDisplayBuffer()!;

            // Top scanline of cell 0 must match the char ROM's first font row for this glyph.
            byte fontBits = charRom[(ch & 0x7F) * 8 + 0];
            for (int x = 0; x < 6; x++)
            {
                int expectBit = (fontBits >> (7 - x)) & 1;
                uint expect = expectBit != 0 ? PenOn : PenOff;
                Assert.That(fb[x], Is.EqualTo(expect), $"glyph pixel {x}");
            }
        }

        [Test]
        public void Machine_LcdRegisterWrite_ReachesDisplay_ThroughBus()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();

            // Write the LCD mode register through the bus → MMU decode → LCD. Poke a graphics
            // byte into low RAM and confirm the panel renders it (proves the full plumbing).
            machine.Bus.WriteMemory(0xFF82, 0x02);   // mode = GRAPH
            machine.Bus.WriteMemory(0x0000, 0xFF);   // 8 on-pixels at the top-left

            uint[] fb = machine.Lcd.GetDisplayBuffer()!;
            for (int x = 0; x < 8; x++)
                Assert.That(fb[x], Is.EqualTo(PenOn), $"pixel {x} should be on");
        }

        [Test]
        public void Tick_LatchesNewFrame()
        {
            byte[] ram = new byte[0x20000];
            CommodoreLcdDisplay lcd = new CommodoreLcdDisplay(CommodoreLcdTestRoms.CharacterRomU16, ram);
            lcd.Tick();
            Assert.That(lcd.HasNewFrame, Is.True);
            Assert.That(lcd.HasNewFrame, Is.False, "HasNewFrame must clear on read.");
        }
    }
}
