//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// The ND-500 keeps the trap enables of a process in its register block (CONT-STORE-10611: 164B OTE1, 214B TEMM1, 234B in a trap handler).
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    public class TestND500_TrapWordsInTheProcessBlock : ND500InstructionTestBase
    {
        private const uint Block = 0x5000;
        private const uint OwnTrapEnable = Block + 0x74;
        private const uint TrapEnableMask = Block + 0x8C;
        private const uint InsideHandler = Block + 0x9C;
        private const uint ProgrammedTrap = 0x20000000;

        private uint WordAt(uint address) => (uint)(mem.ReadMemory(address) << 24 | mem.ReadMemory(address + 1) << 16 | mem.ReadMemory(address + 2) << 8 | mem.ReadMemory(address + 3));

        private void Start(uint own, uint mask, uint inHandler)
        {
            WriteWord(Block, TEST_CODE_ADDRESS);
            WriteWord(OwnTrapEnable, own);
            WriteWord(TrapEnableMask, mask);
            WriteWord(InsideHandler, inHandler);
            Assert.That(cpu.StartProcessFromContextBlock(Block, run: false), Is.True);
        }

        /// <summary>
        /// The program turns on the programmed trap with OTE1:= R2, and the swapper finds the bit in the block when the process has stopped.
        /// </summary>
        [Test]
        public void OwnTrapEnable_IsAllowedByTheBlock_AndGoesBackToIt()
        {
            Start(own: 0, mask: ProgrammedTrap, inHandler: 0);
            regs.I2 = ProgrammedTrap;
            cpu.DisableMMU();
            WriteInstruction(TEST_CODE_ADDRESS, new byte[] { 0xFD, 0xBB, 0xD1 });
            cpu.SetStopMode(RetroCore.CPU.Base.StopMode.NONE);
            ExecuteInstruction(TEST_CODE_ADDRESS);

            Assert.That(regs.OTE1, Is.EqualTo(ProgrammedTrap));
            cpu.SaveProcessContextBlock(Block);
            Assert.That(WordAt(OwnTrapEnable), Is.EqualTo(ProgrammedTrap));
        }

        /// <summary>
        /// A process that was stopped in its trap handler goes on with its own traps off, and the block keeps them.
        /// </summary>
        [Test]
        public void ProcessInItsTrapHandler_HasItsOwnTrapsOff()
        {
            Start(own: ProgrammedTrap, mask: 0, inHandler: 1);
            Assert.That(regs.OTE1, Is.Zero);

            cpu.SaveProcessContextBlock(Block);
            Assert.That(WordAt(OwnTrapEnable), Is.EqualTo(ProgrammedTrap));
            Assert.That(WordAt(InsideHandler), Is.EqualTo(1u));
        }
    }
}
