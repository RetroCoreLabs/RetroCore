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
        /// Putbi - Chapter 10.28
        /// Reference: ND-500 Reference Manual, Chapter 10.28
        /// </summary>
        void Putbi()
        {
            var fi = regs.fetchedInstruction;
            ulong value = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
            byte bitNo = (byte)ReadOperandValue(fi.Operands[1], DataType.BY, 1);
            int bits = fi.DataWidth * 8;
            if (bitNo >= bits)
            {
                // The status is that of the bit in the register (001470B; ND-5000: 003341B).
                IllegalBitNumber((ReadIntegerRegister(fi.TargetRegister) & 1) == 0, "PUTBI");
                return;
            }
            uint bitValue = ReadIntegerRegister(fi.TargetRegister) & 1;
            ulong result = bitValue == 1 ? (value | (1ul << bitNo)) : (value & ~(1ul << bitNo));
            // DIAGNOSTIC: publish WHICH bit and WHAT value, so a memory trace can report the
            // meaning of a store instead of just its result. A byte assembled by several PUTBI
            // writes looks like an opaque number in a trace - "0x04 then 0x05" - when it is
            // really "bit 2 := 1, then bit 0 := 1". [2026-09-23, SINTRAN descriptor byte 0o24]
            CpuND500.Nd500StoreBitNo = bitNo;
            CpuND500.Nd500StoreBitValue = (byte)bitValue;
            // ...and WHICH register supplied the bit. PUTBI takes the value from
            // ReadIntegerRegister(fi.TargetRegister) & 1, so naming that register is the step
            // from "this bit was set" to "here is what decided it".
            CpuND500.Nd500StoreBitReg = fi.TargetRegister;
            WriteOperandValue(fi.Operands[0], result, fi.DataType, fi.DataWidth);
            // PUTBI status per ND-500 rule 4040: "all data status bits not mentioned are
            // cleared". The microcode PUT_BIT_1 @003343 runs ST,SAVA, which sets Z from the
            // stored bit AND clears S, C and O. Previously we only set Z (SetStatusZ) and left
            // S/C/O stale, diverging from the microword whenever entry flags were non-zero.
            //   ND-500 Reference Manual 10.28 "Put bit"; real B30 microcode PUT_BIT_1 003343.
            regs.ST.Z = (bitValue == 0);
            regs.ST.S = false;
            regs.ST.C = false;
            regs.ST.O = false;
        }
    }
}
