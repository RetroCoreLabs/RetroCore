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
    /// the next word of the burst regardless of the address within the window. Only the
    /// two halves of that one port are named, and both are flagged
    /// <see cref="RegisterAccess.ReadHasSideEffects"/> because a live read of the low
    /// half consumes a sequence entry.
    /// </remarks>
    public enum AccpSignaturePortRegister
    {
        /// <summary>High byte of the current burst word.</summary>
        [System.ComponentModel.Description("0x220000 — high byte of the next signature word (does not consume the entry)")]
        [ChipRegisterBits(typeof(AccpSignaturePortStatus), Access = RegisterAccess.ReadHasSideEffects)]
        [System.ComponentModel.Browsable(false)] // half of the word below
        SignatureWordHigh = 0,

        /// <summary>Low byte — a live read consumes the entry and may disarm the burst.</summary>
        [System.ComponentModel.Description("0x220001 — low byte; a LIVE read consumes the entry and can disarm the burst")]
        [ChipRegisterBits(typeof(AccpSignaturePortStatus), Access = RegisterAccess.ReadHasSideEffects)]
        [System.ComponentModel.Browsable(false)] // half of the word below
        SignatureWordLow = 1,

        /// <summary>
        /// Next word of the sixteen-word CPU signature.
        /// </summary>
        [System.ComponentModel.Description("Next word of the sixteen-word CPU signature; a read takes the word and moves to the next. Its bits have no meaning one by one")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        SignatureWord = 0,
    }

    /// <summary>
    /// Placeholder bit decode for the signature port.
    /// </summary>
    /// <remarks>
    /// <b>The bits of a signature word have no established individual meaning.</b> The
    /// firmware transposes the sixteen words bitwise into the matrix at
    /// <c>0x00114550</c> and then rewrites it, so a single bit here does not correspond
    /// to a named hardware signal on this side of the transpose. This enum exists only
    /// so the register entries can carry the access semantics; it deliberately declares
    /// no named bits rather than inventing them.
    /// </remarks>
    [System.Flags]
    public enum AccpSignaturePortStatus : byte
    {
        /// <summary>Nothing asserted.</summary>
        [System.ComponentModel.Description("no per-bit meaning is established for a raw signature word — see AccpSignatureMatrix")]
        None = 0,
    }

}
