//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests
{
    /// <summary>
    /// The clocks a 486 waits for a board memory of 3-2-2-2 clocks a burst and 3 clocks a write: its cache,
    /// its write buffers and the bits and instructions that switch the cache off.
    /// </summary>
    /// <remarks>
    /// The rules are those of the Embedded Intel486 Processor Family Developer's Manual (273021-001, 1997),
    /// sections 3.1.4, 7.2 to 7.5, 9.4 and 12.3.1. The programs are MOV AX,[n] and MOV [n],AX, 1 clock
    /// each when the cache helps.
    /// </remarks>
    [TestFixture]
    public sealed class MemoryClock486Tests
    {
        private const uint CodeBase = 0x10000;
        private const uint DataBase = 0x20000;
        private const uint CacheOff = 0x60000010u;
        private const uint CacheOn = 0x00000010u;

        private sealed class Board : IMemoryBusTiming, IIoBusTiming
        {
            internal bool Cacheable = true;
            internal int Reads;
            internal int Writes;

            public MemoryReadCycle ReadCycle(uint address)
            {
                Reads++;
                return new MemoryReadCycle(3, 2, Cacheable);
            }

            public int WriteClocks(uint address)
            {
                Writes++;
                return 3;
            }

            public int IoAccessClocks(ushort port, int bytes, long startClock) => 10;
        }

        private static Cpu8086 MakeCpu(Board board, CpuLevel level, params byte[] code)
        {
            var bus = new TestBus();
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[(int)CodeBase + i] = code[i];
            }
            var cpu = new Cpu8086(bus, level) { MemoryBusTiming = board };
            cpu.Reset();
            cpu.Registers.State.CR0 = CacheOn;
            cpu.Registers.CS = (ushort)(CodeBase >> 4);
            cpu.Registers.State.CsShadowSelector = cpu.Registers.CS;
            cpu.Registers.State.CsBase = CodeBase;
            cpu.Registers.State.CsLimit = 0xFFFF;
            cpu.Registers.DS = (ushort)(DataBase >> 4);
            cpu.Registers.IP = 0;
            return cpu;
        }

        // Runs a program once, so its code is in the cache and the bus is free again, and goes back to its start.
        private static void RunOnce(Cpu8086 cpu, int instructions)
        {
            Run(cpu, instructions);
            cpu.Registers.IP = 0x100;
            Run(cpu, 32);
            cpu.Registers.IP = 0;
        }

        private static int[] Run(Cpu8086 cpu, int instructions)
        {
            var clocks = new int[instructions];
            for (int i = 0; i < instructions; i++)
            {
                clocks[i] = cpu.ExecuteOne();
            }
            return clocks;
        }

        // The same instruction a number of times, with 32 NOPs at 100h for RunOnce.
        private static byte[] Repeat(int times, params byte[] instruction)
        {
            var code = new byte[0x120];
            System.Array.Fill(code, (byte)0x90);
            for (int i = 0; i < times * instruction.Length; i++)
            {
                code[i] = instruction[i % instruction.Length];
            }
            return code;
        }

        /// <summary>
        /// A read that is not in the cache waits for the bus and for the first word; the next one for the
        /// rest of the line; the third is a hit.
        /// </summary>
        [Test]
        public void Read_miss_waits_for_the_word_then_for_the_line_then_not()
        {
            Cpu8086 cpu = MakeCpu(new Board(), CpuLevel.Intel80486, Repeat(3, 0xA1, 0x00, 0x00));

            // Code: first word at 3, line complete at 9. Data: starts at 9, first word at 12, complete at 18.
            Assert.That(Run(cpu, 3), Is.EqualTo(new[] { 13, 6, 1 }));
        }

        /// <summary>
        /// Writes go into the four buffers and wait only when all are full.
        /// </summary>
        [Test]
        public void Writes_wait_only_when_the_four_buffers_are_full()
        {
            Cpu8086 cpu = MakeCpu(new Board(), CpuLevel.Intel80486, Repeat(8, 0xA3, 0x00, 0x00));
            RunOnce(cpu, 8);

            // The first goes straight to the bus until 3, the others end at 6, 9, 12, 15. The sixth comes at
            // 5 and waits until 6, the seventh comes at 7 and waits until 9, the eighth from 10 until 12.
            Assert.That(Run(cpu, 8), Is.EqualTo(new[] { 1, 1, 1, 1, 1, 2, 3, 3 }));
        }

        /// <summary>
        /// A read miss goes ahead of buffered writes that are cache hits, and behind them when one is a miss.
        /// </summary>
        /// <param name="writesHit">True when the line written is in the cache.</param>
        /// <param name="readClocks">Clocks of the read after three writes.</param>
        [TestCase(true, 4)]     // at 3, the first write ends then; word at 6
        [TestCase(false, 10)]   // the third write ends at 9; word at 12
        public void Read_miss_passes_writes_that_are_hits(bool writesHit, int readClocks)
        {
            byte[] code = Repeat(3, 0xA3, 0x00, 0x00);
            new byte[] { 0xA1, 0x00, 0x10 }.CopyTo(code, 9);
            Cpu8086 cpu = MakeCpu(new Board(), CpuLevel.Intel80486, code);
            RunOnce(cpu, 4);
            cpu.InvalidateCacheLine(DataBase + 0x1000);
            if (writesHit)
            {
                cpu.Registers.IP = 0x100;
                ReadIntoCache(cpu, 0x0000);
            }

            int[] clocks = Run(cpu, 4);

            Assert.That(clocks[3], Is.EqualTo(readClocks));
        }

        // Reads a word of the data segment through the core's own path and lets the bus come to rest.
        private static void ReadIntoCache(Cpu8086 cpu, ushort offset)
        {
            cpu.Registers.State.ActiveSegment = cpu.Registers.DS;
            Translation.SegmentRegisterIndex.Use(ref cpu.Registers.State, Translation.SegmentRegisterIndex.Ds);
            MemoryAccess.ReadWord(ref cpu.Registers.State, offset);
            Run(cpu, 32);
            cpu.Registers.IP = 0;
        }

        /// <summary>
        /// With CR0 bits CD and NW set after a reset nothing is kept and no write is buffered.
        /// </summary>
        [Test]
        public void Cache_off_every_access_goes_to_the_bus()
        {
            var board = new Board();
            Cpu8086 cpu = MakeCpu(board, CpuLevel.Intel80486, Repeat(4, 0xA1, 0x00, 0x00));
            cpu.Registers.State.CR0 = CacheOff;
            Run(cpu, 1);

            Assert.That(Run(cpu, 3), Is.EqualTo(new[] { 4, 4, 4 }));
            Assert.That(board.Reads, Is.EqualTo(5), "the code block and four reads");
        }

        /// <summary>
        /// INVD, WBINVD and another bus master's write take the line out of the cache.
        /// </summary>
        /// <param name="secondOpcode">08 INVD, 09 WBINVD, 0 a write by another bus master.</param>
        [TestCase(0x08)]
        [TestCase(0x09)]
        [TestCase(0)]
        public void Emptied_line_is_read_again(int secondOpcode)
        {
            var board = new Board();
            byte[] code = Repeat(1, 0xA1, 0x00, 0x00);
            new byte[] { 0x0F, (byte)secondOpcode, 0xA1, 0x00, 0x00 }.CopyTo(code, 3);
            Cpu8086 cpu = MakeCpu(board, CpuLevel.Intel80486, code);
            Run(cpu, 1);
            Assert.That(board.Reads, Is.EqualTo(2));

            if (secondOpcode != 0) Run(cpu, 1);
            else
            {
                cpu.InvalidateCacheLine(DataBase + 6);
                cpu.Registers.IP = 5;
                Assert.That(board.Reads, Is.EqualTo(2));
            }
            int before = board.Reads;
            Run(cpu, 1);

            // Going to IP 5 enters the code block again, which is still in the cache.
            Assert.That(board.Reads, Is.EqualTo(before + 1));
        }

        /// <summary>
        /// The line replaced is the one the set's three bits name: after reading the lines 0, 1, 2, 3 of a set
        /// and 0 again, a fifth line goes over line 2.
        /// </summary>
        [Test]
        public void Fifth_line_of_a_set_replaces_the_least_recently_used_pair_s_older_line()
        {
            var cache = new CycleTiming.InternalCache486();
            const uint Set = 128;
            for (uint i = 0; i < 4; i++) cache.Allocate(5 + i * Set);
            Assert.That(cache.Contains(5), Is.True);

            cache.Allocate(5 + 4 * Set);

            Assert.That(cache.Contains(5 + 2 * Set), Is.False);
            Assert.That(cache.Contains(5) && cache.Contains(5 + Set) && cache.Contains(5 + 3 * Set) && cache.Contains(5 + 4 * Set), Is.True);
        }

        /// <summary>
        /// A dword in real mode is one bus cycle, and two when it lies across a 4-byte limit.
        /// </summary>
        /// <param name="offset">Offset of the dword.</param>
        /// <param name="cycles">Bus cycles.</param>
        [TestCase(0x10, 1)]
        [TestCase(0x12, 2)]
        public void Dword_write_is_one_cycle_or_two(int offset, int cycles)
        {
            var board = new Board();
            Cpu8086 cpu = MakeCpu(board, CpuLevel.Intel80486, 0x66, 0xA3, (byte)offset, 0x00);

            Run(cpu, 1);

            Assert.That(board.Writes, Is.EqualTo(cycles));
        }

        /// <summary>
        /// An OUT waits until the buffered writes are out.
        /// </summary>
        [Test]
        public void Port_access_waits_for_the_buffered_writes()
        {
            byte[] code = Repeat(3, 0xA3, 0x00, 0x00);
            new byte[] { 0xE6, 0x80 }.CopyTo(code, 9);
            var board = new Board();
            Cpu8086 cpu = MakeCpu(board, CpuLevel.Intel80486, code);
            cpu.IoBusTiming = board;
            RunOnce(cpu, 4);

            int withWrites = Run(cpu, 4)[3];
            cpu.Registers.IP = 0x100;
            Run(cpu, 32);
            cpu.Registers.IP = 9;

            // The writes end at 9 and the OUT comes at 3.
            Assert.That(withWrites, Is.EqualTo(cpu.ExecuteOne() + 6));
        }

        /// <summary>
        /// Without the board's timing, and on a 386 with it, memory costs nothing extra.
        /// </summary>
        /// <param name="level">Processor.</param>
        /// <param name="fitted">True when the board gives its timing.</param>
        /// <param name="clocks">Clocks of MOV AX,[0]: 4 on the 386, 1 on the 486.</param>
        [TestCase(CpuLevel.Intel80486, false, 1)]
        [TestCase(CpuLevel.Intel80386, true, 4)]
        public void No_waits_without_a_memory_clock(CpuLevel level, bool fitted, int clocks)
        {
            Cpu8086 cpu = MakeCpu(new Board(), level, 0xA1, 0x00, 0x00);
            if (!fitted) cpu.MemoryBusTiming = null;

            Assert.That(cpu.ExecuteOne(), Is.EqualTo(clocks));
        }
    }
}
