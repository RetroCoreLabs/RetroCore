//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Machines.Sun2.Tests.Fixtures;
using RetroCore.SystemBus;

namespace RetroCore.Machines.Sun2.Tests
{
    /// <summary>
    /// Main memory that is not fitted in a Multibus Sun-2 gives no bus error.
    /// </summary>
    [TestFixture]
    public class Sun2MissingMemoryTests
    {
        [Test]
        public void MemoryThatIsNotFitted_DoesNotFault()
        {
            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Cpu68010.State.PhysicalBus!;
            bus.WritePhysical(0x40_0000, Sun2Machine.SpaceObmem, 0x5A);
            Assert.That(bus.ReadPhysical(0x40_0000, Sun2Machine.SpaceObmem), Is.EqualTo(0xFF));
            Assert.That(bus.ReadPhysical(0x6F_FFFF, Sun2Machine.SpaceObmem), Is.EqualTo(0xFF));
        }

        /// <summary>
        /// ROM revision R sizes the memory by writing and reading up to 7 MB, without a bus error handler.
        /// </summary>
        [Test]
        public void RomRevisionR_FinishesItsSelfTest()
        {
            Sun2Machine machine = new Sun2Machine("120", Sun2TestFixtureFactory.MultibusAltPromBytes);
            machine.Reset();
            for (int i = 0; i < 400 && machine.SystemEnable.BootState; i++)
            {
                machine.Run(100_000);
            }

            Assert.That(machine.SystemEnable.BootState, Is.False, "the ROM leaves boot state after its tests");
        }
    }
}
