//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.CPU.MC6809.Tests
{
    /// <summary>
    /// Every row of Motorola's table of indexed addressing, run through the processor: the extra clocks, the extra bytes
    /// and the address.
    /// </summary>
    /// <remarks>
    /// The table is printed three times with the same numbers:
    ///  - MC6809-MC6809E Microprocessor Programming Manual, M6809PM(AD), 1981, Table F-2, page F-3.
    ///  - MC6809 data sheet DS9845-R2, 1983, Table 2, page 17.
    ///  - MC6809E data sheet, Table 2.
    /// Table 2-1 (page 2-3) of the manual has the postbytes only. It prints 1RR01100 for the 8-bit offset from a
    /// register, which is the postbyte of the offset from PC; the three tables above print 1RR01000.
    /// </remarks>
    [TestFixture]
    public sealed class MC6809IndexedAddressingTests : CpuMC6809TestFixture
    {
        private const ushort Program = 0x0400;
        private const ushort Pointer = 0x2000;

        // What an indirect form finds at the address it has worked out.
        private const ushort Target = 0x5678;

        // A and B have different signs, so that taking one for the other, or losing the sign, gives another address.
        private const byte A = 0x10;
        private const byte B = 0xF0;

        /// <summary>
        /// One row, with each of the four pointer registers and with three instructions of other lengths and clocks.
        /// </summary>
        /// <param name="form">
        /// How the assembler writes it.
        /// </param>
        /// <param name="postByte">
        /// The postbyte with X in its register field.
        /// </param>
        /// <param name="offset">
        /// The bytes after the postbyte in hexadecimal digits.
        /// </param>
        /// <param name="clocks">
        /// The extra clocks the table prints.
        /// </param>
        /// <param name="bytes">
        /// The extra bytes the table prints.
        /// </param>
        /// <param name="distance">
        /// The address less the pointer register, or less the next instruction for the forms with PC.
        /// </param>
        /// <param name="step">
        /// What the instruction adds to the pointer register.
        /// </param>
        [TestCase(",R", 0x84, "", 0, 0, 0, 0)]
        [TestCase("5,R", 0x05, "", 1, 0, 5, 0)]
        [TestCase("-16,R", 0x10, "", 1, 0, -16, 0)]
        [TestCase("8-bit n,R", 0x88, "80", 1, 1, -128, 0)]
        [TestCase("16-bit n,R", 0x89, "0123", 4, 2, 0x0123, 0)]
        [TestCase("A,R", 0x86, "", 1, 0, 0x10, 0)]
        [TestCase("B,R", 0x85, "", 1, 0, -16, 0)]
        [TestCase("D,R", 0x8B, "", 4, 0, 0x10F0, 0)]
        [TestCase(",R+", 0x80, "", 2, 0, 0, 1)]
        [TestCase(",R++", 0x81, "", 3, 0, 0, 2)]
        [TestCase(",-R", 0x82, "", 2, 0, -1, -1)]
        [TestCase(",--R", 0x83, "", 3, 0, -2, -2)]
        [TestCase("8-bit n,PCR", 0x8C, "80", 1, 1, -128, 0)]
        [TestCase("16-bit n,PCR", 0x8D, "0123", 5, 2, 0x0123, 0)]
        [TestCase("[,R]", 0x94, "", 3, 0, 0, 0)]
        [TestCase("[8-bit n,R]", 0x98, "80", 4, 1, -128, 0)]
        [TestCase("[16-bit n,R]", 0x99, "0123", 7, 2, 0x0123, 0)]
        [TestCase("[A,R]", 0x96, "", 4, 0, 0x10, 0)]
        [TestCase("[B,R]", 0x95, "", 4, 0, -16, 0)]
        [TestCase("[D,R]", 0x9B, "", 7, 0, 0x10F0, 0)]
        [TestCase("[,R++]", 0x91, "", 6, 0, 0, 2)]
        [TestCase("[,--R]", 0x93, "", 6, 0, -2, -2)]
        [TestCase("[8-bit n,PCR]", 0x9C, "80", 4, 1, -128, 0)]
        [TestCase("[16-bit n,PCR]", 0x9D, "0123", 8, 2, 0x0123, 0)]
        public void Row(string form, int postByte, string offset, int clocks, int bytes, int distance, int step)
        {
            bool fromPc = form.Contains("PCR", StringComparison.Ordinal);
            bool indirect = form.StartsWith('[');
            for (int register = 0; register < 4; register++)
            {
                // The clocks and bytes before the "+" in Table D-1 (pages D-3 and D-4): LDA 4+ 2+, CMPY 7+ 3+, CLR 6+ 2+.
                RunOne("A6", 4, 2);
                RunOne("10AC", 7, 3);
                RunOne("6F", 6, 2);

                void RunOne(string opcode, int baseClocks, int baseBytes)
                {
                    string what = $"{form}, register {register}, opcode {opcode}";
                    int next = Program + baseBytes + bytes;
                    int address = (fromPc ? next : Pointer) + distance;
                    bus.Memory[address] = Target >> 8;
                    bus.Memory[address + 1] = Target & 0xFF;
                    cpu.Registers.A = A;
                    cpu.Registers.B = B;
                    SetPointers();

                    byte[] code = Convert.FromHexString(opcode + (postByte + register * 0x20).ToString("X2") + offset);
                    int taken = LoadAndExecuteAt(Program, code);

                    Assert.That(taken, Is.EqualTo(baseClocks + clocks), what + ": clocks");
                    Assert.That(cpu.Registers.PC, Is.EqualTo(next), what + ": bytes");
                    Assert.That(cpu.Registers.LastExecutedEA, Is.EqualTo(indirect ? Target : address), what + ": address");
                    for (int i = 0; i < 4; i++)
                        Assert.That(PointerOf(i), Is.EqualTo(Pointer + (i == register ? step : 0)), what + $": register {i} after");
                }
            }
        }

        /// <summary>
        /// The last row, [n]: the address of the address follows the postbyte $9F. 5 extra clocks, 2 extra bytes.
        /// </summary>
        [Test]
        public void ExtendedIndirectRow()
        {
            bus.Memory[0x3000] = Target >> 8;
            bus.Memory[0x3001] = Target & 0xFF;
            bus.Memory[Target] = 0x42;

            int taken = LoadAndExecuteAt(Program, 0xA6, 0x9F, 0x30, 0x00);    // LDA [$3000]

            Assert.That(taken, Is.EqualTo(4 + 5));
            Assert.That(cpu.Registers.PC, Is.EqualTo(Program + 2 + 2));
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x42));
        }

        private void SetPointers()
        {
            cpu.Registers.X = Pointer;
            cpu.Registers.Y = Pointer;
            cpu.Registers.U = Pointer;
            cpu.Registers.S = Pointer;
        }

        // The register of a postbyte's register field: 0 is X, 1 is Y, 2 is U, 3 is S.
        private int PointerOf(int register)
        {
            switch (register)
            {
                case 0: return cpu.Registers.X;
                case 1: return cpu.Registers.Y;
                case 2: return cpu.Registers.U;
                default: return cpu.Registers.S;
            }
        }
    }
}
