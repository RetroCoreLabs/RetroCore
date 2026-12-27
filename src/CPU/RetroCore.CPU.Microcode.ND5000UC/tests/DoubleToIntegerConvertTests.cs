//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// The DOUBLE-to-integer conversions (`d byconv`, `d hconv`, `d wconv` - 0xFD5E/0xFD5F/0xFD60,
    /// DCONVBY 0o2733 / DCONVH 0o2736 / DCONVW 0o2741) with a register source: the microword engine
    /// produces the functional engine's integer.
    /// </summary>
    /// <remarks>
    /// B31 cause 4 (ND5000UC BUGS.md, 2026-09-27): CPU-STAT's heap init runs
    /// <c>d byconv b.0x1C,r1</c> (0x080040D4) and <c>d byconv r4,r1</c> (0x08004145); the oracle
    /// with the live values (DconvbyMemoryOperandTests) gave W1 = 0 on the microword engine for
    /// 1.0 where the functional gives 1. This fixture separates the memory operand from the
    /// conversion itself: register source D4, three destination widths, two values.
    /// </remarks>
    [TestFixture]
    public class DoubleToIntegerConvertTests
    {
        [TestCase(0x5E, 1.0, TestName = "d_byconv_r4_r1_of_1")]
        [TestCase(0x5E, 100.75, TestName = "d_byconv_r4_r1_of_100_75")]
        [TestCase(0x5F, 1.0, TestName = "d_hconv_r4_r1_of_1")]
        [TestCase(0x5F, 300.5, TestName = "d_hconv_r4_r1_of_300_5")]
        [TestCase(0x60, 1.0, TestName = "d_wconv_r4_r1_of_1")]
        [TestCase(0x60, 70000.25, TestName = "d_wconv_r4_r1_of_70000_25")]
        public void DoubleToInteger_RegisterSource_MatchesFunctional(int secondOpcodeByte, double value)
        {
            byte[] op = { 0xFD, (byte)secondOpcodeByte, 0xD3, 0xD0 };   // source D4 (r4), destination r1
            MacroOracleState seed = new MacroOracleState { B = 8192 };
            ulong bits = Aap.DoubleFromDouble(value, out _, out _);
            seed.A[3] = (uint)(bits >> 32);
            seed.E[3] = (uint)bits;
            seed.X[0] = 0xDEADBEEF;

            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(op, seed, seed.B, (MacroInstructionOracle.MemCell[]?)null, null);
            TestContext.Out.WriteLine($"0xFD{secondOpcodeByte:X2} {value}: func X1={r.Functional.X[0]:X8} Z={r.Functional.Zro} S={r.Functional.Sgn} | micro X1={r.Micro.X[0]:X8} Z={r.Micro.Zro} S={r.Micro.Sgn} | diff: {r.Diff}");
            Assert.That(r.Match, Is.True, r.Diff);
        }
    }
}
