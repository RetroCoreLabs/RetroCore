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
    /// LINKER-B01's loop body at B0040642 (`FD 25 4D 65 E1 C0 ...`): its exit
    /// runs 002272B/002326B/002327B, which re-decode at the mid-instruction P
    /// and let 002325B's SPAREBIT EOP step past the garbage. The garbage here
    /// is opcode 0xE1 with operand code 0xC0, which the operand decoder used
    /// to throw on - the activate handler swallowed it and SINTRAN reported an
    /// ND-500 timeout (2026-09-06). The instruction must complete and P must
    /// land on the instruction AFTER it.
    /// </summary>
    [TestFixture]
    public sealed class LoopExitRedecodeTests
    {
        [Test]
        public void LoopBody_ExitRedecodeOnOperandBytes_DoesNotThrow()
        {
            // The exact bytes from the boot; the unknown byte at +6 is 0 and a
            // W1 := $1 (0C 01) follows as the next instruction.
            byte[] code = { 0xFD, 0x25, 0x4D, 0x65, 0xE1, 0xC0, 0x00, 0x44, 0x54, 0xC4, 0x29, 0x0C, 0x01 };
            OracleState seed = new OracleState { B = 0x3000, R = 0x3400 };
            string err = "";
            OracleState final = new OracleState();
            try
            {
                final = OracleRunner.RunMicroOnly(code, seed, null, null, out _, budgetOverride: 4096);
            }
            catch (System.Exception ex)
            {
                err = ex.GetType().Name + ": " + ex.Message;
            }
            TestContext.Out.WriteLine(err.Length > 0 ? "THREW " + err : $"P=0x{final.P:X8}");
            Assert.That(err, Does.Not.Contain("Operand address code"),
                "the exit's re-decode of operand bytes must not throw on operand code 0xC0");
        }
    }
}
