//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// AUDIT (2026-08-21): the STRING / byte-move family, microword engine vs
    /// the functional CpuND500, hunting an off-by-one / byte-order /
    /// termination defect behind a scrambled user name ("SYSTEM" printed as
    /// "YSTSMS ..."). ND text is packed 2 chars per 16-bit BIG-ENDIAN word, so
    /// a byte-within-word selection fault shows up as exactly that scramble.
    ///
    /// These tests are DIAGNOSTIC pins, not a proof of correctness: they cover
    /// the cases listed in each method's summary and nothing else.
    /// </summary>
    [TestFixture]
    public class StringFamilyAuditTests
    {
        // ---- Shared test memory layout (all below 0x10000 - the oracle's
        // ArrayMicroMemory is 64 KB). ----
        private const uint SrcDesc = 0x5800;        // {count, base}
        private const uint DstDesc = 0x5810;        // {count, base}
        private const uint SrcData = 0x6000;
        private const uint DstData = 0x6100;

        // "SYSTEM" packed big-endian, 2 chars per 16-bit word:
        //   word0 = 'S''Y''S''T' = 0x53595354, half = 'E''M' = 0x454D
        private const uint SystWord = 0x53595354;
        private const uint EmHalf = 0x454D;

        /// <summary>
        /// Which string / byte-move opcodes the microword DISPATCH MAP claims,
        /// and at what grade. Pure reporting - it asserts nothing but the fact
        /// that SMOVE is claimed, so the printout is the deliverable.
        /// </summary>
        [Test]
        public void StringFamily_DispatchCoverage_Report()
        {
            (int Opcode, string Name)[] family =
            {
                (0xFD66, "BI SMOVE"), (0xFD67, "BY SMOVE"), (0xFD68, "H SMOVE"),
                (0xFD69, "W SMOVE"), (0xFD6A, "F SMOVE"), (0xFD6B, "D SMOVE"),
                (0xFD72, "SMVWH"), (0xFD73, "SMVUN"), (0xFD74, "SMVTR"), (0xFD75, "SMVTU"),
                (0xFD76, "BI SMOVN"), (0xFD77, "BY SMOVN"), (0xFD78, "H SMOVN"),
                (0xFD79, "W SMOVN"), (0xFD7A, "F SMOVN"), (0xFD7B, "D SMOVN"),
                (0xFD7C, "BI1 SFILL"), (0xFD80, "BY1 SFILL"), (0xFD84, "H1 SFILL"),
                (0xFD88, "W1 SFILL"), (0xFD8C, "F1 SFILL"), (0xFD90, "D1 SFILL"),
                (0xFD94, "BI1 SFILLN"), (0xFD98, "BY1 SFILLN"), (0xFD9C, "H1 SFILLN"),
                (0xFDA0, "W1 SFILLN"), (0xFDA4, "F1 SFILLN"), (0xFDA8, "D1 SFILLN"),
                (0xFDAC, "SCOMP"), (0xFDAD, "SCOTR"), (0xFDAE, "SSKIP"),
                (0xFDB1, "SSCAN"), (0xFDB2, "SSPAN"), (0xFDB3, "SMATCH"),
                (0xFDB4, "SSPAR"), (0xFDB5, "SCHPAR"),
                (0xFDBE, "SCOPA"), (0xFDBF, "SCOPT"),
                (0xFD20, "BY BMOVE"), (0xFE78, "H BMOVE"), (0xFE79, "W BMOVE"),
                (0xFE7A, "F BMOVE"), (0xFE7B, "D BMOVE"),
                (0xFFFC, "SCPUNO"),
            };

            for (int i = 0; i < family.Length; i++)
            {
                MapRow row = DispatchMap500.Lookup(family[i].Opcode);
                TestContext.Out.WriteLine(
                    $"{family[i].Name,-12} 0x{family[i].Opcode:X4}  entry={System.Convert.ToString(row.Entry, 8)}B  grade={row.Grade}");
            }

            Assert.That(DispatchMap500.Lookup(0xFD67).Grade,
                Is.Not.EqualTo(MapGrade.Unmapped), "BY SMOVE must be claimed by the map");
        }

        /// <summary>
        /// BY SMOVE of the six bytes "SYSTEM" (count 6 -> count 6). Checks BOTH
        /// that the two engines agree AND that the microword engine actually
        /// lands the bytes in ND big-endian order - a byte-within-word swap
        /// would spell "YSTSME".
        /// </summary>
        [Test]
        public void Smove_By_SystemSixBytes_LandsBigEndianAndBothEnginesAgree()
        {
            byte[] code =
            {
                0xFD, 0x67,                                 // BY SMOVE
                0xC4, 0x00, 0x00, 0x58, 0x00,               // absolute SrcDesc
                0xC4, 0x00, 0x00, 0x58, 0x10,               // absolute DstDesc
            };
            OracleState seed = new OracleState();
            seed.X[0] = 0;                                  // I1 = source index
            seed.X[1] = 0;                                  // I2 = dest index

            OracleRunner.MemCell[] memSeed =
            {
                new OracleRunner.MemCell(SrcDesc, 4, 6),
                new OracleRunner.MemCell(SrcDesc + 4, 4, SrcData),
                new OracleRunner.MemCell(DstDesc, 4, 6),
                new OracleRunner.MemCell(DstDesc + 4, 4, DstData),
                new OracleRunner.MemCell(SrcData, 4, SystWord),
                new OracleRunner.MemCell(SrcData + 4, 2, EmHalf),
                new OracleRunner.MemCell(DstData, 4, 0),
                new OracleRunner.MemCell(DstData + 4, 2, 0),
                new OracleRunner.MemCell(DstData + 6, 2, 0xBEEF),   // sentinel past the string
            };
            OracleRunner.MemCell[] memCheck =
            {
                new OracleRunner.MemCell(DstData, 4, 0),
                new OracleRunner.MemCell(DstData + 4, 2, 0),
                new OracleRunner.MemCell(DstData + 6, 2, 0),
            };

            OracleRunner.RunMicroOnly(code, seed, memSeed, memCheck, out uint[] mv, budgetOverride: 4000);
            TestContext.Out.WriteLine(
                $"micro dest: {mv[0]:X8} {mv[1]:X4} sentinel={mv[2]:X4} -> \"{Decode(mv[0], mv[1])}\"");
            Assert.That(mv[0], Is.EqualTo(SystWord), "dest word 0 = 'SYST' big-endian");
            Assert.That(mv[1], Is.EqualTo(EmHalf), "dest half = 'EM' big-endian");
            Assert.That(mv[2], Is.EqualTo(0xBEEFu), "the halfword past the 6-byte string is untouched");

            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, memSeed, memCheck, budgetOverride: 4000);
            TestContext.Out.WriteLine($"outcome={r.Outcome} diff={r.Diff}");
            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Match),
                $"BY SMOVE of \"SYSTEM\": {r.Diff}");
        }

        /// <summary>
        /// H SMOVE of the three halfwords that hold "SYSTEM": the byte-order
        /// axis. A high/low byte selection fault inside a 16-bit element move
        /// is exactly the reported scramble.
        /// </summary>
        [Test]
        public void Smove_H_SystemThreeHalfwords_LandsBigEndianAndBothEnginesAgree()
        {
            byte[] code =
            {
                0xFD, 0x68,                                 // H SMOVE
                0xC4, 0x00, 0x00, 0x58, 0x00,
                0xC4, 0x00, 0x00, 0x58, 0x10,
            };
            OracleState seed = new OracleState();

            OracleRunner.MemCell[] memSeed =
            {
                new OracleRunner.MemCell(SrcDesc, 4, 3),
                new OracleRunner.MemCell(SrcDesc + 4, 4, SrcData),
                new OracleRunner.MemCell(DstDesc, 4, 3),
                new OracleRunner.MemCell(DstDesc + 4, 4, DstData),
                new OracleRunner.MemCell(SrcData, 4, SystWord),
                new OracleRunner.MemCell(SrcData + 4, 2, EmHalf),
                new OracleRunner.MemCell(DstData, 4, 0),
                new OracleRunner.MemCell(DstData + 4, 2, 0),
                new OracleRunner.MemCell(DstData + 6, 2, 0xBEEF),
            };
            OracleRunner.MemCell[] memCheck =
            {
                new OracleRunner.MemCell(DstData, 4, 0),
                new OracleRunner.MemCell(DstData + 4, 2, 0),
                new OracleRunner.MemCell(DstData + 6, 2, 0),
            };

            OracleRunner.RunMicroOnly(code, seed, memSeed, memCheck, out uint[] mv, budgetOverride: 4000);
            TestContext.Out.WriteLine(
                $"micro dest: {mv[0]:X8} {mv[1]:X4} sentinel={mv[2]:X4} -> \"{Decode(mv[0], mv[1])}\"");
            Assert.That(mv[0], Is.EqualTo(SystWord), "H SMOVE keeps 'SYST' big-endian");
            Assert.That(mv[1], Is.EqualTo(EmHalf), "H SMOVE keeps 'EM' big-endian");
            Assert.That(mv[2], Is.EqualTo(0xBEEFu), "the halfword past the string is untouched");

            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, memSeed, memCheck, budgetOverride: 4000);
            TestContext.Out.WriteLine($"outcome={r.Outcome} diff={r.Diff}");
            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Match), $"H SMOVE: {r.Diff}");
        }

        /// <summary>
        /// BY SMOVE where the DESTINATION is one element SHORTER than the
        /// source (6 -> 5): the count/termination off-by-one axis. Exactly 5
        /// bytes must land, the 6th destination position must survive, and
        /// I1/I2 plus the K flag must agree between the engines.
        /// </summary>
        [Test]
        public void Smove_By_DestShorterThanSource_StopsAtDestEnd()
        {
            byte[] code =
            {
                0xFD, 0x67,
                0xC4, 0x00, 0x00, 0x58, 0x00,
                0xC4, 0x00, 0x00, 0x58, 0x10,
            };
            OracleState seed = new OracleState();

            OracleRunner.MemCell[] memSeed =
            {
                new OracleRunner.MemCell(SrcDesc, 4, 6),
                new OracleRunner.MemCell(SrcDesc + 4, 4, SrcData),
                new OracleRunner.MemCell(DstDesc, 4, 5),            // dest holds only 5
                new OracleRunner.MemCell(DstDesc + 4, 4, DstData),
                new OracleRunner.MemCell(SrcData, 4, SystWord),
                new OracleRunner.MemCell(SrcData + 4, 2, EmHalf),
                new OracleRunner.MemCell(DstData, 4, 0),
                new OracleRunner.MemCell(DstData + 4, 1, 0xAA),     // the 6th slot - must survive
                new OracleRunner.MemCell(DstData + 5, 1, 0xBB),
            };
            OracleRunner.MemCell[] memCheck =
            {
                new OracleRunner.MemCell(DstData, 4, 0),
                new OracleRunner.MemCell(DstData + 4, 1, 0),
                new OracleRunner.MemCell(DstData + 5, 1, 0),
            };

            OracleRunner.RunMicroOnly(code, seed, memSeed, memCheck, out uint[] mv, budgetOverride: 4000);
            TestContext.Out.WriteLine($"micro dest: {mv[0]:X8} b4={mv[1]:X2} b5={mv[2]:X2}");
            Assert.That(mv[0], Is.EqualTo(SystWord), "the first 4 bytes are 'SYST'");
            Assert.That(mv[1], Is.EqualTo(0x45u), "the 5th byte is 'E' - the last one the dest can hold");
            Assert.That(mv[2], Is.EqualTo(0xBBu), "the 6th byte position is NOT written - dest count is 5");

            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, memSeed, memCheck, budgetOverride: 4000);
            TestContext.Out.WriteLine($"outcome={r.Outcome} diff={r.Diff}");
            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Match),
                $"BY SMOVE dest-full termination: {r.Diff}");
        }

        /// <summary>
        /// BY SMOVE starting at a NON-ZERO I1/I2 (source index 2, dest index
        /// 1): the index-register / stride axis. "SYSTEM" from element 2 is
        /// "STEM", landing at dest[1..4].
        /// </summary>
        [Test]
        public void Smove_By_NonZeroStartIndex_BothEnginesAgree()
        {
            byte[] code =
            {
                0xFD, 0x67,
                0xC4, 0x00, 0x00, 0x58, 0x00,
                0xC4, 0x00, 0x00, 0x58, 0x10,
            };
            OracleState seed = new OracleState();
            seed.X[0] = 2;              // I1
            seed.X[1] = 1;              // I2

            OracleRunner.MemCell[] memSeed =
            {
                new OracleRunner.MemCell(SrcDesc, 4, 6),
                new OracleRunner.MemCell(SrcDesc + 4, 4, SrcData),
                new OracleRunner.MemCell(DstDesc, 4, 6),
                new OracleRunner.MemCell(DstDesc + 4, 4, DstData),
                new OracleRunner.MemCell(SrcData, 4, SystWord),
                new OracleRunner.MemCell(SrcData + 4, 2, EmHalf),
                new OracleRunner.MemCell(DstData, 4, 0x11223344),
                new OracleRunner.MemCell(DstData + 4, 2, 0x5566),
            };
            OracleRunner.MemCell[] memCheck =
            {
                new OracleRunner.MemCell(DstData, 4, 0),
                new OracleRunner.MemCell(DstData + 4, 2, 0),
            };

            OracleRunner.RunMicroOnly(code, seed, memSeed, memCheck, out uint[] mv, budgetOverride: 4000);
            TestContext.Out.WriteLine($"micro dest: {mv[0]:X8} {mv[1]:X4}");
            // dest[0] untouched (0x11), dest[1..4] = 'S''T''E''M'
            Assert.That(mv[0], Is.EqualTo(0x11535445u), "dest[0] untouched, dest[1..3] = 'S','T','E'");
            Assert.That(mv[1] >> 8, Is.EqualTo(0x4Du), "dest[4] = 'M'");

            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, memSeed, memCheck, budgetOverride: 4000);
            TestContext.Out.WriteLine($"outcome={r.Outcome} diff={r.Diff}");
            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Match),
                $"BY SMOVE from a non-zero index: {r.Diff}");
        }

        /// <summary>
        /// BY1 SFILL over 5 bytes with 'X' (0x58): the fill-extent axis with a
        /// BYTE element (the existing StringBoundaryTests only pin the W
        /// variant, and only on the microword side).
        /// </summary>
        [Test]
        public void Sfill_By_FiveBytes_ExactExtentBothEnginesAgree()
        {
            byte[] code =
            {
                0xFD, 0x80,                                 // BY1 SFILL (fill value = R1/X[0])
                0xC4, 0x00, 0x00, 0x58, 0x00,               // absolute SrcDesc (the string descriptor)
            };
            OracleState seed = new OracleState();
            seed.X[0] = 0x58;                               // 'X'

            OracleRunner.MemCell[] memSeed =
            {
                new OracleRunner.MemCell(SrcDesc, 4, 5),
                new OracleRunner.MemCell(SrcDesc + 4, 4, DstData),
                new OracleRunner.MemCell(DstData - 1, 1, 0xC0),     // sentinel BEFORE
                new OracleRunner.MemCell(DstData, 4, 0),
                new OracleRunner.MemCell(DstData + 4, 1, 0),
                new OracleRunner.MemCell(DstData + 5, 1, 0xC1),     // sentinel AFTER
            };
            OracleRunner.MemCell[] memCheck =
            {
                new OracleRunner.MemCell(DstData - 1, 1, 0),
                new OracleRunner.MemCell(DstData, 4, 0),
                new OracleRunner.MemCell(DstData + 4, 1, 0),
                new OracleRunner.MemCell(DstData + 5, 1, 0),
            };

            OracleRunner.RunMicroOnly(code, seed, memSeed, memCheck, out uint[] mv, budgetOverride: 4000);
            TestContext.Out.WriteLine($"micro: before={mv[0]:X2} w={mv[1]:X8} b4={mv[2]:X2} after={mv[3]:X2}");
            Assert.That(mv[0], Is.EqualTo(0xC0u), "the byte BEFORE the fill is untouched");
            Assert.That(mv[1], Is.EqualTo(0x58585858u), "bytes 0-3 filled with 'X'");
            Assert.That(mv[2], Is.EqualTo(0x58u), "byte 4 filled - the last element");
            Assert.That(mv[3], Is.EqualTo(0xC1u), "the byte AFTER the fill is untouched");

            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, memSeed, memCheck, budgetOverride: 4000);
            TestContext.Out.WriteLine($"outcome={r.Outcome} diff={r.Diff}");
            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Match), $"BY1 SFILL: {r.Diff}");
        }

        /// <summary>
        /// BY BMOVE of the six bytes "SYSTEM" (src, dest, count = 6): the
        /// byte-move family's own byte-order and extent pin.
        /// </summary>
        [Test]
        public void Bmove_By_SystemSixBytes_BothEnginesAgree()
        {
            byte[] code =
            {
                0xFD, 0x20,                                 // BY BMOVE
                0xC4, 0x00, 0x00, 0x60, 0x00,               // src  = 0x6000
                0xC4, 0x00, 0x00, 0x61, 0x00,               // dest = 0x6100
                0x06,                                       // count = 6 (short constant)
            };
            OracleState seed = new OracleState();

            OracleRunner.MemCell[] memSeed =
            {
                new OracleRunner.MemCell(SrcData, 4, SystWord),
                new OracleRunner.MemCell(SrcData + 4, 2, EmHalf),
                new OracleRunner.MemCell(DstData, 4, 0),
                new OracleRunner.MemCell(DstData + 4, 2, 0),
                new OracleRunner.MemCell(DstData + 6, 2, 0xBEEF),
            };
            OracleRunner.MemCell[] memCheck =
            {
                new OracleRunner.MemCell(DstData, 4, 0),
                new OracleRunner.MemCell(DstData + 4, 2, 0),
                new OracleRunner.MemCell(DstData + 6, 2, 0),
            };

            OracleRunner.RunMicroOnly(code, seed, memSeed, memCheck, out uint[] mv, budgetOverride: 4000);
            TestContext.Out.WriteLine(
                $"micro dest: {mv[0]:X8} {mv[1]:X4} sentinel={mv[2]:X4} -> \"{Decode(mv[0], mv[1])}\"");
            Assert.That(mv[0], Is.EqualTo(SystWord), "BMOVE keeps 'SYST' big-endian");
            Assert.That(mv[1], Is.EqualTo(EmHalf), "BMOVE keeps 'EM' big-endian");
            Assert.That(mv[2], Is.EqualTo(0xBEEFu), "the halfword past the 6 bytes is untouched");

            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, memSeed, memCheck, budgetOverride: 4000);
            TestContext.Out.WriteLine($"outcome={r.Outcome} diff={r.Diff}");
            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Match), $"BY BMOVE: {r.Diff}");
        }

        /// <summary>
        /// H SMOVE with an ODD (unaligned) descriptor base on BOTH sides: the
        /// halfword element straddles the natural word boundary, which is where
        /// a big-endian packing assumption breaks first. Source "SYSTEM" sits at
        /// SrcData+1, destination at DstData+1.
        /// </summary>
        [Test]
        public void Smove_H_UnalignedBase_KeepsByteOrder()
        {
            byte[] code =
            {
                0xFD, 0x68,                                 // H SMOVE
                0xC4, 0x00, 0x00, 0x58, 0x00,
                0xC4, 0x00, 0x00, 0x58, 0x10,
            };
            OracleState seed = new OracleState();

            OracleRunner.MemCell[] memSeed =
            {
                new OracleRunner.MemCell(SrcDesc, 4, 3),
                new OracleRunner.MemCell(SrcDesc + 4, 4, SrcData + 1),      // ODD base
                new OracleRunner.MemCell(DstDesc, 4, 3),
                new OracleRunner.MemCell(DstDesc + 4, 4, DstData + 1),      // ODD base
                new OracleRunner.MemCell(SrcData + 1, 4, SystWord),
                new OracleRunner.MemCell(SrcData + 5, 2, EmHalf),
                new OracleRunner.MemCell(DstData, 1, 0xC0),                 // sentinel BEFORE
                new OracleRunner.MemCell(DstData + 1, 4, 0),
                new OracleRunner.MemCell(DstData + 5, 2, 0),
                new OracleRunner.MemCell(DstData + 7, 1, 0xC1),             // sentinel AFTER
            };
            OracleRunner.MemCell[] memCheck =
            {
                new OracleRunner.MemCell(DstData, 1, 0),
                new OracleRunner.MemCell(DstData + 1, 4, 0),
                new OracleRunner.MemCell(DstData + 5, 2, 0),
                new OracleRunner.MemCell(DstData + 7, 1, 0),
            };

            OracleRunner.RunMicroOnly(code, seed, memSeed, memCheck, out uint[] mv, budgetOverride: 4000);
            TestContext.Out.WriteLine(
                $"micro: before={mv[0]:X2} {mv[1]:X8} {mv[2]:X4} after={mv[3]:X2} -> \"{Decode(mv[1], mv[2])}\"");
            Assert.That(mv[1], Is.EqualTo(SystWord), "unaligned H SMOVE keeps 'SYST' big-endian");
            Assert.That(mv[2], Is.EqualTo(EmHalf), "unaligned H SMOVE keeps 'EM' big-endian");
            Assert.That(mv[0], Is.EqualTo(0xC0u), "the byte before the unaligned string is untouched");
            Assert.That(mv[3], Is.EqualTo(0xC1u), "the byte after the unaligned string is untouched");

            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, memSeed, memCheck, budgetOverride: 4000);
            TestContext.Out.WriteLine($"outcome={r.Outcome} diff={r.Diff}");
            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Match), $"unaligned H SMOVE: {r.Diff}");
        }

        /// <summary>
        /// W SMOVE of 3 words: the 4-byte stride axis (entry 000670B, AB,4IX).
        /// A stride of 1 instead of 4 would smear the words into each other,
        /// exactly the "S S S S S" tail of the reported scramble.
        /// </summary>
        [Test]
        public void Smove_W_ThreeWords_StrideIsFourBytes()
        {
            byte[] code =
            {
                0xFD, 0x69,                                 // W SMOVE
                0xC4, 0x00, 0x00, 0x58, 0x00,
                0xC4, 0x00, 0x00, 0x58, 0x10,
            };
            OracleState seed = new OracleState();

            OracleRunner.MemCell[] memSeed =
            {
                new OracleRunner.MemCell(SrcDesc, 4, 3),
                new OracleRunner.MemCell(SrcDesc + 4, 4, SrcData),
                new OracleRunner.MemCell(DstDesc, 4, 3),
                new OracleRunner.MemCell(DstDesc + 4, 4, DstData),
                new OracleRunner.MemCell(SrcData, 4, 0x53595354),           // "SYST"
                new OracleRunner.MemCell(SrcData + 4, 4, 0x454D2020),       // "EM  "
                new OracleRunner.MemCell(SrcData + 8, 4, 0xDEADBEEF),
                new OracleRunner.MemCell(DstData, 4, 0),
                new OracleRunner.MemCell(DstData + 4, 4, 0),
                new OracleRunner.MemCell(DstData + 8, 4, 0),
                new OracleRunner.MemCell(DstData + 12, 4, 0xCAFEBABE),      // sentinel
            };
            OracleRunner.MemCell[] memCheck =
            {
                new OracleRunner.MemCell(DstData, 4, 0),
                new OracleRunner.MemCell(DstData + 4, 4, 0),
                new OracleRunner.MemCell(DstData + 8, 4, 0),
                new OracleRunner.MemCell(DstData + 12, 4, 0),
            };

            OracleRunner.RunMicroOnly(code, seed, memSeed, memCheck, out uint[] mv, budgetOverride: 4000);
            TestContext.Out.WriteLine($"micro: {mv[0]:X8} {mv[1]:X8} {mv[2]:X8} sentinel={mv[3]:X8}");
            Assert.That(mv[0], Is.EqualTo(0x53595354u), "word 0");
            Assert.That(mv[1], Is.EqualTo(0x454D2020u), "word 1 - stride is 4, not 1");
            Assert.That(mv[2], Is.EqualTo(0xDEADBEEFu), "word 2");
            Assert.That(mv[3], Is.EqualTo(0xCAFEBABEu), "the word past the string is untouched");

            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, memSeed, memCheck, budgetOverride: 4000);
            TestContext.Out.WriteLine($"outcome={r.Outcome} diff={r.Diff}");
            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Match), $"W SMOVE: {r.Diff}");
        }

        /// <summary>
        /// BY SMOVE where the SOURCE is shorter than the destination (4 -> 6):
        /// the source-exhausted termination arm (K := 0), the other half of the
        /// off-by-one axis. Only 4 bytes may land.
        /// </summary>
        [Test]
        public void Smove_By_SourceShorterThanDest_StopsAtSourceEnd()
        {
            byte[] code =
            {
                0xFD, 0x67,
                0xC4, 0x00, 0x00, 0x58, 0x00,
                0xC4, 0x00, 0x00, 0x58, 0x10,
            };
            OracleState seed = new OracleState();
            seed.K = 1;                     // stale K=1 must be CLEARED by the source-exhausted arm

            OracleRunner.MemCell[] memSeed =
            {
                new OracleRunner.MemCell(SrcDesc, 4, 4),
                new OracleRunner.MemCell(SrcDesc + 4, 4, SrcData),
                new OracleRunner.MemCell(DstDesc, 4, 6),
                new OracleRunner.MemCell(DstDesc + 4, 4, DstData),
                new OracleRunner.MemCell(SrcData, 4, SystWord),
                new OracleRunner.MemCell(SrcData + 4, 2, EmHalf),
                new OracleRunner.MemCell(DstData, 4, 0),
                new OracleRunner.MemCell(DstData + 4, 2, 0xD1D2),           // slots 4/5 - must survive
            };
            OracleRunner.MemCell[] memCheck =
            {
                new OracleRunner.MemCell(DstData, 4, 0),
                new OracleRunner.MemCell(DstData + 4, 2, 0),
            };

            OracleRunner.RunMicroOnly(code, seed, memSeed, memCheck, out uint[] mv, budgetOverride: 4000);
            TestContext.Out.WriteLine($"micro: {mv[0]:X8} tail={mv[1]:X4}");
            Assert.That(mv[0], Is.EqualTo(SystWord), "the 4 source bytes land");
            Assert.That(mv[1], Is.EqualTo(0xD1D2u), "dest slots 4/5 are NOT written - the source ran out");

            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, memSeed, memCheck, budgetOverride: 4000);
            TestContext.Out.WriteLine($"outcome={r.Outcome} diff={r.Diff} funcK={r.Functional?.K} microK={r.Micro?.K}");
            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Match),
                $"BY SMOVE source-exhausted termination: {r.Diff}");
        }

        /// <summary>
        /// H1 SFILL over 3 halfwords with 0x2020 (two spaces): the fill path's
        /// halfword byte-order and extent.
        /// </summary>
        [Test]
        public void Sfill_H_ThreeHalfwords_ExactExtentBothEnginesAgree()
        {
            byte[] code =
            {
                0xFD, 0x84,                                 // H1 SFILL
                0xC4, 0x00, 0x00, 0x58, 0x00,
            };
            OracleState seed = new OracleState();
            seed.X[0] = 0x2020;

            OracleRunner.MemCell[] memSeed =
            {
                new OracleRunner.MemCell(SrcDesc, 4, 3),
                new OracleRunner.MemCell(SrcDesc + 4, 4, DstData),
                new OracleRunner.MemCell(DstData - 2, 2, 0xC0C0),
                new OracleRunner.MemCell(DstData, 4, 0),
                new OracleRunner.MemCell(DstData + 4, 2, 0),
                new OracleRunner.MemCell(DstData + 6, 2, 0xC1C1),
            };
            OracleRunner.MemCell[] memCheck =
            {
                new OracleRunner.MemCell(DstData - 2, 2, 0),
                new OracleRunner.MemCell(DstData, 4, 0),
                new OracleRunner.MemCell(DstData + 4, 2, 0),
                new OracleRunner.MemCell(DstData + 6, 2, 0),
            };

            OracleRunner.RunMicroOnly(code, seed, memSeed, memCheck, out uint[] mv, budgetOverride: 4000);
            TestContext.Out.WriteLine($"micro: before={mv[0]:X4} {mv[1]:X8} {mv[2]:X4} after={mv[3]:X4}");
            Assert.That(mv[0], Is.EqualTo(0xC0C0u), "the halfword before the fill is untouched");
            Assert.That(mv[1], Is.EqualTo(0x20202020u), "halfwords 0/1 filled");
            Assert.That(mv[2], Is.EqualTo(0x2020u), "halfword 2 filled - the last element");
            Assert.That(mv[3], Is.EqualTo(0xC1C1u), "the halfword after the fill is untouched");

            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, memSeed, memCheck, budgetOverride: 4000);
            TestContext.Out.WriteLine($"outcome={r.Outcome} diff={r.Diff}");
            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Match), $"H1 SFILL: {r.Diff}");
        }

        /// <summary>
        /// BY BMOVE with OVERLAPPING regions, destination one byte ABOVE the
        /// source (the classic memmove direction test): "SYSTEM" at SrcData
        /// copied to SrcData+1, 6 bytes. Forward copying smears 'S' across the
        /// whole span ("SSSSSSS") - which is precisely the tail pattern in the
        /// reported scramble - so this pins which direction each engine picks.
        /// </summary>
        [Test]
        public void Bmove_By_OverlapDestAboveSource_DirectionPin()
        {
            byte[] code =
            {
                0xFD, 0x20,                                 // BY BMOVE
                0xC4, 0x00, 0x00, 0x60, 0x00,               // src  = 0x6000
                0xC4, 0x00, 0x00, 0x60, 0x01,               // dest = 0x6001 (overlaps)
                0x06,                                       // count = 6
            };
            OracleState seed = new OracleState();

            OracleRunner.MemCell[] memSeed =
            {
                new OracleRunner.MemCell(SrcData, 4, SystWord),
                new OracleRunner.MemCell(SrcData + 4, 2, EmHalf),
                new OracleRunner.MemCell(SrcData + 6, 2, 0x2020),
            };
            OracleRunner.MemCell[] memCheck =
            {
                new OracleRunner.MemCell(SrcData, 4, 0),
                new OracleRunner.MemCell(SrcData + 4, 4, 0),
            };

            OracleRunner.RunMicroOnly(code, seed, memSeed, memCheck, out uint[] mv, budgetOverride: 4000);
            TestContext.Out.WriteLine(
                $"micro: {mv[0]:X8} {mv[1]:X8} -> \"{Decode(mv[0], mv[1] >> 16)}{Vis((byte)(mv[1] >> 8))}{Vis((byte)mv[1])}\"");

            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, memSeed, memCheck, budgetOverride: 4000);
            TestContext.Out.WriteLine($"outcome={r.Outcome} diff={r.Diff}");
            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Match),
                $"BY BMOVE overlap direction: {r.Diff}");
        }

        /// <summary>
        /// FINDING (2026-08-21): BY SMOVN END-ALIGNS its destination whenever
        /// the SOURCE descriptor's base address is numerically ABOVE the
        /// destination's - the exact "reverse copy when
        /// sourceDesc.BaseAddress &gt; destDesc.BaseAddress" branch that
        /// Smove.cs (lines 81-95) documents as WRONG and removed, still live in
        /// Smovn.cs lines 83-110.
        ///
        /// The case: move 6 bytes "SYSTEM" (source at 0x6100) into a 16-byte
        /// space-filled buffer at 0x6000, m = 6, I1 = I2 = 0. SMOVN's own
        /// operation pseudocode (Smovn.cs line 29-35) says S(I1) -&gt; D(I2)
        /// forward from the index registers, so the name belongs at
        /// buffer[0..5]. The reverse branch instead computes
        /// destIdx = endDestIndex - 1 - k and lands it at buffer[10..15].
        ///
        /// This runs on the FUNCTIONAL CpuND500 only: SMOVN (0xFD76-0xFD7B) is
        /// UNMAPPED in the microword dispatch map, so no differential run is
        /// possible - see StringFamily_DispatchCoverage_Report.
        /// </summary>
        [Test]
        public void Smovn_By_SourceBaseAboveDest_EndAlignsTheDestination_FINDING()
        {
            const uint SrcHi = 0x6100;      // source base ABOVE...
            const uint DstLo = 0x6000;      // ...the destination base -> the reverse branch

            byte[] code =
            {
                0xFD, 0x77,                                 // BY SMOVN
                0xC4, 0x00, 0x00, 0x58, 0x00,               // absolute SrcDesc
                0xC4, 0x00, 0x00, 0x58, 0x10,               // absolute DstDesc
                0x06,                                       // m = 6
            };
            OracleState seed = new OracleState();

            OracleRunner.MemCell[] memSeed =
            {
                new OracleRunner.MemCell(SrcDesc, 4, 6),
                new OracleRunner.MemCell(SrcDesc + 4, 4, SrcHi),
                new OracleRunner.MemCell(DstDesc, 4, 16),           // a 16-byte line buffer
                new OracleRunner.MemCell(DstDesc + 4, 4, DstLo),
                new OracleRunner.MemCell(SrcHi, 4, SystWord),
                new OracleRunner.MemCell(SrcHi + 4, 2, EmHalf),
                new OracleRunner.MemCell(DstLo, 4, 0x20202020),     // the buffer, space-filled
                new OracleRunner.MemCell(DstLo + 4, 4, 0x20202020),
                new OracleRunner.MemCell(DstLo + 8, 4, 0x20202020),
                new OracleRunner.MemCell(DstLo + 12, 4, 0x20202020),
            };
            OracleRunner.MemCell[] memCheck =
            {
                new OracleRunner.MemCell(DstLo, 4, 0),
                new OracleRunner.MemCell(DstLo + 4, 4, 0),
                new OracleRunner.MemCell(DstLo + 8, 4, 0),
                new OracleRunner.MemCell(DstLo + 12, 4, 0),
            };

            OracleState end = OracleRunner.RunFunctionalOnly(code, seed, memSeed, memCheck, out uint[] fv);
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < fv.Length; i++)
            {
                sb.Append(Vis((byte)(fv[i] >> 24))).Append(Vis((byte)(fv[i] >> 16)))
                  .Append(Vis((byte)(fv[i] >> 8))).Append(Vis((byte)fv[i]));
            }
            TestContext.Out.WriteLine(
                $"functional buffer: {fv[0]:X8} {fv[1]:X8} {fv[2]:X8} {fv[3]:X8} -> \"{sb}\"  I1={end.X[0]} I2={end.X[1]}");

            // The microword side cannot answer at all - record that.
            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, memSeed, memCheck, budgetOverride: 4000);
            TestContext.Out.WriteLine($"microword outcome={r.Outcome} {r.UnsupportedReason}{r.Diff}");

            // THE DEFECT, pinned as OBSERVED (not as the desired behaviour):
            // the name lands at buffer[10..15] instead of buffer[0..5].
            Assert.That(fv[0], Is.EqualTo(0x20202020u),
                "OBSERVED DEFECT: buffer[0..3] is still spaces - the moved name did not land at I2 = 0");
            Assert.That(fv[3], Is.Not.EqualTo(0x20202020u),
                "OBSERVED DEFECT: the name was END-ALIGNED into the tail of the destination");
            Assert.That(sb.ToString(), Is.EqualTo("          SYSTEM"),
                "OBSERVED DEFECT: SMOVN end-aligned \"SYSTEM\" into buffer[10..15]; "
                + "its own pseudocode (S(I1) -> D(I2)) puts it at buffer[0..5]");
        }

        /// <summary>
        /// The COUNTER-CASE that shows why the SMOVN end-alignment defect hides:
        /// the SAME move with the source base BELOW the destination base takes
        /// the forward branch and lands "SYSTEM" at buffer[0..5], correctly.
        /// Only the relative order of two unrelated base addresses decides it.
        /// </summary>
        [Test]
        public void Smovn_By_SourceBaseBelowDest_LandsAtIndexZero_Control()
        {
            const uint SrcLo = 0x6000;
            const uint DstHi = 0x6100;

            byte[] code =
            {
                0xFD, 0x77,
                0xC4, 0x00, 0x00, 0x58, 0x00,
                0xC4, 0x00, 0x00, 0x58, 0x10,
                0x06,
            };
            OracleState seed = new OracleState();

            OracleRunner.MemCell[] memSeed =
            {
                new OracleRunner.MemCell(SrcDesc, 4, 6),
                new OracleRunner.MemCell(SrcDesc + 4, 4, SrcLo),
                new OracleRunner.MemCell(DstDesc, 4, 16),
                new OracleRunner.MemCell(DstDesc + 4, 4, DstHi),
                new OracleRunner.MemCell(SrcLo, 4, SystWord),
                new OracleRunner.MemCell(SrcLo + 4, 2, EmHalf),
                new OracleRunner.MemCell(DstHi, 4, 0x20202020),
                new OracleRunner.MemCell(DstHi + 4, 4, 0x20202020),
                new OracleRunner.MemCell(DstHi + 8, 4, 0x20202020),
                new OracleRunner.MemCell(DstHi + 12, 4, 0x20202020),
            };
            OracleRunner.MemCell[] memCheck =
            {
                new OracleRunner.MemCell(DstHi, 4, 0),
                new OracleRunner.MemCell(DstHi + 4, 4, 0),
                new OracleRunner.MemCell(DstHi + 8, 4, 0),
                new OracleRunner.MemCell(DstHi + 12, 4, 0),
            };

            OracleRunner.RunFunctionalOnly(code, seed, memSeed, memCheck, out uint[] fv);
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < fv.Length; i++)
            {
                sb.Append(Vis((byte)(fv[i] >> 24))).Append(Vis((byte)(fv[i] >> 16)))
                  .Append(Vis((byte)(fv[i] >> 8))).Append(Vis((byte)fv[i]));
            }
            TestContext.Out.WriteLine($"functional buffer: \"{sb}\"");
            Assert.That(sb.ToString(), Is.EqualTo("SYSTEM          "),
                "the forward branch is correct - only the base-address ORDER flips SMOVN into the broken branch");
        }

        /// <summary>
        /// FINDING (2026-08-21): SSCAN reads its <c>&lt;trans table/aa/BY&gt;</c>
        /// operand as a VALUE, not as an ADDRESS - and at the instruction's BY
        /// width, so the table pointer is truncated to 8 bits.
        ///
        /// The same <c>/aa/</c> operand class is handled two different ways in
        /// the same family:
        ///   Scotr.cs:66, Smvtr.cs:65, Smvtu.cs:74 use
        ///     <c>GetDescriptorAddress(fi.Operands[2])</c> (the EFFECTIVE
        ///     ADDRESS), with a comment saying the value form was a bug;
        ///   Sscan.cs:63, Sspan.cs:62, Scopt.cs:66 use
        ///     <c>ReadOperandValue(fi.Operands[2], fi.DataType, fi.DataWidth)</c>
        ///     (the MEMORY CONTENTS).
        ///
        /// The probe: a 256-byte table at 0x6800 whose only non-zero entry is
        /// table['T'] = 1, mask = 1, source = "SYSTEM". Reading the operand as
        /// an ADDRESS finds 'T' and leaves I1 = 3. Reading it as a VALUE picks
        /// up the byte AT 0x6800 (zero) as the table base and never matches, so
        /// I1 runs to the end (6).
        ///
        /// Functional CPU only - SSCAN (0xFDB1) is UNMAPPED in the microword
        /// dispatch map, so no differential run is possible.
        /// </summary>
        [Test]
        public void Sscan_By_TranslateTableOperand_IsReadAsAddress()
        {
            const uint Table = 0x6800;

            byte[] code =
            {
                0xFD, 0xB1,                                 // BY SSCAN
                0xC4, 0x00, 0x00, 0x58, 0x00,               // absolute SrcDesc
                0x01,                                       // mask = 1 (short constant)
                0xC4, 0x00, 0x00, 0x68, 0x00,               // <trans table/aa/BY> = 0x6800
            };
            OracleState seed = new OracleState();

            OracleRunner.MemCell[] memSeed =
            {
                new OracleRunner.MemCell(SrcDesc, 4, 6),
                new OracleRunner.MemCell(SrcDesc + 4, 4, SrcData),
                new OracleRunner.MemCell(SrcData, 4, SystWord),         // "SYST"
                new OracleRunner.MemCell(SrcData + 4, 2, EmHalf),       // "EM"
                new OracleRunner.MemCell(Table + 0x54, 1, 0x01),        // table['T'] = 1
            };

            OracleState end = OracleRunner.RunFunctionalOnly(code, seed, memSeed, null, out _);
            TestContext.Out.WriteLine($"functional SSCAN: I1={end.X[0]} Z={end.Zro}");

            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, null, null, budgetOverride: 4000);
            TestContext.Out.WriteLine($"microword outcome={r.Outcome} {r.UnsupportedReason}");

            // FIXED 2026-09-03: SSCAN now reads the /aa/ translate-table operand as an ADDRESS
            // (GetDescriptorAddress), like Scotr/Smvtr/Smvtu, so it finds table['T']=1 at source
            // index 3 and stops there. Before the fix it read the CONTENTS of 0x6800 as the table
            // base and never matched, running I1 to the end (6).
            Assert.That(end.X[0], Is.EqualTo(3u),
                "SSCAN reads the /aa/ operand as an ADDRESS: table['T'] at 0x6854 matches, I1 = 3");
        }

        /// <summary>
        /// The CONTROL for the SSCAN finding: SMVTR - the SAME
        /// <c>&lt;trans table/aa/BY&gt;</c> operand class, same absolute
        /// encoding, same table - DOES use the effective address, so its
        /// translation works. Translating "SYSTEM" through a table that maps
        /// 'S'-&gt;'*' must put a '*' in the destination.
        /// </summary>
        [Test]
        public void Smvtr_By_TranslateTableOperand_IsReadAsAddress_Control()
        {
            const uint Table = 0x6800;

            byte[] code =
            {
                0xFD, 0x74,                                 // BY SMVTR
                0xC4, 0x00, 0x00, 0x58, 0x00,               // absolute SrcDesc
                0xC4, 0x00, 0x00, 0x58, 0x10,               // absolute DstDesc
                0xC4, 0x00, 0x00, 0x68, 0x00,               // <trans table/aa/BY> = 0x6800
            };
            OracleState seed = new OracleState();

            OracleRunner.MemCell[] memSeed =
            {
                new OracleRunner.MemCell(SrcDesc, 4, 6),
                new OracleRunner.MemCell(SrcDesc + 4, 4, SrcData),
                new OracleRunner.MemCell(DstDesc, 4, 6),
                new OracleRunner.MemCell(DstDesc + 4, 4, DstData),
                new OracleRunner.MemCell(SrcData, 4, SystWord),
                new OracleRunner.MemCell(SrcData + 4, 2, EmHalf),
                new OracleRunner.MemCell(Table + 0x53, 1, 0x2A),        // 'S' -> '*'
            };
            OracleRunner.MemCell[] memCheck =
            {
                new OracleRunner.MemCell(DstData, 4, 0),
                new OracleRunner.MemCell(DstData + 4, 2, 0),
            };

            OracleRunner.RunFunctionalOnly(code, seed, memSeed, memCheck, out uint[] fv);
            TestContext.Out.WriteLine($"functional SMVTR dest: {fv[0]:X8} {fv[1]:X4} -> \"{Decode(fv[0], fv[1])}\"");
            Assert.That(fv[0] >> 24, Is.EqualTo(0x2Au),
                "SMVTR reached the table at its EFFECTIVE ADDRESS and translated 'S' -> '*'");
        }

        /// <summary>Renders the 6 destination bytes as text for the printout.</summary>
        private static string Decode(uint word, uint half)
        {
            char[] c = new char[6];
            c[0] = Vis((byte)(word >> 24));
            c[1] = Vis((byte)(word >> 16));
            c[2] = Vis((byte)(word >> 8));
            c[3] = Vis((byte)word);
            c[4] = Vis((byte)(half >> 8));
            c[5] = Vis((byte)half);
            return new string(c);
        }

        private static char Vis(byte b)
        {
            byte v = (byte)(b & 0x7F);          // ND text carries EVEN PARITY in bit 7
            return v >= 0x20 && v < 0x7F ? (char)v : '.';
        }
    }
}
