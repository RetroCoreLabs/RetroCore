//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// What OTE1:= and OTE2:= leave in the status register, by the ND-500 microprogram (CONT-STORE-10611, 012503B to 012532B).
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    public class TestND500_LoadTrapEnableStatus : ND500InstructionTestBase
    {
        private const uint Handlers = 0x6000;
        private const uint Handler = 0x7000;

        private void Load(byte code, uint value, uint status)
        {
            regs.TEMM1 = 0xFFFFFFFF;
            regs.TEMM2 = 0xFFFFFFFF;
            regs.ST.ST1 = status;
            regs.I2 = value;
            WriteInstruction(TEST_CODE_ADDRESS, [0xFD, code, 0xD1]);
            ExecuteInstruction(TEST_CODE_ADDRESS);
        }

        /// <summary>
        /// A descriptor range bit from before goes off when its trap is switched on, and stays when another trap is.
        /// </summary>
        /// <param name="enable">
        /// The new trap enable register.
        /// </param>
        /// <param name="after">
        /// The status after it.
        /// </param>
        [TestCase(0x02000000u, 0x08000000u)]
        [TestCase(0x08000000u, 0x02000000u)]
        [TestCase(0x00000200u, 0x0A000000u)]
        public void First_SwitchesOffTheBitsOfTheTrapsItSwitchesOn(uint enable, uint after)
        {
            // A handler for each trap: a trap that is taken by mistake goes there.
            regs.THA = Handlers;
            mem.WriteMemory(Handler, 0xBC);     // ENTT, without which no handler is entered
            for (uint trap = 9; trap < 40; trap++)
            {
                WriteWord(Handlers + trap * 4, Handler);
            }

            Load(0xBB, enable, 0x0A000000);
            Assert.That(regs.PC, Is.EqualTo(TEST_CODE_ADDRESS + 3), "no trap is taken");
            Assert.That(regs.OTE1, Is.EqualTo(enable));
            Assert.That(regs.ST.ST1, Is.EqualTo(after));
        }

        /// <summary>
        /// C and O (bits 6 and 9) go off, as after any value that is only moved.
        /// </summary>
        [Test]
        public void Second_SwitchesOffCarryAndOverflow()
        {
            Load(0xBC, 1, 0x240);
            Assert.That(regs.OTE2, Is.EqualTo(1u));
            Assert.That(regs.ST.ST1, Is.Zero);
        }
    }
}
