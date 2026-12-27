//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Linq;
using RetroCore.CPU.ND500.Tests.Models;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// F and D INCR (10.19) status bits, from ND-05.009.4:
    /// <list type="bullet">
    /// <item><description>10.19 trap conditions: "Integer overflow (O)" only; no floating overflow is named.</description></item>
    /// <item><description>6.5.1: "Integer Overflow may be set only when performing integer arithmetic; otherwise
    /// it is cleared", and "All data status bits not mentioned are reset".</description></item>
    /// <item><description>Appendix I (page 403, checked on the scan): the INCR row reads O = I ("set or reset if
    /// integer instruction, otherwise cleared"), IVO, DZ, FU, FO, BO = C ("unconditionally cleared").</description></item>
    /// <item><description>7.2.7: a sum is rounded up only when the guard bit G is 1. The largest F or D value
    /// plus 1 has G = 0 (1 is far below half a unit in the last place), so the sum rounds to the
    /// largest value and no float INCR can overflow.</description></item>
    /// </list>
    /// So a float INCR leaves C, O, FO and FU clear whatever they held before, and the largest value
    /// stays the largest value. The same cases are in nd500x test/test_float_incr_status.c.
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    public class TestND500_FloatIncrStatus
    {
        private const uint CBit = 1u << 6;
        private const uint OBit = 1u << 9;
        private const uint FuBit = 1u << 13;
        private const uint FoBit = 1u << 14;
        private const uint Before = CBit | OBit | FuBit | FoBit;

        private static ND500Test Case(string name, string assembly)
        {
            var assembled = RetroCore.CPU.ND500.Assembler.ND500Assembler.AssembleSingleStatement(assembly);
            Assert.That(assembled.Success, Is.True, assembly + ": " + string.Join("; ", assembled.Errors));
            int[] bytes = assembled.Bytes.Select(b => (int)b).ToArray();
            return new ND500Test
            {
                Name = name,
                Bytes = bytes,
                Initial = new ND500State { Regs = new ND500RegisterState { PC = 0x1000, ST = Before } },
                Final = new ND500State { Regs = new ND500RegisterState { PC = 0x1000u + (uint)bytes.Length, ST = 0 } },
            };
        }

        private static void Run(ND500Test test)
        {
            TestResult r = ND500OpcodeTester.ExecuteTest(test, 0);
            Assert.That(r.Passed, Is.True, test.Name + ": " + r);
        }

        /// <summary>F 1.0 (40400000H) + 1 = 2.0 (40800000H); C, O, FU, FO set before, all clear after.</summary>
        [Test]
        public void F_Incr_ClearsCarryOverflowAndFloatBits()
        {
            ND500Test t = Case("F INCR F1 with 1.0, C O FU FO set before", "F INCR A1");
            t.Initial.Regs.A1 = 0x40400000u;
            t.Final.Regs.A1 = 0x40800000u;
            Run(t);
        }

        /// <summary>F largest value 7FFFFFFFH + 1 rounds back to 7FFFFFFFH (7.2.7); no O, no FO.</summary>
        [Test]
        public void F_Incr_LargestValue_DoesNotOverflow()
        {
            ND500Test t = Case("F INCR F1 with the largest F, C O FU FO set before", "F INCR A1");
            t.Initial.Regs.A1 = 0x7FFFFFFFu;
            t.Final.Regs.A1 = 0x7FFFFFFFu;
            Run(t);
        }

        /// <summary>D largest value 7FFFFFFFFFFFFFFFH + 1 rounds back to itself (7.2.7); no O, no FO.</summary>
        [Test]
        public void D_Incr_LargestValue_DoesNotOverflow()
        {
            ND500Test t = Case("D INCR D1 with the largest D, C O FU FO set before", "D INCR A1");
            t.Initial.Regs.A1 = 0x7FFFFFFFu;
            t.Initial.Regs.E1 = 0xFFFFFFFFu;
            t.Final.Regs.A1 = 0x7FFFFFFFu;
            t.Final.Regs.E1 = 0xFFFFFFFFu;
            Run(t);
        }
    }
}
