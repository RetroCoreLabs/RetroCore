//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#define _REMOTE_DEBUGGER_
#if _REMOTE_DEBUGGER_
using System.Net;
using Emulated.Debugger;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.CPU.ND100.OldFramework.Machine;

using RetroCore.CPU.ND100;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100;
using RetroCore.Machines.ND100.Utilities.FileLoader;
using Microsoft.VisualStudio.TestPlatform.Utilities.Helpers;


namespace RetroCore.Machines.ND100.Tests.ND110
{
    internal class ND110_CompareProgOpcodes
    {
        private const ulong mask_32bit = 0xFFFF_FFFF_FFFF_FFFF;
        ushort[] test_values = { 3, 0xEDEE, 0, 1, 2, 0x1000, 0x1001, 0x2000, 0x2002, 0x3000, 0x3333, 0x7FFE, 0x7FFF, 0x8000, 0xAAAA, 0x5555, 0xFF00, 0x00FF, 0x8001, 0x8002, 0x9000, 0xA001, 0xBAD0, 0xDEAD, 0xEA01, 0xFFEE, 0xFFEF, 0xFFFF };

        // This test suite tests the ND100 Bus devices
        ND100Machine machine;
        ND100Memory mem;
        CpuND100 cpu;
        Registers regs;
        UnitTestHelperND100 unitTestHelper;

        readonly ushort test_value = 0x7766;

        [SetUp]
        public void Setup()
        {
            machine = new ND100Machine(MachineEnvironment.Test, "ND-110-1");
            mem = machine.mem;

            Assert.That(machine.cpu, Is.Not.Null);
            cpu = (CpuND100)machine.cpu;
            regs = (Registers)cpu.CpuRegisters;

            //cpu.IOPort.OnIOReadEvent += mem.OnIOReadEvent;
            //cpu.IOPort.OnIOWriteEvent += mem.OnIOWriteEvent;

            unitTestHelper = new UnitTestHelperND100();

        }

        [TearDown]
        public void TearDown()
        {
            //cpu.IOPort.OnIOReadEvent -= mem.OnIOReadEvent;
            //cpu.IOPort.OnIOWriteEvent -= mem.OnIOWriteEvent;


        }


        /// <summary>
        /// Locates a BPUN test-program image.
        /// </summary>
        /// <remarks>
        /// The BPUN images live in the ND110Compile repo (which this fixture is already coupled to -
        /// it drives that repo's microcode server over gRPC). This previously pointed at a hardcoded
        /// D:\BPUN\ that existed on one machine only. Set the ND110_BPUN_DIR environment variable to
        /// override the location.
        /// </remarks>
        /// <param name="fileName">Image file name, e.g. "INSTRUCTION-B.BPUN".</param>
        /// <returns>Full path to the image, or null when it cannot be found.</returns>
        private static string? FindBpun(string fileName)
        {
            string?[] candidateDirs =
            {
                Environment.GetEnvironmentVariable("ND110_BPUN_DIR"),
                @"E:\Dev\Repos\Ronny\ND110Compile\ND110Machine\BPUN",
                @"D:\BPUN",
            };

            for (int i = 0; i < candidateDirs.Length; i++)
            {
                string? dir = candidateDirs[i];
                if (string.IsNullOrEmpty(dir)) continue;

                string full = System.IO.Path.Combine(dir, fileName);
                if (System.IO.File.Exists(full)) return full;
            }

            return null;
        }

        void LoadProgram()
        {
            string? bpunFile = FindBpun("INSTRUCTION-B.BPUN");

            // Fail loudly. This used to be `if (bpun.LoadBPUN(file)) { ... }` with no else, so a
            // missing image silently left memory empty and the whole comparison ran against garbage
            // while still reporting as a real test.
            Assert.That(bpunFile, Is.Not.Null,
                "INSTRUCTION-B.BPUN not found. Set ND110_BPUN_DIR to the directory holding the BPUN images.");

            BPUN bpun = new();

            Assert.That(bpun.LoadBPUN(bpunFile!), Is.True, $"Failed to load BPUN image [{bpunFile}]");

            bpun2Mem(bpun);
            Console.WriteLine($"Loaded [{bpunFile}]");
        }

        [Test]
        public void compareProg()
        {

            LoadProgram();

            regs.currentRegisters.P = 0;
            SyncRegs();


            for (int i = 0; i < 100000; i++)
            {
                if (!SyncStepRemoteCpu())
                {
                    switch (regs.currentRegisters.P)
                    {


                        case 0xab: //252+1:
                            break;
                        case 0x598C: //054613  +1 (CLEPT)
                        case 0x5982:  // 054601 +1  (GECO)

                            //ignore:
                            SyncRegs();
                            break;
                        default:
                            Assert.Fail();
                            break;
                    }
                }

            }
            Assert.Pass();
        }



        [Test]
        public void TestAdd()
        {

            uint address = (uint)Numeric.ParseIntValue("0600");

            for (int c = 0; c <= 1; c++)
            {
                bool carryval = (c != 0);


                foreach (ushort a_val in test_values)
                {

                    foreach (ushort m_val in test_values)
                    {
                        Console.WriteLine($"Testing ADD with A={a_val} and Carry={carryval}");

                        ushort expected_res = (ushort)(a_val + m_val);

                        regs.currentRegisters.STS.C = carryval;
                        regs.currentRegisters.A = a_val;
                        WriteMemory(address + 1, m_val);


                        TestOpCode(address, (ushort)Numeric.ParseIntValue("060001"), "ADD", "ADD *1");

                        Assert.That(regs.currentRegisters.A, Is.EqualTo(expected_res), "A Value after ADD operation");

                    }
                }
            }
            Assert.Pass();
        }

        /*-------------------------------- */

        #region TestOpCode helper

        private void ClearMemoryAround(int address, int v)
        {
            // helper function to make code easier to move from ND100 test script. No NOTING
        }

        internal void TestOpCode(uint address, ushort opcode, string opcodeName, string dissasm = "")
        {
            regs.currentRegisters.P = (ushort)address;
            WriteMemory(address, opcode);


            // Check Instruction decoding
            var di = cpu.FetchInstruction(address);

            //regs.fetched  = di;

            Assert.That(di, Is.Not.Null);
            Assert.That(di.Instruction, Is.Not.Null);

            Assert.That(di.OpCode, Is.EqualTo(opcode));
            Assert.That(di.Instruction.OpCodeName, Is.EqualTo(opcodeName));

            // Check disassembler
            var diss = cpu.Disassemble(address, address + 1);
            Assert.That(diss, Has.Count.EqualTo(1));

            if (!string.IsNullOrEmpty(dissasm))
            {
                // Dissasembled line
                var line = diss[address];
                var dpart = line.Substring(43).Trim();

                Assert.That(dpart, Is.EqualTo(dissasm));
            }


            SyncRegs(); // Sync locla registers to remote ND110
            bool remoteStepOk = SyncStepRemoteCpu();
            Assert.That(remoteStepOk, Is.True, "Remote stepping of ND-110 cpu");
        }

        #endregion TestOpCode helper

        #region Helper code to talk with remote ND-110 emulator

        void SyncRegs()
        {
            unitTestHelper.SyncRegsToRemote(cpu);
        }

        bool SyncStepRemoteCpu()
        {
            int pcr = regs.PCR[regs.PIL];
            int ring = pcr & 0b11;

            var di = cpu.Disassemble(regs.currentRegisters.P);
            string poni = regs.PONI ? "ON " : "OFF";

            if (di != null)
                Console.WriteLine($"[PONI={poni} R:{ring} PIL={regs.PIL}] {di.AssemblyText}");

            return unitTestHelper.SyncStepCpu(machine, regs.currentRegisters.P, 1);
        }

        bool WriteMemory(uint address, ushort value, CpuND100.PageTable pt_type = CpuND100.PageTable.StandardPageTable, ushort pt = 0, bool isPhysicalMemory = true)
        {
            if (isPhysicalMemory)
            {
                cpu.WritePhysicalMemory(address, value);
            }
            else

            {
                cpu.WriteVirtualMemory(address, value, pt_type);
            }

            bool apt = (pt_type == CpuND100.PageTable.AlternativePageTable);


            return unitTestHelper.WriteRemoteMemory(address, value, apt, pt, isPhysicalMemory);
        }


        bool CompareVirtualMemory(uint address, CpuND100.PageTable pt_type = CpuND100.PageTable.StandardPageTable, ushort pt = 0)
        {
            int localval = cpu.ReadVirtualMemory(address, pt_type);
            int remoteVal = unitTestHelper.ReadRemoteMemory(address, pt_type == CpuND100.PageTable.AlternativePageTable, 0, false);

            if ((localval < 0) || (remoteVal < 0)) return false;

            return (localval == remoteVal);

        }


        bool ComparePhysicalMemory(uint address, int val = -1)
        {
            int localval = cpu.ReadPhysicalMemory(address);
            int remoteVal = unitTestHelper.ReadRemoteMemory(address, false, 0, true);

            if ((localval < 0) || (remoteVal < 0)) return false;

            if (val >= 0)
            {
                if (localval != (ushort)val) return false;
                if (remoteVal != (ushort)val) return false;
            }

            return (localval == remoteVal);

        }

        void bpun2Mem(BPUN bpun)
        {
            Logger.Dbg("BPUN load OK");
            Logger.Dbg("--- Bootstrapper ---");
            Logger.Dbg($"Start: {Numeric.Num2Str(bpun.Start, 2)}");
            Logger.Dbg($"Boot: {Numeric.Num2Str(bpun.Boot, 2)}");

            Logger.Dbg("--- Data ---");
            Logger.Dbg($"Address: {Numeric.Num2Str(bpun.Address, 2)}");
            Logger.Dbg($"Count: {Numeric.Num2Str(bpun.Count, 2)}");

            string CRC = "[OK]";
            if (bpun.Checksum != bpun.CalculatedChecksum)
                CRC = $"[CRC ERROR != {Numeric.Num2Str(bpun.CalculatedChecksum, 2)}]";

            Logger.Dbg($"Checksum: {Numeric.Num2Str(bpun.Checksum, 2)} {CRC}");
            Logger.Dbg($"Action: {Numeric.Num2Str(bpun.Action)}");

            Logger.Dbg($"FloMon: {bpun.IsFloMon}");

            byte hi = 0;
            byte lo = 0;
            ushort word = 0;

            if (bpun.Code != null)
            {
                bpun.Code.Seek(0, System.IO.SeekOrigin.Begin);
                int b = bpun.Code.ReadByte();
                uint counter = 0;
                //int startByteAddress = bpun.Start * 2; 
                uint startByteAddress = (uint)(bpun.Address * 2);
                while (b >= 0)
                {
                    uint address = counter + startByteAddress;
                    cpu.SystemBus.WriteMemory(address, (byte)b);
                    b = bpun.Code.ReadByte();
                    counter++;
                }

                /*
                machine.cpu.CpuRegisters.PC = (ushort)bpun.Boot;

                currentAddress = machine.cpu.CpuRegisters.PC;
                currentMemAddress = machine.cpu.CpuRegisters.PC;
                */

                if (counter != bpun.Count * 2)
                {
                    Logger.Dbg("Transfer of BPUN code to memory failed with unexpected length", Logger.LogLevel.Error);
                }
            }
            else
            {
                Logger.Dbg("No code in the DATA segment", Logger.LogLevel.Error);
            }
        }

        #endregion


    }
}
#endif
