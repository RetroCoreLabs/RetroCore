//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Machines.ND100.Tests.ControllerOctobus
{
    /// <summary>
    /// Decode tests for <see cref="BdioRecord"/> - the byte-verified BDIO message
    /// record the SINTRAN in-kernel DOMINO driver builds in shared MPM.
    /// </summary>
    /// <remarks>
    /// Field offsets and function codes are byte-verified in
    /// NDInsight domino-nucleus-io/BDIO-DOMINO-DRIVER-CARVE.md; these tests pin
    /// the C# decode to those offsets so a future refactor cannot silently drift.
    /// </remarks>
    [TestFixture]
    public class BdioRecordTests
    {
        /// <summary>
        /// Build a record buffer with the verified fields set at their carved
        /// word offsets (all ND doubles high-word-first). Everything else is 0.
        /// </summary>
        private static ushort[] BuildRecord(ushort function, uint diskBlock, uint memoryByte, uint pages, uint pool)
        {
            ushort[] w = new ushort[BdioRecord.MinWords];

            w[BdioRecord.WordDsCmd] = function;

            PutDouble(w, BdioRecord.WordDsTbl, diskBlock);
            PutDouble(w, BdioRecord.WordDmyAd, memoryByte);
            PutDouble(w, BdioRecord.WordDnrPg, pages);
            PutDouble(w, BdioRecord.WordDxPoo, pool);
            return w;
        }

        private static void PutDouble(ushort[] w, int wordIndex, uint value)
        {
            w[wordIndex] = (ushort)(value >> 16);      // high word first (big-endian double)
            w[wordIndex + 1] = (ushort)(value & 0xFFFF);
        }

        [SetUp]
        public void Setup()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
        }

        [Test]
        public void Decodes_Write_Function_And_All_Fields()
        {
            // 167B write, disk block 0x00012345, memory byte 0x80042000 (bit 31),
            // 3 pages, pool index 0x00010002.
            ushort[] w = BuildRecord(0x77, 0x00012345, 0x80042000, 3, 0x00010002);

            BdioRecord r = BdioRecord.Decode(w);

            Assert.That(r.Function, Is.EqualTo(BdioFunction.Write));
            Assert.That(r.DiskBlockAddress, Is.EqualTo(0x00012345u));
            Assert.That(r.MemoryByteAddress, Is.EqualTo(0x80042000u), "DMYAD kept verbatim incl bit 31");
            Assert.That(r.PageCount, Is.EqualTo(3u));
            Assert.That(r.PoolIndex, Is.EqualTo(0x00010002u));
        }

        [Test]
        public void Decodes_Read_Function()
        {
            ushort[] w = BuildRecord(0x76, 0, 0x80000000, 1, 0);
            BdioRecord r = BdioRecord.Decode(w);
            Assert.That(r.Function, Is.EqualTo(BdioFunction.Read), "166B = Read");
        }

        [Test]
        public void Decodes_Compare_Function()
        {
            ushort[] w = BuildRecord(0x8B, 0, 0x80000000, 1, 0);
            BdioRecord r = BdioRecord.Decode(w);
            Assert.That(r.Function, Is.EqualTo(BdioFunction.Compare), "213B = Compare");
        }

        [Test]
        public void Double_Is_High_Word_First()
        {
            // Disk block 0x11112222: high word 0x1111 must land at WordDsTbl,
            // low word 0x2222 at WordDsTbl+1 - the big-endian double order.
            ushort[] w = BuildRecord(0x76, 0x11112222, 0x80000000, 1, 0);
            Assert.That(w[BdioRecord.WordDsTbl], Is.EqualTo(0x1111));
            Assert.That(w[BdioRecord.WordDsTbl + 1], Is.EqualTo(0x2222));

            BdioRecord r = BdioRecord.Decode(w);
            Assert.That(r.DiskBlockAddress, Is.EqualTo(0x11112222u));
        }

        [Test]
        public void Unknown_Function_Code_Decodes_As_Raw_Value()
        {
            // A function the enum does not name must not throw - it decodes to the
            // raw DSCMD value cast to the enum, so the engine can reject it later.
            ushort[] w = BuildRecord(0x00FF, 0, 0x80000000, 1, 0);
            BdioRecord r = BdioRecord.Decode(w);
            Assert.That((ushort)r.Function, Is.EqualTo(0x00FF));
        }

        [Test]
        public void Too_Short_Buffer_Throws()
        {
            ushort[] tooShort = new ushort[BdioRecord.MinWords - 1];
            Assert.Throws<ArgumentException>(() => BdioRecord.Decode(tooShort));
        }
    }
}
