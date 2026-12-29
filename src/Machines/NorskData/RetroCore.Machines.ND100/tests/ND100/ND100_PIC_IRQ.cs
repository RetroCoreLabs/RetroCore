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

using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100;

namespace RetroCore.Machines.ND100.Tests
{
    internal class ND100_PIC_IRQ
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

        #region IRQ and PIC
        [Test]
        public void Test_TRR_IIE()
        {
            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);

            ushort interrupts_to_test = 1 << 9; //Enable MPV2
            ushort external_int = 0;

            ushort expected_value = interrupts_to_test;

            //ushort expected_value = (ushort)(interrupts_to_test << 3 );
            //expected_value |= 1 << 14; // bit 14 is auto-enabled

            if (external_int > 0)
            {
                expected_value = (ushort)(expected_value | 1 << external_int);

            }

            #region Enable Interrupts first

            if (external_int > 0)
            {
                regs.PIE = 1 << external_int | 1 << 14;

                //regs.currentRegisters.A = interrupts_to_test;
                //TestOpCode(address, (ushort)Numeric.ParseIntValue("150107"), "TRR", "TRR PIE");
                //regs.decodedOpCode.instr.Execute.Invoke();
            }

            #endregion

            regs.currentRegisters.A = interrupts_to_test;


            TestOpCode(address, (ushort)Numeric.ParseIntValue("150105"), "TRR", "TRR IIE");
            regs.ExecuteFetchedInstruction();

            Console.WriteLine($"IIE = {toBinary((ushort)regs.IIE)}");


            Assert.That(regs.IIE, Is.EqualTo(expected_value), "IIE Value after 'TRR IIE' operation");


            Assert.Pass();
        }


        [Test]
        public void Test_TRR_PIE()
        {
            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);

            regs.currentRegisters.A = 0xfFFF; // 1 << 14; // Enable interrupt 12
            ushort expected_value = (ushort)regs.currentRegisters.A;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("150107"), "TRR", "TRR PIE");
            regs.ExecuteFetchedInstruction();


            Assert.That(regs.PIE, Is.EqualTo(expected_value), "PIE Value after 'TRR PIE' operation");
            Assert.Pass();
        }



        [Test]
        public void Test_TRA_IIC()
        {
            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);

            regs.currentRegisters.A = 0; // Clear A
            ushort expected_value = 0;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("150005"), "TRA", "TRA IIC");
            regs.ExecuteFetchedInstruction();


            Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_value), "A Value after 'TRA IIC' operation");
            Assert.Pass();
        }

        #endregion IRQ and PIC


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


        string toBinary(byte b)
        {

            return Convert.ToString(b, 2).PadLeft(8, '0');
        }
        string toBinary(ushort u)
        {

            return Convert.ToString(u, 2).PadLeft(16, '0');
        }
    }
}
