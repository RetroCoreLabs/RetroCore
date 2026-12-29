//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.Sun4c.Tests
{
    /// <summary>
    /// A data breakpoint on a plain address is on the address before the Sun-4c MMU.
    /// </summary>
    [TestFixture]
    public sealed class Sun4cDataBreakpointTests
    {
        private const uint Logical = 0x0004_0000;
        private const uint SameMemory = 0x0008_0000;
        private const uint ValidWritableSupervisorPage = 0xE000_0010;

        [TestCase("ss1")]
        [TestCase("ss2")]
        public void ADataBreakpoint_IsOnTheVirtualAddress(string model)
        {
            using Sun4cMachine machine = new Sun4cMachine(model, new byte[256 * 1024]);
            machine.MmuChip.WriteSegmap(Logical, 5);
            machine.MmuChip.WriteSegmap(SameMemory, 6);
            machine.MmuChip.WritePte(Logical, ValidWritableSupervisorPage);
            machine.MmuChip.WritePte(SameMemory, ValidWritableSupervisorPage);
            // Out of the boot state, so that the CPU fetches through the MMU and not from the PROM.
            machine.MmuChip.BootState = false;

            LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.Cpu, LogicalAccessProgram.ForSparc(Logical, Logical + 0x100), SameMemory + 0x100);
        }
    }
}
