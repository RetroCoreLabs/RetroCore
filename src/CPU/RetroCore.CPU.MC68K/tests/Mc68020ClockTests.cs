//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Machines.Base.Scheduler;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// The clocks of a 68020 that reports each access, against the "cache case" of the tables in section 9.2 of
    /// the "MC68020 32-Bit Microprocessor User's Manual" (1984): code from the instruction cache, nothing shared
    /// with the instruction before, a 32-bit bus with cycles of three clocks.
    /// </summary>
    [TestFixture]
    public class Mc68020ClockTests
    {
        private const uint Program = 0x1000;

        private MockSystemBus _bus = null!;
        private MC68KCpu _cpu = null!;

        private sealed class WideMemory : IBusArbiter
        {
            public int RequestBus(uint address, bool isWrite) => 0;

            public bool Is32BitsWide(uint address) => true;
        }

        [SetUp]
        public void SetUp()
        {
            _bus = new MockSystemBus();
            _bus.WriteMemory32(0, 0x8000);
            _bus.WriteMemory32(4, Program);
            _bus.WriteMemory32(0x4004, 0x4090);                              // the module of CALLM, beside the program in the cache
            _cpu = new MC68KCpu(_bus, CpuLevel.M68020, 0x00FFFFFF);
            _cpu.AttachAccessClock(new CpuAccessClock(new DeviceScheduler(14_187_580), new WideMemory()));
            _cpu.Reset();
            MemoryAccess.UpdateInstructionCacheControl(ref _cpu.State, 1);
        }

        // The clocks of one instruction, run a second time so that it is in the cache, after a NOP.
        private int Clocks(int[] words)
        {
            _bus.WriteMemory16(Program, 0x4E71);
            for (int i = 0; i < words.Length; i++) _bus.WriteMemory16(Program + 2 + ((uint)i * 2), (ushort)words[i]);
            int clocks = 0;
            for (int round = 0; round < 2; round++)
            {
                ref CpuState s = ref _cpu.State;
                s.PC = Program;
                s.A0 = 0x4000;
                s.A1 = 0x4100;
                s.D1 = 4;
                s.D2 = 0x20;
                s.NotZFlag = 1;
                _cpu.ExecuteOneSafe();
                clocks = _cpu.ExecuteOneSafe();
            }
            return clocks;
        }

        // Fetch effective address (9.2.1) with ADD.L to a register, 2 clocks (9.2.8).
        [TestCase("ADD.L D1,D2", 0 + 2, 0xD481)]
        [TestCase("ADD.L (A0),D2", 4 + 2, 0xD490)]
        [TestCase("ADD.L (A0)+,D2", 4 + 2, 0xD498)]
        [TestCase("ADD.L -(A0),D2", 5 + 2, 0xD4A0)]
        [TestCase("ADD.L (8,A0),D2", 5 + 2, 0xD4A8, 0x0008)]
        [TestCase("ADD.L $4000.W,D2", 4 + 2, 0xD4B8, 0x4000)]
        [TestCase("ADD.L $4000.L,D2", 4 + 2, 0xD4B9, 0x0000, 0x4000)]
        [TestCase("ADD.W #1,D2", 2 + 2, 0xD47C, 0x0001)]
        [TestCase("ADD.L #1,D2", 4 + 2, 0xD4BC, 0x0000, 0x0001)]
        [TestCase("ADD.L (4,A0,D1.L),D2", 7 + 2, 0xD4B0, 0x1804)]
        // MOVE (9.2.6).
        [TestCase("MOVE.L D1,D2", 2, 0x2401)]
        [TestCase("MOVE.L (A0),D2", 6, 0x2410)]
        [TestCase("MOVE.L (4,A0,D1.L),D2", 9, 0x2430, 0x1804)]
        // Special moves (9.2.7).
        [TestCase("EXG D1,D2", 2, 0xC342)]
        [TestCase("SWAP D1", 4, 0x4841)]
        [TestCase("MOVE USP,A1", 2, 0x4E69)]
        [TestCase("MOVEC VBR,D1", 6, 0x4E7A, 0x1801)]
        [TestCase("MOVEP.W D1,(8,A0)", 11, 0x0388, 0x0008)]
        [TestCase("MOVEP.L D1,(8,A0)", 17, 0x03C8, 0x0008)]
        [TestCase("MOVEP.W (8,A0),D1", 12, 0x0308, 0x0008)]
        [TestCase("MOVEP.L (8,A0),D1", 18, 0x0348, 0x0008)]
        // Arithmetic and logic (9.2.8), immediates (9.2.9).
        [TestCase("AND.L D1,D2", 2, 0xC481)]
        [TestCase("CMPA.L D1,A1", 4, 0xB3C1)]
        [TestCase("MULU.W D1,D2", 27, 0xC4C1)]
        [TestCase("MULU.L D1,D2", 2 + 43, 0x4C01, 0x2002)]
        [TestCase("DIVU.W D1,D2", 44, 0x84C1)]
        [TestCase("DIVS.W D1,D2", 56, 0x85C1)]
        [TestCase("DIVU.L D1,D2", 2 + 78, 0x4C41, 0x2002)]
        [TestCase("DIVS.L D1,D2", 2 + 90, 0x4C41, 0x2802)]
        [TestCase("MOVEQ #1,D2", 2, 0x7401)]
        [TestCase("ADDQ.L #1,D2", 2, 0x5282)]
        [TestCase("ANDI.W #1,D2", 2 + 2, 0x0242, 0x0001)]
        // Decimal and extended (9.2.10).
        [TestCase("ABCD D1,D2", 4, 0xC501)]
        [TestCase("ABCD -(A0),-(A1)", 16, 0xC308)]
        [TestCase("ADDX.L D1,D2", 2, 0xD581)]
        [TestCase("ADDX.L -(A0),-(A1)", 12, 0xD388)]
        [TestCase("CMPM.L (A0)+,(A1)+", 9, 0xB388)]
        // Single operands (9.2.11).
        [TestCase("CLR.L D2", 2, 0x4282)]
        [TestCase("NEG.L D2", 2, 0x4482)]
        [TestCase("NOT.L D2", 2, 0x4682)]
        [TestCase("EXT.L D2", 4, 0x48C2)]
        [TestCase("TST.L D2", 2, 0x4A82)]
        // Shifts (9.2.12).
        [TestCase("LSL.L #1,D2", 4, 0xE38A)]
        [TestCase("LSL.L D1,D2", 6, 0xE3AA)]
        [TestCase("ASL.L #1,D2", 8, 0xE382)]
        [TestCase("ASR.L #1,D2", 6, 0xE282)]
        [TestCase("ROL.L #1,D2", 8, 0xE39A)]
        [TestCase("ROXL.L #1,D2", 12, 0xE392)]
        // Single bits (9.2.13), branches (9.2.15) and control (9.2.16).
        [TestCase("BTST D1,D2", 4, 0x0302)]
        [TestCase("BCHG D1,D2", 4, 0x0342)]
        [TestCase("BRA.B", 6, 0x6004)]
        [TestCase("BEQ.B not taken", 4, 0x6704)]
        [TestCase("BEQ.W not taken", 6, 0x6700, 0x0004)]
        [TestCase("DBF D1", 6, 0x51C9, 0x0004)]
        [TestCase("BSR.B", 7, 0x6104)]
        [TestCase("JMP (A0)", 2 + 4, 0x4ED0)]
        [TestCase("JSR (A0)", 2 + 5, 0x4E90)]
        [TestCase("LEA (A0),A1", 2 + 2, 0x43D0)]
        [TestCase("PEA (A0)", 2 + 5, 0x4850)]
        [TestCase("LINK.W A1,#8", 5, 0x4E51, 0x0008)]
        [TestCase("UNLK A1", 6, 0x4E59)]
        [TestCase("NOP", 2, 0x4E71)]
        [TestCase("RTS", 10, 0x4E75)]
        // The two of a module, type 0. CALLM adds the fetch of an address behind an immediate word, 4 for (A0) (9.2.2).
        [TestCase("CALLM #0,(A0)", 4 + 30, 0x06D0, 0x0000)]
        [TestCase("RTM D0", 19, 0x06C0)]
        // Operands in memory: fetch (9.2.1), or calculate for CLR and the like (9.2.3), then the operation.
        [TestCase("ADD.L D1,(A0)", 4 + 4, 0xD390)]
        [TestCase("ADDQ.L #1,(A0)", 4 + 4, 0x5290)]
        [TestCase("NOT.L (A0)", 4 + 4, 0x4690)]
        [TestCase("CLR.L (A0)", 2 + 4, 0x4290)]
        [TestCase("TST.L (A0)", 4 + 2, 0x4A90)]
        [TestCase("LSL.W (A0)", 4 + 5, 0xE3D0)]
        [TestCase("ASL.W (A0)", 4 + 6, 0xE1D0)]
        [TestCase("ASR.W (A0)", 4 + 5, 0xE0D0)]
        [TestCase("ROL.W (A0)", 4 + 7, 0xE7D0)]
        [TestCase("BTST D1,(A0)", 4 + 4, 0x0310)]
        [TestCase("BSET D1,(A0)", 4 + 4, 0x03D0)]
        // MOVEM of n registers: 8 + 4n and 4 + 3n (9.2.7), with the calculation of the address behind an
        // immediate word, 2 for (A0) (9.2.4).
        [TestCase("MOVEM.L (A0),3 registers", 2 + 8 + (4 * 3), 0x4CD0, 0x001C)]
        [TestCase("MOVEM.L (A0),8 registers", 2 + 8 + (4 * 8), 0x4CD0, 0x00FF)]
        [TestCase("MOVEM.L 3 registers,(A0)", 2 + 4 + (3 * 3), 0x48D0, 0x001C)]
        public void Instruction_TakesTheClocksOfTheManual(string name, int clocks, params int[] words)
        {
            Assert.That(Clocks(words), Is.EqualTo(clocks), name);
        }

        // Exceptions (9.2.17), and the RTE from a frame of four words (9.2.18).
        [Test]
        public void ExceptionsAndTheReturn_TakeTheClocksOfTheManual()
        {
            const uint Handler = 0x2000;
            for (uint vector = 7; vector < 48; vector++) _bus.WriteMemory32(vector * 4, Handler);
            _bus.WriteMemory16(Handler, 0x4E71);
            _bus.WriteMemory16(Handler + 2, 0x4E73);
            _bus.WriteMemory16(Program + 2, 0x4E71);

            // A first round puts the handler and the program in the cache.
            int[] clocks = new int[3];
            for (int round = 0; round < 2; round++)
            {
                clocks[0] = StepAt(Program, 0x4E40);
                _cpu.ExecuteOneSafe();
                clocks[1] = _cpu.ExecuteOneSafe();
                _cpu.ExecuteOneSafe();
            }
            Assert.That(clocks[0], Is.EqualTo(20), "TRAP #0");
            Assert.That(clocks[1], Is.EqualTo(21), "RTE");

            _cpu.State.VFlag = 0x80;
            StepAt(Program + 8, 0x4E76);
            _cpu.State.SSP = 0x8000;
            _cpu.State.VFlag = 0x80;
            Assert.That(StepAt(Program + 8, 0x4E76), Is.EqualTo(25), "TRAPV");

            _cpu.State.SSP = 0x8000;
            _cpu.State.InterruptMask = 0;
            _cpu.PendingInterruptLevel = 2;
            Assert.That(_cpu.ExecuteOneSafe(), Is.EqualTo(26), "interrupt");
        }

        private int StepAt(uint address, ushort opcode)
        {
            _bus.WriteMemory16(address, opcode);
            _cpu.State.PC = address;
            return _cpu.ExecuteOneSafe();
        }
    }
}
