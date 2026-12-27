//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.Devices.CommodoreExpansion.Tests
{
    /// <summary>
    /// Every register rule of the geoRAM, on the device alone. WIKI is the C64-Wiki page
    /// "GeoRAM"; OTHER is not measured; OUR CHOICE has no source.
    /// </summary>
    [TestFixture]
    public class GeoRamRegisterTests
    {
        private const uint Window = 0xDE00;
        private const uint PageRegister = 0xDFFE;
        private const uint BlockRegister = 0xDFFF;

        /// <summary>WIKI: 512 KB has 16 KB blocks 0-31, 1024 KB 0-63, 2048 KB 0-127.</summary>
        [TestCase(512, 32)]
        [TestCase(1024, 64)]
        [TestCase(2048, 128)]
        public void Size_GivesTheMemoryAndTheNumberOfBlocks(int sizeKb, int blocks)
        {
            GeoRam ram = new GeoRam(sizeKb);
            Assert.That(ram.MemorySize, Is.EqualTo(sizeKb * 1024));
            Assert.That(ram.MemorySize / GeoRam.BlockBytes, Is.EqualTo(blocks));

            // The last block is reachable and is the last 16 KB of the memory.
            ram.WriteIo(BlockRegister, (byte)(blocks - 1));
            ram.WriteIo(PageRegister, 63);
            ram.WriteIo(Window + 0xFF, 0x6D);
            Assert.That(ram.Memory[ram.MemorySize - 1], Is.EqualTo(0x6D));
        }

        /// <summary>The default is the 512 KB of the first geoRAM; other sizes than the three are refused.</summary>
        [Test]
        public void DefaultSizeIs512KB_AndOddSizesAreRefused()
        {
            Assert.That(new GeoRam().MemorySize, Is.EqualTo(512 * 1024));
            Assert.Throws<ArgumentOutOfRangeException>(() => new GeoRam(256));
            Assert.Throws<ArgumentOutOfRangeException>(() => new GeoRam(4096));
            Assert.That(GeoRam.IsValidSizeKb(1024), Is.True);
            Assert.That(GeoRam.IsValidSizeKb(768), Is.False);
        }

        /// <summary>
        /// WIKI: "$dfff selects which 16k block to map, and $dffe selects a 256-byte page in
        /// that block"; the window is $DE00-$DEFF.
        /// </summary>
        [Test]
        public void Window_ShowsThePageOfTheBlockTheRegistersPick()
        {
            GeoRam ram = new GeoRam();
            ram.Memory[(5 * 16384) + (9 * 256) + 0x42] = 0xA7;

            ram.WriteIo(BlockRegister, 5);
            ram.WriteIo(PageRegister, 9);
            Assert.That(ram.ReadIo(Window + 0x42), Is.EqualTo(0xA7));
            Assert.That(ram.Block, Is.EqualTo(5));
            Assert.That(ram.Page, Is.EqualTo(9));

            ram.WriteIo(Window + 0x43, 0x18);
            Assert.That(ram.Memory[(5 * 16384) + (9 * 256) + 0x43], Is.EqualTo(0x18));
        }

        /// <summary>Each page of each block is its own 256 bytes: what is written through the window stays apart.</summary>
        [Test]
        public void EveryPageOfEveryBlock_IsItsOwnMemory()
        {
            GeoRam ram = new GeoRam();
            for (int block = 0; block < 32; block++)
            {
                for (int page = 0; page < 64; page++)
                {
                    ram.WriteIo(BlockRegister, (byte)block);
                    ram.WriteIo(PageRegister, (byte)page);
                    ram.WriteIo(Window, (byte)block);
                    ram.WriteIo(Window + 0xFF, (byte)page);
                }
            }
            for (int block = 31; block >= 0; block--)
            {
                for (int page = 63; page >= 0; page--)
                {
                    ram.WriteIo(PageRegister, (byte)page);
                    ram.WriteIo(BlockRegister, (byte)block);
                    Assert.That(ram.ReadIo(Window), Is.EqualTo(block), "block " + block + " page " + page);
                    Assert.That(ram.ReadIo(Window + 0xFF), Is.EqualTo(page), "block " + block + " page " + page);
                }
            }
        }

        /// <summary>
        /// OTHER: the two upper bits of the page register and the block bits above the size are
        /// ignored, so a number that is too big lands on a page or block that exists.
        /// </summary>
        [Test]
        public void BitsAboveTheSize_AreIgnored()
        {
            GeoRam ram = new GeoRam();
            ram.WriteIo(BlockRegister, 3);
            ram.WriteIo(PageRegister, 7);
            ram.WriteIo(Window, 0x5E);

            ram.WriteIo(PageRegister, 0x40 | 7);              // page 71 does not exist
            Assert.That(ram.Page, Is.EqualTo(7));
            Assert.That(ram.ReadIo(Window), Is.EqualTo(0x5E));

            ram.WriteIo(BlockRegister, 0x20 | 3);             // block 35 does not exist in 512 KB
            Assert.That(ram.Block, Is.EqualTo(3));
            Assert.That(ram.ReadIo(Window), Is.EqualTo(0x5E));

            GeoRam big = new GeoRam(1024);
            big.WriteIo(BlockRegister, 0x20 | 3);             // block 35 exists in 1 MB
            Assert.That(big.Block, Is.EqualTo(35));
        }

        /// <summary>
        /// WIKI: "The two registers are write-only. Attempting to read them will only return
        /// random values." OUR CHOICE: they read $FF, like the rest of $DF00-$DFFF.
        /// </summary>
        [Test]
        public void Registers_AreWriteOnly_AndTheRestOfIo2ReadsFF()
        {
            GeoRam ram = new GeoRam();
            ram.WriteIo(PageRegister, 0x12);
            ram.WriteIo(BlockRegister, 0x05);
            Assert.That(ram.ReadIo(PageRegister), Is.EqualTo(0xFF));
            Assert.That(ram.ReadIo(BlockRegister), Is.EqualTo(0xFF));
            Assert.That(ram.ReadIo(0xDF00), Is.EqualTo(0xFF));
            Assert.That(ram.Page, Is.EqualTo(0x12), "the read changed nothing");
            Assert.That(ram.Block, Is.EqualTo(0x05));
        }

        /// <summary>Only $DFFE and $DFFF are the registers here: a write elsewhere in $DF00-$DFFD changes nothing.</summary>
        [Test]
        public void WritesElsewhereInIo2_ChangeNothing()
        {
            GeoRam ram = new GeoRam();
            ram.WriteIo(0xDF00, 0x09);
            ram.WriteIo(0xDFFD, 0x09);
            ram.WriteIo(0xDF80, 0x09);
            Assert.That(ram.Page, Is.EqualTo(0));
            Assert.That(ram.Block, Is.EqualTo(0));
        }

        /// <summary>OUR CHOICE: a reset puts both registers to 0. The RAM keeps its content.</summary>
        [Test]
        public void Reset_ClearsTheRegisters_AndKeepsTheRam()
        {
            GeoRam ram = new GeoRam();
            ram.WriteIo(BlockRegister, 4);
            ram.WriteIo(PageRegister, 2);
            ram.WriteIo(Window + 1, 0x77);

            ram.Reset();

            Assert.That(ram.Block, Is.EqualTo(0));
            Assert.That(ram.Page, Is.EqualTo(0));
            Assert.That(ram.Memory[(4 * 16384) + (2 * 256) + 1], Is.EqualTo(0x77));
        }

        /// <summary>The geoRAM moves no memory by itself and has no interrupt: the port's RAM and IRQ are never touched.</summary>
        [Test]
        public void TheUnit_NeverUsesThePortsRamOrIrq()
        {
            FakeExpansionPort port = new FakeExpansionPort();
            GeoRam ram = new GeoRam();
            ram.PluggedIn(port);
            ram.WriteIo(BlockRegister, 1);
            ram.WriteIo(PageRegister, 1);
            ram.WriteIo(Window, 0x10);
            ram.ReadIo(Window);
            ram.FF00Written(0x00);
            ram.Reset();
            Assert.That(port.ReadCount + port.WriteCount, Is.EqualTo(0));
            Assert.That(port.IrqAsserted, Is.False);
        }
    }
}
