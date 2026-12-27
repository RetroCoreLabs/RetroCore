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
    /// DIAGNOSTIC, not a pin: the microword path a POLY actually takes, so the route it
    /// leaves by can be READ instead of guessed. Prints every control-store address visited
    /// until the instruction retires or the budget runs out.
    ///
    /// <para>The intended path (entry 000244B, body 002027B onward) is quoted in
    /// <see cref="PolyOracleTests"/>. The two known ways OUT of it are
    /// <c>002030B</c>'s <c>C,SEQ ... F,JMP 002352</c> - taken when the degree operand is not
    /// a constant - and the deferred float-trap tail at 002042B-002044B.</para>
    ///
    /// <para><b>[Explicit]</b> - it prints, it does not assert.</para>
    /// </summary>
    [TestFixture]
    [Explicit("Diagnostic trail for POLY - prints the microword path, asserts nothing.")]
    public sealed class PolyMicrowordTrailTests
    {
        /// <summary>F1 POLY x,1,c1,c0 with a genuine short-constant degree.</summary>
        [Test]
        public void Trail_Poly_Degree1()
        {
            var code = new System.Collections.Generic.List<byte> { 0xFC, 0xE0 };
            code.Add(0xC4); code.Add(0x00); code.Add(0x00); code.Add(0x60); code.Add(0x90);
            code.Add(0x01);                                   // degree 1 = short constant
            var seedMem = new System.Collections.Generic.List<OracleRunner.MemCell>
            {
                new OracleRunner.MemCell(0x6090, 4, 0),
            };
            for (int i = 0; i < 2; i++)
            {
                uint addr = (uint)(0x60A0 + i * 4);
                code.Add(0xC4);
                code.Add((byte)(addr >> 24)); code.Add((byte)(addr >> 16));
                code.Add((byte)(addr >> 8)); code.Add((byte)addr);
                seedMem.Add(new OracleRunner.MemCell(addr, 4, 0));
            }

            OracleState seed = new OracleState { B = 0x6000, R = 0x6800 };
            var path = new System.Collections.Generic.List<int>();
            try
            {
                OracleRunner.RunMicroOnly(code.ToArray(), seed, seedMem.ToArray(), null,
                    out _, 1, false, null, null, 4096, cpu =>
                    {
                        if (path.Count < 160)
                        {
                            path.Add(cpu.State.Mpc);
                        }
                    });
            }
            catch (System.Exception ex)
            {
                TestContext.Out.WriteLine($"  threw: {ex.GetType().Name}: {ex.Message}");
            }

            TestContext.Out.WriteLine("=== POLY F1 x,1,c1,c0 - microword path (octal) ===");
            var line = new System.Text.StringBuilder("  ");
            for (int i = 0; i < path.Count; i++)
            {
                line.Append(System.Convert.ToString(path[i], 8)).Append(' ');
                if ((i + 1) % 12 == 0)
                {
                    TestContext.Out.WriteLine(line.ToString());
                    line.Clear();
                    line.Append("  ");
                }
            }
            if (line.Length > 2)
            {
                TestContext.Out.WriteLine(line.ToString());
            }
        }
    }
}
