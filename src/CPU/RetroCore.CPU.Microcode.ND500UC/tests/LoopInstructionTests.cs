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
    /// LOOPI, LOOPD and LOOP on the new fetch unit (ND-05.009.4, 13.4 to 13.6). The microprogram takes the jump first
    /// (PRF,CEOPT in 002254B) and stores the index after it (002323B), so the prefetch must keep where the
    /// result goes until the next instruction is taken.
    /// </summary>
    [TestFixture]
    public sealed class LoopInstructionTests
    {
        private const uint Local = 0x2000;

        // Address codes: B.8, B.16, B.24, and registers 1 to 3.
        private const byte M8 = 0x42;
        private const byte M16 = 0x44;
        private const byte M24 = 0x46;
        private const byte R1 = 0xD0;
        private const byte R2 = 0xD1;
        private const byte R3 = 0xD2;

        /// <summary>The value of a small whole number in the five data types.</summary>
        private static uint Encode(char type, int value)
        {
            if (type is not ('F' or 'D'))
            {
                return type == 'B' ? (byte)value : type == 'H' ? (ushort)value : (uint)value;
            }

            if (value == 0)
            {
                return 0;
            }

            uint sign = value < 0 ? 0x80000000u : 0;
            uint size = (uint)System.Math.Abs(value);
            int bits = 32 - System.Numerics.BitOperations.LeadingZeroCount(size);
            uint fraction = (size << (23 - bits)) & 0x3FFFFF;
            return sign | ((uint)(256 + bits) << 22) | fraction;
        }

        private static int Width(char type)
        {
            return type == 'B' ? 1 : type == 'H' ? 2 : 4;
        }

        private static OracleState Run(char type, byte[] code, int index, int second, int third, out uint cell, out uint least, out OracleState seed)
        {
            seed = new OracleState { B = Local };
            int[] values = [index, second, third];
            OracleRunner.MemCell[] memory = new OracleRunner.MemCell[6];
            for (int i = 0; i < 3; i++)
            {
                uint value = Encode(type, values[i]);
                memory[2 * i] = new OracleRunner.MemCell(Local + 8 + (uint)(8 * i), (byte)Width(type), value);
                memory[(2 * i) + 1] = new OracleRunner.MemCell(Local + 12 + (uint)(8 * i), 4, 0);
                seed.X[i] = value;
                seed.A[i] = value;
            }

            long taken = 0;
            long jumps = 0;
            OracleState after = OracleRunner.RunMicroOnly(code, seed, memory, memory, out uint[] cells, microInspect: cpu =>
            {
                taken = cpu.Prefetch.Board.OperandInstructionsTaken;
                jumps = cpu.Prefetch.Board.JumpsTaken;
            });
            Assert.That((taken, jumps), Is.EqualTo((1L, 1L)), "the loop and its jump on the new unit");
            Assert.That((cells[2], cells[4]), Is.EqualTo((Encode(type, second), Encode(type, third))), "the operands that are only read");
            cell = cells[0];
            least = cells[1];
            return after;
        }

        private static byte[] Code(int operationCode, byte[] operands, bool halfword)
        {
            int length = operationCode > 0xFF ? 2 : 1;
            byte[] code = new byte[length + operands.Length + (halfword ? 2 : 1)];
            if (length == 2)
            {
                code[0] = (byte)(operationCode >> 8);
            }

            code[length - 1] = (byte)operationCode;
            operands.CopyTo(code, length);

            // The displacement is 20B, or 420B for the halfword.
            code[^1] = 0x10;
            if (halfword)
            {
                code[^2] = 0x01;
            }

            return code;
        }

        private static void Check(char type, int operationCode, byte[] operands, bool halfword, int index, int second, int third, int result, bool jump)
        {
            byte[] code = Code(operationCode, operands, halfword);
            OracleState after = Run(type, code, index, second, third, out uint cell, out uint least, out OracleState seed);
            string name = $"{operationCode:X} {System.Convert.ToHexString(operands)}, index {index}, {second}, {third}";
            bool register = operands[0] == R1;
            bool isFloat = type is 'F' or 'D';
            uint before = Encode(type, index);
            uint expected = Encode(type, result);
            Assert.That(cell, Is.EqualTo(register ? before : expected), name + ": index in memory");
            Assert.That(isFloat ? after.A[0] : after.X[0], Is.EqualTo(register ? expected : before), name + ": R1 or A1");
            Assert.That(isFloat ? after.X[0] : after.A[0], Is.EqualTo(before), name + ": the other register 1");
            Assert.That((least, after.E[0]), Is.EqualTo((0u, 0u)), name + ": least significant halves");
            Assert.That((after.X[1], after.X[2], after.A[1], after.A[2]), Is.EqualTo((seed.X[1], seed.X[2], seed.A[1], seed.A[2])), name + ": the other registers");
            uint end = OracleRunner.Program + (uint)code.Length;
            Assert.That(after.P, Is.EqualTo(jump ? OracleRunner.Program + (halfword ? 0x110u : 0x10u) : end), name + ": P");
            Assert.That((after.Zro != 0, after.Sgn != 0), Is.EqualTo((result == 0, result < 0)), name + ": Z and S");
        }

        /// <summary>
        /// Loop with increment and with decrement: index and limit in memory and in registers, and a constant limit; the
        /// jump is taken up to and including the limit.
        /// </summary>
        /// <param name="type">B, H, W, F or D.</param>
        /// <param name="increment">LOOPI with a byte displacement.</param>
        /// <param name="incrementLong">LOOPI with a halfword displacement.</param>
        /// <param name="decrement">LOOPD with a byte displacement.</param>
        /// <param name="decrementLong">LOOPD with a halfword displacement.</param>
        [TestCase('B', 0xFCDE, 0xFD1E, 0xFD23, 0xFD28)]
        [TestCase('H', 0xFCDF, 0xFD1F, 0xFD24, 0xFD29)]
        [TestCase('W', 0xBF, 0xE1, 0xFD25, 0xFD2A)]
        [TestCase('F', 0xFD1C, 0xFD21, 0xFD26, 0xFD2B)]
        [TestCase('D', 0xFD1D, 0xFD22, 0xFD27, 0xFD2C)]
        public void StepByOne(char type, int increment, int incrementLong, int decrement, int decrementLong)
        {
            byte[][] operands = [[M8, M16], [R1, R2], [M8, R2], [R1, M16], [M8, 0x05], [R1, 0x05]];
            for (int i = 0; i < operands.Length; i++)
            {
                for (int halfword = 0; halfword < 2; halfword++)
                {
                    bool h = halfword == 1;
                    int up = h ? incrementLong : increment;
                    int down = h ? decrementLong : decrement;
                    Check(type, up, operands[i], h, 3, 5, 0, 4, true);
                    Check(type, up, operands[i], h, 4, 5, 0, 5, true);
                    Check(type, up, operands[i], h, 5, 5, 0, 6, false);
                    Check(type, down, operands[i], h, 7, 5, 0, 6, true);
                    Check(type, down, operands[i], h, 6, 5, 0, 5, true);
                    Check(type, down, operands[i], h, 5, 5, 0, 4, false);
                }
            }

            Check(type, increment, [M8, M16], false, -1, 5, 0, 0, true);
            Check(type, decrement, [R1, R2], false, 0, -1, 0, -1, true);
        }

        /// <summary>
        /// Loop with a general step: up, down, and a step of zero, which leaves the index alone and goes on with the next
        /// instruction.
        /// </summary>
        /// <param name="type">B, H, W, F or D.</param>
        /// <param name="code">With a byte displacement.</param>
        /// <param name="codeLong">With a halfword displacement.</param>
        [TestCase('B', 0xFD2D, 0xFD32)]
        [TestCase('H', 0xFD2E, 0xFD33)]
        [TestCase('W', 0xFD2F, 0xFD34)]
        [TestCase('F', 0xFD30, 0xFD35)]
        [TestCase('D', 0xFD31, 0xFD36)]
        public void GeneralStep(char type, int code, int codeLong)
        {
            byte[][] operands = [[M8, M16, M24], [R1, R2, R3], [M8, R2, M24], [R1, M16, 0x07], [M8, M16, R3]];
            for (int i = 0; i < operands.Length; i++)
            {
                for (int halfword = 0; halfword < 2; halfword++)
                {
                    bool h = halfword == 1;
                    int c = h ? codeLong : code;
                    Check(type, c, operands[i], h, 3, 2, 7, 5, true);
                    Check(type, c, operands[i], h, 5, 2, 7, 7, true);
                    Check(type, c, operands[i], h, 6, 2, 7, 8, false);
                    Check(type, c, operands[i], h, 9, -2, 7, 7, true);
                    Check(type, c, operands[i], h, 8, -2, 7, 6, false);
                    if (operands[i][^1] >= 0x40 || type is not ('F' or 'D'))
                    {
                        Check(type, c, operands[i], h, 3, 0, 7, 3, false);
                    }
                }
            }
        }

        /// <summary>
        /// The limit is a short constant that the hardware branch converts to a float. In F LOOP the test for a step of zero
        /// (002303B) comes in the word after the PRF,PCONT that brings the limit, so after the two words of the
        /// conversion. D LOOP tests it one step earlier (002313B).
        /// </summary>
        /// <param name="type">F or D.</param>
        /// <param name="code">LOOP with a byte displacement.</param>
        /// <param name="step">The step, B.16.</param>
        /// <param name="limit">The limit, in the instruction.</param>
        /// <param name="result">The index after; 3 before.</param>
        /// <param name="jump">The jump is taken.</param>
        [TestCase('F', 0xFD30, 0, 7, 3, false)]
        [TestCase('F', 0xFD30, -1, 0, 2, true)]
        [TestCase('D', 0xFD31, 0, 7, 3, false)]
        [TestCase('D', 0xFD31, -1, 0, 2, true)]
        public void ConvertedLimit(char type, int code, int step, int limit, int result, bool jump)
        {
            Check(type, code, [M8, M16, (byte)limit], false, 3, step, 0, result, jump);
        }

        /// <summary>
        /// D LOOPD subtracts one with a SINGLE function (002261B); D LOOPI (002244B) uses all 64 bits. A SINGLE function does not take the least
        /// significant half of its operands, and gives what the round adder left: one bit, when the last bit of the 32-bit number is 1 (FloatRounder).
        /// </summary>
        /// <param name="code">
        /// The instruction.
        /// </param>
        /// <param name="before">
        /// D1 before, most significant half; the least significant half is 16.
        /// </param>
        /// <param name="most">
        /// D1 after, most significant half.
        /// </param>
        /// <param name="least">
        /// D1 after, least significant half.
        /// </param>
        [TestCase(new byte[] { 0xFD, 0x27, R1, 0x05, 0x10 }, 0x40A00000u, 0x40800000u, 0u)]
        [TestCase(new byte[] { 0xFD, 0x27, R1, 0x05, 0x10 }, 0x40D00001u, 0x40C00001u, 0x80000000u)]
        [TestCase(new byte[] { 0xFD, 0x1D, R1, 0x05, 0x10 }, 0x40A00000u, 0x40C00000u, 8u)]
        public void DoubleIndex_LeastHalf(byte[] code, uint before, uint most, uint least)
        {
            OracleState seed = new OracleState();
            seed.A[0] = before;
            seed.E[0] = 16;
            OracleState after = OracleRunner.RunMicroOnly(code, seed, null, null, out _);
            Assert.That((after.A[0], after.E[0]), Is.EqualTo((most, least)));
        }

        /// <summary>
        /// Index, step and limit through descriptors. B.8 describes three words at B + 100B: 20, 21, 22; the element register
        /// is R3 = 1 and is stepped once for each use.
        /// </summary>
        /// <param name="code">The instruction.</param>
        /// <param name="r1">R1 after; 10 before.</param>
        /// <param name="element">Element 1 after.</param>
        /// <param name="index">R3 after.</param>
        [TestCase(new byte[] { 0xBF, 0xF2, M8, 0x3F, 0x10 }, 10, 22, 2, Description = "LOOPI DESC,63")]
        [TestCase(new byte[] { 0xBF, R1, 0xF2, M8, 0x10 }, 11, 21, 2, Description = "LOOPI R1,DESC")]
        [TestCase(new byte[] { 0xFD, 0x2F, R1, 0xF2, M8, 0xF2, M8, 0x10 }, 31, 21, 3, Description = "LOOP R1,DESC,DESC")]
        [TestCase(new byte[] { 0xFD, 0x2F, 0xF2, M8, R1, 0x3F, 0x10 }, 10, 31, 2, Description = "LOOP DESC,R1,63")]
        public void ThroughADescriptor(byte[] code, int r1, int element, int index)
        {
            OracleState seed = new OracleState { B = Local };
            seed.X[0] = 10;
            seed.X[2] = 1;
            OracleRunner.MemCell[] memory =
            [
                new OracleRunner.MemCell(Local + 8, 4, 3), new OracleRunner.MemCell(Local + 12, 4, Local + 0x40),
                new OracleRunner.MemCell(Local + 0x40, 4, 20), new OracleRunner.MemCell(Local + 0x44, 4, 21), new OracleRunner.MemCell(Local + 0x48, 4, 22),
            ];
            long taken = 0;
            OracleState after = OracleRunner.RunMicroOnly(code, seed, memory, memory, out uint[] cells,
                microInspect: cpu => taken = cpu.Prefetch.Board.OperandInstructionsTaken);
            Assert.That(taken, Is.EqualTo(1));
            Assert.That((after.X[0], cells[3], after.X[2]), Is.EqualTo(((uint)r1, (uint)element, (uint)index)));
            Assert.That((cells[2], cells[4]), Is.EqualTo((20u, 22u)), "the elements beside it");
        }

        /// <summary>A whole loop, 1 to 5, that jumps back to its first instruction, and the instruction after it.</summary>
        /// <param name="operationCode">W LOOPI with a byte or a halfword displacement.</param>
        [TestCase(0xBF)]
        [TestCase(0xE1)]
        public void WholeLoop(int operationCode)
        {
            // W1 + 3 ; W LOOPI W2,5,back ; W1 + 1
            byte[] code = operationCode == 0xBF
                ? [0x54, 0x03, 0xBF, R2, 0x05, 0xFE, 0x54, 0x01]
                : [0x54, 0x03, 0xE1, R2, 0x05, 0xFF, 0xFE, 0x54, 0x01];
            OracleState seed = new OracleState();
            seed.X[1] = 1;
            OracleState after = OracleRunner.RunMicroOnly(code, seed, null, null, out _, 11);
            Assert.That((after.X[0], after.X[1]), Is.EqualTo((16u, 6u)));
        }

        /// <summary>
        /// The index and the limit on pages that are not in the address translation table: the index is stepped once.
        /// </summary>
        /// <param name="code">The instruction; B.8 is the last word of a page and B.12 the first of the next.</param>
        /// <param name="first">B.8 after; 3 before.</param>
        /// <param name="second">B.12 after; 7 before.</param>
        [TestCase(new byte[] { 0xBF, M8, 0x43, 0x10 }, 4u, 7u)]
        [TestCase(new byte[] { 0xBF, 0x43, M8, 0x10 }, 3u, 8u)]
        [TestCase(new byte[] { 0xFD, 0x2F, M8, 0x43, 0x43, 0x10 }, 10u, 7u)]
        public void OperandsOnOtherPages(byte[] code, uint first, uint second)
        {
            CpuND500UC? engine = null;
            OracleState seed = new OracleState { B = 0x27F4 };
            OracleRunner.MmuPage[] map = [new OracleRunner.MmuPage(4, 16), new OracleRunner.MmuPage(5, 20)];
            OracleRunner.MemCell[] memory = [new OracleRunner.MemCell(0x87FC, 4, 3), new OracleRunner.MemCell(0xA000, 4, 7)];
            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, memory, memory, map, microSetup: cpu => engine = cpu);
            Assert.That(r.Micro, Is.Not.Null, r.UnsupportedReason);
            Assert.That(engine!.Prefetch.Board.OperandInstructionsTaken, Is.GreaterThan(1), "started again on the new unit");
            Assert.That((engine.Memory!.Read(0x87FC, 4), engine.Memory.Read(0xA000, 4)), Is.EqualTo((first, second)));
        }
    }
}
