//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Machines.Coco.Chips;

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>
    /// Which writes of the CPU reach the RAM of the CoCo 3 while ROM is in the map. Color Computer 3 service manual, pages
    /// 11, 15, 36 and 49, and John Kowalski's GIME register reference: "In ROM/RAM mode, MMU blocks $3C-$3F don't access
    /// RAM."
    /// </summary>
    [TestFixture]
    [Category("Coco")]
    public class GimeWriteTests
    {
        private const byte MmuOn = 0x40;
        private const byte ConstantPage = 0x08;
        private const byte Mark = 0x5A;

        // The address in the RAM that took the mark, or -1.
        private static int WriteAndFind(Gime gime, ushort address)
        {
            System.Array.Clear(gime.Ram);
            gime.WriteCpu(address, Mark);
            return System.Array.IndexOf(gime.Ram, Mark);
        }

        /// <summary>
        /// In ROM mode a block below $3C is RAM in any slot and $3C to $3F is not, in any slot; in RAM mode all are.
        /// </summary>
        [Test]
        public void RomMode_KeepsWritesFromBlocks3CTo3F_InEverySlot([Values(0, 1, 5, 7)] int slot, [Values(0, 1)] int task)
        {
            Gime gime = new Gime(512 * 1024);
            gime.WriteRegister(0xFF90, MmuOn);
            gime.WriteRegister(0xFF91, (byte)task);
            ushort address = (ushort)((slot * 0x2000) + 0x0123);
            for (int block = 0; block < 0x40; block++)
            {
                gime.WriteRegister((uint)(0xFFA0 + (task * 8) + slot), (byte)block);
                int inRam = (block * 0x2000) + 0x0123;
                gime.SamTyRam = false;
                Assert.That(WriteAndFind(gime, address), Is.EqualTo(block < 0x3C ? inRam : -1), "ROM mode, block " + block);
                gime.SamTyRam = true;
                Assert.That(WriteAndFind(gime, address), Is.EqualTo(inRam), "RAM mode, block " + block);
            }
        }

        /// <summary>
        /// With the memory management unit off the 64 KB are blocks $38 to $3F: the lower half is RAM, the upper half ROM.
        /// </summary>
        [Test]
        public void RomMode_WithTheMmuOff_TheLowerHalfIsRam()
        {
            Gime gime = new Gime(512 * 1024);
            Assert.That(WriteAndFind(gime, 0x0000), Is.EqualTo(0x70000));
            Assert.That(WriteAndFind(gime, 0x7FFF), Is.EqualTo(0x77FFF));
            Assert.That(WriteAndFind(gime, 0x8000), Is.EqualTo(-1));
            Assert.That(WriteAndFind(gime, 0xFEFF), Is.EqualTo(-1));
        }

        /// <summary>
        /// "DRAM at XFEXX is constant": with bit 3 of $FF90 the page $FE00 is the top of block $3F, whatever slot 7 holds and
        /// also in ROM mode; the page below it is not.
        /// </summary>
        [Test]
        public void ConstantPage_IsWrittenInRomModeToo([Values(false, true)] bool ramMode, [Values(128, 512)] int kilobytes, [Values(0x31, 0x3F)] int bank)
        {
            Gime gime = new Gime(kilobytes * 1024);
            gime.WriteRegister(0xFF90, MmuOn | ConstantPage);
            gime.WriteRegister(0xFFA7, (byte)bank);
            gime.SamTyRam = ramMode;
            int top = kilobytes * 1024;
            Assert.That(WriteAndFind(gime, 0xFE00), Is.EqualTo(top - 0x200));
            Assert.That(WriteAndFind(gime, 0xFEFF), Is.EqualTo(top - 0x101));
            bool rom = bank >= 0x3C && !ramMode;
            Assert.That(WriteAndFind(gime, 0xFDFF), Is.EqualTo(rom ? -1 : (bank * 0x2000 % top) + 0x1DFF));
        }

        /// <summary>
        /// A 128 KB machine uses the blocks $30 to $3F: in ROM mode the last four are ROM, the others RAM.
        /// </summary>
        [Test]
        public void With128KB_TheLastFourBlocksAreRom()
        {
            Gime gime = new Gime(128 * 1024);
            gime.WriteRegister(0xFF90, MmuOn);
            for (int block = 0x30; block < 0x40; block++)
            {
                gime.WriteRegister(0xFFA2, (byte)block);
                Assert.That(WriteAndFind(gime, 0x4000), Is.EqualTo(block < 0x3C ? (block - 0x30) * 0x2000 : -1), "block " + block);
            }
        }

        /// <summary>
        /// With 2 MB the two bits above the chip's own six do not make a ROM block into RAM.
        /// </summary>
        /// <param name="bank">
        /// The byte in the register.
        /// </param>
        /// <param name="expected">
        /// The address in the RAM, or -1 when the write is lost.
        /// </param>
        [TestCase((byte)0x3C, -1)]
        [TestCase((byte)0x7F, -1)]
        [TestCase((byte)0xFC, -1)]
        [TestCase((byte)0x7B, 0xF6000)]
        public void With2MB_TheExtraBitsPlayNoPart(byte bank, int expected)
        {
            Gime gime = new Gime(2048 * 1024);
            gime.WriteRegister(0xFF90, MmuOn);
            gime.WriteRegister(0xFFA2, bank);
            Assert.That(WriteAndFind(gime, 0x4000), Is.EqualTo(expected));
        }
    }
}
