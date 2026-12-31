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
        /// <summary>High byte — transaction / control-store status.</summary>
        [System.ComponentModel.Description("0x660000 — transaction status: control-store OK, transaction complete, restart request")]
        [ChipRegisterBits(typeof(AccpTransactionStatus), Access = RegisterAccess.ReadOnly)]
        [System.ComponentModel.Browsable(false)] // half of the word below
        TransactionStatus = 0,

        /// <summary>Low byte — the handshake byte four spin loops read.</summary>
        [System.ComponentModel.Description("0x660001 — handshake status: MF-bus done/complete, AOB busy (inverted), octobus RX available (live)")]
        [ChipRegisterBits(typeof(AccpHandshakeStatus), Access = RegisterAccess.ReadOnly)]
        [System.ComponentModel.Browsable(false)] // half of the word below
        HandshakeStatus = 1,

        /// <summary>
        /// ASTS: both bytes as the one word the manual describes.
        /// </summary>
        [System.ComponentModel.Description("ASTS: access module status, buffer flags, memory busy lines, error and stop signals")]
        [ChipRegisterBits(typeof(AccpModuleStatusBits), Access = RegisterAccess.ReadOnly)]
        AccessModuleStatus = 0,
    }

}
