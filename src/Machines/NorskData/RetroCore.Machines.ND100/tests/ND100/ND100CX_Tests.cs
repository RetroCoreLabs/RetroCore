//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100;

namespace RetroCore.Machines.ND100.Tests
{
    internal class ND100CX_Tests
    {

        #region Setup and Teardown
        ND100Memory mem;
        CpuND100 cpu;
        Registers regs;
        readonly ushort test_value = 0x7766;

        ushort[] IOMEM;
        [SetUp]
        public void Setup()
        {
            CpuND100.CpuType cputype = CpuND100.CpuType.ND100CX;

            mem = new ND100Memory(2 * 1024 * 1024 * 2, cputype, MachineEnvironment.Test); // 2 MWord = 4 MB            
            var systemBus = mem.Bus;
            cpu = new CpuND100(systemBus, cputype) { PhysicalMemory = mem };
            regs = (Registers)cpu.CpuRegisters;
            IOMEM = new ushort[64 * 1024]; // 64 KWord
            cpu.IOPort.OnIOWriteEvent += IOPort_OnIOWriteEvent;
            cpu.IOPort.OnIOReadEvent += IOPort_OnIOReadEvent;
        }


        private void IOPort_OnIOReadEvent(object? sender, RetroCore.CPU.ND100.OldFramework.CPU.IOEventArgs e)
        {
            e.IOValue = IOMEM[e.IOPort];
        }

        private void IOPort_OnIOWriteEvent(object? sender, RetroCore.CPU.ND100.OldFramework.CPU.IOEventArgs e)
        {
            IOMEM[e.IOPort] = e.IOValue;
        }


        [TearDown]
        public void TearDown()
        {
            cpu.IOPort.OnIOWriteEvent -= IOPort_OnIOWriteEvent;
            cpu.IOPort.OnIOReadEvent -= IOPort_OnIOReadEvent;
        }
        #endregion Setup and Teardown

        #region ND-100 CX Instructions
        [Test]
        public void Test_RDUS()
        {

            // read don’t use cache

            uint address = (uint)Numeric.ParseIntValue("0600");
            ushort test_address = o2us("0700");
            ClearMemoryAround(address, 10);
            cpu.WriteVirtualMemory(test_address, test_value, CpuND100.PageTable.StandardPageTable);

            regs.currentRegisters.A = 0x00;
            regs.currentRegisters.T = test_address;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("140127"), "RDUS", "RDUS");

            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "A Value after RDUS operation");

            Assert.Pass();
        }


        [Test]
        public void Test_TSET()
        {

            // Test and set

            uint address = (uint)Numeric.ParseIntValue("0600");
            ushort test_address = o2us("0700");
            ClearMemoryAround(address, 10);
            cpu.WriteVirtualMemory(test_address, test_value, CpuND100.PageTable.StandardPageTable);

            regs.currentRegisters.A = 0x00;
            regs.currentRegisters.T = test_address;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("140123"), "TSET", "TSET");
            regs.ExecuteFetchedInstruction();

            short newMemVal = (short)cpu.ReadVirtualMemory(test_address, CpuND100.PageTable.StandardPageTable);

            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "A Value after TSET operation");
            Assert.That(newMemVal, Is.EqualTo(-1), "Memory Value after TSET operation");

            Assert.Pass();
        }

        #endregion ND-100 CX Instructions



        /*			  
         *	TODO: Add tests for all. 
         *			 
            MOVEW			1431xx Move block of words (xx is in the range 00 through 08)
        *	TSET			140123 Test and set
        *	RDUS			140127 Read don’t use cache
            SETPT			140300 Set page tables
            CLEPT			140301 Clear page tables
            CLNREENT		140302 Clear non reentrant
            CHREENTPAGES	140303 Change not reentrant pages
            CLEPU			140304 Clear page tables, collect PGU information
        */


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
