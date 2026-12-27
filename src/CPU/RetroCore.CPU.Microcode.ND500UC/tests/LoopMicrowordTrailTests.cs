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
    /// DIAGNOSTIC for the `BRANCH_loop` divergence, which is ONE disagreement replicated 780
    /// times - 18% of every divergence in the golden sweep.
    ///
    /// <para>MEASURED: the corpus expects `Z=0` and the engine produces `Z=1`, on every vector.
    /// The manual settles who is right - ND-05.009.4 gives LOOP's rule as
    /// `modified index = 0 -&gt; Z`, and for this vector shape the index cell is unseeded so the
    /// modified index is 0 + step = 1, i.e. Z CLEAR. The corpus agrees with the manual.</para>
    ///
    /// <para>ALREADY REFUTED, so this does not chase it again: "Z is taken from the ORIGINAL
    /// index". `Alu.Execute` writes `state.MZro` (Alu.cs:206) at CpuND500UC.cs:1443 and the
    /// `ST,SAVA` block that copies it into S1 is at CpuND500UC.cs:1778 - after it. The flag
    /// pipeline is in the right order.</para>
    ///
    /// <para>So the question is about OPERANDS. The body (entry 000314B -&gt; 002273B) is:</para>
    /// <code>
    /// 002273  D,AM#31 ORB ORT SET COND,MZRO        ; step  -> AM#31, condition on step == 0
    /// 002274  D,AM#22 ORB ORT C,SEQ T,JMP 002330   ; limit -> AM#22; step==0 leaves for IOV
    /// 002276  ALU,ADIR A,AM#31 ORT SET COND,MSGN   ; condition on the step's sign
    /// 002277  ALU,A+B A,AM#20 B,AM#31 D,AM#20 ST,SAVA   ; MODIFIED INDEX + the SAVA
    /// </code>
    /// <para>This prints AM#20 (index), AM#31 (step) and AM#22 (limit) at each of those words,
    /// so a swapped or mis-read operand - which would make the sum zero and set Z - is visible
    /// rather than inferred. It also prints whether 002330, the step-is-zero trap path, was
    /// entered at all.</para>
    ///
    /// <para><b>[Explicit]</b> - it prints, it does not assert.</para>
    /// </summary>
    [TestFixture]
    [Explicit("Diagnostic trail for LOOP - prints the operand registers, asserts nothing.")]
    public sealed class LoopMicrowordTrailTests
    {
        /// <summary>
        /// The exact first vector of `BRANCH_loop.json`: `BY LOOP B.10, 1, 100, 0x1000`,
        /// bytes and seeds copied from the corpus so this measures what the sweep measures.
        /// </summary>
        [Test]
        public void Trail_BY_Loop_B10_step1_limit100()
        {
            byte[] code =
            {
                0xFD, 0x2D,                     // BY LOOP
                0xC1, 0x0A,                     // op1 index  : B.10
                0xC4, 0x00, 0x00, 0x00, 0x01,   // op2 step   : 1
                0xC4, 0x00, 0x00, 0x00, 0x64,   // op3 limit  : 100
                0xC4, 0x00, 0x00, 0x10, 0x00,   // displacement 0x1000
            };
            var seedMem = new System.Collections.Generic.List<OracleRunner.MemCell>
            {
                new OracleRunner.MemCell(0x2000, 4, 1),     // the corpus seeds 8192 -> 1
                new OracleRunner.MemCell(0x2004, 4, 10),    // and 8196 -> 10
            };

            OracleState seed = new OracleState { B = 0x2000 };
            var lines = new System.Collections.Generic.List<string>();
            bool sawIovPath = false;

            try
            {
                OracleRunner.RunMicroOnly(code, seed, seedMem.ToArray(), null,
                    out _, 1, false, null, null, 4096, cpu =>
                    {
                        // Decimal, with the octal beside it. Converting 0o2273 by eye gave
                        // 0x2BB on the first attempt - it is 1211 = 0x4BB, every value 0x200
                        // low. Octal microword addresses do not survive casual hex conversion.
                        int mpc = cpu.State.Mpc;
                        if (mpc == 1240)            // 002330B - the step==0 trap path
                        {
                            sawIovPath = true;
                        }
                        if (mpc == 1211 || mpc == 1212 || mpc == 1214 || mpc == 1215)
                        {
                            // 002273B / 002274B / 002276B / 002277B
                            lines.Add($"  mpc={System.Convert.ToString(mpc, 8),-6} "
                                + $"AM20(index)=0x{cpu.Regs.Am[0x10]:X8} "
                                + $"AM31(step)=0x{cpu.Regs.Am[0x19]:X8} "
                                + $"AM22(limit)=0x{cpu.Regs.Am[0x12]:X8} "
                                + $"MZro={cpu.State.MZro} S1=0x{cpu.Regs.S1:X8}");
                        }
                    });
            }
            catch (System.Exception ex)
            {
                TestContext.Out.WriteLine($"  threw: {ex.GetType().Name}: {ex.Message}");
            }

            TestContext.Out.WriteLine("=== BY LOOP B.10, 1, 100, 0x1000 - operand registers ===");
            TestContext.Out.WriteLine("  corpus expects Z=0 (modified index = 0 + 1 = 1); engine gives Z=1");
            for (int i = 0; i < lines.Count; i++)
            {
                TestContext.Out.WriteLine(lines[i]);
            }
            TestContext.Out.WriteLine($"  step-is-zero path (002330B) entered: {sawIovPath}");
        }
    }
}
