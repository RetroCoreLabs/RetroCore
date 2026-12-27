//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
//  ██████╗ ███████╗████████╗██████╗  ██████╗  ██████╗ ██████╗ ██████╗ ███████╗
//  ██╔══██╗██╔════╝╚══██╔══╝██╔══██╗██╔═══██╗██╔════╝██╔═══██╗██╔══██╗██╔════╝
//  ██████╔╝█████╗     ██║   ██████╔╝██║   ██║██║     ██║   ██║██████╔╝█████╗
//  ██╔══██╗██╔══╝     ██║   ██╔══██╗██║   ██║██║     ██║   ██║██╔══██╗██╔══╝
//  ██║  ██║███████╗   ██║   ██║  ██║╚██████╔╝╚██████╗╚██████╔╝██║  ██║███████╗
//  ╚═╝  ╚═╝╚══════╝   ╚═╝   ╚═╝  ╚═╝ ╚═════╝  ╚═════╝ ╚═════╝ ╚═╝  ╚═╝╚══════╝
//                      Copyright (C) 1985-2026 Ronny Hansen
//               "Emulating yesterday's technology with today's code"
//
//  ┌─ FREEWARE NOTICE ──────────────────────────────────────────────────────┐
//  │ This software is distributed under the BSD License.                    │
//  │ Read 'LICENSE' for complete license terms and conditions.              │
//  │ No warranty expressed or implied. Use at your own risk, dude!          │
//  └────────────────────────────────────────────────────────────────────────┘

using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.CPU.ND100.OldFramework.Machine;
using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100;
using NUnit.Framework.Internal;

namespace RetroCore.Machines.ND100.Tests
{
    public class ND110_MMS2_TestLDA
    {

        ND100Memory mem;
        CpuND100 cpu;
        Registers regs;
        RetroCore.CPU.ND100.Registers ndregs;

        CpuND100.CpuType cputype = CpuND100.CpuType.ND110;
        CpuND100.MMSType mmstype = CpuND100.MMSType.MMS2; // MMS2 with 16 pages

        readonly ushort test_value = 0x7766;

        [SetUp]
        public void Setup()
        {
            mem = new ND100Memory(1 * 1024 * 1024 * 2, cputype, MachineEnvironment.Test); // 1 MWord = 2 MB            
            var systemBus = mem.Bus;
            cpu = new CpuND100(systemBus, cputype, mmstype) { PhysicalMemory = mem };
            regs = (Registers)cpu.CpuRegisters;
            ndregs = (RetroCore.CPU.ND100.Registers)regs;
        }



        [Test]
        public void Test_LDA_NoMM()
        {
            TestLDA(false);
        }


        [Test]
        public void Test_LDA_MM_PageFault()
        {
            TestLDA(true);
        }


        /// <summary>
        /// Helper function to execute LDA with and without Memory Management
        /// </summary>
        /// <param name="enableMM"></param>
        private void TestLDA(bool enableMM)
        {
            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);

            ushort random_value = 0xBEEF;

            // Load A from Memory
            ushort expected_value = (ushort)Numeric.ParseIntValue("0044000");

            regs.currentRegisters.A = random_value; // set som random value to A register

            TestOpCode(address, (ushort)Numeric.ParseIntValue("0044000"), "LDA", "LDA *0");

            regs.currentRegisters.P = (ushort)address;
            //regs.decodedOpCode.instr.Execute.Invoke();

            regs.IIE = 0xFF; // Internal Interupt Enable - Enable detaction on all bits (for sublevel detection through IID)

            regs.PIE = 0xFF; // Priority Interrupt Enable - Enable detection on all bits
            regs.PID = 0x00;

            regs.currentRegisters.A = random_value; // Set some random value in A

            if (enableMM)
                regs.PONI = true; // Enable Memory management 

            cpu.ExecuteOneClockCycle(false);  // should trigger Page Fault

            // Now we test that PID bit 14 is set and that P register == addrress (the P should not be address +1)
            if (enableMM)
            {
                Assert.That(regs.currentRegisters.P, Is.EqualTo(address), "P register after Instruction");
                Assert.That(regs.PID, Is.EqualTo(1 << 14), "PID register after Instruction - Bit 14 not set");
                Assert.That(regs.IID, Is.EqualTo(1 << 3), "IID register after Instruction - Page Fault not found");
                Assert.That(regs.currentRegisters.A, Is.EqualTo(random_value), "A register after Instruction - Shouldnt change");
            }
            else
            {
                Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 1), "P register after Instruction");
                Assert.That(regs.PID, Is.EqualTo(0), "PID register after Instruction - Bit 14 not set");
                Assert.That(regs.IID, Is.EqualTo(0), "IID register after Instruction - Page Fault not found");
                Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_value), "A register after Instruction");
            }

            regs.PONI = false; // turn of MM
            Assert.Pass();
        }



        #region ND helper functions

        /// <summary>
        /// Octal to Unsigned INT
        /// </summary>
        /// <param name="oct"></param>
        /// <returns></returns>
        uint o2ui(string oct)
        {
            return (uint)Numeric.ParseIntValue(oct);
        }

        /// <summary>
        /// Octal to Unsigned SHORT
        /// </summary>
        /// <param name="oct"></param>
        /// <returns></returns>
        ushort o2us(string oct)
        {
            return (ushort)Numeric.ParseIntValue(oct);
        }


        internal void ClearMemoryAround(uint address, uint offset)
        {

            uint low = address - offset;
            if (low < 0) low = 0;

            for (uint i = low; i < address + offset; i++)
            {
                cpu.WriteVirtualMemory(i, 0, CpuND100.PageTable.StandardPageTable);
            }
        }

        internal void TestOpCode(uint address, ushort opcode, string opcodeName, string dissasm = "")
        {

            cpu.WriteVirtualMemory(address, opcode, CpuND100.PageTable.StandardPageTable);

            // Ready the regs
            regs.PC = (ushort)address;

            // Check Instruction decoding
            var di = cpu.FetchInstruction(address);
            regs.fetchedInstructionRef = di;

            Assert.That(di, Is.Not.Null);
            Assert.That(di.instruction, Is.Not.Null);

            Assert.That(di.OpCode, Is.EqualTo(opcode));
            Assert.That(di.instruction.OpCodeName, Is.EqualTo(opcodeName));

            // Check dissasembler
            var diss = cpu.Disassemble(address, address + 1);
            Assert.That(diss.Count, Is.EqualTo(1));

            if (!string.IsNullOrEmpty(dissasm))
            {
                // Dissasembled line
                var line = diss[address];
                var dpart = line.Substring(43);

                Assert.That(dpart, Is.EqualTo(dissasm));
            }
        }

        #endregion ND helper functions



    }
}
