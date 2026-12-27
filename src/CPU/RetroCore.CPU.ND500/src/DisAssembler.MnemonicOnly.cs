//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500
{
    internal partial class DisAssembler
    {
        /// <summary>
        /// The bare instruction name at <paramref name="address"/>, which the disassembler base
        /// class of this repository asks every disassembler for (the trace ring stores it). The old
        /// disassembler base class had no such method.
        /// </summary>
        /// <param name="address">Address of the instruction.</param>
        /// <returns>
        /// The name the instruction table holds for the fetched instruction, "INVALID" when the
        /// table has none for it - the two values the old ND-500 trace code stored as the
        /// instruction name of a trace record; an empty text when nothing could be fetched.
        /// </returns>
        public override string GetMnemonicOnly(uint address)
        {
            FetchedInstruction di = _cpu.FetchInstruction(address);
            if (di == null)
            {
                return string.Empty;
            }

            return di.Instruction?.OpCodeName ?? "INVALID";
        }
    }
}
