//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.S370.Tests
{
    /// <summary>
    /// Break points on an absolute address and under one segment table of the System/370, and on the System/360, which
    /// has no address translation.
    /// </summary>
    [TestFixture]
    public sealed class S370BoundBreakpointTests
    {
        private const uint SegmentTable = 0x2000;
        private const uint OtherSegmentTable = 0x2040;
        private const uint PageTable = 0x2100;
        private const uint Frame = 0x5000;

        [Test]
        public void OnTheSystem370_ABreakpointCanBeOnAnAbsoluteAddress_AndUnderOneSegmentTable()
        {
            using System370Machine machine = new System370Machine();
            Load(machine);
            // Pages of 4K, segments of 64K. Logical pages 0 and 1 are both the storage at 5000.
            machine.Bus.WriteMemory32(SegmentTable, 0xF000_0000u | PageTable);
            machine.Bus.WriteMemory32(OtherSegmentTable, 0xF000_0000u | PageTable);
            for (uint page = 0; page < 16; page++) machine.Bus.WriteMemory16(PageTable + (page * 2), 0x0008);
            machine.Bus.WriteMemory16(PageTable, (ushort)(Frame >> 8));
            machine.Bus.WriteMemory16(PageTable + 2, (ushort)(Frame >> 8));
            machine.S370.Registers.SetControl(0, 0x0080_0000);
            machine.S370.Registers.SetControl(1, SegmentTable);
            machine.S370.Registers.Psw = 0x0408_0000_0000_0800ul;   // extended control, translation on, interruptions off

            new BoundBreakpointCheck(machine, machine.S370, LogicalAccessProgram.ForS370(0x800, 0x900))
            {
                PhysicalCode = Frame + 0x800,
                DebuggerWritesPhysical = true,
                SameCode = 0x1800,
                ProgramNow = "segtable:0x2000",
                OtherProgram = "segtable:0x2040",
                ChangeProgram = () => machine.S370.Registers.SetControl(1, OtherSegmentTable),
            }.Run();
        }

        [Test]
        public void OnTheSystem360_ThePhysicalAddressIsTheProgramsOwn()
        {
            using System360Machine machine = new System360Machine();
            Load(machine);
            new BoundBreakpointCheck(machine, machine.S370, LogicalAccessProgram.ForS370(0x800, 0x900)) { PhysicalCode = 0x800 }.Run();
        }

        private static void Load(S370MachineBase machine)
        {
            machine.ConfigureFromArgs(new[] { "--instructions-per-second=1000000" });
            byte[] image = new byte[0x3000];
            image[6] = 0x08;   // a PSW with every interruption off that starts at 800
            Assert.That(((IProgramLoadable)machine).LoadProgram(image, false), Is.True);
        }
    }
}
