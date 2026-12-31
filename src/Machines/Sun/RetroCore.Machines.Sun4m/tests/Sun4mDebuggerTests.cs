//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Cpu;
using RetroCore.Chips.Sun;
using RetroCore.CPU.Base;
using RetroCore.CPU.SPARC;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// The Sun-4m machines driven over the debug protocol: stop at an address, step, read the
    /// registers, and on the SPARCstation 4 and 5 the memory map and the fault registers.
    /// </summary>
    [TestFixture]
    public class Sun4mDebuggerTests
    {
        private const uint Nop = 0x0100_0000u;
        private const int MmuRegisters = 0x04;
        private const uint TlbReplacementControl = 0x1000;
        private const uint AsyncFaultStatus = 0x1000_1000u;
        private const int PhysicalMemory = 0x20;

        // ss4.bin's routine for a load by physical address: LDA [%l0] 0x20, %g4 (decoded from the
        // PROM). It reads the fault registers through this one instruction.
        private const uint Ss4PhysicalLoad = 0xFFD2_E668u;
        private const uint MfarAddress = 0x1000_1054u;

        [TestCase("ss5")]
        [TestCase("ss4")]
        [TestCase("lx")]
        [TestCase("ss10")]
        public void ABreakpoint_StopsTheMachine_AndItsClockStandsStill(string model)
        {
            MachineBase machine = MachineOfNops(model);
            using DapDebugSession session = new DapDebugSession();
            using DapClient client = Connect(session, machine);
            SetBreakpoint(client, machine, 0x40);

            long executed = machine.Run(1000);
            long ticks = machine.DeviceScheduler!.CurrentTick;
            Assert.That(machine.Cpu.StopMode, Is.EqualTo(StopMode.PAUSED), "stop mode");
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Paused));
            Assert.That(executed, Is.EqualTo(16));
            Assert.That(Register(client, "PC"), Is.EqualTo(0x40u));
            Assert.That(ticks, Is.GreaterThanOrEqualTo(16));

            DapResponse step = client.SendRequest<object>(DapCommands.StepIn, null);
            Assert.That(step.Success, Is.True, step.Message);
            Assert.That(Register(client, "PC"), Is.EqualTo(0x44u));
            Assert.That(machine.DeviceScheduler.CurrentTick, Is.GreaterThan(ticks));
        }

        /// <summary>
        /// The debugger writes one byte whatever instruction the machine ran last, and leaves the
        /// bytes around it alone. The SPARCstation 4 and 5 took the size of the last store for it,
        /// and stopped with an exception when the last instruction was no store.
        /// </summary>
        [Test]
        public void ADebuggerWrite_StoresOneByte_WhateverRanLast(
            [Values("ss5", "ss4", "lx", "ss10", "ss20")] string model, [Values] bool afterAStore)
        {
            // SPARC Version 8 manual, appendix B: set %g1 = 0x2000 and %g2 = 0x11223344, st %g2, [%g1].
            uint[] program = { 0x0300_0008u, 0x0500_0000u | (0x1122_3344u >> 10), 0x8410_A344u, 0xC420_6000u };
            MachineBase machine = MachineOfNops(model, program);
            machine.Run(afterAStore ? program.Length : program.Length + 3);
            CpuBase cpu = (CpuBase)machine.Cpu;
            Assert.That(PeekWord(cpu, 0x2000), Is.EqualTo(0x1122_3344u), "the program ran");

            Assert.DoesNotThrow(() => cpu.WriteByteForDebugger(0x2001, 0xAB));

            Assert.That(PeekWord(cpu, 0x2000), Is.EqualTo(0x11AB_3344u));
        }

        /// <summary>
        /// With parity checking on, the debugger writes into a word that would fail the check, whatever ran last. No
        /// store was made, so nothing is checked.
        /// </summary>
        [Test]
        public void ADebuggerWrite_IntoAWordWithNoParityYet_IsNotChecked([Values("ss5", "ss4", "lx", "classic")] string model)
        {
            const uint parityOnFirst = 1u << 12, parityOnSecond = 1u << 18;   // PE: Figure 4.10, and microSPARC-II page 89
            MachineBase machine = MachineOfNops(model);
            machine.Run(3);
            ((SPARCCpu)machine.Cpu).State.AsiWrite!(0, MmuRegisters, 4, machine is Sun4mMicroSparcMachine ? parityOnFirst : parityOnSecond);

            Assert.DoesNotThrow(() => machine.Cpu.WriteByteForDebugger(0x2001, 0xAB));

            Assert.That(machine.Cpu.ReadByteForDebugger(0x2001), Is.EqualTo(0xAB));
        }

        /// <summary>
        /// The debugger's write to an address where no chip answers, or where the chip refuses a byte, is lost. The
        /// machine runs on as if nobody had written: no exception, no fault status and no interrupt.
        /// </summary>
        [TestCase("ss5", 0x3000_0000u)]    // SBus slot 0, empty
        [TestCase("ss5", 0x7200_0000u)]    // slot 4, in the address map of the SLAVIO and not answered
        [TestCase("ss5", 0x5000_0000u)]    // SBus slot 2
        [TestCase("ss5", 0x7840_0000u)]    // the DMA2, whose registers take no byte
        [TestCase("ss4", 0x3000_0000u)]
        [TestCase("lx", 0x3000_0000u)]
        [TestCase("lx", 0x7840_0000u)]
        [TestCase("lx", 0x7200_0000u)]
        [TestCase("classic", 0x3000_0000u)]
        [TestCase("ss10", 0xE000_0000u)]
        [TestCase("ss20", 0xE000_0000u)]
        public void ADebuggerWrite_NobodyAnswers_IsLost_AndTheMachineRunsOn(string model, uint address)
        {
            string without = RunOn(null), with = RunOn(address);
            Assert.That(with, Is.EqualTo(without));

            string RunOn(uint? write)
            {
                MachineBase machine = MachineOfNops(model);
                SPARCCpu cpu = (SPARCCpu)machine.Cpu;
                machine.Run(3);
                if (write != null) Assert.DoesNotThrow(() => cpu.WriteByteForDebugger(write.Value, 0xAB));
                machine.Run(20);
                // The microSPARC keeps a store the bus failed in its asynchronous fault status register (Table 10.1).
                uint kept = machine is Sun4mMachine ? 0 : cpu.State.AsiRead!(AsyncFaultStatus, PhysicalMemory, 4);
                return $"PC {cpu.State.PC:X8} fault {kept:X8} interrupt level {cpu.PendingInterruptLevel} clock {machine.DeviceScheduler!.CurrentTick}";
            }
        }

        /// <summary>
        /// The same on the SPARCstation 10 and 20 in the SBus space, which only a page of the MMU leads to.
        /// </summary>
        [Test]
        public void ADebuggerWrite_ThatTheSbusRefuses_IsLost(
            [Values("ss10", "ss20")] string model,
            [Values(0xEF0400u /* the DMA2, whose registers take no byte */, 0xE50000u /* nothing there */)] uint page)
        {
            const uint logical = 0x0104_2000;
            MachineBase machine = MachineOfNops(model);
            WriteWord(machine, 0x1000, 0x0000_0201u);
            WriteWord(machine, 0x2004, 0x0000_0301u);
            WriteWord(machine, 0x3004, 0x0000_0401u);
            WriteWord(machine, 0x4008, (page << 8) | 0x0Eu);
            SetMmu(machine, contextTable: 0x100, faultStatus: 0, faultAddress: 0);
            machine.Run(3);

            Assert.DoesNotThrow(() => machine.Cpu.WriteByteForDebugger(logical, 0xAB));
        }

        /// <summary>
        /// The CPU sees the debugger's byte in data and in an instruction its caches already hold.
        /// </summary>
        [Test]
        public void ADebuggerWrite_ReachesTheLinesInTheCaches(
            [Values("ss5", "ss4", "lx", "classic", "ss10", "ss20")] string model, [Values] bool watched)
        {
            MachineBase machine = MachineWithCachesOn(model);
            SPARCCpu cpu = (SPARCCpu)machine.Cpu;
            for (int i = 0; i < SunCachedLoop.Words.Length; i++) WriteWord(machine, 4 * (uint)i, SunCachedLoop.Words[i]);

            SunCachedLoop.SeesDebuggerWrites(machine, cpu, watched);
        }

        /// <summary>
        /// A data breakpoint on a physical address stops at a load or store the data cache answers, and the bus tells
        /// of no more than without it.
        /// </summary>
        [TestCase("ss5")]
        [TestCase("ss4")]
        [TestCase("lx")]
        [TestCase("classic")]
        [TestCase("ss10")]
        [TestCase("ss20")]
        public void APhysicalDataBreakpoint_StopsAtWhatTheCacheAnswers(string model)
        {
            MachineBase machine = MachineWithCachesOn(model);
            // The page is VA 0 on PA 0, cacheable.
            DataBreakpointFormsCheck.Run(machine, machine.Cpu, AccessLoop.ForSparc(0x100, 0x800));
        }

        [TestCase("ss5")]
        [TestCase("ss4")]
        public void TheMmuScope_ShowsTheMapAndTheFaultRegisters_AndChangesNothing(string model)
        {
            Sun4mMicroSparc2Machine machine = (Sun4mMicroSparc2Machine)MachineOfNops(model);
            using DapDebugSession session = new DapDebugSession();
            using DapClient client = Connect(session, machine);
            machine.Mmu.FaultStatus = 0x0000_0126u;
            machine.Mmu.FaultAddress = 0x0040_2000u;

            for (int look = 0; look < 2; look++)
            {
                Dictionary<string, string> mmu = MmuScope(client);
                Assert.That(mmu["SFSR"], Does.StartWith("0x00000126"), "look " + look);
                Assert.That(mmu["SFAR"], Is.EqualTo("0x00402000"));
                Assert.That(mmu["PCR"], Does.Contain("BM"), "boot mode after reset");
                Assert.That(mmu["AFSR"], Is.EqualTo("0x00800000"));
                Assert.That(mmu["MFSR"], Does.StartWith("unknown"), "no request to memory yet: the look says so and does not stop");
            }
            Assert.That(machine.Mmu.FaultStatus, Is.EqualTo(0x0000_0126u), "a guest read of the SFSR clears it, a look must not");
        }

        [TestCase("lx")]
        [TestCase("classic")]
        [TestCase("ss10")]
        [TestCase("ss20")]
        public void TheMmuScope_ShowsTheRegistersAndTranslates_AndChangesNothing(string model)
        {
            MachineBase machine = MachineOfNops(model);
            using DapDebugSession session = new DapDebugSession();
            using DapClient client = Connect(session, machine);
            // Page tables at 1000 (context), 2000, 3000 and 4000: VA 0x01042000 is one page at 0x5000,
            // user read/write, cacheable (SPARC Version 8 manual, Figures H-7 and H-8).
            WriteWord(machine, 0x1000, 0x0000_0201u);
            WriteWord(machine, 0x2004, 0x0000_0301u);
            WriteWord(machine, 0x3004, 0x0000_0401u);
            WriteWord(machine, 0x4008, 0x0000_0586u);
            SetMmu(machine, contextTable: 0x100, faultStatus: 0x126, faultAddress: 0x0040_2000);

            for (int look = 0; look < 2; look++)
            {
                Dictionary<string, string> mmu = MmuScope(client);
                Assert.That(mmu["SFSR"], Does.StartWith("0x00000126"), "look " + look);
                Assert.That(mmu["SFAR"], Is.EqualTo("0x00402000"));
                Assert.That(mmu["Context table pointer"], Is.EqualTo("0x00000100"));

                List<IMmuInspectable> found = MmuInspection.FindAll(machine.Cpu, machine.Bus);
                Assert.That(found, Has.Count.EqualTo(1));
                Assert.That(found[0].MmuEnabled, Is.True);
                Assert.That(found[0].TryTranslateForDebug(0x0104_2123, out MmuTranslationResult result), Is.True, result.Detail);
                Assert.That(result.PhysicalAddress, Is.EqualTo(0x5123));
                Assert.That(found[0].TryTranslateForDebug(0x0104_3000, out result), Is.False);
            }
            Assert.That(ReadWord(machine, 0x4008), Is.EqualTo(0x0000_0586u), "R must stay clear");
            Assert.That(machine.DeviceScheduler!.CurrentTick, Is.Zero);
        }

        /// <summary>
        /// A data breakpoint on a plain address is on the address before the MMU: another page of the same memory does
        /// not stop.
        /// </summary>
        [TestCase("ss5")]
        [TestCase("ss4")]
        [TestCase("lx")]
        [TestCase("classic")]
        [TestCase("ss10")]
        [TestCase("ss20")]
        public void ADataBreakpoint_IsOnTheVirtualAddress(string model)
        {
            const uint logical = 0x0104_2000, sameMemory = 0x0104_3000;
            MachineBase machine = MachineOfNops(model);
            SPARCCpu cpu = (SPARCCpu)machine.Cpu;
            WriteWord(machine, 0x1000, 0x0000_0201u);
            WriteWord(machine, 0x2004, 0x0000_0301u);
            WriteWord(machine, 0x3004, 0x0000_0401u);
            // Both pages are the memory at 0x5000: supervisor and user read, write and execute.
            WriteWord(machine, 0x4008, 0x0000_050Eu);
            WriteWord(machine, 0x400C, 0x0000_050Eu);
            if (machine is Sun4mMicroSparc2Machine board)
            {
                board.Mmu.ProcessorControl = 1;
                board.Mmu.ContextTablePointer = 0x100;
                board.Mmu.WriteRegister(TlbReplacementControl, 63u << 7);
            }
            else
            {
                SetMmu(machine, contextTable: 0x100, faultStatus: 0, faultAddress: 0);
                // The SuperSPARC fetches from the PROM until its control register says otherwise (BT).
                if (machine is Sun4mMachine) cpu.State.AsiWrite!(0, MmuRegisters, 4, 1);
            }

            bool walkHeard = false;
            MemoryAccessedHandler walks = (address, space, _, isWrite, _, _) =>
                walkHeard |= space == MicroSparcMmu.BusSpaceTableWalk && !isWrite && address >= 0x4008 && address < 0x400C;
            machine.Bus.MemoryAccessed += walks;
            LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, cpu, LogicalAccessProgram.ForSparc(logical, logical + 0x100), sameMemory + 0x100);
            machine.Bus.MemoryAccessed -= walks;
            if (machine is Sun4mMicroSparcMachine) Assert.That(walkHeard, Is.True, "the table walk is heard on the bus");

            // The page behind them shows the auxiliary register 1 of the SLAVIO: PA[35:12] stands in bits 31:8.
            const uint chip = 0x0104_4000;
            uint auxiliary = machine is Sun4mMachine ? 0xF180_0000u : 0x7180_0000u;
            WriteWord(machine, 0x4010, (machine is Sun4mMachine ? 0xF000_0000u : 0) | ((auxiliary >> 12) << 8) | 0x0Eu);
            AccessLoop loop = AccessLoop.ForSparc(logical, logical + 0x100, chip);
            Func<uint, uint> toPhysical = address => address < sameMemory ? address - logical + 0x5000 : address - chip + auxiliary;
            LoopOnTheBusCheck.Run(machine, cpu, loop, toPhysical);
            DataBreakpointFormsCheck.Run(machine, cpu, loop, toPhysical);
        }

        [Test]
        public void LookingAtMemory_DoesNotChangeHowLongTheNextInstructionsTake()
        {
            // The LX's memory answers sooner while it stays in the page of the last request, so a
            // debugger's table walk must not become that last request.
            long quiet = LxTicksAfterALook(look: false);
            Assert.That(LxTicksAfterALook(look: true), Is.EqualTo(quiet));
        }

        /// <summary>
        /// The real SPARCstation 4 PROM stopped in front of its first read of the MFAR: the
        /// registers, the last requests to memory and the pages in the TLB are written to the
        /// test's output.
        /// </summary>
        [Explicit("Runs the real SPARCstation 4 PROM for 224 million instructions; a minute or more")]
        [Test]
        public void Ss4Prom_StopsInFrontOfItsMfarRead()
        {
            Sun4mSS4Machine machine = new Sun4mSS4Machine();
            string folder = Path.Combine(RetroCore.Abstractions.Paths.RetroCorePaths.ResolveUserDataRoot(), "Machines", "Sun4m");
            Assert.That(machine.TryLoadRomFromDirectory(folder), Is.True, "SS4 PROM not in " + folder);
            machine.Reset();
            using DapDebugSession session = new DapDebugSession();
            using DapClient client = Connect(session, machine);
            SetBreakpoint(client, machine, Ss4PhysicalLoad);

            long executed = 0;
            while (executed < 300_000_000)
            {
                executed += machine.Run(1_000_000);
                if (machine.Cpu.StopMode != StopMode.PAUSED) continue;
                if (machine.Sparc.Registers.L0 == MfarAddress) break;
                machine.Cpu.ClearStopMode();
            }

            TestContext.Out.WriteLine($"{executed:N0} instructions");
            Assert.That(Register(client, "PC"), Is.EqualTo(Ss4PhysicalLoad));
            Assert.That(Register(client, "l0"), Is.EqualTo(MfarAddress));
            VariablesResponseBody registers = client.Variables(client.Scopes(0).Scopes[0].VariablesReference);
            for (int i = 0; i < registers.Variables.Count; i++)
            {
                TestContext.Out.WriteLine(registers.Variables[i].Name + " = " + registers.Variables[i].Value);
            }
            Dictionary<string, string> mmu = MmuScope(client);
            foreach (KeyValuePair<string, string> line in mmu) TestContext.Out.WriteLine(line.Key + " = " + line.Value);
            Assert.That(mmu["Memory request -1"], Does.StartWith("Fetch PA 0x01FC1660"));
            Assert.That(mmu["Memory request -2"], Does.StartWith("Walk PA 0x01FEE9B8"), "the fetch's own page table entry");
            Assert.That(mmu["MFAR"], Is.EqualTo("0x01FC1660"));
        }

        // A machine whose PROM is all NOPs, after the given program: the CPU runs up from address 0
        // in boot mode.
        private static MachineBase MachineOfNops(string model, params uint[] program)
        {
            byte[] prom = new byte[512 * 1024];
            for (int i = 0; i < prom.Length; i += 4) prom[i] = (byte)(Nop >> 24);
            for (int i = 0; i < program.Length; i++) BinaryPrimitives.WriteUInt32BigEndian(prom.AsSpan(4 * i), program[i]);
            return model switch
            {
                "ss5" => new Sun4mSs5Machine(prom.AsSpan(0, 256 * 1024).ToArray()),
                "ss4" => new Sun4mSS4Machine(prom),
                "lx" => new Sun4mLxMachine(prom.AsSpan(0, 256 * 1024).ToArray()),
                "classic" => new Sun4mClassicMachine(prom.AsSpan(0, 256 * 1024).ToArray()),
                "ss10" or "ss20" => new Sun4mMachine(model, prom),
                _ => throw new ArgumentException(model),
            };
        }

        /// <summary>
        /// What the cache answers is told to the one who asked for it and not on the bus, and nothing is told twice.
        /// </summary>
        [TestCase("ss5", 1, 1)]
        [TestCase("ss4", 1, 1)]
        // The one line comes in with the first load, or on these two with the first store.
        [TestCase("ss10", 0, 1)]
        [TestCase("ss20", 0, 1)]
        public void WhatTheCacheAnswers_IsNotToldOnTheBus(string model, int storesOnTheBusEachRound, int loadsOnTheBus)
        {
            const uint data = 0x800;
            const int rounds = 100;
            List<string> without = new List<string>();
            List<string> with = new List<string>();
            int storesOnTheBus = 0, loads = 0, stores = 0;
            foreach (bool watched in new[] { false, true })
            {
                MachineBase machine = MachineWithCachesOn(model);
                // SETHI 0,%g1 ; ST %g0,[%g1+data] ; LD [%g1+data],%g3 ; BA,A back.
                uint[] program = { 0x0300_0000u, 0xC020_6000u | data, 0xC600_6000u | data, 0x30BF_FFFDu };
                for (int i = 0; i < program.Length; i++) WriteWord(machine, 0x100 + (4 * (uint)i), program[i]);
                Assert.That(machine.Cpu.TryGotoAddress(0x100, out _), Is.True);
                List<string> told = watched ? with : without;
                machine.Bus.MemoryAccessed += (address, space, value, write, _, _) =>
                {
                    told.Add($"{address:X}/{space}={value:X2} {write}");
                    if (watched && write && address == data) storesOnTheBus++;
                };
                if (watched)
                {
                    machine.Cpu.WatchCachedAccesses((address, _, _, write, _, _) =>
                    {
                        if (address != data) return;
                        if (write) stores++;
                        else loads++;
                    });
                }
                // The skipped instruction behind BA,A takes its place in the count too.
                machine.Run(rounds * (program.Length + 1));
            }
            Assert.That(with, Is.EqualTo(without), "on the bus");
            Assert.That(storesOnTheBus, Is.EqualTo(rounds * storesOnTheBusEachRound));
            Assert.That(stores, Is.EqualTo(rounds - storesOnTheBus));
            Assert.That(loads, Is.InRange(rounds - loadsOnTheBus, rounds));
        }

        // VA 0 to 0xFFF is memory at PA 0, cacheable, with the MMU and both caches on.
        private static MachineBase MachineWithCachesOn(string model)
        {
            const uint contextTable = 0x0010_1000;
            const uint cacheablePage = 0x8E;           // C, ACC 3 (all rights), a page: SPARC V8, Figure H-8
            const uint cachesAndMmuOn = 0x0301;        // IE, DE and E, the same bits on all three processors
            MachineBase machine = MachineOfNops(model);
            SPARCCpu cpu = (SPARCCpu)machine.Cpu;
            WriteWord(machine, contextTable, 0x0001_0201u);
            WriteWord(machine, 0x0010_2000, 0x0001_0301u);
            WriteWord(machine, 0x0010_3000, 0x0001_0401u);
            WriteWord(machine, 0x0010_4000, cacheablePage);
            if (model is "ss10" or "ss20")
            {
                // Tags, use bits and lock bits are undefined until a flash clear (Viking manual 4.7.6.1, 4.8.6.1).
                foreach (uint type in new uint[] { 0, 0x8000_0000u })
                {
                    cpu.State.AsiWrite!(type, 0x36, 4, 0);
                    cpu.State.AsiWrite!(type, 0x37, 4, 0);
                }
            }
            if (model is "ss5" or "ss4")
            {
                cpu.State.AsiWrite!(0x1000, 0x04, 4, 63u << 7);   // TRCR, WP 63: its reset value is not given (page 89)
            }
            cpu.State.AsiWrite!(0x100, 0x04, 4, contextTable >> 4);
            cpu.State.AsiWrite!(0, 0x04, 4, cachesAndMmuOn);
            return machine;
        }

        // Sets the MMU registers without a guest store; the MMU is on.
        private static void SetMmu(MachineBase machine, uint contextTable, uint faultStatus, uint faultAddress)
        {
            if (machine is Sun4mMicroSparcMachine board)
            {
                board.Mmu.ProcessorControl = 1;
                board.Mmu.ContextTablePointer = contextTable;
                board.Mmu.FaultStatus = faultStatus;
                board.Mmu.FaultAddress = faultAddress;
                return;
            }
            Srmmu mmu = ((Sun4mMachine)machine).Mmu;
            mmu.ControlRegister = 1;
            mmu.ContextTablePointer = contextTable;
            mmu.FaultStatus = faultStatus;
            mmu.FaultAddress = faultAddress;
        }

        // Runs a loop of loads out of one memory page, with or without a debugger read in between
        // whose page tables lie in another.
        private static long LxTicksAfterALook(bool look)
        {
            Sun4mLxMachine machine = (Sun4mLxMachine)MachineOfNops("lx");
            WriteWord(machine, 0x0010_1000, 0x0001_0201u);
            WriteWord(machine, 0x0010_2000, 0x0001_0301u);
            WriteWord(machine, 0x0010_3000, 0x0001_0401u);
            for (uint page = 0; page < 4; page++) WriteWord(machine, 0x0010_4000 + (4 * page), (page << 8) | 0x0Eu);
            for (uint a = 0; a < 0x1000; a += 4) WriteWord(machine, a, Nop);
            SetMmu(machine, contextTable: 0x1_0100, faultStatus: 0, faultAddress: 0);
            machine.Run(20);
            if (look) machine.Sparc.ReadByteForDebugger(0x3000);
            machine.Run(1);
            return machine.DeviceScheduler!.CurrentTick;
        }

        private static void WriteWord(MachineBase machine, uint address, uint value) => machine.Bus.WriteMemory32(address, value);

        private static uint ReadWord(MachineBase machine, uint address) => machine.Bus.ReadMemory32(address);

        private static uint PeekWord(CpuBase cpu, uint address)
            => ((uint)cpu.ReadByteForDebugger(address) << 24) | ((uint)cpu.ReadByteForDebugger(address + 1) << 16)
                | ((uint)cpu.ReadByteForDebugger(address + 2) << 8) | cpu.ReadByteForDebugger(address + 3);

        private static DapClient Connect(DapDebugSession session, MachineBase machine)
        {
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();
            return client;
        }

        private static void SetBreakpoint(DapClient client, MachineBase machine, uint address)
        {
            client.SendRequest(DapCommands.SetInstructionBreakpoints, new SetInstructionBreakpointsRequest
            {
                Breakpoints = new List<InstructionBreakpoint>
                {
                    new InstructionBreakpoint { InstructionReference = "0x" + address.ToString("X") },
                },
            });
            machine.Cpu.ClearStopMode();
        }

        private static uint Register(DapClient client, string name)
        {
            VariablesResponseBody registers = client.Variables(client.Scopes(0).Scopes[0].VariablesReference);
            for (int i = 0; i < registers.Variables.Count; i++)
            {
                if (registers.Variables[i].Name == name) return Convert.ToUInt32(registers.Variables[i].Value, 16);
            }
            throw new KeyNotFoundException(name);
        }

        private static Dictionary<string, string> MmuScope(DapClient client)
        {
            ScopesResponseBody scopes = client.Scopes(0);
            for (int i = 0; i < scopes.Scopes.Count; i++)
            {
                if (scopes.Scopes[i].Name != "MMU") continue;
                Dictionary<string, string> lines = new Dictionary<string, string>();
                VariablesResponseBody body = client.Variables(scopes.Scopes[i].VariablesReference);
                for (int v = 0; v < body.Variables.Count; v++) lines[body.Variables[v].Name] = body.Variables[v].Value;
                return lines;
            }
            Assert.Fail("no MMU scope");
            return null!;
        }

        [TestCase("ss5")]
        [TestCase("ss4")]
        [TestCase("lx")]
        [TestCase("classic")]
        [TestCase("ss10")]
        [TestCase("ss20")]
        public void ABreakpoint_StopsTheWholeMachine(string model)
        {
            MachineBase machine = MachineWithCachesOn(model);
            WholeMachineStopsCheck.Run(machine, machine.Cpu, AccessLoop.ForSparc(0x100, 0x800));
        }

        [TestCase("ss5")]
        [TestCase("ss4")]
        [TestCase("lx")]
        [TestCase("classic")]
        [TestCase("ss10")]
        [TestCase("ss20")]
        public void AfterABreakpoint_NothingIsLost(string model)
            => WholeMachineStopsCheck.LosesNothing(() => MachineWithCachesOn(model), AccessLoop.ForSparc(0x100, 0x800));
    }
}
