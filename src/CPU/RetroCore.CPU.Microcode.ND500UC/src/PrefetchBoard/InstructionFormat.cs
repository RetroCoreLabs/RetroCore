//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Microcode.ND500UC.PrefetchBoard
{
    /// <summary>The access codes of the operand lists in ND-05.009.4, chapter 9.</summary>
    public enum OperandAccess : byte
    {
        /// <summary>r: read.</summary>
        Read = 0,

        /// <summary>w: write.</summary>
        Write = 1,

        /// <summary>rw (and rwl): read and write.</summary>
        ReadWrite = 2,

        /// <summary>aa: only the address is wanted.</summary>
        Address = 3,
    }

    /// <summary>One general operand as the manual lists it: access and type.</summary>
    public readonly struct OperandFormat
    {
        /// <summary>The access code.</summary>
        public readonly OperandAccess Access;

        /// <summary>The data type.</summary>
        public readonly OperandType Type;

        /// <summary>
        /// Prefetch steps this operand takes: one, or two for a double that is read or
        /// written (most significant half first), or four for a double that is read and then
        /// written: 000156B, 001431B, 001106B and 001107B for D INCR.
        /// </summary>
        public readonly int Steps;

        /// <summary>Creates an operand that takes the usual number of steps.</summary>
        /// <param name="access">The access code.</param>
        /// <param name="type">The data type.</param>
        public OperandFormat(OperandAccess access, OperandType type)
            : this(access, type, type != OperandType.Double || access == OperandAccess.Address ? 1
                : access == OperandAccess.ReadWrite ? 4 : 2)
        {
        }

        /// <summary>Creates an operand with its own number of steps.</summary>
        /// <param name="access">The access code.</param>
        /// <param name="type">The data type.</param>
        /// <param name="steps">Prefetch steps.</param>
        public OperandFormat(OperandAccess access, OperandType type, int steps)
        {
            Access = access;
            Type = type;
            Steps = steps;
        }
    }

    /// <summary>
    /// What the prefetch knows about an instruction from its code alone.
    /// </summary>
    /// <remarks>
    /// <para>On the board this is in PROMs addressed by the 11-bit operation code (EP of the
    /// prefetch status register, NEC-01 3.17.1). The PROMs are not copied. The rows here are the
    /// instruction formats printed in ND-05.009.4, chapters 10 to 16, and the tests check each row
    /// against the microcode that has to fit it.</para>
    /// <para>Rows so far: instructions with no general operand and with one. A code without a row
    /// has <see cref="Known"/> false.</para>
    /// </remarks>
    public sealed class InstructionFormat
    {
        /// <summary>Number of operation codes: 11 bits.</summary>
        public const int CodeCount = 0x800;

        private static readonly InstructionFormat Unknown = new InstructionFormat(false, OperandType.Word, false, []);
        private static readonly InstructionFormat[] Table = Build();

        /// <summary>True when this code has a row.</summary>
        public readonly bool Known;

        /// <summary>The data type of the instruction (what ORT selects).</summary>
        public readonly OperandType Type;

        /// <summary>
        /// The low two bits of the code name a register: the "n" of the assembly notation.
        /// </summary>
        public readonly bool HasRegister;

        /// <summary>The general operands in the order they follow the code.</summary>
        public readonly OperandFormat[] Operands;

        /// <summary>Bytes of the jump displacement after the operands: 0, 1 or 2.</summary>
        public readonly int DisplacementBytes;

        private InstructionFormat(bool known, OperandType type, bool hasRegister, OperandFormat[] operands, int displacementBytes = 0)
        {
            Known = known;
            Type = type;
            HasRegister = hasRegister;
            Operands = operands;
            DisplacementBytes = displacementBytes;
        }

        /// <summary>
        /// True when the first byte starts a two-byte code: its six top bits are ones.
        /// </summary>
        /// <param name="firstByte">First byte of the instruction.</param>
        /// <returns>True for a long code.</returns>
        /// <remarks>NEC-01 3.17.1: "the codes 11111xx do not exist for short codes. When the six
        /// most significant bits are one, it means long operation code."</remarks>
        public static bool IsLongCode(byte firstByte)
        {
            return firstByte >= 0xFC;
        }

        /// <summary>
        /// The 11-bit operation code EP (not complemented): bit 10 set for a long code, then
        /// ten bits of it; a short code has its eight bits.
        /// </summary>
        /// <param name="code">The code as the manual writes it, 0-373B or 176000B-177777B.</param>
        /// <returns>The index, 0 to 3777B.</returns>
        public static int OperationCode(int code)
        {
            return code > 0xFF ? 0x400 | (code & 0x3FF) : code;
        }

        /// <summary>Finds the row of an operation code.</summary>
        /// <param name="operationCode">From <see cref="OperationCode"/>.</param>
        /// <returns>The row; <see cref="Known"/> is false when there is none.</returns>
        public static InstructionFormat Find(int operationCode)
        {
            return Table[operationCode];
        }

        private static InstructionFormat[] Build()
        {
            const OperandType Bi = OperandType.Bit;
            const OperandType By = OperandType.Byte;
            const OperandType H = OperandType.Halfword;
            const OperandType W = OperandType.Word;
            const OperandType F = OperandType.Float;
            const OperandType D = OperandType.Double;
            const OperandAccess R = OperandAccess.Read;
            const OperandAccess Wr = OperandAccess.Write;
            const OperandAccess Rw = OperandAccess.ReadWrite;
            const OperandAccess Aa = OperandAccess.Address;

            InstructionFormat[] t = new InstructionFormat[CodeCount];
            System.Array.Fill(t, Unknown);

            // One line per section. Codes are hexadecimal; the section numbers are those of
            // ND-05.009.4. "Reg" rows cover four codes, one per register.

            // 10.1 load, 10.4 store
            Reg(t, 0xFC04, Bi, R); Reg(t, 0x04, By, R); Reg(t, 0x08, H, R); Reg(t, 0x0C, W, R); Reg(t, 0x10, F, R); Reg(t, 0x14, D, R);
            // Store bit takes two steps on its destination: 000010B works on the register, then after PCONT
            // 001116B has the old byte on the B bus to change one bit of it.
            Four(t, 0xFC0C, new InstructionFormat(true, Bi, true, [new OperandFormat(Wr, Bi, 2)]));
            Reg(t, 0x1C, By, Wr); Reg(t, 0xFC10, H, Wr); Reg(t, 0x20, W, Wr); Reg(t, 0x24, F, Wr); Reg(t, 0x28, D, Wr);
            // 10.2, 10.3, 10.5, 10.6: B and R registers
            One(t, 0xFC08, W, R); One(t, 0x18, W, R); One(t, 0xFC0A, W, Wr); One(t, 0xFC09, W, Wr);
            // 10.9 compare, 10.11 test
            Reg(t, 0xFC18, Bi, R); Reg(t, 0x30, By, R); Reg(t, 0xFC1C, H, R); Reg(t, 0x34, W, R); Reg(t, 0x38, F, R); Reg(t, 0x3C, D, R);
            One(t, 0x41, Bi, R); One(t, 0x42, By, R); One(t, 0x43, H, R); One(t, 0x44, W, R); One(t, 0x45, F, R); One(t, 0x46, D, R);
            // 10.12 negate, 10.13 invert, 10.14 invert with carry, 10.15 absolute, 10.16 clear. Negate and
            // absolute have one code for F and D: only the sign, in the most significant half, changes.
            Reg(t, 0xFE08, By); Reg(t, 0xFE0C, H); Reg(t, 0x90, W); Reg(t, 0x94, F);
            Reg(t, 0xFE10, Bi); Reg(t, 0xFE14, By); Reg(t, 0xFE18, H); Reg(t, 0x98, W);
            Reg(t, 0xFF10, W);
            Reg(t, 0xFF00, By); Reg(t, 0xFF04, H); Reg(t, 0xFF08, W); Reg(t, 0xFF0C, F);
            Reg(t, 0x84, W); Reg(t, 0x88, F); Reg(t, 0x8C, D);
            // 10.17 store zero, 10.18 set to one, 10.19 increment, 10.20 decrement. The manual prints "w" for the
            // two bit forms, but 000141B and 000146B change one bit of the old byte on the B bus.
            One(t, 0xFC85, Bi, Rw); One(t, 0x48, By, Wr); One(t, 0x49, H, Wr); One(t, 0x4A, W, Wr); One(t, 0x4B, F, Wr); One(t, 0x4C, D, Wr);
            One(t, 0xFC86, Bi, Rw); One(t, 0xFC87, By, Wr); One(t, 0xFC88, H, Wr); One(t, 0x4D, W, Wr); One(t, 0x47, F, Wr); One(t, 0xFC89, D, Wr);
            One(t, 0xFC8A, By, Rw); One(t, 0x4E, H, Rw); One(t, 0x4F, W, Rw); One(t, 0x50, F, Rw); One(t, 0xFC8B, D, Rw);
            One(t, 0xFC8C, By, Rw); One(t, 0xFC8D, H, Rw); One(t, 0x51, W, Rw); One(t, 0xFC8E, F, Rw); One(t, 0xFC8F, D, Rw);
            // 10.21 and, 10.22 or, 10.23 exclusive or
            Reg(t, 0xFDCC, Bi, R); Reg(t, 0xFC90, By, R); Reg(t, 0xFC94, H, R); Reg(t, 0xE4, W, R);
            Reg(t, 0xFDF8, Bi, R); Reg(t, 0xFC98, By, R); Reg(t, 0xFC9C, H, R); Reg(t, 0xA0, W, R);
            Reg(t, 0xFDFC, Bi, R); Reg(t, 0xFCA0, By, R); Reg(t, 0xFCA4, H, R); Reg(t, 0xA4, W, R);
            // 10.34 integer part, 10.35 the same with rounding
            Reg(t, 0xFE60, F, R); Reg(t, 0xFE64, D, R); Reg(t, 0xFE68, F, R); Reg(t, 0xFE6C, D, R);
            // 11.1 add, 11.2 subtract, 11.3 multiply, 11.4 divide
            Reg(t, 0xFC34, By, R); Reg(t, 0xFC38, H, R); Reg(t, 0x54, W, R); Reg(t, 0x58, F, R); Reg(t, 0x5C, D, R);
            Reg(t, 0xFC3C, By, R); Reg(t, 0xFC40, H, R); Reg(t, 0x60, W, R); Reg(t, 0x64, F, R); Reg(t, 0x68, D, R);
            Reg(t, 0xFC44, By, R); Reg(t, 0xFC48, H, R); Reg(t, 0x6C, W, R); Reg(t, 0x70, F, R); Reg(t, 0x74, D, R);
            Reg(t, 0xFC4C, By, R); Reg(t, 0xFC50, H, R); Reg(t, 0x78, W, R); Reg(t, 0x7C, F, R); Reg(t, 0xE8, D, R);
            // 11.17 add with carry, 11.18 subtract with carry
            Reg(t, 0xFE40, W, R); Reg(t, 0xFE44, W, R);
            // 12.4 square root
            Reg(t, 0xFCD4, F, R); Reg(t, 0xFCD8, D, R);
            // 12.5 to 12.10, 12.12 to 12.15: the functions
            Reg(t, 0xFF58, F, R); Reg(t, 0xFF84, D, R); Reg(t, 0xFF5C, F, R); Reg(t, 0xFF88, D, R);
            Reg(t, 0xFF60, F, R); Reg(t, 0xFF8C, D, R); Reg(t, 0xFF64, F, R); Reg(t, 0xFF90, D, R);
            Reg(t, 0xFF68, F, R); Reg(t, 0xFF94, D, R); Reg(t, 0xFF6C, F, R); Reg(t, 0xFF98, D, R);
            Reg(t, 0xFF74, F, R); Reg(t, 0xFFA0, D, R); Reg(t, 0xFF78, F, R); Reg(t, 0xFFA4, D, R);
            Reg(t, 0xFF7C, F, R); Reg(t, 0xFFA8, D, R); Reg(t, 0xFF80, F, R); Reg(t, 0xFFAC, D, R);
            // 15.4 load address, 15.5 into R, 15.6 into B. W and F share a code; both scale by 4.
            Reg(t, 0xFE20, Bi, Aa); Reg(t, 0xFE24, By, Aa); Reg(t, 0xFE28, H, Aa); Reg(t, 0xFD3C, W, Aa); Reg(t, 0xFE2C, D, Aa);
            One(t, 0xFC55, Bi, Aa); One(t, 0xFC5A, By, Aa); One(t, 0xFCB1, H, Aa); One(t, 0xBE, W, Aa); One(t, 0xFCB2, D, Aa);
            One(t, 0xFCB3, Bi, Aa); One(t, 0xFCBC, By, Aa); One(t, 0xFD37, H, Aa); One(t, 0xFD63, W, Aa); One(t, 0xFD38, D, Aa);
            // 13.3 conditional jumps 304B to 333B: the even code has a byte displacement, the odd a halfword.
            // Bit 0 of the code is part of the condition's pair here, not a register number.
            for (int code = 0xC4; code <= 0xDB; code++)
            {
                t[OperationCode(code)] = new InstructionFormat(true, W, false, [], 1 + (code & 1));
            }

            // 13.3, second format: the number of a status bit comes before the displacement. Of each pair in
            // the table the byte form is listed first.
            Jump(t, 0xFC7B, By, 1); Jump(t, 0xFD64, By, 2); Jump(t, 0xFD65, By, 1); Jump(t, 0xFC84, By, 2);

            // 15.10 no operation, 15.11 set flag, 15.12 clear flag
            None(t, 0x03); None(t, 0xFE02); None(t, 0xFE03);
            // 16.9 load and store half a double register
            Reg(t, 0xFE30, W, R); Reg(t, 0xFE34, W, R); Reg(t, 0xFE38, W, Wr); Reg(t, 0xFE3C, W, Wr);
            return t;
        }

        private static void None(InstructionFormat[] t, int code)
        {
            t[OperationCode(code)] = new InstructionFormat(true, OperandType.Word, false, []);
        }

        private static void One(InstructionFormat[] t, int code, OperandType type, OperandAccess access)
        {
            t[OperationCode(code)] = new InstructionFormat(true, type, false, [new OperandFormat(access, type)]);
        }

        private static void Jump(InstructionFormat[] t, int code, OperandType type, int displacementBytes)
        {
            t[OperationCode(code)] = new InstructionFormat(true, type, false, [new OperandFormat(OperandAccess.Read, type)], displacementBytes);
        }

        private static void Reg(InstructionFormat[] t, int code, OperandType type)
        {
            Four(t, code, new InstructionFormat(true, type, true, []));
        }

        private static void Reg(InstructionFormat[] t, int code, OperandType type, OperandAccess access)
        {
            Four(t, code, new InstructionFormat(true, type, true, [new OperandFormat(access, type)]));
        }

        private static void Four(InstructionFormat[] t, int code, InstructionFormat row)
        {
            int first = OperationCode(code);
            for (int n = 0; n < 4; n++)
            {
                t[first + n] = row;
            }
        }
    }
}
