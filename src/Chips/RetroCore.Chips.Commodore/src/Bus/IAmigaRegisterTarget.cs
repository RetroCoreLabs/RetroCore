//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Commodore.Bus
{
    /// <summary>
    /// A chip on the Amiga's register address bus.
    /// </summary>
    public interface IAmigaRegisterTarget
    {
        /// <summary>
        /// Takes a word written to a register. Every chip gets every write; it ignores the
        /// registers it does not have.
        /// </summary>
        /// <param name="offset">
        /// Register offset from <c>$DFF000</c>, 0 to <c>$1FE</c>, even.
        /// </param>
        /// <param name="value">
        /// The word.
        /// </param>
        void WriteRegister(int offset, ushort value);

        /// <summary>
        /// Reads a register, when this chip has it.
        /// </summary>
        /// <param name="offset">
        /// Register offset from <c>$DFF000</c>, 0 to <c>$1FE</c>, even.
        /// </param>
        /// <param name="peek">
        /// True for a debugger: the read must not change anything.
        /// </param>
        /// <param name="value">
        /// The word read.
        /// </param>
        /// <returns>
        /// True when this chip answered.
        /// </returns>
        bool ReadRegister(int offset, bool peek, out ushort value);
    }
}
