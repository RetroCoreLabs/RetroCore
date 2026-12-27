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
        /// Clr - Clear register
        /// 
        /// Format: tn CLR
        /// 
        /// Assembly:
        ///   BIn CLR (bit register clear)      Hex 0x0084 + (n-1)
        ///   BYn CLR (byte register clear)     Hex 0x0084 + (n-1)
        ///   Hn  CLR (halfword register clear) Hex 0x0084 + (n-1)
        ///   Wn  CLR (word register clear)     Hex 0x0084 + (n-1)
        ///   Fn  CLR (float register clear)    Hex 0x0088 + (n-1)
        ///   Dn  CLR (double float register clear) Hex 0x008C + (n-1)
        /// 
        /// Operation: 0 -&gt; Rn
        /// 
        /// Description:
        ///   The register is set to all zeroes. For all integer data types, 
        ///   the entire register is cleared.
        /// 
        /// Trap conditions: None
        /// 
        /// Data status bits: 1 -&gt; Z
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 10.16
        /// </summary>
        void Clr()
        {
            var fi = regs.fetchedInstruction;

            // Clear target register
            if (fi.UsesFloatRegisters)
            {
                if (fi.DataType == DataType.F)
                    WriteFloatRegister(fi.TargetRegister, 0);
                else
                    WriteDoubleRegister(fi.TargetRegister, 0);
            }
            else
            {
                WriteIntegerRegister(fi.TargetRegister, 0);
            }

            // Set Z flag to 1 (result is always zero)
            regs.ST.Z = true;
            regs.ST.S = false;
            // The list is "1 -> Z"; S, C and O are not named, so they are reset
            // (manual 6.5.1). C and O were being kept.
            regs.ST.C = false;
            regs.ST.O = false;
        }
    }
}
