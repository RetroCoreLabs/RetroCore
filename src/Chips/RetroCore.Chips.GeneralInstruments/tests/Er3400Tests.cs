//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.Chips.GeneralInstruments.Tests
{
    /// <summary>
    /// ER3400 EAROM: erase polarity, write semantics, packed-byte layout and the persistence image.
    /// </summary>
    [TestFixture]
    public class Er3400Tests
    {
        [Test]
        public void NewChip_ReadsAllOnes()
        {
            Er3400 chip = new Er3400();
            for (int a = 0; a < Er3400.WordCount; a++)
            {
                Assert.That(chip.ReadWord(a), Is.EqualTo(0x0F), $"word {a:X3}");
            }
            Assert.That(chip.IsDirty, Is.False);
        }

        [Test]
        public void WriteClearsBitsOnly_EraseRestoresOnes()
        {
            Er3400 chip = new Er3400();

            chip.WriteWord(0x123, 0x05);
            Assert.That(chip.ReadWord(0x123), Is.EqualTo(0x05), "erased word takes the written value");

            chip.WriteWord(0x123, 0x0A);
            Assert.That(chip.ReadWord(0x123), Is.EqualTo(0x00), "0101 AND 1010 without an erase in between");

            chip.EraseWord(0x123);
            Assert.That(chip.ReadWord(0x123), Is.EqualTo(0x0F));

            chip.WriteWord(0x123, 0x0A);
            Assert.That(chip.ReadWord(0x123), Is.EqualTo(0x0A), "erase then write, the way the firmware does it");
            Assert.That(chip.IsDirty, Is.True);
        }

        [Test]
        public void OnlyTenAddressBitsAreUsed()
        {
            Er3400 chip = new Er3400();
            chip.EraseWord(0x0400 + 0x055);
            chip.WriteWord(0x0400 + 0x055, 0x03);
            Assert.That(chip.ReadWord(0x055), Is.EqualTo(0x03));
        }

        [Test]
        public void PackedByte_LowNibbleAtN_HighNibbleAtNPlus0x200()
        {
            Er3400 chip = new Er3400();
            chip.ProgramPackedByte(0x51, 0xA4);
            Assert.That(chip.ReadWord(0x051), Is.EqualTo(0x04));
            Assert.That(chip.ReadWord(0x251), Is.EqualTo(0x0A));
            Assert.That(chip.ReadPackedByte(0x51), Is.EqualTo(0xA4));
        }

        [Test]
        public void SaveAndLoad_RoundTrip()
        {
            Er3400 chip = new Er3400();
            chip.ProgramPackedByte(0x01, 0x8B);
            chip.ProgramPackedByte(0x50, 0x80);
            chip.ProgramPackedByte(0x53, 0x92);
            byte[] image = new byte[Er3400.PackedByteCount];
            chip.SavePacked(image);

            Er3400 other = new Er3400();
            Assert.That(other.LoadPacked(image), Is.True);
            Assert.That(other.ReadPackedByte(0x01), Is.EqualTo(0x8B));
            Assert.That(other.ReadPackedByte(0x50), Is.EqualTo(0x80));
            Assert.That(other.ReadPackedByte(0x53), Is.EqualTo(0x92));
            Assert.That(other.ReadPackedByte(0x1FF), Is.EqualTo(0xFF), "unprogrammed bytes stay erased");
            Assert.That(other.IsDirty, Is.False);
        }

        [Test]
        public void LoadPacked_RefusesWrongLength_AndTheOldBrokenImage()
        {
            Er3400 chip = new Er3400();
            Assert.That(chip.LoadPacked(new byte[100]), Is.False, "wrong length");

            byte[] broken = new byte[Er3400.PackedByteCount];
            broken[0x51] = 0xA0; // every low nibble clear: written by the reader that did & 0xF0 on a 4-bit word
            broken[0x50] = 0x80;
            Assert.That(chip.LoadPacked(broken), Is.False, "all low nibbles clear");
            Assert.That(chip.ReadWord(0x051), Is.EqualTo(0x0F), "contents untouched by a refused load");
        }

        [Test]
        public void ContentsChanged_FiresOnWriteAndErase_NotOnProgram()
        {
            Er3400 chip = new Er3400();
            int fired = 0;
            chip.OnContentsChanged += () => fired++;

            chip.ProgramWord(0x10, 0x03);
            Assert.That(fired, Is.EqualTo(0));

            chip.WriteWord(0x10, 0x01);
            Assert.That(fired, Is.EqualTo(1));

            chip.WriteWord(0x10, 0x01);
            Assert.That(fired, Is.EqualTo(1), "a write that changes nothing does not fire");

            chip.EraseWord(0x10);
            Assert.That(fired, Is.EqualTo(2));

            chip.ClearDirty();
            Assert.That(chip.IsDirty, Is.False);
        }
    }
}
