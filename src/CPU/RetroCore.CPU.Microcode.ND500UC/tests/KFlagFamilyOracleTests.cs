//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using MemCell = RetroCore.CPU.Microcode.ND500UC.Tests.OracleRunner.MemCell;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// MILESTONE 7: the K-FLAG instruction families, oracle-graded now that the
    /// engine homes K in S1 bit 8 (<see cref="Registers.S1K"/> - the survey doc
    /// ND500UC-LEARNINGS-FROM-ND5000-AND-FUNCTIONAL-2026-08-11 §2.1 pin):
    /// SETK/CLRK (entries 000454B/000455B, bare K,ONE / K,ZRO) and the
    /// ifkgo / if-kgo branch pair (entries 000276B/000277B, COND,K +
    /// PRF,CEOPT/CEOPF).
    /// </summary>
    /// <remarks>
    /// <para><b>K parity</b>: both CPUs keep K at bit 8 of S1/ST1 (microword:
    /// the SETK/CLRK microwords + the ALU BM#10-&gt;S1 writes at 000334/000335;
    /// functional: Registers.cs packs/unpacks K at bit 8). The functional
    /// InstructionHelpers.cs:200 bit-4 mapping is a KNOWN BUG there, not
    /// evidence - none of these families go through that switch.</para>
    /// <para><b>ifkret is DEFERRED honestly</b>: its taken path is a subroutine
    /// return (B.RETA -&gt; P/L, B.PREVB -&gt; B - ND-05.009.4 ch.13.11), which
    /// needs the call/frame microcode family (the unresolved entry cluster
    /// 000226B-000267B). Its entry cannot be pinned yet; mapping it without the
    /// frame machinery would guess. It ships with the call/frame milestone.</para>
    /// </remarks>
    [TestFixture]
    public class KFlagFamilyOracleTests
    {
        private const uint Prog = OracleRunner.Program;     // 0x5000
        private const uint LocalBase = 0x6000;
        private const uint RecordBase = 0x6800;

        /// <summary>Fresh seed with sentinels (the widening-fixture shape).</summary>
        private static OracleState Seed()
        {
            OracleState s = new OracleState
            {
                L = 0x00051111,
                B = LocalBase,
                R = RecordBase,
            };
            s.X[0] = 0x01010101;
            s.X[1] = 0x02020202;
            s.X[2] = 0x03030303;
            s.X[3] = 0x04040404;
            for (int i = 0; i < 4; i++)
            {
                s.A[i] = 0xA0A0A000u + (uint)i;
                s.E[i] = 0xE0E0E000u + (uint)i;
            }
            return s;
        }

        private static void RunCase(OracleRunner.Tally tally, string name, byte[] code,
            OracleState seed, MemCell[]? memSeed = null)
        {
            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, memSeed);
            tally.Count(name, r);
        }

        /// <summary>SETK (177002B -&gt; 000454B `JMPMAP K,ONE PRF,EOP`) and CLRK
        /// (177003B -&gt; 000455B `JMPMAP K,ZRO PRF,EOP`) from both K states -
        /// and the other main-status flags must SURVIVE (the entry words carry
        /// no ST,SAVA; K is not in the data-status group).</summary>
        [Test]
        public void Oracle_Setk_Clrk()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("setk/clrk");

            for (int k = 0; k <= 1; k++)
            {
                OracleState ss = Seed();
                ss.K = k;
                RunCase(tally, $"setk from K={k}", new byte[] { 0xFE, 0x02 }, ss);

                OracleState sc = Seed();
                sc.K = k;
                RunCase(tally, $"clrk from K={k}", new byte[] { 0xFE, 0x03 }, sc);
            }

            // Flag survival: Z/C/S/O seeded 1 must come out untouched (both
            // sides; the microword side because the K,ONE/K,ZRO word carries
            // no ST,SAVA and the K bit write leaves the rest of S1 alone).
            OracleState sf = Seed();
            sf.Zro = 1;
            sf.Cry = 1;
            sf.Sgn = 1;
            sf.Ovfl = 1;
            RunCase(tally, "setk keeps ZCSO", new byte[] { 0xFE, 0x02 }, sf);
            OracleState sf2 = Seed();
            sf2.Zro = 1;
            sf2.Cry = 1;
            sf2.Sgn = 1;
            sf2.Ovfl = 1;
            sf2.K = 1;
            RunCase(tally, "clrk keeps ZCSO", new byte[] { 0xFE, 0x03 }, sf2);

            tally.AssertAndPrint();
        }

        /// <summary>The K branch pair: IF K GO (320/321B = 0xD0/0xD1, entry
        /// 000276B COND,K CEOPT) and IF -K GO (322/323B = 0xD2/0xD3, entry
        /// 000277B COND,K CEOPF) - taken/not-taken, byte and halfword
        /// displacement, forward and backward; K itself must be UNCHANGED by
        /// the branch on both sides.</summary>
        [Test]
        public void Oracle_Ifkgo_IfNotKgo()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("ifkgo/if-kgo");

            // (opcode, name, K value that TAKES the branch)
            (byte Op, string Name, int TakenK)[] pairs =
            {
                (0xD0, "ifkgo", 1),
                (0xD2, "if-kgo", 0),
            };

            for (int p = 0; p < pairs.Length; p++)
            {
                byte op = pairs[p].Op;
                string name = pairs[p].Name;
                int takenK = pairs[p].TakenK;

                // Byte displacement +6, taken.
                OracleState st = Seed();
                st.K = takenK;
                RunCase(tally, $"{name} taken", new byte[] { op, 0x06 }, st);

                // Byte displacement +6, not taken.
                OracleState sn = Seed();
                sn.K = 1 - takenK;
                RunCase(tally, $"{name} not-taken", new byte[] { op, 0x06 }, sn);

                // Byte displacement BACKWARD (-4), taken (NOOP-seeded target -
                // the 3b branch-fixture convention).
                OracleState sb = Seed();
                sb.K = takenK;
                RunCase(tally, $"{name} backward", new byte[] { op, 0xFC }, sb,
                    new MemCell[] { new MemCell(Prog - 4, 4, 0x03030303) });

                // Halfword displacement +0x10 (the odd opcode of the pair), taken.
                OracleState sh = Seed();
                sh.K = takenK;
                RunCase(tally, $"{name}:H taken", new byte[] { (byte)(op + 1), 0x00, 0x10 }, sh,
                    new MemCell[] { new MemCell(Prog + 0x10, 4, 0x03030303) });

                // Taken with the other flags up: Z/C/S/O and K all survive the
                // branch (no status save on the branch entries).
                OracleState sfl = Seed();
                sfl.K = takenK;
                sfl.Zro = 1;
                sfl.Cry = 1;
                sfl.Sgn = 1;
                sfl.Ovfl = 1;
                RunCase(tally, $"{name} taken keeps flags", new byte[] { op, 0x06 }, sfl);
            }

            tally.AssertAndPrint();
        }

        /// <summary>The error-propagation idiom's key step (manual example:
        /// SETK / IF K GO): a taken ifkgo whose SHADOW bytes are a clrk - the
        /// branch must skip it and K must come out still SET on both engines
        /// (the oracle runner retires one instruction; the clrk bytes prove
        /// the skipped instruction was neither executed nor mis-decoded).</summary>
        [Test]
        public void Oracle_Ifkgo_Skips_Clrk_In_Its_Shadow()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("setk+ifkgo idiom");
            OracleState s = Seed();
            s.K = 1;
            RunCase(tally, "ifkgo over clrk", new byte[] { 0xD0, 0x04, 0xFE, 0x03 }, s);
            tally.AssertAndPrint();
        }
    }
}
