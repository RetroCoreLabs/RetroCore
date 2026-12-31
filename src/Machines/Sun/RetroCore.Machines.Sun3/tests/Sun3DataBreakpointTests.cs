//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.Sun;
using RetroCore.Machines.Sun3.Mmu;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// A data breakpoint on a plain address is on the address before the Sun-3 MMU.
    /// </summary>
    [TestFixture]
    public sealed class Sun3DataBreakpointTests
    {
        private const uint Logical = 0x40000;
        private const uint SameMemory = 0x80000;
        private const uint PageSize = 0x2000;
        private const uint Frame = 0x20;
        private const uint InterruptRegister = 0x0A_0000;

        [Test]
        public void ADataBreakpoint_IsOnTheLogicalAddress()
        {
            using Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            const uint WritablePage = (uint)(Sun3PteBits.Valid | Sun3PteBits.Write);
            machine.MmuChip.WriteSegmap(Logical, 1);
            machine.MmuChip.WriteSegmap(SameMemory, 2);
            machine.MmuChip.WritePte(Logical, WritablePage | Frame);
            machine.MmuChip.WritePte(SameMemory, WritablePage | Frame);
            // Out of the boot state, so that supervisor program accesses go through the MMU and not to the PROM.
            machine.EnableRegister.WriteByte(0x4000_0000, Sun3EnableRegister.ENA_NOTBOOT);
            machine.M68K.State.SSP = Logical + PageSize;

            LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.M68K, LogicalAccessProgram.For68000(Logical, Logical + 0x100), SameMemory + 0x102);

            // The page behind it shows the interrupt register, on board I/O (page type 1).
            const uint OnBoardIo = 1u << 26, Chip = Logical + PageSize;
            machine.MmuChip.WritePte(Chip, WritablePage | OnBoardIo | (InterruptRegister / PageSize));
            DataBreakpointFormsCheck.Run(machine, machine.M68K, AccessLoop.For68000(Logical, Logical + 0x100, Chip),
                address => address < Chip ? address - Logical + (Frame * PageSize) : address - Chip + InterruptRegister);
        }

        /// <summary>
        /// The bus activity window sees each instruction fetch, read and write of the program.
        /// </summary>
        [Test]
        public void TheActivityWindow_SeesEveryAccess()
        {
            using Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.MmuChip.WriteSegmap(Logical, 1);
            machine.MmuChip.WritePte(Logical, (uint)(Sun3PteBits.Valid | Sun3PteBits.Write) | Frame);
            machine.EnableRegister.WriteByte(0x4000_0000, Sun3EnableRegister.ENA_NOTBOOT);
            BusSeesEveryAccessCheck.Run(machine, machine.M68K, Logical, Frame * PageSize);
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

        private static Sun3Machine Ready()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.MmuChip.WriteSegmap(Logical, 1);
            machine.MmuChip.WritePte(Logical, (uint)(Sun3PteBits.Valid | Sun3PteBits.Write) | Frame);
            machine.EnableRegister.WriteByte(0x4000_0000, Sun3EnableRegister.ENA_NOTBOOT);
            machine.M68K.State.SSP = Logical + PageSize;
            return machine;
        }
    }
}
