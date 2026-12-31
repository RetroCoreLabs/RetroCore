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
            // and RETIRES - it does NOT abort with a hard trap unless the IOV trap is enabled. The
            // field size is a 5-BIT value (max 31), so fieldSize > 31 (e.g. a 32-bit "whole word"
            // field) is itself an IOV. VERIFIED by a microword single-step trace: W1 getbf i1,$0,$32
            // (value 0) takes GETBF_IOV and retires with dest=0, Z=1 - whereas $0,$8 takes the normal
            // path. Guarding fieldSize > 31 here ALSO makes the (1 << fieldSize) below always safe.
            // TODO[getbf-iov]: hard-trap only when the IOV trap is ENABLED; other IOV conditions
            // (bitNo+fieldSize > bits) need dedicated corpus vectors to pin the soft-vs-trap boundary.
            //
            // The limit of 31 is the ND-5000's. The ND-500 takes a field of 32 bits, as the manual says
            // (chapter 7: "variable length (1 to 32 bits) bit fields"); the mask below is 64 bits wide.
            bool isNd500 = cpu.Generation == Servicer.Nd500Generation.ND500;
            int largestField = isNd500 ? 32 : 31;
            if (fieldSize <= 0 || fieldSize > largestField || bitNo >= bits || (bitNo + fieldSize) > bits)
            {
                WriteIntegerRegister(fi.TargetRegister, 0);
                regs.ST.Z = true;    // ST,SAVA of the forced-zero result
                regs.ST.S = false;
                regs.ST.C = false;
                regs.ST.O = false;
                return;
            }
            ulong mask = (1ul << fieldSize) - 1;
            uint bitField = (uint)((value >> bitNo) & mask);
            WriteIntegerRegister(fi.TargetRegister, bitField);

            // STATUS - matched to the REAL B30 microcode (microword-accurate CpuND5000UC), which is the
            // authority over the manual here (nd500x BITFIELD.md flagged this exact point UNRESOLVED).
            // Raw decode of the getbf completion words settles it:
            //  * BYTE / HALF getbf finish at GET_BIT_F -> @003444 `ALU,A A,Q D,SC6 ST,SAVA` whose
            //    DataType field is 0 (32-bit, NOT TYP,DR). The extracted field is right-aligned and
            //    ZERO-FILLED in Q, so ST,SAVA latches Z = (field == 0) and S = bit 31 of the
            //    zero-extended field - i.e. S is ALWAYS 0 unless fieldSize == 32. The manual's
            //    "S = field's leftmost bit (bit fieldSize-1)" is NOT what B30 does (getbf does not
            //    sign-extend the field). C and O are cleared (ALU,A pass -> no carry / no overflow).
            //  * WORD getbf takes a DIFFERENT path (GETBFW @000506 -> GETBFW1 @003364 -> BFW rotate
            //    table @003370-003430 -> BFW_END @003431 -> @003436 `... ST,LOAD ... G,OOPS`). That
            //    path contains NO ST,SAVA - its only status op is ST,LOAD (the internal ALU-status
            //    register, not the macro flags). So WORD getbf leaves Z/S/C/O UNCHANGED.
            // All of that is the ND-5000. The microcode of the ND-500 sets the status at every width, and S is
            // the leftmost bit of the field (001550B-001552B), as the manual says in 10.31.
            if (isNd500)
            {
                regs.ST.Z = bitField == 0;
                regs.ST.S = ((bitField >> (fieldSize - 1)) & 1) != 0;
                regs.ST.C = false;
                regs.ST.O = false;
            }
            else if (fi.DataType != DataType.W)
            {
                regs.ST.Z = bitField == 0;
                regs.ST.S = (bitField & 0x80000000u) != 0; // 32-bit sign of the zero-extended field (=0 unless width 32)
                regs.ST.C = false;
                regs.ST.O = false;
            }
        }
    }
}
