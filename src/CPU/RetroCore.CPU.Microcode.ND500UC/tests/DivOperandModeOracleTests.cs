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
    /// What does the operand byte <c>0xE1</c> on a <c>w /</c> actually address? Asked of the REAL
    /// microcode, because our own decoder is the thing in doubt.
    /// </summary>
    /// <remarks>
    /// <para><b>Why.</b> The linkage loader divides by zero at PSEG <c>0x1C78D</c>:
    /// <c>78 E1 B0 01 27 B8</c>. Our functional decoder reports
    /// <c>mode=ABSOLUTE_PI ... ea=0xB00127B8</c> and reads the divisor straight out of that cell,
    /// getting ZERO - while the shipped binary holds <c>0xC201A0C3</c> there.</para>
    /// <para><b>The trap this guards against.</b> The obvious next move was to watch
    /// <c>0xB00127B8</c> and, seeing no write, call it a load defect. That move assumes the
    /// EFFECTIVE ADDRESS is right. Earlier in this same investigation a
    /// <c>mode=PREINDEXED ... ea=0xBDD21319</c> decode turned out to be an artefact of decoding
    /// from the wrong offset, and the whole operand analysis built on it was about an instruction
    /// that did not exist. A wrong ea here would make the watch report a confident, wrong answer.</para>
    /// <para><b>The discriminator.</b> The absolute cell holds a POINTER to a second cell. If the
    /// mode is "the divisor IS the word at the absolute address", the divisor is the pointer
    /// (0x7000) and 100/0x7000 = 0. If the mode dereferences it, the divisor is 4 and 100/4 = 25.
    /// The two readings cannot be confused.</para>
    /// <para>Addresses are small because the oracle's memory is 64 KB; the OPCODE and OPERAND BYTE
    /// are the loader's own, which is what is under test - not the particular address.</para>
    /// </remarks>
    [TestFixture]
    public class DivOperandModeOracleTests
    {
        /// <summary>Absolute cell named by the instruction - seeded with a POINTER, not a value.</summary>
        private const uint AbsCell = 0x6000;

        /// <summary>Where that pointer points - seeded with the value a dereference would find.</summary>
        private const uint Pointee = 0x7000;

        /// <summary><c>w1 / $0x6000+</c> - the loader's opcode and operand byte, reachable address.</summary>
        private static readonly byte[] DivAbs = { 0x78, 0xE1, 0x00, 0x00, 0x60, 0x00 };

        /// <summary>
        /// Ground truth from the engine running the real CONT-STORE-10611.
        /// </summary>
        [Test]
        public void DivOperandE1_OnMicrocode_NamesTheAddressItReads()
        {
            OracleState seed = new OracleState();
            seed.X[0] = 100;                                    // w1, the dividend
            OracleRunner.MemCell[] mem =
            {
                new OracleRunner.MemCell(AbsCell, 4, Pointee),  // pointer
                new OracleRunner.MemCell(Pointee, 4, 4),        // the value behind it
            };
            OracleState end = OracleRunner.RunMicroOnly(DivAbs, seed, mem, null, out _);

            // 25 => the mode DEREFERENCES (divisor 4). 0 => the divisor IS the word at 0x6000.
            TestContext.Out.WriteLine($"microcode: w1 = {end.X[0]} (25 => dereferenced, 0 => direct)");
            Assert.That(end.X[0], Is.EqualTo(0u).Or.EqualTo(25u),
                $"unexpected quotient {end.X[0]} - neither reading of the operand byte predicts it");
        }

        /// <summary>
        /// Both engines must agree on WHICH cell the divisor comes from. A disagreement here is
        /// the defect that would otherwise be misdiagnosed as missing memory.
        /// </summary>
        [Test]
        public void DivOperandE1_BothEngines_ReadTheSameCell()
        {
            OracleState seed = new OracleState();
            seed.X[0] = 100;
            OracleRunner.MemCell[] mem =
            {
                new OracleRunner.MemCell(AbsCell, 4, Pointee),
                new OracleRunner.MemCell(Pointee, 4, 4),
            };
            OracleRunner.Result r = OracleRunner.RunBoth(DivAbs, seed, mem);
            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Match),
                $"the two engines disagree on the E1 operand of a divide: {r.Diff}");
        }
    }
}
