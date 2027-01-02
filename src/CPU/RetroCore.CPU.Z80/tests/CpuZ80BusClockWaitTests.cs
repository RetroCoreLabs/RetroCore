//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.CPU.Z80.Tests
{
    /// <summary>
    /// What a wait does to an instruction, when the bytes move inside a cycle, and that a Z80 with a clock that
    /// never makes it wait does the same as one without a clock.
    /// </summary>
    /// <remarks>
    /// Timing of the cycles: Zilog, "Z80 CPU User Manual", UM008011-0816, "Timing", p. 7 to 15.
    /// </remarks>
    [TestFixture]
    public class CpuZ80BusClockWaitTests
    {
        private const int Pc = 0x8000;
        private const int Hl = 0x4123;

        private RecordingBusClock _clock = null!;
        private TimedTestBus _bus = null!;
        private CpuZ80 _cpu = null!;

        [SetUp]
        public void SetUp()
        {
            _clock = new RecordingBusClock();
            _bus = new TimedTestBus(_clock);
            _cpu = new CpuZ80(_bus);
            _cpu.Reset();
            _cpu.AttachBusClock(_clock);
            _cpu.Registers.PC = Pc;
            _cpu.Registers.SP = 0xF000;
            _cpu.Registers.H = Hl >> 8;
            _cpu.Registers.L = Hl & 0xFF;
        }

        // ---- When the bytes move ----

        [Test]
        public void OpcodeFetch_TakesTheByteAfterTwoTStates()
        {
            // Zilog p. 8: "The CPU samples the data from the memory space on the data bus with the rising edge of the
            // clock of state T3", so when T1 and T2 have passed.
            Run(0x00);

            AssertAccess(0, 'r', Pc, 2);
        }

        [Test]
        public void MemoryRead_TakesTheByteInItsLastTState()
        {
            // Zilog p. 9, figure 6: the byte of a memory read is taken in T3. LD A,(HL): fetch 4, then the read.
            Run(0x7E);

            AssertAccess(1, 'r', Hl, 4 + 3);
        }

        [Test]
        public void MemoryWrite_WritesInTheSecondTState()
        {
            // Zilog p. 9, figure 6: WR falls in T2 of a memory write. LD (HL),A: fetch 4, then the write.
            Run(0x77);

            AssertAccess(1, 'w', Hl, 4 + 2);
        }

        [Test]
        public void PortRead_TakesTheByteInItsLastTState()
        {
            // Zilog p. 10, 11, figure 7: T1, T2, TW, T3, and the byte is taken in T3. IN A,(n): 4 + 3, then the port.
            Run(0xDB, 0xFE);

            AssertAccess(2, 'i', 0x00FE, 4 + 3 + 4);
        }

        [Test]
        public void PortWrite_WritesInTheSecondTState()
        {
            // Zilog p. 10, 11, figure 7: WR falls in T2 of a port write. OUT (n),A: 4 + 3, then the port.
            Run(0xD3, 0xFE);

            AssertAccess(2, 'o', 0x00FE, 4 + 3 + 2);
        }

        // ---- Waits ----

        [Test]
        public void WaitBeforeAMemoryWrite_MovesTheWriteAndAllThatFollows()
        {
            // LD (nn),HL: fetch at 0, reads at 4 and 7, writes at 10 and 13, 16 T-states (Zilog p. 107). The clock is
            // told of the fetch, the refresh, two reads and then the first write: cycle 4. Three T-states of wait
            // there.
            _clock.WaitAt(4, 3);

            int tStates = Run(0x22, 0x55, 0x44);

            Assert.That(_clock.Kinds[4], Is.EqualTo(Z80BusCycle.MemoryWrite));
            Assert.That(_clock.Starts[4], Is.EqualTo(10), "the write is told at the same T-state as without a wait");
            Assert.That(_clock.Starts[5], Is.EqualTo(13 + 3), "the second write is three T-states late");
            Assert.That(tStates, Is.EqualTo(16 + 3));
            AssertAccess(3, 'w', 0x4455, 10 + 3 + 2);
            AssertAccess(4, 'w', 0x4456, 13 + 3 + 2);
        }

        [Test]
        public void WaitBeforeTheOpcodeFetch_MovesTheWholeInstruction()
        {
            _clock.WaitAt(0, 6);

            int tStates = Run(0x7E);

            Assert.That(_clock.Starts[0], Is.EqualTo(0));
            Assert.That(_clock.Starts[1], Is.EqualTo(6 + 2), "refresh part");
            Assert.That(_clock.Starts[2], Is.EqualTo(6 + 4), "memory read");
            Assert.That(tStates, Is.EqualTo(7 + 6));
            AssertAccess(0, 'r', Pc, 6 + 2);
            AssertAccess(1, 'r', Hl, 6 + 4 + 3);
        }

        [Test]
        public void WaitInTheSecondTStateOfAPortWrite_ComesBeforeTheByteIsWritten()
        {
            // OUT (n),A: the port cycle is told at 7 (T1), 8 (T2), 9 (TW) and 10 (T3); they are cycles 3 to 6.
            _clock.WaitAt(4, 5);

            int tStates = Run(0xD3, 0xFE);

            Assert.That(_clock.Kinds[4], Is.EqualTo(Z80BusCycle.PortT2));
            Assert.That(_clock.Starts[4], Is.EqualTo(8));
            Assert.That(_clock.Starts[5], Is.EqualTo(9 + 5), "TW");
            Assert.That(_clock.Starts[6], Is.EqualTo(10 + 5), "T3");
            Assert.That(tStates, Is.EqualTo(11 + 5));
            AssertAccess(2, 'o', 0x00FE, 9 + 5);
        }

        [Test]
        public void WaitInEveryTStateOfAPortRead_AddsUp()
        {
            // IN A,(n): cycles 3 to 6 are the four T-states of the port cycle.
            _clock.WaitAt(3, 1);
            _clock.WaitAt(4, 2);
            _clock.WaitAt(5, 3);
            _clock.WaitAt(6, 4);

            int tStates = Run(0xDB, 0xFE);

            Assert.That(_clock.Starts[3], Is.EqualTo(7));
            Assert.That(_clock.Starts[4], Is.EqualTo(7 + 1 + 1));
            Assert.That(_clock.Starts[5], Is.EqualTo(7 + 1 + 1 + 2 + 1));
            Assert.That(_clock.Starts[6], Is.EqualTo(7 + 1 + 1 + 2 + 1 + 3 + 1));
            Assert.That(tStates, Is.EqualTo(11 + 10));
            AssertAccess(2, 'i', 0x00FE, 11 + 10);
        }

        [Test]
        public void WaitInAnInternalTState_MovesTheOnesAfterIt()
        {
            // INC (HL): fetch 0, refresh 2, read 4, internal 7, write 8; 11 T-states (Zilog p. 167).
            _clock.WaitAt(3, 4);

            int tStates = Run(0x34);

            Assert.That(_clock.Kinds[3], Is.EqualTo(Z80BusCycle.Internal));
            Assert.That(_clock.Starts[3], Is.EqualTo(7));
            Assert.That(_clock.Starts[4], Is.EqualTo(8 + 4));
            Assert.That(tStates, Is.EqualTo(11 + 4));
            AssertAccess(2, 'w', Hl, 8 + 4 + 2);
        }

        [Test]
        public void Waits_AreAddedToTheCyclesTheCpuCounts()
        {
            _clock.WaitAt(0, 6);
            long before = _cpu.TotalCycles;

            Run(0x00);

            Assert.That(_cpu.TotalCycles - before, Is.EqualTo(4 + 6));
            Assert.That(_clock.Now, Is.EqualTo(4 + 6), "all of them were told to the clock");
        }

        // ---- With and without a clock ----

        [Test]
        public void EveryOpcode_WithAClockThatNeverWaits_DoesWhatItDoesWithoutAClock()
        {
            // Every opcode of all seven tables, in four states that take both sides of each condition and each
            // repeat. The length without a clock is the table of the instruction set, which its own tests compare
            // with Zilog; with a clock it is the sum of the cycles that were run.
            CpuZ80TestFixture.TestBus plainBus = new CpuZ80TestFixture.TestBus();
            CpuZ80TestFixture.TestBus clockedBus = new CpuZ80TestFixture.TestBus();
            CpuZ80 plain = new CpuZ80(plainBus);
            CpuZ80 clocked = new CpuZ80(clockedBus);
            RecordingBusClock clock = new RecordingBusClock();
            clocked.AttachBusClock(clock);
            byte[] program = new byte[6];
            int compared = 0;

            for (int prefix = 0; prefix < 7; prefix++)
            {
                for (int opcode = 0; opcode < 256; opcode++)
                {
                    int length = Assemble(program, prefix, (byte)opcode);
                    for (int state = 0; state < 4; state++)
                    {
                        Prepare(plain, plainBus, program, length, state);
                        Prepare(clocked, clockedBus, program, length, state);
                        clock.Clear();

                        int plainTStates = plain.ExecuteOne();
                        int clockedTStates = clocked.ExecuteOne();

                        string what = "table " + prefix + ", opcode " + opcode.ToString("X2") + ", state " + state;
                        Assert.That(clockedTStates, Is.EqualTo(plainTStates), "T-states, " + what);
                        Assert.That(clock.Now, Is.EqualTo(plainTStates), "T-states told to the clock, " + what);
                        AssertSameRegisters(clocked, plain, what);
                        Assert.That(clockedBus.Memory.AsSpan().SequenceEqual(plainBus.Memory), Is.True, "memory, " + what);
                        Assert.That(clockedBus.LastIoPort, Is.EqualTo(plainBus.LastIoPort), "port, " + what);
                        Assert.That(clockedBus.LastIoValue, Is.EqualTo(plainBus.LastIoValue), "port value, " + what);
                        compared++;
                    }
                }
            }

            Assert.That(compared, Is.EqualTo(7 * 256 * 4));
        }

        [Test]
        public void Interrupts_WithAClockThatNeverWaits_AreAsLongAsWithoutAClock()
        {
            // Zilog p. 13: NMI 11; p. 19: mode 0 with RST 13, mode 1 13; p. 20: mode 2 19.
            int[] expected = { 11, 13, 13, 19 };
            for (int kind = 0; kind < 4; kind++)
            {
                for (int withClock = 0; withClock < 2; withClock++)
                {
                    CpuZ80TestFixture.TestBus bus = new CpuZ80TestFixture.TestBus();
                    CpuZ80 cpu = new CpuZ80(bus);
                    cpu.Reset();
                    if (withClock == 1) cpu.AttachBusClock(new RecordingBusClock());
                    cpu.Registers.PC = Pc;
                    cpu.Registers.SP = 0xF000;
                    cpu.Registers.IFF1 = true;
                    cpu.Registers.I = 0x3F;
                    bus.Memory[0x3FFE] = 0x00;
                    bus.Memory[0x3FFF] = 0x90;
                    if (kind == 0)
                    {
                        cpu.SetNMI();
                    }
                    else
                    {
                        cpu.Registers.InterruptMode = kind == 1 ? InterruptMode.Mode0 : kind == 2 ? InterruptMode.Mode1 : InterruptMode.Mode2;
                        cpu.SetINT(0xFF);
                    }

                    int tStates = cpu.ExecuteOne();

                    string what = "kind " + kind + (withClock == 1 ? " with a clock" : " without a clock");
                    Assert.That(tStates, Is.EqualTo(expected[kind]), what);
                    Assert.That(cpu.Registers.PC, Is.EqualTo(kind == 0 ? 0x0066 : kind == 3 ? 0x9000 : 0x0038), what);
                    Assert.That(cpu.Registers.SP, Is.EqualTo(0xEFFE), what);
                    Assert.That(bus.Memory[0xEFFF], Is.EqualTo(Pc >> 8), what);
                    Assert.That(bus.Memory[0xEFFE], Is.EqualTo(Pc & 0xFF), what);
                }
            }
        }

        [Test]
        public void PrefixBeforeATakenJump_WithoutAClock_CountsThePrefixToo()
        {
            // Sinclair Wiki, "Contended memory", note under "Instruction breakdown": "a DD or FD prefix on an
            // instruction which does not involve HL just adds an initial pc:4". DJNZ that jumps is 13 (Zilog p. 278),
            // JR Z that jumps 12 (p. 271), CALL Z that calls 17 (p. 283), RET Z that returns 11 (p. 287).
            _cpu.AttachBusClock(null);
            _cpu.Registers.F = Z80Flags.Z;
            _cpu.Registers.B = 2;

            Assert.That(RunAt(Pc, 0xDD, 0x10, 0x10), Is.EqualTo(4 + 13), "DJNZ");
            Assert.That(RunAt(Pc, 0xFD, 0x28, 0x10), Is.EqualTo(4 + 12), "JR Z");
            Assert.That(RunAt(Pc, 0xDD, 0xCC, 0x00, 0x90), Is.EqualTo(4 + 17), "CALL Z");
            Assert.That(RunAt(Pc, 0xFD, 0xC8), Is.EqualTo(4 + 11), "RET Z");
        }

        [Test]
        public void TheEndOfEveryInstruction_IsToldOnce_WithAllItsTStates()
        {
            // LD A,(HL) is 7 T-states (Zilog p. 75), PUSH BC 11 (p. 115), DJNZ that jumps 13 (p. 278).
            _cpu.Registers.B = 2;

            int first = Run(0x7E, 0xC5, 0x10, 0x00);
            Assert.That(_clock.Ends, Is.EqualTo(1));
            Assert.That(_clock.Now, Is.EqualTo(first).And.EqualTo(7));

            int second = _cpu.ExecuteOne();
            Assert.That(_clock.Ends, Is.EqualTo(2));
            Assert.That(_clock.Now, Is.EqualTo(7 + second).And.EqualTo(7 + 11));

            int third = _cpu.ExecuteOne();
            Assert.That(_clock.Ends, Is.EqualTo(3));
            Assert.That(_clock.Now, Is.EqualTo(18 + third).And.EqualTo(18 + 13));
        }

        [Test]
        public void DetachedClock_IsNotToldAnyMore()
        {
            _cpu.AttachBusClock(null);

            int tStates = Run(0x7E);

            Assert.That(tStates, Is.EqualTo(7));
            Assert.That(_clock.Count, Is.Zero);
            Assert.That(_bus.Count, Is.EqualTo(2));
        }

        private static int Assemble(byte[] program, int prefix, byte opcode)
        {
            int n = 0;
            switch (prefix)
            {
                case 1: program[n++] = 0xCB; break;
                case 2: program[n++] = 0xDD; break;
                case 3: program[n++] = 0xED; break;
                case 4: program[n++] = 0xFD; break;
                case 5: program[n++] = 0xDD; program[n++] = 0xCB; program[n++] = 0x05; break;
                case 6: program[n++] = 0xFD; program[n++] = 0xCB; program[n++] = 0xFB; break;
            }
            program[n++] = opcode;
            program[n++] = 0x05;
            program[n++] = 0x90;
            return n;
        }

        // The same start for both CPUs: memory with a byte pattern, the program at Pc, and registers that point into
        // memory. The states differ in the flags, in B and C (so DJNZ and the repeats go both ways) and in A (so a
        // search finds its byte or does not).
        private static void Prepare(CpuZ80 cpu, CpuZ80TestFixture.TestBus bus, byte[] program, int length, int state)
        {
            byte[] memory = bus.Memory;
            for (int n = 0; n < memory.Length; n++) memory[n] = (byte)((n * 7) + 3);
            for (int n = 0; n < length; n++) memory[Pc + n] = program[n];
            bus.LastIoPort = 0;
            bus.LastIoValue = 0;
            bus.IoReadValue = 0x5A;

            cpu.Reset();
            cpu.Registers.PC = Pc;
            cpu.Registers.SP = 0xF000;
            cpu.Registers.H = Hl >> 8;
            cpu.Registers.L = Hl & 0xFF;
            cpu.Registers.D = 0x52;
            cpu.Registers.E = 0x34;
            cpu.Registers.IX = 0x6000;
            cpu.Registers.IY = 0x7000;
            cpu.Registers.I = 0x3F;
            cpu.Registers.R = 0x10;
            cpu.Registers.F = (state & 1) == 0 ? Z80Flags.None : (Z80Flags)0xFF;
            cpu.Registers.B = (byte)((state & 2) == 0 ? 1 : 0);
            cpu.Registers.C = (byte)((state & 2) == 0 ? 0 : 1);
            cpu.Registers.A = (state & 1) == 0 ? (byte)0x12 : memory[Hl];
        }

        private static void AssertSameRegisters(CpuZ80 clocked, CpuZ80 plain, string what)
        {
            Z80Registers a = clocked.Registers;
            Z80Registers b = plain.Registers;
            Assert.That(a.PC, Is.EqualTo(b.PC), "PC, " + what);
            Assert.That(a.SP, Is.EqualTo(b.SP), "SP, " + what);
            Assert.That(a.A, Is.EqualTo(b.A), "A, " + what);
            Assert.That(a.F, Is.EqualTo(b.F), "F, " + what);
            Assert.That(a.B, Is.EqualTo(b.B), "B, " + what);
            Assert.That(a.C, Is.EqualTo(b.C), "C, " + what);
            Assert.That(a.D, Is.EqualTo(b.D), "D, " + what);
            Assert.That(a.E, Is.EqualTo(b.E), "E, " + what);
            Assert.That(a.H, Is.EqualTo(b.H), "H, " + what);
            Assert.That(a.L, Is.EqualTo(b.L), "L, " + what);
            Assert.That(a.IX, Is.EqualTo(b.IX), "IX, " + what);
            Assert.That(a.IY, Is.EqualTo(b.IY), "IY, " + what);
            Assert.That(a.I, Is.EqualTo(b.I), "I, " + what);
            Assert.That(a.R, Is.EqualTo(b.R), "R, " + what);
            Assert.That(a.IFF1, Is.EqualTo(b.IFF1), "IFF1, " + what);
            Assert.That(a.IFF2, Is.EqualTo(b.IFF2), "IFF2, " + what);
            Assert.That(a.InterruptMode, Is.EqualTo(b.InterruptMode), "interrupt mode, " + what);
            Assert.That(a.State.IsHalted, Is.EqualTo(b.State.IsHalted), "halted, " + what);
            Assert.That(a.State.IntHeldForOneInstruction, Is.EqualTo(b.State.IntHeldForOneInstruction), "interrupt held, " + what);
        }

        private int RunAt(int address, params byte[] program)
        {
            _cpu.Registers.PC = (uint)address;
            return Run(program);
        }

        private int Run(params byte[] program)
        {
            for (int n = 0; n < program.Length; n++) _bus.Memory[Pc + n] = program[n];
            _clock.Clear();
            _bus.Clear();
            return _cpu.ExecuteOne();
        }

        private void AssertAccess(int index, char kind, int address, int time)
        {
            Assert.That(_bus.Count, Is.GreaterThan(index), "number of accesses");
            Assert.That(_bus.Kinds[index], Is.EqualTo(kind), "kind of access " + index);
            Assert.That(_bus.Addresses[index], Is.EqualTo(address), "address of access " + index);
            Assert.That(_bus.Times[index], Is.EqualTo(time), "T-states passed at access " + index);
        }
    }
}
