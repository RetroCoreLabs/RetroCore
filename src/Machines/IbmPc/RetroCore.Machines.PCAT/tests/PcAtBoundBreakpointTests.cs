//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Intelx86;
using RetroCore.Testing;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Break points on a physical address and under one page directory of the 386, and on the 286, which has no paging.
    /// </summary>
    [TestFixture]
    public sealed class PcAtBoundBreakpointTests
    {
        private const uint Directory = 0x1000;
        private const uint OtherDirectory = 0x3000;
        private const uint Table = 0x2000;
        private const uint PresentWritable = 3;
        private const uint Linear = 0x5000;
        private const uint SameMemory = 0x7000;
        private const uint Physical = 0x26000;

        [Test]
        public void OnThe386_ABreakpointCanBeOnAPhysicalAddress_AndUnderOnePageDirectory()
        {
            using PcAt386Machine machine = new PcAt386Machine();
            machine.Reset();
            WriteDword(machine, Directory, Table | PresentWritable);
            WriteDword(machine, OtherDirectory, Table | PresentWritable);
            for (uint page = 0; page < 256; page++)
            {
                uint linear = page << 12;
                WriteDword(machine, Table + (page * 4), (linear is Linear or SameMemory ? Physical : linear) | PresentWritable);
            }
            Cpu8086 cpu = machine.Cpu80x86;
            ref CpuState8086 s = ref cpu.Registers.State;
            // Sixteen-bit code at privilege level 0, both segments from linear 0.
            s.CS = 0x0008;
            s.DS = 0x0010;
            s.CsBase = 0;
            s.CsLimit = 0xFFFF;
            s.CsAccess = 0x9B;
            s.DsBase = 0;
            s.DsLimit = 0xFFFF;
            s.DsAccess = 0x93;
            s.CR3 = Directory;
            s.CR0 |= 0x8000_0001u;
            cpu.OnCr0Changed();

            // The data is on the page of the program, so one physical page holds both.
            new BoundBreakpointCheck(machine, cpu, LogicalAccessProgram.For8086(Linear, Linear + 0x100))
            {
                PhysicalCode = Physical,
                SameCode = SameMemory,
                ProgramNow = "directory:0x1000",
                OtherProgram = "directory:0x3000",
                ChangeProgram = () =>
                {
                    cpu.Registers.State.CR3 = OtherDirectory;
                    cpu.OnCr0Changed();
                },
            }.Run();
        }

        [Test]
        public void OnThe286_ThePhysicalAddressIsTheProgramsOwn()
        {
            using PcAt286Machine machine = new PcAt286Machine();
            machine.Reset();
            ref CpuState8086 s = ref machine.Cpu80x86.Registers.State;
            s.CS = 0;
            s.DS = 0;
            new BoundBreakpointCheck(machine, machine.Cpu80x86, LogicalAccessProgram.For8086(Linear, 0x6000)) { PhysicalCode = Linear }.Run();
        }

        private static void WriteDword(PcAt386Machine machine, uint address, uint value)
        {
            for (int i = 0; i < 4; i++) machine.Bus.WriteMemory(address + (uint)i, (byte)(value >> (8 * i)));
        }
    }
}
