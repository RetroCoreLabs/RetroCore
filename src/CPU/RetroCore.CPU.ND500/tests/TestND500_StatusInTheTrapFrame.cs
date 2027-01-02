//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.CPU.ND500.Tests.Instructions;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// The status that the handler finds in the trap frame after an illegal operand specifier, a breakpoint instruction and a trap inside a SOLO region.
    /// </summary>
    /// <remarks>
    /// The instructions and the values are those of Norsk Data's test program N500-VERIFY, modules TRAP-N-3, TRAP-N-4 and TRAP-N-7, which has one table for
    /// the ND-500 and one for the ND-5000. Two or more traps could come from most of these instructions; the program says which one does and what it leaves.
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    [Category("Trap")]
    public class TestND500_StatusInTheTrapFrame : ND500InstructionTestBase
    {
        private const uint HandlerTable = 0x6000;
        private const uint Handler = 0x7000;
        private const uint SavedStatus = HandlerTable + 256 + 88;
        private const uint SavedTrappingP = HandlerTable + 256 + 20;

        // Every vector has its own handler, 16 bytes apart: ENTT $7F, $7F and RETT.
        private void Prepare(Nd500Generation generation, byte[] code)
        {
            cpu.Generation = generation;
            WriteInstruction(TEST_CODE_ADDRESS, code);
            for (uint trap = 0; trap < 64; trap++)
            {
                WriteInstruction(HandlerOf(trap), new byte[] { 0xBC, 0xCD, 0x7F, 0xCD, 0x7F, 0x83 });
                WriteWord(HandlerTable + trap * 4, HandlerOf(trap));
            }
            regs.THA = HandlerTable;
            regs.TEMM1 = 0xFFFFFFFF;
            regs.TEMM2 = 0xFFFFFFFF;
            regs.OTE1 = 0;
            regs.OTE2 = 0xFFFFFFFF;
            regs.TOS = 0x9000;
            regs.ST.ST1 = 0;
            regs.PC = TEST_CODE_ADDRESS;
        }

        private static uint HandlerOf(uint trap)
        {
            return Handler + trap * 16;
        }

        /// <summary>
        /// One instruction that traps: which trap it is, and the trap bits of the saved status.
        /// </summary>
        /// <param name="generation">
        /// The machine.
        /// </param>
        /// <param name="code">
        /// The instruction.
        /// </param>
        /// <param name="trap">
        /// The number of the trap.
        /// </param>
        /// <param name="expected">
        /// The saved status, as the test program compares it: bits 5 to 8 are not looked at.
        /// </param>
        [TestCase(Nd500Generation.ND500, new byte[] { 0xFC, 0x0A, 0xCF, 0x00, 0x00, 0x00, 0x01 }, 34, 0x0u, Description = "B=: 1")]
        [TestCase(Nd500Generation.ND5000, new byte[] { 0xFC, 0x0A, 0xCF, 0x00, 0x00, 0x00, 0x01 }, 34, 0x0u, Description = "B=: 1")]
        [TestCase(Nd500Generation.ND500, new byte[] { 0xFC, 0x09, 0xCF, 0x00, 0x00, 0x00, 0x01 }, 34, 0x0u, Description = "R=: 1")]
        [TestCase(Nd500Generation.ND5000, new byte[] { 0xFC, 0x09, 0xCF, 0x00, 0x00, 0x00, 0x01 }, 34, 0x0u, Description = "R=: 1")]
        [TestCase(Nd500Generation.ND500, new byte[] { 0xFC, 0x62, 0x01, 0xC4, 0x00, 0x00, 0x20, 0x00 }, 34, 0x0u, Description = "BY DIV2 1, 0")]
        [TestCase(Nd500Generation.ND5000, new byte[] { 0xFC, 0x62, 0x01, 0xC4, 0x00, 0x00, 0x20, 0x00 }, 34, 0x0u, Description = "BY DIV2 1, 0")]
        [TestCase(Nd500Generation.ND500, new byte[] { 0xFC, 0x7A, 0xC4, 0x00, 0x00, 0x20, 0x00, 0xC4, 0x00, 0x00, 0x20, 0x00, 0xCC, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 }, 34, 0x0u, Description = "D DIV3 0, 0, constant")]
        [TestCase(Nd500Generation.ND5000, new byte[] { 0xFC, 0x7A, 0xC4, 0x00, 0x00, 0x20, 0x00, 0xC4, 0x00, 0x00, 0x20, 0x00, 0xCC, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 }, 34, 0x1000u, Description = "D DIV3 0, 0, constant")]
        [TestCase(Nd500Generation.ND500, new byte[] { 0xFC, 0x31, 0xC4, 0x00, 0x00, 0x20, 0x00, 0xC4, 0x00, 0x00, 0x20, 0x00, 0x00 }, 34, 0x0u, Description = "H2 DIV4 0, 0, constant")]
        [TestCase(Nd500Generation.ND5000, new byte[] { 0xFC, 0x31, 0xC4, 0x00, 0x00, 0x20, 0x00, 0xC4, 0x00, 0x00, 0x20, 0x00, 0x00 }, 34, 0x1000u, Description = "H2 DIV4 0, 0, constant")]
        [TestCase(Nd500Generation.ND500, new byte[] { 0xFE, 0x4B, 0xC4, 0x00, 0x00, 0x20, 0x00, 0xC4, 0x00, 0x00, 0x20, 0x00, 0x00 }, 34, 0x0u, Description = "W4 UDIV 0, 0, constant")]
        [TestCase(Nd500Generation.ND5000, new byte[] { 0xFE, 0x4B, 0xC4, 0x00, 0x00, 0x20, 0x00, 0xC4, 0x00, 0x00, 0x20, 0x00, 0x00 }, 34, 0x1000u, Description = "W4 UDIV 0, 0, constant")]
        [TestCase(Nd500Generation.ND500, new byte[] { 0xFE, 0x5C, 0xC4, 0x00, 0x00, 0x20, 0x00, 0xC4, 0x00, 0x00, 0x20, 0x00, 0xCC, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 }, 34, 0x0u, Description = "D1 REM 0, 0, constant")]
        [TestCase(Nd500Generation.ND5000, new byte[] { 0xFE, 0x5C, 0xC4, 0x00, 0x00, 0x20, 0x00, 0xC4, 0x00, 0x00, 0x20, 0x00, 0xCC, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 }, 34, 0x1000u, Description = "D1 REM 0, 0, constant")]
        [TestCase(Nd500Generation.ND500, new byte[] { 0xFC, 0xAC, 0x02, 0x14 }, 34, 0x10000u, Description = "H SHA 2, 20")]
        [TestCase(Nd500Generation.ND5000, new byte[] { 0xFC, 0xAC, 0x02, 0x14 }, 34, 0x0u, Description = "H SHA 2, 20")]
        [TestCase(Nd500Generation.ND500, new byte[] { 0xFC, 0xB0, 0x00, 0xCD, 0x28 }, 34, 0x10000u, Description = "W SHR 0, 40")]
        [TestCase(Nd500Generation.ND5000, new byte[] { 0xFC, 0xB0, 0x00, 0xCD, 0x28 }, 34, 0x0u, Description = "W SHR 0, 40")]
        [TestCase(Nd500Generation.ND500, new byte[] { 0xFC, 0xA8, 0x00, 0x00 }, 34, 0x0u, Description = "BY SHL 0, 0")]
        [TestCase(Nd500Generation.ND5000, new byte[] { 0xFC, 0xA8, 0x00, 0x00 }, 34, 0x0u, Description = "BY SHL 0, 0")]
        [TestCase(Nd500Generation.ND500, new byte[] { 0xFD, 0xF0, 0x00, 0x00, 0x00 }, 34, 0x0u, Description = "H1 PUTBF 0, 0, 0")]
        [TestCase(Nd500Generation.ND5000, new byte[] { 0xFD, 0xF0, 0x00, 0x00, 0x00 }, 34, 0x0u, Description = "H1 PUTBF 0, 0, 0")]
        [TestCase(Nd500Generation.ND500, new byte[] { 0xFD, 0x31, 0x00, 0x00, 0x00, 0x06 }, 34, 0x10000u, Description = "D LOOP 0, 0, 0")]
        [TestCase(Nd500Generation.ND5000, new byte[] { 0xFD, 0x31, 0x00, 0x00, 0x00, 0x06 }, 34, 0x0u, Description = "D LOOP 0, 0, 0")]
        [TestCase(Nd500Generation.ND500, new byte[] { 0xDC, 0x00, 0x00, 0x28, 0x00, 0xCC, 0x41, 0x50, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xCC, 0x41, 0x90, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 }, 34, 0x0u, Description = "INIT with two constants of 64 bits")]
        [TestCase(Nd500Generation.ND5000, new byte[] { 0xDC, 0x00, 0x00, 0x28, 0x00, 0xCC, 0x41, 0x50, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xCC, 0x41, 0x90, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 }, 34, 0x0u, Description = "INIT with two constants of 64 bits")]
        [TestCase(Nd500Generation.ND500, new byte[] { 0xC3, 0x00, 0x00, 0x28, 0x00, 0xD1 }, 34, 0x0u, Description = "CALL with the number of arguments in a register")]
        [TestCase(Nd500Generation.ND5000, new byte[] { 0xC3, 0x00, 0x00, 0x28, 0x00, 0xD1 }, 34, 0x0u, Description = "CALL with the number of arguments in a register")]
        [TestCase(Nd500Generation.ND500, new byte[] { 0xC3, 0x00, 0x00, 0x28, 0x00, 0xC4, 0x00, 0x00, 0x20, 0x00 }, 34, 0x0u, Description = "CALL with the number of arguments in memory")]
        [TestCase(Nd500Generation.ND5000, new byte[] { 0xC3, 0x00, 0x00, 0x28, 0x00, 0xC4, 0x00, 0x00, 0x20, 0x00 }, 34, 0x0u, Description = "CALL with the number of arguments in memory")]
        [TestCase(Nd500Generation.ND500, new byte[] { 0xB5, 0xC4, 0x00, 0x00, 0x20, 0x00, 0xD0 }, 34, 0x0u, Description = "CALLG with the number of arguments in a register")]
        [TestCase(Nd500Generation.ND5000, new byte[] { 0xB5, 0xC4, 0x00, 0x00, 0x20, 0x00, 0xD0 }, 34, 0x0u, Description = "CALLG with the number of arguments in a register")]
        [TestCase(Nd500Generation.ND500, new byte[] { 0x02 }, 33, 0x100000u, Description = "BP with the breakpoint trap off")]
        [TestCase(Nd500Generation.ND5000, new byte[] { 0x02 }, 33, 0x100000u, Description = "BP with the breakpoint trap off")]
        public void OneTrapComesAndTheStatusIsKept(Nd500Generation generation, byte[] code, int trap, uint expected)
        {
            Prepare(generation, code);
            cpu.ExecuteOne();
            Assert.That(regs.PC, Is.EqualTo(HandlerOf((uint)trap)), "the handler of the trap");
            cpu.ExecuteOne();

            Assert.That(ReadWord(SavedStatus) & 0xFFFFFE1Fu, Is.EqualTo(expected), "the first status word in the frame");
            Assert.That(ReadWord(SavedTrappingP), Is.EqualTo(TEST_CODE_ADDRESS), "the instruction that trapped");
        }

        /// <summary>
        /// A trap inside a SOLO region goes to its own handler with the switch error bit on and the SOLO bit off in the frame. When that handler returns,
        /// the switch error traps, and its frame has neither bit.
        /// </summary>
        /// <param name="generation">
        /// The machine.
        /// </param>
        [TestCase(Nd500Generation.ND500)]
        [TestCase(Nd500Generation.ND5000)]
        public void ATrapInsideSolo_IsFollowedByTheSwitchError(Nd500Generation generation)
        {
            Prepare(generation, new byte[] { 0xFE, 0x00, 0x4F, 0x00 });                     // SOLO; W INCR of a constant
            cpu.ExecuteOne();
            cpu.ExecuteOne();
            Assert.That(regs.PC, Is.EqualTo(HandlerOf(34)), "the illegal operand comes first");
            cpu.ExecuteOne();
            Assert.That(ReadWord(SavedStatus), Is.EqualTo(0x80000000u), "switch error on, SOLO off");

            cpu.ExecuteOne();                                                               // RETT
            if (regs.PC != HandlerOf(31))
            {
                cpu.ExecuteOne();
            }
            Assert.That(regs.PC, Is.EqualTo(HandlerOf(31)), "then the switch error");
            cpu.ExecuteOne();
            Assert.That(ReadWord(SavedStatus), Is.Zero, "the saved status of the switch error");
            Assert.That(ReadWord(SavedTrappingP), Is.EqualTo(TEST_CODE_ADDRESS + 2), "the instruction after SOLO");
        }

        /// <summary>
        /// BI TEST puts C on, as TEST does for the other integer types (ND-05.009.4, 10.11; module SIARITH).
        /// </summary>
        /// <param name="generation">
        /// The machine.
        /// </param>
        /// <param name="bit">
        /// The bit that is tested.
        /// </param>
        [TestCase(Nd500Generation.ND500, 0u)]
        [TestCase(Nd500Generation.ND500, 1u)]
        [TestCase(Nd500Generation.ND5000, 0u)]
        [TestCase(Nd500Generation.ND5000, 1u)]
        public void BiTest_PutsCarryOn(Nd500Generation generation, uint bit)
        {
            Prepare(generation, new byte[] { 0x41, 0xD1 });                                 // BI TEST R2
            regs.I2 = bit;
            cpu.ExecuteOne();
            Assert.That(regs.ST.C, Is.True);
            Assert.That(regs.ST.Z, Is.EqualTo(bit == 0));
        }
    }
}
