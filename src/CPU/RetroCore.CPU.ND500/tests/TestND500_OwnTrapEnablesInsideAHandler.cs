//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2027 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.ND500.Servicer;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// The own trap enables as a trap handler reads and loads them.
    /// </summary>
    /// <remarks>
    /// Norsk Data's test program N500-VERIFY, module ERBE-ENTT, loads one enable bit, causes the trap, stores OTE1 in the handler and
    /// compares it with the bit it loaded. The ND-500 microprogram 10611 reads and writes the word of the process with no test of the mark
    /// "inside a trap handler" (000500B and 012461B for OTE1 =:, 012506B and 012516B for OTE1 :=), and RETT only takes the mark off
    /// (011756B and 011757B). While the handler runs its own traps still go to the mother: ND-05.009.4 6.2.
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    [Category("Trap")]
    public class TestND500_OwnTrapEnablesInsideAHandler : ND500InstructionTestBase
    {
        private const uint HandlerTable = 0x6000;
        private const uint Handler = 0x7000;

        // The overflow trap (9) is on; W1 NEG of 80000000 gives it; the handler has done ENTT.
        private void EnterTheHandler(Nd500Generation generation, byte[] afterEntt)
        {
            cpu.Generation = generation;
            WriteInstruction(TEST_CODE_ADDRESS, new byte[] { 0x90, 0x90 });                 // W1 NEG, twice
            byte[] handler = new byte[5 + afterEntt.Length];
            handler[0] = 0xBC;                                                              // ENTT $7F, $7F
            handler[1] = 0xCD;
            handler[2] = 0x7F;
            handler[3] = 0xCD;
            handler[4] = 0x7F;
            afterEntt.CopyTo(handler, 5);
            WriteInstruction(Handler, handler);
            WriteWord(HandlerTable + 9 * 4, Handler);
            regs.THA = HandlerTable;
            regs.TEMM1 = 0xFFFFFFFF;
            regs.TEMM2 = 0xFFFFFFFF;
            regs.OTE1 = 1u << 9;
            regs.TOS = 0x9000;
            regs.ST.ST1 = 0;
            regs.I1 = 0x80000000;
            regs.PC = TEST_CODE_ADDRESS;
            cpu.ExecuteOne();
            Assert.That(regs.PC, Is.EqualTo(Handler), "the trap is given to the handler");
            cpu.ExecuteOne();
            Assert.That(regs.PC, Is.EqualTo(Handler + 5), "ENTT is done");
        }

        /// <summary>
        /// OTE1 =: in the handler gives the bits from before the trap, while the register the trap test uses holds none of them.
        /// </summary>
        /// <param name="generation">
        /// The machine.
        /// </param>
        [TestCase(Nd500Generation.ND500)]
        [TestCase(Nd500Generation.ND5000)]
        public void AReadGivesTheBitsFromBeforeTheTrap(Nd500Generation generation)
        {
            EnterTheHandler(generation, new byte[] { 0xFD, 0xC5, 0xD1 });                   // OTE1 =: R2
            regs.I2 = 0xDEADBEEF;
            cpu.ExecuteOne();

            Assert.That(regs.I2, Is.EqualTo(1u << 9), "the word stored");
            Assert.That(regs.OTE1, Is.Zero, "own traps are off while the handler runs");
        }

        /// <summary>
        /// OTE1 := in the handler changes the kept word: a read after it gives the new value, own traps stay off in the handler, and
        /// after RETT the new value is the one in force.
        /// </summary>
        /// <param name="generation">
        /// The machine.
        /// </param>
        [TestCase(Nd500Generation.ND500)]
        [TestCase(Nd500Generation.ND5000)]
        public void ALoadStaysAfterTheReturn(Nd500Generation generation)
        {
            // OTE1 := R3, OTE1 =: R4, RETT
            EnterTheHandler(generation, new byte[] { 0xFD, 0xBB, 0xD2, 0xFD, 0xC5, 0xD3, 0x83 });
            regs.I3 = 0x1000;
            regs.I4 = 0xDEADBEEF;
            cpu.ExecuteOne();
            Assert.That(regs.OTE1, Is.Zero, "own traps are still off after the load");
            cpu.ExecuteOne();
            Assert.That(regs.I4, Is.EqualTo(0x1000u), "the word read back in the handler");
            cpu.ExecuteOne();

            Assert.That(regs.PC, Is.EqualTo(TEST_CODE_ADDRESS + 1), "back after the instruction that trapped");
            Assert.That(regs.OTE1, Is.EqualTo(0x1000u), "the value loaded in the handler is in force");
        }

        /// <summary>
        /// SETE and CLTE in the handler change the kept word too.
        /// </summary>
        [Test]
        public void SettingAndClearingOneBitChangeTheKeptWord()
        {
            // SETE $12, CLTE $9, OTE1 =: R2
            EnterTheHandler(Nd500Generation.ND500, new byte[] { 0xFD, 0x39, 0x0C, 0xFD, 0x3A, 0x09, 0xFD, 0xC5, 0xD1 });
            cpu.ExecuteOne();
            cpu.ExecuteOne();
            cpu.ExecuteOne();

            Assert.That(regs.I2, Is.EqualTo(1u << 12), "bit 12 on, bit 9 off");
            Assert.That(regs.OTE1, Is.Zero, "own traps are off while the handler runs");
        }
    }
}
