//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Abstractions;

namespace RetroCore.Machines.ND100
{
    /// <summary>
    /// What <c>[address]</c> in a break point condition gives on the ND-100: the 16-bit word at
    /// that address.
    /// </summary>
    public partial class ND100Machine : IMachineDebugMemoryCell
    {
        /// <summary>An ND-100 address is the address of a 16-bit word.</summary>
        int IMachineDebugMemory.BytesPerAddress => 2;

        /// <summary>
        /// Gives the word at a 16-bit address, read the way the debugger's memory view reads an
        /// address written without a prefix: through the page table of the running program
        /// level, without a page fault and without marking the page as used.
        /// </summary>
        /// <param name="address">The word address, 0 to 0xFFFF.</param>
        /// <param name="value">Receives the word.</param>
        /// <returns>
        /// <see langword="false"/> when the address is above 0xFFFF (it is not wrapped round: a
        /// condition that quietly reads another word is worse than one that says it cannot
        /// read) or when no page stands behind it.
        /// </returns>
        public bool TryReadDebugMemoryCell(uint address, out ulong value)
        {
            value = 0;
            if (address > 0xFFFFu)
            {
                return false;
            }

            DebugMemoryReference reference = new DebugMemoryReference
            {
                Space = DebugAddressSpace.Virtual,
                Pil = -1,
                Address = address,
            };
            ushort? word = DapReadWord(reference, address);
            if (word == null)
            {
                return false;
            }
            value = word.Value;
            return true;
        }
    }
}
