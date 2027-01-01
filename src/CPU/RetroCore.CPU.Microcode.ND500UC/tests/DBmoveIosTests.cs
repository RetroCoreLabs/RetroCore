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
    /// CAT-CAT5's `FE 7B C4 08022CB0 C1 4C 08` at 08019944 (two-byte opcode
    /// 177173B, entry 000664B) took the illegal-operand arm 003022B/003023B on
    /// the microword lane; the functional lane runs it. Bench reproduction with
    /// the boot's operand values (the D at the absolute address reads
    /// 000000CC 00000000).
    /// </summary>
    [TestFixture]
    public sealed class DBmoveIosTests
    {
        private static string Shape(byte[] code, OracleRunner.MemCell[] mem)
        {
            try
            {
                OracleState final = OracleRunner.RunMicroOnly(code, new OracleState { B = 0x3000 }, mem, null, out _, budgetOverride: 4096);
                return $"ran P=0x{final.P:X8}";
            }
            catch (System.Exception ex)
            {
                return ex.Message.Contains("W,IO strobe") ? "TRAPPED (answer path reached)" : ex.GetType().Name + ": " + ex.Message;
            }
        }

        /// <summary>Which operand shape trips the illegal-operand arm.</summary>
        [Test]
        public void Diagnostic_Fe7b_ShapeGrid()
        {
            OracleRunner.MemCell[] mem =
            {
                new OracleRunner.MemCell(0x2CB0, 4, 0x000000CC), new OracleRunner.MemCell(0x2CB4, 4, 0),
                new OracleRunner.MemCell(0x3040, 4, 0x11111111), new OracleRunner.MemCell(0x3044, 4, 0x22222222),
                new OracleRunner.MemCell(0x304C, 4, 0), new OracleRunner.MemCell(0x3050, 4, 0),
                new OracleRunner.MemCell(0x3060, 4, 8),
            };
            TestContext.Out.WriteLine("src abs, dst local, count const $8 : " + Shape(new byte[] { 0xFE, 0x7B, 0xC4, 0x00, 0x00, 0x2C, 0xB0, 0xC1, 0x4C, 0x08 }, mem));
            TestContext.Out.WriteLine("src local, dst local, count const $8: " + Shape(new byte[] { 0xFE, 0x7B, 0xC1, 0x40, 0xC1, 0x4C, 0x08 }, mem));
            TestContext.Out.WriteLine("src abs, dst local, count mem b.60  : " + Shape(new byte[] { 0xFE, 0x7B, 0xC4, 0x00, 0x00, 0x2C, 0xB0, 0xC1, 0x4C, 0xC1, 0x60 }, mem));
            TestContext.Out.WriteLine("src local, dst local, count mem b.60: " + Shape(new byte[] { 0xFE, 0x7B, 0xC1, 0x40, 0xC1, 0x4C, 0xC1, 0x60 }, mem));
            Assert.Pass();
        }

        private static string Ring(byte[] code, OracleRunner.MemCell[] mem)
        {
            ushort[] ring = System.Array.Empty<ushort>();
            string tail = "";
            try
            {
                OracleRunner.RunMicroOnly(code, new OracleState { B = 0x3000 }, mem, null, out _,
                    budgetOverride: 4096, microInspect: cpu => ring = cpu.CsRing());
            }
            catch (System.Exception ex) { tail = " THREW " + (ex.Message.Contains("W,IO") ? "IOS(answer path)" : ex.Message); }
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            int from = 0;
            for (int i = ring.Length - 1; i >= 0; i--) { if (ring[i] == 0x1B4) { from = i; break; } }
            for (int i = from; i < ring.Length; i++) sb.Append(System.Convert.ToString(ring[i], 8)).Append(' ');
            return sb + tail;
        }

        /// <summary>DECIDER: what does the FUNCTIONAL lane do with a constant-count D BMOVE?
        /// If it also traps, the microword IOS is correct and CAT-CAT5's problem is upstream.</summary>
        [Test]
        public void Functional_Fe7b_ConstCount_TrapsOrRuns()
        {
            byte[] code = { 0xFE, 0x7B, 0xC4, 0x00, 0x00, 0x2C, 0xB0, 0xC1, 0x4C, 0x08 };
            OracleState seed = new OracleState { B = 0x3000 };
            OracleRunner.MemCell[] mem =
            {
                new OracleRunner.MemCell(0x2CB0, 4, 0x11111111), new OracleRunner.MemCell(0x2CB4, 4, 0x22222222),
                new OracleRunner.MemCell(0x304C, 4, 0), new OracleRunner.MemCell(0x3050, 4, 0),
            };
            string res;
            try
            {
                OracleState f = OracleRunner.RunFunctionalOnly(code, seed, mem, mem, out uint[] fm);
                res = $"RAN P=0x{f.P:X8} dst=0x{fm[2]:X8},0x{fm[3]:X8}";
            }
            catch (System.Exception ex) { res = "THREW " + ex.GetType().Name + ": " + ex.Message; }
            TestContext.Out.WriteLine("functional const-count D BMOVE: " + res);
            Assert.Pass();
        }

        /// <summary>DECISIVE 2026-09-06: force a MEMORY-count D BMOVE onto the 003304B
        /// (backward) arm by placing the count operand BELOW the destination
        /// (dest 0x304C &gt; count-operand-addr 0x3010 -&gt; MCRY=1 -&gt; 003304B). If it
        /// still copies, the 003304B arm WORKS and the const bug is pure arm
        /// MISROUTING (AL#31). If it copies nothing, the 003304B arm arithmetic
        /// is itself broken. Diagnostic - prints, does not assert.</summary>
        [Test]
        public void Diagnostic_Fe7b_MemCountForcedOntoBackwardArm()
        {
            // count at b.10 = 0x3010 (BELOW dest b.4C=0x304C); source abs 0x2CB0; count=8 bytes.
            byte[] code = { 0xFE, 0x7B, 0xC4, 0x00, 0x00, 0x2C, 0xB0, 0xC1, 0x4C, 0xC1, 0x10 };
            OracleState seed = new OracleState { B = 0x3000 };
            OracleRunner.MemCell[] mem =
            {
                new OracleRunner.MemCell(0x2CB0, 4, 0x11111111), new OracleRunner.MemCell(0x2CB4, 4, 0x22222222),
                new OracleRunner.MemCell(0x3010, 4, 8),              // count operand, BELOW dest
                new OracleRunner.MemCell(0x304C, 4, 0), new OracleRunner.MemCell(0x3050, 4, 0),
            };
            string res;
            try
            {
                OracleRunner.RunMicroOnly(code, seed, mem, mem, out uint[] mv, budgetOverride: 4096);
                res = $"ran dst=0x{mv[3]:X8},0x{mv[4]:X8}";   // mv[3]=0x304C, mv[4]=0x3050
            }
            catch (System.Exception ex) { res = "THREW " + (ex.Message.Contains("W,IO") ? "IOS" : ex.Message); }
            TestContext.Out.WriteLine("mem count forced onto backward arm: " + res);
            Assert.Pass();
        }

        /// <summary>Const count (traps) vs memory count (runs) - where the D BMOVE body forks.</summary>
        [Test]
        public void Diagnostic_Fe7b_ConstVsMemCountRing()
        {
            OracleRunner.MemCell[] mem =
            {
                new OracleRunner.MemCell(0x2CB0, 4, 0x000000CC), new OracleRunner.MemCell(0x2CB4, 4, 0),
                new OracleRunner.MemCell(0x304C, 4, 0), new OracleRunner.MemCell(0x3050, 4, 0),
                new OracleRunner.MemCell(0x3060, 4, 8),
            };
            TestContext.Out.WriteLine("CONST count $8 : " + Ring(new byte[] { 0xFE, 0x7B, 0xC4, 0x00, 0x00, 0x2C, 0xB0, 0xC1, 0x4C, 0x08 }, mem));
            TestContext.Out.WriteLine("MEM count b.60 : " + Ring(new byte[] { 0xFE, 0x7B, 0xC4, 0x00, 0x00, 0x2C, 0xB0, 0xC1, 0x4C, 0xC1, 0x60 }, mem));
            Assert.Pass();
        }

        /// <summary>REGISTER WALK 2026-09-06: dump Ea1/Ea2/Dp/AM#11(=Am[9])/AM#23(=Am[19])
        /// per tick through the copy body (003275B-003346B = 0x6BD-0x6E6) of the
        /// const-count D BMOVE, to see whether the +4 backward arm (003304B->3317B)
        /// advances EA1/EA2 and decrements the loop counter, or copies nothing.
        /// Prints, does not assert.</summary>
        [Test]
        public void Diagnostic_Fe7b_ConstCount_RegisterWalk()
        {
            // mem count at b.10=0x3010 (BELOW dest b.4C=0x304C) -> MCRY -> the 003304B
            // backward arm, WITHOUT tripping the const-count trap gate, so the copy body runs.
            byte[] code = { 0xFE, 0x7B, 0xC4, 0x00, 0x00, 0x2C, 0xB0, 0xC1, 0x4C, 0xC1, 0x10 };
            OracleState seed = new OracleState { B = 0x3000 };
            OracleRunner.MemCell[] mem =
            {
                new OracleRunner.MemCell(0x2CB0, 4, 0x000000CC), new OracleRunner.MemCell(0x2CB4, 4, 0),
                new OracleRunner.MemCell(0x3010, 4, 8),   // count operand, below dest
                new OracleRunner.MemCell(0x304C, 4, 0), new OracleRunner.MemCell(0x3050, 4, 0),
            };
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            System.Action<CpuND500UC> walk = cpu =>
            {
                int mpc = cpu.State.Mpc;
                if (mpc >= 0x6BD && mpc <= 0x6E6)   // 003275B..003346B copy body
                {
                    sb.Append(System.Convert.ToString(mpc, 8))
                      .Append(": Ea1=0x").Append(cpu.Regs.Ea1.ToString("X"))
                      .Append(" Ea2=0x").Append(cpu.Regs.Ea2.ToString("X"))
                      .Append(" Dp=0x").Append(cpu.Regs.Dp.ToString("X"))
                      .Append(" AM11=0x").Append(cpu.Regs.Am[9].ToString("X"))
                      .Append(" AM23=0x").Append(cpu.Regs.Am[19].ToString("X"))
                      .Append(" Datop=").Append(cpu.Prefetch.OperandInMemory)
                      .Append('\n');
                }
            };
            string tail = "";
            try
            {
                OracleRunner.RunMicroOnly(code, seed, mem, mem, out uint[] mv, budgetOverride: 4096, microPerTick: walk);
                tail = $"dst=0x{mv[3]:X8},0x{mv[4]:X8}";
            }
            catch (System.Exception ex) { tail = "THREW " + (ex.Message.Contains("W,IO") ? "IOS" : ex.Message); }
            TestContext.Out.WriteLine("copy-body register walk:\n" + sb + "result: " + tail);
            Assert.Pass();
        }

        /// <summary>SOURCE-BASE hunt 2026-09-06 (after PART 1 clears the trap): the TRUE
        /// const case now runs the copy loop but copies dst=0 - the read pointer never
        /// reaches the source 0x2CB0. Dump every candidate base register at the setup
        /// words so we can see WHERE the source address is lost. Prints, does not assert.</summary>
        [Test]
        public void Diagnostic_Fe7b_ConstCount_SourceBaseHunt()
        {
            // TRUE const case: src abs 0x2CB0, dst local b.4C=0x304C, count const $8.
            byte[] code = { 0xFE, 0x7B, 0xC4, 0x00, 0x00, 0x2C, 0xB0, 0xC1, 0x4C, 0x08 };
            OracleState seed = new OracleState { B = 0x3000 };
            OracleRunner.MemCell[] mem =
            {
                new OracleRunner.MemCell(0x2CB0, 4, 0x11111111), new OracleRunner.MemCell(0x2CB4, 4, 0x22222222),
                new OracleRunner.MemCell(0x304C, 4, 0), new OracleRunner.MemCell(0x3050, 4, 0),
            };
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            System.Action<CpuND500UC> walk = cpu =>
            {
                int mpc = cpu.State.Mpc;
                // setup words of interest: 3275,3276,3277,3301,3302,3303,3304,3306,3310,3315
                if (mpc == 0x6BD || mpc == 0x6BE || mpc == 0x6BF || mpc == 0x6C1 || mpc == 0x6C2
                    || mpc == 0x6C3 || mpc == 0x6C4 || mpc == 0x6C6 || mpc == 0x6C8 || mpc == 0x6CD)
                {
                    sb.Append(System.Convert.ToString(mpc, 8))
                      .Append(": EA1=0x").Append(cpu.Regs.Ea1.ToString("X"))
                      .Append(" EA2=0x").Append(cpu.Regs.Ea2.ToString("X"))
                      .Append(" DP=0x").Append(cpu.Regs.Dp.ToString("X"))
                      .Append(" AL31=0x").Append(cpu.Regs.Al[25].ToString("X"))
                      .Append(" AL32=0x").Append(cpu.Regs.Al[26].ToString("X"))
                      .Append(" AM22=0x").Append(cpu.Regs.Am[18].ToString("X"))
                      .Append(" AM24=0x").Append(cpu.Regs.Am[20].ToString("X"))
                      .Append('\n');
                }
            };
            string tail = "";
            try
            {
                OracleRunner.RunMicroOnly(code, seed, mem, mem, out uint[] mv, budgetOverride: 4096, microPerTick: walk);
                tail = $"dst=0x{mv[2]:X8},0x{mv[3]:X8}";
            }
            catch (System.Exception ex) { tail = "THREW " + ex.Message; }
            TestContext.Out.WriteLine("source-base hunt (const, src=0x2CB0 dst=0x304C):\n" + sb + "result: " + tail);
            Assert.Pass();
        }

        /// <summary>CONST-count DATOP walk 2026-09-06: the const case TRAPS at 3277B.
        /// Log DatopFlag + NextOperandIsConstant at the setup words (3275B-3277B) to
        /// see EXACTLY what DATOP reflects (and whether the const count is in _ops).
        /// Prints, does not assert.</summary>
        [Test]
        public void Diagnostic_Fe7b_ConstCount_DatopWalk()
        {
            byte[] code = { 0xFE, 0x7B, 0xC4, 0x00, 0x00, 0x2C, 0xB0, 0xC1, 0x4C, 0x08 };
            OracleState seed = new OracleState { B = 0x3000 };
            OracleRunner.MemCell[] mem =
            {
                new OracleRunner.MemCell(0x2CB0, 4, 0x000000CC), new OracleRunner.MemCell(0x2CB4, 4, 0),
                new OracleRunner.MemCell(0x304C, 4, 0), new OracleRunner.MemCell(0x3050, 4, 0),
            };
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            System.Action<CpuND500UC> walk = cpu =>
            {
                int mpc = cpu.State.Mpc;
                if (mpc >= 0x6BD && mpc <= 0x6E6)
                {
                    sb.Append(System.Convert.ToString(mpc, 8))
                      .Append(": Datop=").Append(cpu.Prefetch.OperandInMemory)
                      .Append(" NextConst=").Append(cpu.Prefetch.OperandIsConstant)
                      .Append(" Ea1=0x").Append(cpu.Regs.Ea1.ToString("X"))
                      .Append('\n');
                }
            };
            string tail = "";
            try
            {
                OracleRunner.RunMicroOnly(code, seed, mem, mem, out uint[] mv, budgetOverride: 4096, microPerTick: walk);
                tail = $"ran dst=0x{mv[2]:X8},0x{mv[3]:X8}";
            }
            catch (System.Exception ex) { tail = "THREW " + (ex.Message.Contains("W,IO") ? "IOS/answer" : ex.Message); }
            TestContext.Out.WriteLine("const-count DATOP walk:\n" + sb + "result: " + tail);
            Assert.Pass();
        }

        [Test]
        public void Diagnostic_Fe7b_WhatHappens()
        {
            byte[] code = { 0xFE, 0x7B, 0xC4, 0x00, 0x00, 0x2C, 0xB0, 0xC1, 0x4C, 0x08 };
            OracleState seed = new OracleState { B = 0x3000 };
            OracleRunner.MemCell[] mem =
            {
                new OracleRunner.MemCell(0x2CB0, 4, 0x000000CC),
                new OracleRunner.MemCell(0x2CB4, 4, 0x00000000),
                new OracleRunner.MemCell(0x304C, 4, 0x00000000),
            };
            string err = "";
            OracleState final = new OracleState();
            ushort[] ring = System.Array.Empty<ushort>();
            try
            {
                final = OracleRunner.RunMicroOnly(code, seed, mem, null, out _, budgetOverride: 4096,
                    microInspect: cpu => ring = cpu.CsRing());
            }
            catch (System.Exception ex) { err = ex.GetType().Name + ": " + ex.Message; }
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < ring.Length; i++) sb.Append(System.Convert.ToString(ring[i], 8)).Append(' ');
            TestContext.Out.WriteLine((err.Length > 0 ? "THREW " + err : $"P=0x{final.P:X8}") + " ring: " + sb);
            Assert.Pass();
        }
    }
}
