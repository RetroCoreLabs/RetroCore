//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// Getbi - Chapter 10.27
        /// Reference: ND-500 Reference Manual, Chapter 10.27
        /// </summary>
        void Getbi()
        {
            var fi = regs.fetchedInstruction;
            ulong value = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
            byte bitNo = (byte)ReadOperandValue(fi.Operands[1], DataType.BY, 1);
            int bits = fi.DataWidth * 8;
            if (bitNo >= bits)
            {
                // The register gets 0 (001463B; ND-5000: 003337B).
                WriteIntegerRegister(fi.TargetRegister, 0);
                IllegalBitNumber(true, "GETBI");
                return;
            }
            uint bitValue = (uint)((value >> bitNo) & 1);
            WriteIntegerRegister(fi.TargetRegister, bitValue);
            // GETBI status per ND-500 rule 4040: "all data status bits not mentioned are
            // cleared". The microcode GET_BIT_1 @003340 runs ST,SAVA, which sets Z from the
            // extracted bit AND clears S, C and O. Previously we only set Z (SetStatusZ) and
            // left S/C/O stale, diverging from the microword whenever entry flags were non-zero.
            //   ND-500 Reference Manual 10.27 "Get bit"; real B30 microcode GET_BIT_1 003340.
            regs.ST.Z = (bitValue == 0);
            regs.ST.S = false;
            regs.ST.C = false;
            regs.ST.O = false;
        }
    }
}
