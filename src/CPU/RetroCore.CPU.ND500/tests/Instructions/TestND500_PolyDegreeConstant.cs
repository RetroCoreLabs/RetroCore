//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Linq;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Tests.Models;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// POLY degree operand, ND-05.009.4 12.3: "&lt;m&gt; must always be a positive constant less than
    /// 256, otherwise an illegal operand specifier trap condition occurs"; trap conditions "...
    /// Illegal operand specifier (IOS)".
    /// </summary>
    /// <remarks>
    /// Each case is "F1 POLY B.8, &lt;m&gt;, B.16" with x = 3.0 at B+8 and the coefficient 2.0 at
    /// B+16. A short constant degree runs; an absolute address, a B-relative operand and a register
    /// as the degree must raise IOS. Before the check the decoder read such an operand's constant
    /// field as the degree and the instruction ran without a trap. nd500x has the same cases in
    /// test/test_poly_degree_constant.c.
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    public class TestND500_PolyDegreeConstant
    {
        private const uint B = 0x2000;

        private static ND500Test Case(string assembly)
        {
            var assembled = RetroCore.CPU.ND500.Assembler.ND500Assembler.AssembleSingleStatement(assembly);
            Assert.That(assembled.Success, Is.True, assembly + ": " + string.Join("; ", assembled.Errors));
            int[] bytes = assembled.Bytes.Select(b => (int)b).ToArray();
            return new ND500Test
            {
                Name = assembly,
                Bytes = bytes,
                Initial = new ND500State
                {
                    Regs = new ND500RegisterState { PC = 0x1000, B = B },
                    // x = 3.0 (40A00000H) at B+8, coefficient 2.0 (40800000H) at B+16
                    Ram = new[]
                    {
                        new[] { (int)B + 8, 0x40 }, new[] { (int)B + 9, 0xA0 },
                        new[] { (int)B + 16, 0x40 }, new[] { (int)B + 17, 0x80 },
                    },
                },
                Final = new ND500State { Regs = new ND500RegisterState() },
                ExpectedTrap = ND500OpcodeTester.MapTrapConditionToName(CpuND500.TrapCondition.IOS),
                ExpectedTrapBits = (ulong)CpuND500.TrapCondition.IOS,
            };
        }

        private static void Run(ND500Test test)
        {
            TestResult r = ND500OpcodeTester.ExecuteTest(test, 0);
            Assert.That(r.Passed, Is.True, test.Name + ": " + r);
        }

        /// <summary>Degree $0 (a short constant): F1 = 2.0, no trap.</summary>
        [Test]
        public void ConstantDegree_Runs()
        {
            ND500Test t = Case("F1 POLY B.8, $0, B.16");
            t.ExpectedTrap = null;
            t.ExpectedTrapBits = null;
            t.Final.Regs.PC = 0x1000u + (uint)t.Bytes.Length;
            t.Final.Regs.A1 = 0x40800000u;
            Run(t);
        }

        /// <summary>Degree given as the absolute address 0: IOS.</summary>
        [Test]
        public void AbsoluteDegree_TrapsIos() => Run(Case("F1 POLY B.8, 0, B.16"));

        /// <summary>Degree given as the memory operand B.24: IOS.</summary>
        [Test]
        public void LocalDegree_TrapsIos() => Run(Case("F1 POLY B.8, B.24, B.16"));

        /// <summary>Degree given as register R1: IOS.</summary>
        [Test]
        public void RegisterDegree_TrapsIos() => Run(Case("F1 POLY B.8, R1, B.16"));
    }
}
