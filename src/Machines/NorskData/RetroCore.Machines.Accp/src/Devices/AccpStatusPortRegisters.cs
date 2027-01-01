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
    /// Register map for <see cref="AccpStatusPort"/> — the two bytes of the status
    /// word, as offsets from <c>0x00660000</c>.
    /// </summary>
    /// <remarks>
    /// Both bytes are read-only in hardware terms (the firmware never writes them) and
    /// both reads are free of side effects, so no <c>PeekByte</c> override is needed —
    /// the default forward to <c>ReadByte</c> is already debug-safe.
    /// </remarks>
    public enum AccpStatusRegister
    {
        /// <summary>
        /// ASTS: both bytes as the one word the manual describes.
        /// </summary>
        [System.ComponentModel.Description("ASTS: access module status, buffer flags, memory busy lines, error and stop signals")]
        [ChipRegisterBits(typeof(AccpModuleStatusBits), Access = RegisterAccess.ReadOnly)]
        AccessModuleStatus = 0,
    }

}
