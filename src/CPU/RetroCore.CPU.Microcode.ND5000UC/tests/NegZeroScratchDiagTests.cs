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
    /// Reports the scratch registers the single-float TEST's status latch actually reads.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this exists</b></para>
    /// <c>FloatTest_NegZero_KnownDivergence</c> measures the OUTCOME (microword S=0, functional
    /// S=1) but not the CAUSE. The carve of the real B30 says where the answer comes from:
    ///  - The whole instruction is 20 microwords, straight line, no branches, no EXUC sneaks.
    ///  - The magnitude mask at <c>0o3001</c> is <c>ALU,AND A,SRF4 B,SC1</c> with <c>DEST=D,NONE</c>
    ///    and <c>STATUS=(hold)</c> - it writes nothing and latches nothing, so <c>SC1</c> keeps the
    ///    ORIGINAL operand with its sign.
    ///  - The FINAL main-status latch is <c>0o3211</c>: <c>ALU,OR A,SC3 B,SC4 -&gt; ST,SAVA</c>.
    ///  - <c>SC3</c> and <c>SC4</c> are READ three times in those 20 words and WRITTEN in none of
    ///    them, so they arrive from the ADACT/ICA operand machinery.
    /// So the sign the macro program sees is decided by <c>SC3 OR SC4</c>, and this reports them.
    ///
    /// <para><b>Reports, does not assert</b></para>
    /// The correct value is under adjudication - ND-500 Reference Manual 10.11 says
    /// <c>result.signbit XOR Overflow -&gt; S</c> (S=1), the microword measures S=0, and the
    /// precedent in <c>Test.cs</c> (the TEST_BI carry case) is that the microcode wins over 10.11
    /// once it has been traced. Asserting either here would fabricate that adjudication, so this
    /// only asserts what is independently known: that the instruction ran.
    ///
    /// <para>WRF encoding order (not architectural order): SC1=Wrf[8], SC3=Wrf[10], SC4=Wrf[11],
    /// SC5=Wrf[16].</para>
    /// </remarks>
    [TestFixture]
    public class NegZeroScratchDiagTests
    {
        // TEST <float constant>: 45 CF <4 big-endian bytes>. 0xCF = constant operand specifier.
        private static byte[] TestConst(uint bits) => new byte[]
        {
            0x45, 0xCF,
            (byte)(bits >> 24), (byte)(bits >> 16), (byte)(bits >> 8), (byte)bits,
        };

        [TestCase(0x80000000u, TestName = "NegZeroScratch_minus0p0")]
        [TestCase(0x00000000u, TestName = "NegZeroScratch_plus0p0")]
        [TestCase(0xBF800000u, TestName = "NegZeroScratch_minus1p0")]
        [TestCase(0x3F800000u, TestName = "NegZeroScratch_plus1p0")]
        public void ReportScratchRegistersAfterFloatTest(uint bits)
        {
            MacroOracleState seed = new MacroOracleState { B = 8192 };
            MacroInstructionOracle.Result r =
                MacroInstructionOracle.RunBoth(TestConst(bits), seed, 8192, null, null);

            CpuND5000UC? cpu = MacroInstructionOracle.LastMicroCpu;
            Assert.That(cpu, Is.Not.Null, "the microword engine must have run");

            uint sc1 = cpu.Regs.Wrf[8];
            uint sc3 = cpu.Regs.Wrf[10];
            uint sc4 = cpu.Regs.Wrf[11];
            uint sc5 = cpu.Regs.Wrf[16];

            TestContext.Out.WriteLine(
                $"operand=0x{bits:X8}  micro Z={r.Micro.Zro} S={r.Micro.Sgn}   "
                + $"functional Z={r.Functional.Zro} S={r.Functional.Sgn}");
            TestContext.Out.WriteLine(
                $"    SC1=0x{sc1:X8} SC3=0x{sc3:X8} SC4=0x{sc4:X8} SC5=0x{sc5:X8}");
            TestContext.Out.WriteLine(
                $"    SC3|SC4=0x{sc3 | sc4:X8}  (this is what 0o3211's ALU,OR latches into ST,SAVA)");
        }
    }
}
