//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// Turns instruction bytes into IBM assembler form, for example <c>L 1,32(3,12)</c>.
    /// </summary>
    /// <remarks>
    /// <para><b>Notation.</b> The machine-instruction operand forms of GX20-1850-3 and
    /// GA22-7000-4 Appendix C, with numbers written as the assembler accepts them:</para>
    ///  - registers, masks, displacements and lengths in decimal;
    ///  - an SS length is the length in bytes, one more than the field (GA22-6821-8: "the length code ... specifies the number of additional bytes");
    ///  - an SI immediate in hexadecimal as <c>X'40'</c>; SVC's number in decimal;
    ///  - RX: no index and no base is <c>32</c>; base only is <c>32(,12)</c>; index only is written <c>32(3,0)</c>, never <c>32(3)</c>, because the assembler would read <c>32(3)</c> as index 3 too but a reader may take the 3 for a base;
    ///  - RS, SI and S: base 0 is left out, <c>32</c> instead of <c>32(0)</c>;
    ///  - an operation code the model does not have is written <c>DC X'..'</c> with its bytes.
    /// <para>The disassembler never reads through the execution path: it peeks storage through
    /// <see cref="S370Cpu.ReadByteForDebugger"/>, which changes nothing.</para>
    /// </remarks>
    public sealed class S370Disassembler : DisassemblerBase
    {
        /// <summary>
        /// The CPU whose storage is read.
        /// </summary>
        private readonly S370Cpu _cpu;

        /// <summary>
        /// The model's instruction tables.
        /// </summary>
        private readonly S370Instructionset _inst;

        /// <summary>
        /// Build a disassembler for <paramref name="cpu"/>.
        /// </summary>
        /// <param name="cpu">
        /// The CPU.
        /// </param>
        /// <param name="inst">
        /// The model's instruction tables.
        /// </param>
        internal S370Disassembler(S370Cpu cpu, S370Instructionset inst)
        {
            _cpu = cpu;
            _inst = inst;
        }

        /// <inheritdoc/>
        public override Dictionary<uint, string> Disassemble(uint startAddress, uint endAddress)
        {
            Dictionary<uint, string> result = new Dictionary<uint, string>();
            uint address = startAddress & S370Cpu.AddressMask24;
            uint end = endAddress & S370Cpu.AddressMask24;
            while (address <= end)
            {
                result[address] = DisassembleSingleInstruction(address);
                uint next = address + (uint)S370Instruction.LengthFromOpcode(_cpu.ReadByteForDebugger(address));
                if (next > S370Cpu.AddressMask24) break;
                address = next;
            }

            return result;
        }

        /// <inheritdoc/>
        public override string DisassembleSingleInstruction(uint address)
        {
            address &= S370Cpu.AddressMask24;
            int length = S370Instruction.LengthFromOpcode(_cpu.ReadByteForDebugger(address));
            ulong instruction = 0;
            for (int i = 0; i < length; i++)
            {
                instruction |= (ulong)_cpu.ReadByteForDebugger((address + (uint)i) & S370Cpu.AddressMask24) << (40 - (8 * i));
            }

            return Format(instruction);
        }

        /// <inheritdoc/>
        public override string GetMnemonicOnly(uint address)
        {
            return ExtractMnemonic(DisassembleSingleInstruction(address));
        }

        /// <summary>
        /// Write one instruction held as a 48-bit value (first byte at bits 47-40).
        /// </summary>
        /// <param name="instruction">
        /// The instruction value, as the fetch builds it.
        /// </param>
        /// <returns>
        /// The assembler text.
        /// </returns>
        public string Format(ulong instruction)
        {
            int op = S370Fields.Opcode(instruction);
            int b1 = S370Fields.Byte1(instruction);
            S370Instruction inst = _inst.Lookup(instruction);
            if (inst.OpCodeName.Length == 0) return Constant(instruction, S370Instruction.LengthFromOpcode((byte)op));

            StringBuilder sb = new StringBuilder(32);
            sb.Append(MnemonicFor(inst, instruction));
            sb.Append(' ');
            int r1 = S370Fields.R1(instruction);
            int r2 = S370Fields.R2(instruction);
            int b = S370Fields.B1(instruction);
            uint d = S370Fields.D1(instruction);
            switch (inst.Operands)
            {
                case S370Operands.R1R2:
                case S370Operands.M1R2:
                    Dec(sb, r1).Append(',');
                    Dec(sb, r2);
                    break;
                case S370Operands.R1:
                    Dec(sb, r1);
                    break;
                case S370Operands.I:
                    Dec(sb, b1);
                    break;
                case S370Operands.R1D2X2B2:
                case S370Operands.M1D2X2B2:
                    Dec(sb, r1).Append(',');
                    IndexedAddress(sb, d, r2, b);
                    break;
                case S370Operands.R1R3D2B2:
                case S370Operands.R1M3D2B2:
                    Dec(sb, r1).Append(',');
                    Dec(sb, r2).Append(',');
                    BaseAddress(sb, d, b);
                    break;
                case S370Operands.R1D2B2:
                    Dec(sb, r1).Append(',');
                    BaseAddress(sb, d, b);
                    break;
                case S370Operands.D1B1I2:
                    BaseAddress(sb, d, b).Append(",X'");
                    Hex(sb, b1, 2).Append('\'');
                    break;
                case S370Operands.D1B1:
                case S370Operands.D2B2:
                    BaseAddress(sb, d, b);
                    break;
                case S370Operands.D1LB1D2B2:
                    LengthAddress(sb, d, b1 + 1, b).Append(',');
                    BaseAddress(sb, S370Fields.SsD2(instruction), S370Fields.SsB2(instruction));
                    break;
                case S370Operands.D1L1B1D2L2B2:
                    LengthAddress(sb, d, r1 + 1, b).Append(',');
                    LengthAddress(sb, S370Fields.SsD2(instruction), r2 + 1, S370Fields.SsB2(instruction));
                    break;
                case S370Operands.D1L1B1D2B2I3:
                    LengthAddress(sb, d, r1 + 1, b).Append(',');
                    BaseAddress(sb, S370Fields.SsD2(instruction), S370Fields.SsB2(instruction)).Append(',');
                    Dec(sb, r2);
                    break;
                default:
                    FormatExtension(sb, inst, instruction);
                    break;
            }

            return sb.ToString();
        }

        /// <summary>
        /// Write the operands of an instruction-extension form (the later IBM formats). Relative
        /// targets are written as <c>*+n</c> / <c>*-n</c> in bytes, the assembler's form.
        /// </summary>
        /// <param name="sb">The text so far.</param>
        /// <param name="inst">The table entry.</param>
        /// <param name="instruction">The instruction value.</param>
        private static void FormatExtension(StringBuilder sb, S370Instruction inst, ulong instruction)
        {
            int r1 = S370Fields.R1(instruction);
            int r2 = S370Fields.R2(instruction);
            int b = S370Fields.B1(instruction);
            uint d = S370Fields.D1(instruction);
            switch (inst.Operands)
            {
                case S370Operands.None:
                    break;
                case S370Operands.R1I16:
                    Dec(sb, r1).Append(',');
                    Dec(sb, S370Fields.I16(instruction));
                    break;
                case S370Operands.R1U16:
                    Dec(sb, r1).Append(",X'");
                    Hex(sb, (int)S370Fields.U16(instruction), 4).Append('\'');
                    break;
                case S370Operands.R1I32:
                    Dec(sb, r1).Append(",X'");
                    Hex(sb, (int)S370Fields.I32(instruction), 8).Append('\'');
                    break;
                case S370Operands.M1Rel16:
                case S370Operands.R1Rel16:
                    Dec(sb, r1).Append(',');
                    Relative(sb, S370Fields.I16(instruction));
                    break;
                case S370Operands.M1Rel32:
                case S370Operands.R1Rel32:
                    Dec(sb, r1).Append(',');
                    Relative(sb, (int)S370Fields.I32(instruction));
                    break;
                case S370Operands.R1R3Rel16:
                    Dec(sb, r1).Append(',');
                    Dec(sb, r2).Append(',');
                    Relative(sb, S370Fields.I16(instruction));
                    break;
                case S370Operands.RreR1R2:
                    Dec(sb, S370Fields.RreR1(instruction)).Append(',');
                    Dec(sb, S370Fields.RreR2(instruction));
                    break;
                case S370Operands.RrfR1R2R3:
                case S370Operands.RrfR1R2M3:
                    Dec(sb, S370Fields.RreR1(instruction)).Append(',');
                    Dec(sb, S370Fields.RreR2(instruction)).Append(',');
                    Dec(sb, S370Fields.RrfR3(instruction));
                    break;
                case S370Operands.R1D2X2B2Long:
                case S370Operands.M1D2X2B2Long:
                    Dec(sb, r1).Append(',');
                    LongIndexedAddress(sb, S370Fields.LongDisplacement(instruction), r2, b);
                    break;
                case S370Operands.R1R3D2B2Long:
                    Dec(sb, r1).Append(',');
                    Dec(sb, r2).Append(',');
                    LongIndexedAddress(sb, S370Fields.LongDisplacement(instruction), 0, b);
                    break;
                case S370Operands.R1D2B2M3Long:
                    Dec(sb, r1).Append(',');
                    LongIndexedAddress(sb, S370Fields.LongDisplacement(instruction), 0, b).Append(',');
                    Dec(sb, r2);
                    break;
                case S370Operands.D1B1I8Long:
                    LongIndexedAddress(sb, S370Fields.LongDisplacement(instruction), 0, b).Append(',');
                    Dec(sb, (sbyte)S370Fields.Byte1(instruction));
                    break;
                case S370Operands.D1B1I16:
                    BaseAddress(sb, d, b).Append(',');
                    Dec(sb, (short)S370Fields.SilI2(instruction));
                    break;
                case S370Operands.R1R3I16:
                    Dec(sb, r1).Append(',');
                    Dec(sb, r2).Append(',');
                    Dec(sb, S370Fields.I16(instruction));
                    break;
                case S370Operands.R1R2M3Rel16:
                    Dec(sb, r1).Append(',');
                    Dec(sb, r2).Append(',');
                    Dec(sb, S370Fields.Bits32To35(instruction)).Append(',');
                    Relative(sb, S370Fields.I16(instruction));
                    break;
                case S370Operands.R1I8M3Rel16:
                    Dec(sb, r1).Append(',');
                    Dec(sb, S370Fields.I8At32(instruction)).Append(',');
                    Dec(sb, r2).Append(',');
                    Relative(sb, S370Fields.I16(instruction));
                    break;
                case S370Operands.R1R2M3D4B4:
                    Dec(sb, r1).Append(',');
                    Dec(sb, r2).Append(',');
                    Dec(sb, S370Fields.Bits32To35(instruction)).Append(',');
                    BaseAddress(sb, d, b);
                    break;
                case S370Operands.R1I8M3D4B4:
                    Dec(sb, r1).Append(',');
                    Dec(sb, S370Fields.I8At32(instruction)).Append(',');
                    Dec(sb, r2).Append(',');
                    BaseAddress(sb, d, b);
                    break;
                default:
                    sb.Append("X'");
                    for (int n = 0; n < inst.Length; n++) Hex(sb, (int)(instruction >> (40 - (8 * n))) & 0xFF, 2);
                    sb.Append('\'');
                    break;
            }
        }

        /// <summary>
        /// Write a relative offset in halfwords as <c>*+bytes</c> or <c>*-bytes</c>.
        /// </summary>
        /// <param name="sb">The text so far.</param>
        /// <param name="halfwords">The signed field.</param>
        /// <returns><paramref name="sb"/>.</returns>
        private static StringBuilder Relative(StringBuilder sb, int halfwords)
        {
            long bytes = (long)halfwords * 2;
            sb.Append('*');
            if (bytes >= 0) sb.Append('+');
            return sb.Append(bytes.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// Write <c>D(X,B)</c> with a signed 20-bit displacement.
        /// </summary>
        /// <param name="sb">The text so far.</param>
        /// <param name="d">The displacement.</param>
        /// <param name="x">Index register, 0 for none.</param>
        /// <param name="b">Base register, 0 for none.</param>
        /// <returns><paramref name="sb"/>.</returns>
        private static StringBuilder LongIndexedAddress(StringBuilder sb, int d, int x, int b)
        {
            Dec(sb, d);
            if (x == 0 && b == 0) return sb;
            sb.Append('(');
            if (x != 0)
            {
                Dec(sb, x);
                sb.Append(',');
            }

            Dec(sb, b);
            return sb.Append(')');
        }

        /// <summary>
        /// The mnemonic, with the System/370 bit-15 names for the 9C, 9D and 9E pairs.
        /// </summary>
        /// <param name="inst">
        /// The table entry.
        /// </param>
        /// <param name="instruction">
        /// The instruction value.
        /// </param>
        /// <returns>
        /// The mnemonic to print.
        /// </returns>
        /// <remarks>
        /// GA22-7000-4 Appendix C lists 9C00 SIO / 9C01 SIOF, 9D00 TIO / 9D01 CLRIO and
        /// 9E00 HIO / 9E01 HDV: bit 15 picks the second name. System/360 has only the first.
        /// </remarks>
        private string MnemonicFor(S370Instruction inst, ulong instruction)
        {
            if ((S370Fields.Byte1(instruction) & 1) == 0 || !_cpu.Model.Has(S370Facility.System370Standard)) return inst.OpCodeName;
            switch (inst.OpCode)
            {
                case 0x9C: return "SIOF";
                case 0x9D: return "CLRIO";
                case 0x9E: return "HDV";
                default: return inst.OpCodeName;
            }
        }

        /// <summary>
        /// Write <c>D(X,B)</c>.
        /// </summary>
        /// <param name="sb">
        /// The text so far.
        /// </param>
        /// <param name="d">
        /// Displacement.
        /// </param>
        /// <param name="x">
        /// Index register, 0 for none.
        /// </param>
        /// <param name="b">
        /// Base register, 0 for none.
        /// </param>
        /// <returns>
        /// <paramref name="sb"/>.
        /// </returns>
        private static StringBuilder IndexedAddress(StringBuilder sb, uint d, int x, int b)
        {
            Dec(sb, (int)d);
            if (x == 0 && b == 0) return sb;
            sb.Append('(');
            if (x != 0) Dec(sb, x);
            sb.Append(',');
            Dec(sb, b);
            return sb.Append(')');
        }

        /// <summary>
        /// Write <c>D(B)</c>, or <c>D</c> when the base is 0.
        /// </summary>
        /// <param name="sb">
        /// The text so far.
        /// </param>
        /// <param name="d">
        /// Displacement.
        /// </param>
        /// <param name="b">
        /// Base register, 0 for none.
        /// </param>
        /// <returns>
        /// <paramref name="sb"/>.
        /// </returns>
        private static StringBuilder BaseAddress(StringBuilder sb, uint d, int b)
        {
            Dec(sb, (int)d);
            if (b == 0) return sb;
            sb.Append('(');
            Dec(sb, b);
            return sb.Append(')');
        }

        /// <summary>
        /// Write <c>D(L,B)</c>, or <c>D(L)</c> when the base is 0.
        /// </summary>
        /// <param name="sb">
        /// The text so far.
        /// </param>
        /// <param name="d">
        /// Displacement.
        /// </param>
        /// <param name="length">
        /// Length in bytes (field plus one).
        /// </param>
        /// <param name="b">
        /// Base register, 0 for none.
        /// </param>
        /// <returns>
        /// <paramref name="sb"/>.
        /// </returns>
        private static StringBuilder LengthAddress(StringBuilder sb, uint d, int length, int b)
        {
            Dec(sb, (int)d).Append('(');
            Dec(sb, length);
            if (b != 0)
            {
                sb.Append(',');
                Dec(sb, b);
            }

            return sb.Append(')');
        }

        /// <summary>
        /// Write <c>DC X'....'</c> for bytes that are no instruction of this model.
        /// </summary>
        /// <param name="instruction">
        /// The instruction value.
        /// </param>
        /// <param name="length">
        /// Its length from bits 0-1.
        /// </param>
        /// <returns>
        /// The text.
        /// </returns>
        private static string Constant(ulong instruction, int length)
        {
            StringBuilder sb = new StringBuilder(24);
            sb.Append("DC X'");
            for (int i = 0; i < length; i++) Hex(sb, (int)(instruction >> (40 - (8 * i))) & 0xFF, 2);
            return sb.Append('\'').ToString();
        }

        /// <summary>
        /// Append a decimal number.
        /// </summary>
        /// <param name="sb">
        /// The text so far.
        /// </param>
        /// <param name="value">
        /// The number.
        /// </param>
        /// <returns>
        /// <paramref name="sb"/>.
        /// </returns>
        private static StringBuilder Dec(StringBuilder sb, int value) => sb.Append(value.ToString(CultureInfo.InvariantCulture));

        /// <summary>
        /// Append a hexadecimal number with upper-case digits.
        /// </summary>
        /// <param name="sb">
        /// The text so far.
        /// </param>
        /// <param name="value">
        /// The number.
        /// </param>
        /// <param name="digits">
        /// Digits to write.
        /// </param>
        /// <returns>
        /// <paramref name="sb"/>.
        /// </returns>
        private static StringBuilder Hex(StringBuilder sb, int value, int digits)
            => sb.Append(value.ToString("X" + digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture));
    }
}
