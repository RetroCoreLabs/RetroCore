//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND100
{
    public partial class DisAssembler
    {
        /// <summary>
        /// The bare instruction name at <paramref name="address"/> ("JMP", "LDA" ...), which the
        /// disassembler base class of this repository asks every disassembler for (the trace ring
        /// stores it). The old disassembler base class had no such method.
        /// </summary>
        /// <param name="address">Address of the instruction.</param>
        /// <returns>
        /// The name the instruction table holds for the fetched instruction; an empty text when the
        /// word at the address is not a valid instruction (the listing line then says INVALID OPCODE).
        /// </returns>
        public override string GetMnemonicOnly(uint address)
        {
            FetchedInstruction di = _cpu.FetchInstruction(address);
            if (di == null || di.instruction == null)
            {
                return string.Empty;
            }

            return di.instruction.OpCodeName;
        }
    }
}
