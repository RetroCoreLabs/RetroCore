//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// The board's I/O bus time (<see cref="Cpu8086.IoBusTiming"/>): every port access of IN,
    /// OUT, INS and OUTS asks the board once, with the access width and the clock it starts at,
    /// and the answer is added to the instruction's clock count.
    /// </summary>
    [TestFixture]
    public class IoBusTimingTests
    {
        private const int CodeBase = 0x10000;
        private const int BusClocks = 7;

        /// <summary>
        /// OUT DX,AL is one byte access to DX, and costs the board's clocks on top of its own.
        /// </summary>
        [Test]
        public void OutDxAl_AsksForOneByte_AndAddsTheClocks()
        {
            int plain = Run(new byte[] { 0xEE }, CpuLevel.Intel80486, null, 0x226);
            RecordingTiming timing = new RecordingTiming();
            int timed = Run(new byte[] { 0xEE }, CpuLevel.Intel80486, timing, 0x226);

            Assert.That(timed, Is.EqualTo(plain + BusClocks));
            Assert.That(timing.Ports, Is.EqualTo(new[] { 0x226 }));
            Assert.That(timing.Widths, Is.EqualTo(new[] { 1 }));
        }

        /// <summary>
        /// IN AX,DX is one 2-byte access and IN EAX,DX one 4-byte access: the board, not the
        /// CPU, decides how many bus cycles a width takes.
        /// </summary>
        [Test]
        public void InWordAndDword_AskOnceWithTheirWidth()
        {
            RecordingTiming word = new RecordingTiming();
            Run(new byte[] { 0xED }, CpuLevel.Intel80486, word, 0x1F0);
            RecordingTiming dword = new RecordingTiming();
            Run(new byte[] { 0x66, 0xED }, CpuLevel.Intel80486, dword, 0x1F0);

            Assert.That(word.Widths, Is.EqualTo(new[] { 2 }));
            Assert.That(dword.Widths, Is.EqualTo(new[] { 4 }));
        }

        /// <summary>
        /// REP OUTSB with CX = 3 makes three accesses. Since 2026-11-20 each repetition is its own
        /// ExecuteOne call (an interrupt can come between two), so each access starts at the CPU's
        /// clock count after the repetitions before it: the first at the instruction's first clock,
        /// the next ones that call's clocks later (the CPU's own clocks and the board's). Before,
        /// the three started back to back, the board's clocks apart, as if the CPU took no time
        /// between them.
        /// </summary>
        [Test]
        public void RepOutsb_ChargesEachRepetition_StartingAfterTheLast()
        {
            RecordingTiming timing = new RecordingTiming();
            Cpu8086 cpu = Prepare(new byte[] { 0xF3, 0x6E }, CpuLevel.Intel80486, timing, 0x226);
            cpu.Registers.CX = 3;
            long first = cpu.TotalCycles;
            int part1 = cpu.ExecuteOne();
            int part2 = cpu.ExecuteOne();
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.RepContinuing, Is.False, "three repetitions, three calls");
            Assert.That(timing.Starts, Is.EqualTo(new[] { first, first + part1, first + part1 + part2 }));
        }

        /// <summary>
        /// The start clock is the CPU's running clock count: after an instruction of known cost
        /// the next access starts that many clocks later.
        /// </summary>
        [Test]
        public void StartClock_IsTheCpusClockCount()
        {
            RecordingTiming timing = new RecordingTiming();
            Cpu8086 cpu = Prepare(new byte[] { 0x90, 0xEE }, CpuLevel.Intel80486, timing, 0x226);
            int nop = cpu.ExecuteOne();
            long before = cpu.TotalCycles;
            cpu.ExecuteOne();

            Assert.That(before, Is.GreaterThanOrEqualTo(nop));
            Assert.That(timing.Starts, Is.EqualTo(new[] { before }));
        }

        private static int Run(byte[] code, CpuLevel level, IIoBusTiming? timing, ushort dx)
        {
            return Prepare(code, level, timing, dx).ExecuteOne();
        }

        private static Cpu8086 Prepare(byte[] code, CpuLevel level, IIoBusTiming? timing, ushort dx)
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, level);
            cpu.Reset();
            cpu.IoBusTiming = timing;
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.DX = dx;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[CodeBase + i] = code[i];
            }
            return cpu;
        }

        // Answers every access with BusClocks and keeps what it was asked.
        private sealed class RecordingTiming : IIoBusTiming
        {
            public List<int> Ports { get; } = new List<int>();

            public List<int> Widths { get; } = new List<int>();

            public List<long> Starts { get; } = new List<long>();

            public int IoAccessClocks(ushort port, int bytes, long startClock)
            {
                Ports.Add(port);
                Widths.Add(bytes);
                Starts.Add(startClock);
                return BusClocks;
            }
        }
    }
}
