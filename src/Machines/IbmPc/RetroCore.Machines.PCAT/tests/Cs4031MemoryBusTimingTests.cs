//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Intelx86;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The clocks of the 486's memory cycles on the CS4031 board follow the chipset's registers as a program
    /// writes them.
    /// </summary>
    /// <remarks>
    /// CS4031 data sheet, revision 1.0, May 1993: page 33 (index 10h), 35 (index 18h), 59, 60 and 65 (DRAM
    /// pages), 63 and 64 (timing diagrams).
    /// </remarks>
    [TestFixture]
    public sealed class Cs4031MemoryBusTimingTests
    {
        private static Cs4031Chipset Chip(params Cs4031DramDepth[] banks)
        {
            var chip = new Cs4031Chipset(banks);
            int type = (int)banks[0] | (banks.Length > 1 ? (int)banks[1] << 4 : 0);
            Write(chip, 0x12, (byte)type);
            return chip;
        }

        private static void Write(Cs4031Chipset chip, byte index, byte value)
        {
            chip.WritePort(0x22, index);
            chip.WritePort(0x23, value);
        }

        /// <summary>
        /// Read clocks with no page open, in the open page and outside it.
        /// </summary>
        /// <param name="register10">Index 10h.</param>
        /// <param name="closed">Clocks of the first word with no page open.</param>
        /// <param name="open">Clocks in the open page.</param>
        /// <param name="miss">Clocks outside it.</param>
        /// <param name="next">Clocks of each further word.</param>
        [TestCase(0x00, 4, 3, 6, 2)]    // page 63: 4 clocks; page 64: "page-miss read, 3 added TCLKs"
        [TestCase(0x3C, 5, 3, 8, 2)]    // what the board's BIOS writes
        [TestCase(0x01, 5, 4, 7, 3)]    // 4-3-3-3
        public void ReadClocks_FollowIndex10h(int register10, int closed, int open, int miss, int next)
        {
            Cs4031Chipset chip = Chip(Cs4031DramDepth.Deep4M);
            Write(chip, 0x10, (byte)register10);
            var timing = new Cs4031MemoryBusTiming(chip);

            Assert.That(timing.ReadCycle(0x200000), Is.EqualTo(new MemoryReadCycle(closed, next, true)), "no page open");
            Assert.That(timing.ReadCycle(0x200FFC), Is.EqualTo(new MemoryReadCycle(open, next, true)), "open page");
            Assert.That(timing.ReadCycle(0x201000), Is.EqualTo(new MemoryReadCycle(miss, next, true)), "other page");
        }

        /// <summary>
        /// Write clocks in the open page and outside it.
        /// </summary>
        /// <param name="register10">Index 10h.</param>
        /// <param name="open">Clocks in the open page.</param>
        /// <param name="miss">Clocks outside it.</param>
        [TestCase(0x00, 2, 5)]
        [TestCase(0x10, 3, 6)]          // page 64: "page-miss write, 1WS mode (6 TCLK)"
        [TestCase(0x3C, 3, 8)]
        public void WriteClocks_FollowIndex10h(int register10, int open, int miss)
        {
            Cs4031Chipset chip = Chip(Cs4031DramDepth.Deep4M);
            Write(chip, 0x10, (byte)register10);
            var timing = new Cs4031MemoryBusTiming(chip);
            timing.ReadCycle(0x200000);

            Assert.That(timing.WriteClocks(0x200800), Is.EqualTo(open));
            Assert.That(timing.WriteClocks(0x300000), Is.EqualTo(miss));
        }

        /// <summary>
        /// A register written after the timing was made counts from the next cycle on.
        /// </summary>
        [Test]
        public void RegisterWrite_ChangesTheNextCycle()
        {
            Cs4031Chipset chip = Chip(Cs4031DramDepth.Deep4M);
            var timing = new Cs4031MemoryBusTiming(chip);
            timing.ReadCycle(0x200000);
            Assert.That(timing.ReadCycle(0x200000).First, Is.EqualTo(3));

            Write(chip, 0x10, 0x01);

            Assert.That(timing.ReadCycle(0x200000).First, Is.EqualTo(4));
        }

        /// <summary>
        /// 256K chips have pages of 2 KB, and two interleaved banks keep a page open each.
        /// </summary>
        [Test]
        public void InterleavedBanks_KeepAPageOpenEach()
        {
            Cs4031Chipset chip = Chip(Cs4031DramDepth.Deep256K, Cs4031DramDepth.Deep256K);
            Write(chip, 0x11, 0x03);
            var timing = new Cs4031MemoryBusTiming(chip);
            timing.ReadCycle(0x0000);

            Assert.That(timing.ReadCycle(0x0800).First, Is.EqualTo(4), "bank 1 had no page open");
            Assert.That(timing.ReadCycle(0x0000).First, Is.EqualTo(3), "bank 0 still has its page open");
            Assert.That(timing.ReadCycle(0x1000).First, Is.EqualTo(6), "bank 0, next page");
        }

        /// <summary>
        /// DRAM that is read but write protected is not cached unless index 18h bit 7 is set, and the ISA
        /// bus is never cached.
        /// </summary>
        [Test]
        public void KenSignal_FollowsTheShadowRegisters()
        {
            Cs4031Chipset chip = Chip(Cs4031DramDepth.Deep4M);
            var timing = new Cs4031MemoryBusTiming(chip);
            Assert.That(timing.ReadCycle(0xF0000).Cacheable, Is.False, "ISA bus");

            Write(chip, 0x19, 0x40);
            Assert.That(timing.ReadCycle(0xF0000).Cacheable, Is.False, "write protected");
            Write(chip, 0x18, 0x80);
            Assert.That(timing.ReadCycle(0xF0000).Cacheable, Is.True, "index 18h bit 7");
            Write(chip, 0x18, 0x00);
            Write(chip, 0x1A, 0x40);
            Assert.That(timing.ReadCycle(0xF0000).Cacheable, Is.True, "read and written");
            Assert.That(timing.ReadCycle(0xA0000).Cacheable, Is.False, "VGA memory");
        }
    }
}
