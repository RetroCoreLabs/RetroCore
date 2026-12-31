//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Machines.Base;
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
        private const uint InterruptRegister = 0xF500_0000;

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

            // The page behind it shows the interrupt register, on board I/O (page type 1).
            const uint OnBoardIo = 1u << 26, PageSize = 0x1000, Frame = ValidWritableSupervisorPage & 0xFFFF, Chip = Logical + PageSize;
            machine.MmuChip.WritePte(Chip, (ValidWritableSupervisorPage - Frame) | OnBoardIo | ((InterruptRegister / PageSize) & 0xFFFF));
            DataBreakpointFormsCheck.Run(machine, machine.Cpu, AccessLoop.ForSparc(Logical, Logical + 0x100, Chip),
                address => address < Chip ? address - Logical + (Frame * PageSize) : address - Chip + InterruptRegister);
        }

        [TestCase("ss1")]
        [TestCase("ss2")]
        public void ABreakpoint_StopsTheWholeMachine(string model)
        {
            MachineBase machine = Ready(model);
            WholeMachineStopsCheck.Run(machine, machine.Cpu, AccessLoop.ForSparc(Logical, Logical + 0x100), address => address - Logical + ((ValidWritableSupervisorPage & 0xFFFF) * 0x1000));
        }

        [TestCase("ss1")]
        [TestCase("ss2")]
        public void AfterABreakpoint_NothingIsLost(string model)
            => WholeMachineStopsCheck.LosesNothing(() => Ready(model), AccessLoop.ForSparc(Logical, Logical + 0x100), address => address - Logical + ((ValidWritableSupervisorPage & 0xFFFF) * 0x1000));

        private static Sun4cMachine Ready(string model)
        {
            Sun4cMachine machine = new Sun4cMachine(model, new byte[256 * 1024]);
            machine.MmuChip.WriteSegmap(Logical, 5);
            machine.MmuChip.WritePte(Logical, ValidWritableSupervisorPage);
            machine.MmuChip.BootState = false;
            return machine;
        }
    }
}
