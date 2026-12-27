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
    /// Milestone 8 - the LADDR/RLADDR/BLADDR "load address" family (swapper-hot:
    /// laddr 350 uses, rladdr 233 - survey section 3) through the REAL carved
    /// entries 000442B-000450B: the operand's effective address is read back from
    /// the DMM's presented-address latch via <c>A,XD,DLADDR</c> (the prefetch's
    /// decode-time operand presentation put it there), DATOP-gated, then stored
    /// to the OR-selected register / the explicit X#n / R / B with ST,SAVA
    /// (Z/S from the address, C = O = 0 - the words are W-typed, no ORT).
    /// </summary>
    [TestFixture]
    public sealed class MapHoleFamilyOracleTests
    {
        private const uint BaseB = 0x6000;
        private const uint BaseR = 0x6800;

        /// <summary>
        /// W LADDR through all four explicit-register entries (176474B-176477B
        /// -&gt; 000443B-000446B), plus BY/H LADDR through the OR-coded entry
        /// 000442B, across the addressing modes (local short, record :B,
        /// absolute, local post-indexed) and the Z/S flag edges (address 0,
        /// address bit 31).
        /// </summary>
        [Test]
        public void Oracle_Laddr()
        {
            var tally = new OracleRunner.Tally("laddr");

            // W LADDR Wn, B.2 (local short, ea = B+8) - each register entry.
            for (int r = 0; r < 4; r++)
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                byte[] code = { 0xFD, (byte)(0x3C + r), 0x42 };
                tally.Count($"W laddr W{r + 1} local", OracleRunner.RunBoth(code, seed));
            }
            // W LADDR W1, absolute 0 -> Z=1.
            {
                OracleState seed = new OracleState { B = BaseB };
                byte[] code = { 0xFD, 0x3C, 0xC4, 0x00, 0x00, 0x00, 0x00 };
                tally.Count("W laddr abs0 (Z)", OracleRunner.RunBoth(code, seed));
            }
            // W LADDR W2, absolute 0x80000000 -> S=1.
            {
                OracleState seed = new OracleState { B = BaseB };
                byte[] code = { 0xFD, 0x3D, 0xC4, 0x80, 0x00, 0x00, 0x00 };
                tally.Count("W laddr absS (S)", OracleRunner.RunBoth(code, seed));
            }
            // W LADDR W1, local post-indexed (ea = B + d + 4*W1: size W, idx W1).
            {
                OracleState seed = new OracleState { B = BaseB };
                seed.X[0] = 3;
                byte[] code = { 0xFD, 0x3C, 0xDC, 0x00, 0x00, 0x00, 0x10 };
                tally.Count("W laddr postidx", OracleRunner.RunBoth(code, seed));
            }
            // BY LADDR R2 (177045B via ORD, entry 000442B), record :B (ea = R+d).
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR, Cry = 1 };
                byte[] code = { 0xFE, 0x25, 0xC9, 0x24 };
                tally.Count("BY laddr record", OracleRunner.RunBoth(code, seed));
            }
            // H LADDR R3 (177052B), local :H displacement.
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                byte[] code = { 0xFE, 0x2A, 0xC2, 0x01, 0x10 };
                tally.Count("H laddr local:H", OracleRunner.RunBoth(code, seed));
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// RLADDR (R := operand EA; W form 276B -&gt; 000447B, BY/H two-byte forms
        /// share the entry) and BLADDR (B := operand EA; 176543B -&gt; 000450B) -
        /// the record/base pointer loaders.
        /// </summary>
        [Test]
        public void Oracle_Rladdr_Bladdr()
        {
            var tally = new OracleRunner.Tally("rladdr/bladdr");

            // W RLADDR, local short: R := B+12.
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                byte[] code = { 0xBE, 0x43 };
                tally.Count("W rladdr local", OracleRunner.RunBoth(code, seed));
            }
            // W RLADDR, absolute.
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR, Sgn = 1 };
                byte[] code = { 0xBE, 0xC4, 0x00, 0x01, 0x23, 0x44 };
                tally.Count("W rladdr abs", OracleRunner.RunBoth(code, seed));
            }
            // BY RLADDR (176132B), record short: R := R + 8*4.
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                byte[] code = { 0xFC, 0x5A, 0x88 };
                tally.Count("BY rladdr record", OracleRunner.RunBoth(code, seed));
            }
            // W BLADDR (176543B), local short: B := B+16 (a frame walk step).
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                byte[] code = { 0xFD, 0x63, 0x44 };
                tally.Count("W bladdr local", OracleRunner.RunBoth(code, seed));
            }
            // H BLADDR (176467B), absolute.
            {
                OracleState seed = new OracleState { B = BaseB };
                byte[] code = { 0xFD, 0x37, 0xC4, 0x00, 0x00, 0x77, 0x00 };
                tally.Count("H bladdr abs", OracleRunner.RunBoth(code, seed));
            }
            tally.AssertAndPrint();
        }
    }
}
