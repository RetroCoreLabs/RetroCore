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
    /// P5 (2026-08-19) - the SWAP family (`t SWAP &lt;op1&gt;,&lt;op2&gt;`,
    /// ND-05.009.4 ch.10.8, `&lt;op1&gt; ::= &lt;op2&gt;`) through the carved entry
    /// 000241B and the shared body 002015B-002017B.
    /// <para><b>Why it matters:</b> W SWAP (122B) is the third wall SINTRAN's
    /// own swapper walked into on the way to running a user domain - it sits at
    /// PSEG byte 0x0D6A as <c>52 8b 8a</c> = W SWAP R.11,R.10, two record-short
    /// MEMORY operands, immediately followed by a second one at 0x0D6D.</para>
    /// <para><b>What it pins:</b> SWAP is the only instruction where both EA
    /// latches must hold DIFFERENT operands at once, because the body writes
    /// each operand through an ORMEM store that names its target by latch
    /// (<c>PASSAA AA,EA2</c> then <c>AA,EA1</c>). The EA1INH bits on both
    /// delivering words are what keep them apart. Any "EA1 tracks the operand
    /// being consumed" model sends both halves of the exchange to the same
    /// cell, so these cases are a direct test of the latch model, not only of
    /// the new row.</para>
    /// </summary>
    [TestFixture]
    public sealed class SwapFamilyOracleTests
    {
        private const uint BaseB = 0x6000;
        private const uint BaseR = 0x6800;

        /// <summary>
        /// W SWAP, the SWAPPER'S OWN FORM: two record-short operands
        /// (<c>R.11</c> = R+44, <c>R.10</c> = R+40 - the short modes count in
        /// WORDS, so the byte displacement is 4*d). Both cells are checked
        /// after the run, so a swap that wrote both halves to one address
        /// cannot pass.
        /// </summary>
        [Test]
        public void Oracle_WSwap_RecordShort_TheSwappersOwnForm()
        {
            var tally = new OracleRunner.Tally("w swap (record short)");

            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                byte[] code = { 0x52, 0x8B, 0x8A };             // W SWAP R.11, R.10
                OracleRunner.MemCell[] mem =
                {
                    new OracleRunner.MemCell(BaseR + 44, 4, 0x11111111),
                    new OracleRunner.MemCell(BaseR + 40, 4, 0x22222222),
                };
                tally.Count("R.11 <-> R.10", OracleRunner.RunBoth(code, seed, mem, mem));
            }
            // Operand 1 = 0 -> Z from the ORIGINAL contents of operand 1
            // ("original contents of <op1> = 0 -> Z").
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                byte[] code = { 0x52, 0x8B, 0x8A };
                OracleRunner.MemCell[] mem =
                {
                    new OracleRunner.MemCell(BaseR + 44, 4, 0),
                    new OracleRunner.MemCell(BaseR + 40, 4, 0x22222222),
                };
                tally.Count("op1 zero (Z)", OracleRunner.RunBoth(code, seed, mem, mem));
            }
            // Operand 1's sign bit set -> S; operand 2 zero, to prove the
            // status follows op1 and not op2.
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                byte[] code = { 0x52, 0x8B, 0x8A };
                OracleRunner.MemCell[] mem =
                {
                    new OracleRunner.MemCell(BaseR + 44, 4, 0x80000001),
                    new OracleRunner.MemCell(BaseR + 40, 4, 0),
                };
                tally.Count("op1 negative (S)", OracleRunner.RunBoth(code, seed, mem, mem));
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// W SWAP across the addressing modes - absolute, local :B, local short
        /// and record :B - in both operand positions, so an EA that leaked from
        /// one latch to the other shows up as a wrong cell rather than a wrong
        /// value.
        /// </summary>
        [Test]
        public void Oracle_WSwap_AddressingModes()
        {
            var tally = new OracleRunner.Tally("w swap (modes)");

            // absolute <-> absolute.
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                byte[] code = { 0x52, 0xC4, 0x00, 0x00, 0x61, 0x00, 0xC4, 0x00, 0x00, 0x62, 0x00 };
                OracleRunner.MemCell[] mem =
                {
                    new OracleRunner.MemCell(0x6100, 4, 0xAABBCCDD),
                    new OracleRunner.MemCell(0x6200, 4, 0x01020304),
                };
                tally.Count("abs <-> abs", OracleRunner.RunBoth(code, seed, mem, mem));
            }
            // local short <-> absolute (ea = B + 4*d).
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                byte[] code = { 0x52, 0x44, 0xC4, 0x00, 0x00, 0x62, 0x00 };
                OracleRunner.MemCell[] mem =
                {
                    new OracleRunner.MemCell(BaseB + 16, 4, 0xDEADBEEF),
                    new OracleRunner.MemCell(0x6200, 4, 0x0BADF00D),
                };
                tally.Count("local short <-> abs", OracleRunner.RunBoth(code, seed, mem, mem));
            }
            // local :B <-> record :B.
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                byte[] code = { 0x52, 0xC1, 0x20, 0xC9, 0x24 };
                OracleRunner.MemCell[] mem =
                {
                    new OracleRunner.MemCell(BaseB + 0x20, 4, 0x12345678),
                    new OracleRunner.MemCell(BaseR + 0x24, 4, 0x87654321),
                };
                tally.Count("local :B <-> record :B", OracleRunner.RunBoth(code, seed, mem, mem));
            }
            // local post-indexed <-> absolute (ea = B + d + 4*W1) - the EA
            // latches now hold addresses the decode computed differently.
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                seed.X[0] = 3;
                byte[] code = { 0x52, 0xDC, 0x00, 0x00, 0x00, 0x40, 0xC4, 0x00, 0x00, 0x62, 0x00 };
                OracleRunner.MemCell[] mem =
                {
                    new OracleRunner.MemCell(BaseB + 0x40 + 12, 4, 0x55555555),
                    new OracleRunner.MemCell(0x6200, 4, 0xAAAAAAAA),
                };
                tally.Count("postidx <-> abs", OracleRunner.RunBoth(code, seed, mem, mem));
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// The narrow widths through the SAME entry 000241B (the OR'ed type
        /// picks the access width): BY SWAP (176276B) and H SWAP (176277B).
        /// The neighbouring bytes are checked too - a swap that used the wrong
        /// width would corrupt them.
        /// </summary>
        [Test]
        public void Oracle_BySwap_HSwap()
        {
            var tally = new OracleRunner.Tally("by/h swap");

            // BY SWAP absolute <-> absolute, with the following byte checked.
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                byte[] code = { 0xFC, 0xBE, 0xC4, 0x00, 0x00, 0x61, 0x00, 0xC4, 0x00, 0x00, 0x62, 0x00 };
                OracleRunner.MemCell[] mem =
                {
                    new OracleRunner.MemCell(0x6100, 1, 0x5A),
                    new OracleRunner.MemCell(0x6101, 1, 0x99),          // must NOT change
                    new OracleRunner.MemCell(0x6200, 1, 0xA5),
                    new OracleRunner.MemCell(0x6201, 1, 0x77),          // must NOT change
                };
                tally.Count("BY abs <-> abs", OracleRunner.RunBoth(code, seed, mem, mem));
            }
            // H SWAP record :B <-> local :B.
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                byte[] code = { 0xFC, 0xBF, 0xC9, 0x24, 0xC1, 0x20 };
                OracleRunner.MemCell[] mem =
                {
                    new OracleRunner.MemCell(BaseR + 0x24, 2, 0x1234),
                    new OracleRunner.MemCell(BaseR + 0x26, 2, 0xBEEF),  // must NOT change
                    new OracleRunner.MemCell(BaseB + 0x20, 2, 0x4321),
                    new OracleRunner.MemCell(BaseB + 0x22, 2, 0xF00D),  // must NOT change
                };
                tally.Count("H record <-> local", OracleRunner.RunBoth(code, seed, mem, mem));
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// TWO SWAPs in a row - the literal shape at PSEG 0x0D6A/0x0D6D, where
        /// the swapper exchanges two pairs back to back. Run as one program so
        /// the second instruction decodes with the first one's latches still
        /// live: a SWAP that left a stale EA behind would land the second
        /// exchange on the first pair's cells.
        /// </summary>
        [Test]
        public void Oracle_WSwap_BackToBack()
        {
            var tally = new OracleRunner.Tally("w swap (back to back)");

            OracleState seed = new OracleState { B = BaseB, R = BaseR };
            byte[] code = { 0x52, 0x8B, 0x8A, 0x52, 0x8F, 0x8E };
            OracleRunner.MemCell[] mem =
            {
                new OracleRunner.MemCell(BaseR + 44, 4, 0x11111111),    // R.11
                new OracleRunner.MemCell(BaseR + 40, 4, 0x22222222),    // R.10
                new OracleRunner.MemCell(BaseR + 60, 4, 0x33333333),    // R.15
                new OracleRunner.MemCell(BaseR + 56, 4, 0x44444444),    // R.14
            };
            tally.Count("two swaps", OracleRunner.RunBoth(code, seed, mem, mem, functionalInstructions: 2));
            tally.AssertAndPrint();
        }
    }
}
