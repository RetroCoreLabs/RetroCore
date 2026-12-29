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
using NUnit.Framework.Internal;

namespace RetroCore.Machines.ND100.Tests
{
    public class ND110_MachineTests
    {

        ND100Memory mem;
        CpuND100 cpu;
        Registers regs;
        readonly ushort test_value = 0x7766;

        [SetUp]
        public void Setup()
        {
            CpuND100.CpuType cputype = CpuND100.CpuType.ND110CX;

            mem = new ND100Memory(16 * 1024 * 1024 * 2, cputype, MachineEnvironment.Test); // 16 MWord = 32 MB            
            var systemBus = mem.Bus;
            cpu = new CpuND100(systemBus, cputype) { PhysicalMemory = mem };
            regs = (Registers)cpu.CpuRegisters;
        }

        [Test]
        public void TestAllOpcodes()
        {

            uint address = (uint)Numeric.ParseIntValue("0700");


            // Check if we have the expected number of opcodes
            //Assert.AreEqual(83, cpu.instructions.InstructionDictionary.Count);

            // Check if we can Identify all opcodes
            //foreach (var opcode in cpu.instructions.InstructionDictionary.Values)
            //{
            //    ClearMemoryAround(address, 10);
            //    TestOpCode(address, opcode.OpCode, opcode.OpCodeName);
            //}

            Assert.Pass();
        }

        #region Test ND-110 NEW instructions


        /*
        TRA CS - Reads 16 control storage bits into the A-register.The X-register contains the store address.
        TRR CS - Writes the A-register into 16 control store bits.The X-register contains the control store address.
        TRR CILP - Cache inhibit individual page.
        VERSN - Reads version numbers of print and micro program.
        SETPT - Set page tables.
                CLEPT - Clear page tables.
        CLNREENT - Clear non re-entrant pages.
        CHREENTPAGES - Change page tables.
        CLEPU - Clear page tables and collect PGU information.
        WGLOB - Initialize global pointers.
                RGLOB - Examine global pointers.
        INSPL - Insert page in page list.
        REMPL - Remove page from page list.
        CNREK - Clear non re-entrant pages.
        CLPT - Clear segment from page tables.
        ENPT - Enter segment in page tables.
        REPT - Enter re-entrant segment in page tables.
        LBIT - Load single bit accumulator (K) with logical memory bit.
        SBITP - Store single bit accumulator (K) in a physical memory bit.
        LBYTP - Load the A register with a single byte from physical memory.
        SBYTP - Store single byte in physical memory.
        TSETP - Test and set a physical memory word.
        RDUSP - Read a physical memory word without using cache.
        LASB - Load the A register with the contents of the segment-table bank(STBNK).
        SASB - Store the A register contents in the STBNK.
        LACB - Load the A register with the contents of the core map-table bank (CMBNK).
        SACB - Store the A register contents in the CMBNK.
        LXSB - Load the X register with the contents of the STBNK.
        LXCB - Load the X register with the contents of the CMBNK.
        SZSB - Store zero in the STBNK.
        SZCB - Store zero in the CMBNK.
        */


        #region Odd case


        [Test]
        public void UnknownOpCodes()
        {

            /*
            Invalid instruction '140100 ' at @133532.Abort!
            Invalid instruction '141520 ' at @133727.Abort!
            Invalid instruction '141530 ' at @134124.Abort!
            Invalid instruction '162000 ' at @174124.Abort!
            Invalid instruction '140360 ' at @131304.Abort!
            Invalid instruction '140364 ' at @131421.Abort!
                */
            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);

            //TestOpCode(address, (ushort)Numeric.ParseIntValue("140360"), "SKP", "SHA SHR 3");
            //TestOpCode(address, (ushort)Numeric.ParseIntValue("143477"), "SHA", "SHA SHR 3");


            Assert.Pass();
        }
        #endregion


        #endregion Test ND-110 NEW instructions
        [Test]
        public void Test_MOVEW()
        {
            // 1431xx
            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);

            TestOpCode(address, (ushort)Numeric.ParseIntValue("143101"), "MOVEW", "MOVEW 1");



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
