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
    /// LINKER-B01 fault at B0015B33 (2026-09-07): the microword's macro-trail
    /// freeze log shows a byte-search loop whose back-edge is a
    /// <b>W LOOPI:H</b> (opcode 0xE1, ND-05.009.4:7446 - HALFWORD displacement,
    /// <c>RowFlags.TrailingDisp2</c>) at B0015B30 = <c>E1 60 68 FD 17</c> (5
    /// bytes). Every taken iteration branches back to the loop top; on the
    /// exhausting iteration the NOT-taken exit re-decodes at B0015B33 - that is
    /// <c>start + opcode + 2 operand bytes</c>, i.e. the boundary BEFORE the
    /// 2-byte displacement - and the item-83 SPAREBIT step-over is supposed to
    /// advance P to <c>ByteEnd = start + 5 = B0015B35</c>. In the boot it did
    /// NOT: P stayed at B0015B33, the displacement bytes <c>FD 17</c> were
    /// decoded as a bogus instruction, and its garbage operand produced the
    /// seg-0 read 0x03B45BD2 that faulted (boot capture linker-microword-boot2.log:
    /// 746x P=0xB0015B33 reading 0x03B45BD2).
    ///
    /// The existing <see cref="LoopExitRedecodeTests"/> only covers a
    /// SINGLE-SHOT LOOPI:H exit and only asserts "does not throw". This test
    /// covers a LOOPI:H that TAKES its back-branch several times and then
    /// exits, and asserts P lands on the instruction AFTER the whole 5-byte
    /// LOOPI:H (stepping over the 2-byte displacement), never mid-instruction.
    /// </summary>
    [TestFixture]
    public sealed class LoopiHMultiIterExitTests
    {
        [Test]
        public void WLoopiH_MultiIteration_NotTakenExit_StepsOverHalfwordDisplacement()
        {
            // 0x5000: W LOOPI:H  E1 D0 D1 00 00
            //   index = W1 (reg op 0xD0, DestFirstOperand - incremented), limit
            //   = W2 (reg op 0xD1). Displacement halfword = 0x0000 => branch
            //   target = InstructionStart (0x5000): a self-loop. Runs while
            //   index <= limit, so with W1=0,W2=2 it takes the back-branch
            //   three times (W1 0->1->2->3) then exits.
            // 0x5005: marker  0C 07   (W1 := 7) - the instruction after the
            //   LOOPI:H; reaching it proves the exit stepped over the 2 disp
            //   bytes at 0x5003/0x5004.
            byte[] code = { 0xE1, 0xD0, 0xD1, 0x00, 0x00, 0x0C, 0x07 };

            OracleState seed = new OracleState { B = 0x6000, R = 0x6400 };
            seed.X[0] = 0;   // W1 index
            seed.X[1] = 2;   // W2 limit

            string err = "";
            OracleState final = new OracleState();
            try
            {
                final = OracleRunner.RunMicroOnly(code, seed, null, null, out _,
                    microCompletions: 8, budgetOverride: 8192);
            }
            catch (System.Exception ex)
            {
                err = ex.GetType().Name + ": " + ex.Message;
            }

            TestContext.Out.WriteLine(err.Length > 0
                ? "THREW " + err + "  (final P=0x" + final.P.ToString("X8") + ")"
                : "P=0x" + final.P.ToString("X8") + " W1=0x" + final.X[0].ToString("X8"));

            Assert.That(err, Is.Empty,
                "the multi-iteration W LOOPI:H exit must not throw");
            // The bug lands P at 0x5003 (start + 3, before the 2-byte disp).
            Assert.That(final.P, Is.Not.EqualTo(0x5003u),
                "P must not sit mid-instruction inside the LOOPI:H (before its 2-byte displacement)");
            Assert.That(final.P, Is.GreaterThanOrEqualTo(0x5005u),
                "the not-taken exit must step over the 2-byte halfword displacement to 0x5005+");
        }

        /// <summary>
        /// Closer to the LINKER loop: an inner NOT-taken conditional branch
        /// (`if = go`, the loop's per-iteration comp/branch at B0015B16) sits in
        /// the body ABOVE the W LOOPI:H back-edge. This arms/consumes the
        /// prefetch branch machinery each iteration - the suspected trigger the
        /// simple self-loop above does not exercise. The LOOPI:H's not-taken
        /// exit must still step over its 2-byte displacement.
        /// </summary>
        [Test]
        public void WLoopiH_InnerConditionalBranch_NotTakenExit_StepsOverDisplacement()
        {
            // 0x5000: if = go  C4 04   (byte disp; NOT taken when Zro=0 -> falls
            //          through to 0x5002). Mirrors the loop's per-iteration
            //          conditional that does not exit.
            // 0x5002: W LOOPI:H  E1 D0 D1 FF FE  (index=W1, limit=W2; halfword
            //          displacement 0xFFFE = -2, big-endian => target =
            //          InstructionStart(0x5002) - 2 = 0x5000, the loop top).
            // 0x5007: marker  0C 07  (W1 := 7) - the instruction after the loop.
            byte[] code = { 0xC4, 0x04, 0xE1, 0xD0, 0xD1, 0xFF, 0xFE, 0x0C, 0x07 };

            OracleState seed = new OracleState { B = 0x6000, R = 0x6400, Zro = 0 };
            seed.X[0] = 0;   // W1 index
            seed.X[1] = 2;   // W2 limit

            string err = "";
            OracleState final = new OracleState();
            try
            {
                final = OracleRunner.RunMicroOnly(code, seed, null, null, out _,
                    microCompletions: 12, budgetOverride: 8192);
            }
            catch (System.Exception ex)
            {
                err = ex.GetType().Name + ": " + ex.Message;
            }

            TestContext.Out.WriteLine(err.Length > 0
                ? "THREW " + err + "  (final P=0x" + final.P.ToString("X8") + ")"
                : "P=0x" + final.P.ToString("X8") + " W1=0x" + final.X[0].ToString("X8"));

            Assert.That(err, Is.Empty,
                "the W LOOPI:H exit with an inner conditional branch must not throw");
            Assert.That(final.P, Is.Not.EqualTo(0x5005u),
                "P must not sit mid-instruction inside the LOOPI:H (before its 2-byte displacement)");
            Assert.That(final.P, Is.GreaterThanOrEqualTo(0x5007u),
                "the not-taken exit must step over the 2-byte halfword displacement to 0x5007+");
        }

        /// <summary>
        /// LINKER's actual shape (2026-09-19): the index and limit are MEMORY
        /// operands, not registers - <c>E1 60 68 FD 17</c> is <c>loopi b.0x80,
        /// b.0xA0,...</c> (local short: 0x60 = B+0x80, 0x68 = B+0xA0). The two
        /// tests above use W1/W2, so the memory index write-back path was never
        /// covered. Measured on the SINTRAN microcode lane: the exit re-decodes
        /// at start+3 (prevStart B0015B30, CS 002325B) and faults on the bogus
        /// operand 0x03B45BD2.
        /// </summary>
        [Test]
        public void WLoopiH_MemoryOperands_NotTakenExit_StepsOverDisplacement()
        {
            // 0x5000: W LOOPI:H  E1 60 68 00 00  (index = W at B+0x80, limit =
            //          W at B+0xA0, halfword disp 0 = self-loop)
            // 0x5005: marker  0C 07  (W1 := 7)
            byte[] code = { 0xE1, 0x60, 0x68, 0x00, 0x00, 0x0C, 0x07 };

            OracleState seed = new OracleState { B = 0x6000, R = 0x6400 };
            OracleRunner.MemCell[] mem =
            {
                new OracleRunner.MemCell(0x6080, 4, 0),     // index
                new OracleRunner.MemCell(0x60A0, 4, 2),     // limit
            };

            string err = "";
            OracleState final = new OracleState();
            uint[] vals = System.Array.Empty<uint>();
            try
            {
                final = OracleRunner.RunMicroOnly(code, seed, mem, mem, out vals,
                    microCompletions: 8, budgetOverride: 16384);
            }
            catch (System.Exception ex)
            {
                err = ex.GetType().Name + ": " + ex.Message;
            }

            TestContext.Out.WriteLine(err.Length > 0
                ? "THREW " + err + "  (final P=0x" + final.P.ToString("X8") + ")"
                : "P=0x" + final.P.ToString("X8") + " W1=0x" + final.X[0].ToString("X8")
                    + " index=" + (vals.Length > 0 ? vals[0].ToString() : "?"));

            Assert.That(err, Is.Empty,
                "the memory-operand W LOOPI:H exit must not throw");
            Assert.That(final.P, Is.Not.EqualTo(0x5003u),
                "P must not sit mid-instruction inside the LOOPI:H (before its 2-byte displacement)");
            Assert.That(final.P, Is.GreaterThanOrEqualTo(0x5005u),
                "the not-taken exit must step over the 2-byte halfword displacement to 0x5005+");
        }
    }
}
