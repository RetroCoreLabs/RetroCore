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
        /// The name the fetched instruction carries, without the data type and register in front
        /// of it that a listing line shows; an empty text when nothing could be fetched.
        /// </returns>
        public override string GetMnemonicOnly(uint address)
        {
            FetchedInstruction di = _cpu.FetchInstruction(address);
            if (di == null || di.Mnemonic == null)
            {
                return string.Empty;
            }

            return di.Mnemonic;
        }
    }
}
