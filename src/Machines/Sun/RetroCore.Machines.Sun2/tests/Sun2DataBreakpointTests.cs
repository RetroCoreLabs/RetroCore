//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.Sun;
using RetroCore.Machines.Sun2.Mmu;
using RetroCore.Machines.Sun2.Tests.Fixtures;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.Sun2.Tests
{
    /// <summary>
    /// A data breakpoint on a plain address is on the address before the Sun-2 MMU.
    /// </summary>
    [TestFixture]
    public sealed class Sun2DataBreakpointTests
    {
        private const uint Logical = 0x40000;
        private const uint SameMemory = 0x48000;
        private const uint PageSize = 0x800;
        private const uint Frame = 0x20;
        private const uint SerialChip = 0x2000;
        private const uint SystemEnableLowByte = 0x0F;

        [Test]
        public void ADataBreakpoint_IsOnTheLogicalAddress()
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

            LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.Cpu68010, LogicalAccessProgram.For68000(Logical, Logical + 0x100), SameMemory + 0x102);

            // The page behind it shows the serial chip, on board I/O (page type 1). A zero to its control register
            // selects register 0 again.
            const uint OnBoardIo = 1u << 22, Chip = Logical + PageSize;
            machine.Mmu.WritePte(Chip, AllOfSupervisor | OnBoardIo | (SerialChip / PageSize));
            DataBreakpointFormsCheck.Run(machine, machine.Cpu68010, AccessLoop.For68000(Logical, Logical + 0x100, Chip),
                address => address < Chip ? address - Logical + (Frame * PageSize) : address - Chip + SerialChip);
        }

        /// <summary>
        /// The bus activity window sees each instruction fetch, read and write of the program.
        /// </summary>
        [Test]
        public void TheActivityWindow_SeesEveryAccess()
        {
            using Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            const uint AllOfSupervisor = (uint)(Sun2PteBits.Valid | Sun2PteBits.SupervisorRead | Sun2PteBits.SupervisorWrite | Sun2PteBits.SupervisorExec);
            machine.Mmu.WriteSegmap(Logical, 1);
            machine.Mmu.WritePte(Logical, AllOfSupervisor | Frame);
            machine.SystemEnable.WriteByte(SystemEnableLowByte, Sun2SystemEnableRegister.FlagNotBoot);
            BusSeesEveryAccessCheck.Run(machine, machine.Cpu68010, Logical, Frame * PageSize);
        }

        [Test]
        public void ABreakpoint_StopsTheWholeMachine()
        {
            MachineBase machine = Ready();
            WholeMachineStopsCheck.Run(machine, machine.Cpu, AccessLoop.For68000(Logical, Logical + 0x100), address => address - Logical + (Frame * PageSize));
        }

        [Test]
        public void AfterABreakpoint_NothingIsLost()
            => WholeMachineStopsCheck.LosesNothing(() => Ready(), AccessLoop.For68000(Logical, Logical + 0x100), address => address - Logical + (Frame * PageSize));

        private static Sun2Machine Ready()
        {
            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            const uint AllOfSupervisor = (uint)(Sun2PteBits.Valid | Sun2PteBits.SupervisorRead | Sun2PteBits.SupervisorWrite | Sun2PteBits.SupervisorExec);
            machine.Mmu.WriteSegmap(Logical, 1);
            machine.Mmu.WritePte(Logical, AllOfSupervisor | Frame);
            machine.SystemEnable.WriteByte(SystemEnableLowByte, Sun2SystemEnableRegister.FlagNotBoot);
            machine.Cpu68010.State.SSP = Logical + PageSize;
            return machine;
        }
    }
}
