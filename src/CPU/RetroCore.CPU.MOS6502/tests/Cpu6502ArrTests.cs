//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text.Json;
using NUnit.Framework;
using RetroCore.CPU.MOS6502.Tests.SingleStep;
using RetroCore.Testing;

namespace RetroCore.CPU.MOS6502.Tests
{
    /// <summary>
    /// The undocumented instruction ARR (opcode $6B, one immediate byte) of the NMOS 6502: every
    /// accumulator value with every operand and both carry values, in binary and in decimal mode.
    /// </summary>
    /// <remarks>
    /// The expected values follow the description in words in "Documentation for the NMOS 65xx/85xx
    /// Instruction Set" by John West and Marko Mäkelä, section "$6B ARR":
    ///  - The accumulator is ANDed with the operand, then rotated right through the
    ///    carry flag. N and Z follow the rotated value.
    ///  - Binary mode: the carry flag is bit 6 of the result, and V is bit 6 of the
    ///    result exclusive-or bit 5 of the result.
    ///  - Decimal mode: N is the old carry flag, Z follows the rotated value before
    ///    any correction, V is set when bit 6 differs between the ANDed and the rotated value.
    ///    When the low digit of the ANDed value plus its own lowest bit is greater than 5, the low
    ///    digit of the result goes up by 6 and nothing is carried into the high digit. When the same
    ///    holds for the high digit, the high digit of the result goes up by 6 and the carry flag is
    ///    set; otherwise the carry flag is cleared.
    /// </remarks>
    [TestFixture]
    public class Cpu6502ArrTests : Cpu6502TestFixture
    {
        private const byte ArrOpcode = 0x6B;
        private const ushort ProgramStart = 0x0200;
        private const string SingleStepArea = "SingleStep6502";
        private const string SingleStepFile = "6b.json";

        /// <summary>
        /// The state the instruction must leave behind.
        /// </summary>
        private struct ArrResult
        {
            public int A;
            public bool N;
            public bool V;
            public bool Z;
            public bool C;
        }

        /// <summary>
        /// One digit after the correction of decimal mode.
        /// </summary>
        /// <param name="andedDigit">
        /// The digit of the ANDed value, which decides.
        /// </param>
        /// <param name="rotatedDigit">
        /// The same digit of the rotated value, which is corrected.
        /// </param>
        /// <param name="corrected">
        /// True when the digit was corrected.
        /// </param>
        /// <returns>
        /// The digit of the result, 0 to 15.
        /// </returns>
        private static int CorrectDigit(int andedDigit, int rotatedDigit, out bool corrected)
        {
            int rounded = andedDigit + (andedDigit % 2);
            corrected = rounded > 5;
            return corrected ? (rotatedDigit + 6) % 16 : rotatedDigit;
        }

        /// <summary>
        /// Works out what ARR must give, from the description in words.
        /// </summary>
        /// <param name="a">
        /// The accumulator before.
        /// </param>
        /// <param name="operand">
        /// The immediate byte.
        /// </param>
        /// <param name="carry">
        /// The carry flag before.
        /// </param>
        /// <param name="isDecimal">
        /// The decimal flag.
        /// </param>
        /// <returns>
        /// The accumulator and the flags after.
        /// </returns>
        private static ArrResult Expected(int a, int operand, bool carry, bool isDecimal)
        {
            int anded = a & operand;
            int rotated = (anded / 2) + (carry ? 128 : 0);

            ArrResult result = new ArrResult();
            result.Z = rotated == 0;
            result.N = carry; // the old carry flag is bit 7 of the rotated value, in both modes

            bool andedBit6 = (anded & 64) != 0;
            bool rotatedBit6 = (rotated & 64) != 0;
            bool rotatedBit5 = (rotated & 32) != 0;

            if (!isDecimal)
            {
                result.A = rotated;
                result.C = rotatedBit6;
                result.V = rotatedBit6 != rotatedBit5;
                return result;
            }

            int low = CorrectDigit(anded % 16, rotated % 16, out bool _);
            int high = CorrectDigit(anded / 16, rotated / 16, out bool highCorrected);
            result.A = (high * 16) + low;
            result.C = highCorrected;
            result.V = andedBit6 != rotatedBit6;
            return result;
        }

        private static string Describe(int a, int operand, bool carry, bool isDecimal)
        {
            return "ARR #$" + operand.ToString("X2") + " with A=$" + a.ToString("X2")
                + " C=" + (carry ? "1" : "0") + " D=" + (isDecimal ? "1" : "0");
        }

        private static string Text(int a, bool n, bool v, bool z, bool c)
        {
            return "A=$" + a.ToString("X2") + " N=" + (n ? "1" : "0") + " V=" + (v ? "1" : "0")
                + " Z=" + (z ? "1" : "0") + " C=" + (c ? "1" : "0");
        }

        /// <summary>
        /// All 256 x 256 x 2 combinations of accumulator, operand and carry: accumulator, N, V, Z
        /// and C. The flags N, V and Z start as the opposite of what must come out, so a flag that
        /// is not written shows.
        /// </summary>
        /// <param name="isDecimal">
        /// The decimal flag.
        /// </param>
        [TestCase(false, TestName = "Arr_BinaryMode_All131072Combinations")]
        [TestCase(true, TestName = "Arr_DecimalMode_All131072Combinations")]
        public void Arr_AllCombinations(bool isDecimal)
        {
            Bus.Memory[ProgramStart] = ArrOpcode;
            int wrong = 0;
            int done = 0;
            string first = string.Empty;

            for (int carryValue = 0; carryValue < 2; carryValue++)
            {
                bool carry = carryValue == 1;
                for (int operand = 0; operand < 256; operand++)
                {
                    Bus.Memory[ProgramStart + 1] = (byte)operand;
                    for (int a = 0; a < 256; a++)
                    {
                        ArrResult want = Expected(a, operand, carry, isDecimal);
                        Cpu.Registers.State.PC = ProgramStart;
                        Cpu.Registers.State.A = (byte)a;
                        Cpu.Registers.State.C = carry;
                        Cpu.Registers.State.D = isDecimal;
                        Cpu.Registers.State.N = !want.N;
                        Cpu.Registers.State.V = !want.V;
                        Cpu.Registers.State.Z = !want.Z;

                        Cpu.ExecuteOne();
                        done++;

                        int gotA = Cpu.Registers.State.A;
                        bool gotN = Cpu.Registers.State.N;
                        bool gotV = Cpu.Registers.State.V;
                        bool gotZ = Cpu.Registers.State.Z;
                        bool gotC = Cpu.Registers.State.C;
                        if (gotA != want.A || gotN != want.N || gotV != want.V || gotZ != want.Z || gotC != want.C)
                        {
                            wrong++;
                            if (first.Length == 0)
                            {
                                first = Describe(a, operand, carry, isDecimal) + ": must give "
                                    + Text(want.A, want.N, want.V, want.Z, want.C) + ", gave "
                                    + Text(gotA, gotN, gotV, gotZ, gotC);
                            }
                        }
                    }
                }
            }

            Assert.That(done, Is.EqualTo(131072), "number of combinations run");
            Assert.That(wrong, Is.EqualTo(0), "combinations with a wrong result; the first: " + first);
        }

        /// <summary>
        /// ARR takes two bytes and two clocks, and leaves X, Y, the stack pointer, I and D alone.
        /// </summary>
        /// <param name="isDecimal">
        /// The decimal flag.
        /// </param>
        /// <param name="interruptsOff">
        /// The interrupt disable flag.
        /// </param>
        [Test]
        public void Arr_ChangesNothingButAccumulatorAndFourFlags([Values] bool isDecimal, [Values] bool interruptsOff)
        {
            Bus.Load(ProgramStart, ArrOpcode, 0x7E);
            Cpu.Registers.State.PC = ProgramStart;
            Cpu.Registers.State.A = 0xFF;
            Cpu.Registers.State.X = 0x12;
            Cpu.Registers.State.Y = 0x34;
            Cpu.Registers.State.SP = 0x56;
            Cpu.Registers.State.D = isDecimal;
            Cpu.Registers.State.I = interruptsOff;

            int clocks = Cpu.ExecuteOne();

            Assert.That(clocks, Is.EqualTo(2), "clocks");
            Assert.That((int)Cpu.Registers.State.PC, Is.EqualTo(ProgramStart + 2), "PC");
            Assert.That((int)Cpu.Registers.State.X, Is.EqualTo(0x12), "X");
            Assert.That((int)Cpu.Registers.State.Y, Is.EqualTo(0x34), "Y");
            Assert.That((int)Cpu.Registers.State.SP, Is.EqualTo(0x56), "SP");
            Assert.That((bool)Cpu.Registers.State.D, Is.EqualTo(isDecimal), "D");
            Assert.That((bool)Cpu.Registers.State.I, Is.EqualTo(interruptsOff), "I");
            Assert.That(Bus.Memory[ProgramStart + 1], Is.EqualTo((byte)0x7E), "the operand in memory");
        }

        /// <summary>
        /// The expected values of this fixture agree with the published test vectors for opcode
        /// $6B of SingleStepTests/65x02 (folder 6502/v1), all of them. This checks the rule the
        /// other tests use, not the processor.
        /// </summary>
        /// <remarks>
        /// The vectors are made by a program, as the read-me of that collection says; they are not
        /// recorded from a chip. The file is fetched once when it is not on disk.
        /// </remarks>
        [Test]
        [Explicit("Reads the published test vectors, which are fetched from the network the first time")]
        public void ExpectedValues_AgreeWithThePublishedVectors()
        {
            string address = TestDataDownloader.Nmos6502BaseUrl + SingleStepFile;
            string path = TestDataFiles.RequireOrFetch(SingleStepArea, SingleStepFile, address,
                target => TestDataDownloader.FetchFile(target, address));
            SingleStepTest6502[]? cases = JsonSerializer.Deserialize<SingleStepTest6502[]>(File.ReadAllText(path),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            Assert.That(cases, Is.Not.Null);
            Assert.That(cases!.Length, Is.GreaterThan(1000), "number of vectors in the file");

            int decimalCases = 0;
            for (int i = 0; i < cases.Length; i++)
            {
                SingleStep.CpuState6502 before = cases[i].Initial;
                SingleStep.CpuState6502 after = cases[i].Final;
                int operandAddress = (before.PC + 1) & 0xFFFF;
                int operand = -1;
                for (int r = 0; r < before.Ram.Count; r++)
                {
                    if (before.Ram[r][0] == operandAddress)
                    {
                        operand = before.Ram[r][1];
                    }
                }

                bool carry = (before.P & 0x01) != 0;
                bool isDecimal = (before.P & 0x08) != 0;
                if (isDecimal)
                {
                    decimalCases++;
                }

                ArrResult want = Expected(before.A, operand, carry, isDecimal);
                string expected = Text(want.A, want.N, want.V, want.Z, want.C);
                string published = Text(after.A, (after.P & 0x80) != 0, (after.P & 0x40) != 0,
                    (after.P & 0x02) != 0, (after.P & 0x01) != 0);
                Assert.That(expected, Is.EqualTo(published), "vector " + cases[i].Name + ": " + Describe(before.A, operand, carry, isDecimal));
            }

            Assert.That(decimalCases, Is.GreaterThan(1000), "vectors in decimal mode");
            Assert.That(decimalCases, Is.LessThan(cases.Length), "and some in binary mode");
        }
    }
}
