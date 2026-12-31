//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.SPARC;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// Break points on a physical address and in one context of the reference MMU of the Sun-4m machines.
    /// </summary>
    [TestFixture]
    public sealed class Sun4mBoundBreakpointTests
    {
        private const uint Logical = 0x0104_2000;
        private const uint SameMemory = 0x0104_3000;
        private const uint Physical = 0x5000;
        private const uint StoreByte = 0xC028_0000;
        private const int MmuRegisters = 0x04;
        private const uint TlbReplacementControl = 0x1000;

        [TestCase("ss10")]
        [TestCase("ss20")]
        [TestCase("ss5")]
        [TestCase("ss4")]
        [TestCase("lx")]
        [TestCase("classic")]
        public void ABreakpoint_CanBeOnAPhysicalAddress_AndInOneContext(string model)
        {
            byte[] prom = new byte[(model is "ss4" or "ss10" or "ss20" ? 512 : 256) * 1024];
            MachineBase machine = model switch
            {
                "ss5" => new Sun4mSs5Machine(prom),
                "ss4" => new Sun4mSS4Machine(prom),
                "lx" => new Sun4mLxMachine(prom),
                "classic" => new Sun4mClassicMachine(prom),
                _ => new Sun4mMachine(model, prom),
            };
            SPARCCpu cpu = (SPARCCpu)machine.Cpu;
            // The memory of the SPARCstation 4 and 5 takes the size of a store from the instruction that does it.
            cpu.State.IR = StoreByte;
            // Page tables at 1000 (contexts), 2000, 3000 and 4000 (SPARC Version 8 manual, Figures H-7 and H-8).
            // Contexts 0 and 1 have the same tables; both pages are the memory at 5000, with all rights.
            machine.Bus.WriteMemory32(0x1000, 0x0000_0201u);
            machine.Bus.WriteMemory32(0x1004, 0x0000_0201u);
            machine.Bus.WriteMemory32(0x2004, 0x0000_0301u);
            machine.Bus.WriteMemory32(0x3004, 0x0000_0401u);
            machine.Bus.WriteMemory32(0x4008, 0x0000_050Eu);
            machine.Bus.WriteMemory32(0x400C, 0x0000_050Eu);

            System.Threading.ThreadStart change;
            if (machine is Sun4mMicroSparc2Machine second)
            {
                second.Mmu.ProcessorControl = 1;
                second.Mmu.ContextTablePointer = 0x100;
                second.Mmu.WriteRegister(TlbReplacementControl, 63u << 7);
                change = () => second.Mmu.ContextNumber = 1;
            }
            else if (machine is Sun4mMicroSparcMachine first)
            {
                first.Mmu.ProcessorControl = 1;
                first.Mmu.ContextTablePointer = 0x100;
                change = () => first.Mmu.ContextNumber = 1;
            }
            else
            {
                Sun4mMachine board = (Sun4mMachine)machine;
                board.Mmu.ControlRegister = 1;
                board.Mmu.ContextTablePointer = 0x100;
                // The SuperSPARC fetches from the PROM until its control register says otherwise (BT).
                cpu.State.AsiWrite!(0, MmuRegisters, 4, 1);
                change = () => board.Mmu.ContextNumber = 1;
            }

            new BoundBreakpointCheck(machine, cpu, LogicalAccessProgram.ForSparc(Logical, Logical + 0x100))
            {
                PhysicalCode = Physical,
                SameCode = SameMemory,
                ProgramNow = "context:0",
                OtherProgram = "context:1",
                ChangeProgram = change,
            }.Run();
        }
    }
}
