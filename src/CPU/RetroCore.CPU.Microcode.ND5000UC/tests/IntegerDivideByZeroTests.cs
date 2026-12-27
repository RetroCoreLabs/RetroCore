//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// An integer divide by zero leaves the quotient and the status DIV_INT gives it, for all three
    /// signs of the dividend.
    /// </summary>
    /// <remarks>
    /// DIV_INT @024120 saves the data status with ST,SAVA @024130, which resets Z S C O, and then
    /// branches on the dividend at @024132 and @024133:
    ///   positive -> @024133-@024135, quotient = the greatest positive value, OR A,BM14 (DZ);
    ///   negative -> INTDN @024136-@024140, quotient = the most negative value, OR A,SARG=010200 (DZ+S);
    ///   zero     -> INTDZRO @024141-@024143, quotient = 0, OR A,SARG=010040 (DZ+Z).
    /// The manual says the same in 6.5.1: "A division with zero will leave the largest possible value
    /// in the destination with the sign of the dividend, unless the dividend is also zero. Zero divided
    /// by zero gives a result of zero."
    /// The zero arm was missing from the engine's ST,LOAD flag projection, so 0/0 left Z clear.
    /// </remarks>
    [TestFixture]
    public class IntegerDivideByZeroTests
    {
        private const int NoopEntry = 130;   // octal 000202 - a lone G,OOPS word
        private const uint Program = 0x5000;

        [Test]
        public void WordDivideByZero_QuotientAndStatusFollowDivInt()
        {
            // dividend, quotient, Z, S
            (uint dividend, uint quotient, int zero, int sign)[] cases =
            {
                (100u,        0x7FFFFFFFu, 0, 0),
                (0xFFFFFF9Cu, 0x80000000u, 0, 1),   // -100
                (0u,          0u,          1, 0),
            };

            foreach ((uint dividend, uint quotient, int zero, int sign) in cases)
            {
                // A fresh engine per case, the way a corpus vector runs. Sharing one engine makes
                // the zero case read a stale A,ALU,STS: the status word @024141 folds into the OR at
                // @024142, and CpuND5000UC keeps Regs.AluSts separate from the Zro/Sgn/Cry/Ovfl bools,
                // so ST,SAVA @024130 does not clear what A,ALU,STS then returns. That incoherence is
                // named in the ST,LOAD comment in CpuND5000UC.cs and is a separate change.
                CpuND5000UC cpu = new CpuND5000UC();
                cpu.Cs.LoadImage(Path.Combine(
                    TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
                cpu.Memory = new ArrayMicroMemory(256 * 1024);

                // 78 00 = w1 / $0 (constant zero divisor), then NOOP (0x03).
                byte[] code = { 0x78, 0x00, 0x03 };
                for (uint i = 0; i < code.Length; i++) cpu.Memory.Write(Program + i, 1, code[i]);

                cpu.Regs.P = Program;
                cpu.State.Mpc = NoopEntry;
                cpu.StepOneMacroInstruction();      // prime the NoopEntry prologue
                cpu.Regs.Wrf[0] = dividend;         // X1 = I1
                cpu.Regs.Cry = 1;                   // C and O must come out reset
                cpu.Regs.Ovfl = 1;
                cpu.StepOneMacroInstruction();      // execute w1 / $0

                Assert.Multiple(() =>
                {
                    Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(quotient), $"quotient for dividend 0x{dividend:X8}");
                    Assert.That(cpu.Regs.Zro, Is.EqualTo(zero), $"Z for dividend 0x{dividend:X8}");
                    Assert.That(cpu.Regs.Sgn, Is.EqualTo(sign), $"S for dividend 0x{dividend:X8}");
                    Assert.That(cpu.Regs.Cry, Is.EqualTo(0), $"C for dividend 0x{dividend:X8}");
                    Assert.That(cpu.Regs.Ovfl, Is.EqualTo(0), $"O for dividend 0x{dividend:X8}");
                });
            }
        }
    }
}
