//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100;

namespace RetroCore.Machines.ND100.Tests
{
    public class ND100_MachineTests
    {

        ND100Memory mem;
        CpuND100 cpu;
        Registers regs;
        readonly ushort test_value = 0x7766;

        CpuND100.CpuType cputype = CpuND100.CpuType.ND100CX;
        CpuND100.MMSType mmstype = CpuND100.MMSType.MMS1; // MMS2 with 4 pages


        ushort[] IOMEM;
        [SetUp]
        public void Setup()
        {
            mem = new ND100Memory(16 * 1024 * 1024 * 2, cputype, MachineEnvironment.Test); // 16 MWord = 32 MB
            var systemBus = mem.Bus;
            IOMEM = new ushort[64 * 1024]; // 64 KWord
            var testIO = new TestIODevice(IOMEM);
            systemBus.AttachIODevice16(testIO);
            cpu = new CpuND100(systemBus, cputype, mmstype) { PhysicalMemory = mem };
            regs = (Registers)cpu.CpuRegisters;
        }

        [TearDown]
        public void TearDown()
        {
        }


        [Test]
        public void IdentifyAllOpcodes()
        {

            uint address = o2ui("0700");


            // Check if we have the expected number of opcodes
            //Assert.AreEqual(76, cpu.instructions.InstructionDictionary.Count);

            // Check if we can Identify all opcodes
            foreach (var opcode in cpu.instructions.InstructionDictionary.Values)
            {
                ClearMemoryAround(address, 10);
                TestOpCode(address, (ushort)opcode.OpCode, opcode.OpCodeName);
            }

            Assert.Pass();
        }



        #region Store Instructions

        [Test]
        public void TestSTZ()
        {
            uint address = o2ui("0700");
            ClearMemoryAround(address, 10);



            cpu.WriteVirtualMemory(address + 2, test_value, CpuND100.PageTable.StandardPageTable);

            TestOpCode(address, (ushort)Numeric.ParseIntValue("0000002"), "STZ", "STZ *2");
            regs.ExecuteFetchedInstruction();

            ushort memval = (ushort)cpu.ReadVirtualMemory(address + 2, CpuND100.PageTable.StandardPageTable);
            Assert.That(memval, Is.EqualTo(0), "Memory address cleared");



            Assert.Pass();
        }


        [Test]
        public void TestSTA()
        {

            uint address = o2ui("0700");
            ClearMemoryAround(address, 10);


            // Store A to Memory

            TestOpCode(address, (ushort)Numeric.ParseIntValue("0004000"), "STA", "STA *0");

            // Execute: store "value" to the memory address where the Opode is.
            regs.currentRegisters.A = test_value;
            regs.ExecuteFetchedInstruction();

            ushort memval = (ushort)cpu.ReadVirtualMemory(address, CpuND100.PageTable.StandardPageTable);
            Assert.That(memval, Is.EqualTo(regs.currentRegisters.A));

            Assert.Pass();
        }


        #endregion Store Instructions


        #region LOAD instructions
        [Test]
        public void TestLDA()
        {


            // Load A from Memory
            ushort value = o2us("0044000");

            uint address = o2ui("0600");
            ClearMemoryAround(address, 10);
            regs.currentRegisters.A = 0xBEEF; // set som random value to A register

            TestOpCode(address, (ushort)Numeric.ParseIntValue("0044000"), "LDA", "LDA *0");

            regs.currentRegisters.A = 0xFF; // Set some random value in A
            regs.ExecuteFetchedInstruction();


            Assert.That(regs.currentRegisters.A, Is.EqualTo(value));

            Assert.Pass();
        }

        [Test]
        public void TestLDA_NegativeDisplacement()
        {


            // Load A from Memory            

            uint address = o2ui("0600");
            ClearMemoryAround(address, 10);
            regs.currentRegisters.B = (ushort)address;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("044610"), "LDA", "LDA -170,B");

            cpu.WriteVirtualMemory((uint)(regs.currentRegisters.B - 119), (ushort)(test_value + 1), CpuND100.PageTable.StandardPageTable); // c120 = o170
            cpu.WriteVirtualMemory((uint)(regs.currentRegisters.B - 120), test_value, CpuND100.PageTable.StandardPageTable); // c120 = o170
            cpu.WriteVirtualMemory((uint)(regs.currentRegisters.B - 121), (ushort)(test_value + 2), CpuND100.PageTable.StandardPageTable); // c120 = o170

            regs.currentRegisters.A = 0xFF; // Set some random value in A
            regs.ExecuteFetchedInstruction();


            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value));

            Assert.Pass();
        }
        #endregion LOAD instructions

        #region Test Adressing modes

        [Test]
        public void Test_P_Relative()
        {
            // Page 19 in "ND-06029-1-EN ND-110 Instruction Set.pdf"
            // P relative adressing

            uint address = o2ui("0600");
            ClearMemoryAround(address, 10);


            ushort memval = 0x00;

            // Store contents of A registry to Memory location two words ahead of this instruction
            // Effective Address = (P) + displacement (adresssingmode = 0)
            // STA *2

            TestOpCode(address, (ushort)Numeric.ParseIntValue("0004002"), "STA", "STA *2");
            Assert.That(Numeric.ParseIntValue("0602"), Is.EqualTo(regs.fetched.EffectiveAddress), "Calculated effective address");

            regs.currentRegisters.A = test_value;
            regs.ExecuteFetchedInstruction();

            memval = (ushort)cpu.ReadVirtualMemory(address + 2, CpuND100.PageTable.StandardPageTable);
            Assert.That(memval, Is.EqualTo(test_value), "Value stored to memory");



            Assert.Pass();
        }



        [Test]
        public void Test_B_Relative()
        {
            // Page 20 (PDF=33) in "ND-06029-1-EN ND-110 Instruction Set.pdf"
            // B relative adressing
            uint address = o2ui("0600");
            ClearMemoryAround(address, 10);


            ushort memval = 0x00;

            // Load contents of a memory location into A register. The effective address location is the contents of the B register minis the displacement value (4)


            regs.currentRegisters.A = 0xBEEF; // set som random value to A register            
            regs.currentRegisters.B = Numeric.ParseShortValue("10035");
            cpu.WriteVirtualMemory((uint)(regs.currentRegisters.B - 4), test_value, CpuND100.PageTable.StandardPageTable);

            TestOpCode(address, (ushort)Numeric.ParseIntValue("0044774"), "LDA", "LDA -4,B");



            regs.ExecuteFetchedInstruction();

            Assert.That(Numeric.ParseIntValue("10031"), Is.EqualTo(regs.fetched.EffectiveAddress), "Calculated effective address");



            Assert.That(test_value, Is.EqualTo(regs.currentRegisters.A), "Memory value loaded to A");

            memval = (ushort)cpu.ReadVirtualMemory((uint)(regs.currentRegisters.B - 4), CpuND100.PageTable.StandardPageTable);
            Assert.That(regs.currentRegisters.A, Is.EqualTo(memval), "Virtual Memory valuey");



            Assert.Pass();
        }


        [Test]
        public void Test_P_Indirect()
        {
            // Page 21 (PDF=33) in "ND-06029-1-EN ND-110 Instruction Set.pdf"
            // P Indirect adressing
            uint address = o2ui("0400");
            ushort memory_address = o2us("016003");
            ClearMemoryAround(address, 10);


            ushort memval = 0x00;

            regs.currentRegisters.A = 0xBEEF; // Set som random value to A
            regs.currentRegisters.B = Numeric.ParseShortValue("10035");

            cpu.WriteVirtualMemory(memory_address, test_value, CpuND100.PageTable.StandardPageTable);
            cpu.WriteVirtualMemory(address + 2, memory_address, CpuND100.PageTable.StandardPageTable);

            TestOpCode(address, (ushort)Numeric.ParseIntValue("0045002"), "LDA", "LDA I *2");

            regs.ExecuteFetchedInstruction();

            Assert.That(regs.fetched.EffectiveAddress, Is.EqualTo(memory_address), "Calculated effective address");
            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "Memory value loaded to A");


            Assert.Pass();
        }



        [Test]
        public void Test_B_Indirect()
        {
            // Page 22 (PDF=33) in "ND-06029-1-EN ND-110 Instruction Set.pdf"
            // B Indirect adressing

            uint address = o2ui("0600");

            uint subr_address_pointer = o2ui("0400");
            ushort subr_address = o2us("020000");
            ClearMemoryAround(address, 10);


            ushort memval = 0x00;

            regs.currentRegisters.B = (ushort)subr_address_pointer;

            cpu.WriteVirtualMemory(subr_address_pointer + 3, subr_address, CpuND100.PageTable.StandardPageTable);

            TestOpCode(address, (ushort)Numeric.ParseIntValue("135403"), "JPL", "JPL I 3,B");

            regs.ExecuteFetchedInstruction();

            Assert.That(regs.fetched.EffectiveAddress, Is.EqualTo(subr_address), "Calculated effective address");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(subr_address), "New Program Counter (P) after JPL");


            Assert.Pass();
        }



        [Test]
        public void Test_X_Relative()
        {
            // Page 23 (PDF=33) in "ND-06029-1-EN ND-110 Instruction Set.pdf"
            // X relative adressing

            // Store contents of X register in the memory location two words ahead of this instruction

            uint address = o2ui("0600");
            ClearMemoryAround(address, 10);


            ushort memval = 0x00;
            regs.currentRegisters.X = o2us("0604");
            regs.currentRegisters.A = test_value;

            cpu.WriteVirtualMemory((uint)(regs.currentRegisters.X + 2), 0xBEEF, CpuND100.PageTable.StandardPageTable); // store random value to memory where we later store A 
            TestOpCode(address, (ushort)Numeric.ParseIntValue("006002"), "STA", "STA 2,X");

            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.X + 2, Is.EqualTo(regs.fetched.EffectiveAddress), "Calculated effective address");

            memval = (ushort)cpu.ReadVirtualMemory((uint)(regs.currentRegisters.X + 2), CpuND100.PageTable.StandardPageTable);
            Assert.That(memval, Is.EqualTo(test_value), "Value stored to Virtual Memory");



            Assert.Pass();
        }


        [Test]
        public void Test_B_IndexedAdressing()
        {
            // Page 24 (PDF=33) in "ND-06029-1-EN ND-110 Instruction Set.pdf"
            // B indexed addressing

            // Load the contents of the memory location into A register.
            // The effective address is the contents of the B register and X register added together, plus the displacement (here =1)

            uint address = o2ui("0600");
            uint ea = o2ui("0311");
            ClearMemoryAround(address, 10);


            ushort memval = 0x00;
            regs.currentRegisters.A = 0xBEEF; // set som random value to A register
            regs.currentRegisters.B = o2us("0304");
            regs.currentRegisters.X = 4;

            cpu.WriteVirtualMemory(ea, test_value, CpuND100.PageTable.StandardPageTable); // store  value to memory where we later LOAD A from
            TestOpCode(address, (ushort)Numeric.ParseIntValue("046401"), "LDA", "LDA 1,B ,X");

            regs.ExecuteFetchedInstruction();

            Assert.That(regs.fetched.EffectiveAddress, Is.EqualTo(ea), "Calculated effective address");
            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "Value stored to Virtual Memory");



            Assert.Pass();
        }



        [Test]
        public void Test_P_IndirectIndexedAdressing()
        {
            // Page 25 (PDF=33) in "ND-06029-1-EN ND-110 Instruction Set.pdf"
            // P indirect indexed addressing

            // Load the contents of the memory location into A register.
            // The effective address is the contents of the B register and X register added together, plus the displacement (here =1)

            uint address = o2ui("0506");
            ushort reference_address = o2us("010001");
            ClearMemoryAround(address, 10);


            ushort memval = 0x00;
            regs.currentRegisters.A = 0xBEEF; // set som random value to A register
            regs.currentRegisters.B = 0xBEEF;
            regs.currentRegisters.X = 1;

            cpu.WriteVirtualMemory(address + 1, (ushort)reference_address, CpuND100.PageTable.StandardPageTable); // store pointer to mem
            cpu.WriteVirtualMemory((uint)(reference_address + 1), test_value, CpuND100.PageTable.StandardPageTable); // store  value to memory where we later LOAD A from
            TestOpCode(address, (ushort)Numeric.ParseIntValue("047001"), "LDA", "LDA ,X I *1");

            regs.ExecuteFetchedInstruction();

            Assert.That(regs.fetched.EffectiveAddress, Is.EqualTo(reference_address + 1), "Calculated effective address");
            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "Value stored to Virtual Memory");



            Assert.Pass();
        }



        [Test]
        public void Test_B_IndirectIndexedAdressing()
        {
            // Page 26 (PDF=33) in "ND-06029-1-EN ND-110 Instruction Set.pdf"
            // P indirect indexed addressing

            // Load the contents of the memory location into A register.
            // The effective address is the contents of the B register and X register added together, plus the displacement (here =1)

            uint address = o2ui("0500");
            ushort reference_address = o2us("010001");
            ClearMemoryAround(address, 10);


            ushort memval = 0x00;
            regs.currentRegisters.A = 0xBEEF; // set som random value to A register
            regs.currentRegisters.B = o2us("0506");
            regs.currentRegisters.X = 1;

            cpu.WriteVirtualMemory((uint)(regs.currentRegisters.B + 1), (ushort)reference_address, CpuND100.PageTable.StandardPageTable); // store pointer to mem
            cpu.WriteVirtualMemory((uint)(reference_address + 1), test_value, CpuND100.PageTable.StandardPageTable); // store  value to memory where we later LOAD A from
            TestOpCode(address, (ushort)Numeric.ParseIntValue("047401"), "LDA", "LDA ,X I ,B *1");

            regs.ExecuteFetchedInstruction();

            Assert.That(regs.fetched.EffectiveAddress, Is.EqualTo(reference_address + 1), "Calculated effective address");
            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "Value stored to Virtual Memory");



            Assert.Pass();
        }

        #endregion Test Adressing modes


        #region Shift Instructions

        [Test]
        public void ShiftExample1()
        {

            // Page 3-35 in ND-06.014.02_ND-100_Reference_Manual_January_1982_ocr
            // Right shift A 3 positions


            uint address = o2ui("0600");
            ClearMemoryAround(address, 10);


            TestOpCode(address, (ushort)Numeric.ParseIntValue("0154575"), "SHA", "SHA SHR 3");

            regs.currentRegisters.A = test_value;
            regs.ExecuteFetchedInstruction();

            ushort expected_value = (ushort)(test_value >> 3);

            Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_value), "Value after shift operation");

            Assert.Pass();
        }


        [Test]
        public void ShiftExample2()
        {

            // Page 3-35 in ND-06.014.02_ND-100_Reference_Manual_January_1982_ocr
            // Rotate T register 6 places to the left


            uint address = o2ui("0600");
            ushort bits = 6;
            ClearMemoryAround(address, 10);


            TestOpCode(address, (ushort)Numeric.ParseIntValue("0155006"), "SHT", "SHT ROT 6");

            regs.currentRegisters.T = test_value;
            regs.ExecuteFetchedInstruction();

            // For uint
            // left rotate: (original << bits) | (original >> (32 - bits))
            // right rotate: (original >> bits) | (original << (32 - bits))
            //
            // System.Numerics.BitOperations.RotateLeft() - doesnt support ushort

            ushort expected_value = (ushort)(test_value << bits | test_value >> 16 - bits);


            Assert.That(regs.currentRegisters.T, Is.EqualTo(expected_value), "Value after rotate operation");

            Assert.Pass();
        }

        [Test]
        public void ShiftExample3()
        {

            // Page 3-35 in ND-06.014.02_ND-100_Reference_Manual_January_1982_ocr

            // Shift the connected A and D registers 16 positions to the left. Rotate shift is specified which,
            // in this case, will cause the contents of the A and D registers to be exchanged.
            // The same effect may be obtained by means of a SWAP SA DD instruction (the SWAP is faster).


            uint address = o2ui("0600");
            ushort bits = 16;
            ClearMemoryAround(address, 10);


            TestOpCode(address, (ushort)Numeric.ParseIntValue("0155620"), "SAD", "SAD ROT 20");

            regs.currentRegisters.A = 0xDEAD;
            regs.currentRegisters.D = 0xBEEF;
            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.A, Is.EqualTo(0xBEEF), "Value in A after rotate operation");
            Assert.That(regs.currentRegisters.D, Is.EqualTo(0xDEAD), "Value in D after rotate operation");

            Assert.Pass();
        }

        [Test]
        public void ShiftExample4()
        {

            // Page 3-35 in ND-06.014.02_ND-100_Reference_Manual_January_1982_ocr
            // Shift the D register two places to the right. Feed zeros into the left end during the shifting. Bits 15 and 14 in the D register will become zero.


            uint address = o2ui("0600");
            ushort bits = 2;
            ClearMemoryAround(address, 10);


            TestOpCode(address, (ushort)Numeric.ParseIntValue("0156376"), "SHD", "SHD ZIN SHR 2");

            //regs.currentRegisters.STS.M = true; // Need to creeate at test for LIN input
            regs.currentRegisters.D = test_value;
            regs.ExecuteFetchedInstruction();

            // For uint
            // left rotate: (original << bits) | (original >> (32 - bits))
            // right rotate: (original >> bits) | (original << (32 - bits))
            //
            // System.Numerics.BitOperations.RotateLeft() - doesnt support ushort

            ushort expected_value = (ushort)(test_value >> bits & 0xFFFF);
            Assert.That(regs.currentRegisters.D, Is.EqualTo(expected_value), "Value after rotate operation");

            Assert.Pass();
        }

        [Test]
        public void ShiftRight32PlacesFieldOctal40()
        {
            // Field 040 octal on a right shift is a 32-place shift (ND-06.014.2A 3.2.2.2: "31 left shifts
            // and 32 right shifts"; the ND-110 microcode loop counter holds -32 with no special case; the
            // ND-120 Verilog run gives A = D = 0). The library routine 5UTRE of PLANC-100 runs
            // SAD ZIN SHR 40 and depends on it. Not measured on a real ND-100 or ND-110.
            uint address = o2ui("0600");
            ClearMemoryAround(address, 10);

            // SAD ZIN SHR 40 (octal 156640): A and D both end as zero for any input.
            TestOpCode(address, (ushort)Numeric.ParseIntValue("0156640"), "SAD", "SAD ZIN SHR 40");
            regs.currentRegisters.A = 0x8000;
            regs.currentRegisters.D = 0x0000;
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.A, Is.EqualTo((ushort)0), "A after SAD ZIN SHR 40 (A=8000 D=0)");
            Assert.That(regs.currentRegisters.D, Is.EqualTo((ushort)0), "D after SAD ZIN SHR 40 (A=8000 D=0)");

            TestOpCode(address, (ushort)Numeric.ParseIntValue("0156640"), "SAD", "SAD ZIN SHR 40");
            regs.currentRegisters.A = 0xFFFF;
            regs.currentRegisters.D = 0xFFFF;
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.A, Is.EqualTo((ushort)0), "A after SAD ZIN SHR 40 (all ones)");
            Assert.That(regs.currentRegisters.D, Is.EqualTo((ushort)0), "D after SAD ZIN SHR 40 (all ones)");

            // SHA arithmetic SHR 40 (octal 154440): the sign bit fills the register.
            TestOpCode(address, (ushort)Numeric.ParseIntValue("0154440"), "SHA", "SHA SHR 40");
            regs.currentRegisters.A = 0x8000;
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.A, Is.EqualTo((ushort)0xFFFF), "A after SHA SHR 40 (negative)");

            // Control: SHR 37 (octal count 37 = 31 places, field 041 octal) shifts 31, not 32.
            TestOpCode(address, (ushort)Numeric.ParseIntValue("0156641"), "SAD", "SAD ZIN SHR 37");
            regs.currentRegisters.A = 0x8000;
            regs.currentRegisters.D = 0x0000;
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.A, Is.EqualTo((ushort)0), "A after SAD ZIN SHR 37");
            Assert.That(regs.currentRegisters.D, Is.EqualTo((ushort)1), "D after SAD ZIN SHR 37 (bit 31 reaches bit 0)");
        }

        [Test]
        public void ShiftExampleLIN1()
        {

            // Shift the D register two places to the right. Feed value of M indicator eros into the left end during the shifting. Bits 15 and 14 in the D register will become "M".


            uint address = o2ui("0600");
            ushort bits = 1;
            ClearMemoryAround(address, 10);


            TestOpCode(address, (ushort)Numeric.ParseIntValue("0157377"), "SHD", "SHD LIN SHR 1");

            regs.currentRegisters.STS.M = true; // During first shift, M will be inserted in bit 15. Since outgoing bit is 0, M will be set to false. (since test value sus 0x7766 or 0b0111_0111_0110_0110)
            regs.currentRegisters.D = test_value;
            regs.ExecuteFetchedInstruction();

            ushort expected_value = (ushort)(test_value >> bits | 1 << 15 & 0xFFFF);
            Assert.That(regs.currentRegisters.D, Is.EqualTo(expected_value), "Value after rotate operation");
            Assert.That(regs.currentRegisters.STS.M, Is.False, "M should be cleared after the operation");

            Assert.Pass();
        }

        [Test]
        public void ShiftExampleLIN2()
        {

            // Shift the D register two places to the right. Feed value of M indicator eros into the left end during the shifting. Bits 15 and 14 in the D register will become "M".


            uint address = o2ui("0600");
            ushort bits = 2;
            ClearMemoryAround(address, 10);


            TestOpCode(address, (ushort)Numeric.ParseIntValue("0157376"), "SHD", "SHD LIN SHR 2");

            regs.currentRegisters.STS.M = true; // During first shift, M will be inserted in bit 15. Since outgoing bit is 0, M will be set to false. Next shift will set 0 in 15 and M will be true (since test value sus 0x7766 or 0b0111_0111_0110_0110)
            regs.currentRegisters.D = test_value;
            regs.ExecuteFetchedInstruction();

            ushort expected_value = (ushort)(test_value >> bits | 1 << 14 & 0xFFFF);
            Assert.That(regs.currentRegisters.D, Is.EqualTo(expected_value), "Value after rotate operation");
            Assert.That(regs.currentRegisters.STS.M, Is.True, "M should be set after the operation");

            Assert.Pass();
        }


        #endregion Shift Instructions


        #region Register Operation Instruction (ROP)



        [Test]
        public void ROP_ND110_RADD_RINC()
        {
            // ND-06-029.1 EN, Page 48

            // RADD AD1 <dr> is equivalent to RINC <dr>, increment <dr> register by one
            // RADD AD1 DX


            uint address = o2ui("0600");
            ClearMemoryAround(address, 10);

            regs.currentRegisters.X = 1234;
            ushort expected_result = (ushort)(regs.currentRegisters.X + 1);
            TestOpCode(address, (ushort)Numeric.ParseIntValue("146407"), "RADD", "RINC DX"); // WAS "RADD AD1 DX"

            // Execute!!
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.X, Is.EqualTo(expected_result), "Value after RADD operation");


            regs.currentRegisters.X = 0x7FFF;
            expected_result = (ushort)(regs.currentRegisters.X + 1);
            TestOpCode(address, (ushort)Numeric.ParseIntValue("146407"), "RADD", "RINC DX"); // WAS "RADD AD1 DX"

            // Execute!!
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.X, Is.EqualTo(expected_result), "Value after RADD operation");


            Assert.Pass();
        }

        [Test]
        public void ROP_ND110_RADD_RDCR()
        {
            // ND-06-029.1 EN, Page 48

            // RADD CM1 <dr> is equivalent to RDCR <dr>, decrement <dr> register by one
            // RADD AD1 DX


            uint address = o2ui("0600");
            ClearMemoryAround(address, 10);

            regs.currentRegisters.STS.C = false;
            regs.currentRegisters.X = 1234;
            ushort expected_result = (ushort)(regs.currentRegisters.X - 1);
            TestOpCode(address, (ushort)Numeric.ParseIntValue("0146207"), "RADD", "RDCR DX"); // WAS "RADD CM1 DX"

            // Execute!!
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.X, Is.EqualTo(expected_result), "Value after RADD operation");


            // Test going negative
            regs.currentRegisters.X = 0;
            expected_result = (ushort)(regs.currentRegisters.X - 1);
            TestOpCode(address, (ushort)Numeric.ParseIntValue("0146207"), "RADD", "RDCR DX"); // WAS "RADD CM1 DX"

            // Execute!!
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.X, Is.EqualTo(expected_result), "Value after RADD operation #2");

            Assert.Pass();
        }

        [Test]
        public void ROP_ND110_RADD_RCLR()
        {
            // ND-06-029.1 EN, Page 48

            // RADD CLD 0 (Copy 0) <dr> is equivalent to RCLR <dr>, Register clear
            // RADD CLD DX


            uint address = o2ui("0600");
            ClearMemoryAround(address, 10);

            regs.currentRegisters.STS.C = false;
            regs.currentRegisters.X = 1234;
            ushort expected_result = 0;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("146107"), "RADD", "RCLR DX");

            // Execute!!
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.X, Is.EqualTo(expected_result), "Value after RADD operation");


            Assert.Pass();
        }

        [Test]
        public void ROP_ND110_RADD_CM1_CLD_AD1_SX_DB()
        {
            // ND-06-029.1 EN, Page 48

            // RADD CM1 CLD AD1 SX DB

            // (also = COPY CLD AD1 or RSUB CM1)            


            uint address = o2ui("0600");
            ClearMemoryAround(address, 10);

            regs.currentRegisters.X = 1234;
            regs.currentRegisters.B = 0xDEAD;
            ushort expected_result = (ushort)-regs.currentRegisters.X;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("146773"), "RADD", "COPY AD1 CM1 SX DB");

            // Execute!!
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.B, Is.EqualTo(expected_result), "Value after RADD operation");


            Assert.Pass();
        }


        [Test]
        public void ROP_ND110_RAND_SL_DX()
        {
            // ND-06-029.1 EN, Page 49

            // RAND SL DX

            // AND the contens of the L and X registers. Store the result in X register


            uint address = o2ui("0600");
            ClearMemoryAround(address, 10);

            regs.currentRegisters.X = 1234;
            regs.currentRegisters.L = 0xDEAD;

            ushort expected_result = (ushort)(regs.currentRegisters.X & regs.currentRegisters.L);


            TestOpCode(address, (ushort)Numeric.ParseIntValue("144447"), "RAND", "RAND SL DX");

            // Execute!!
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.X, Is.EqualTo(expected_result), "Value after RADD operation");


            Assert.Pass();
        }

        [Test]
        public void ROP_ND110_RAND_CM1_ST_DB()
        {
            // ND-06-029.1 EN, Page 49

            // RAND CM1 ST DB

            // AND the contens of the T and B registers, taking the 1's complement of the <sr> as the source operand


            uint address = o2ui("0600");
            ClearMemoryAround(address, 10);

            regs.currentRegisters.T = 1234;
            regs.currentRegisters.B = 0xDEAD;

            ushort ones = (ushort)~regs.currentRegisters.T;
            ushort expected_result = (ushort)(ones & regs.currentRegisters.L);


            TestOpCode(address, (ushort)Numeric.ParseIntValue("144663"), "RAND", "RAND CM1 ST DB");

            // Execute!!
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.X, Is.EqualTo(expected_result), "Value after RADD operation");


            Assert.Pass();
        }


        //TestOpCode(address, (ushort)Numeric.ParseIntValue("146107"), "RADD", "RADD CLD DX"); 
        [Test]
        public void ROP_Example1()
        {

            // Add the contents of the A and X registers with the result in the X register:
            // RADD SA DX


            uint address = o2ui("0600");
            ushort bits = 2;
            ClearMemoryAround(address, 10);

            regs.currentRegisters.A = 3234;
            regs.currentRegisters.X = 1234;

            ushort expected_result = (ushort)(regs.currentRegisters.A + regs.currentRegisters.X & 0xFFFF);

            TestOpCode(address, (ushort)Numeric.ParseIntValue("0146057"), "RADD", "RADD SA DX");

            // Execute!!
            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.X, Is.EqualTo(expected_result), "Value after RADD operation");

            Assert.Pass();
        }



        [Test]
        public void ROP_Example2()
        {

            // Complement (two�s complement) the A register:
            // COPY CM2 SA DA
            // CM2 => CM1 AD1  // Two�s complement


            uint address = o2ui("0600");
            ushort bits = 2;
            ClearMemoryAround(address, 10);


            //TestOpCode(address, (ushort)Numeric.ParseIntValue("0146755"), "RADD", "RADD CM1 CLD SA DA"); <= This is the correct decoding according to page 3-41 in the ND-100 user manual

            TestOpCode(address, (ushort)Numeric.ParseIntValue("0146755"), "RADD", "COPY AD1 CM1 SA DA"); // COPY instruction is an RADD, and the dissasembler has fixed it

            // Execute!!
            regs.ExecuteFetchedInstruction();


            Assert.Pass();
        }

        [Test]
        public void ROP_Example3()
        {

            // Subract the contents of the T register from the contents of the B register, with the result in the B register:
            // RSUB ST DB

            // NOTE: RADD AD1 CM1 is equal to RSUB


            uint address = o2ui("0600");
            ushort bits = 2;
            ClearMemoryAround(address, 10);

            regs.currentRegisters.STS.C = false;
            regs.currentRegisters.B = 3234;
            regs.currentRegisters.T = 1234;

            ushort expected_result = (ushort)(regs.currentRegisters.B - regs.currentRegisters.T);
            TestOpCode(address, (ushort)Numeric.ParseIntValue("0146663"), "RADD", "RSUB ST DB"); // RSUB instruction is an RADD, and the dissasembler has fixed it

            // Execute!!
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.B, Is.EqualTo(expected_result), "Value after RSUB operation");


            // Test going negative
            regs.currentRegisters.STS.C = false;
            regs.currentRegisters.B = 1;
            regs.currentRegisters.T = 0x400;

            expected_result = (ushort)(regs.currentRegisters.B - regs.currentRegisters.T);
            TestOpCode(address, (ushort)Numeric.ParseIntValue("0146663"), "RADD", "RSUB ST DB"); // RSUB instruction is an RADD, and the dissasembler has fixed it

            // Execute!!
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.B, Is.EqualTo(expected_result), "Value after RSUB operation");
            //Assert.That(regs.currentRegisters.STS.C, Is.EqualTo(true), "STS.C Value after RSUB operation"); // Todo: Research what Carry is expected to be


            Assert.Pass();
        }

        [Test]
        public void ROP_Example4()
        {

            // Increment the X register by one:

            // RINC DX

            // NOTE: RINC = RADD AD1 => Registerincrement


            uint address = o2ui("0600");
            ushort bits = 2;
            ClearMemoryAround(address, 10);

            regs.currentRegisters.X = 1234;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("0146407"), "RADD", "RINC DX"); //  RINC = RADD AD1

            // Execute!!
            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.X, Is.EqualTo(1234 + 1), "Value after RADD operation");

            Assert.Pass();
        }

        [Test]
        public void ROP_Example5()
        {

            // Decrement the L register by one. (One�s complement of zero equals �1 in two�s complement.):

            // RDCR DL

            // NOTE: RDCR = RADD CM1 <= Register decrement


            uint address = o2ui("0600");
            ushort bits = 2;
            ClearMemoryAround(address, 10);

            regs.currentRegisters.L = 1234;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("146204"), "RADD", "RDCR DL"); //  WAS "RADD CM1 DL"

            // Execute!!
            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.L, Is.EqualTo(1234 - 1), "Value after RDCR operation");

            Assert.Pass();
        }

        [Test]
        public void ROP_Example6()
        {

            //Clear the T register:
            // RCLR DT

            // NOTE: RCLR = COPY O Dn <=Register clear


            uint address = o2ui("0600");
            ushort bits = 2;
            ClearMemoryAround(address, 10);

            regs.currentRegisters.T = 1234;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("146106"), "RADD", "RCLR DT");

            // Execute!!
            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.T, Is.EqualTo(0), "Value after RCLR operation");

            Assert.Pass();
        }



        [Test]
        public void ROP_Example7()
        {

            // Set the X register equal to one:
            // COPY AD1 DX



            uint address = o2ui("0600");
            ushort bits = 2;
            ClearMemoryAround(address, 10);

            regs.currentRegisters.X = 1234;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("146507"), "RADD", "COPY AD1 DX");
            // Execute!!
            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.X, Is.EqualTo(1), "Value after COPY operation");

            Assert.Pass();
        }

        [Test]
        public void ROP_Example8()
        {

            // Set the B register equal to minus one:
            // RCLR CM1 DB
            // 



            uint address = o2ui("0600");
            ushort bits = 2;
            ClearMemoryAround(address, 10);

            regs.currentRegisters.B = 1234;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("146303"), "RADD", "COPY CM1 DB");
            // Execute!!
            regs.ExecuteFetchedInstruction();

            Assert.That((short)regs.currentRegisters.B, Is.EqualTo(-1), "Value after RCLR operation");

            Assert.Pass();
        }


        [Test]
        public void ROP_Example9()
        {

            // Copy the contents of the X register into the T register:
            // COPY SX DT
            // 



            uint address = o2ui("0600");
            ushort bits = 2;
            ClearMemoryAround(address, 10);

            regs.currentRegisters.X = 0xDEAD;
            regs.currentRegisters.T = 0xBEEF;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("146176"), "RADD", "COPY SX DT");

            // Execute!!
            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.X, Is.EqualTo(0xDEAD), "X Value after COPY operation");
            Assert.That(regs.currentRegisters.T, Is.EqualTo(regs.currentRegisters.X), "T Value after COPY operation");

            Assert.Pass();
        }

        [Test]
        public void ROP_Example10()
        {

            // Exchange the contents of the A and D registers:
            //
            // SWAP SA DD



            uint address = o2ui("0600");
            ushort bits = 2;
            ClearMemoryAround(address, 10);

            regs.currentRegisters.A = 0xDEAD;
            regs.currentRegisters.D = 0xBEEF;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("144051"), "SWAP", "SWAP SA DD");

            // Execute!!
            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.A, Is.EqualTo(0xBEEF), "A Value after COPY operation");
            Assert.That(regs.currentRegisters.D, Is.EqualTo(0xDEAD), "D Value after COPY operation");

            Assert.Pass();
        }


        [Test]
        public void ROP_Example11()
        {

            // Form logical AND between the contents of the L and X registers with the resuit in the X register:
            //
            // RAND SL DX



            uint address = o2ui("0600");
            ushort bits = 2;
            ClearMemoryAround(address, 10);

            regs.currentRegisters.L = 0xDEAD;
            regs.currentRegisters.X = 0xBEEF;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("144447"), "RAND", "RAND SL DX");

            // Execute!!
            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.L, Is.EqualTo(0xDEAD), "L Value after RAND operation"); // Should not change
            Assert.That(regs.currentRegisters.X, Is.EqualTo(0xDEAD & 0xBEEF), "A Value after RAND operation");

            Assert.Pass();
        }


        [Test]
        public void ROP_Example12()
        {

            // Copy the contents of the A register into the X register and clear the A register (the CLD code causes a destination register of zero to be swapped):
            //
            // SWAP CLD SA DX



            uint address = o2ui("0600");
            ushort bits = 2;
            ClearMemoryAround(address, 10);

            regs.currentRegisters.A = 0xDEAD;
            regs.currentRegisters.X = 0xBEEF;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("144157"), "SWAP", "SWAP CLD SA DX");

            // Execute!!
            regs.ExecuteFetchedInstruction();


            Assert.That(regs.currentRegisters.A, Is.EqualTo(0), "A Value after SWAP operation");
            Assert.That(regs.currentRegisters.X, Is.EqualTo(0xDEAD), "X Value after SWAP operation");

            Assert.Pass();
        }


        [Test]
        public void ROP_Example13()
        {

            // Form the two�s complement of the 32 bit double word in A and D:
            //
            // COPY CM2 SD DD    (opcode 146711)
            // COPY CM1 ADC SA DA (opcode 147355)

            // NOTE: CM2 = CM1 AD1 <= Two�s complement



            uint address = o2ui("0600");
            ushort bits = 2;
            ClearMemoryAround(address, 10);

            regs.currentRegisters.A = 0xDEAD;
            regs.currentRegisters.D = 0xBEEF;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("146711"), "RADD", "COPY AD1 CM1 SD DD");

            // Execute!!
            regs.ExecuteFetchedInstruction();



            TestOpCode(address + 1, (ushort)Numeric.ParseIntValue("147355"), "RADD", "COPY ADC CM1 SA DA");


            //Assert.That(regs.currentRegisters.A, Is.EqualTo(???), "A Value after COPY operation"); 
            //Assert.That(regs.currentRegisters.X, Is.EqualTo(???), "D Value after COPY operation");

            Assert.Pass();
        }

        [Test]
        public void ROP_Example14()
        {

            // Add together the two double word length numbers N1 and N2 with the result in the A and D registers:
            //
            // LDD N1
            // SWAP SA DD
            // ADD N2 + 1
            // SWAP SA DD
            // RADD ADC DA
            // ADD N2

            // 023500
            // 144051
            // 057501
            // 144051
            // 147005
            // 057500


            uint address = o2ui("0600");
            ushort bits = 2;
            ClearMemoryAround(address, 10);

            regs.currentRegisters.A = 0xDEAD;
            regs.currentRegisters.D = 0xBEEF;

            // TestOpCode(address, (ushort)Numeric.ParseIntValue("023500"), "LDD", "LDD N1"); // TODO: Find out why the opcode for "LDD N1" is now a "STD"
            TestOpCode(address + 1, (ushort)Numeric.ParseIntValue("144051"), "SWAP", "SWAP SA DD");
            //TestOpCode(address + 2, (ushort)Numeric.ParseIntValue("057502"), "ADD", "ADD ND+2"); // // TODO: Find out why the opcode for "ADD ND+2" is now a "LDX"
            TestOpCode(address + 3, (ushort)Numeric.ParseIntValue("144051"), "SWAP", "SWAP SA DD");
            TestOpCode(address + 4, (ushort)Numeric.ParseIntValue("147005"), "RADD", "RADD ADC DA");
            //TestOpCode(address + 5, (ushort)Numeric.ParseIntValue("057500"), "ADD", "ADD N2"); // TODO: Find out why the opcode for "ADD N2" is now "LDX"...


            //Assert.That(regs.currentRegisters.A, Is.EqualTo(???), "A Value after COPY operation"); 
            //Assert.That(regs.currentRegisters.X, Is.EqualTo(???), "D Value after COPY operation");

            Assert.Pass();
        }


        [Test]
        public void ROP_RADD_FOUR_TEST_RSUB()
        {

            // FOUR-TEST -
            //
            // STS registers =  ptkzqoCm 
            //
            // 001657     146665                      RSUB ST DA                     [EA:001657 ][A:177777  D:000000  T:000377  L:000000  X:002264  B:000021 ]
            // 001660     131513                      JAF 113                        [EA:001773 ][A:177400  D:000000  T:000377  L:000000  X:002264  B:000021 ]
            // A SHOULD BE 0, not 177400 (or 0xFF00)


            uint address = o2ui("0600");

            ushort expected_result = o2us("177400");   // = 0; TODO: Research on a REAL ND-100. The code in the FOUR-TEST must be buggy as JAF jumps if A contains anything. At this point it should be 0. Very oddd

            ClearMemoryAround(address, 10);

            regs.currentRegisters.STS.C = true;
            regs.currentRegisters.A = o2us("177777");
            regs.currentRegisters.D = o2us("000000");
            regs.currentRegisters.T = o2us("000377");
            regs.currentRegisters.X = o2us("002264");
            regs.currentRegisters.X = o2us("000021");

            TestOpCode(address, (ushort)Numeric.ParseIntValue("146665"), "RADD", "RSUB ST DA");

            // Execute!!
            regs.ExecuteFetchedInstruction();


            Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_result), "Value after 'RSUB ST DA' operation");

            Assert.Pass();
        }

        [Test]
        public void ROP_Test_COPY()
        {

            // Exit is really COPY SL DP



            uint address = o2ui("0600");
            ushort bits = 2;
            ClearMemoryAround(address, 10);



            //TestOpCode(address, (ushort)Numeric.ParseIntValue("0146755"), "RADD", "RADD CM1 CLD SA DA"); <= This is the correct decoding according to page 3-41 in the ND-100 user manual

            TestOpCode(address, (ushort)Numeric.ParseIntValue("146155"), "RADD", "COPY SA DA"); // EXIT instruction is an RADD, and the dissasembler has fixed it

            Assert.Pass();
        }



        [Test]
        public void ROP_Test_SUB()
        {

            // Exit is really COPY SL DP



            uint address = o2ui("0600");
            ushort bits = 2;
            ClearMemoryAround(address, 10);

            TestOpCode(address, (ushort)Numeric.ParseIntValue("146655"), "RADD", "RSUB SA DA"); // RADD AD1 CM1 is equal to RSUB

            Assert.Pass();
        }

        [Test]
        public void ROP_Test_EXIT()
        {

            // Exit is really COPY SL DP



            uint address = o2ui("0600");
            ushort bits = 2;
            ClearMemoryAround(address, 10);



            //TestOpCode(address, (ushort)Numeric.ParseIntValue("0146755"), "RADD", "RADD CM1 CLD SA DA"); <= This is the correct decoding according to page 3-41 in the ND-100 user manual

            TestOpCode(address, (ushort)Numeric.ParseIntValue("146142"), "RADD", "EXIT"); // EXIT instruction is an RADD, and the dissasembler has fixed it

            Assert.Pass();
        }
        #endregion Register Operation Instruction (ROP)

        #region Register Operation Instruction (ROP) - EXTENDED
        [Test]
        public void ROP_Test_RMPY()
        {

            // RMPY SA DX



            uint address = o2ui("0600");
            ushort bits = 2;
            ClearMemoryAround(address, 10);

            regs.currentRegisters.A = 32;
            regs.currentRegisters.X = 44;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("141257"), "RMPY", "RMPY SA DX");

            //Assert.That(regs.currentRegisters.A, Is.EqualTo(0), "A Value after RMPY operation");  // MSB
            //Assert.That(regs.currentRegisters.D, Is.EqualTo(1408), "D Value after RMPY operation");  // LSB


            //
            Assert.Pass();
        }

        /*

      ND-06029-1EN page 52 (PDF page 65)

       Before division:        After division:

      |    AD  | <sr>|        |    A   |   D   |  Z  |
      +--------+-----+        +--------+-------+-----+
      |     22 | 4   |        |   5    |    2  |  0  |   
      |    -22 | 4   |        |  -5    |   -2  |  0  |
      | 378452 | -16 |        | -23653 |    4  |  0  |
      |  32767 |  1  |        |  32767 |    0  |  0  |
      |  32768 |  1  |        |  -     |    -  |  1  |  <= Ingen andre flag blir satt??
      |  65535 |  2  |        | 32767  |    1  |  0  |

      Divide by zero git Z=1, A og D uendret.
      If division causes overflow, the error flag (Z) is set

      */
        [Test]
        public void ROP_Test_RDIV()
        {
            // RDIV SB (141630)

            short sA = 0;
            short sD = 0;
            short sB = 0;

            #region AD = 22, SR = 4 => A=5,D=2, Z=0

            uint address = o2ui("0600");

            setAD(22);

            regs.currentRegisters.B = 4;


            TestOpCode(address, (ushort)Numeric.ParseIntValue("141630"), "RDIV", "RDIV SB");
            regs.ExecuteFetchedInstruction();

            sA = (short)regs.currentRegisters.A;
            sD = (short)regs.currentRegisters.D;

            Assert.That(sA, Is.EqualTo(5), "A Value after RDIV operation");  // MSB
            Assert.That(sD, Is.EqualTo(2), "D Value after RDIV operation");  // LSB

            Assert.That(regs.currentRegisters.STS.Z, Is.EqualTo(false), "STS.Z Value after RDIV operation");

            #endregion AD = 22, SR = 4 => A=5,D=2, Z=0

            #region AD = -22, SR = 4 => A=-5,D=-2, Z=0

            address = o2ui("0600");

            setAD(-22);

            regs.currentRegisters.B = 4;


            TestOpCode(address, (ushort)Numeric.ParseIntValue("141630"), "RDIV", "RDIV SB");
            regs.ExecuteFetchedInstruction();

            sA = (short)regs.currentRegisters.A;
            sD = (short)regs.currentRegisters.D;

            Assert.That(sA, Is.EqualTo(-5), "A Value after RDIV operation");  // MSB
            Assert.That(sD, Is.EqualTo(-2), "D Value after RDIV operation");  // LSB
            Assert.That(regs.currentRegisters.STS.Z, Is.EqualTo(false), "STS.Z Value after RDIV operation");

            #endregion AD = -22, SR = 4 => A=-5,D=-2, Z=0

            #region AD = 378452, SR = -16 => A=-23653,D=4, Z=0

            address = o2ui("0600");

            setAD(378452);

            sB = -16;
            regs.currentRegisters.B = (ushort)sB;


            TestOpCode(address, (ushort)Numeric.ParseIntValue("141630"), "RDIV", "RDIV SB");
            regs.ExecuteFetchedInstruction();

            sA = (short)regs.currentRegisters.A;
            sD = (short)regs.currentRegisters.D;

            Assert.That(sA, Is.EqualTo(-23653), "A Value after RDIV operation");  // MSB
            Assert.That(sD, Is.EqualTo(4), "D Value after RDIV operation");  // LSB
            Assert.That(regs.currentRegisters.STS.Z, Is.EqualTo(false), "STS.Z Value after RDIV operation");

            #endregion

            #region AD = 32767, SR = 1 => A=32767,D=0, Z=0

            address = o2ui("0600");

            setAD(32767);

            sB = 1;
            regs.currentRegisters.B = (ushort)sB;


            TestOpCode(address, (ushort)Numeric.ParseIntValue("141630"), "RDIV", "RDIV SB");
            regs.ExecuteFetchedInstruction();

            sA = (short)regs.currentRegisters.A;
            sD = (short)regs.currentRegisters.D;

            Assert.That(sA, Is.EqualTo(32767), "A Value after RDIV operation");  // MSB
            Assert.That(sD, Is.EqualTo(0), "D Value after RDIV operation");  // LSB
            Assert.That(regs.currentRegisters.STS.Z, Is.EqualTo(false), "STS.Z Value after RDIV operation");

            #endregion

            #region AD = 32768, SR = 1 => A=32767,D=0, Z=0

            address = o2ui("0600");

            setAD(32768);

            sB = 1;
            regs.currentRegisters.B = (ushort)sB;


            TestOpCode(address, (ushort)Numeric.ParseIntValue("141630"), "RDIV", "RDIV SB");
            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.STS.Z, Is.EqualTo(true), "STS.Z Value after RDIV operation");

            #endregion

            /////////////////////////////////////            
            /// Clear Z
            regs.currentRegisters.STS.Z = false;
            /////////////////////////////////////

            #region AD = 65535, SR = 2 => A=32767,D=0, Z=0

            address = o2ui("0600");

            setAD(65535);

            sB = 2;
            regs.currentRegisters.B = (ushort)sB;


            TestOpCode(address, (ushort)Numeric.ParseIntValue("141630"), "RDIV", "RDIV SB");
            regs.ExecuteFetchedInstruction();

            sA = (short)regs.currentRegisters.A;
            sD = (short)regs.currentRegisters.D;

            Assert.That(sA, Is.EqualTo(32767), "A Value after RDIV operation");  // MSB
            Assert.That(sD, Is.EqualTo(1), "D Value after RDIV operation");  // LSB
            Assert.That(regs.currentRegisters.STS.Z, Is.EqualTo(false), "STS.Z Value after RDIV operation");

            #endregion

            Assert.Pass();

        }


        void setAD(int AD)
        {
            regs.currentRegisters.A = (ushort)((AD >> 16) & 0xFFFF);
            regs.currentRegisters.D = (ushort)(AD & 0xFFFF);
        }


        [Test]
        public void ROP_Test_EXR()
        {

            // EXR SB (140630)



            uint address = o2ui("0600");
            ushort bits = 2;
            ClearMemoryAround(address, 10);

            //regs.currentRegisters.B = // find a cool opcode

            TestOpCode(address, (ushort)Numeric.ParseIntValue("140630"), "EXR", "EXR SB");

            //Assert.That(regs.currentRegisters.??, Is.EqualTo(??), "A Value after RMPY operation");  

            Assert.Pass();
        }


        [Test]
        public void ROP_Test_MIX3()
        {

            // Multiply index by 3
            //
            // The X register is set equal to the contents of the A register minus one multiplied by three,
            // MIX3



            uint address = o2ui("0600");
            ushort bits = 2;
            ClearMemoryAround(address, 10);

            regs.currentRegisters.A = 5;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("143200"), "MIX3", "MIX3");

            //Assert.That(regs.currentRegisters.X, Is.EqualTo((regs.currentRegisters.A-1)*3), "X Value after MIX3 operation");  

            Assert.Pass();
        }

        #endregion Register Operation Instruction (ROP) - EXTENDED


        #region SKIP instructions


        // Comparing a register with zero

        [Test]
        public void SKP_Test_DL_UEQ_O()
        {

            // Test SKIP instruction

            // SKP IF DL UEQ 0 <= Skip if L != 0

            uint address = o2ui("0600");
            ClearMemoryAround(address, 10);

            regs.currentRegisters.L = 1;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("142004"), "SKP", "SKP IF DL UEQ 0");
            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 1), "PC Value after SKP operation (should be +1)");

            Assert.Pass();
        }



        [Test]
        public void SKP_Test_DX_GEQ_SB()
        {

            // Test SKIP instruction

            // SKP IF DX GEQ SB <= Skip if X >=B 

            uint address = o2ui("0600");
            ClearMemoryAround(address, 10);

            regs.currentRegisters.X = 15;
            regs.currentRegisters.B = 10;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("140437"), "SKP", "SKP IF DX GEQ SB");
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 1), "PC Value after SKP operation (should be +1)");


            ///////////////////////////////////
            // NEGATIVE TEST
            ///////////////////////////////////            
            ClearMemoryAround(address, 10);

            regs.currentRegisters.X = 5;
            regs.currentRegisters.B = 10;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("140437"), "SKP", "SKP IF DX GEQ SB");
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address), "PC Value after SKP operation (should be +1)");



            Assert.Pass();
        }

        // Comparing the arithmetic value of the contents of two registers:

        [Test]
        public void SKP_Test_DX_GRE_SB()
        {

            // Test SKIP instruction
            // SKP IF DX GRE SB <= Skip if X register >= B (*denotes overflow is taken care of)

            regs.currentRegisters.A = 0;
            regs.currentRegisters.D = 0;
            regs.currentRegisters.X = 2;
            regs.currentRegisters.B = 1;

            uint address = o2ui("0600");
            ClearMemoryAround(address, 10);



            TestOpCode(address, (ushort)Numeric.ParseIntValue("141037"), "SKP", "SKP IF DX GRE SB");
            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 1), "PC Value after SKP operation (should be +1)");

            Assert.That(regs.currentRegisters.A, Is.EqualTo(0), "A should be 0");
            Assert.That(regs.currentRegisters.D, Is.EqualTo(0), "D should be 0");

            Assert.Pass();
        }

        // Comparing two magnitude numbers:
        // The magnitude tests are especially useful when comparing the relationship between memory addresses which are represented as magnitude numbers in a computer with more than 32K memory.

        [Test]
        public void SKP_Test_DL_MGRE_ST()
        {

            // Test SKIP instruction (Magnitude greater or equal to)
            // SKP IF DL MGRE ST  <= Skip if L register >= T register 


            uint address = o2ui("0600");


            regs.currentRegisters.L = 3; //2 which is equal to T also works
            regs.currentRegisters.T = 2;


            ClearMemoryAround(address, 10);


            TestOpCode(address, (ushort)Numeric.ParseIntValue("141464"), "SKP", "SKP IF DL MGRE ST");
            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 1), "PC Value after SKP operation (should be +1)");

            Assert.Pass();
        }
        #endregion



        #region Argument Instructions
        [Test]
        public void Argument_Test_SAA()
        {

            // Test Argument instruction

            // Set argument to A register

            // 
            // The contents of the A register will be 177 640 after the execution of this instruction.
            // Bits 8-15 becomes one because of the sign extension:
            //
            // SAA -140 (170640)
            //
            // In an add argument instruction the carry and overflow indicators are set according to the same rules as apply for the ADD instruction.



            uint address = o2ui("0600");
            ClearMemoryAround(address, 10);


            TestOpCode(address, (ushort)Numeric.ParseIntValue("170640"), "SAA", "SAA -140");
            regs.ExecuteFetchedInstruction();

            short short_A = (short)regs.currentRegisters.A;
            ushort ushortA = 0xFFA0;
            short expected_A = (short)ushortA;
            Assert.That(short_A, Is.EqualTo(expected_A), "A Value after Argument operation");   // 0xFFA0 = o177 640

            Assert.Pass();
        }

        [Test]
        public void Argument_Test_AAA()
        {

            // Test Argument instruction

            // Add argument to A register
            // AAA 5 (172405)


            uint address = o2ui("0600");
            ClearMemoryAround(address, 10);

            #region Fixed arguments

            regs.currentRegisters.A = 1234;
            short result = 1234 + 5;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("172405"), "AAA", "AAA 5");
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.A, Is.EqualTo(result), "A Value after Argument operation");


            regs.currentRegisters.A = 3456;
            result = (short)(regs.currentRegisters.A - 5);
            TestOpCode(address, (ushort)Numeric.ParseIntValue("172773"), "AAA", "AAA -5");
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.A, Is.EqualTo(result), "A Value after Argument operation");



            regs.currentRegisters.A = 7654;
            result = (short)(regs.currentRegisters.A - 120); //120d = 170o
            TestOpCode(address, (ushort)Numeric.ParseIntValue("172610"), "AAA", "AAA -170");
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.A, Is.EqualTo(result), "A Value after Argument operation");



            regs.currentRegisters.A = 0;
            result = (short)(regs.currentRegisters.A - 120); //120d = 170o            

            TestOpCode(address, (ushort)Numeric.ParseIntValue("172610"), "AAA", "AAA -170");
            regs.ExecuteFetchedInstruction();


            Assert.That((short)regs.currentRegisters.A, Is.EqualTo(result), "A Value after Argument operation");
            #endregion Fixed arguments


            short j = 32767;
            for (short i = 0; i < 256; i++)
            {
                ushort opcode = o2us("172400"); // AAA

                opcode = (ushort)(opcode | (ushort)i);



                regs.currentRegisters.A = (ushort)j;


                result = (short)(j + (sbyte)i);


                // Execute
                TestOpCode(address, opcode, "AAA", null);
                regs.ExecuteFetchedInstruction();

                // Validate
                short short_A = (short)regs.currentRegisters.A;
                Assert.That(short_A, Is.EqualTo(result), $"A Value after Argument operation, I={i}");

            }


            Assert.Pass();
        }


        [Test]
        public void Argument_Test_SAX()
        {

            // Test Argument instruction

            // Set argument to X register
            // SAX 123 (171523)


            uint address = o2ui("0600");
            ClearMemoryAround(address, 10);

            regs.currentRegisters.X = 0xDEAD;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("171523"), "SAX", "SAX 123");
            regs.ExecuteFetchedInstruction();


            Assert.That(regs.currentRegisters.X, Is.EqualTo(0x53), "X Value after Argument operation");    // ox53 == oct 123

            Assert.Pass();
        }


        [Test]
        public void Argument_Test_AAX()
        {

            // Test Argument instruction

            // Add argument to X register
            // AAX -25 (173753)


            uint address = o2ui("0600");
            ClearMemoryAround(address, 10);

            regs.currentRegisters.X = 1234;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("173753"), "AAX", "AAX -25");
            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.X, Is.EqualTo(1213), "X Value after Argument operation");   // 1213 = 1234 -o25

            Assert.Pass();
        }

        [Test]
        public void Argument_Test_SAT()
        {

            // Test Argument instruction

            // Set argument to T register
            // SAT -25 (171353)


            uint address = o2ui("0600");
            ClearMemoryAround(address, 10);

            regs.currentRegisters.A = 1234;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("171127"), "SAT", "SAT 127");
            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.T, Is.EqualTo(0x57), "T Value after Argument operation");   // oct 127 = 0x57

            Assert.Pass();
        }

        [Test]
        public void Argument_Test_AAT()
        {

            // Test Argument instruction

            // Add argument to T register
            // AAT 120 (173120)


            uint address = o2ui("0600");
            ClearMemoryAround(address, 10);

            regs.currentRegisters.T = 1234;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("173120"), "AAT", "AAT 120"); // d80
            regs.ExecuteFetchedInstruction();


            Assert.That(regs.currentRegisters.T, Is.EqualTo(1234 + 80), "T Value after Argument operation");

            Assert.Pass();
        }


        [Test]
        public void Argument_Test_SAB()
        {

            // Test Argument instruction

            // Set argument to B register
            // SAB 121 (170121)


            uint address = o2ui("0600");
            ClearMemoryAround(address, 10);

            regs.currentRegisters.B = 1234;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("170121"), "SAB", "SAB 121"); // d81
            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.B, Is.EqualTo(81), "B Value after Argument operation");

            Assert.Pass();
        }


        [Test]
        public void Argument_Test_SAB_neg_26()
        {

            // Test Argument instruction

            // Set argument to B register
            // SAB 121 (170121)


            uint address = o2ui("0600");
            ClearMemoryAround(address, 10);

            regs.currentRegisters.B = 1234;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("170352"), "SAB", "SAB -26");
            regs.ExecuteFetchedInstruction();

            ushort expected = o2us("177752");

            short expected_B = (short)expected;
            short short_B = (short)regs.currentRegisters.B;
            Assert.That(short_B, Is.EqualTo(expected_B), "B Value after Argument operation");

            Assert.Pass();
        }


        [Test]
        public void Argument_Test_AAB()
        {

            // Test Argument instruction

            // Add argument to B register
            // AAB 120 (172120)


            uint address = o2ui("0600");
            ClearMemoryAround(address, 10);

            regs.currentRegisters.B = 1234;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("172120"), "AAB", "AAB 120"); // d80
            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.B, Is.EqualTo(1234 + 80), "B Value after Argument operation");

            Assert.Pass();
        }
        #endregion Argument Instructions
        #region BOP Instructions
        // Test Operation Instructions


        // BIT SKIP INSTRUCTIONS
        // Four sub-instructions are available to test the setting of the specified bit.

        [Test]
        public void BOP_Test_BSKP_AllStatusRegisters()
        {
            uint address = o2ui("0600");

            // Test dissasm of all STATUS REGISTER values (dr=0), no testing of actual functionality


            TestOpCode(address, (ushort)Numeric.ParseIntValue("175000"), "BSKP ZRO", "BSKP ZRO SSPTM");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175010"), "BSKP ZRO", "BSKP ZRO SSTG");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175020"), "BSKP ZRO", "BSKP ZRO SSK");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175030"), "BSKP ZRO", "BSKP ZRO SSZ");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175040"), "BSKP ZRO", "BSKP ZRO SSQ");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175050"), "BSKP ZRO", "BSKP ZRO SSO");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175060"), "BSKP ZRO", "BSKP ZRO SSC");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175070"), "BSKP ZRO", "BSKP ZRO SSM");



            Assert.Pass();
        }


        [Test]
        public void BOP_Test_BSKP_ZERO()
        {

            // Skip next instruction if the carry indicator is clear.
            // BSKP ZRO SSC (175060)


            uint address = o2ui("0600");

            ClearMemoryAround(address, 10);


            // This one will NOT SKIP
            regs.currentRegisters.STS.C = true;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175060"), "BSKP ZRO", "BSKP ZRO SSC");
            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.P, Is.EqualTo(address), "P Value after Argument operation 1");


            // This one will SKIP
            regs.currentRegisters.STS.C = false;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175060"), "BSKP ZRO", "BSKP ZRO SSC");
            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 1), "P Value after Argument operation 2");

            Assert.Pass();
        }

        [Test]
        public void BOP_Test_BSKP_ONE()
        {

            // Skip next instruction if the carry indicator is set.
            // BSKP ONE SSC (175260)

            uint address = o2ui("0600");
            ClearMemoryAround(address, 10);

            regs.currentRegisters.STS.C = false;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("175260"), "BSKP ONE", "BSKP ONE SSC");
            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.P, Is.EqualTo(address), "P Value after BOP operation");

            Assert.Pass();
        }


        [Test]
        public void BOP_Test_Example3()
        {
            // Page 3-55, chapter 3.2.2.6.3
            // Complement the sign bit in the T register (complement a floating point number).
            // BSET BCM 170 DT

            uint address = o2ui("0600");
            ClearMemoryAround(address, 10);

            regs.currentRegisters.T = 0x1234;
            ushort expected = (ushort)(regs.currentRegisters.T | 0x8000);

            TestOpCode(address, (ushort)Numeric.ParseIntValue("174576"), "BSET BCM", "BSET BCM 170 DT");
            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.T, Is.EqualTo(expected), "T Value after BOP operation");

            Assert.Pass();
        }

        [Test]
        public void BOP_Test_Example4()
        {
            // Page 3-55, chapter 3.2.2.6.3
            // Set bit 6 in the X register to one.
            // BSET ONE 60 DX

            uint address = o2ui("0600");
            ClearMemoryAround(address, 10);

            regs.currentRegisters.X = 0xBEAF;
            ushort expected = (ushort)(regs.currentRegisters.X | 1 << 6);

            TestOpCode(address, (ushort)Numeric.ParseIntValue("174267"), "BSET ONE", "BSET ONE 60 DX");
            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.X, Is.EqualTo(expected), "X Value after BOP operation");

            Assert.Pass();
        }


        [Test]
        public void BOP_Test_Example5()
        {
            // Page 3-55, chapter 3.2.2.6.3
            // Copy A register bit 14 into X register bit 13.

            // BLDA 160 DA % K <- A bit 14
            // BSET BAC 150 DX % X bit 13 <� K

            uint address = o2ui("0600");
            ClearMemoryAround(address, 10);

            regs.currentRegisters.A = 1 << 14;
            regs.currentRegisters.X = 0;
            regs.currentRegisters.STS.K = false;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("176765"), "BLDA", "BLDA 160 DA");
            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.STS.K, Is.EqualTo((regs.currentRegisters.A & 1 << 14) != 0), "STS.K Value after BOP operation 1");

            TestOpCode(address + 1, (ushort)Numeric.ParseIntValue("174757"), "BSET BAC", "BSET BAC 150 DX");
            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.X, Is.EqualTo(1 << 13), "X Value after BOP operation 2");

            Assert.Pass();
        }

        #endregion BOP Instructions


        #region System Control Instruction
        [Test]
        public void System_Monitor_Call()
        {
            uint address = o2ui("0600");

            // Test different Monitor "number" values
            // no testing of actual functionality


            TestOpCode(address, (ushort)Numeric.ParseIntValue("153010"), "MON", "MON 10");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("153127"), "MON", "MON 127");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("153377"), "MON", "MON 377");


            Assert.Pass();
        }

        #endregion System Control Instruction


        #region Register Block Instructions

        [Test]
        public void RegisterBlockInstruction_SRB()
        {
            uint address = o2ui("0600");

            // Let the contents of the X register be 042562, then the instruction
            // SRB 140
            // stores the contents of the register block on program level 12 into the memory addresses 042562, 042563, ..., 042571.


            uint save_addr = o2ui("042562"); ;
            regs.currentRegisters.X = (ushort)save_addr;


            regs.generalRegisters[12].X = 0xBEEF;
            regs.generalRegisters[12].B = 0xDEAD;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("152542"), "SRB", "SRB 140");
            regs.ExecuteFetchedInstruction();

            var x = cpu.ReadVirtualMemory(save_addr + 1, CpuND100.PageTable.StandardPageTable);
            Assert.That(x, Is.EqualTo(regs.generalRegisters[12].X), "saved X Value after SRB operation");

            var b = cpu.ReadVirtualMemory(save_addr + 7, CpuND100.PageTable.StandardPageTable);
            Assert.That(b, Is.EqualTo(regs.generalRegisters[12].B), "saved B Value after SRB operation");

            Assert.Pass();
        }

        [Test]
        public void RegisterBlockInstruction_LRB()
        {
            uint address = o2ui("0600");

            // Let the contents of the X register be 042562, then the instruction
            // LRB 140
            // loads the contents to the register block from program level 12 into the memory addresses 042562, 042563, ..., 042571.


            uint save_addr = o2ui("042562"); ;

            regs.currentRegisters.X = (ushort)save_addr;
            ushort x = 0xBEAF;
            ushort b = 0xDEED;

            cpu.WriteVirtualMemory(save_addr + 1, x, CpuND100.PageTable.StandardPageTable);
            cpu.WriteVirtualMemory(save_addr + 7, b, CpuND100.PageTable.StandardPageTable);

            regs.generalRegisters[12].X = 0;
            regs.generalRegisters[12].B = 0;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("152740"), "LRB", "LRB 140");

            regs.ExecuteFetchedInstruction();

            Assert.That(regs.generalRegisters[12].X, Is.EqualTo(x), "register X Value after LBR operation");
            Assert.That(regs.generalRegisters[12].B, Is.EqualTo(b), "register B Value after LBR operation");

            Assert.Pass();
        }

        #endregion Register Block Instructions

        #region Inter-Level Register Instructions

        [Test]
        public void RegisterInstruction_IRR()
        {
            uint address = o2ui("0600");

            // The instruction
            //
            //      IRR 160 DP
            //
            // will copy the contents of the program counter on program level 14 into the A register on the current program level.



            regs.generalRegisters[14].P = 0xDEAD;
            regs.currentRegisters.A = 0x00;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("153762"), "IRR", "IRR 160 DP");

            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.A, Is.EqualTo(0xDEAD), "A Value after IRR operation");

            Assert.Pass();
        }

        [Test]
        public void RegisterInstruction_IRR_30_DT()
        {
            uint address = o2ui("0600");

            // The instruction
            //
            //      IRR 30 DT
            //
            // will copy the contents of the T register on level 3 into the A register on the current program level.



            regs.generalRegisters[3].T = 0xDEAD;
            regs.currentRegisters.A = 0x00;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("153636"), "IRR", "IRR 30 DT");

            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.A, Is.EqualTo(0xDEAD), "A Value after IRR operation");

            Assert.Pass();
        }


        [Test]
        public void RegisterInstruction_IRR_10_DP()
        {
            uint address = o2ui("0600");

            // The instruction
            //
            //      IRR 10 DP
            //
            // will copy the contents of the program counter (P) on program level 1 into the A register on the current program level.



            regs.generalRegisters[1].P = 0xDEAD;
            regs.currentRegisters.A = 0x00;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("153612"), "IRR", "IRR 10 DP");

            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.A, Is.EqualTo(0xDEAD), "A Value after IRR operation");

            Assert.Pass();
        }



        [Test]
        public void RegisterInstruction_IRW()
        {
            uint address = o2ui("0600");

            // The instruction
            //
            //      IRW 110
            //
            // will copy the bits 0-7 of the A register on the current program level into the status register on program level 9.


            regs.currentRegisters.A = 0x7f58;
            regs.generalRegisters[9].STS.WriteBits(0); // clear STS bits on level 9            


            TestOpCode(address, (ushort)Numeric.ParseIntValue("153510"), "IRW", "IRW 110");
            regs.ExecuteFetchedInstruction();
            byte sts = regs.generalRegisters[9].STS.ReadBits();
            Assert.That(sts, Is.EqualTo(0x58), "STS value (on level 9) after IRW operation");

            Assert.Pass();
        }

        #endregion Inter-Level Register Instructions

        #region IO Instructions

        [Test]
        public void IOInstruction_IOX()
        {
            uint address = o2ui("0600");

            // Test disssasm of IOX opcodes


            // Read IO memory 010 to Regs A
            // (Port 020 here, not 010: on this repository's bus the clock card that every ND-100
            // has answers at 010 to 013, before the test's own device; 020 has no card.)
            TestOpCode(address, (ushort)Numeric.ParseIntValue("164020"), "IOX", "IOX 20");

            IOMEM[(ushort)Numeric.ParseIntValue("020")] = test_value;
            regs.currentRegisters.A = 0x00;

            regs.ExecuteFetchedInstruction();

            Assert.That(test_value, Is.EqualTo(regs.currentRegisters.A), "A Value after IOX operation");

            // Write A to IOmemory 0177

            IOMEM[(ushort)Numeric.ParseIntValue("0177")] = 0xDEAD;
            regs.currentRegisters.A = test_value; ;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("164177"), "IOX", "IOX 177");
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.A, Is.EqualTo(IOMEM[(ushort)Numeric.ParseIntValue("0177")]), "IO Memory Value after IOX operation");

            Assert.Pass();
        }

        [Test]
        public void IOInstruction_IOXT()
        {
            uint address = o2ui("0600");

            TestOpCode(address, (ushort)Numeric.ParseIntValue("150415"), "IOXT", "IOXT");

            regs.currentRegisters.T = 0x120; // Read adress
            regs.currentRegisters.A = 0x00;
            IOMEM[0x120] = 0xDEAD;
            IOMEM[0x121] = 0xBEEF;
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.A, Is.EqualTo(0xDEAD), "A Value after IOX operation");

            Assert.Pass();
        }
        #endregion IO Instructions

        #region Physical Memory Read/write
        [Test]
        public void PhysicalMemory_LDATX()
        {
            uint address = o2ui("0600");

            TestOpCode(address, (ushort)Numeric.ParseIntValue("143320"), "LDATX", "LDATX 2");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("143331"), "LDXTX", "LDXTX 3");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("143342"), "LDDTX", "LDDTX 4");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("143323"), "LDBTX", "LDBTX 2");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("143324"), "STATX", "STATX 2");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("143325"), "STZTX", "STZTX 2");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("143326"), "STDTX", "STDTX 2");


            Assert.Pass();
        }

        #endregion Physical Memory Read/write

        #region Accumulator TransferInstructions
        [Test]
        public void TRA_TestALL()
        {
            // TRA transfer to A register


            ushort expected_res = 0;
            uint address = o2ui("0600");

            // PANS
            regs.currentRegisters.A = 0xDEAD;
            regs.PANS = test_value;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150000"), "TRA", "TRA PANS");
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "A Value after TRA PANS operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address), "PC Value after Execute (it shouldnt change)");

            // STS (combination of bits)
            regs.currentRegisters.A = 0xDEAD;
            regs.currentRegisters.STS.WriteBits(0xF5);
            regs.IONI = false;
            regs.PONI = false;
            regs.SEXI = false;
            regs.N100 = true;
            regs.PIL = 15;

            int expected_value = 0xF5 | 1 << 12 | 0xF << 8;
            //regs.STS = test_value;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150001"), "TRA", "TRA STS");
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_value), "A Value after TRA STS operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address), "PC Value after Execute (it shouldnt change)");


            // OPR
            regs.currentRegisters.A = 0xDEAD;
            regs.OPR = test_value;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150002"), "TRA", "TRA OPR");
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "A Value after TRA OPR operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address), "PC Value after Execute (it shouldnt change)");

            // PGS
            regs.currentRegisters.A = 0xDEAD;
            regs.PGS = test_value;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150003"), "TRA", "TRA PGS");
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "A Value after TRA PGS operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address), "PC Value after Execute (it shouldnt change)");

            // PVL
            regs.currentRegisters.A = 0xDEAD;
            regs.PVL = 15;
            // IRR bit mask explained in "ND-06026-1-EN ND-110 Functional Description.pdf" 
            // MAC "IRR 170 DP" => 153772
            expected_value = regs.PVL << 3 | Numeric.ParseIntValue("153772"); // IRR (PVL) DP  =>  IRR 17 DP  // 153772  


            TestOpCode(address, (ushort)Numeric.ParseIntValue("150004"), "TRA", "TRA PVL");
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_value), "A Value after TRA PVL operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address), "PC Value after Execute (it shouldnt change)");

            // IIC  - IIC is calculated. 
            // TODO: Put in a test that works
            //regs.currentRegisters.A = 0xDEAD;
            //regs.IIC = test_value;
            //TestOpCode(address, (ushort)Numeric.ParseIntValue("150005"), "TRA", "TRA IIC");
            //regs.decodedOpCode.instr.Execute.Invoke();
            //Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "A Value after TRA IIC operation");


            // PID
            regs.currentRegisters.A = 0xDEAD;
            regs.PID = test_value;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150006"), "TRA", "TRA PID");
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "A Value after TRA PID operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address), "PC Value after Execute (it shouldnt change)");

            // PIE
            regs.currentRegisters.A = 0xDEAD;
            regs.PIE = test_value;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150007"), "TRA", "TRA PIE");
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "A Value after TRA PIE operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address), "PC Value after Execute (it shouldnt change)");

            // CSR
            regs.currentRegisters.A = 0xDEAD;
            regs.CSR = test_value;
            expected_res = 1 << 2 | 1 << 3; // Always report Cache Status = disabled | Cache Cleared
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150010"), "TRA", "TRA CSR");
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_res), "A Value after TRA CSR operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address), "PC Value after Execute (it shouldnt change)");

            //ACTL
            regs.currentRegisters.A = 0xDEAD;
            //regs.ACTL = test_value; cannot set ACTL, its a function of PIL (1<<PIL)
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150011"), "TRA", "TRA ACTL");  // ACTIVE LEVEL ??
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.A, Is.EqualTo(1 << regs.PIL), "A Value after TRA ACTL operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address), "PC Value after Execute (it shouldnt change)");


            // ALD
            regs.currentRegisters.A = 0xDEAD;
            regs.ALD = test_value;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150012"), "TRA", "TRA ALD");
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "A Value after TRA ALD operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address), "PC Value after Execute (it shouldnt change)");

            // PES
            regs.currentRegisters.A = 0xDEAD;
            regs.ClearPES();
            regs.SetPES(test_value);
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150013"), "TRA", "TRA PES");
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "A Value after TRA PES operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address), "PC Value after Execute (it shouldnt change)");


            //PGC
            expected_res = 0b10_01_1111_0_11; // pt=2, apt=1,level=15,mms1,ring=3
            regs.currentRegisters.A = 0xDEAD;
            regs.PCR[11] = expected_res;
            regs.currentRegisters.A = 11 << 3;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("150014"), "TRA", "TRA PGC"); // PAGING CONTROL
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_res), "A Value after TRA PGC operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address), "PC Value after Execute (it shouldnt change)");

            //PEA
            regs.currentRegisters.A = 0xDEAD;
            regs.ClearPEA();
            regs.SetPEA(test_value);
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150015"), "TRA", "TRA PEA");
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "A Value after TRA PEA operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address), "PC Value after Execute (it shouldnt change)");

            regs.SetPEA(test_value);
            regs.SetPEA(0xDEAD); // Try to Update, value should be locked
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150015"), "TRA", "TRA PEA");
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "A Value after TRA PEA operation (#2)");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address), "PC Value after Execute (it shouldnt change)");

            //CS - ND 110 - not supported
            //regs.currentRegisters.A = 0xDEAD;
            //regs.CS = test_value;
            //TestOpCode(address, (ushort)Numeric.ParseIntValue("150016"), "TRA", "TRA CS"); // Control store
            //regs.decodedOpCode.instr.Execute.Invoke();
            //Assert.That(regs.currentRegisters.A, Is.EqualTo(test_value), "A Value after TRA CS operation");


            Assert.Pass();
        }

        [Test]
        public void TRR_TestALL()
        {


            // TRR Transfer from A register
            ushort expected_res = 0;
            uint address = o2ui("0600");

            // TRR Transfer from A register

            regs.currentRegisters.A = test_value;
            regs.LMP = 0xDEAD;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150102"), "TRR", "TRR LMP");
            regs.ExecuteFetchedInstruction();

            Assert.That(regs.LMP, Is.EqualTo(test_value), "LMP Value after TRR LMP operation");

            // TRR Transfer from A register
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150003"), "TRA", "TRA PGS"); // =PSR (ND100 Documentation says "PSR=Paging Status Register", ND110 says "PGS=Paging Status")
            regs.ExecuteFetchedInstruction();



            // TRR Transfer from A register to PCR (on the given level). This has been tested in SIII
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150103"), "TRR", "TRR PCR");
            regs.ExecuteFetchedInstruction();

            // TRR PANC
            regs.currentRegisters.A = test_value;
            regs.PANC = 0xDEAD;
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150100"), "TRR", "TRR PANC");
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.PANC, Is.EqualTo(test_value), "A Value after TRR PANC operation");

            Assert.Pass();
        }



        [Test]
        public void MaskedClearAndSet_TestALL()
        {
            // MCL Masked clear 
            // MST Masked set

            ushort expected_res = 0;
            uint address = o2ui("0600");

            regs.currentRegisters.A = 0x3A12;
            regs.PIE = 0xA123;
            expected_res = (ushort)(regs.PIE & (ushort)~regs.currentRegisters.A);
            TestOpCode(address, (ushort)Numeric.ParseIntValue("150207"), "MCL", "MCL PIE");
            regs.ExecuteFetchedInstruction();
            Assert.That(regs.PIE, Is.EqualTo(expected_res), "PIE Value after MCL operation");

            Assert.Pass();

        }


        [Test]
        public void AccumulatorTransferInstructions_Example1()
        {
            // From page 118 in ND110 Instruction Set

            // Clear the carry flag (bit 6) in the Status (STS) register


            uint address = o2ui("0600");

            regs.currentRegisters.A = o2us("0100");
            regs.currentRegisters.STS.C = true;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("150201"), "MCL", "MCL STS");
            regs.ExecuteFetchedInstruction();


            Assert.That(regs.currentRegisters.STS.C, Is.EqualTo(false), "STS.C Value after MCL operation");

            Assert.Pass();
        }


        [Test]
        public void AccumulatorTransferInstructions_Example2()
        {
            // From page 118 in ND110 Instruction Set

            // Set bits 5 and 6 in the priority enable register PIE


            uint address = o2ui("0600");

            regs.currentRegisters.A = o2us("0140");
            regs.PIE = 0;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("150307"), "MST", "MST PIE");
            regs.ExecuteFetchedInstruction();

            Assert.That(regs.PIE, Is.EqualTo(0b01100000), "PIE Value after MST operation");

            Assert.Pass();
        }

        [Test]
        public void AccumulatorTransferInstructions_Example3()
        {
            // From page 119 in ND110 Instruction Set

            // Copy the contents of the automatic load descriptor into the A register


            uint address = o2ui("0600");

            regs.currentRegisters.A = 0x00;//Numeric.ParseIntValue("0140");
            regs.ALD = test_value;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("150012"), "TRA", "TRA ALD");
            regs.ExecuteFetchedInstruction();

            Assert.That(regs.ALD, Is.EqualTo(test_value), "A Value after TRA operation");

            Assert.Pass();
        }

        [Test]
        public void AccumulatorTransferInstructions_Example4()
        {
            // From page 119 in ND110 Instruction Set

            // Transfer the A register contents into the priority interrupt detect register (PID)


            uint address = o2ui("0600");

            regs.currentRegisters.A = test_value;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("150106"), "TRR", "TRR PID");
            regs.ExecuteFetchedInstruction();

            Assert.That(regs.PID, Is.EqualTo(test_value), "PID Value after TRR operation");

            Assert.Pass();
        }

        #endregion Accumulator TransferInstructions


        #region Input/Output Instructions - See ND110 Functional Description (ND-06.026) for the standard ND assignment of device addresses

        [Test]
        public void IOX_GiveInstructionToDevice()
        {
            // From page  in ND110 Instruction Set

            // Transfer the A register contents to IO device. IOX address must have lsb of 1 to write to device
            // IOX 7

            uint address = o2ui("0600");

            regs.currentRegisters.A = test_value;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("164007"), "IOX", "IOX 7");

            //Assert.That(this.IOMem[7], Is.EqualTo(test_value), "IO value after IOX operation");  

            Assert.Pass();
        }

        [Test]
        public void IOX_TransferDataFromDevice()
        {
            // From page  in ND110 Instruction Set

            // Transfer to the A register from the IO device. IOX address must have lsb of 0 to READ from device
            // IOX 8


            uint address = o2ui("0600");

            //this.IOMem[8] = test_value;
            regs.currentRegisters.A = 0; ;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("164010"), "IOX", "IOX 10");

            //Assert.That(regs.currentRegisters.A , Is.EqualTo(test_value), "A Value after IOX operation");  

            Assert.Pass();
        }

        [Test]
        public void IOXT_GiveInstructionToDevice()
        {
            // Transfer the A register contents to IO device. IOXX address must have lsb of 1 to write to device
            // <register address> must be loaded in T first


            uint address = o2ui("0600");

            regs.currentRegisters.T = 5;  // IO address
            regs.currentRegisters.A = test_value;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("150415"), "IOXT", "IOXT");

            //Assert.That(this.IOMem[5], Is.EqualTo(test_value), "IO value after IOXT operation");  

            Assert.Pass();
        }

        [Test]
        public void IOXT_TransferDataFromDevice()
        {
            // From page  in ND110 Instruction Set

            // Transfer to the A register from the IO device. IOX address must have lsb of 0 to READ from device
            // <register address> must be loaded in T first


            uint address = o2ui("0600");


            regs.currentRegisters.T = 6;  // IO address

            //this.IOMem[6] = test_value;
            regs.currentRegisters.A = 0; ;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("150415"), "IOXT", "IOXT");

            //Assert.That(regs.currentRegisters.A , Is.EqualTo(test_value), "A Value after IOXT operation");  

            Assert.Pass();
        }
        #endregion Input/Output Instructions


        #region Interrupt Control Instructions


        [Test]
        public void IRQ_Test_All_Ident_OpCodes()
        {
            // From page  in ND110 Instruction Set


            uint address = o2ui("0600");



            TestOpCode(address, (ushort)Numeric.ParseIntValue("143604"), "IDENT PL10", "IDENT PL10");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("143611"), "IDENT PL11", "IDENT PL11");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("143622"), "IDENT PL12", "IDENT PL12");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("143643"), "IDENT PL13", "IDENT PL13");

            //Assert.That(regs.currentRegisters.A , Is.EqualTo(test_value), " Value after IDENT operation");  

            Assert.Pass();
        }


        [Test]
        public void IRQ_Test_IOF()
        {
            // Interrupt system OFF


            uint address = o2ui("0600");

            regs.IONI = true;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("150401"), "IOF", "IOF");

            //Assert.That(regs.currentRegisters.regs.IONI  , Is.EqualTo(false), "IONI Value after IOF operation");  

            // Clear up, and turn off MM and IO - if not other tests may fail
            regs.IONI = false;
            regs.PONI = false;

            Assert.Pass();
        }


        [Test]
        public void IRQ_Test_ION()
        {
            // Interrupt system ON


            uint address = o2ui("0600");

            regs.IONI = false;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("150402"), "ION", "ION");

            //Assert.That(regs.currentRegisters.regs.IONI  , Is.EqualTo(true), "IONI Value after ION operation");  

            // Clear up, and turn off MM and IO - if not other tests may fail
            regs.IONI = false;
            regs.PONI = false;

            Assert.Pass();
        }


        public void IRQ_Test_POF()
        {
            // Memory Management OFF


            uint address = o2ui("0600");

            regs.IONI = true;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("150404"), "POF", "POF");

            regs.PONI = true;

            // executt opcode

            //Assert.That(regs.currentRegisters.regs.PONI  , Is.EqualTo(false), "PONI Value after POF operation");  

            // Clear up, and turn off MM and IO - if not other tests may fail
            regs.IONI = false;
            regs.PONI = false;

            Assert.Pass();
        }


        [Test]
        public void IRQ_Test_PON()
        {
            // Memory Management ON


            uint address = o2ui("0600");

            regs.PONI = false;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("150410"), "PON", "PON");

            //Assert.That(regs.currentRegisters.regs.PONI  , Is.EqualTo(true), "PONI Value after POM operation");  

            // Clear up, and turn off MM and IO - if not other tests may fail
            regs.IONI = false;
            regs.PONI = false;

            Assert.Pass();
        }

        [Test]
        public void IRQ_Test_PIOF()
        {
            // Memory Management and Interrupt system OFF


            uint address = o2ui("0600");


            TestOpCode(address, (ushort)Numeric.ParseIntValue("150405"), "PIOF", "PIOF");

            regs.IONI = true;
            regs.PONI = true; // memory management

            // execute now with Memory management enabled

            //Assert.That(regs.currentRegisters.regs.IONI  , Is.EqualTo(true), "IONI Value after ION operation");  
            //Assert.That(regs.currentRegisters.regs.PONI  , Is.EqualTo(true), "PONI Value after ION operation");  

            // Clear up, and turn off MM and IO - if not other tests may fail
            regs.IONI = false;
            regs.PONI = false;

            Assert.Pass();
        }

        [Test]
        public void IRQ_Test_PION()
        {
            // Memory Management and Interrupt system ON


            uint address = o2ui("0600");

            regs.IONI = false;
            regs.PONI = false; // memory management

            TestOpCode(address, (ushort)Numeric.ParseIntValue("150412"), "PION", "PION");

            //Assert.That(regs.currentRegisters.regs.IONI  , Is.EqualTo(false), "IONI Value after ION operation");  
            //Assert.That(regs.currentRegisters.regs.PONI  , Is.EqualTo(false), "PONI Value after ION operation");  

            Assert.Pass();
        }


        public void IRQ_Test_REX()
        {
            // REX - Reset exctended mode


            uint address = o2ui("0600");


            TestOpCode(address, (ushort)Numeric.ParseIntValue("150407"), "REX", "REX");

            regs.SEXI = true;

            // execute opcode

            //Assert.That(regs.currentRegisters.regs.SEXI  , Is.EqualTo(false), "SEXI Value after POF operation");  

            Assert.Pass();
        }


        [Test]
        public void IRQ_Test_SEX()
        {
            // REX - Reset exctended mode


            uint address = o2ui("0600");


            TestOpCode(address, (ushort)Numeric.ParseIntValue("150406"), "SEX", "SEX");

            regs.SEXI = false;

            // execute opcode

            //Assert.That(regs.currentRegisters.regs.SEXI  , Is.EqualTo(true), "SEXI Value after POF operation");  


            // clear up
            regs.SEXI = false;

            Assert.Pass();
        }

        [Test]
        public void IRQ_Test_OPCOM()
        {
            // Test "Wait" opcode dissasm, not executing the code


            uint address = o2ui("0600");


            TestOpCode(address, (ushort)Numeric.ParseIntValue("150400"), "OPCOM", "OPCOM");


            Assert.Pass();
        }


        [Test]
        public void IRQ_Test_WAIT()
        {
            // Test "Wait" opcode dissasm, not executing the code


            uint address = o2ui("0600");


            TestOpCode(address, (ushort)Numeric.ParseIntValue("151000"), "WAIT", "WAIT 0");


            Assert.Pass();
        }

        #endregion Interrupt Control Instructions

        #region Physical Memory Control Instructions


        [Test]
        public void MEM_Test_DEPO()
        {
            // Deposit - Store the contents in the T register in the physical address memory location pointed to by the A and D register


            uint address = o2ui("0600");

            regs.currentRegisters.T = test_value;

            regs.currentRegisters.A = 0x1000;
            regs.currentRegisters.D = 0x1111;


            TestOpCode(address, (ushort)Numeric.ParseIntValue("150417"), "DEPO", "DEPO");

            //Assert.That(mem value..  , Is.EqualTo(test_value), "Memory Value after DEPO operation");  

            Assert.Pass();
        }



        [Test]
        public void MEM_Test_EXAM()
        {
            // Deposit - Store the contents in the T register in the physical address memory location pointed to by the A and D register


            uint address = o2ui("0600");

            regs.currentRegisters.T = 0; ;

            regs.currentRegisters.A = 0x1000;
            regs.currentRegisters.D = 0x1111;


            TestOpCode(address, (ushort)Numeric.ParseIntValue("150416"), "EXAM", "EXAM");

            //Assert.That(regs.currentRegisters.regs.T  , Is.EqualTo(test_value), "T Value after EXAM operation");  

            Assert.Pass();
        }


        [Test]
        public void MEM_Test_LWCS()
        {
            // LWCS


            uint address = o2ui("0600");


            TestOpCode(address, (ushort)Numeric.ParseIntValue("143500"), "LWCS", "LWCS");

            //Assert.That(regs.currentRegisters.regs.T  , Is.EqualTo(test_value), "T Value after EXAM operation");  

            Assert.Pass();
        }

        #endregion Physical Memory Control Instructions


        #region Decimal Instructions
        public void DecimalInstructions_Test_All_OpCodes()
        {

            // Test the code dissasemble, not the functionaliet

            uint address = o2ui("0600");


            TestOpCode(address, (ushort)Numeric.ParseIntValue("0140120"), "ADDD", "ADDD");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("0140121"), "SUBD", "SUBD");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("0140122"), "COMD", "COMD");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("0140124"), "PACK", "PACK");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("0140125"), "UPACK", "UPACK");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("0140126"), "SHDE", "SHDE");

            //Assert.That(regs.currentRegisters.regs.T  , Is.EqualTo(test_value), "T Value after EXAM operation");  

            Assert.Pass();
        }
        #endregion Decimal Instructions

        #region Stack Handling Instructions

        // Stack Handling Instructions 3.4.2
        // INSTRUCTIONS IN THE � COMMERCIAL EXTENDED� (CE) OPTION 3.4 (Maybe delay to later!)

        public void StackHandling_Test_All_OpCodes()
        {

            // Test the code dissasemble, not the functionaliet

            uint address = o2ui("0600");


            TestOpCode(address, (ushort)Numeric.ParseIntValue("0140134"), "INIT", "INIT");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("0140135"), "ENTR", "ENTR");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("0140136"), "LEAVE", "LEAVE");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("0140137"), "ELEAV", "ELEAV");

            //Assert.That(regs.currentRegisters.regs.T  , Is.EqualTo(test_value), "T Value after EXAM operation");  

            Assert.Pass();
        }
        [Test]
        public void StackTest_INIT()
        {

            // Load the addresses pointed to by B with the stack frame addresses.
            //
            // Note:

            // Stack overflow and flag error causes an error return, that is the program continues at the address following the stack demand value.

            // In all other cases, the program skips this address to find the return address from the stack.
            // (Flag bit 0 # STS register bit O is a flag error.)

            // Setup memory
            ushort address = (ushort)Numeric.ParseIntValue("0103115");  // 103124
            ushort opcode = (ushort)Numeric.ParseIntValue("0140134");// INIT


            // Setup registers

            uint P = address;


            cpu.WritePhysicalMemory(P, opcode);
            cpu.WritePhysicalMemory(P + 1, (ushort)Numeric.ParseIntValue("010"));  //words_allocated_to_stack             101656
            cpu.WritePhysicalMemory(P + 2, (ushort)Numeric.ParseIntValue("001656")); // address_of_stack_start            101656
            cpu.WritePhysicalMemory(P + 3, (ushort)Numeric.ParseIntValue("05000")); // max_stack_size                     500
            cpu.WritePhysicalMemory(P + 4, 0x0000); // stack_flag
            cpu.WritePhysicalMemory(P + 5, 0x0000); // left empty


            regs.currentRegisters.P = (ushort)P;
            regs.currentRegisters.B = 0x8653; // (ushort)Utils.Oct2Int("103123"));
            regs.currentRegisters.L = 0x8654; // (ushort)Utils.Oct2Int("103124"));

            Console.WriteLine("Setup done", true);


            // Execute
            uint newP = TestOpCode(address, (ushort)Numeric.ParseIntValue("0140134"), "INIT", "INIT", execute: true);

            //int newP = cpu.UnitTest_FetchAndExecute(P);

            Console.WriteLine($"B={regs.currentRegisters.B:X4}");

            // Validate
            Assert.That(regs.currentRegisters.P, Is.EqualTo(P + 7), "P after ExecuteMacroInstruction");
            Assert.That(newP, Is.EqualTo(P + 7), "Return value from ExecuteMacroInstruction");


            // B = 700

            Assert.Pass();
        }


        [Test]
        public void test_ENTR()
        {

            // Init stack!
            Logger.Log("Init Stack first!", Logger.LogLevel.Debug);
            StackTest_INIT();
            Logger.Log("Init OK!!", Logger.LogLevel.Debug);


            // Now execute ENTR

            // Setup memory
            ushort address = (ushort)Numeric.ParseIntValue("103125");
            ushort opcode = (ushort)Numeric.ParseIntValue("140135");// ENTR


            // Setup registers

            ushort P = address;
            ushort B_FRAME = 0x842E;

            /*    ADDR: ENTR
                  ADDR + 1: Stack demand
                  ADDR + 2: Error return
                  ADDR + 3: Normal return
            */

            cpu.WritePhysicalMemory(P, opcode);
            cpu.WritePhysicalMemory((uint)(P + 1), 0xD200); //Stack demand        151000

            cpu.regs.currentRegisters.P = P;

            // The B register will always point to a "stack-frame"

            cpu.regs.currentRegisters.B = B_FRAME;
            cpu.regs.currentRegisters.L = 0x8653;


            Logger.Log("Setup done", Logger.LogLevel.Debug);


            // Execute
            uint newP = TestOpCode(address, opcode, "ENTR", null, execute: true);

            //cpu.UnitTest_FetchAndExecute(P);

            Console.WriteLine($"B={cpu.regs.currentRegisters.B:X4}");
            Console.WriteLine($"P={cpu.regs.currentRegisters.P:X4}");

            // Validate
            Assert.That(cpu.regs.currentRegisters.P, Is.EqualTo(P + 3), "P after ExecuteMacroInstruction");
            Assert.That(newP, Is.EqualTo(P + 3), "Return value from ExecuteMacroInstruction");



            // B=102564, P=103127, L=103124
            Assert.Pass();
        }



        [Test]
        public void test_ENTR_1()
        {

            // Init stack!
            Logger.Log("Init Stack first!", Logger.LogLevel.Debug);
            StackTest_INIT();
            Logger.Log("Init OK!!", Logger.LogLevel.Debug);



            // Setup memory
            ushort address = 0x8655;
            ushort opcode = (ushort)Numeric.ParseIntValue("140135");// ENTR


            ushort input_B = 0x842E;
            ushort correct_B_retur = 0x843C;
            // Setup registers

            ushort P = address;

            cpu.WritePhysicalMemory(P, opcode);
            cpu.WritePhysicalMemory((uint)(P + 1), 0x8); //Stack demand        151000
                                                         //P+2 error return
                                                         //P+3 return address


            cpu.regs.currentRegisters.P = P;

            cpu.regs.currentRegisters.B = input_B;
            cpu.regs.currentRegisters.L = 0x8657;

            Logger.Log("Setup done", Logger.LogLevel.Debug);


            // Execute


            // Execute
            uint newP = TestOpCode(address, opcode, "ENTR", null, execute: true);

            //cpu.UnitTest_FetchAndExecute(P);

            Console.WriteLine($"B={cpu.regs.currentRegisters.B:X4}");
            Console.WriteLine($"P={cpu.regs.currentRegisters.P:X4}");

            // Validate
            Assert.That(cpu.regs.currentRegisters.P, Is.EqualTo(P + 2), "P after ExecuteMacroInstruction");
            Assert.That(newP, Is.EqualTo(P + 2), "Return value from ExecuteMacroInstruction");
            Assert.That(cpu.regs.currentRegisters.B, Is.EqualTo(correct_B_retur), "B after ExecuteMacroInstruction");


            // B=102564, P=103127, L=103124
            Assert.Pass();
        }


        [Test]
        public void test_LEAVE()
        {

            // Init stack!
            Logger.Log("Init Stack first!", Logger.LogLevel.Debug);
            StackTest_INIT();
            Logger.Log("Init OK!!", Logger.LogLevel.Debug);



            // Enter
            test_ENTR();

            // This saves the previous stack pointer in LINK.
            // The B register is restored to its previous value(PREVB) and the stack left by loading the P register(program counter) with the return address(LINK).

            // Setup memory
            ushort address = (ushort)Numeric.ParseIntValue("103127");
            ushort opcode = (ushort)Numeric.ParseIntValue("140136");// LEAVE


            // Setup registers

            ushort P = address;

            cpu.WritePhysicalMemory(P, opcode);

            cpu.regs.currentRegisters.P = P;

            //cpu.regs.currentRegisters.B = 0x58ab;  // (ushort)Utils.Oct2Int("102564"));
            //cpu.regs.currentRegisters.L = 0x8653; // (ushort)Utils.Oct2Int("103124"));

            Logger.Log("Setup done", Logger.LogLevel.Debug);


            // Execute
            uint newP = TestOpCode(address, opcode, "LEAVE", null, execute: true);


            // Validate
            Assert.That(cpu.regs.currentRegisters.P, Is.EqualTo(P + 2), "P after ExecuteMacroInstruction");
            Assert.That(newP, Is.EqualTo(P + 2), "Return value from ExecuteMacroInstruction");


            // P = 103125
            // B = 00700
            // L = 103124


            Assert.Pass();
        }

        #endregion Stack Handling Instructions - CE option

        #region Sequencing instructions
        [Test]
        public void JAP()
        {
            uint address = o2ui("051006");
            uint expected_address = address + 2;


            #region Jump
            // JAP - Jump if A register is positive or zero, A bit 15 = 0.
            TestOpCode(address, (ushort)Numeric.ParseIntValue("130002"), "JAP", "JAP 2");

            regs.currentRegisters.A = 0x123;

            regs.PC++; // add pc, as the normal "CPU logic" will add this before invoking the opcode
            regs.ExecuteFetchedInstruction();

            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JAP #1");
            #endregion Jump


            #region NoJump
            expected_address = address + 1;
            // JAP - Jump if A register is positive or zero, A bit 15 = 0.
            TestOpCode(address, (ushort)Numeric.ParseIntValue("130002"), "JAP", "JAP 2");

            regs.currentRegisters.A = 0xFFFE;

            regs.PC++; // add pc, as the normal "CPU logic" will add this before invoking the opcode
            regs.ExecuteFetchedInstruction();


            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JAP #1");

            #endregion NoJump

            Assert.Pass();
        }

        [Test]
        public void JAN()
        {
            uint address = o2ui("051006");
            uint expected_address = address + 2;


            #region Jump
            // Jump if A register is negative, A bit 15 = 1.
            TestOpCode(address, (ushort)Numeric.ParseIntValue("130402"), "JAN", "JAN 2");

            regs.currentRegisters.A = 0xFFFE;

            regs.PC++; // add pc, as the normal "CPU logic" will add this before invoking the opcode
            regs.ExecuteFetchedInstruction();

            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JAN #1");
            #endregion Jump


            #region NoJump
            expected_address = address + 1;
            // Jump if A register is negative, A bit 15 = 1.
            TestOpCode(address, (ushort)Numeric.ParseIntValue("130402"), "JAN", "JAN 2");

            regs.currentRegisters.A = 123;

            regs.PC++; // add pc, as the normal "CPU logic" will add this before invoking the opcode
            regs.ExecuteFetchedInstruction();


            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JAN #2");
            #endregion NoJump

            Assert.Pass();
        }


        [Test]
        public void JAZ()
        {
            uint address = o2ui("051006");
            uint expected_address = address + 2;


            #region Jump
            // Jump if A register is zero.
            TestOpCode(address, (ushort)Numeric.ParseIntValue("131002"), "JAZ", "JAZ 2");

            regs.currentRegisters.A = 0;

            regs.PC++; // add pc, as the normal "CPU logic" will add this before invoking the opcode
            regs.ExecuteFetchedInstruction();

            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JAZ #1");
            #endregion Jump


            #region NoJump
            expected_address = address + 1;
            // Jump if A register is zero.
            TestOpCode(address, (ushort)Numeric.ParseIntValue("131002"), "JAZ", "JAZ 2");

            regs.currentRegisters.A = 123;

            regs.PC++; // add pc, as the normal "CPU logic" will add this before invoking the opcode
            regs.ExecuteFetchedInstruction();


            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JAZ #2");
            #endregion NoJump

            Assert.Pass();
        }

        [Test]
        public void JAF()
        {
            uint address = o2ui("051006");
            uint expected_address = address + 2;


            #region Jump
            // Jump if A register is filled (not zero).
            TestOpCode(address, (ushort)Numeric.ParseIntValue("131402"), "JAF", "JAF 2");

            regs.currentRegisters.A = 123;

            regs.PC++; // add pc, as the normal "CPU logic" will add this before invoking the opcode
            regs.ExecuteFetchedInstruction();

            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JAF #1");
            #endregion Jump


            #region NoJump
            expected_address = address + 1;
            // Jump if A register is filled (not zero).
            TestOpCode(address, (ushort)Numeric.ParseIntValue("131402"), "JAF", "JAF 2");

            regs.currentRegisters.A = 0;

            regs.PC++; // add pc, as the normal "CPU logic" will add this before invoking the opcode
            regs.ExecuteFetchedInstruction();


            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JAF #2");
            #endregion NoJump

            Assert.Pass();
        }

        [Test]
        public void JXN()
        {
            uint address = o2ui("051006");
            uint expected_address = address + 2;


            #region Jump
            // JXN - Jump if X register is negative. X bit 15 = 1.
            TestOpCode(address, (ushort)Numeric.ParseIntValue("133402"), "JXN", "JXN 2");

            regs.currentRegisters.X = 0xFFFE; // Negative number, expect jump

            regs.PC++; // add pc, as the normal "CPU logic" will add this before invoking the opcode
            regs.ExecuteFetchedInstruction();

            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JAF #1");
            #endregion Jump


            #region NoJump
            expected_address = address + 1;
            // JXN - Jump if X register is negative. X bit 15 = 1.
            TestOpCode(address, (ushort)Numeric.ParseIntValue("133402"), "JXN", "JXN 2");

            regs.currentRegisters.X = 0x77; // Positive number, no jump

            regs.PC++; // add pc, as the normal "CPU logic" will add this before invoking the opcode
            regs.ExecuteFetchedInstruction();


            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JAF #2");
            #endregion NoJump

            Assert.Pass();
        }



        [Test]
        public void JXZ()
        {
            uint address = o2ui("051006");
            uint expected_address = address + 2;


            #region Jump
            // JXZ - Jump if X register is zero.
            TestOpCode(address, (ushort)Numeric.ParseIntValue("133002"), "JXZ", "JXZ 2");

            regs.currentRegisters.X = 0;

            regs.PC++; // add pc, as the normal "CPU logic" will add this before invoking the opcode
            regs.ExecuteFetchedInstruction();

            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JXZ #1");
            #endregion Jump


            #region NoJump
            expected_address = address + 1;
            // JXZ - Jump if X register is zero.
            TestOpCode(address, (ushort)Numeric.ParseIntValue("133002"), "JXZ", "JXZ 2");

            regs.currentRegisters.X = 0x77; // Positive number, no jump

            regs.PC++; // add pc, as the normal "CPU logic" will add this before invoking the opcode
            regs.ExecuteFetchedInstruction();


            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JXZ #2");
            #endregion NoJump

            Assert.Pass();
        }


        [Test]
        public void JPC()
        {
            uint address = o2ui("051006");
            uint expected_address = address + 2;


            #region Jump
            // JPC - Count and jump if X register is positive or zero.
            TestOpCode(address, (ushort)Numeric.ParseIntValue("132002"), "JPC", "JPC 2");

            regs.currentRegisters.X = 0;

            regs.PC++; // add pc, as the normal "CPU logic" will add this before invoking the opcode
            regs.ExecuteFetchedInstruction();

            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JPC #1");
            #endregion Jump

            #region Jump, after counting from -1 to 0
            // JPC - Count and jump if X register is positive or zero.
            TestOpCode(address, (ushort)Numeric.ParseIntValue("132002"), "JPC", "JPC 2");

            regs.currentRegisters.X = 0xFFFF; // -1 , 

            regs.PC++; // add pc, as the normal "CPU logic" will add this before invoking the opcode
            regs.ExecuteFetchedInstruction();

            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JPC #1");
            #endregion Jump


            #region NoJump
            expected_address = address + 1;
            // JPC - Count and jump if X register is positive or zero.
            TestOpCode(address, (ushort)Numeric.ParseIntValue("132002"), "JPC", "JPC 2");

            regs.currentRegisters.X = 0xFFFE; // huge negative, no jump

            regs.PC++; // add pc, as the normal "CPU logic" will add this before invoking the opcode
            regs.ExecuteFetchedInstruction();


            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JPC #2");
            #endregion NoJump

            Assert.Pass();
        }

        [Test]
        public void JNC()
        {
            uint address = o2ui("051006");
            uint expected_address = address + 2;


            #region Jump
            // JPC - Count and jump if X register is positive or zero.
            TestOpCode(address, (ushort)Numeric.ParseIntValue("132402"), "JNC", "JNC 2");

            regs.currentRegisters.X = 0xFFFA;

            regs.PC++; // add pc, as the normal "CPU logic" will add this before invoking the opcode
            regs.ExecuteFetchedInstruction();

            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JPC #1");
            #endregion Jump

            #region Jump, after counting from +1 from 32767
            // JPC - Count and jump if X register is positive or zero.
            TestOpCode(address, (ushort)Numeric.ParseIntValue("132402"), "JNC", "JNC 2");

            regs.currentRegisters.X = 32767;

            regs.PC++; // add pc, as the normal "CPU logic" will add this before invoking the opcode
            regs.ExecuteFetchedInstruction();

            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JPC #1");
            #endregion Jump


            #region NoJump
            expected_address = address + 1;
            // JPC - Count and jump if X register is positive or zero.
            TestOpCode(address, (ushort)Numeric.ParseIntValue("132402"), "JNC", "JNC 2");

            regs.currentRegisters.X = 0; // 

            regs.PC++; // add pc, as the normal "CPU logic" will add this before invoking the opcode
            regs.ExecuteFetchedInstruction();


            Assert.That(expected_address, Is.EqualTo(regs.currentRegisters.P), "P value after executing JPC #2");
            #endregion NoJump

            Assert.Pass();
        }

        #endregion Sequencing instructions

        #region Arithmetical and Logical Instructions

        /*
            All of FPP instructions are in the Floating Point test suite
            FAD Floating Point Add
            FSB Floating Point Subtract
            FMU Floating Point Multiply
            FDV Floating Point Divide -
            NLZ Convert Integer to Floating Point
            DNZ Convert Floating Point to Integer
        */

        [Test]
        public void TestAllArithmeticalAndLogicalInstructions()
        {
            //  Just test opcode and dissasm, not executing and testing output
            uint address = o2ui("0600");

            TestOpCode(address, (ushort)Numeric.ParseIntValue("060300"), "ADD", "ADD *-100");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("064300"), "SUB", "SUB *-100");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("070300"), "AND", "AND *-100");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("074005"), "ORA", "ORA *5");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("120001"), "MPY", "MPY *1");
        }



        [Test]
        public void ADD_test()
        {

            ushort initial_value = 0x1245;
            ushort value = 0x567;
            ushort expected_res = (ushort)(initial_value + value);

            uint address = o2ui("0600");

            regs.currentRegisters.A = initial_value;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("060001"), "ADD", "ADD *1");
            cpu.WriteVirtualMemory(address + 1, value, CpuND100.PageTable.StandardPageTable);

            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_res), "A Value after ADD operation");

            Assert.Pass();
        }


        [Test]
        public void SUB_test()
        {

            ushort initial_value = 0x1245;
            ushort value = 0x567;
            ushort expected_res = (ushort)(initial_value - value);

            uint address = o2ui("0600");

            regs.currentRegisters.STS.C = false;
            regs.currentRegisters.A = initial_value;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("064001"), "SUB", "SUB *1");
            cpu.WriteVirtualMemory(address + 1, value, CpuND100.PageTable.StandardPageTable);

            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_res), "A Value after SUB operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address), "PC Value after Execute (it shouldnt change)");
            Assert.That(regs.currentRegisters.STS.C, Is.EqualTo(true), "STS.C Value after SUB operation");
            Assert.Pass();
        }

        [Test]
        public void SUB_test_with_carry()
        {

            // See original reported problem with another emulator
            // https://github.com/CAVISU/NDsim/issues/1

            // SUB should behave identical to RSUB, and "RSUB dr sr" is the same as "RADD CM1 AD1 dr sr" which is "DR + ~SR +1" which gives carry
            // That SUB should work like this is not entirely clear from the documentation, unfortunately, but it's very clear for RSUB, and they have to handle carry the same way.



            ushort initial_value = 1;
            ushort value = 0;
            ushort expected_res = (ushort)(initial_value - value);

            uint address = o2ui("0600");

            regs.currentRegisters.STS.C = false;
            regs.currentRegisters.A = initial_value;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("064001"), "SUB", "SUB *1");
            cpu.WriteVirtualMemory(address + 1, value, CpuND100.PageTable.StandardPageTable);

            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_res), "A Value after SUB operation");
            Assert.That(regs.currentRegisters.STS.C, Is.EqualTo(true), "STS.C Value after SUB operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address), "PC Value after Execute (it shouldnt change)");

            Assert.Pass();
        }



        [Test]
        public void AND_test()
        {

            ushort initial_value = 0x1245;
            ushort value = 0x567;
            ushort expected_res = (ushort)(initial_value & value);

            uint address = o2ui("0600");

            regs.currentRegisters.A = initial_value;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("070001"), "AND", "AND *1");
            cpu.WriteVirtualMemory(address + 1, value, CpuND100.PageTable.StandardPageTable);

            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_res), "A Value after AND operation");
            Assert.That(regs.currentRegisters.P, Is.EqualTo(address), "PC Value after Execute (it shouldnt change)");

            Assert.Pass();
        }

        [Test]
        public void ORA_test()
        {

            ushort initial_value = 0x1245;
            ushort value = 0x567;
            ushort expected_res = (ushort)(initial_value | value);

            uint address = o2ui("0600");

            regs.currentRegisters.A = initial_value;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("074001"), "ORA", "ORA *1");
            cpu.WriteVirtualMemory(address + 1, value, CpuND100.PageTable.StandardPageTable);

            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_res), "A Value after OR operation");

            Assert.Pass();
        }

        [Test]
        public void MPY_test()
        {
            // Multiply

            ushort initial_value = 0x1245;
            ushort value = 0x567;
            ushort expected_res = (ushort)(initial_value * value);

            uint address = o2ui("0600");

            regs.currentRegisters.STS.Q = false;
            regs.currentRegisters.STS.O = false;
            regs.currentRegisters.A = initial_value;


            TestOpCode(address, (ushort)Numeric.ParseIntValue("120001"), "MPY", "MPY *1");

            // This will overflow!!
            cpu.WriteVirtualMemory(address + 1, value, CpuND100.PageTable.StandardPageTable);
            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.STS.Q, Is.EqualTo(true), "STS.Q Value after MPY operation");
            Assert.That(regs.currentRegisters.STS.O, Is.EqualTo(true), "STS.Q Value after MPY operation");


            //Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_res), "A Value after MPY operation");

            Assert.Pass();
        }
        #endregion Arithmetical and Logical Instructions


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

        internal uint TestOpCode(uint address, ushort opcode, string opcodeName, string? dissasm = null, bool execute = false)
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

            if (execute)
            {
                regs.PC++;
                regs.ExecuteFetchedInstruction();
            }

            return regs.currentRegisters.P;
        }

        #endregion ND helper functions
    }

    /// <summary>
    /// Test IO device that wraps a ushort[] array for IOX instruction testing.
    /// Covers the full 64K word IO port range.
    /// </summary>
    internal sealed class TestIODevice : IIODevice16
    {
        private readonly ushort[] _ioMem;

        public TestIODevice(ushort[] ioMem)
        {
            _ioMem = ioMem;
        }

        public string Name => "TestIO";
        public string ChipType => "TestIO";
        public bool IsEnabled { get; set; } = true;
        public uint IOBase => 0;
        public uint IOLength => 65536;
        public ushort InterruptBits => 0;
        public ushort IdentCode => 0;

        public void Reset() { }
        public void Clock() { }
        public ushort Identify(ushort level) => 0;
        public bool IsMappedPort(uint port) => port < 65536;
        public ushort ReadPort16(uint port) => _ioMem[port & 0xFFFF];
        public ushort PeekPort16(uint port) => _ioMem[port & 0xFFFF];
        public void WritePort16(uint port, ushort value) => _ioMem[port & 0xFFFF] = value;
    }
}
