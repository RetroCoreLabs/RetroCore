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
    /// Operands reached through a descriptor (ND-05.009.4, 8.15). The microwords at 000565B to 000616B do
    /// the work; the hardware branch runs them. The expected values follow from the manual.
    /// </summary>
    [TestFixture]
    public sealed class DescriptorOperandTests
    {
        private const uint Local = 0x2000;
        private const uint Array = Local + 0x40;
        private const uint K = 1u << 8;
        private const uint DescriptorRange = 1u << 25;

        // DESC(B + 8)(R3): the prefix with index register 3, then the address of the descriptor.
        private const byte Desc3 = 0xF2;
        private const byte At = 0x42;

        private static readonly uint[] Elements = [0x01020304, 0x82345678, 0x40400000, 0x44444444];

        private uint _status;
        private long _onNewUnit;

        /// <summary>
        /// Runs one instruction with a descriptor of a given length at B + 8 and four words in the array.
        /// </summary>
        private OracleState Run(byte[] code, uint length, int index, out uint[] array, uint status = 0, uint register = 0)
        {
            OracleState seed = new OracleState { B = Local };
            seed.X[0] = register;
            seed.X[2] = (uint)index;
            OracleRunner.MemCell[] memory =
            [
                new OracleRunner.MemCell(Local + 8, 4, length),
                new OracleRunner.MemCell(Local + 12, 4, Array),
                new OracleRunner.MemCell(Array - 4, 4, 0x55555555),
                new OracleRunner.MemCell(Array, 4, Elements[0]),
                new OracleRunner.MemCell(Array + 4, 4, Elements[1]),
                new OracleRunner.MemCell(Array + 8, 4, Elements[2]),
                new OracleRunner.MemCell(Array + 12, 4, Elements[3]),
            ];
            OracleState after = OracleRunner.RunMicroOnly(code, seed, memory, memory, out uint[] all,
                microSetup: cpu => cpu.Regs.S1 |= status,
                microInspect: cpu =>
                {
                    _status = cpu.Regs.S1;
                    _onNewUnit = cpu.Prefetch.Board.OperandInstructionsTaken;
                });
            array = all[3..];
            Assert.That(_onNewUnit, Is.EqualTo(1), "instructions with an operand on the prefetch board");
            return after;
        }

        /// <summary>
        /// W1 := DESC(B.8)(R3): the element, the index one further, K on the last element, and the
        /// descriptor range bit outside the array. With the trap off the access is still made.
        /// </summary>
        /// <param name="length">Elements in the array.</param>
        /// <param name="index">The index register.</param>
        /// <param name="expected">What is loaded.</param>
        /// <param name="k">K afterwards.</param>
        /// <param name="outside">The descriptor range bit afterwards.</param>
        [TestCase(4u, 0, 0x01020304u, false, false)]
        [TestCase(4u, 1, 0x82345678u, false, false)]
        [TestCase(4u, 3, 0x44444444u, true, false, Description = "the last element")]
        [TestCase(1u, 0, 0x01020304u, true, false, Description = "the only element")]
        [TestCase(3u, 3, 0x44444444u, true, true, Description = "one past the end")]
        [TestCase(1u, 3, 0x44444444u, true, true, Description = "far past the end")]
        [TestCase(0u, 0, 0x01020304u, true, true, Description = "an empty array")]
        [TestCase(4u, -1, 0x55555555u, true, true, Description = "a negative index")]
        public void LoadWord(uint length, int index, uint expected, bool k, bool outside)
        {
            OracleState s = Run([0x0C, Desc3, At], length, index, out _);
            Assert.That((s.X[0], (int)s.X[2]), Is.EqualTo((expected, index + 1)));
            Assert.That(((_status & K) != 0, (_status & DescriptorRange) != 0), Is.EqualTo((k, outside)));
        }

        /// <summary>
        /// "Descriptor addressing may set but never clear the K flag" (ND-05.009.4, 6.5.1), and an access
        /// inside the array resets the descriptor range bit (ND-05.012.01, K,1IFZ).
        /// </summary>
        [Test]
        public void InsideTheArray_KStays_AndTheRangeBitIsReset()
        {
            Run([0x0C, Desc3, At], 4, 0, out _, K | DescriptorRange);
            Assert.That(_status & (K | DescriptorRange), Is.EqualTo(K));
        }

        /// <summary>The index counts elements of the type the instruction gives.</summary>
        /// <param name="code">BY1 :=, H1 :=, F1 :=.</param>
        /// <param name="index">The index register.</param>
        /// <param name="expected">The value loaded.</param>
        [TestCase((byte)0x04, 3, 0x04u)]
        [TestCase((byte)0x04, 4, 0x82u)]
        [TestCase((byte)0x08, 1, 0x0304u)]
        [TestCase((byte)0x10, 2, 0x40400000u)]
        public void LoadOtherTypes(byte code, int index, uint expected)
        {
            OracleState s = Run([code, Desc3, At], 16, index, out _);
            Assert.That((code == 0x10 ? s.A[0] : s.X[0], (int)s.X[2]), Is.EqualTo((expected, index + 1)));
        }

        /// <summary>W1 =: DESC(B.8)(R3) writes one element and steps the index.</summary>
        [Test]
        public void StoreWord()
        {
            OracleState s = Run([0x20, Desc3, At], 4, 1, out uint[] array, register: 0xCAFE0001);
            Assert.That(array, Is.EqualTo(new uint[] { Elements[0], 0xCAFE0001, Elements[2], Elements[3] }));
            Assert.That(s.X[2], Is.EqualTo(2));
        }

        /// <summary>BY1 =: DESC(B.8)(R3) writes one byte.</summary>
        [Test]
        public void StoreByte()
        {
            Run([0x1C, Desc3, At], 16, 5, out uint[] array, register: 0xAB);
            Assert.That(array[1], Is.EqualTo(0x82AB5678));
        }

        /// <summary>W INCR DESC(B.8)(R3) reads and writes the same element and steps the index once.</summary>
        [Test]
        public void IncrementWord()
        {
            OracleState s = Run([0x4F, Desc3, At], 4, 1, out uint[] array);
            Assert.That(array, Is.EqualTo(new uint[] { Elements[0], Elements[1] + 1, Elements[2], Elements[3] }));
            Assert.That(s.X[2], Is.EqualTo(2));
        }

        /// <summary>
        /// W1 LADDR DESC(B.8)(R3): only the address is wanted, so the index is not stepped (8.15).
        /// </summary>
        [Test]
        public void LoadAddress_LeavesTheIndexAlone()
        {
            OracleState s = Run([0xFD, 0x3C, Desc3, At], 4, 2, out _);
            Assert.That((s.X[0], s.X[2]), Is.EqualTo((Array + 8, 2u)));
        }

        /// <summary>
        /// W1 LADDR at and past the end of the array: the address is given all the same with the trap off, K and the descriptor range bit as for a
        /// load, and the index is not stepped.
        /// </summary>
        /// <param name="length">
        /// Elements in the array.
        /// </param>
        /// <param name="k">
        /// K afterwards.
        /// </param>
        /// <param name="outside">
        /// The descriptor range bit afterwards.
        /// </param>
        [TestCase(4u, false, false)]
        [TestCase(3u, true, false)]
        [TestCase(2u, true, true)]
        [TestCase(0u, true, true)]
        public void LoadAddress_AtTheEnd(uint length, bool k, bool outside)
        {
            OracleState s = Run([0xFD, 0x3C, Desc3, At], length, 2, out _);
            Assert.That((s.X[0], s.X[2], (_status & K) != 0, (_status & DescriptorRange) != 0), Is.EqualTo((Array + 8, 2u, k, outside)));
        }

        /// <summary>
        /// The second operand past the end of the array, with the trap off: W MOVE still writes the element and W COMP2 still reads it. The
        /// microprogram has words of its own for an operand that is not the first (000575B with 000613B, 000565B with 000605B).
        /// </summary>
        /// <param name="code">
        /// W MOVE or W COMP2, with R1 as the first operand.
        /// </param>
        /// <param name="length">
        /// Elements in the array; the index is 3.
        /// </param>
        /// <param name="outside">
        /// The descriptor range bit afterwards.
        /// </param>
        [TestCase((byte)0x1A, 4u, false)]
        [TestCase((byte)0x1A, 3u, true)]
        [TestCase((byte)0x2E, 4u, false)]
        [TestCase((byte)0x2E, 3u, true)]
        public void SecondOperand_AtTheEnd(byte code, uint length, bool outside)
        {
            bool move = code == 0x1A;
            uint register = move ? 0xCAFE0001 : Elements[3];
            OracleState s = Run([code, 0xD0, Desc3, At], length, 3, out uint[] array, register: register);
            Assert.That(array, Is.EqualTo(new uint[] { Elements[0], Elements[1], Elements[2], register }));
            Assert.That((s.X[2], (_status & K) != 0, (_status & DescriptorRange) != 0), Is.EqualTo((4u, true, outside)));
            Assert.That((_status & (uint)S1Status.Zero) != 0, Is.EqualTo(!move), "equal");
        }

        /// <summary>
        /// BY SMVTR with its table through a descriptor: an operand that is an address only and not the first (000567B). The table starts at the
        /// element that the index points at, and the index is not stepped.
        /// </summary>
        /// <remarks>
        /// 003621B chooses the condition "the destination is in memory" (DATOP) in the word that asks for the table, and 003623B tests it. The words
        /// for the descriptor run in between and choose the carry, so the microprogram goes to the illegal operand trap.
        /// </remarks>
        [Test]
        public void TableOfAStringMove()
        {
            OracleState seed = new OracleState { B = Local };
            seed.X[2] = 2;
            OracleRunner.MemCell[] memory =
            [
                new OracleRunner.MemCell(Local + 8, 4, 3), new OracleRunner.MemCell(Local + 12, 4, Array),
                new OracleRunner.MemCell(Local + 16, 4, 3), new OracleRunner.MemCell(Local + 20, 4, Array + 8),
                new OracleRunner.MemCell(Local + 24, 4, 300), new OracleRunner.MemCell(Local + 28, 4, 0x3000),
                new OracleRunner.MemCell(Array, 4, 0x01020300), new OracleRunner.MemCell(Array + 8, 4, 0x55555555),
                new OracleRunner.MemCell(0x3000, 4, 0xE0E1E2E3), new OracleRunner.MemCell(0x3004, 4, 0xE4E5E6E7),
            ];
            int words = 0;
            OracleState s = OracleRunner.RunMicroOnly([0xFD, 0x74, 0x42, 0x44, Desc3, 0x46], seed, memory, [new OracleRunner.MemCell(Array + 8, 4, 0)], out uint[] result,
                budgetOverride: 2000, microInspect: cpu => words = cpu.ExecCount[0x177]);      // 000567B
            Assert.That((result[0].ToString("X8"), s.X[0], s.X[1], s.X[2], words), Is.EqualTo(("E3E4E555", 3u, 3u, 2u, 1)));
        }

        /// <summary>
        /// BI1 := and BI1 =: with a bit array. Bits are counted from the left in a byte when indexed
        /// (chapter 10); AB,ORAB loads the bit number from the index (5106 sheet 5).
        /// </summary>
        [TestCase(7, 1u)]
        [TestCase(6, 0u)]
        [TestCase(14, 1u)]
        [TestCase(15, 0u)]
        [TestCase(32, 1u)]
        public void Bits(int index, uint bit)
        {
            OracleState s = Run([0xFC, 0x04, Desc3, At], 128, index, out _);
            Assert.That((s.X[0], (int)s.X[2]), Is.EqualTo((bit, index + 1)), "load");
            s = Run([0xFC, 0x0C, Desc3, At], 128, index, out uint[] array, register: 1 - bit);
            uint[] expected = [Elements[0], Elements[1], Elements[2], Elements[3]];
            expected[index / 32] ^= 0x80000000u >> (index % 32);
            Assert.That(array, Is.EqualTo(expected), "store");
            Assert.That((int)s.X[2], Is.EqualTo(index + 1), "stepped once");
        }

        /// <summary>
        /// With the descriptor range trap enabled the microcode goes to the trap entry 000627B, after it
        /// has stepped the index.
        /// </summary>
        /// <param name="index">The index register, in an array of three.</param>
        /// <param name="trap">The trap is expected.</param>
        [TestCase(2, false)]
        [TestCase(3, true)]
        public void RangeTrap(int index, bool trap)
        {
            bool seen = false;
            uint after = 0;
            try
            {
                Run3(index, cpu =>
                {
                    if (cpu.State.Mpc == 0x197 && !seen)   // 000627B
                    {
                        seen = true;
                        after = cpu.Regs.X[2];
                    }
                });
            }
            catch (System.InvalidOperationException) when (seen)
            {
                // The trap has no handler in this set-up, so the instruction never ends.
            }

            Assert.That((seen, after), Is.EqualTo((trap, trap ? 4u : 0u)));
        }

        /// <summary>
        /// The page of the element is not in the address translation table: the index has been stepped when the
        /// request fails, so the microcode must undo the step before it starts the instruction again.
        /// </summary>
        /// <param name="code">W1 := or W1 =:.</param>
        [TestCase((byte)0x0C)]
        [TestCase((byte)0x20)]
        [TestCase((byte)0x4F)]
        public void PageMissOnTheElement_StepsTheIndexOnce(byte code)
        {
            CpuND500UC? engine = null;
            OracleState seed = new OracleState { B = Local };
            seed.X[0] = 0x0BAD0001;
            seed.X[2] = 1;
            OracleRunner.MmuPage[] map = [new OracleRunner.MmuPage(4, 16), new OracleRunner.MmuPage(5, 20)];
            OracleRunner.MemCell[] memory =
            [
                new OracleRunner.MemCell(0x8008, 4, 4),
                new OracleRunner.MemCell(0x800C, 4, 0x2840),
                new OracleRunner.MemCell(0xA044, 4, 77),
            ];
            OracleRunner.Result r = OracleRunner.RunBoth([code, Desc3, At], seed, memory, memory, map,
                microSetup: cpu => engine = cpu);
            Assert.That(r.Micro, Is.Not.Null, r.UnsupportedReason);
            Assert.That(engine!.ExecCount[0x142F], Is.GreaterThan(0), "the undo at 012057B");
            Assert.That(engine.Prefetch.Board.OperandInstructionsTaken, Is.GreaterThan(1), "started again on the prefetch board");
            uint cell = engine.Memory!.Read(0xA044, 4);
            Assert.That((r.Micro!.X[0], r.Micro.X[2], cell), Is.EqualTo(code switch
            {
                0x0C => (77u, 2u, 77u),
                0x20 => (0x0BAD0001u, 2u, 0x0BAD0001u),
                _ => (0x0BAD0001u, 2u, 78u),
            }));
        }

        /// <summary>
        /// IF ST GO with the bit number in an array of bytes. K is bit 8 of the status and the only one of the two that is set.
        /// </summary>
        /// <param name="index">Element: 8 and 9 are the bit numbers.</param>
        /// <param name="target">P after, from the start of the jump.</param>
        [TestCase(0, 0x10u)]
        [TestCase(1, 5u)]
        public void JumpOnAStatusBit(int index, uint target)
        {
            OracleState seed = new OracleState { B = Local, K = 1 };
            seed.X[2] = (uint)index;
            OracleRunner.MemCell[] memory =
            [
                new OracleRunner.MemCell(Local + 8, 4, 2), new OracleRunner.MemCell(Local + 12, 4, Array),
                new OracleRunner.MemCell(Array, 1, 8), new OracleRunner.MemCell(Array + 1, 1, 9),
            ];
            long jumps = 0;
            OracleState after = OracleRunner.RunMicroOnly([0xFC, 0x7B, Desc3, At, 0x10], seed, memory, null, out _,
                microInspect: cpu => jumps = cpu.Prefetch.Board.JumpsTaken);
            Assert.That((jumps, after.P, after.X[2]), Is.EqualTo((1L, OracleRunner.Program + target, (uint)index + 1)));
        }

        private static void Run3(int index, System.Action<CpuND500UC> perTick)
        {
            OracleState seed = new OracleState { B = Local };
            seed.X[2] = (uint)index;
            OracleRunner.MemCell[] memory = [new OracleRunner.MemCell(Local + 8, 4, 3), new OracleRunner.MemCell(Local + 12, 4, Array)];
            OracleRunner.RunMicroOnly([0x0C, Desc3, At], seed, memory, null, out _,
                microSetup: cpu => cpu.Regs.Te |= DescriptorRange, microPerTick: perTick);
        }

        /// <summary>
        /// The words that step an index count it (IADJ), and an end of operation or an interrupt sample
        /// clears the counts. 012057B subtracts them to undo an instruction that must start again.
        /// </summary>
        [Test]
        public void Undo_SubtractsTheSteps()
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            uint[] counts = [1, 0, 2, 3];
            for (int i = 0; i < 4; i++)
            {
                cpu.Regs.X[i] = 100;
                cpu.Regs.IndexCount[i] = counts[i];
            }

            cpu.State.Stack1 = 0x0B6;
            cpu.State.Mpc = 0x142F;                         // 012057B
            for (int i = 0; i < 8; i++)
            {
                cpu.Tick();
            }

            Assert.That((cpu.State.Mpc, cpu.Regs.X[0], cpu.Regs.X[1], cpu.Regs.X[2], cpu.Regs.X[3]),
                Is.EqualTo(((ushort)0x0B6, 99u, 100u, 98u, 97u)));
        }
    }
}
