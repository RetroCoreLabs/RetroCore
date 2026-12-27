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
        /// Invc - Chapter 10.14
        /// Reference: ND-500 Reference Manual, Chapter 10.14
        /// </summary>
        void Invc()
        {
            var fi = regs.fetchedInstruction;
            uint value = ReadIntegerRegister(fi.TargetRegister);
            uint carry = regs.ST.C ? 1u : 0u;
            ulong result64 = (~value) + carry;
            uint result = (uint)result64;
            bool newCarry = (result64 > 0xFFFFFFFF);
            WriteIntegerRegister(fi.TargetRegister, result);
            SetStatusZSC(result, DataType.W, newCarry);
        }
    }
}
