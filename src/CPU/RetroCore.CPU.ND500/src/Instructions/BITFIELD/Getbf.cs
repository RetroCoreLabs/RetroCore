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
        /// Getbf - Chapter 10.31
        /// Reference: ND-500 Reference Manual, Chapter 10.31
        /// </summary>
        void Getbf()
        {
            var fi = regs.fetchedInstruction;
            ulong value = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
            byte bitNo = (byte)ReadOperandValue(fi.Operands[1], DataType.BY, 1);
            byte fieldSize = (byte)ReadOperandValue(fi.Operands[2], DataType.BY, 1);
            int bits = fi.DataWidth * 8;

            // GETBF index/field-out-of-range (IOV) - matched to the B30 microcode GETBF_IOV path
            // (@003353 `ALU,FZRO ... ST,SAVA` -> SET_IOV @003132/@003133 `ALU,OR A,BM20 B,SC5
            // D,MIC,STS`): the microword FORCES the destination to 0, does ST,SAVA on that zero
            // (Z=1, S=0, C=0, O=0), sets the internal IOV trap-pending bit (MIC,STS bit 16 = BM20)
            // and RETIRES - it does NOT abort with a hard trap unless the IOV trap is enabled.
            //
            // A field may have 32 bits in both machines: "variable length (1 to 32 bits) bit fields" (manual, chapter 7), and
            // the ND-5000 subtracts the size from 32 (003365B, BM05 - SC7), so only a larger one is outside. The mask below is
            // 64 bits wide for it.
            if (fieldSize <= 0 || bitNo >= bits || (bitNo + fieldSize) > bits)
            {
                WriteIntegerRegister(fi.TargetRegister, 0);
                // ST,SAVA of the forced-zero result, then the trap bit (ND-500: 001516B, 005224B). RaiseTrap does what the
                // text above says: IOV is an ignorable trap, so the bit is set and the handler runs only when it is enabled.
                IllegalBitNumber(true, "GETBF");
                return;
            }
            ulong mask = (1ul << fieldSize) - 1;
            uint bitField = (uint)((value >> bitNo) & mask);
            WriteIntegerRegister(fi.TargetRegister, bitField);

            // STATUS. Manual 10.31: Z when the field is 0, S is the leftmost bit of the field, the others are cleared. Both microprograms
            // do it, for all three data types:
            //  * ND-500: 001522B saves the status of the field, 001550B-001552B take S from the bit at (field size - 1).
            //  * ND-5000, BYTE / HALF: @003444 `ALU,A A,Q D,SC6 ST,SAVA` saves the status of the zero-filled field; 003445B and 003446B
            //    test its leftmost bit and put S (BM07, bit 7) on or off with ST,LOAD.
            //  * ND-5000, WORD: GETBFW @000506 -> GETBFW1 @003364 -> BFW table @003370-003430 -> BFW_END @003431 -> @003436. 003430B and
            //    003431B make S from the leftmost bit (BM07), 003435B and 003436B add Z (BM05), and ST,LOAD writes them.
            // ST,LOAD is "Load F-bus to the status register" (ND-5000 Microprogram Guide, ND-05.022.1), the register that ST,SAVA saves in.
            regs.ST.Z = bitField == 0;
            regs.ST.S = ((bitField >> (fieldSize - 1)) & 1) != 0;
            regs.ST.C = false;
            regs.ST.O = false;
        }
    }
}
