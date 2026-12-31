//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Microcode.ND500UC.PrefetchBoard
{
    /// <summary>What an address code (the first byte of an operand specifier) selects.</summary>
    public enum OperandClass : byte
    {
        /// <summary>300B, "Not used" in ND-05.009.4 appendix A.</summary>
        Illegal = 0,

        /// <summary>The operand is in data memory.</summary>
        Memory = 1,

        /// <summary>The operand is one of the four registers (320B-323B).</summary>
        Register = 2,

        /// <summary>The operand is in the instruction itself.</summary>
        Constant = 3,

        /// <summary>Prefix 360B-363B: the specifier that follows addresses a descriptor.</summary>
        DescriptorPrefix = 4,

        /// <summary>Prefix 310B: the specifier that follows is on the alternative domain.</summary>
        AlternativePrefix = 5,
    }

    /// <summary>The register an address calculation starts from.</summary>
    public enum OperandBase : byte
    {
        /// <summary>No base: the data part is the address.</summary>
        None = 0,

        /// <summary>The B register (local addressing).</summary>
        B = 1,

        /// <summary>The R register (record addressing).</summary>
        R = 2,

        /// <summary>The register in the address code (pre-indexed addressing).</summary>
        Index = 3,
    }

    /// <summary>
    /// Instruction operand types, coded as the microword TYP field (0 to 3). Bit and
    /// double have no TYP code of their own.
    /// </summary>
    public enum OperandType : byte
    {
        /// <summary>32-bit integer.</summary>
        Word = 0,

        /// <summary>Single precision float.</summary>
        Float = 1,

        /// <summary>16-bit integer.</summary>
        Halfword = 2,

        /// <summary>8-bit integer.</summary>
        Byte = 3,

        /// <summary>One bit.</summary>
        Bit = 4,

        /// <summary>Double precision float.</summary>
        Double = 5,
    }

    /// <summary>
    /// The entries of Table 13 in ND-05.009.4: what happens to a constant when it is
    /// the operand of an instruction of a given type.
    /// </summary>
    public enum ConstantTreatment : byte
    {
        /// <summary>IOS: illegal operand specifier trap condition.</summary>
        IllegalOperand = 0,

        /// <summary>NC: used as it is.</summary>
        None = 1,

        /// <summary>BZ: bit zero of the constant is the operand.</summary>
        BitZero = 2,

        /// <summary>SX: sign extended.</summary>
        SignExtend = 3,

        /// <summary>CF: converted to single precision float.</summary>
        ConvertToFloat = 4,

        /// <summary>CDF: converted to double precision float.</summary>
        ConvertToDouble = 5,

        /// <summary>32LZ: the 32 least significant bits are zero.</summary>
        LeastHalfZero = 6,
    }

    /// <summary>
    /// The signals the prefetch board gets from ONE address code. This is a decoder
    /// only: it reads no register and no memory, and it knows nothing of the other
    /// operands of the instruction.
    /// </summary>
    /// <remarks>
    /// Source: ND-05.009.4, 8.3 (survey of addressing modes) and appendix A (address
    /// codes). Written from those tables, not from <see cref="Prefetch500"/>.
    /// </remarks>
    public readonly struct OperandSpecifier
    {
        /// <summary>What the address code selects.</summary>
        public readonly OperandClass Class;

        /// <summary>The register the address starts from.</summary>
        public readonly OperandBase Base;

        /// <summary>
        /// Bytes that follow the address code: 0 for the short forms, otherwise 1, 2,
        /// 4 or (double constant) 8.
        /// </summary>
        public readonly byte DataBytes;

        /// <summary>
        /// Low six bits of a short address code: the displacement in WORDS, or the
        /// short constant before sign extension. 0 for all other codes.
        /// </summary>
        public readonly byte Short;

        /// <summary>
        /// Register number 0-3 (R1-R4) from the low two bits, for the codes that name
        /// a register. 0 for all other codes.
        /// </summary>
        public readonly byte RegisterIndex;

        /// <summary>The address points to a word that holds the address.</summary>
        public readonly bool Indirect;

        /// <summary>The scaled register <see cref="RegisterIndex"/> is added last.</summary>
        public readonly bool PostIndexed;

        private OperandSpecifier(OperandClass cls, OperandBase from, int dataBytes, int shortPart, int register,
            bool indirect, bool postIndexed)
        {
            Class = cls;
            Base = from;
            DataBytes = (byte)dataBytes;
            Short = (byte)shortPart;
            RegisterIndex = (byte)register;
            Indirect = indirect;
            PostIndexed = postIndexed;
        }

        /// <summary>Decodes one address code.</summary>
        /// <param name="addressCode">The byte from the instruction stream.</param>
        /// <returns>The signals for this code.</returns>
        public static OperandSpecifier Decode(byte addressCode)
        {
            return s_table[addressCode];
        }

        private static readonly OperandSpecifier[] s_table = BuildTable();

        private static OperandSpecifier[] BuildTable()
        {
            OperandSpecifier[] table = new OperandSpecifier[256];
            for (int code = 0; code < table.Length; code++)
            {
                table[code] = Take((byte)code);
            }

            return table;
        }

        private static OperandSpecifier Take(byte addressCode)
        {
            int low6 = addressCode & 0x3F;
            int y = addressCode & 3;

            // 000B, 100B and 200B: the short forms, value in the code itself.
            switch (addressCode >> 6)
            {
                case 0:
                    return new OperandSpecifier(OperandClass.Constant, OperandBase.None, 0, low6, 0, false, false);
                case 1:
                    return new OperandSpecifier(OperandClass.Memory, OperandBase.B, 0, low6, 0, false, false);
                case 2:
                    return new OperandSpecifier(OperandClass.Memory, OperandBase.R, 0, low6, 0, false, false);
                default:
                    break;
            }

            // 3xxB: bits 2-5 pick the group. For the groups that hold a register in
            // bits 0-1 the size of the data part is in bits 2-3.
            int group = low6 >> 2;
            int sizeInGroup = SizeOf(group & 3);
            switch (group)
            {
                case 0x0:   // 300B not used, 301B-303B local
                    return y == 0
                        ? default
                        : new OperandSpecifier(OperandClass.Memory, OperandBase.B, SizeOf(y), 0, 0, false, false);
                case 0x1:   // 304B absolute, 305B-307B local indirect
                    return y == 0
                        ? new OperandSpecifier(OperandClass.Memory, OperandBase.None, 4, 0, 0, false, false)
                        : new OperandSpecifier(OperandClass.Memory, OperandBase.B, SizeOf(y), 0, 0, true, false);
                case 0x2:   // 310B alternative prefix, 311B-313B record
                    return y == 0
                        ? new OperandSpecifier(OperandClass.AlternativePrefix, OperandBase.None, 0, 0, 0, false, false)
                        : new OperandSpecifier(OperandClass.Memory, OperandBase.R, SizeOf(y), 0, 0, false, false);
                case 0x3:   // 314B double, 315B byte, 316B halfword, 317B word or float constant
                    return new OperandSpecifier(OperandClass.Constant, OperandBase.None, y == 0 ? 8 : SizeOf(y), 0, 0,
                        false, false);
                case 0x4:   // 320B-323B
                    return new OperandSpecifier(OperandClass.Register, OperandBase.None, 0, 0, y, false, false);
                case 0x5:   // 324B, 330B, 334B local, post-indexed
                case 0x6:
                case 0x7:
                    return new OperandSpecifier(OperandClass.Memory, OperandBase.B, sizeInGroup, 0, y, false, true);
                case 0x8:   // 340B absolute, post-indexed
                    return new OperandSpecifier(OperandClass.Memory, OperandBase.None, 4, 0, y, false, true);
                case 0x9:   // 344B, 350B, 354B local indirect, post-indexed
                case 0xA:
                case 0xB:
                    return new OperandSpecifier(OperandClass.Memory, OperandBase.B, sizeInGroup, 0, y, true, true);
                case 0xC:   // 360B-363B
                    return new OperandSpecifier(OperandClass.DescriptorPrefix, OperandBase.None, 0, 0, y, false, false);
                default:    // 364B, 370B, 374B pre-indexed
                    return new OperandSpecifier(OperandClass.Memory, OperandBase.Index, sizeInGroup, 0, y, false, false);
            }
        }

        /// <summary>
        /// Table 13 of ND-05.009.4: how a constant is treated for an instruction operand
        /// type.
        /// </summary>
        /// <param name="operandType">The type the instruction asks for.</param>
        /// <param name="constantBytes">
        /// <see cref="DataBytes"/> of the constant: 0 short, 1 byte, 2 halfword, 4 word or
        /// float (one address code for both), 8 double.
        /// </param>
        /// <returns>The entry in the table.</returns>
        public static ConstantTreatment TreatConstant(OperandType operandType, int constantBytes)
        {
            switch (operandType)
            {
                case OperandType.Bit:
                    return constantBytes == 0 ? ConstantTreatment.BitZero : ConstantTreatment.IllegalOperand;
                case OperandType.Byte:
                    return Integer(constantBytes, 1);
                case OperandType.Halfword:
                    return Integer(constantBytes, 2);
                case OperandType.Word:
                    return Integer(constantBytes, 4);
                case OperandType.Float:
                    return constantBytes > 4 ? ConstantTreatment.IllegalOperand
                        : constantBytes == 4 ? ConstantTreatment.None
                        : ConstantTreatment.ConvertToFloat;
                default:
                    return constantBytes == 8 ? ConstantTreatment.None
                        : constantBytes == 4 ? ConstantTreatment.LeastHalfZero
                        : ConstantTreatment.ConvertToDouble;
            }
        }

        private static ConstantTreatment Integer(int constantBytes, int operandBytes)
        {
            return constantBytes > operandBytes ? ConstantTreatment.IllegalOperand
                : constantBytes == operandBytes ? ConstantTreatment.None
                : ConstantTreatment.SignExtend;
        }

        // Size field 1, 2, 3 = 1, 2, 4 bytes.
        private static int SizeOf(int field)
        {
            return field == 3 ? 4 : field;
        }
    }
}
