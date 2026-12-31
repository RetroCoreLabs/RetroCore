//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.MC68K;
using RetroCore.Testing;

namespace RetroCore.Machines.MacIIci.Tests
{
    /// <summary>
    /// Break points on a physical address and in one program of the 68030, told apart by its CPU root pointer.
    /// </summary>
    /// <remarks>
    /// The page tables are those of <see cref="MacIIciDebuggerMmuTests"/>, with a second table A at 14000 that uses
    /// the same table B.
    /// </remarks>
    [TestFixture]
    public sealed class MacIIciBoundBreakpointTests
    {
        private const uint TableA = 0x10000;
        private const uint TableB = 0x12000;
        private const uint OtherTableA = 0x14000;
        private const uint Logical = 0x80000;
        private const uint SameMemory = 0xA0000;
        private const uint Physical = 0x90000;
        private const uint PageSize = 0x8000;
        private const uint TableDescriptor = 2;
        private const uint PageDescriptor = 1;
        private const uint TranslationControl = 0x80F0_8900;

        [Test]
        public void ABreakpoint_CanBeOnAPhysicalAddress_AndUnderOneRootPointer()
        {
            using MacIIciMachine machine = new MacIIciMachine();
            MC68KCpu cpu = machine.Cpu68030;
            machine.Bus.WriteMemory32(TableA, TableB | TableDescriptor);
            machine.Bus.WriteMemory32(OtherTableA, TableB | TableDescriptor);
            for (uint page = 0; page < 512; page++)
            {
                uint logical = page * PageSize;
                machine.Bus.WriteMemory32(TableB + (page * 4), (logical is Logical or SameMemory ? Physical : logical) | PageDescriptor);
            }
            ref CpuState state = ref cpu.State;
            state.CRP = TableA;
            state.CRPLimit = 0x7FFF_0000 | TableDescriptor;
            state.TC = TranslationControl;
            state.MmuEnabled = 1;
            state.PC = Logical;
            state.SSP = 0x20000;

            new BoundBreakpointCheck(machine, cpu, LogicalAccessProgram.For68000(Logical, Logical + 0x100))
            {
                PhysicalCode = Physical,
                SameCode = SameMemory,
                ProgramNow = "root:0x10000",
                OtherProgram = "root:0x14000",
                ChangeProgram = () => cpu.State.CRP = OtherTableA,
            }.Run();
        }
    }
}
