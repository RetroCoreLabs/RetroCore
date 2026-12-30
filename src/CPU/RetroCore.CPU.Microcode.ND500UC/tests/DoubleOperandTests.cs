//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// Instructions with one 64-bit operand on the new fetch unit. The microprogram moves the most significant
    /// half first and then the least; two flip-flops on control board 1 (5111 sheet 2, 10F) choose the half.
    /// </summary>
    [TestFixture]
    public sealed class DoubleOperandTests
    {
        private const uint Local = 0x2000;
        private const uint One = 0x40400000;                // 1.0, most significant half
        private const uint Two = 0x40800000;

        private static readonly uint[] Cells = [0x40400000, 0x11111110, 0x40800000, 0x22222222, 0x40C00000, 0x33333333];

        // B + 8, three 64-bit values.
        private static OracleState Run(byte[] code, OracleState seed, out uint[] cells, int withOperand = 1)
        {
            seed.B = Local;
            OracleRunner.MemCell[] memory = new OracleRunner.MemCell[Cells.Length];
            for (int i = 0; i < memory.Length; i++)
            {
                memory[i] = new OracleRunner.MemCell(Local + 8 + (uint)(4 * i), 4, Cells[i]);
            }

            long taken = 0;
            OracleState after = OracleRunner.RunMicroOnly(code, seed, memory, memory, out cells,
                microInspect: cpu => taken = cpu.Prefetch.Board.OperandInstructionsTaken);
            Assert.That(taken, Is.EqualTo(withOperand), "instructions with an operand on the new unit");
            return after;
        }

        private static OracleState Seed()
        {
            OracleState seed = new OracleState();
            seed.A[0] = 0x0BAD0001;
            seed.E[0] = 0x0BAD0002;
            seed.A[1] = Two;
            seed.E[1] = 0x12345678;
            return seed;
        }

        /// <summary>D1 := operand: both halves, from each kind of operand.</summary>
        /// <param name="code">The instruction.</param>
        /// <param name="index">R3, the index register.</param>
        /// <param name="most">The most significant half expected.</param>
        /// <param name="least">The least significant half expected.</param>
        [TestCase(new byte[] { 0x14, 0x42 }, 0, 0x40400000u, 0x11111110u, Description = "memory")]
        [TestCase(new byte[] { 0x14, 0xD1 }, 0, 0x40800000u, 0x12345678u, Description = "register")]
        [TestCase(new byte[] { 0x14, 0xCC, 0x40, 0xC0, 0, 0, 1, 2, 3, 4 }, 0, 0x40C00000u, 0x01020304u, Description = "double constant")]
        [TestCase(new byte[] { 0x14, 0xCF, 0x40, 0xC0, 0, 0 }, 0, 0x40C00000u, 0u, Description = "float constant: 32LZ")]
        [TestCase(new byte[] { 0x14, 0x02 }, 0, 0x40800000u, 0u, Description = "short constant: CDF")]
        [TestCase(new byte[] { 0x14, 0xD6, 0x08 }, 1, 0x40800000u, 0x22222222u, Description = "B.8(R3): an index steps 8 bytes, 8.2.2")]
        public void Load(byte[] code, int index, uint most, uint least)
        {
            OracleState seed = Seed();
            seed.X[2] = (uint)index;
            OracleState after = Run(code, seed, out _);
            Assert.That((after.A[0], after.E[0]), Is.EqualTo((most, least)));
        }

        /// <summary>
        /// The first ORD of a 64-bit result writes both halves and the second only the least. The destination
        /// PROMs (5111 sheet 2) do not see XRES, so they choose the same register code for the first word of a
        /// load as for the one word that takes a whole result from the float unit.
        /// </summary>
        [Test]
        public void FirstWordOfALoad_WritesBothHalves()
        {
            OracleRunner.MemCell[] memory =
                [new OracleRunner.MemCell(Local + 8, 4, One), new OracleRunner.MemCell(Local + 12, 4, 0x11111110)];
            OracleState seed = Seed();
            seed.B = Local;
            bool both = false;
            OracleState after = OracleRunner.RunMicroOnly([0x14, 0x42], seed, memory, null, out _,
                microPerTick: cpu => both |= cpu.Regs.Am[0] == One && cpu.Regs.Al[0] == One);
            Assert.That(both, "both halves hold the first word for a moment");
            Assert.That((after.A[0], after.E[0]), Is.EqualTo((One, 0x11111110u)));
        }

        /// <summary>D2 =: B.8 and D2 =: D1.</summary>
        [Test]
        public void Store()
        {
            Run([0x29, 0x42], Seed(), out uint[] cells);
            Assert.That((cells[0], cells[1], cells[2]), Is.EqualTo((Two, 0x12345678u, Cells[2])));
            OracleState after = Run([0x29, 0xD0], Seed(), out cells);
            Assert.That((after.A[0], after.E[0]), Is.EqualTo((Two, 0x12345678u)));
            Assert.That(cells, Is.EqualTo(Cells), "no memory request for a register");
        }

        /// <summary>D2 + operand: the float unit gets both halves in one word.</summary>
        /// <param name="code">The instruction.</param>
        /// <param name="most">The most significant half expected.</param>
        /// <param name="least">The least significant half expected.</param>
        [TestCase(new byte[] { 0x5D, 0xD2 }, 0x40A00000u, 0x00000008u, Description = "2 + (1 + 2^-51): register")]
        [TestCase(new byte[] { 0x5D, 0xCC, 0x40, 0x40, 0, 0, 0, 0, 0, 16 }, 0x40A00000u, 0x00000008u, Description = "constant")]
        [TestCase(new byte[] { 0x5D, 0x01 }, 0x40A00000u, 0u, Description = "short constant")]
        [TestCase(new byte[] { 0x5D, 0x42 }, 0x40A00000u, 0x08888888u, Description = "memory")]
        public void Add(byte[] code, uint most, uint least)
        {
            OracleState seed = Seed();
            seed.E[1] = 0;
            seed.A[2] = One;
            seed.E[2] = 16;
            OracleState after = Run(code, seed, out uint[] cells);
            Assert.That((after.A[1], after.E[1]), Is.EqualTo((most, least)));
            Assert.That(cells, Is.EqualTo(Cells));
        }

        /// <summary>D1 := DESC(B.8 + 24)(R3) and D2 + the same: both halves of the element.</summary>
        [Test]
        public void ThroughADescriptor()
        {
            OracleState seed = Seed();
            seed.B = Local;
            seed.X[2] = 1;
            seed.E[1] = 0;
            OracleRunner.MemCell[] memory =
            [
                new OracleRunner.MemCell(Local + 8, 4, 3), new OracleRunner.MemCell(Local + 12, 4, Local + 0x40),
                new OracleRunner.MemCell(Local + 0x48, 4, One), new OracleRunner.MemCell(Local + 0x4C, 4, 16),
            ];
            OracleState after = OracleRunner.RunMicroOnly([0x14, 0xF2, 0x42], seed, memory, null, out _);
            Assert.That((after.A[0], after.E[0], after.X[2]), Is.EqualTo((One, 16u, 2u)));
            after = OracleRunner.RunMicroOnly([0x5D, 0xF2, 0x42], seed, memory, null, out _);
            Assert.That((after.A[1], after.E[1], after.X[2]), Is.EqualTo((0x40A00000u, 8u, 2u)));
        }

        /// <summary>
        /// The two halves are on two pages and neither is in the address translation table. The instruction starts
        /// again after each miss and gives the right result, with the index of a descriptor stepped once.
        /// </summary>
        /// <param name="code">The instruction code: D1 :=, D1 =:, D1 +, D INCR.</param>
        /// <param name="descriptor">The operand is an element of an array.</param>
        [Test]
        public void HalvesOnTwoPages(
            [Values(0x14, 0x28, 0x5C, 0xFC8B)] int code, [Values(false, true)] bool descriptor)
        {
            CpuND500UC? engine = null;
            OracleState seed = new OracleState { B = descriptor ? Local : 0x27F4 };
            seed.A[0] = Two;
            seed.X[2] = 1;
            OracleRunner.MmuPage[] map = [new OracleRunner.MmuPage(4, 16), new OracleRunner.MmuPage(5, 20)];
            OracleRunner.MemCell[] memory =
            [
                new OracleRunner.MemCell(0x8008, 4, 4), new OracleRunner.MemCell(0x800C, 4, 0x27F4),
                new OracleRunner.MemCell(0x87FC, 4, One), new OracleRunner.MemCell(0xA000, 4, 16),
            ];
            byte[] operand = descriptor ? [0xF2, 0x42] : [0x42];
            byte[] program = code > 0xFF ? [(byte)(code >> 8), (byte)code, .. operand] : [(byte)code, .. operand];
            OracleRunner.Result r = OracleRunner.RunBoth(program, seed, memory, memory, map, microSetup: cpu => engine = cpu);
            Assert.That(r.Micro, Is.Not.Null, r.UnsupportedReason);
            uint most = engine!.Memory!.Read(0x87FC, 4);
            uint least = engine.Memory.Read(0xA000, 4);
            Assert.That(engine.Prefetch.Board.OperandInstructionsTaken, Is.GreaterThan(1), "started again on the new unit");
            Assert.That(r.Micro!.X[2], Is.EqualTo(descriptor ? 2u : 1u), "the index");
            Assert.That((r.Micro.A[0], r.Micro.E[0], most, least), Is.EqualTo(code switch
            {
                0x14 => (One, 16u, One, 16u),
                0x28 => (Two, 0u, Two, 0u),
                0x5C => (0x40A00000u, 8u, One, 16u),
                _ => (Two, 0u, Two, 8u),
            }));
        }

        /// <summary>Clear, store zero, set to one and increment: words that write both halves.</summary>
        [Test]
        public void ClearSetAndIncrement()
        {
            OracleState after = Run([0x8D], Seed(), out _, 0);
            Assert.That((after.A[1], after.E[1]), Is.EqualTo((0u, 0u)), "D2 := 0");
            Run([0x4C, 0x42], Seed(), out uint[] cells);
            Assert.That((cells[0], cells[1], cells[2]), Is.EqualTo((0u, 0u, Cells[2])), "store zero");
            Run([0xFC, 0x89, 0x42], Seed(), out cells);
            Assert.That((cells[0], cells[1], cells[2]), Is.EqualTo((One, 0u, Cells[2])), "set to one");
            after = Run([0xFC, 0x89, 0xD0], Seed(), out _);
            Assert.That((after.A[0], after.E[0]), Is.EqualTo((One, 0u)), "set to one, register");
            Run([0xFC, 0x8B, 0x42], Seed(), out cells);
            Assert.That((cells[0], cells[1], cells[2]), Is.EqualTo((Two, 0x08888888u, Cells[2])), "increment");
        }
    }
}
