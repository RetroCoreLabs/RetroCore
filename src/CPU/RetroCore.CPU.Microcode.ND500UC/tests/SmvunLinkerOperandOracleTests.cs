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
    /// BY SMVUN (0xFD73) WITH THE OPERAND SHAPE LINKER-B01 ACTUALLY USES.
    ///
    /// WHY THIS EXISTS. LINKER-B01's OPEN-DOMAIN "A" works on the functional
    /// CpuND500 and fails on the microword engine under real SINTRAN with
    /// "(0112:75)". The two lanes were trailed from the same anchor inside
    /// LINKER (the parse of the OPEN-DOMAIN line) and ran instruction for
    /// instruction together for 17525 instructions, up to
    ///
    ///     B0002896: FD 73 45 48 CD 7F 4B    by smvun b.0x14,b.0x20,$0x7F,b.0x2C
    ///
    /// Entering it both lanes hold I1=1 I2=0. Leaving it the functional lane
    /// holds I1=2 I2=1 (ONE byte moved) and the microword lane I1=0x42 I2=0x41
    /// (65 bytes moved). The next instruction, "if k go", then branches apart
    /// and only the microword lane reaches the error print.
    ///
    /// WHAT IS DIFFERENT ABOUT THIS SHAPE. The existing SMVUN coverage
    /// (G7 strings) passes both the &lt;mask&gt; and the &lt;test&gt; operand as
    /// INSTRUCTION CONSTANTS. LINKER passes the mask as a constant (0x7F) and
    /// the test operand as a MEMORY byte. The dispatch row types the whole
    /// instruction W (ND500UC DispatchMap500, TwoByte[0x173]) while the manual
    /// gives the shape as "desc, desc, BY, BY" (ND-05.009.4 ch.14.4, and
    /// docs\opcode-map-fill\G7-STRINGS-2026-09-04.md line 18). A test operand
    /// read 4 bytes wide never equals the masked source byte, so the move runs
    /// to the end of the string instead of stopping - which is the measured
    /// symptom.
    ///
    /// The manual's terminating conditions (14.4): byte found -> K=0 Z=1 and
    /// I1,I2 point at the found byte in the source; the byte satisfying the
    /// until-condition is NOT moved.
    /// </summary>
    [TestFixture]
    public class SmvunLinkerOperandOracleTests
    {
        // Same layout as StringFamilyAuditTests - all below 0x10000, which is
        // the oracle's ArrayMicroMemory size.
        private const uint SrcDesc = 0x5800;        // {count, base}
        private const uint DstDesc = 0x5810;        // {count, base}
        private const uint SrcData = 0x6000;
        private const uint DstData = 0x6100;
        private const uint TestByte = 0x6200;       // the <test> operand, in MEMORY

        // "SYSTEM" packed big-endian, 2 chars per 16-bit word.
        private const uint SystWord = 0x53595354;   // 'S''Y''S''T'
        private const uint EmHalf = 0x454D;         // 'E''M'

        /// <summary>
        /// Mask 0x7F as an instruction constant, test byte 'T' read FROM MEMORY
        /// - LINKER's shape. "SYSTEM" must move as "SYS" and stop on the 'T'.
        /// </summary>
        [Test]
        public void Smvun_TestOperandInMemory_StopsBeforeTheFoundByte()
        {
            byte[] code =
            {
                0xFD, 0x73,                                 // BY SMVUN
                0xC4, 0x00, 0x00, 0x58, 0x00,               // absolute SrcDesc
                0xC4, 0x00, 0x00, 0x58, 0x10,               // absolute DstDesc
                0xCD, 0x7F,                                 // <mask/r/BY> = 0x7F, a constant
                0xC4, 0x00, 0x00, 0x62, 0x00,               // <test/r/BY> = MEMORY at 0x6200
            };
            OracleState seed = new OracleState();

            OracleRunner.MemCell[] memSeed =
            {
                new OracleRunner.MemCell(SrcDesc, 4, 6),
                new OracleRunner.MemCell(SrcDesc + 4, 4, SrcData),
                new OracleRunner.MemCell(DstDesc, 4, 8),
                new OracleRunner.MemCell(DstDesc + 4, 4, DstData),
                new OracleRunner.MemCell(SrcData, 4, SystWord),
                new OracleRunner.MemCell(SrcData + 4, 2, EmHalf),
                // The test byte, and NOTHING beside it: a 4-byte read here
                // returns 0x54000000, which no masked source byte can equal.
                new OracleRunner.MemCell(TestByte, 1, 0x54),        // 'T'
            };
            OracleRunner.MemCell[] memCheck =
            {
                new OracleRunner.MemCell(DstData, 4, 0),
                new OracleRunner.MemCell(DstData + 4, 4, 0),
            };

            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, memSeed, memCheck, budgetOverride: 4000);
            TestContext.Out.WriteLine($"smvun(mem test operand) {r.Outcome} {r.Diff}{r.UnsupportedReason}");
            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Match), r.Diff + r.UnsupportedReason);

            OracleState m = OracleRunner.RunMicroOnly(code, seed, memSeed, memCheck, out uint[] mv, budgetOverride: 4000);
            TestContext.Out.WriteLine($"micro I1={m.X[0]} I2={m.X[1]} K={m.K} Z={m.Zro} dest={mv[0]:X8} {mv[1]:X8}");
            Assert.That(m.X[0], Is.EqualTo(3u), "I1 := the found byte in the source (manual 14.4)");
            Assert.That(m.X[1], Is.EqualTo(3u), "I2 := the next element in the destination");
            Assert.That(m.K, Is.EqualTo(0), "byte found: K=0");
            Assert.That(m.Zro, Is.EqualTo(1), "byte found: Z=1");
        }
    }
}
