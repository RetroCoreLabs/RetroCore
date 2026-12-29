//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// Which RAM the VIC chip reads on the C128: the 64 KB block chosen by MMU register
    /// <c>$D506</c> bits 6-7, and the one and only RAM under <c>$D000-$DFFF</c>.
    /// </summary>
    /// <remarks>
    /// The machine is built with empty ROMs: every address these tests touch is RAM or an I/O
    /// register, so no ROM file is needed and no code runs. Writes go through
    /// <see cref="C128Machine.Poke"/>, the same path a CPU write takes; what the VIC sees is read
    /// with <see cref="C128Machine.ReadVideoMemory"/>.
    ///
    /// Sources for the expected behaviour:
    ///  - "Mapping the Commodore 128" (Cowper, 1986) p.418: "Bits 6-7: These bits determine which
    ///    64K block of RAM the VIC video bank is located in." and p.415: "all RAM in the VIC bank
    ///    is seen in the block specified in those bits without regard for the common area
    ///    specification."
    ///  - GEOS 128, <c>kernal/start/start128.s</c>: <c>LoadB mmu+6, %01000000</c> (the 40-column
    ///    screen lives in block 1).
    ///  - C64 PLA logic equations (Marko Makela and others, 1994, zimmers.net
    ///    <c>pub/cbm/firmware/computers/c64/pla.txt</c>): the terms of !CASRAM hold every access to
    ///    <c>$D000-$DFFF</c> with the I/O chips selected, reads and writes, so a write to an I/O
    ///    register does not reach the RAM under it. "The C64 PLA Dissected" (Thomas Giesel, rev
    ///    1.1) p.14 says the same in words: "The DRAM of the C64 must be disabled whenever another
    ///    device is selected."
    /// </remarks>
    [TestFixture]
    public class C128VideoRamTests
    {
        // MMU configuration register values ($FF00). Bit 0 = 1 takes the I/O chips out of
        // $D000-$DFFF, bits 1-5 all 1 = RAM everywhere, bit 6 = the processor's RAM block.
        private const byte AllRamBlock0 = 0x3F;
        private const byte AllRamBlock1 = 0x7F;
        // The same with bit 0 = 0: I/O chips in, RAM elsewhere.
        private const byte IoInBlock0 = 0x3E;

        // $D506 values: bits 6-7 choose the VIC's RAM block.
        private const byte VicBlock0 = 0x00;
        private const byte VicBlock1 = 0x40;

        private static C128Machine NewMachine()
        {
            // A 16 KB C64-mode ROM (any content) makes C64 mode available; nothing in it is run.
            return new C128Machine(c64Rom: new byte[0x4000]);
        }

        // Writes an MMU register in the I/O block, whatever is banked in at the moment.
        private static void SetVicBlock(C128Machine c128, byte d506)
        {
            c128.Poke(0xFF00, IoInBlock0);
            c128.Poke(0xD506, d506);
        }

        // Puts the VIC's 16 KB video bank at $C000-$FFFF: CIA2 port A bits 0-1 = 00 as outputs
        // (the two bits are inverted on the board, see the machine's CIA2 port A handler).
        private static void SetVicBankToC000(C128Machine c128)
        {
            c128.Poke(0xFF00, IoInBlock0);
            c128.Poke(0xDD02, 0x03);
            c128.Poke(0xDD00, 0x00);
        }

        /// <summary>
        /// A power cycle empties both 64 KB blocks; a reset empties neither. Without the first, a
        /// program that hooks the reset (GEOS 128 does, through the "CBM" mark in block 1) is still
        /// there after the power was off.
        /// </summary>
        [Test]
        public void PowerCycle_EmptiesBothRamBlocks_ResetKeepsThem()
        {
            C128Machine c128 = NewMachine();
            c128.Poke(0xFF00, AllRamBlock0);
            c128.Poke(0x3000, 0x11);
            c128.Poke(0xFF00, AllRamBlock1);
            c128.Poke(0x3000, 0x22);

            c128.Reset();
            Assert.That(ReadBlocks(c128), Is.EqualTo(new byte[] { 0x11, 0x22 }), "after a reset");

            c128.ColdReset();
            Assert.That(ReadBlocks(c128), Is.EqualTo(new byte[] { 0x00, 0x00 }), "after a power cycle");
        }

        // The byte at $3000 in RAM block 0 and in RAM block 1.
        private static byte[] ReadBlocks(C128Machine c128)
        {
            c128.Poke(0xFF00, AllRamBlock0);
            byte block0 = c128.Peek(0x3000);
            c128.Poke(0xFF00, AllRamBlock1);
            return new byte[] { block0, c128.Peek(0x3000) };
        }

        /// <summary>
        /// Item a: with <c>$D506</c> bits 6-7 = 01 the VIC reads block 1, with 00 block 0, whatever
        /// block the processor is in.
        /// </summary>
        [Test]
        public void Vic_ReadsTheRamBlockChosenByD506Bits6And7()
        {
            C128Machine c128 = NewMachine();

            c128.Poke(0xFF00, AllRamBlock0);
            c128.Poke(0x2000, 0x11);
            c128.Poke(0xFF00, AllRamBlock1);
            c128.Poke(0x2000, 0x22);

            SetVicBlock(c128, VicBlock0);
            Assert.That(c128.ReadVideoMemory(0x2000), Is.EqualTo(0x11), "$D506 bits 6-7 = 00: the VIC reads block 0");

            SetVicBlock(c128, VicBlock1);
            Assert.That(c128.ReadVideoMemory(0x2000), Is.EqualTo(0x22), "$D506 bits 6-7 = 01: the VIC reads block 1");

            // The processor's own block ($FF00 bit 6) must not move the VIC.
            c128.Poke(0xFF00, AllRamBlock0);
            Assert.That(c128.ReadVideoMemory(0x2000), Is.EqualTo(0x22), "processor in block 0, VIC still in block 1");
            SetVicBlock(c128, VicBlock0);
            c128.Poke(0xFF00, AllRamBlock1);
            Assert.That(c128.ReadVideoMemory(0x2000), Is.EqualTo(0x11), "processor in block 1, VIC still in block 0");
        }

        /// <summary>
        /// The common RAM areas are for the processor only: with 16 KB common RAM at the bottom
        /// and the VIC in block 1, the VIC still reads block 1 at <c>$2000</c>.
        /// </summary>
        [Test]
        public void Vic_IgnoresCommonRam()
        {
            C128Machine c128 = NewMachine();

            c128.Poke(0xFF00, AllRamBlock0);
            c128.Poke(0x2000, 0x11);
            c128.Poke(0xFF00, AllRamBlock1);
            c128.Poke(0x2000, 0x22);          // no common RAM yet: this is block 1

            // VIC block 1, 16 KB common RAM at the bottom (bits 0-1 = 11, bit 2 = 1).
            SetVicBlock(c128, VicBlock1 | 0x07);
            c128.Poke(0xFF00, AllRamBlock1);
            Assert.That(c128.Peek(0x2000), Is.EqualTo(0x11), "the processor sees common RAM (block 0) at $2000");
            Assert.That(c128.ReadVideoMemory(0x2000), Is.EqualTo(0x22), "the VIC sees block 1 at $2000");
        }

        /// <summary>
        /// Item b, native mode, block 0: a byte the processor writes to <c>$D000</c> with the I/O
        /// chips banked out is the byte the VIC fetches from <c>$D000</c>.
        /// </summary>
        [Test]
        public void Native_CpuWriteAtD000WithIoOut_Block0_IsWhatTheVicFetches()
        {
            C128Machine c128 = NewMachine();
            SetVicBankToC000(c128);
            SetVicBlock(c128, VicBlock0);

            c128.Poke(0xFF00, AllRamBlock0);
            c128.Poke(0xD000, 0xA5);
            c128.Poke(0xDFFF, 0x5A);

            Assert.That(c128.Peek(0xD000), Is.EqualTo(0xA5), "the processor reads its byte back");
            // VIC bank at $C000: VIC address $1000 is $D000, $1FFF is $DFFF.
            Assert.That(c128.ReadVideoMemory(0x1000), Is.EqualTo(0xA5), "the VIC fetches the same RAM at $D000");
            Assert.That(c128.ReadVideoMemory(0x1FFF), Is.EqualTo(0x5A), "the VIC fetches the same RAM at $DFFF");
        }

        /// <summary>The same in block 1 (processor and VIC both in block 1).</summary>
        [Test]
        public void Native_CpuWriteAtD000WithIoOut_Block1_IsWhatTheVicFetches()
        {
            C128Machine c128 = NewMachine();
            SetVicBankToC000(c128);

            c128.Poke(0xFF00, AllRamBlock0);
            c128.Poke(0xD000, 0x10);          // block 0 gets another value
            c128.Poke(0xFF00, AllRamBlock1);
            c128.Poke(0xD000, 0xB6);

            SetVicBlock(c128, VicBlock1);
            Assert.That(c128.ReadVideoMemory(0x1000), Is.EqualTo(0xB6), "VIC in block 1 fetches block 1's $D000");
            SetVicBlock(c128, VicBlock0);
            Assert.That(c128.ReadVideoMemory(0x1000), Is.EqualTo(0x10), "VIC in block 0 fetches block 0's $D000");
        }

        /// <summary>
        /// A write to an I/O register does not reach the RAM under it (C64 PLA equations: RAM is
        /// off for every access that selects the I/O chips). <c>$D020</c> is the VIC border colour.
        /// </summary>
        [Test]
        public void Native_WriteToAnIoRegister_LeavesTheRamUnderItAlone()
        {
            C128Machine c128 = NewMachine();
            SetVicBankToC000(c128);
            SetVicBlock(c128, VicBlock0);

            c128.Poke(0xFF00, AllRamBlock0);
            c128.Poke(0xD020, 0xC3);          // RAM under the border colour register

            c128.Poke(0xFF00, IoInBlock0);
            c128.Poke(0xD020, 0x05);          // the register itself

            Assert.That(c128.Peek(0xD020) & 0x0F, Is.EqualTo(0x05), "the register took the write");
            c128.Poke(0xFF00, AllRamBlock0);
            Assert.That(c128.Peek(0xD020), Is.EqualTo(0xC3), "the RAM under the register is unchanged");
            Assert.That(c128.ReadVideoMemory(0x1020), Is.EqualTo(0xC3), "and the VIC fetches that RAM");
        }

        /// <summary>
        /// Item b, C64 mode: with the 6510 port at <c>$34</c> (RAM everywhere) the processor
        /// writes and reads RAM at <c>$D000</c>, the VIC fetches the same byte, and it is the RAM
        /// native mode calls block 0 <c>$D000</c>.
        /// </summary>
        [Test]
        public void C64Mode_RamUnderIo_IsOneRamForCpuAndVic()
        {
            C128Machine c128 = NewMachine();

            // Native mode first: mark block 0 $D000 so the test can tell it is the same RAM.
            c128.Poke(0xFF00, AllRamBlock0);
            c128.Poke(0xD000, 0x77);
            c128.Poke(0xFF00, 0x00);

            Assert.That(c128.EnterC64Mode(), Is.True, "C64 mode must be available");
            SetVicBankC64(c128);

            c128.Poke(0x0000, 0x2F);          // port direction: bits 0-2 outputs (C64 default)
            c128.Poke(0x0001, 0x34);          // LORAM = HIRAM = CHAREN = 0: RAM at $D000
            Assert.That(c128.Peek(0xD000), Is.EqualTo(0x77), "C64 mode sees the RAM native mode wrote at block 0 $D000");

            c128.Poke(0xD000, 0xE1);
            Assert.That(c128.Peek(0xD000), Is.EqualTo(0xE1), "the processor reads its byte back");
            Assert.That(c128.ReadVideoMemory(0x1000), Is.EqualTo(0xE1), "the VIC fetches the same RAM");

            // I/O in: a register write must not change the RAM under it.
            c128.Poke(0x0001, 0x37);
            c128.Poke(0xD000, 0x42);          // VIC register 0 (sprite 0 x)
            c128.Poke(0x0001, 0x34);
            Assert.That(c128.Peek(0xD000), Is.EqualTo(0xE1), "the RAM under the register is unchanged");
        }

        // C64 mode: VIC bank $C000 through CIA2 (I/O is in with the port at $37).
        private static void SetVicBankC64(C128Machine c128)
        {
            c128.Poke(0x0000, 0x2F);
            c128.Poke(0x0001, 0x37);
            c128.Poke(0xDD02, 0x03);
            c128.Poke(0xDD00, 0x00);
        }
    }
}
