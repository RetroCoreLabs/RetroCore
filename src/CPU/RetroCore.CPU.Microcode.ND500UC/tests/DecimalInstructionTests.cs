//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Numerics;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// The decimal instructions of ND-05.009.4, chapter 17. The expected values are worked out from the text of the manual.
    /// </summary>
    /// <remarks>
    /// The microprogram is the machine's own. The inside of the decimal unit is not: see <see cref="DecimalUnit"/>.
    /// </remarks>
    [TestFixture]
    public sealed class DecimalInstructionTests
    {
        private const uint Local = 0x2000;
        private const uint FirstData = 0x2100;
        private const uint SecondData = 0x2140;
        private const uint ThirdData = 0x2180;
        private const byte FirstOperand = 0x44;             // B.16
        private const byte SecondOperand = 0x46;            // B.24
        private const byte ThirdOperand = 0x48;             // B.32
        private const int Budget = 4096;
        private const int DataBytes = 36;

        private const uint BcdOverflow = (uint)S1Status.BcdOverflow;
        private const uint InvalidOperation = 1u << 11;

        private readonly struct Result
        {
            internal readonly OracleState State;
            internal readonly uint S1;
            internal readonly string Destination;

            internal Result(OracleState state, uint s1, string destination)
            {
                State = state;
                S1 = s1;
                Destination = destination;
            }

            internal string Flags => (State.Zro != 0 ? "Z" : "") + (State.Cry != 0 ? "C" : "") + (State.Sgn != 0 ? "S" : "") + (State.K != 0 ? "K" : "")
                + (State.Ovfl != 0 ? "O" : "") + ((S1 & BcdOverflow) != 0 ? " BO" : "") + ((S1 & InvalidOperation) != 0 ? " IVO" : "");
        }

        private static uint Descriptor(int width, int scale = 0, int form = 0)
        {
            return ((uint)form << 24) | ((uint)(scale & 0xFF) << 16) | (uint)width;
        }

        // Runs one instruction. The operands that are not null have their descriptor and their bytes in the memory; the rest of the data areas is FF.
        private static Result Run(int code, uint w1, params (uint Descriptor, string Bytes)[] operands)
        {
            uint[] places = [FirstData, SecondData, ThirdData];
            byte[] codes = [FirstOperand, SecondOperand, ThirdOperand];
            byte[] program = new byte[2 + operands.Length];
            program[0] = (byte)(code >> 8);
            program[1] = (byte)code;
            OracleRunner.MemCell[] memory = new OracleRunner.MemCell[operands.Length * (2 + DataBytes)];
            int at = 0;
            for (int i = 0; i < operands.Length; i++)
            {
                program[2 + i] = codes[i];
                uint where = Local + (uint)(4 * (codes[i] - 0x40));
                memory[at++] = new OracleRunner.MemCell(where, 4, operands[i].Descriptor);
                memory[at++] = new OracleRunner.MemCell(where + 4, 4, places[i]);
                byte[] bytes = Convert.FromHexString(operands[i].Bytes.Replace(" ", ""));
                for (int n = 0; n < DataBytes; n++)
                {
                    memory[at++] = new OracleRunner.MemCell(places[i] + (uint)n, 1, n < bytes.Length ? bytes[n] : 0xFFu);
                }
            }

            int last = operands.Length - 1;
            OracleRunner.MemCell[] check = new OracleRunner.MemCell[DataBytes];
            for (int n = 0; n < DataBytes; n++)
            {
                check[n] = new OracleRunner.MemCell(places[last] + (uint)n, 1, 0);
            }

            OracleState seed = new OracleState { B = Local };
            seed.X[0] = w1;
            uint s1 = 0;
            long taken = 0;
            OracleState after = OracleRunner.RunMicroOnly(program, seed, memory, check, out uint[] cells, budgetOverride: Budget, microInspect: cpu =>
            {
                s1 = cpu.Regs.S1;
                taken = cpu.Prefetch.Board.OperandInstructionsTaken;
            });
            Assert.That(after.P, Is.EqualTo(OracleRunner.Program + (uint)program.Length), "P after the instruction");
            Assert.That(taken, Is.GreaterThan(0), "the operands come from the prefetch board");
            byte[] result = new byte[DataBytes];
            for (int n = 0; n < DataBytes; n++)
            {
                result[n] = (byte)cells[n];
            }

            return new Result(after, s1, Convert.ToHexString(result));
        }

        private static void Check(Result result, string bytes, string flags)
        {
            Assert.That((result.Destination, result.Flags), Is.EqualTo((bytes.Replace(" ", "").PadRight(2 * DataBytes, 'F'), flags)));
        }

        // Packed digits. The field is as wide as the text. An odd width leaves the first half byte free, and F stands there.
        private static (uint Descriptor, string Bytes) Packed(string digits, int scale = 0, int form = 0)
        {
            return (Descriptor(digits.Length, scale, form), (digits.Length & 1) == 0 ? digits : "F" + digits);
        }

        private static (uint Descriptor, string Bytes) Room(int width, int scale = 0, int form = 0)
        {
            return (Descriptor(width, scale, form), "");
        }

        /// <summary>
        /// PADD, PSUB and PMPY, with and without rounding. Everything outside the field keeps its value, also the half byte in front of an odd width.
        /// </summary>
        [TestCase(0xFEB0, "001C", 0, "001D", 0, "000000C", 0, "Z", TestName = "PADD 1 + -1")]
        [TestCase(0xFEB0, "99999C", 0, "00001C", 0, "0100000C", 0, "", TestName = "PADD with a carry through all digits")]
        [TestCase(0xFEB0, "123D", 0, "456D", 0, "00579D", 0, "S", TestName = "PADD of two negative numbers")]
        [TestCase(0xFEB0, "123C", 0, "456D", 0, "0333D", 0, "S", TestName = "PADD where the second is larger")]
        [TestCase(0xFEB0, "0150C", 2, "002C", 0, "000350C", 2, "", TestName = "PADD 1.50 + 2")]
        [TestCase(0xFEB1, "005C", 0, "007C", 0, "002D", 0, "S", TestName = "PSUB 5 - 7")]
        [TestCase(0xFEB1, "005D", 0, "007D", 0, "002C", 0, "", TestName = "PSUB -5 - -7")]
        [TestCase(0xFEB4, "012C", 0, "012D", 0, "00144D", 0, "S", TestName = "PMPY 12 x -12")]
        [TestCase(0xFEB4, "015C", 1, "015C", 1, "0022C", 1, "", TestName = "PMPY 1.5 x 1.5 cut off to one decimal")]
        [TestCase(0xFE91, "015C", 1, "015C", 1, "0023C", 1, "", TestName = "PMPYR 1.5 x 1.5 rounded to one decimal")]
        [TestCase(0xFE85, "014C", 1, "001C", 1, "002C", 0, "", TestName = "PADDR 1.4 + 0.1")]
        [TestCase(0xFE86, "014C", 1, "000C", 1, "001C", 0, "", TestName = "PSUBR 1.4 - 0")]
        [TestCase(0xFEB0, "999C", 0, "001C", 0, "000C", 0, "ZK BO", TestName = "PADD 999 + 1, no room")]
        [TestCase(0xFEB0, "999D", 0, "001D", 0, "000D", 0, "ZK BO", TestName = "PADD -999 + -1, no room, the zero keeps its sign")]
        [TestCase(0xFEB0, "999D", 0, "005D", 0, "004D", 0, "SK BO", TestName = "PADD -999 + -5, no room, the lowest digits with the sign")]
        [TestCase(0xFEB4, "00AC", 0, "000C", 0, "000C", 0, "Z", TestName = "PMPY of a code that is no digit and zero is zero")]
        public void Arithmetic(int code, string first, int scale1, string second, int scale2, string expected, int scale3, string flags)
        {
            Check(Run(code, 0, Packed(first, scale1), Packed(second, scale2), Room(expected.Length, scale3)), Packed(expected).Bytes, flags);
        }

        /// <summary>
        /// The six with three operands: random numbers of every width and sign against the same numbers of the host.
        /// </summary>
        /// <param name="code">
        /// The code.
        /// </param>
        [TestCase(0xFEB0)]
        [TestCase(0xFEB1)]
        [TestCase(0xFEB4)]
        [TestCase(0xFE85)]
        [TestCase(0xFE86)]
        [TestCase(0xFE91)]
        public void RandomNumbers(int code)
        {
            Random random = new Random(code);
            for (int n = 0; n < 60; n++)
            {
                string digits1 = Number(random, out BigInteger first);
                string digits2 = Number(random, out BigInteger second);
                int width = random.Next(2, 32);
                int scale1 = random.Next(0, 6);
                int scale2 = random.Next(0, 6);
                int scale3 = random.Next(0, 6);
                bool multiply = code is 0xFEB4 or 0xFE91;
                int scale = multiply ? scale1 + scale2 : Math.Max(scale1, scale2);
                BigInteger exact = multiply ? first * second
                    : (first * BigInteger.Pow(10, scale - scale1)) + ((code is 0xFEB0 or 0xFE85 ? 1 : -1) * second * BigInteger.Pow(10, scale - scale2));
                if (!multiply && Math.Abs(HighEnd(digits1.Length, scale1) - HighEnd(digits2.Length, scale2)) > 32)
                {
                    continue;                               // not allowed, see InvalidOperands
                }

                BigInteger size = BigInteger.Abs(exact);
                size = scale3 >= scale ? size * BigInteger.Pow(10, scale3 - scale)
                    : (size + (code < 0xFEB0 ? 5 * BigInteger.Pow(10, scale - scale3 - 1) : 0)) / BigInteger.Pow(10, scale - scale3);
                BigInteger room = BigInteger.Pow(10, width - 1);
                bool overflow = size >= room;
                size %= room;
                bool negative = exact.Sign < 0 && (overflow || !size.IsZero);
                string digits = size.ToString().PadLeft(width - 1, '0') + (negative ? 'D' : 'C');
                string flags = (size.IsZero ? "Z" : negative ? "S" : "") + (overflow ? "K BO" : "");
                Check(Run(code, 0, Packed(digits1, scale1), Packed(digits2, scale2), Room(width, scale3)), Packed(digits).Bytes, flags);
            }
        }

        private static int HighEnd(int width, int scale)
        {
            return ((width + 1) / 2 * 2) - scale;
        }

        private static string Number(Random random, out BigInteger value)
        {
            int width = random.Next(2, 32);
            value = 0;
            string digits = "";
            for (int i = 1; i < width; i++)
            {
                int digit = random.Next(10);
                digits += (char)('0' + digit);
                value = (value * 10) + digit;
            }

            bool negative = random.Next(2) == 1;
            value = negative ? -value : value;
            return digits + (negative ? 'D' : 'C');
        }

        /// <summary>
        /// PSHIFT and PSHIFTR move the digits with the two scales. Form 4 is a destination without a sign. All codes of the sign, 17.1.
        /// </summary>
        [TestCase(0xFEB2, "12355C", 2, "0000123C", 0, 0, "")]
        [TestCase(0xFE87, "12355C", 2, "0000124C", 0, 0, "")]
        [TestCase(0xFE87, "12345D", 2, "0000123D", 0, 0, "S")]
        [TestCase(0xFEB2, "00123C", 0, "0012300C", 2, 0, "")]
        [TestCase(0xFEB2, "00012C", -2, "0001200C", 0, 0, "")]
        [TestCase(0xFEB2, "01234C", 0, "234C", 0, 0, "K BO")]
        [TestCase(0xFEB2, "000D", 0, "000C", 0, 0, "Z")]
        [TestCase(0xFEB2, "004D", 1, "000C", 0, 0, "Z")]
        [TestCase(0xFE87, "999C", 1, "100C", 0, 0, "")]
        [TestCase(0xFE87, "999C", 1, "00C", 0, 0, "ZK BO")]
        [TestCase(0xFEB2, "012D", 0, "012F", 0, 4, "S")]
        [TestCase(0xFEB2, "0120", 0, "012C", 0, 0, "")]
        [TestCase(0xFEB2, "012A", 0, "012C", 0, 0, "")]
        [TestCase(0xFEB2, "012B", 0, "012D", 0, 0, "S")]
        [TestCase(0xFEB2, "012E", 0, "012C", 0, 0, "")]
        [TestCase(0xFEB2, "012F", 0, "012C", 0, 0, "")]
        public void Shift(int code, string source, int scale1, string expected, int scale2, int form, string flags)
        {
            Check(Run(code, 0, Packed(source, scale1), Room(expected.Length, scale2, form)), Packed(expected).Bytes, flags);
        }

        /// <summary>
        /// PCOMP compares and writes nothing.
        /// </summary>
        [TestCase("123C", 0, "123C", 0, "Z")]
        [TestCase("123C", 0, "124C", 0, "S")]
        [TestCase("124C", 0, "123C", 0, "")]
        [TestCase("124D", 0, "123C", 0, "S")]
        [TestCase("000D", 0, "000C", 0, "Z")]
        [TestCase("150C", 2, "015C", 1, "Z")]
        [TestCase("9999999C", 0, "1C", 0, "")]
        [TestCase("999999999999999999999999999999C", 0, "999999999999999999999999999999D", 0, "", Description = "the difference has a digit more than a field can have, and that is no overflow")]
        [TestCase("999999999999999999999999999999D", 0, "999999999999999999999999999999C", 0, "S")]
        public void Compare(string first, int scale1, string second, int scale2, string flags)
        {
            (uint Descriptor, string Bytes) other = Packed(second, scale2);
            Check(Run(0xFEB3, 0, Packed(first, scale1), other), other.Bytes, flags);
        }

        /// <summary>
        /// PPACK and PPACKR: from bytes to half bytes. The forms: 0 the sign in the last digit, 1 in a byte after it, 2 in the first digit, 3 in a byte in front, 4 none.
        /// </summary>
        [TestCase(0xFEB5, "30 30 38 7B", 0, 0, "0080C", 0, "")]
        [TestCase(0xFEB5, "31 32 33", 0, 0, "00123C", 0, "")]
        [TestCase(0xFEB5, "31 32 43", 0, 0, "00123C", 0, "")]
        [TestCase(0xFEB5, "31 32 4C", 0, 0, "00123D", 0, "S")]
        [TestCase(0xFEB5, "31 32 7D", 0, 0, "00120D", 0, "S")]
        [TestCase(0xFEB5, "31 32 33 2D", 0, 1, "00123D", 0, "S")]
        [TestCase(0xFEB5, "31 32 33 2B", 0, 1, "00123C", 0, "")]
        [TestCase(0xFEB5, "31 32 33 20", 0, 1, "00123C", 0, "")]
        [TestCase(0xFEB5, "4A 32 33", 0, 2, "00123D", 0, "S")]
        [TestCase(0xFEB5, "2D 31 32 33", 0, 3, "00123D", 0, "S")]
        [TestCase(0xFEB5, "31 32 33", 0, 4, "00123C", 0, "")]
        [TestCase(0xFEB5, "B1 B2 33", 0, 0, "00123C", 0, "")]
        [TestCase(0xFEB5, "31 32 35", 1, 0, "012C", 0, "")]
        [TestCase(0xFE92, "31 32 35", 1, 0, "013C", 0, "")]
        [TestCase(0xFEB5, "31 32 33 34", 0, 0, "234C", 0, "K BO")]
        public void Pack(int code, string source, int scale1, int form, string expected, int scale2, string flags)
        {
            int width = (source.Length + 1) / 3;
            Check(Run(code, 0, (Descriptor(width, scale1, form), source), Room(expected.Length, scale2)), Packed(expected).Bytes, flags);
        }

        /// <summary>
        /// PUPACK and PUPACKR: from half bytes to bytes.
        /// </summary>
        /// <remarks>
        /// The manual has two codes for a plus sign in a byte of its own, 40B and 53B, and does not say which one is written. 53B is a choice.
        /// </remarks>
        [TestCase(0xFEB6, "000C", 0, "30 30 30 30 30 7B", 0, 0, "Z")]
        [TestCase(0xFEB6, "123C", 0, "30 30 31 32 43", 0, 0, "")]
        [TestCase(0xFEB6, "123D", 0, "30 30 31 32 4C", 0, 0, "S")]
        [TestCase(0xFEB6, "120D", 0, "31 32 7D", 0, 0, "S")]
        [TestCase(0xFEB6, "123D", 0, "30 31 32 33 2D", 0, 1, "S")]
        [TestCase(0xFEB6, "123C", 0, "30 31 32 33 2B", 0, 1, "")]
        [TestCase(0xFEB6, "123D", 0, "4A 32 33", 0, 2, "S")]
        [TestCase(0xFEB6, "123D", 0, "2D 30 31 32 33", 0, 3, "S")]
        [TestCase(0xFEB6, "123D", 0, "30 31 32 33", 0, 4, "S")]
        [TestCase(0xFEB6, "1234C", 0, "33 44", 0, 0, "K BO")]
        [TestCase(0xFEB6, "125C", 1, "31 42", 0, 0, "")]
        [TestCase(0xFE93, "125C", 1, "31 43", 0, 0, "")]
        public void Unpack(int code, string source, int scale1, string expected, int scale2, int form, string flags)
        {
            Check(Run(code, 0, Packed(source, scale1), Room((expected.Length + 1) / 3, scale2, form)), expected, flags);
        }

        /// <summary>
        /// Wn WPCONV: the register to packed digits.
        /// </summary>
        [TestCase(0u, 0, "000C", "Z")]
        [TestCase(1234u, 0, "0001234C", "")]
        [TestCase(0xFFFFFFFFu, 0, "001D", "S")]
        [TestCase(0x7FFFFFFFu, 0, "2147483647C", "")]
        [TestCase(0x80000000u, 0, "2147483648D", "S")]
        [TestCase(12u, 2, "01200C", "")]
        [TestCase(1234u, 0, "234C", "K BO")]
        public void WordToPacked(uint value, int scale, string expected, string flags)
        {
            Result result = Run(0xFEB8, value, Room(expected.Length, scale));
            Check(result, Packed(expected).Bytes, flags);
            Assert.That(result.State.X[0], Is.EqualTo(value));
        }

        /// <summary>
        /// Wn PWCONV: packed digits to the register. What is behind the decimal point is cut off.
        /// </summary>
        [TestCase("000C", 0, 0u, "Z")]
        [TestCase("000D", 0, 0u, "Z")]
        [TestCase("0001234C", 0, 1234u, "")]
        [TestCase("12345678C", 0, 12345678u, "")]
        [TestCase("123456789D", 0, 0xF8A432EBu, "S")]
        [TestCase("2147483647C", 0, 0x7FFFFFFFu, "")]
        [TestCase("2147483647D", 0, 0x80000001u, "S")]
        [TestCase("0004D", 1, 0u, "Z")]
        [TestCase("00129C", 1, 12u, "")]
        [TestCase("012C", -2, 1200u, "")]
        public void PackedToWord(string source, int scale, uint expected, string flags)
        {
            Result result = Run(0xFEBC, 0x55555555, Packed(source, scale));
            Assert.That((result.State.X[0], result.Flags), Is.EqualTo((expected, flags)));
        }

        /// <summary>
        /// Wn PWCONV of a number that is too large for a word gives overflow (17.9).
        /// </summary>
        /// <remarks>
        /// Also of -2147483648, which has room: the microprogram adds the two halves of the number without a sign and tests the overflow of that
        /// sum (007253B), before it turns the sign (007255B). The word in the register is right.
        /// </remarks>
        [TestCase("2147483648D")]
        [TestCase("2147483648C")]
        [TestCase("2147483649D")]
        [TestCase("99999999999C")]
        [TestCase("99999999999999999999C")]
        [TestCase("100000000000000000000000C")]
        public void PackedToWord_TooLarge(string source)
        {
            Result result = Run(0xFEBC, 0, Packed(source));
            Assert.That(result.State.Ovfl, Is.EqualTo(1), $"{result.State.X[0]:X} {result.Flags}");
        }

        /// <summary>
        /// An operand with a code that is no digit, or no sign, gives an invalid operation. Nothing is written, and K is 1.
        /// </summary>
        [TestCase(0xFEB0, "1A3C", 0)]
        [TestCase(0xFEB0, "1231", 0)]
        [TestCase(0xFEB4, "1A3C", 0)]
        [TestCase(0xFEB2, "1A3C", 0)]
        [TestCase(0xFEB2, "1239", 0)]
        [TestCase(0xFEB6, "1A3C", 0)]
        [TestCase(0xFEB3, "1A3C", 0)]
        [TestCase(0xFEB0, "123C", -32)]
        public void InvalidOperands(int code, string first, int scale)
        {
            Result result = code is 0xFEB0 or 0xFEB4 ? Run(code, 0, Packed(first, scale), Packed("1C"), Room(4))
                : Run(code, 0, Packed(first, scale), code == 0xFEB3 ? Packed("001C") : Room(4));
            Assert.That((result.S1 & InvalidOperation) != 0, Is.True, result.Flags);
            Assert.That(result.State.K, Is.EqualTo(1));
            Assert.That(result.Destination[..8], Is.EqualTo(code == 0xFEB3 ? "001CFFFF" : "FFFFFFFF"));
        }

        /// <summary>
        /// A source in bytes with "no sign" in its descriptor and a code with a sign in it is invalid (17.7).
        /// </summary>
        [Test]
        public void PackOfASignInANumberWithoutOne()
        {
            Result result = Run(0xFEB5, 0, (Descriptor(3, 0, 4), "31324C"), Room(6));
            Assert.That((result.Flags.Contains("IVO", StringComparison.Ordinal), result.Destination[..6]), Is.EqualTo((true, "FFFFFF")));
        }
    }
}
