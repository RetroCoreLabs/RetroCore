//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.ND100;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100;


#if _48_bit_is_implemented_

namespace RetroCore.Machines.ND100.Tests
{
    public class ND110TestFPP48
    {


        ND100Memory mem;
        CpuND100 cpu;
        Registers regs;
        readonly ushort test_value = 0x7766;

        [SetUp]
        public void Setup()
        {
            CpuND100.CpuType cputype = CpuND100.CpuType.ND110;

            mem = new ND100Memory(16 * 1024 * 1024 * 2, cputype); // 16 MWord = 32 MB            
            var systemBus = new SystemBusAdapter(mem);
            cpu = new CpuND100(systemBus, mem.NDBus, cputype);
            regs = (Registers)cpu.CpuRegisters;
        }



        [Test]
        public void FPP_IS_DetectedCorrect()
        {
            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);


            TestOpCode(address, (ushort)Numeric.ParseIntValue("151420"), "NLZ", "NLZ 20");


            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = 1;

            regs.decodedOpCode.instr.Execute.Invoke();

            // This tests whether T is changed, if so, the CPU is 48 - bit; otherwise it is 32 - bit.
            if (regs.Use48BitFPP)
            {
                Assert.That(regs.currentRegisters.T, !Is.EqualTo(0), "NLZ T 48 Bit");
            }
            else
            {
                Assert.That(regs.currentRegisters.T, Is.EqualTo(0), "NLZ T 32 Bit");
            }

            Assert.Pass();
        }




#region Test FAD

        /*
        FAD REGS [000000  040100  000066 ]
        MEM32 [000000  040144  004400 ]
         
         */


        [Test]
        public void FAD_48_1plus3()
        {

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);

            TestOpCode(address, (ushort)Numeric.ParseIntValue("100001"), "FAD", "FAD *1");

            // Set the value +1 into TAD
            regs.currentRegisters.T = Numeric.ParseIntValue("040001");
            regs.currentRegisters.A = Numeric.ParseIntValue("100000");
            regs.currentRegisters.D = Numeric.ParseIntValue("000000");


            // Store the value +3 into memory
            cpu.WriteVirtualMemory(address + 1, (ushort)Numeric.ParseIntValue("040240"), CpuND100.PageTable.StandardPageTable);
            cpu.WriteVirtualMemory(address + 2, (ushort)Numeric.ParseIntValue("100000"), CpuND100.PageTable.StandardPageTable);
            cpu.WriteVirtualMemory(address + 3, (ushort)Numeric.ParseIntValue("000000"), CpuND100.PageTable.StandardPageTable);

            regs.decodedOpCode.instr.Execute.Invoke();

            Assert.That(regs.currentRegisters.T, Is.EqualTo((ushort)Numeric.ParseIntValue("040240")), "FAD T");
            Assert.That(regs.currentRegisters.A, Is.EqualTo((ushort)Numeric.ParseIntValue("100000")), "FAD A");
            Assert.That(regs.currentRegisters.D, Is.EqualTo((ushort)Numeric.ParseIntValue("000000")), "FAD D");

            Assert.Pass();
        }
       
#endregion Test FAD
#region Test FSB
        /*
        FSB REGS [000000  041117  160000 ]
        MEM32 [000000  040370  000000 ]
        FSB RESULT[000000  041116  000000 ]

       
        */
#endregion Test FSB

#region Test FMU
        /*
         * 
        FMU REGS [000000  041270  070707 ]
        MEM32 [000000  042100  000000 ]
        FMU RESULT[000000  042100  170307 ]

        */

#endregion Test FMU


#region Test FDV
        /*
        FDV REGS [000000  000000  000000 ]
        MEM32 [000000  040152  125252 ]
        FDV RESULT[000000  040100  000000 ]


        FDV REGS [000000  040152  125252 ]   <== DIVIDE BY ZERO
        MEM32 [000000  000000  000000 ]
        FDV RESULT[000000  044077  177777 ]


        */
#endregion Test FDV




#region Test DNZ
        [Test]
        public void DNZ_m16_1()
        {


            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);


            // 152360 - 20 (oct), 16 (dec)
            // 152362 -16 (oct), 14 dec

            TestOpCode(address, (ushort)Numeric.ParseIntValue("152360"), "DNZ", "DNZ -20");

            regs.currentRegisters.T = Numeric.ParseIntValue("040001");
            regs.currentRegisters.A = Numeric.ParseIntValue("100000");
            regs.currentRegisters.D = Numeric.ParseIntValue("000000");

            regs.decodedOpCode.instr.Execute.Invoke();

            ushort expected_value = (ushort)Numeric.ParseIntValue("000001");

            Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_value), "DNZ");

            Assert.Pass();
        }


        [Test]
        public void DNZ_m20_2()
        {
            // 152360 - 20 (oct), 16 (dec)
            // 152362  -16 (oct), 14 dec

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);


            TestOpCode(address, (ushort)Numeric.ParseIntValue("152360"), "DNZ", "DNZ -20");

            regs.currentRegisters.T = Numeric.ParseIntValue("140001");
            regs.currentRegisters.A = Numeric.ParseIntValue("100000");
            regs.currentRegisters.D = Numeric.ParseIntValue("177777");

            regs.decodedOpCode.instr.Execute.Invoke();

            ushort expected_value = (ushort)Numeric.ParseIntValue("177777");

            Assert.That((ushort)regs.currentRegisters.A, Is.EqualTo(expected_value), "DNZ");

            Assert.Pass();
        }


        [Test]
        public void DNZ_m20_3()
        {
            // 152360 - 20 (oct), 16 (dec)
            // 152362  -16 (oct), 14 dec

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);


            TestOpCode(address, (ushort)Numeric.ParseIntValue("152360"), "DNZ", "DNZ -20");

            regs.currentRegisters.T = Numeric.ParseIntValue("040005");
            regs.currentRegisters.A = Numeric.ParseIntValue("177777");
            regs.currentRegisters.D = Numeric.ParseIntValue("177777");

            regs.decodedOpCode.instr.Execute.Invoke();

            ushort expected_value = (ushort)Numeric.ParseIntValue("000037");

            Assert.That((ushort)regs.currentRegisters.A, Is.EqualTo(expected_value), "DNZ");

            Assert.Pass();
        }



        [Test]
        public void DNZ_m20_4()
        {
            // 152360 - 20 (oct), 16 (dec)
            // 152362  -16 (oct), 14 dec

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);


            TestOpCode(address, (ushort)Numeric.ParseIntValue("152360"), "DNZ", "DNZ -20");

            regs.currentRegisters.T = Numeric.ParseIntValue("040017");
            regs.currentRegisters.A = Numeric.ParseIntValue("125252");
            regs.currentRegisters.D = Numeric.ParseIntValue("177777");

            regs.decodedOpCode.instr.Execute.Invoke();

            ushort expected_value = (ushort)Numeric.ParseIntValue("052525");

            Assert.That((ushort)regs.currentRegisters.A, Is.EqualTo(expected_value), "DNZ");

            Assert.Pass();
        }


        [Test]
        public void DNZ_p20_1()
        {

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);


            TestOpCode(address, (ushort)Numeric.ParseIntValue("152020"), "DNZ", "DNZ 20");

            regs.currentRegisters.T = Numeric.ParseIntValue("040017");
            regs.currentRegisters.A = Numeric.ParseIntValue("125252");
            regs.currentRegisters.D = Numeric.ParseIntValue("177777");

            regs.decodedOpCode.instr.Execute.Invoke();

            ushort expected_value = (ushort)Numeric.ParseIntValue("052525");

            Assert.That((ushort)regs.currentRegisters.A, Is.EqualTo(expected_value), "DNZ");

            Assert.Pass();
        }

        [Test]
        public void InstructionTestDNZ()
        {
            /*
                DNZ REGS [000000  040100  000000 ] Scaling=-16
                DNZ REGS [000000  140100  177777 ] Scaling=-16
                DNZ REGS [000000  040577  177777 ] Scaling=-16
                DNZ REGS [000000  041725  052777 ] Scaling=-16
                */
        }


#endregion Test DNZ


#region Test NLZ
        /*
         * 
            NLZ 20

            A: 52525
                T:040017 A:125252 D:000000

            A:125253
                T:140017 A:125252 D:000000

            A:177777
                T:140001 A:100000 D:000000

            A:000000
                T:040001 A:100000 D:000000

         */
        [Test]
        public void NLZ_p20_1()
        {

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);


            TestOpCode(address, (ushort)Numeric.ParseIntValue("151420"), "NLZ", "NLZ 20");

            if (!regs.Use48BitFPP) {
                Assert.Fault();
                return;
            }


            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = Numeric.ParseIntValue("52525");
            regs.currentRegisters.D = 0;

            regs.decodedOpCode.instr.Execute.Invoke();

            Assert.That((ushort)regs.currentRegisters.T, Is.EqualTo(Numeric.ParseIntValue("040017")), "NLZ T");
            Assert.That((ushort)regs.currentRegisters.A, Is.EqualTo(Numeric.ParseIntValue("125252")), "NLZ A");
            Assert.That((ushort)regs.currentRegisters.D, Is.EqualTo(Numeric.ParseIntValue("000000")), "NLZ D");

            Assert.Pass();
        }

        [Test]
        public void NLZ_p20_2()
        {

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);


            TestOpCode(address, (ushort)Numeric.ParseIntValue("151420"), "NLZ", "NLZ 20");


            regs.currentRegisters.A = Numeric.ParseIntValue("125253");


            regs.decodedOpCode.instr.Execute.Invoke();


            Assert.That((ushort)regs.currentRegisters.T, Is.EqualTo(Numeric.ParseIntValue("140017")), "NLZ T");
            Assert.That((ushort)regs.currentRegisters.A, Is.EqualTo(Numeric.ParseIntValue("125252")), "NLZ A");
            Assert.That((ushort)regs.currentRegisters.D, Is.EqualTo(Numeric.ParseIntValue("000000")), "NLZ D");

            Assert.Pass();
        }

        [Test]
        public void NLZ_p20_3()
        {

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);


            TestOpCode(address, (ushort)Numeric.ParseIntValue("151420"), "NLZ", "NLZ 20");


            regs.currentRegisters.A = Numeric.ParseIntValue("177777");


            regs.decodedOpCode.instr.Execute.Invoke();


            Assert.That((ushort)regs.currentRegisters.T, Is.EqualTo(Numeric.ParseIntValue("140001")), "NLZ T");
            Assert.That((ushort)regs.currentRegisters.A, Is.EqualTo(Numeric.ParseIntValue("100000")), "NLZ A");
            Assert.That((ushort)regs.currentRegisters.D, Is.EqualTo(Numeric.ParseIntValue("000000")), "NLZ D");

            Assert.Pass();
        }
        [Test]
        public void NLZ_p20_4()
        {

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);


            TestOpCode(address, (ushort)Numeric.ParseIntValue("151420"), "NLZ", "NLZ 20");


            regs.currentRegisters.A = Numeric.ParseIntValue("000000");


            regs.decodedOpCode.instr.Execute.Invoke();


            Assert.That((ushort)regs.currentRegisters.T, Is.EqualTo(Numeric.ParseIntValue("040001")), "NLZ T");
            Assert.That((ushort)regs.currentRegisters.A, Is.EqualTo(Numeric.ParseIntValue("100000")), "NLZ A");
            Assert.That((ushort)regs.currentRegisters.D, Is.EqualTo(Numeric.ParseIntValue("000000")), "NLZ D");

            Assert.Pass();
        }

 

#endregion test NLZ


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
            regs.decodedOpCode = di;

            Assert.IsNotNull(di);
            Assert.IsNotNull(di.instruction);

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

#endif //_48_bit_is_implemented_
