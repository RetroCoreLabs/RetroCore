//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// The control register $DE02 of the EasyFlash with its switch at "Boot" ("EasyFlash Programmer's Guide",
    /// T. Giesel, sections 2.2 and 2.5), seen as the lines and as the memory the processor reads.
    /// </summary>
    [TestFixture]
    public class C64EasyFlashModeTests
    {
        private const int EasyFlash = 32;

        // What the 8 KB at $8000 and the 8 KB of the other chip are filled with.
        private const byte Low = C64CartridgeRamTests.Rom;
        private const byte High = C64CartridgeRamTests.Rom + 0x80;

        private static C64Machine Insert()
        {
            C64Machine c64 = C64TestSupport.BuildBootMachine();
            string path = Path.Combine(Path.GetTempPath(), "c64_" + Path.GetRandomFileName() + ".crt");
            File.WriteAllBytes(path, C64CartridgeRamTests.BuildCrt(EasyFlash, 0, banks: 1, bankSize: 0x4000));
            try
            {
                Assert.That(c64.InsertCartridgeFromFile(path), Is.True);
            }
            finally
            {
                File.Delete(path);
            }
            return c64;
        }

        private static string Lines(C64Machine c64) => c64.CurrentCartridge!.GetDetail("EXROM / GAME")!;

        /// <summary>
        /// All sixteen values of the lower four bits: bit 1 pulls EXROM low, bit 0 pulls GAME low when bit 2 is
        /// set, and the switch does when it is not (table 2.4). Bit 3 is reserved and does nothing here.
        /// </summary>
        /// <param name="control">
        /// The value written.
        /// </param>
        /// <param name="lines">
        /// EXROM and GAME.
        /// </param>
        [TestCase(0x00, "high / low")]
        [TestCase(0x01, "high / low")]
        [TestCase(0x02, "low / low")]
        [TestCase(0x03, "low / low")]
        [TestCase(0x04, "high / high")]
        [TestCase(0x05, "high / low")]
        [TestCase(0x06, "low / high")]
        [TestCase(0x07, "low / low")]
        [TestCase(0x08, "high / low")]
        [TestCase(0x09, "high / low")]
        [TestCase(0x0A, "low / low")]
        [TestCase(0x0B, "low / low")]
        [TestCase(0x0C, "high / high")]
        [TestCase(0x0D, "high / low")]
        [TestCase(0x0E, "low / high")]
        [TestCase(0x0F, "low / low")]
        public void Control_SetsTheTwoLines_AndTheMemoryFollows(int control, string lines)
        {
            C64Machine c64 = Insert();
            c64.Poke(0xDE02, 0x04);        // hidden
            c64.Poke(0x8000, 0x55);
            c64.Poke(0xA000, 0x66);
            byte kernal = c64.Peek(0xE000);
            byte basic = c64.Peek(0xA000);

            c64.Poke(0xDE02, (byte)control);

            Assert.That(Lines(c64), Is.EqualTo(lines));
            bool ultimax = lines == "high / low";
            Assert.That(c64.Peek(0x8000), Is.EqualTo(lines == "high / high" ? 0x55 : Low), "$8000");
            Assert.That(c64.Peek(0xE000), Is.EqualTo(ultimax ? High : kernal), "$E000");
            if (!ultimax)
            {
                Assert.That(c64.Peek(0xA000), Is.EqualTo(lines == "low / low" ? High : basic), "$A000");
            }
        }

        /// <summary>
        /// The light (bit 7) and the reserved bits 3 to 6 change neither line (section 2.5).
        /// </summary>
        [Test]
        public void Control_TheUpperBits_ChangeNoLine()
        {
            C64Machine c64 = Insert();
            List<int> wrong = new List<int>();
            for (int value = 0; value < 0x100; value++)
            {
                c64.Poke(0xDE02, (byte)(value & 7));
                string expected = Lines(c64);
                c64.Poke(0xDE02, (byte)value);
                if (Lines(c64) != expected)
                {
                    wrong.Add(value);
                }
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// After RESET the register is 0, and the switch at "Boot" makes that Ultimax mode: the processor finds
        /// the RESET vector in the chip at $E000 (sections 2.2 and 2.5).
        /// </summary>
        [Test]
        public void Reset_StartsInUltimaxMode()
        {
            C64Machine c64 = Insert();
            c64.Poke(0xDE02, 0x04);
            c64.Reset();
            Assert.That(Lines(c64), Is.EqualTo("high / low"));
            Assert.That(c64.Peek(0xFFFC), Is.EqualTo(High));
        }
    }
}
