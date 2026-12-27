//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;   // StopMode
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// The five 1987 instruction words that PLANC-500 G writes and that the ND-500 CPU does not
    /// build: W NCPLC (FFFEH), BY WHOLE (FE9DH), BY RHOLE (FE9EH), FE9FH and FE77H.
    /// </summary>
    /// <remarks>
    /// Each must stop the CPU (CRASHED) with a reason that names the word, and must NOT raise
    /// the illegal instruction trap: the codes are listed in ND-05.009.4, so that trap would be
    /// an answer nobody can show the machine gives.
    /// Why they are not built (nd-lang docs/BUGS.md P33):
    /// PLANC-500 G writes each with three operands (its object for nd-lang
    /// tests/oracle/pre/ASP51); ND-05.009.4 gives NCPLC (15.16, page 269), RHOLE (16.26.1,
    /// page 301) and WHOLE (16.26.2, page 302) two operands and no third; FE9FH is TOSSP in the
    /// manual (16.30, page 313, one operand) and MHOLE in the compiler; FE77H (SSMOV) is
    /// "reserved for future use". The same cases are in nd500x test/test_not_built_words.c.
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    public class TestND500_NotBuiltWords : ND500InstructionTestBase
    {
        [TestCase(0xFFFEu, "NCPLC")]
        [TestCase(0xFE9Du, "WHOLE")]
        [TestCase(0xFE9Eu, "RHOLE")]
        [TestCase(0xFE9Fu, "FE9FH")]
        [TestCase(0xFE77u, "SSMOV")]
        public void Word_StopsByName(uint opcode, string name)
        {
            WriteInstruction(TEST_CODE_ADDRESS, new[] { (byte)(opcode >> 8), (byte)opcode });
            cpu.Registers.LastStopReason = null;

            regs.PC = TEST_CODE_ADDRESS;
            cpu.ExecuteOneClockCycle(false);

            string reason = cpu.Registers.LastStopReason ?? string.Empty;
            Assert.Multiple(() =>
            {
                Assert.That((cpu.Registers.stopMode & StopMode.CRASHED) != 0, Is.True,
                    "the CPU must stop on a word that is not built");
                Assert.That(reason, Does.Contain("instruction not built"),
                    "the stop must say the instruction is not built, not that it is illegal");
                Assert.That(reason, Does.Contain(name), "the stop must name the word");
                Assert.That(reason, Does.Not.Contain("IIC"), "no illegal instruction trap");
            });
        }
    }
}
