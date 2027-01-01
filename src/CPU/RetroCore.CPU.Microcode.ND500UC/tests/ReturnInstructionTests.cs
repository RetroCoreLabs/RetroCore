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
    /// GO (ND-05.009.4, 13.1) and the returns (13.11). GO is a jump of the prefetch alone: its only microword is
    /// 000266B with PRF,EOP. The returns start the prefetch at the return address themselves (002545B and 002546B, 002557B and 002220B).
    /// </summary>
    [TestFixture]
    public sealed class ReturnInstructionTests
    {
        private const uint Program = OracleRunner.Program;
        private const uint Return = 0x5040;
        private const uint Frame = 0x2000;
        private const uint OldB = 0x3000;
        private const uint OldL = 0x5020;

        private long _taken;

        /// <summary>W1 := 5; GO; and at the target W2 := 7.</summary>
        /// <param name="jump">The GO, at 5002H.</param>
        /// <param name="target">Its target.</param>
        [TestCase(new byte[] { 0xC0, 0x10 }, 0x5012u, Description = "byte")]
        [TestCase(new byte[] { 0xC0, 0x7F }, 0x5081u, Description = "byte, the longest")]
        [TestCase(new byte[] { 0xC1, 0x01, 0x00 }, 0x5102u, Description = "halfword")]
        [TestCase(new byte[] { 0xC1, 0xF0, 0x00 }, 0x4002u, Description = "halfword, back")]
        [TestCase(new byte[] { 0xC2, 0x00, 0x00, 0x20, 0x00 }, 0x7002u, Description = "word")]
        [TestCase(new byte[] { 0xC2, 0xFF, 0xFF, 0xF0, 0x00 }, 0x4002u, Description = "word, back")]
        [TestCase(new byte[] { 0xC0, 0x80 }, 0x4F82u, Description = "byte, the longest back")]
        public void Go(byte[] jump, uint target)
        {
            byte[] code = new byte[2 + jump.Length];
            code[0] = 0x0C;
            code[1] = 0x05;
            jump.CopyTo(code, 2);
            OracleRunner.MemCell[] memory = [new OracleRunner.MemCell(target, 2, 0x0D07)];
            OracleState after = Run(code, new OracleState(), memory, 3);
            Assert.That((after.X[0], after.X[1], after.P, _taken), Is.EqualTo((5u, 7u, target + 2, 3L)));
        }

        /// <summary>The next instruction is taken at the return address, with the registers of the caller.</summary>
        /// <param name="code">The return.</param>
        /// <param name="k">K before.</param>
        /// <param name="kAfter">K after.</param>
        [TestCase((byte)0x80, 1, 0, Description = "RET")]
        [TestCase((byte)0x81, 0, 1, Description = "RETK")]
        [TestCase((byte)0x9D, 1, 1, Description = "IF K RET, K set")]
        public void Return_FromAFrame(byte code, int k, int kAfter)
        {
            OracleState after = Run([code], Seed(k), Memory(OldB, Return), 2);
            Assert.That((after.X[1], after.P, after.L, after.B, (int)after.K), Is.EqualTo((7u, Return + 2, Return, OldB, kAfter)));
            Assert.That(_taken, Is.EqualTo(2), "instructions on the prefetch board");
        }

        /// <summary>IF K RET with K clear: "control goes to the next instruction".</summary>
        [Test]
        public void IfKReturn_KClear_GoesOn()
        {
            OracleState after = Run([0x9D, 0x0C, 0x09], Seed(0), Memory(OldB, Return), 2);
            // Three are taken: the end of W1 := 9 takes the no-operation after it.
            Assert.That((after.X[0], after.P, after.L, after.B, _taken), Is.EqualTo((9u, Program + 3, OldL, Frame, 2L)));
        }

        /// <summary>RETD: "L -> P". The frame is not touched.</summary>
        [Test]
        public void ReturnDirect()
        {
            OracleState seed = Seed(1);
            seed.L = Return;
            OracleState after = Run([0x82], seed, Memory(OldB, Program), 2);
            Assert.That((after.X[1], after.P, after.L, after.B, (int)after.K, _taken), Is.EqualTo((7u, Return + 2, Return, Frame, 1, 2L)));
        }

        /// <summary>
        /// RETB and RETBK: the frame, a heap element of 2**3 words, goes to the front of its free list, and then as RET. The free list
        /// is at TOS + 12 + 4 * log (002643B to 002645B).
        /// </summary>
        /// <param name="second">The second byte of the code.</param>
        /// <param name="kAfter">K after.</param>
        [TestCase((byte)0x1C, 0, Description = "RETB")]
        [TestCase((byte)0x1D, 1, Description = "RETBK")]
        public void Return_FromAHeapElement(byte second, int kAfter)
        {
            const uint Heap = 0x6000;
            OracleState seed = Seed(1 - kAfter);
            seed.Tos = Heap;
            OracleRunner.MemCell[] memory =
            [
                .. Memory(OldB, Return),
                new OracleRunner.MemCell(Frame + 12, 4, 3),
                new OracleRunner.MemCell(Heap + 12 + 12, 4, 0x7000),
            ];
            OracleRunner.MemCell[] check = [new OracleRunner.MemCell(Heap + 12 + 12, 4, 0), new OracleRunner.MemCell(Frame, 4, 0)];
            OracleState after = Run([0xFE, second], seed, memory, 2, check, out uint[] cells);
            Assert.That((after.X[1], after.P, after.L, after.B, (int)after.K), Is.EqualTo((7u, Return + 2, Return, OldB, kAfter)));
            Assert.That((cells[0], cells[1], _taken), Is.EqualTo((Frame, 0x7000u, 2L)));
        }

        /// <summary>
        /// RETB and RETBK from a frame without a caller (PREVB and RETA are 0): K is cleared or set by the first word all the same, and B, L and P become 0.
        /// </summary>
        /// <remarks>
        /// The entry words write K before anything is read: 000334B clears it, 000335B sets it. The old B comes from the frame (002554B, 002555B), L from the
        /// frame it points to (002556B), and P from L (002557B). The new B is checked against the stack limits (012615B to 012622B), which sets the stack
        /// underflow bit of the status.
        /// </remarks>
        /// <param name="second">
        /// The second byte of the code.
        /// </param>
        /// <param name="kBefore">
        /// K before.
        /// </param>
        /// <param name="kAfter">
        /// K after.
        /// </param>
        [TestCase((byte)0x1C, 1, 0, Description = "RETB")]
        [TestCase((byte)0x1D, 0, 1, Description = "RETBK")]
        public void Return_WithoutACaller(byte second, int kBefore, int kAfter)
        {
            OracleState seed = Seed(kBefore);
            seed.Tos = 0x6000;
            int atEntry = -1;
            int ticks = 0;
            uint status = 0;
            OracleState after = OracleRunner.RunMicroOnly([0xFE, second], seed, [new OracleRunner.MemCell(Frame, 4, 0), new OracleRunner.MemCell(Frame + 4, 4, 0)], [], out _,
                microInspect: cpu => status = cpu.Regs.S1,
                microPerTick: cpu =>
                {
                    if (ticks++ == 1)
                    {
                        atEntry = (int)((cpu.Regs.S1 >> 8) & 1);
                    }
                });
            Assert.That((atEntry, (int)after.K, after.B, after.L, after.P), Is.EqualTo((kAfter, kAfter, 0u, 0u, 0u)));
            Assert.That((status & (uint)S1Status.StackUnderflow) != 0, Is.True, "stack underflow");
        }

        /// <summary>
        /// RETT when no trap is being handled: nothing is checked. The registers are loaded from the block at B + 30B, the word at 234B of the process block is
        /// cleared, and the program goes on at the P of that block.
        /// </summary>
        /// <remarks>
        /// 000337B and 011737B take B as it is. 011747B loads the block (010340B), 011756B and 011757B clear the word at 234B, 011760B to 011763B take the status
        /// from 274B and 270B of the process block, and 012014B to 012024B start the program at the loaded P. No word asks whether ENTT came before. The reference
        /// manual agrees: "PREVB and RETA are not used or tested" (ND-05.009.4, RETT).
        /// </remarks>
        [Test]
        public void ReturnFromTrap_WithoutATrap()
        {
            const uint Next = 0x5100;
            const uint InsideAHandler = 0x9C;               // 234B
            OracleRunner.MemCell[] memory = new OracleRunner.MemCell[43];
            for (int i = 0; i < 40; i++)
            {
                // The trapping P, then P, L, B, R, the four index registers, and the floating registers.
                memory[i] = new OracleRunner.MemCell((uint)(Frame + 0x14 + 4 * i), 4, i < 17 ? (uint)(0xA000 + i) : 0u);
            }

            memory[1] = new OracleRunner.MemCell(Frame + 0x18, 4, Next);
            memory[40] = new OracleRunner.MemCell(Next, 2, 0x0D07);          // W2 := 7
            memory[41] = new OracleRunner.MemCell(InsideAHandler, 4, 0x55);
            memory[42] = new OracleRunner.MemCell(0xB8, 4, 0);
            OracleState after = OracleRunner.RunMicroOnly([0x83], Seed(0), memory, [new OracleRunner.MemCell(InsideAHandler, 4, 0)], out uint[] cells,
                microCompletions: 2, budgetOverride: 3000);
            Assert.That((after.P, after.L, after.B, after.R, after.X[0], after.X[1], after.X[3], after.A[0], after.E[0], cells[0]),
                Is.EqualTo((Next + 2, 0xA002u, 0xA003u, 0xA004u, 0xA005u, 7u, 0xA008u, 0xA009u, 0xA00Du, 0u)));
        }

        private static OracleState Seed(int k)
        {
            return new OracleState { B = Frame, L = OldL, K = (byte)k };
        }

        // PREVB, RETA, and W2 := 7 at the return address.
        private static OracleRunner.MemCell[] Memory(uint previousB, uint returnAddress)
        {
            return
            [
                new OracleRunner.MemCell(Frame, 4, previousB), new OracleRunner.MemCell(Frame + 4, 4, returnAddress),
                new OracleRunner.MemCell(Return, 2, 0x0D07),
            ];
        }

        private OracleState Run(byte[] code, OracleState seed, OracleRunner.MemCell[] memory, int instructions)
        {
            return Run(code, seed, memory, instructions, null, out _);
        }

        private OracleState Run(byte[] code, OracleState seed, OracleRunner.MemCell[] memory, int instructions,
            OracleRunner.MemCell[]? check, out uint[] cells)
        {
            return OracleRunner.RunMicroOnly(code, seed, memory, check, out cells, instructions,

                // Without the instruction after the last one, which its end takes: a no-operation, or 000B where the memory is empty.
                microInspect: cpu => _taken = cpu.Prefetch.Board.InstructionsTaken - 1);
        }
    }
}
