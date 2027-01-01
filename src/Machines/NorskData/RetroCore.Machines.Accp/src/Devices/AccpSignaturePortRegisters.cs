//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.Accp.Devices
{
    /// <summary>
    /// Register map for <see cref="AccpSignatureReadPort"/>.
    /// </summary>
    /// <remarks>
    /// The window is a single 16-bit port, not a bank of registers: every read returns
    /// the next word of the burst regardless of the address within the window. The port
    /// is named as one word and flagged
    /// <see cref="RegisterAccess.ReadHasSideEffects"/> because a live read of the low
    /// half consumes a sequence entry.
    /// <para>
    /// <b>The bits of a signature word have no established individual meaning.</b> The
    /// firmware transposes the sixteen words bitwise into the matrix at
    /// <c>0x00114550</c> and then rewrites it, so a single bit here does not correspond
    /// to a named hardware signal on this side of the transpose. The word therefore has
    /// no bit names rather than invented ones.
    /// </para>
    /// </remarks>
    public enum AccpSignaturePortRegister
    {
        /// <summary>
        /// Next word of the sixteen-word CPU signature.
        /// </summary>
        [System.ComponentModel.Description("Next word of the sixteen-word CPU signature; a read takes the word and moves to the next. Its bits have no meaning one by one")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        SignatureWord = 0,
    }
}
