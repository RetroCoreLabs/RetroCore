//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.Sun;
using RetroCore.Machines.Sun2.Mmu;
using RetroCore.Machines.Sun2.Tests.Fixtures;
using RetroCore.Testing;

namespace RetroCore.Machines.Sun2.Tests
{
    /// <summary>
    /// Break points on a physical address and in one context of the Sun-2 MMU.
    /// </summary>
    [TestFixture]
    public sealed class Sun2BoundBreakpointTests
    {
        private const uint Logical = 0x40000;
        private const uint SameMemory = 0x48000;
        private const uint PageSize = 0x800;
        private const uint Frame = 0x20;
        private const uint SystemEnableLowByte = 0x0F;

        [Test]
        public void ABreakpoint_CanBeOnAPhysicalAddress_AndInTheSupervisorsContext()
        {
            using Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            const uint AllOfSupervisor = (uint)(Sun2PteBits.Valid | Sun2PteBits.SupervisorRead | Sun2PteBits.SupervisorWrite | Sun2PteBits.SupervisorExec);
            machine.Mmu.WriteSegmap(Logical, 1);
            machine.Mmu.WriteSegmap(SameMemory, 2);
            machine.Mmu.WritePte(Logical, AllOfSupervisor | Frame);
            machine.Mmu.WritePte(SameMemory, AllOfSupervisor | Frame);
            // Out of the boot state, so that supervisor program accesses go through the MMU and not to the PROM.
            machine.SystemEnable.WriteByte(SystemEnableLowByte, Sun2SystemEnableRegister.FlagNotBoot);
            machine.Cpu68010.State.SSP = Logical + PageSize;

            new BoundBreakpointCheck(machine, machine.Cpu68010, LogicalAccessProgram.For68000(Logical, Logical + 0x100))
            {
                PhysicalCode = Frame * PageSize,
                SameCode = SameMemory,
                ProgramNow = "context:0",
                OtherProgram = "context:1",
            }.Run();
        }
    }
}
