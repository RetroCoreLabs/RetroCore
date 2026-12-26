//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Sun2.Mmu;
using RetroCore.Machines.Sun2.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun2.Tests
{
    /// <summary>
    /// The system-enable register's interrupt bits reach the CPU: EN.INT1-3 request an
    /// interrupt on level 1-3 for as long as they are set, and nothing gets through while
    /// EN.INT is clear.
    /// </summary>
    /// <remarks>
    /// SunOS 4.0.3 sets EN.INT1 (0x00F1 to 0x00F3) after mounting root and waits for its level-1
    /// handler to run and clear it again. While the bits were only stored, the bit stayed set
    /// for good and every process waited for ever after "dump on sd0b".
    /// </remarks>
    [TestFixture]
    public class Sun2SoftwareInterruptTests
    {
        /// <summary>Low byte of SYSENABLE in FC=3 control space.</summary>
        private const uint EnableLowByte = 0x0F;

        /// <summary>NOTBOOT and EN.INT, the value SunOS runs with (0xC0 with parity and DVMA off).</summary>
        private const byte Running = Sun2SystemEnableRegister.FlagNotBoot | Sun2SystemEnableRegister.FlagEnableInterrupts;

        private static Sun2Machine CreateMachine()
        {
            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            machine.Reset();
            return machine;
        }

        [Test]
        public void EachSoftwareInterruptBit_RequestsItsLevel_UntilCleared()
        {
            Sun2Machine machine = CreateMachine();

            machine.SystemEnable.WriteByte(EnableLowByte, Running | Sun2SystemEnableRegister.FlagSoftInt1);
            Assert.That(machine.Cpu68010.PendingInterruptLevel, Is.EqualTo(1), "EN.INT1 requests level 1");

            machine.SystemEnable.WriteByte(EnableLowByte, Running | Sun2SystemEnableRegister.FlagSoftInt2);
            Assert.That(machine.Cpu68010.PendingInterruptLevel, Is.EqualTo(2), "EN.INT2 requests level 2");

            machine.SystemEnable.WriteByte(EnableLowByte, Running | Sun2SystemEnableRegister.FlagSoftInt3 | Sun2SystemEnableRegister.FlagSoftInt1);
            Assert.That(machine.Cpu68010.PendingInterruptLevel, Is.EqualTo(3), "the highest set bit wins");

            machine.SystemEnable.WriteByte(EnableLowByte, Running);
            Assert.That(machine.Cpu68010.PendingInterruptLevel, Is.EqualTo(0), "clearing the bits drops the request");
        }

        [Test]
        public void WithEnIntClear_NoInterruptReachesTheCpu()
        {
            Sun2Machine machine = CreateMachine();

            machine.SystemEnable.WriteByte(EnableLowByte, Sun2SystemEnableRegister.FlagNotBoot | Sun2SystemEnableRegister.FlagSoftInt3);
            Assert.That(machine.Cpu68010.PendingInterruptLevel, Is.EqualTo(0), "EN.INT clear holds every interrupt back");

            machine.SystemEnable.WriteByte(EnableLowByte, Running | Sun2SystemEnableRegister.FlagSoftInt3);
            Assert.That(machine.Cpu68010.PendingInterruptLevel, Is.EqualTo(3), "setting EN.INT lets the pending request through");
        }
    }
}
