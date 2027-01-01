//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.CPU.MC6809.Tests
{
    /// <summary>
    /// The arithmetic, logic and shift instructions over all their inputs. The expected values come from whole numbers:
    /// C is set when the unsigned result does not fit, V when the signed result does not fit. The flags an instruction
    /// touches are those of Motorola's MC6809-MC6809E Microprocessor Programming Manual, M6809PM(AD), 1981, Appendix A.
    /// A flag the manual calls undefined is not asked about, except V after DAA.
    /// </summary>
    [TestFixture]
    public sealed class MC6809ArithmeticTests : CpuMC6809TestFixture
    {
        private const ushort Program = 0x0400;
        private const ushort Operand = 0x2000;
        private const CCFlags Nzvc = CCFlags.N | CCFlags.Z | CCFlags.V | CCFlags.C;

        private static readonly int[] _wordEdges =
        {
            0x0000, 0x0001, 0x0002, 0x007F, 0x0080, 0x00FF, 0x0100, 0x0FFF, 0x1000, 0x4000, 0x7FFE, 0x7FFF,
            0x8000, 0x8001, 0xBFFF, 0xC000, 0xFEFF, 0xFF00, 0xFF7F, 0xFF80, 0xFFFE, 0xFFFF,
        };

        private void Run(CCFlags before)
        {
            cpu.Registers.CC = before;
            cpu.Registers.PC = Program;
            cpu.ExecuteOne();
        }

        private static CCFlags Flags(int value, bool overflow, bool carry, int bits)
        {
            CCFlags flags = CCFlags.None;
            if (value >= 1 << (bits - 1)) flags |= CCFlags.N;
            if (value == 0) flags |= CCFlags.Z;
            if (overflow) flags |= CCFlags.V;
            if (carry) flags |= CCFlags.C;
            return flags;
        }

        private static int Signed(int value, int bits) => value >= 1 << (bits - 1) ? value - (1 << bits) : value;

        private static bool Fits(int value, int bits) => value >= -(1 << (bits - 1)) && value < 1 << (bits - 1);

        private byte Accumulator(bool b) => b ? cpu.Registers.B : cpu.Registers.A;

        private void SetAccumulator(bool b, int value)
        {
            if (b) cpu.Registers.B = (byte)value;
            else cpu.Registers.A = (byte)value;
        }

        /// <summary>
        /// Every register value with every operand, with C clear and set: 131,072 inputs for one instruction.
        /// </summary>
        [TestCase(0x8B, false, +1, false, true, TestName = "ADDA_AllInputs")]
        [TestCase(0xCB, true, +1, false, true, TestName = "ADDB_AllInputs")]
        [TestCase(0x89, false, +1, true, true, TestName = "ADCA_AllInputs")]
        [TestCase(0xC9, true, +1, true, true, TestName = "ADCB_AllInputs")]
        [TestCase(0x80, false, -1, false, true, TestName = "SUBA_AllInputs")]
        [TestCase(0xC0, true, -1, false, true, TestName = "SUBB_AllInputs")]
        [TestCase(0x82, false, -1, true, true, TestName = "SBCA_AllInputs")]
        [TestCase(0xC2, true, -1, true, true, TestName = "SBCB_AllInputs")]
        [TestCase(0x81, false, -1, false, false, TestName = "CMPA_AllInputs")]
        [TestCase(0xC1, true, -1, false, false, TestName = "CMPB_AllInputs")]
        public void AddAndSubtract8(int opcode, bool b, int direction, bool withCarry, bool keepsResult)
        {
            bus.Memory[Program] = (byte)opcode;
            for (int input = 0; input < 0x20000; input++)
            {
                int left = input & 0xFF;
                int right = (input >> 8) & 0xFF;
                int carry = input >> 16;
                int extra = withCarry ? carry : 0;
                bus.Memory[Program + 1] = (byte)right;
                SetAccumulator(b, left);

                Run(carry != 0 ? CCFlags.C : CCFlags.None);

                int unsigned = left + direction * (right + extra);
                int signed = Signed(left, 8) + direction * (Signed(right, 8) + extra);
                int expected = (unsigned + 0x100) % 0x100;
                CCFlags flags = Flags(expected, !Fits(signed, 8), unsigned < 0 || unsigned > 0xFF, 8);
                CCFlags asked = Nzvc;
                if (direction > 0)
                {
                    asked |= CCFlags.H;
                    if (left % 16 + right % 16 + extra >= 16) flags |= CCFlags.H;
                }

                if (Accumulator(b) != (keepsResult ? expected : left) || (cpu.Registers.CC & asked) != flags)
                    Assert.Fail($"{left:X2}, {right:X2}, C={carry}: {Accumulator(b):X2} {cpu.Registers.CC}, expected {expected:X2} {flags}");
            }
        }

        /// <summary>
        /// The 16-bit additions, subtractions and compares at the edges. H is not affected.
        /// </summary>
        [TestCase("C3", "D", +1, true, TestName = "ADDD_Edges")]
        [TestCase("83", "D", -1, true, TestName = "SUBD_Edges")]
        [TestCase("1083", "D", -1, false, TestName = "CMPD_Edges")]
        [TestCase("8C", "X", -1, false, TestName = "CMPX_Edges")]
        [TestCase("108C", "Y", -1, false, TestName = "CMPY_Edges")]
        [TestCase("1183", "U", -1, false, TestName = "CMPU_Edges")]
        [TestCase("118C", "S", -1, false, TestName = "CMPS_Edges")]
        public void AddAndSubtract16(string opcode, string register, int direction, bool keepsResult)
        {
            byte[] code = Convert.FromHexString(opcode);
            code.CopyTo(bus.Memory, Program);
            for (int i = 0; i < _wordEdges.Length; i++)
            {
                for (int j = 0; j < _wordEdges.Length; j++)
                {
                    int left = _wordEdges[i];
                    int right = _wordEdges[j];
                    bus.Memory[Program + code.Length] = (byte)(right >> 8);
                    bus.Memory[Program + code.Length + 1] = (byte)right;
                    SetWord(register, (ushort)left);

                    // C and H set before: C must not be added in, H must stay.
                    Run(CCFlags.C | CCFlags.H);

                    int unsigned = left + direction * right;
                    int signed = Signed(left, 16) + direction * Signed(right, 16);
                    int expected = (unsigned + 0x10000) % 0x10000;
                    CCFlags flags = CCFlags.H | Flags(expected, !Fits(signed, 16), unsigned < 0 || unsigned > 0xFFFF, 16);
                    string what = $"{left:X4}, {right:X4}";
                    Assert.That(Word(register), Is.EqualTo((ushort)(keepsResult ? expected : left)), what);
                    Assert.That(cpu.Registers.CC, Is.EqualTo(flags), what);
                }
            }
        }

        private void SetWord(string register, ushort value)
        {
            switch (register)
            {
                case "D": cpu.Registers.D = value; break;
                case "X": cpu.Registers.X = value; break;
                case "Y": cpu.Registers.Y = value; break;
                case "U": cpu.Registers.U = value; break;
                default: cpu.Registers.S = value; break;
            }
        }

        private ushort Word(string register)
        {
            switch (register)
            {
                case "D": return cpu.Registers.D;
                case "X": return cpu.Registers.X;
                case "Y": return cpu.Registers.Y;
                case "U": return cpu.Registers.U;
                default: return cpu.Registers.S;
            }
        }

        /// <summary>
        /// ADDA or ADCA and then DAA is an addition of two-digit decimal numbers, for every pair of them (page A-36).
        /// </summary>
        [TestCase(0x8B, 0, TestName = "DAA_AfterADDA_AllPairs")]
        [TestCase(0x89, 0, TestName = "DAA_AfterADCA_AllPairs")]
        [TestCase(0x89, 1, TestName = "DAA_AfterADCA_WithCarry_AllPairs")]
        public void Daa(int opcode, int carry)
        {
            bus.Memory[Program] = (byte)opcode;
            bus.Memory[Program + 2] = 0x19;    // DAA
            for (int left = 0; left < 100; left++)
            {
                for (int right = 0; right < 100; right++)
                {
                    cpu.Registers.A = Bcd(left);
                    bus.Memory[Program + 1] = Bcd(right);
                    Run(carry != 0 ? CCFlags.C : CCFlags.None);
                    CCFlags half = cpu.Registers.CC & CCFlags.H;
                    cpu.ExecuteOne();

                    int sum = left + right + carry;
                    byte expected = Bcd(sum % 100);
                    string what = $"{left} + {right} + {carry}";
                    Assert.That(cpu.Registers.A, Is.EqualTo(expected), what);

                    // V is 0 in Table D-1 (page D-3) and undefined on page A-36. H is not affected.
                    Assert.That(cpu.Registers.CC, Is.EqualTo(half | Flags(expected, false, sum > 99, 8)), what);
                }
            }
        }

        private static byte Bcd(int value) => (byte)(value / 10 * 16 + value % 10);

        /// <summary>
        /// "C: set if a carry is generated or if the carry bit was set before the operation" (page A-36).
        /// </summary>
        [Test]
        public void Daa_KeepsACarryThatWasSet()
        {
            cpu.Registers.A = 0x00;
            LoadWithFlags(0x19, CCFlags.C);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x60));
            Assert.That(cpu.Registers.CC_C, Is.True);
        }

        private void LoadWithFlags(byte opcode, CCFlags before)
        {
            bus.Memory[Program] = opcode;
            Run(before);
        }

        /// <summary>
        /// The instructions with one operand, for A, B and memory: every value, with all of H, N, Z, V and C clear and
        /// then set. In memory the byte is read once and then written once, TST only reads (MC6809E data sheet, Figure 17,
        /// sheet 5).
        /// </summary>
        /// <param name="name">
        /// The instruction.
        /// </param>
        /// <param name="low">
        /// The low digit of its opcode: $4x is A, $5x is B, $7x is extended.
        /// </param>
        [TestCase("NEG", 0x0)]
        [TestCase("COM", 0x3)]
        [TestCase("LSR", 0x4)]
        [TestCase("ROR", 0x6)]
        [TestCase("ASR", 0x7)]
        [TestCase("ASL", 0x8)]
        [TestCase("ROL", 0x9)]
        [TestCase("DEC", 0xA)]
        [TestCase("INC", 0xC)]
        [TestCase("TST", 0xD)]
        [TestCase("CLR", 0xF)]
        public void OneOperand(string name, int low)
        {
            bool undefinedH = name == "NEG" || name == "ASR" || name == "ASL";
            CCFlags all = Nzvc | CCFlags.H;
            LogicalAccessNotes notes = new LogicalAccessNotes();
            cpu.WatchLogicalAccesses(notes.Note);
            for (int value = 0; value < 0x100; value++)
            {
                for (int set = 0; set < 2; set++)
                {
                    CCFlags before = set != 0 ? all : CCFlags.None;
                    int expected = OneOperandResult(name, value, before, out CCFlags flags);
                    CCFlags asked = undefinedH ? Nzvc : all;
                    string what = $"{name} {value:X2} {before}";

                    cpu.Registers.A = (byte)value;
                    LoadWithFlags((byte)(0x40 + low), before);
                    Assert.That(cpu.Registers.A, Is.EqualTo((byte)expected), what + " A");
                    Assert.That(cpu.Registers.CC & asked, Is.EqualTo(flags & asked), what + " A");

                    cpu.Registers.B = (byte)value;
                    LoadWithFlags((byte)(0x50 + low), before);
                    Assert.That(cpu.Registers.B, Is.EqualTo((byte)expected), what + " B");
                    Assert.That(cpu.Registers.CC & asked, Is.EqualTo(flags & asked), what + " B");
                    Assert.That(notes.Take(), Is.Empty, what);

                    bus.Memory[Operand] = (byte)value;
                    bus.Memory[Program + 1] = Operand >> 8;
                    bus.Memory[Program + 2] = Operand & 0xFF;
                    LoadWithFlags((byte)(0x70 + low), before);
                    Assert.That(bus.Memory[Operand], Is.EqualTo((byte)expected), what + " memory");
                    Assert.That(cpu.Registers.CC & asked, Is.EqualTo(flags & asked), what + " memory");
                    string accesses = name == "TST" ? $"R2000={value:X2}" : $"R2000={value:X2} W2000={expected:X2}";
                    Assert.That(notes.Take(), Is.EqualTo(accesses), what);
                }
            }
        }

        // What Appendix A says, in whole numbers.
        private static int OneOperandResult(string name, int value, CCFlags before, out CCFlags flags)
        {
            int carry = (before & CCFlags.C) != 0 ? 1 : 0;
            bool oldV = (before & CCFlags.V) != 0;
            int result;
            bool overflow = false;
            bool carryOut = carry != 0;
            switch (name)
            {
                case "NEG": result = (256 - value) % 256; overflow = value == 128; carryOut = value != 0; break;
                case "COM": result = 255 - value; carryOut = true; break;
                case "LSR": result = value / 2; overflow = oldV; carryOut = value % 2 == 1; break;
                case "ROR": result = value / 2 + carry * 128; overflow = oldV; carryOut = value % 2 == 1; break;
                case "ASR": result = value / 2 + (value >= 128 ? 128 : 0); overflow = oldV; carryOut = value % 2 == 1; break;
                case "ASL": result = value * 2 % 256; overflow = !Fits(Signed(value, 8) * 2, 8); carryOut = value >= 128; break;
                case "ROL": result = value * 2 % 256 + carry; overflow = !Fits(Signed(value, 8) * 2, 8); carryOut = value >= 128; break;
                case "DEC": result = (value + 255) % 256; overflow = value == 128; break;
                case "INC": result = (value + 1) % 256; overflow = value == 127; break;
                case "TST": result = value; break;
                default: result = 0; carryOut = false; break;
            }
            flags = (before & CCFlags.H) | Flags(result, overflow, carryOut, 8);
            return result;
        }

        /// <summary>
        /// AND, BIT, EOR and OR: V is cleared, H and C are not affected.
        /// </summary>
        [TestCase(0x84, 0xC4, "AND")]
        [TestCase(0x85, 0xC5, "BIT")]
        [TestCase(0x88, 0xC8, "EOR")]
        [TestCase(0x8A, 0xCA, "OR")]
        public void Logic(int opcodeA, int opcodeB, string name)
        {
            CCFlags kept = CCFlags.H | CCFlags.C;
            for (int input = 0; input < 0x10000; input++)
            {
                int left = input & 0xFF;
                int right = input >> 8;
                int result = 0;
                for (int bit = 1; bit < 256; bit *= 2)
                {
                    int ones = left / bit % 2 + right / bit % 2;
                    if (name == "EOR" ? ones == 1 : name == "OR" ? ones > 0 : ones == 2) result += bit;
                }

                CCFlags expected = kept | Flags(result, false, false, 8);
                int stored = name == "BIT" ? left : result;
                bus.Memory[Program + 1] = (byte)right;
                for (int b = 0; b < 2; b++)
                {
                    bus.Memory[Program] = (byte)(b != 0 ? opcodeB : opcodeA);
                    SetAccumulator(b != 0, left);
                    Run(kept | CCFlags.V);
                    if (Accumulator(b != 0) != stored || cpu.Registers.CC != expected)
                        Assert.Fail($"{name} {left:X2}, {right:X2}: {Accumulator(b != 0):X2} {cpu.Registers.CC}");
                }
            }
        }

        /// <summary>
        /// MUL: Z from the product, C is bit 7 of its low byte, the other flags are not affected (page A-48).
        /// </summary>
        [Test]
        public void Mul_AllInputs()
        {
            bus.Memory[Program] = 0x3D;
            CCFlags kept = CCFlags.H | CCFlags.N | CCFlags.V;
            for (int input = 0; input < 0x10000; input++)
            {
                cpu.Registers.D = (ushort)input;
                Run(kept);
                int product = (input >> 8) * (input & 0xFF);
                CCFlags expected = kept;
                if (product == 0) expected |= CCFlags.Z;
                if (product % 256 >= 128) expected |= CCFlags.C;
                if (cpu.Registers.D != product || cpu.Registers.CC != expected)
                    Assert.Fail($"{input:X4}: {cpu.Registers.D:X4} {cpu.Registers.CC}");
            }
        }

        /// <summary>
        /// SEX: A becomes the sign of B; H, V and C are not affected (page A-62).
        /// </summary>
        [Test]
        public void Sex_AllInputs()
        {
            bus.Memory[Program] = 0x1D;
            CCFlags kept = CCFlags.H | CCFlags.V | CCFlags.C;
            for (int value = 0; value < 0x100; value++)
            {
                cpu.Registers.D = (ushort)(0x5500 + value);
                Run(kept);
                int expected = value < 128 ? value : 0xFF00 + value;
                Assert.That(cpu.Registers.D, Is.EqualTo((ushort)expected));
                Assert.That(cpu.Registers.CC, Is.EqualTo(kept | Flags(expected, false, false, 16)));
            }
        }

        /// <summary>
        /// The 5-bit offset of indexed addressing goes from -16 to +15 (page 2-3).
        /// </summary>
        [Test]
        public void FiveBitOffset_AllValues()
        {
            bus.Memory[Program] = 0x31;    // LEAY n,X
            for (int offset = -16; offset <= 15; offset++)
            {
                cpu.Registers.X = 0x0008;
                bus.Memory[Program + 1] = (byte)((offset + 32) % 32);
                Run(CCFlags.None);
                Assert.That(cpu.Registers.Y, Is.EqualTo((ushort)(0x0008 + offset)), $"offset {offset}");
            }
        }
    }
}
