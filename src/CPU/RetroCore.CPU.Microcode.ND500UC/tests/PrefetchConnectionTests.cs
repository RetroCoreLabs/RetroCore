//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// Instructions that run on the new prefetch unit inside the engine, with the real microcode.
    /// The expected values follow from the instruction descriptions in ND-05.009.4.
    /// </summary>
    [TestFixture]
    public sealed class PrefetchConnectionTests
    {
        private const uint Local = 0x2000;

        // Operand specifiers: B + 8, register 2, and the constant 5.
        private const byte Memory = 0x42;
        private const byte Register2 = 0xD1;
        private const byte Five = 0x05;

        private static OracleState Run(byte[] code, OracleState seed, uint cell, out uint cellAfter, int onNewUnit = 1)
        {
            seed.B = Local;
            long taken = -1;
            OracleRunner.MemCell[] memory = [new OracleRunner.MemCell(Local + 8, 4, cell)];
            OracleState after = OracleRunner.RunMicroOnly(code, seed, memory, memory, out uint[] values,
                microInspect: cpu => taken = cpu.Prefetch.Board.OperandInstructionsTaken);
            cellAfter = values[0];
            Assert.That(taken, Is.EqualTo(onNewUnit), "instructions with an operand on the new unit");
            return after;
        }

        /// <summary>W1 := operand.</summary>
        [TestCase(Memory, 0x81234567u)]
        [TestCase(Register2, 0x22u)]
        [TestCase(Five, 5u)]
        public void LoadWord(byte operand, uint expected)
        {
            OracleState seed = new OracleState();
            seed.X[1] = 0x22;
            OracleState s = Run([0x0C, operand], seed, 0x81234567, out _);
            Assert.That(s.X[0], Is.EqualTo(expected));
        }

        /// <summary>BY1 := operand reads one byte, the first of the word.</summary>
        [Test]
        public void LoadByte_ReadsOneByte()
        {
            OracleState s = Run([0x04, Memory], new OracleState(), 0x71234567, out _);
            Assert.That(s.X[0], Is.EqualTo(0x71));
        }

        /// <summary>F1 := operand goes to the float register.</summary>
        [Test]
        public void LoadFloat_GoesToTheFloatRegister()
        {
            OracleState s = Run([0x10, Memory], new OracleState(), 0x40400000, out _);
            Assert.That((s.A[0], s.X[0]), Is.EqualTo((0x40400000u, 0u)));
        }

        /// <summary>W1 =: memory.</summary>
        [Test]
        public void StoreWord_InMemory()
        {
            OracleState seed = new OracleState();
            seed.X[0] = 0x12345678;
            Run([0x20, Memory], seed, 0, out uint cell);
            Assert.That(cell, Is.EqualTo(0x12345678));
        }

        /// <summary>W1 =: W2 makes no memory request.</summary>
        [Test]
        public void StoreWord_InARegister_LeavesMemoryAlone()
        {
            OracleState seed = new OracleState();
            seed.X[0] = 0x12345678;
            OracleState s = Run([0x20, Register2], seed, 0xAAAAAAAA, out uint cell);
            Assert.That((s.X[0], s.X[1], cell), Is.EqualTo((0x12345678u, 0x12345678u, 0xAAAAAAAAu)));
        }

        /// <summary>W1 + operand.</summary>
        [TestCase(Memory, 107u)]
        [TestCase(Register2, 120u)]
        [TestCase(Five, 105u)]
        public void AddWord(byte operand, uint expected)
        {
            OracleState seed = new OracleState();
            seed.X[0] = 100;
            seed.X[1] = 20;
            OracleState s = Run([0x54, operand], seed, 7, out _);
            Assert.That(s.X[0], Is.EqualTo(expected));
        }

        /// <summary>W INCR reads and writes the same place.</summary>
        [TestCase(Memory, 21u, 8u)]
        [TestCase(Register2, 22u, 7u)]
        public void IncrementWord(byte operand, uint register, uint memory)
        {
            OracleState seed = new OracleState();
            seed.X[1] = 21;
            OracleState s = Run([0x4F, operand], seed, 7, out uint cell);
            Assert.That((s.X[1], cell), Is.EqualTo((register, memory)));
        }

        /// <summary>W1 LADDR operand loads the address, not what is there.</summary>
        [Test]
        public void LoadAddress()
        {
            OracleState s = Run([0xFD, 0x3C, Memory], new OracleState(), 7, out _);
            Assert.That(s.X[0], Is.EqualTo(Local + 8));
        }

        private static uint RunJump(byte[] code, OracleState seed, Action<CpuND500UC>? setup = null)
        {
            seed.B = Local;
            long taken = -1;
            OracleRunner.MemCell[] memory = [new OracleRunner.MemCell(Local + 8, 4, 0x05000000)];
            OracleState after = OracleRunner.RunMicroOnly(code, seed, memory, memory, out _,
                microSetup: setup, microInspect: cpu => taken = cpu.Prefetch.Board.JumpsTaken);
            Assert.That(taken, Is.EqualTo(1), "jumps on the new unit");
            return after.P - OracleRunner.Program;
        }

        /// <summary>
        /// The conditional jumps of 13.3 with every combination of Z, S, C and K. The even code has a
        /// byte displacement, the odd one a halfword; both count from the jump itself.
        /// </summary>
        [TestCase(0xC4, "Z")]
        [TestCase(0xC6, "-Z")]
        [TestCase(0xC8, "-S and -Z")]
        [TestCase(0xCA, "S")]
        [TestCase(0xCC, "-S")]
        [TestCase(0xCE, "S or Z")]
        [TestCase(0xD0, "K")]
        [TestCase(0xD2, "-K")]
        [TestCase(0xD4, "C and -Z")]
        [TestCase(0xD6, "C")]
        [TestCase(0xD8, "-C")]
        [TestCase(0xDA, "-C or Z")]
        public void ConditionalJump(int code, string condition)
        {
            for (int flags = 0; flags < 16; flags++)
            {
                bool z = (flags & 1) != 0;
                bool s = (flags & 2) != 0;
                bool c = (flags & 4) != 0;
                bool k = (flags & 8) != 0;
                bool jump = condition switch
                {
                    "Z" => z,
                    "-Z" => !z,
                    "-S and -Z" => !s && !z,
                    "S" => s,
                    "-S" => !s,
                    "S or Z" => s || z,
                    "K" => k,
                    "-K" => !k,
                    "C and -Z" => c && !z,
                    "C" => c,
                    "-C" => !c,
                    "-C or Z" => !c || z,
                    _ => throw new ArgumentException(condition),
                };
                OracleState seed = new OracleState { Zro = flags & 1, Sgn = (flags >> 1) & 1, Cry = (flags >> 2) & 1, K = flags >> 3 };
                Assert.That(RunJump([(byte)code, 0x06], seed), Is.EqualTo(jump ? 6u : 2u), $"byte, Z={z} S={s} C={c} K={k}");
                Assert.That((int)RunJump([(byte)(code + 1), 0xFE, 0xFE], seed), Is.EqualTo(jump ? -258 : 3), $"halfword, Z={z} S={s} C={c} K={k}");
            }
        }

        /// <summary>
        /// IF ST GO and IF -ST GO: jump on a bit of the status register, whose number is an operand.
        /// The manual lists the byte form first and the halfword form after it.
        /// </summary>
        [TestCase(0xFC7B, false, false)]
        [TestCase(0xFD64, false, true)]
        [TestCase(0xFD65, true, false)]
        [TestCase(0xFC84, true, true)]
        public void JumpOnAStatusBit(int code, bool onZero, bool halfword)
        {
            // Bit 5 is Z. The number is a constant, in memory, or in register 2.
            byte[] operands = [Five, Memory, Register2];
            for (int i = 0; i < operands.Length; i++)
            {
                for (int bit = 0; bit <= 1; bit++)
                {
                    byte[] program = halfword
                        ? [(byte)(code >> 8), (byte)code, operands[i], 0xFE, 0xFE]
                        : [(byte)(code >> 8), (byte)code, operands[i], 0x08];
                    OracleState seed = new OracleState { Zro = bit };
                    seed.X[1] = 5;
                    int expected = (bit != 0) == onZero ? program.Length : halfword ? -258 : 8;
                    Assert.That((int)RunJump(program, seed), Is.EqualTo(expected), $"operand {operands[i]:X2}, bit {bit}");
                }
            }
        }

        /// <summary>What is not built stays whole on the old code: a double load.</summary>
        [Test]
        public void DoubleLoad_StaysOnTheOldUnit()
        {
            OracleState s = Run([0x14, Memory], new OracleState(), 0x40400000, out _, 0);
            Assert.That(s.A[0], Is.EqualTo(0x40400000));
        }
    }
}
