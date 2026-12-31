//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.Sun;
using RetroCore.Machines.Sun3.Mmu;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using RetroCore.Testing;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Break points on a physical address and in one context of the Sun-3 MMU.
    /// </summary>
    [TestFixture]
    public sealed class Sun3BoundBreakpointTests
    {
        private const uint Logical = 0x40000;
        private const uint SameMemory = 0x80000;
        private const uint PageSize = 0x2000;
        private const uint Frame = 0x30;

        [Test]
        public void ABreakpoint_CanBeOnAPhysicalAddress_AndInOneContext()
        {
            using Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            const uint WritablePage = (uint)(Sun3PteBits.Valid | Sun3PteBits.Write);
            for (byte context = 0; context < 2; context++)
            {
                machine.MmuChip.Context = context;
                machine.MmuChip.WriteSegmap(Logical, 1);
                machine.MmuChip.WriteSegmap(SameMemory, 2);
            }
            machine.MmuChip.Context = 0;
            machine.MmuChip.WritePte(Logical, WritablePage | Frame);
            machine.MmuChip.WritePte(SameMemory, WritablePage | Frame);
            // Out of the boot state, so that supervisor program accesses go through the MMU and not to the PROM.
            machine.EnableRegister.WriteByte(0x4000_0000, Sun3EnableRegister.ENA_NOTBOOT);
            machine.M68K.State.SSP = Logical + PageSize;

            new BoundBreakpointCheck(machine, machine.M68K, LogicalAccessProgram.For68000(Logical, Logical + 0x100))
            {
                PhysicalCode = Frame * PageSize,
                SameCode = SameMemory,
                ProgramNow = "context:0",
                OtherProgram = "context:1",
                ChangeProgram = () => machine.MmuChip.Context = 1,
            }.Run();
        }
    }
}
