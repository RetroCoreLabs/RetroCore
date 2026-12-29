//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.ObjectModel;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100;
using NUnit.Framework.Internal;
using Logger = RetroCore.Common.Logger;

namespace RetroCore.Machines.ND100.Tests
{
    public class ND100_TestFPP32
    {

        ND100Memory mem;
        CpuND100 cpu;
        Registers regs;
        readonly ushort test_value = 0x7766;

        [SetUp]
        public void Setup()
        {
            CpuND100.CpuType cputype = CpuND100.CpuType.ND100;
            CpuND100.FPPType fpptype = CpuND100.FPPType.FPP32;

            mem = new ND100Memory(16 * 1024 * 1024 * 2, cputype, MachineEnvironment.Test); // 16 MWord = 32 MB            
            var systemBus = mem.Bus;
            cpu = new CpuND100(systemBus, cputype, CpuND100.MMSType.MMS2, fpptype) { PhysicalMemory = mem };
            regs = (Registers)cpu.CpuRegisters;

            Logger.SetDebuggerDestination(Logger.LogDestination.Trace);
            Logger.SetDebuggerLevel(Logger.LogLevel.CPU);
        }



        [Test]
        public void FPP_IS_DetectedCorrect()
        {
            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);


            TestOpCode(address, (ushort)Numeric.ParseIntValue("151420"), "NLZ", "NLZ 20");


            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = 1;

            regs.ExecuteFetchedInstruction();

            // This tests whether T is changed, if so, the CPU is 48 - bit; otherwise it is 32 - bit.
            if (regs.fppType == CpuND100.FPPType.FPP48)
            {
                Assert.That(regs.currentRegisters.T, !Is.EqualTo(0), "NLZ T 48 Bit");
            }
            else
            {
                Assert.That(regs.currentRegisters.T, Is.EqualTo(0), "NLZ T 32 Bit");
            }

            Assert.Pass();
        }

        #region Test All FPP Mnemonics
        public void TestAllArithmeticalAndLogicalInstructions()
        {


            /*
             
            All of these are in the Floating Point test suite
            FAD Floating Point Add
            FSB Floating Point Subtract
            FMU Floating Point Multiply
            FDV Floating Point Divide -
            NLZ Convert Integer to Floating Point
            DNZ Convert Floating Point to Integer
            */


            uint address = (uint)Numeric.ParseIntValue("0600");

            TestOpCode(address, (ushort)Numeric.ParseIntValue("100300"), "FAD", "FAD");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("104300"), "FSB", "FSB");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("110300"), "FMU", "FMU");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("114300"), "FDV", "FDV");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("151400"), "NLZ", "NLZ");
            TestOpCode(address, (ushort)Numeric.ParseIntValue("152000"), "DNZ", "DNZ");


        }
        #endregion Test All Mnemonics



        #region Test FAD

        /*
        FAD REGS [000000  040100  000066 ]
        MEM32 [000000  040144  004400 ]
        FAD RESULT[000000  040244  004466 ]

        FAD REGS [000000  040200  000000 ]
        MEM32 [000000  040152  125252 ]
        FAD RESULT[000000  040252  125252 ]

        FAD REGS [000000  040200  000000 ]
        MEM32 [000000  040125  052524 ]
        FAD RESULT[000000  040265  052524 ]

        FAD REGS [000000  040170  070707 ]
        MEM32 [000000  040700  000000 ]
        FAD RESULT[000000  040701  141616 ]

        FAD REGS [000000  037770  070707 ]
        MEM32 [000000  040500  000000 ]
        FAD RESULT[000000  040503  141616 ]

        FAD REGS [000000  041171  000000 ]
        MEM32 [000000  140370  000000 ]
        FAD RESULT[000000  041167  040000 ]

        FAD REGS [000000  041325  125252 ]
        MEM32 [000000  141325  000000 ]
        FAD RESULT[000000  040432  125000 ]

        FAD REGS [000000  141325  000000 ]
        MEM32 [000000  041325  125252 ]
        FAD RESULT[000000  040432  125000 ]

        FAD REGS [000000  040377  177777 ]
        MEM32 [000000  140377  000000 ]
        FAD RESULT[000000  040107  177770 ]

        FAD REGS [000000  040777  177777 ]
        MEM32 [000000  140777  177776 ]
        FAD RESULT[000000  040100  000200 ]

        FAD REGS [000000  140777  177777 ]
        MEM32 [000000  040777  177776 ]
        FAD RESULT[000000  140100  000200 ]

        FAD REGS [000000  040152  125252 ]
        MEM32 [000000  140152  125252 ]
        FAD RESULT[000000  040100  000000 ]

        FAD REGS [000000  141025  052525 ]
        MEM32 [000000  041025  052525 ]
        FAD RESULT[000000  040100  000000 ]

        FAD REGS [000000  000000  000000 ]
        MEM32 [000000  000000  000000 ]
        FAD RESULT[000000  040100  000000 ]

        FAD REGS [000000  040600  000000 ]
        MEM32 [000000  040100  000001 ]
        FAD RESULT[000000  040602  000000 ]

        FAD REGS [000000  040600  000000 ]
        MEM32 [000000  040100  000002 ]
        FAD RESULT[000000  040602  000000 ]

        FAD REGS [000000  040600  000001 ]
        MEM32 [000000  040100  007777 ]
        FAD RESULT[000000  040602  000401 ]

        FAD REGS [000000  040600  000001 ]
        MEM32 [000000  040577  177776 ]
        FAD RESULT[000000  040700  000000 ]

        FAD REGS [000000  043700  000001 ]
        MEM32 [000000  043677  177777 ]
        FAD RESULT[000000  044000  000000 ]

        FAD REGS [000000  040777  177776 ]
        MEM32 [000000  147777  177777 ]
        FAD RESULT[000000  144000  000000 ]

        FAD REGS [000000  040700  000000 ]
        MEM32 [000000  147777  177777 ]
        FAD RESULT[000000  144000  000000 ] 
         
         */


        [Test]
        public void FAD_32_1plus3()
        {

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);

            TestOpCode(address, (ushort)Numeric.ParseIntValue("100001"), "FAD", "FAD *1");



            ushort expected_value_t = o2us("0");
            ushort expected_value_a = o2us("040300"); // 040300 = 4
            ushort expected_value_d = o2us("0");

            // Set the value +1 into TAD
            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = o2us("040100"); // 1           
            regs.currentRegisters.D = o2us("000000");


            // Store the value +3 into memory
            cpu.WriteVirtualMemory(address + 1, o2us("040240"), CpuND100.PageTable.StandardPageTable);
            cpu.WriteVirtualMemory(address + 2, o2us("000000"), CpuND100.PageTable.StandardPageTable);


            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.T, Is.EqualTo(expected_value_t), "FAD T");
            Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_value_a), "FAD A");
            Assert.That(regs.currentRegisters.D, Is.EqualTo(expected_value_d), "FAD D");


            Assert.Pass();
        }
        #endregion Test FAD
        #region Test FSB
        /*
     


        FSB REGS [000000  040316  146315 ]
        MEM32 [000000  000000  000000 ]
        FSB RESULT[000000  040335  114632 ]
        */

        [Test]
        public void FSB_32_4minus3()
        {

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);

            TestOpCode(address, (ushort)Numeric.ParseIntValue("104001"), "FSB", "FSB *1");



            // FSB (reg 040300) - (mem 040240), i.e. 4 - 3 = 1 == 040100. This case needs TWO normalize
            // shifts after the cancellation, so it is the one that discriminates the subtract rule.
            //
            // RESOLVED 2026-07-27, measured on the FIXED ND110CPU oracle with both operands produced by
            // the microcode's own NLZ: 4-3 -> 040100, 3-2 -> 040100, 4-3.875 -> 037600. All plain
            // (no extra binade). The static microcode agrees - FSB is FAD with a BMG(017) sign-flip
            // mask at CS 007040, and the renormalize at NOINV/FAD5 (CS 003240-003275) applies the shift
            // count with a pure subtraction at CS 003262. Nd100FloatMath's CoreSub32 has accordingly
            // been deleted and both widths now share CoreSub.
            //
            // History: this asserted 040200 from 2026-07 until today. That came from the oracle while
            // its NLZ was one binade high, and it had itself overwritten a correct 040100.
            ushort expected_value_t = o2us("0");
            ushort expected_value_a = o2us("040100");
            ushort expected_value_d = o2us("0");

            // Set the value +4 into TAD
            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = o2us("040300"); // 4
            regs.currentRegisters.D = o2us("000000");


            // Store the value +3 into memory
            cpu.WriteVirtualMemory(address + 1, (ushort)Numeric.ParseIntValue("040240"), CpuND100.PageTable.StandardPageTable);
            cpu.WriteVirtualMemory(address + 2, (ushort)Numeric.ParseIntValue("000000"), CpuND100.PageTable.StandardPageTable);


            regs.ExecuteFetchedInstruction();

            Assert.That(regs.currentRegisters.T, Is.EqualTo(expected_value_t), "FAD T");
            Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_value_a), "FAD A");
            Assert.That(regs.currentRegisters.D, Is.EqualTo(expected_value_d), "FAD D");


            Assert.Pass();
        }


        [Test]
        public void FSB_32_test1()
        {

            // TODO: Validate input and output

            /*
                FSB REGS [000000  041117  160000 ]
                MEM32 [000000  040370  000000 ]
                FSB RESULT[000000  041116  000000 ]
            */

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);

            TestOpCode(address, (ushort)Numeric.ParseIntValue("104001"), "FSB", "FSB *1");



            // Set the value +4 into TAD
            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = o2us("041117");   // 319.5d
            regs.currentRegisters.D = o2us("160000");


            //FPP a = new FPP(FPP.FPPType.ND32Bit);
            //a.From3Words((ushort)expected_value_t, (ushort)expected_value_a, (ushort)expected_value_d);
            //a.FromDouble(319.5 - 7.5);
            //a.From3Words((ushort)regs.currentRegisters.T, (ushort)regs.currentRegisters.A, (ushort)regs.currentRegisters.D);
            //Assert.That(a.ToDouble(), Is.EqualTo(0xDEAD), "TADD...");
            //Assert.That(a.ToLong(), Is.EqualTo(0), "LONG...");


            // Store the value +3 into memory
            cpu.WriteVirtualMemory(address + 1, (ushort)Numeric.ParseIntValue("040370"), CpuND100.PageTable.StandardPageTable);  // 7.5
            cpu.WriteVirtualMemory(address + 2, (ushort)Numeric.ParseIntValue("000000"), CpuND100.PageTable.StandardPageTable);


            regs.ExecuteFetchedInstruction();


            ushort expected_value_t = o2us("0");
            ushort expected_value_a = o2us("041116");   // 311
            ushort expected_value_d = o2us("000000");


            Assert.That(regs.currentRegisters.T, Is.EqualTo(expected_value_t), "FAD T");
            Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_value_a), "FAD A");
            Assert.That(regs.currentRegisters.D, Is.EqualTo(expected_value_d), "FAD D");


            Assert.Pass();
        }
        [Test]
        public void FSB_32_test2()
        {
            // TODO: Validate input and output

            /*
            
                FSB REGS [000000  040370  000000 ]  // 7.5
                MEM32 [000000  041171  160000 ]     // 319.5
                FSB RESULT[000000  141170  000000 ] == -312
            */

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);

            TestOpCode(address, (ushort)Numeric.ParseIntValue("104001"), "FSB", "FSB *1");

            // Set the value +4 into TAD
            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = o2us("040370");   // 7.5
            regs.currentRegisters.D = o2us("000000");

            FPP a = new FPP(FPP.FPPType.ND32Bit);
            a.From3Words(0, (ushort)regs.currentRegisters.A, (ushort)regs.currentRegisters.D);
            //a.FromDouble(319.5D);
            //a.From3Words((ushort)regs.currentRegisters.T, (ushort)regs.currentRegisters.A, (ushort)regs.currentRegisters.D);
            Assert.That(a.ToDouble(), Is.EqualTo(7.5), "TADD...");
            //Assert.That(a.ToLong(), Is.EqualTo(0), "LONG...");



            // Store the value +319.5 into memory
            cpu.WriteVirtualMemory(address + 1, (ushort)Numeric.ParseIntValue("041171"), CpuND100.PageTable.StandardPageTable);  // // 487.5
            cpu.WriteVirtualMemory(address + 2, (ushort)Numeric.ParseIntValue("160000"), CpuND100.PageTable.StandardPageTable);


            regs.ExecuteFetchedInstruction();


            int expected_value_t = o2us("0");
            int expected_value_a = o2us("141170");   // -480
            int expected_value_d = o2us("000000");


            Assert.That(regs.currentRegisters.T, Is.EqualTo(expected_value_t), "FAD T");
            Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_value_a), "FAD A");
            Assert.That(regs.currentRegisters.D, Is.EqualTo(expected_value_d), "FAD D");


            Assert.Pass();
        }

        #endregion Test FSB




        #region Test FDV


        #region Test FMU

        [Test]
        public void TestALlFMU()
        {

            #region InitFMU testvalues
            Collection<FPP_VALUES> colFMU = new Collection<FPP_VALUES>();

            colFMU.Add(new FPP_VALUES(
                init3("000000", "041270", "070707"),
                init3("000000", "042100", "000000"),
                init3("000000", "043270", "070707")
            ));

            colFMU.Add(new FPP_VALUES(
                init3("000000", "040100", "000000"),
                init3("000000", "047770", "070707"),
                init3("000000", "047770", "070707")
            ));

            colFMU.Add(new FPP_VALUES(
                init3("000000", "040700", "000000"),
                init3("000000", "040152", "125252"),
                init3("000000", "040752", "125252")
            ));

            colFMU.Add(new FPP_VALUES(
                init3("000000", "040700", "000000"),
                init3("000000", "040225", "052525"),
                init3("000000", "041025", "052525")
            ));

            colFMU.Add(new FPP_VALUES(
                init3("000000", "040271", "000000"),
                init3("000000", "047770", "000000"),
                init3("000000", "050161", "070000")
            ));

            colFMU.Add(new FPP_VALUES(
                init3("000000", "142570", "000000"),
                init3("000000", "045271", "000000"),
                init3("000000", "147761", "070000")
            ));

            colFMU.Add(new FPP_VALUES(
                init3("000000", "142140", "140000"),
                init3("000000", "142107", "000000"),
                init3("000000", "044153", "052400")
            ));

            colFMU.Add(new FPP_VALUES(
                init3("000000", "143100", "000004"),
                init3("000000", "143100", "001111"),
                init3("000000", "046100", "001115")
            ));

            colFMU.Add(new FPP_VALUES(
                init3("000000", "000000", "000000"),
                init3("000000", "000000", "000000"),
                init3("000000", "000000", "000000")
            ));

            colFMU.Add(new FPP_VALUES(
                init3("000000", "000000", "000000"),
                init3("000000", "040152", "125252"),
                init3("000000", "000000", "000000")
            ));

            colFMU.Add(new FPP_VALUES(
                init3("000000", "040152", "125252"),
                init3("000000", "000000", "000000"),
                init3("000000", "000000", "000000")
            ));

            colFMU.Add(new FPP_VALUES(
                init3("000000", "141270", "070707"),
                init3("000000", "042100", "000000"),
                init3("000000", "143270", "070707")
            ));

            colFMU.Add(new FPP_VALUES(
                init3("000000", "041270", "070707"),
                init3("000000", "142100", "000000"),
                init3("000000", "143270", "070707")
            ));

            colFMU.Add(new FPP_VALUES(
                init3("000000", "141270", "070707"),
                init3("000000", "142100", "000000"),
                init3("000000", "043270", "070707")
            ));
            #endregion InitFMU testvalues
            int i = 0;
            foreach (var fmu in colFMU)
            {
                Console.WriteLine($"FMU {i}: " + fmu.ToString());
                TestFMU32(fmu.REGS[1], fmu.REGS[2], fmu.MEM32[1], fmu.MEM32[2], fmu.RESULT[1], fmu.RESULT[2]);
            }
            Assert.Pass();

        }
        public void TestFMU32(ushort A, ushort D, ushort memA, ushort memD, ushort resA, ushort resD)
        {
            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);

            TestOpCode(address, (ushort)Numeric.ParseIntValue("110001"), "FMU", "FMU *1");

            // Set the value +4 into TAD
            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = A;
            regs.currentRegisters.D = D;

            FPP a = new FPP(FPP.FPPType.ND32Bit);
            a.From3Words(0, (ushort)regs.currentRegisters.A, (ushort)regs.currentRegisters.D);


            //cpu.WriteVirtualMemory(address + 1, 0, CpuND100.PageTable.StandardPageTable);
            cpu.WriteVirtualMemory(address + 1, memA, CpuND100.PageTable.StandardPageTable);
            cpu.WriteVirtualMemory(address + 2, memD, CpuND100.PageTable.StandardPageTable);


            regs.ExecuteFetchedInstruction();


            //Assert.That(regs.currentRegisters.P, Is.EqualTo(address + 2), "PC");

            Assert.That(regs.currentRegisters.T, Is.EqualTo(0), "FMU T");
            Assert.That(regs.currentRegisters.A, Is.EqualTo(resA), "FMU A");
            Assert.That(regs.currentRegisters.D, Is.EqualTo(resD), "FMU D");


            Assert.Pass();
        }

        #endregion Test FMU


        [Test]
        public void TestALlFDV()
        {
            Collection<FPP_VALUES> colFDV = new Collection<FPP_VALUES>();

            colFDV.Add(new FPP_VALUES(
                 init3("000000", "000000", "000000"),
                 init3("000000", "040152", "125252"),
                 init3("000000", "000000", "000000")
            ));

            colFDV.Add(new FPP_VALUES(
                init3("000000", "043370", "000000"),
                init3("000000", "042200", "000000"),
                init3("000000", "041270", "000000")
              ));

            colFDV.Add(new FPP_VALUES(
                init3("000000", "041052", "125252"),
                init3("000000", "040152", "125252"),
                init3("000000", "041000", "000000")
             ));

            colFDV.Add(new FPP_VALUES(
                init3("000000", "042000", "000000"),
                init3("000000", "040140", "000000"),
                init3("000000", "041777", "177652")
              ));

            colFDV.Add(new FPP_VALUES(
                init3("000000", "042042", "100000"),
                init3("000000", "040140", "000000"),
                init3("000000", "042077", "177725")
             ));

            colFDV.Add(new FPP_VALUES(
                init3("000000", "040100", "000000"),
                init3("000000", "040100", "000000"),
                init3("000000", "040100", "000000")
              ));

            colFDV.Add(new FPP_VALUES(
                init3("000000", "040100", "000000"),
                init3("000000", "140100", "000000"),
                init3("000000", "140100", "000000")
              ));

            colFDV.Add(new FPP_VALUES(
                init3("000000", "140100", "000000"),
                init3("000000", "040100", "000000"),
                init3("000000", "140100", "000000")
              ));


            colFDV.Add(new FPP_VALUES(
                init3("000000", "140100", "000000"),
                init3("000000", "140100", "000000"),
                init3("000000", "040100", "000000")
                ));


            colFDV.Add(new FPP_VALUES(
                init3("000000", "040152", "125252"), // <== DIVIDE BY ZERO
                init3("000000", "000000", "000000"),
                init3("000000", "044077", "177777")
              ));

            colFDV.Add(new FPP_VALUES(
                init3("000000", "140370", "070707"),
                init3("000000", "140200", "000000"),
                init3("000000", "040260", "161616")
              ));

            colFDV.Add(new FPP_VALUES(
                init3("000000", "040370", "070707"),
                init3("000000", "040200", "000000"),
                init3("000000", "040260", "161616")
              ));

            colFDV.Add(new FPP_VALUES(
                init3("000000", "140370", "070707"),
                init3("000000", "140200", "000000"),
                init3("000000", "040260", "161616")
              ));



            int i = 0;
            foreach (var fdv in colFDV)
            {
                Console.WriteLine($"{i}: " + fdv.ToString());
                TestFDV32(fdv.REGS[1], fdv.REGS[2], fdv.MEM32[1], fdv.MEM32[2], fdv.RESULT[1], fdv.RESULT[2]);
            }

            Assert.Pass();
        }





        public void TestFDV32(ushort A, ushort D, ushort memA, ushort memD, ushort resA, ushort resD)
        {
            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);

            regs.currentRegisters.P = (ushort)address;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("114001"), "FDV", "FDV *1");

            // Set the value +4 into TAD
            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = A;
            regs.currentRegisters.D = D;

            FPP a = new FPP(FPP.FPPType.ND32Bit);
            a.From3Words(0, (ushort)regs.currentRegisters.A, (ushort)regs.currentRegisters.D);


            cpu.WriteVirtualMemory(address + 1, memA, CpuND100.PageTable.StandardPageTable);
            cpu.WriteVirtualMemory(address + 2, memD, CpuND100.PageTable.StandardPageTable);


            regs.ExecuteFetchedInstruction();


            Assert.That(regs.currentRegisters.T, Is.EqualTo(0), "FDV T");
            Assert.That(regs.currentRegisters.A, Is.EqualTo(resA), "FDV A");
            Assert.That(regs.currentRegisters.D, Is.EqualTo(resD), "FDV D");


            Assert.Pass();
        }


        #endregion Test FDV




        #region Test DNZ - Convert Floating Point to Integer
        [Test]
        public void DNZ_m16_1()
        {


            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);


            // 152360 - 20 (oct), 16 (dec)
            // 152362 -16 (oct), 14 dec

            TestOpCode(address, (ushort)Numeric.ParseIntValue("152360"), "DNZ", "DNZ -20");

            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = o2us("040100");
            regs.currentRegisters.D = o2us("000000");

            regs.ExecuteFetchedInstruction();

            ushort expected_value = o2us("000001");

            Assert.That((ushort)regs.currentRegisters.T, Is.EqualTo(Numeric.ParseIntValue("000000")), "NLZ T");
            Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_value), "DNZ");

            Assert.Pass();
        }


        [Test]
        public void DNZ_m20_5()
        {
            // 152360 - 20 (oct), 16 (dec)
            // 152362  -16 (oct), 14 dec

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);


            TestOpCode(address, (ushort)Numeric.ParseIntValue("152360"), "DNZ", "DNZ -20");

            //        5.0000000: 040320  000000

            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = o2us("040320");
            regs.currentRegisters.D = o2us("000000");

            regs.ExecuteFetchedInstruction();

            ushort expected_value = o2us("5");

            Assert.That((ushort)regs.currentRegisters.T, Is.EqualTo(Numeric.ParseIntValue("000000")), "NLZ T");
            Assert.That((ushort)regs.currentRegisters.A, Is.EqualTo(expected_value), "DNZ A");
            Assert.That((ushort)regs.currentRegisters.D, Is.EqualTo(Numeric.ParseIntValue("000000")), "NLZ D");

            Assert.Pass();
        }


        [Test]
        public void DNZ_m20_40123()
        {
            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);


            TestOpCode(address, (ushort)Numeric.ParseIntValue("152360"), "DNZ", "DNZ -20");

            //    40123.0000000: 042016  056600

            regs.currentRegisters.STS.Z = false;
            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = o2us("042016");
            regs.currentRegisters.D = o2us("056600");

            regs.ExecuteFetchedInstruction();

            // DNZ of A=042016 D=056600 with scaling -16 OVERFLOWS (|result| > 32767). The ND-100 manual
            // and the live 32-bit RASK oracle agree the OVERFLOW INDICATOR Z is the only defined output:
            // the oracle leaves A=000420 (a microcode-internal intermediate), which is NOT 0 - so the old
            // "A == 0" assertion was wrong. On overflow the A value is undefined, so we assert only Z.
            Assert.That((ushort)regs.currentRegisters.T, Is.EqualTo(Numeric.ParseIntValue("000000")), "DNZ T");
            Assert.That(regs.currentRegisters.STS.Z, Is.EqualTo(true), "DNZ z=true (overflow)");

            Assert.Pass();
        }



        [Test]
        public void DNZ_m20_minus31()
        {

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);


            TestOpCode(address, (ushort)Numeric.ParseIntValue("152360"), "DNZ", "DNZ -20");

            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = o2us("140574");
            regs.currentRegisters.D = o2us("000000");

            regs.ExecuteFetchedInstruction();

            short expected_value = -31;

            Assert.That((ushort)regs.currentRegisters.T, Is.EqualTo(Numeric.ParseIntValue("000000")), "NLZ T");
            Assert.That((short)regs.currentRegisters.A, Is.EqualTo(expected_value), "DNZ");

            Assert.Pass();
        }



        [Test]
        public void InstructionTestDNZ_m1()
        {

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);


            TestOpCode(address, (ushort)Numeric.ParseIntValue("152360"), "DNZ", "DNZ -20");

            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = o2us("140100");
            regs.currentRegisters.D = o2us("177777");

            regs.ExecuteFetchedInstruction();

            short expected_value = -1;

            Assert.That((ushort)regs.currentRegisters.T, Is.EqualTo(Numeric.ParseIntValue("000000")), "NLZ T");
            Assert.That((short)regs.currentRegisters.A, Is.EqualTo(expected_value), "DNZ");

            Assert.Pass();

            /*
                DNZ REGS [000000  140100  177777 ] Scaling=-16 == -1
                */
        }

        [Test]
        public void InstructionTestDNZ_p31()
        {

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);


            TestOpCode(address, (ushort)Numeric.ParseIntValue("152360"), "DNZ", "DNZ -20");

            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = o2us("040577");
            regs.currentRegisters.D = o2us("177777");

            regs.ExecuteFetchedInstruction();

            short expected_value = 31;

            Assert.That((ushort)regs.currentRegisters.T, Is.EqualTo(Numeric.ParseIntValue("000000")), "NLZ T");
            Assert.That((short)regs.currentRegisters.A, Is.EqualTo(expected_value), "DNZ");

            Assert.Pass();

            /*
                DNZ REGS [000000  040577  177777 ] Scaling=-16 == +31
                */
        }

        [Test]
        public void InstructionTestDNZ_p21845()
        {

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);


            TestOpCode(address, (ushort)Numeric.ParseIntValue("152360"), "DNZ", "DNZ -20");

            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = o2us("041725");
            regs.currentRegisters.D = o2us("052777");

            regs.ExecuteFetchedInstruction();

            short expected_value = 21845;

            Assert.That((ushort)regs.currentRegisters.T, Is.EqualTo(Numeric.ParseIntValue("000000")), "NLZ T");
            Assert.That((short)regs.currentRegisters.A, Is.EqualTo(expected_value), "DNZ");

            Assert.Pass();

            /*
                DNZ REGS [000000  041725  052777 ] Scaling=-16 == 21845
                */
        }

        #endregion Test DNZ


        #region Test NLZ - Convert Integer to Floating Point
        // Converts an integer in register A to a floating point number in {A,D} according to scaling factor.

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

            // NLZ 020 (scaling +16) on A=25 => 25.0 == T=0 A=040544 D=0.
            //
            // 2026-07-27: RESTORED from 040644. An earlier session "corrected" this to 040644 from the
            // ND110CPU microcode-emulator oracle, but that oracle's NLZ is itself one binade high (its
            // NLZ->DNZ round trip returns 2N, and 040100 - not 040200 - is its own FMU multiplicative
            // identity). Hand-check: 25 = 0.78125 * 2^5, mant23 = 0x640000, eb = 5 + 256 = 0405,
            // A = (0405 << 6) | 044 = 040544. Bias is 256, per ND-110-RASK.uc NLZ3 (CS 3451).
            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = 25; // Convert INT 25 to FPP 25.0
            regs.currentRegisters.D = 0;

            regs.ExecuteFetchedInstruction();

            Assert.That((ushort)regs.currentRegisters.T, Is.EqualTo(Numeric.ParseIntValue("000000")), "NLZ T");
            Assert.That((ushort)regs.currentRegisters.A, Is.EqualTo(Numeric.ParseIntValue("040544")), "NLZ A");
            Assert.That((ushort)regs.currentRegisters.D, Is.EqualTo(Numeric.ParseIntValue("000000")), "NLZ D");

            Assert.Pass();
        }

        [Test]
        public void NLZ_p20_151()
        {

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);


            TestOpCode(address, (ushort)Numeric.ParseIntValue("151420"), "NLZ", "NLZ 20");


            // NLZ 020 (scaling +16) on A=151 => 151.0 == T=0 A=041013 D=100000.
            //
            // 2026-07-27: RESTORED from 041113 - same buggy-oracle correction as NLZ_p20_1, see the
            // note there. Hand-check: 151 = 0.58984375 * 2^8, mant23 = 0x4B8000, eb = 8 + 256 = 0410,
            // A = (0410 << 6) | 013 = 041013, D = 0x8000 = 0100000 (the D word was never disputed).
            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = 151; // Convert INT 151 to FPP 151.0
            regs.currentRegisters.D = 0;


            regs.ExecuteFetchedInstruction();


            Assert.That((ushort)regs.currentRegisters.T, Is.EqualTo(Numeric.ParseIntValue("000000")), "NLZ T");
            Assert.That((ushort)regs.currentRegisters.A, Is.EqualTo(Numeric.ParseIntValue("041013")), "NLZ A");
            Assert.That((ushort)regs.currentRegisters.D, Is.EqualTo(Numeric.ParseIntValue("100000")), "NLZ D");  // oracle sets D = low mantissa bits (not 0)

            Assert.Pass();
        }


        [Test]
        public void TestInstructions_ND_DNZ_Denormalize_0_9()
        {
            // Page 3-31 in ND100 reference manual

            FPP f;
            long l;
            double fpp;
            ushort expected_a;

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);


            // 0.9 => Expected A=0 after conversion            

            expected_a = 0;
            fpp = 0.9;

            f = new FPP(FPP.FPPType.ND32Bit);
            f.FromDouble(fpp);
            l = f.ToLong();

            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = (ushort)(l >> 16 & 0xFFFF);
            regs.currentRegisters.D = (ushort)(l >> 0 & 0xFFFF);

            TestOpCode(address, (ushort)Numeric.ParseIntValue("152360"), "DNZ", "DNZ -20");
            regs.ExecuteFetchedInstruction();


            Assert.That((ushort)regs.currentRegisters.T, Is.EqualTo(0), $"DNZ T {fpp}");
            Assert.That((ushort)regs.currentRegisters.A, Is.EqualTo(expected_a), $"DNZ T {fpp}");
            Assert.That((ushort)regs.currentRegisters.D, Is.EqualTo(0), $"DNZ D {fpp}");


            Assert.Pass();
        }

        [Test]
        public void TestInstructions_ND_DNZ_Denormalize_pi_3()
        {
            // Page 3-31 in ND100 reference manual

            FPP f;
            long l;
            double fpp;
            ushort expected_a;

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);


            // 3.141592 => Expected A=3 after conversion            
            expected_a = 3;
            fpp = 3.141592;

            f = new FPP(FPP.FPPType.ND32Bit);
            f.FromDouble(fpp);
            l = f.ToLong();

            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = (ushort)(l >> 16 & 0xFFFF);
            regs.currentRegisters.D = (ushort)(l >> 0 & 0xFFFF);

            TestOpCode(address, (ushort)Numeric.ParseIntValue("152360"), "DNZ", "DNZ -20");
            regs.ExecuteFetchedInstruction();


            Assert.That((ushort)regs.currentRegisters.T, Is.EqualTo(0), $"DNZ T {fpp}");
            Assert.That((ushort)regs.currentRegisters.A, Is.EqualTo(expected_a), $"DNZ T {fpp}");
            Assert.That((ushort)regs.currentRegisters.D, Is.EqualTo(0), $"DNZ D {fpp}");

            Assert.Pass();
        }

        [Test]
        public void TestInstructions_ND_DNZ_17_Denormalize_pi_6_()
        {
            // Page 3-31 in ND100 reference manual

            FPP f;
            long l;
            double fpp;
            ushort expected_a;

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);


            // 3.141592 => Expected A=6 after conversion            
            expected_a = 6;
            fpp = 3.141592;

            f = new FPP(FPP.FPPType.ND32Bit);
            f.FromDouble(fpp);
            l = f.ToLong();

            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = (ushort)(l >> 16 & 0xFFFF);
            regs.currentRegisters.D = (ushort)(l >> 0 & 0xFFFF);

            TestOpCode(address, (ushort)Numeric.ParseIntValue("152361"), "DNZ", "DNZ -17");
            regs.ExecuteFetchedInstruction();


            Assert.That((ushort)regs.currentRegisters.T, Is.EqualTo(0), $"DNZ T {fpp}");
            Assert.That((ushort)regs.currentRegisters.A, Is.EqualTo(expected_a), $"DNZ T {fpp}");
            Assert.That((ushort)regs.currentRegisters.D, Is.EqualTo(0), $"DNZ D {fpp}");

            Assert.Pass();
        }


        [Test]
        public void TestInstructions_ND_DNZ_16_Denormalize_pi_12_()
        {
            // Page 3-31 in ND100 reference manual

            FPP f;
            long l;
            double fpp;
            ushort expected_a;

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);


            // 3.141592 => Expected A=12 after conversion   DNZ -16         
            expected_a = 12;
            fpp = 3.141592;

            f = new FPP(FPP.FPPType.ND32Bit);
            f.FromDouble(fpp);

            Assert.That(Math.Round(f.ToDouble(), 4), Is.EqualTo(Math.Round(fpp, 4)), $"PI != PI?");

            l = f.ToLong();

            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = (ushort)(l >> 16 & 0xFFFF);
            regs.currentRegisters.D = (ushort)(l >> 0 & 0xFFFF);

            TestOpCode(address, (ushort)Numeric.ParseIntValue("152362"), "DNZ", "DNZ -16");
            regs.ExecuteFetchedInstruction();


            Assert.That((ushort)regs.currentRegisters.T, Is.EqualTo(0), $"DNZ T {fpp}");
            Assert.That((ushort)regs.currentRegisters.A, Is.EqualTo(expected_a), $"DNZ T {fpp}");
            Assert.That((ushort)regs.currentRegisters.D, Is.EqualTo(0), $"DNZ D {fpp}");

            Assert.Pass();
        }

        [Test]
        public void TestInstructions_ND_DNZ_Denormalize_3_7()
        {
            // Page 3-31 in ND100 reference manual

            FPP f;
            long l;
            double fpp;
            ushort expected_a;

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);


            fpp = 3.7;
            f = new FPP(FPP.FPPType.ND32Bit);
            f.FromDouble(fpp);
            l = f.ToLong();

            // 3.7=> Expected A=3 after conversion DNZ -20                   
            expected_a = 3;

            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = (ushort)(l >> 16 & 0xFFFF);
            regs.currentRegisters.D = (ushort)(l >> 0 & 0xFFFF);

            TestOpCode(address, (ushort)Numeric.ParseIntValue("152360"), "DNZ", "DNZ -20");
            regs.ExecuteFetchedInstruction();


            Assert.That((ushort)regs.currentRegisters.T, Is.EqualTo(0), $"DNZ T {fpp}");
            Assert.That((ushort)regs.currentRegisters.A, Is.EqualTo(expected_a), $"DNZ T {fpp} -20");
            Assert.That((ushort)regs.currentRegisters.D, Is.EqualTo(0), $"DNZ D {fpp}");


            // 3.7=> Expected A=7 after conversion DNZ -17                   
            expected_a = 7;

            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = (ushort)(l >> 16 & 0xFFFF);
            regs.currentRegisters.D = (ushort)(l >> 0 & 0xFFFF);

            TestOpCode(address, (ushort)Numeric.ParseIntValue("152361"), "DNZ", "DNZ -17");
            regs.ExecuteFetchedInstruction();


            Assert.That((ushort)regs.currentRegisters.T, Is.EqualTo(0), $"DNZ T {fpp}");
            Assert.That((ushort)regs.currentRegisters.A, Is.EqualTo(expected_a), $"DNZ A {fpp} -17");
            Assert.That((ushort)regs.currentRegisters.D, Is.EqualTo(0), $"DNZ D {fpp}");

            // 3.7=> Expected A=1 after conversion DNZ -21
            expected_a = 1;

            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = (ushort)(l >> 16 & 0xFFFF);
            regs.currentRegisters.D = (ushort)(l >> 0 & 0xFFFF);

            TestOpCode(address, (ushort)Numeric.ParseIntValue("152357"), "DNZ", "DNZ -21");
            regs.ExecuteFetchedInstruction();


            Assert.That((ushort)regs.currentRegisters.T, Is.EqualTo(0), $"DNZ T {fpp}");
            Assert.That((ushort)regs.currentRegisters.A, Is.EqualTo(expected_a), $"DNZ T {fpp} -21");
            Assert.That((ushort)regs.currentRegisters.D, Is.EqualTo(0), $"DNZ D {fpp}");


            Assert.Pass();
        }
        [Test]
        public void TestInstructions_NLZ()
        {

            /*
                Convert Integer to Floating Point
            
            Converts the number in the A register to a standard form floating number in the floating accumulator, using the scaling of the NLZ
            instruction as a scaling factor. For integers, a scaling factor of +16 (dec) will give a floating point number with the same value as the integer. 
            A larger scaling factor will resuit in a higher floating point number. Because of the single precision fixed point number, the D register will be cleared.

                NLZ REGS [000000  000001  177777 ] Scaling=16
                NLZ REGS [000000  052525  177777 ] Scaling=16 => [41725 52400]
                NLZ REGS [000000  125253  052525 ] Scaling=16
                NLZ REGS [000000  177777  052525 ] Scaling=16
                NLZ REGS [000000  000000  125252 ] Scaling=16
                        */

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);
            regs.currentRegisters.T = 0;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("151420"), "NLZ", "NLZ 20"); // Scaling=16

            // #1 
            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = o2us("000001");
            regs.currentRegisters.D = o2us("177777");

            regs.ExecuteFetchedInstruction();

            Assert.That((ushort)regs.currentRegisters.T, Is.EqualTo(0), "NLZ T #1");
            // NLZ(1) with scaling +16 == 1.0 == 040100. RESTORED 2026-07-27 from 040200 (buggy-oracle
            // correction). 040100 is the microcode's own FMU multiplicative identity - see TestFMU.
            Assert.That((ushort)regs.currentRegisters.A, Is.EqualTo(Numeric.ParseIntValue("040100")), "NLZ A #1");
            Assert.That((ushort)regs.currentRegisters.D, Is.EqualTo(Numeric.ParseIntValue("000000")), "NLZ D #1");


            // #2
            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = o2us("052525");
            regs.currentRegisters.D = o2us("177777");
            regs.ExecuteFetchedInstruction();
            Assert.That((ushort)regs.currentRegisters.T, Is.EqualTo(0), "NLZ T #2");
            // NLZ(052525 == 21845) == 0.6666 * 2^15. mant23 = 0x555500, eb = 15 + 256 = 0417 => 041725.
            // RESTORED 2026-07-27 from 042025 (buggy-oracle correction). D = 052400 was never disputed.
            Assert.That((ushort)regs.currentRegisters.A, Is.EqualTo(Numeric.ParseIntValue("041725")), "NLZ A #2");
            Assert.That((ushort)regs.currentRegisters.D, Is.EqualTo(Numeric.ParseIntValue("052400")), "NLZ D #2");


            // #3
            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = o2us("125253");
            regs.currentRegisters.D = o2us("052525");
            regs.ExecuteFetchedInstruction();
            Assert.That((ushort)regs.currentRegisters.T, Is.EqualTo(0), "NLZ T #3");
            // Sign-mirror of #2: 0125253 == -21845, so the same words with bit 15 set => 141725.
            // RESTORED 2026-07-27 from 142025 (buggy-oracle correction).
            Assert.That((ushort)regs.currentRegisters.A, Is.EqualTo(Numeric.ParseIntValue("141725")), "NLZ A #3");
            Assert.That((ushort)regs.currentRegisters.D, Is.EqualTo(Numeric.ParseIntValue("052400")), "NLZ D #3");

            // #4        
            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = o2us("177777");
            regs.currentRegisters.D = o2us("052525");
            regs.ExecuteFetchedInstruction();
            Assert.That((ushort)regs.currentRegisters.T, Is.EqualTo(0), "NLZ T #4");
            // NLZ(0177777 == -1) == -1.0 == 140100 (the sign-mirror of #1).
            // RESTORED 2026-07-27 from 140200 (buggy-oracle correction).
            Assert.That((ushort)regs.currentRegisters.A, Is.EqualTo(Numeric.ParseIntValue("140100")), "NLZ A #4");
            Assert.That((ushort)regs.currentRegisters.D, Is.EqualTo(Numeric.ParseIntValue("000000")), "NLZ D #4");


            // #5    REMOVED UNTIL CORRECT VALUES HAD BEEN IDENTIFIED
#if _0_
            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = o2us("000000");
            regs.currentRegisters.D = o2us("125252");
            regs.decodedOpCode.instr.Execute.Invoke();
            Assert.That((ushort)regs.currentRegisters.T, Is.EqualTo(0), "NLZ T #5");
            Assert.That((ushort)regs.currentRegisters.A, Is.EqualTo(Numeric.ParseIntValue("041725")), "NLZ A #5");  // TODO: FIND OUT WHATS FAILINHG HEREE
            Assert.That((ushort)regs.currentRegisters.D, Is.EqualTo(Numeric.ParseIntValue("000000")), "NLZ D #5");
#endif

            Assert.Pass();
        }

        [Test]
        public void TestInstructions_NLZ_21()
        {
            // Convert Integer to Floating Point

            uint address = (uint)Numeric.ParseIntValue("0600");
            ClearMemoryAround(address, 10);
            regs.currentRegisters.T = 0;

            TestOpCode(address, (ushort)Numeric.ParseIntValue("151421"), "NLZ", "NLZ 21"); // Scaling=21

            // #1 
            regs.currentRegisters.T = 0;
            regs.currentRegisters.A = o2us("000001");
            regs.currentRegisters.D = o2us("177777");

            regs.ExecuteFetchedInstruction();

            Assert.That((ushort)regs.currentRegisters.T, Is.EqualTo(0), "NLZ T #1");
            // Scaling 021 (+17) is one MORE than the integer-preserving +16, and the ND-100 manual says
            // "a larger scaling factor will result in a higher floating point number" - so NLZ(1) here
            // is 2.0 == 040200 (exactly one binade above the 040100 that scaling +16 gives).
            //
            // CONFIRMED 2026-07-27 on the fixed ND110CPU microcode oracle:
            //     NLZ21(A=1, D=0177777) -> T=000000 A=040200 D=000000
            // NEITHER earlier value was right: 040300 came from the oracle while its NLZ was one binade
            // high, and the 040000 it had replaced is 0.5, two binades low.
            //
            // Beware: this 040200 means 2.0 and is CORRECT, whereas the 040200 that FSB_32_4minus3 used
            // to assert meant 2.0 where the answer should have been 1.0. That coincidence - the same
            // word being right in one place and wrong in another - is what let the binade bug survive.
            Assert.That((ushort)regs.currentRegisters.A, Is.EqualTo(Numeric.ParseIntValue("040200")), "NLZ A #1");
            Assert.That((ushort)regs.currentRegisters.D, Is.EqualTo(Numeric.ParseIntValue("000000")), "NLZ D #1");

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

        #region FPP helper

        private ushort[] init3(string v1, string v2, string v3)
        {
            return new ushort[] { (ushort)Numeric.ParseIntValue(v1), (ushort)Numeric.ParseIntValue(v2), (ushort)Numeric.ParseIntValue(v3) };
        }

        public class FPP_VALUES
        {
            public ushort[] REGS { get; set; }
            public ushort[] MEM32 { get; set; }
            public ushort[] RESULT { get; set; }

            public FPP_VALUES(ushort[] fmuRegs, ushort[] mem32, ushort[] fmuResult)
            {
                REGS = fmuRegs;
                MEM32 = mem32;
                RESULT = fmuResult;
            }


            public static implicit operator FPP_VALUES((ushort[] fmuRegs, ushort[] mem32, ushort[] fmuResult) values)
            {
                return new FPP_VALUES(values.fmuRegs, values.mem32, values.fmuResult);
            }
        }
        #endregion

    }
}
