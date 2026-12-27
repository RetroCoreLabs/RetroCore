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
    /// P4 (2026-08-19) - the BIT (BI) OPERAND CLASS through the real carved
    /// entry 000033B (BI TEST, opcode 101B):
    /// <code>
    /// 000033/ CTRL143=1 ALU,AND A,BMR ORB TYP,BY COND,MZRO JMP SET W,PMEM 1135,0
    /// </code>
    /// The entry word is the FIRST microword of the instruction and it already
    /// reads <c>A,BMR</c> (= the DECODED mask <c>1 &lt;&lt; BMR</c>), so the bit
    /// number must reach BMR from the OPERAND FETCH, not from the dispatched
    /// microprogram. That is the whole point of this family: BI is not a missing
    /// map row, it is a missing operand class, and adding the row without the
    /// class would have ANDed the fetched byte against a stale mask - a silently
    /// wrong answer instead of an honest illegal-instruction stop.
    /// <para><b>Why it matters:</b> BI TEST is the first unmapped opcode the real
    /// machine walked into - SINTRAN's OWN SWAPPER executes it at PSEG byte
    /// 0x0CD4 (<c>41 e3 ...</c> = BI TEST &lt;absolute post-indexed by I4&gt;)
    /// while it services PLACE-DOMAIN CPU-STAT.</para>
    /// <para><b>The rule</b> (ND-05.009.4 p.133's worked example, §7.3, Table 11;
    /// microcode <c>AA+AB AB,1/8IX</c> + <c>ALU,ANDCB A,XD,SARG(7) B,X#n
    /// D,BMR</c>): post-indexed <c>ea = base + d + INT(index/8)</c> and
    /// <c>bn = 7 - REM(index/8)</c>; NOT post-indexed, the bit is the rightmost
    /// bit of the addressed byte (bn = 0).</para>
    /// </summary>
    [TestFixture]
    public sealed class BitOperandOracleTests
    {
        private const uint BaseB = 0x6000;
        private const uint BaseR = 0x6800;

        /// <summary>
        /// The MANUAL'S OWN WORKED EXAMPLE, replayed as an oracle case.
        /// ND-05.009.4 p.133: <c>B.BITA(R3):H</c> - address code 0DAH (local
        /// post-indexed, halfword displacement part, index register 3),
        /// displacement 170B = 078H, index = 403B = 0103H, so
        /// <c>ea = (B) + 078H + INT(0103H/08H)</c> and
        /// <c>bn = 7 - REM(0103H/08H) = 7 - 3 = 4</c>.
        /// Only the base differs here (the manual uses 01000H; the oracle's data
        /// area sits at 06000H), so the EA lands at 06098H with bit 4 = mask 010H.
        /// Both the bit-SET and the bit-CLEAR case are run - if the bit number
        /// were wrong the two would not split on the same byte.
        /// </summary>
        [Test]
        public void Oracle_BiTest_ManualWorkedExample()
        {
            var tally = new OracleRunner.Tally("bi test (manual p.133)");

            // THE EXAMPLE ITSELF: BI2 := B.BITA(R3):H, opcode 176005B, address
            // code 0DAH, displacement 170B - byte for byte what page 133
            // prints, only the base moved. W2 must come out 1 (bit 4 set).
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                seed.X[2] = 0x103;                              // R3 = 403B
                byte[] code = { 0xFC, 0x05, 0xDA, 0x00, 0x78 };
                OracleRunner.MemCell[] mem = { new OracleRunner.MemCell(0x6098, 1, 0x10) };
                CountBi(tally, "BI2 := (the manual's example)", OracleRunner.RunBoth(code, seed, mem));
            }
            // The same load with the bit CLEAR - W2 must come out 0.
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                seed.X[2] = 0x103;
                seed.X[1] = 0xFFFFFFFF;                         // dirty W2: the load must clear it
                byte[] code = { 0xFC, 0x05, 0xDA, 0x00, 0x78 };
                OracleRunner.MemCell[] mem = { new OracleRunner.MemCell(0x6098, 1, 0xEF) };
                CountBi(tally, "BI2 := (bit clear)", OracleRunner.RunBoth(code, seed, mem));
            }
            // Bit 4 SET in the addressed byte -> the AND is non-zero.
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                seed.X[2] = 0x103;                              // R3 = 403B
                byte[] code = { 0x41, 0xDA, 0x00, 0x78 };       // BI TEST B.BITA(R3):H
                OracleRunner.MemCell[] mem = { new OracleRunner.MemCell(0x6098, 1, 0x10) };
                CountBi(tally, "bit4 set", OracleRunner.RunBoth(code, seed, mem));
            }
            // Same byte with EVERY OTHER bit set - only bit 4 clear.
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                seed.X[2] = 0x103;
                byte[] code = { 0x41, 0xDA, 0x00, 0x78 };
                OracleRunner.MemCell[] mem = { new OracleRunner.MemCell(0x6098, 1, 0xEF) };
                CountBi(tally, "bit4 clear", OracleRunner.RunBoth(code, seed, mem));
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// The bit number sweeps the whole byte: index 0..7 selects bits 7..0 of
        /// the SAME byte ("post indexing always counts the data elements from the
        /// left"), and index 8..15 moves on to the next byte. Seeded with the
        /// alternating pattern 0AAH / 055H so every step flips the expected
        /// answer - a scale or a direction error cannot survive this.
        /// </summary>
        [Test]
        public void Oracle_BiTest_IndexSweep()
        {
            var tally = new OracleRunner.Tally("bi test (index sweep)");

            for (uint idx = 0; idx < 16; idx++)
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                seed.X[0] = idx;                                // W1 = the BIT index
                // Absolute post-indexed by W1 (address code 0E0H) - the same
                // mode the swapper's own BI TEST uses.
                byte[] code = { 0x41, 0xE0, 0x00, 0x00, 0x61, 0x00 };
                OracleRunner.MemCell[] mem =
                {
                    new OracleRunner.MemCell(0x6100, 1, 0xAA),
                    new OracleRunner.MemCell(0x6101, 1, 0x55),
                };
                CountBi(tally, $"idx {idx}", OracleRunner.RunBoth(code, seed, mem));
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// WITHOUT post-indexing there is no bit index at all: ND-05.009.4
        /// Table 11 - "BIT: The rightmost bit of a byte, specified by the byte
        /// address" - so the tested bit is bit 0 and BMR must be 0. Covered for
        /// the absolute, local-short and record addressing modes plus a
        /// REGISTER-mode operand (whose bit 0 is the register's own LSB).
        /// </summary>
        [Test]
        public void Oracle_BiTest_NoIndexIsBitZero()
        {
            var tally = new OracleRunner.Tally("bi test (no index)");

            // Absolute, byte = 001H -> bit 0 set.
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                byte[] code = { 0x41, 0xC4, 0x00, 0x00, 0x61, 0x10 };
                OracleRunner.MemCell[] mem = { new OracleRunner.MemCell(0x6110, 1, 0x01) };
                CountBi(tally, "abs bit0 set", OracleRunner.RunBoth(code, seed, mem));
            }
            // Absolute, byte = 0FEH -> bit 0 clear (every OTHER bit set).
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                byte[] code = { 0x41, 0xC4, 0x00, 0x00, 0x61, 0x10 };
                OracleRunner.MemCell[] mem = { new OracleRunner.MemCell(0x6110, 1, 0xFE) };
                CountBi(tally, "abs bit0 clear", OracleRunner.RunBoth(code, seed, mem));
            }
            // Local short (ea = B + 4*d): d = 8 -> 06020H.
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                byte[] code = { 0x41, 0x48 };
                OracleRunner.MemCell[] mem = { new OracleRunner.MemCell(0x6020, 1, 0x01) };
                CountBi(tally, "local short", OracleRunner.RunBoth(code, seed, mem));
            }
            // Record :B (ea = R + d): d = 024H -> 06824H.
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                byte[] code = { 0x41, 0xC9, 0x24 };
                OracleRunner.MemCell[] mem = { new OracleRunner.MemCell(0x6824, 1, 0x00) };
                CountBi(tally, "record :B", OracleRunner.RunBoth(code, seed, mem));
            }
            // Register mode (W2): the operand IS the register, bit 0 of it.
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                seed.X[1] = 0x12345671;                         // LSB set
                byte[] code = { 0x41, 0xD1 };
                CountBi(tally, "register W2 bit0 set", OracleRunner.RunBoth(code, seed));
            }
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                seed.X[1] = 0x12345670;                         // LSB clear
                byte[] code = { 0x41, 0xD1 };
                CountBi(tally, "register W2 bit0 clear", OracleRunner.RunBoth(code, seed));
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// A NEGATIVE bit index divides by 8 with the SIGN kept (ND-05.020.01
        /// §9.11: "When p = 1/8, the three MSBs shall be loaded with BIT 31 of the
        /// selected X-register"). Index -1 selects bit 0 of the byte BEFORE the
        /// base (INT(-1/8) = -1 with the floor the arithmetic shift gives, bn =
        /// 7 - (-1 AND 7) = 0); -8 selects bit 7 of that byte; -9 bit 0 of the one
        /// before that. A logical shift makes -8 into +0x1FFFFFFF, so the address
        /// becomes 0x200060FF: four segments out (CONVERT-DOM's
        /// <c>bi test $0x800A0C0+</c> at 0x080069ED read segment 5 that way on
        /// the SINTRAN microcode lane). The 64 KB test memory rejects that
        /// address, so this case fails on the bug instead of wrapping onto the
        /// same byte (the trap the functional-CPU test in b26a1be3e hit).
        /// </summary>
        [Test]
        public void Oracle_BiTest_NegativeIndexKeepsSign()
        {
            var tally = new OracleRunner.Tally("bi test (negative index)");

            uint[] indexes = { 0xFFFFFFFF, 0xFFFFFFF8, 0xFFFFFFF7, 0xFFFFFFF0 };   // -1, -8, -9, -16
            for (int i = 0; i < indexes.Length; i++)
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                seed.X[0] = indexes[i];                         // W1 = the BIT index
                // Absolute post-indexed by W1 (address code 0E0H), base 06100H.
                byte[] code = { 0x41, 0xE0, 0x00, 0x00, 0x61, 0x00 };
                OracleRunner.MemCell[] mem =
                {
                    new OracleRunner.MemCell(0x60FE, 1, 0x55),
                    new OracleRunner.MemCell(0x60FF, 1, 0xA5),
                    new OracleRunner.MemCell(0x6100, 1, 0xFF),
                };
                CountBi(tally, $"idx {(int)indexes[i]}", OracleRunner.RunBoth(code, seed, mem));
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// The other two post-indexed address-code ranges carry the same 1/8
        /// scale: absolute post-indexed (0E0H-0E3H) is covered by the sweep
        /// above, so this pins LOCAL post-indexed (0D4H-0DFH, byte displacement
        /// part) and LOCAL INDIRECT post-indexed (0E4H-0EFH), where the pointer
        /// cell is read first and the bit index applies to what it points at.
        /// </summary>
        [Test]
        public void Oracle_BiTest_PostIndexedModes()
        {
            var tally = new OracleRunner.Tally("bi test (post-indexed modes)");

            // Local post-indexed, byte displacement (0D4H = size code 1, index
            // W1): ea = B + 020H + INT(9/8) = 06021H, bn = 7 - 1 = 6.
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                seed.X[0] = 9;
                byte[] code = { 0x41, 0xD4, 0x20 };
                OracleRunner.MemCell[] mem = { new OracleRunner.MemCell(0x6021, 1, 0x40) };
                CountBi(tally, "local postidx :B", OracleRunner.RunBoth(code, seed, mem));
            }
            // Local INDIRECT post-indexed (0E4H = size code 1, index W1): the
            // pointer cell at B + 030H holds 06200H; ea = 06200H + INT(20/8) =
            // 06202H, bn = 7 - 4 = 3.
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                seed.X[0] = 20;
                byte[] code = { 0x41, 0xE4, 0x30 };
                OracleRunner.MemCell[] mem =
                {
                    new OracleRunner.MemCell(0x6030, 4, 0x6200),
                    new OracleRunner.MemCell(0x6202, 1, 0x08),
                };
                CountBi(tally, "local indirect postidx", OracleRunner.RunBoth(code, seed, mem));
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// BIn INV (177020B-177023B -&gt; entry 000042B) - the BI member of the
        /// INV family, and the NEXT instruction SINTRAN's swapper executes
        /// after the BI TEST that used to stop it (P = 0x08000D34). It takes no
        /// general operand at all - the register IS the operand - so it does
        /// not exercise the bit-address class, but it belongs to the same
        /// bit-width family and the same wall. Both bit values, all four
        /// registers, with dirty upper bits seeded to prove the mask
        /// ("only the lower part of the register is complemented and the rest
        /// of the register is cleared", ND-05.009.4 ch.10.13).
        /// </summary>
        [Test]
        public void Oracle_BiInv()
        {
            var tally = new OracleRunner.Tally("bi inv");

            for (int r = 0; r < 4; r++)
            {
                // Bit 0 SET, dirty upper bits -> result must be exactly 0.
                {
                    OracleState seed = new OracleState { B = BaseB, R = BaseR };
                    seed.X[r] = 0xDEADBEEF;                 // odd = bit 0 set
                    byte[] code = { 0xFE, (byte)(0x10 + r) };
                    CountBi(tally, $"BI{r + 1} inv (bit set)", OracleRunner.RunBoth(code, seed));
                }
                // Bit 0 CLEAR, dirty upper bits -> result must be exactly 1.
                {
                    OracleState seed = new OracleState { B = BaseB, R = BaseR };
                    seed.X[r] = 0xDEADBEEE;                 // even = bit 0 clear
                    byte[] code = { 0xFE, (byte)(0x10 + r) };
                    CountBi(tally, $"BI{r + 1} inv (bit clear)", OracleRunner.RunBoth(code, seed));
                }
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// BI STZ (176205B -&gt; 000141B) and BI SET1 (176206B -&gt; 000146B) - the
        /// bit twins of the STZ/SET1 pair, and the ONLY BI instructions that
        /// WRITE. They are the real test of the bit address plus the mask
        /// together: the byte is read, one bit is forced, and the whole byte
        /// goes back at EA1, so a wrong bit number corrupts a neighbouring bit
        /// in the same byte and a wrong address corrupts the wrong byte. Both
        /// are checked here - the seeded pattern is 0AAH/055H and BOTH bytes
        /// are compared afterwards.
        /// <para>BI SET1 is the fourth wall SINTRAN's swapper walked into
        /// (P = 0x08000D9E).</para>
        /// </summary>
        [Test]
        public void Oracle_BiStz_BiSet1()
        {
            var tally = new OracleRunner.Tally("bi stz / bi set1");

            for (uint idx = 0; idx < 10; idx++)
            {
                // BI SET1 <absolute post-indexed by W1> - force the bit to 1.
                {
                    OracleState seed = new OracleState { B = BaseB, R = BaseR };
                    seed.X[0] = idx;
                    byte[] code = { 0xFC, 0x86, 0xE0, 0x00, 0x00, 0x61, 0x00 };
                    OracleRunner.MemCell[] mem =
                    {
                        new OracleRunner.MemCell(0x6100, 1, 0xAA),
                        new OracleRunner.MemCell(0x6101, 1, 0x55),
                    };
                    CountBi(tally, $"set1 idx {idx}", OracleRunner.RunBoth(code, seed, mem, mem));
                }
                // BI STZ - force the same bit to 0.
                {
                    OracleState seed = new OracleState { B = BaseB, R = BaseR };
                    seed.X[0] = idx;
                    byte[] code = { 0xFC, 0x85, 0xE0, 0x00, 0x00, 0x61, 0x00 };
                    OracleRunner.MemCell[] mem =
                    {
                        new OracleRunner.MemCell(0x6100, 1, 0xAA),
                        new OracleRunner.MemCell(0x6101, 1, 0x55),
                    };
                    CountBi(tally, $"stz idx {idx}", OracleRunner.RunBoth(code, seed, mem, mem));
                }
            }
            // Non-indexed: the rightmost bit of the addressed byte (Table 11).
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                byte[] code = { 0xFC, 0x86, 0xC4, 0x00, 0x00, 0x61, 0x10 };
                OracleRunner.MemCell[] mem = { new OracleRunner.MemCell(0x6110, 1, 0xF0) };
                CountBi(tally, "set1 no index", OracleRunner.RunBoth(code, seed, mem, mem));
            }
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                byte[] code = { 0xFC, 0x85, 0xC4, 0x00, 0x00, 0x61, 0x10 };
                OracleRunner.MemCell[] mem = { new OracleRunner.MemCell(0x6110, 1, 0x0F) };
                CountBi(tally, "stz no index", OracleRunner.RunBoth(code, seed, mem, mem));
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// THE ONE TOLERATED DIFFERENCE, pinned micro-only: BI TEST leaves
        /// <b>C = 1</b> on the classic ND-500 while the functional CpuND500
        /// deliberately leaves C = 0 for the BI width.
        /// <para>This is a GENERATION difference, not a bug on either side.
        /// The functional rule (Test.cs) is Ronny-adjudicated from the
        /// <i>ND-5000 B30</i> microcode, whose TEST_BI tail at CS 003243
        /// computes <c>SC5 - 256</c> and so produces no carry-out. The classic
        /// CONT-STORE-10611 has no BI exception at all - MEASURED, the whole
        /// instruction is three microwords, <c>33B -&gt; 1135B -&gt; 1136B</c>,
        /// and the last one is
        /// <c>ALU,A+B CRY,ONE A,AL#37 B,AM#20 TYP,BY JMPMAP K,ONE PRF,EOP
        /// ST,SAVA</c> = the identical <c>(-1) + operand + 1</c> compare-to-zero
        /// word that BY/H/W TEST's entry 000034B uses, which always carries out.
        /// ND-05.009.4 ch.10.11's generic "1 -&gt; C (integer)" says the same
        /// thing. So for the machine THIS engine emulates, C = 1 is right, and
        /// the functional CPU is NOT edited - it is the answer key for a
        /// different generation on this one flag.</para>
        /// </summary>
        [Test]
        public void BiTest_Carry_KnownFunctionalCpuDiscrepancy()
        {
            OracleState seed = new OracleState { B = BaseB, R = BaseR };
            byte[] code = { 0x41, 0xC4, 0x00, 0x00, 0x61, 0x10 };       // BI TEST 06110H
            OracleRunner.MemCell[] mem = { new OracleRunner.MemCell(0x6110, 1, 0x01) };
            OracleState final = OracleRunner.RunMicroOnly(code, seed, mem, null, out _);
            Assert.That(final.Cry, Is.EqualTo(1), "classic 10611 ends BI TEST on 001136B's carry-out (functional says 0 - discrepancy pinned)");
            Assert.That(final.Zro, Is.EqualTo(0), "bit 0 of 001H is SET, so the mask AND is non-zero");
        }

        /// <summary>
        /// Counts one oracle case, tolerating the ONE known functional-CPU
        /// difference this family has - and nothing else. The carry flag is
        /// pinned separately by
        /// <see cref="BiTest_Carry_KnownFunctionalCpuDiscrepancy"/>; every other
        /// register, flag and memory cell must match exactly, which is what
        /// makes these cases a real test of the bit address and the bit number
        /// (get either wrong and Z flips on half the sweep).
        /// </summary>
        private static void CountBi(OracleRunner.Tally tally, string caseName, OracleRunner.Result r)
        {
            if (r.Outcome == OracleRunner.Outcome.Diverge && r.Diff == "C=00000000!=00000001")
            {
                r.Outcome = OracleRunner.Outcome.Match;
                r.Diff = "";
            }
            tally.Count(caseName, r);
        }
    }
}
