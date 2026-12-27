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
        /// Inv - Invert register (one's complement)
        /// 
        /// Format: tn INV
        /// 
        /// Assembly:
        ///   BIn INV (bit invert register)  Hex 0xFE10 + (n-1)
        ///   BYn INV (byte invert register) Hex 0xFE14 + (n-1)
        ///   Hn  INV (halfword invert register) Hex 0xFE18 + (n-1)
        ///   Wn  INV (word invert register) Hex 0x0098 + (n-1)
        /// 
        /// Operation: One's complement of Rn -&gt; Rn
        /// 
        /// Description:
        ///   The one's complement of the contents of the specified register is 
        ///   calculated and stored in the same register. When the datatype is BI, 
        ///   BY, or H only the lower part of the register is complemented and 
        ///   the rest of the register is cleared.
        /// 
        /// Trap conditions: None
        /// 
        /// Data status bits:
        ///   result = 0 -&gt; Z
        ///   result.signbit -&gt; S
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 10.13
        /// </summary>
        void Inv()
        {
            var fi = regs.fetchedInstruction;

            // Read register value
            uint value = ReadIntegerRegister(fi.TargetRegister);

            // One's complement
            uint result = ~value;

            // Mask to data type (clears upper bits for BI, BY, H)
            result = MaskToDataType(result, fi.DataType);

            // Write back to register
            WriteIntegerRegister(fi.TargetRegister, result);

            // Update status flags
            SetStatusZS(result, fi.DataType);
        }
    }
}
