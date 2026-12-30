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
        private const byte Register3 = 0xD2;

        // B + a displacement byte, plus the scaled index in register 3.
        private const byte LocalIndexed3 = 0xD6;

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

        /// <summary>
        /// F1 := integer constant. The prefetch does not convert it: the hardware branch runs 000551B
        /// and 000552B between the last instruction and this one (5106 sheet 3; ND-05.009.4, Table 13).
        /// </summary>
        [TestCase(new byte[] { 0x05 }, 0x40D00000u, 1, TestName = "Float constant 5 in the address code")]
        [TestCase(new byte[] { 0x3D }, 0xC0A00000u, 1, TestName = "Float constant -3 in the address code")]
        [TestCase(new byte[] { 0x00 }, 0u, 1, TestName = "Float constant 0")]
        [TestCase(new byte[] { 0xCD, 0xFD }, 0xC0A00000u, 1, TestName = "Float constant -3 in a byte")]
        [TestCase(new byte[] { 0xCE, 0x01, 0x00 }, 0x42400000u, 1, TestName = "Float constant 256 in a halfword")]
        [TestCase(new byte[] { 0xCF, 0x40, 0xD0, 0x00, 0x00 }, 0x40D00000u, 0, TestName = "Float constant as it is")]
        public void LoadFloatConstant(byte[] operand, uint expected, int conversions)
        {
            byte[] code = new byte[operand.Length + 1];
            code[0] = 0x10;
            operand.CopyTo(code, 1);
            long first = -1, second = -1, taken = -1;
            OracleState s = OracleRunner.RunMicroOnly(code, new OracleState(), null, null, out _, microInspect: cpu =>
            {
                first = cpu.ExecCount[0x169];    // 000551B
                second = cpu.ExecCount[0x16A];   // 000552B
                taken = cpu.Prefetch.Board.OperandInstructionsTaken;
            });
            Assert.That((s.A[0], first, second, taken), Is.EqualTo((expected, (long)conversions, (long)conversions, 1L)));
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

        /// <summary>
        /// Every bit of a word through the index in register 3. Elements are counted from the left (7.3),
        /// so index 0 is bit 31 of the word. Without an index a bit is bit 0 of its byte (7.2.1).
        /// </summary>
        [Test]
        public void BitOperands_EveryBitOfAWord()
        {
            const uint pattern = 0x81234567;
            for (int i = 0; i <= 32; i++)
            {
                // The last round has no index: bit 0 of the first byte.
                bool plain = i == 32;
                int number = plain ? 24 : 31 - i;
                byte[] operand = plain ? [Memory] : [LocalIndexed3, 0x08];
                uint mask = 1u << number;
                uint bit = (pattern >> number) & 1;
                for (uint register = 0; register <= 1; register++)
                {
                    // Only bit 0 of the register counts.
                    uint dirty = 0xFFFFFFFE | register;
                    string at = $"bit {number}, register {register}";

                    Assert.That(RunBit([0xFC, 0x04, .. operand], i, dirty, pattern, out OracleState s), Is.EqualTo(pattern), at);
                    Assert.That((s.X[0], s.Zro), Is.EqualTo((bit, bit == 0 ? 1 : 0)), "load " + at);

                    uint cell = RunBit([0xFC, 0x0C, .. operand], i, dirty, pattern, out s);
                    Assert.That((cell, s.X[0]), Is.EqualTo((register != 0 ? pattern | mask : pattern & ~mask, dirty)), "store " + at);

                    RunBit([0xFC, 0x18, .. operand], i, dirty, pattern, out s);
                    Assert.That(s.Zro, Is.EqualTo(register == bit ? 1 : 0), "compare " + at);

                    RunBit([0xFD, 0xCC, .. operand], i, dirty, pattern, out s);
                    Assert.That(s.X[0] & 1, Is.EqualTo(register & bit), "and " + at);
                    RunBit([0xFD, 0xF8, .. operand], i, dirty, pattern, out s);
                    Assert.That(s.X[0] & 1, Is.EqualTo(register | bit), "or " + at);
                    RunBit([0xFD, 0xFC, .. operand], i, dirty, pattern, out s);
                    Assert.That(s.X[0] & 1, Is.EqualTo(register ^ bit), "exclusive or " + at);
                }

                RunBit([0x41, .. operand], i, 0, pattern, out OracleState t);
                Assert.That(t.Zro, Is.EqualTo(bit == 0 ? 1 : 0), $"test bit {number}");
                Assert.That(RunBit([0xFC, 0x85, .. operand], i, 0, pattern, out _), Is.EqualTo(pattern & ~mask), $"store zero bit {number}");
                Assert.That(RunBit([0xFC, 0x86, .. operand], i, 0, pattern, out _), Is.EqualTo(pattern | mask), $"set to one bit {number}");
                RunBit([0xFE, 0x20, .. operand], i, 0, pattern, out t);
                Assert.That(t.X[0], Is.EqualTo(Local + 8 + (plain ? 0u : (uint)i / 8)), $"address of bit {number}");
            }
        }

        /// <summary>Bit operands in a register and as a constant: bit 0 is used.</summary>
        [TestCase(0u)]
        [TestCase(1u)]
        public void BitOperands_RegisterAndConstant(uint bit)
        {
            const uint pattern = 0x81234567;
            byte constant = (byte)(4 + bit);
            Assert.That(RunBit([0xFC, 0x04, constant], 0, 7, pattern, out OracleState s), Is.EqualTo(pattern));
            Assert.That(s.X[0], Is.EqualTo(bit), "load a constant");
            RunBit([0xFC, 0x04, Register3], 0xFE | (int)bit, 7, pattern, out s);
            Assert.That(s.X[0], Is.EqualTo(bit), "load from a register");
            Assert.That(RunBit([0xFC, 0x0C, Register3], 6, bit, pattern, out s), Is.EqualTo(pattern));
            Assert.That(s.X[2] & 1, Is.EqualTo(bit), "store in a register");
            RunBit([0xFC, 0x85, Register3], 1, 0, pattern, out s);
            Assert.That(s.X[2] & 1, Is.EqualTo(0), "store zero in a register");
            RunBit([0xFC, 0x86, Register3], 6, 0, pattern, out s);
            Assert.That(s.X[2] & 1, Is.EqualTo(1), "set a register to one");
        }

        private static uint RunBit(byte[] code, int index, uint register, uint cell, out OracleState after)
        {
            OracleState seed = new OracleState();
            seed.X[0] = register;
            seed.X[2] = (uint)index;
            after = Run(code, seed, cell, out uint cellAfter);
            return cellAfter;
        }

        /// <summary>What is not built stays whole on the old code: F1 POLY of degree 0, with the coefficient 5.0 in memory.</summary>
        [Test]
        public void Polynomials_StayOnTheOldUnit()
        {
            OracleState after = Run([0xFC, 0xE0, 0x01, 0x00, Memory], new OracleState(), 0x40D00000, out _, 0);
            Assert.That(after.A[0], Is.EqualTo(0x40D00000u));
        }
    }
}
