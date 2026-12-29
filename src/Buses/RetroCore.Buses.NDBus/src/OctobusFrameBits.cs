//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.Buses.NDBus.SharedMemory;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Octobus frame bit definitions based on protocol version 5.
    ///
    /// Frame format (16-bit word as seen by software):
    /// <code>
    /// 15 14 | 13 ..... 08 | 07 06 05 04 | 03 02 01 00
    /// +--+--+-------------+----+----+----+----+-------------+
    /// | C| B| DEST/SOURCE |  E |  K |  M |  S | Data/Number |
    /// +--+--+-------------+----+----+----+----+-------------+
    /// </code>
    /// </summary>
    [Flags]
    public enum OctobusFrameBits : ushort
    {
        None = 0,

        // Control bits (bits 4-7)
        /// <summary>Bit 4 - S: Start/Stop indicator (1=Start, 0=Stop/End)</summary>
        S_StartStop = 1 << 4,

        /// <summary>Bit 5 - M: Multibyte message indicator</summary>
        M_Multibyte = 1 << 5,

        /// <summary>Bit 6 - K: Kick message indicator</summary>
        K_Kick = 1 << 6,

        /// <summary>Bit 7 - E: Emergency message indicator</summary>
        E_Emergency = 1 << 7,

        // Header bits (bits 14-15)
        /// <summary>Bit 14 - B: Broadcast to station type (vs unicast to station number)</summary>
        B_Broadcast = 1 << 14,

        /// <summary>Bit 15 - C: Control message (vs Data message)</summary>
        C_Control = 1 << 15,

        // Masks for field extraction
        /// <summary>Bits 13-8: 6-bit station number (source when receiving, destination when sending)</summary>
        StationMask = ((1 << 6) - 1) << 8,

        /// <summary>Bits 7-0: Data byte or message-type-dependent field</summary>
        DataMask = (1 << 8) - 1,

        /// <summary>Bits 4-0: Ident/OMD/Kick number (5 bits)</summary>
        /// <remarks>
        /// <b>Prefer <see cref="CodeMask"/> for OMD/CMD numbers.</b> This 5-bit mask
        /// overlaps the S bit, so it is only safe on message types where S is not
        /// meaningful. It is kept because kick and ident numbering is genuinely
        /// ambiguous - see <see cref="CodeMask"/>.
        /// </remarks>
        NumberMask = (1 << 5) - 1,

        /// <summary>Bits 3-0: Lower 4 bits for some message types</summary>
        LowerNibbleMask = (1 << 4) - 1,

        /// <summary>
        /// Bits 3-0: the CODE field - emergency code, kick number, ident number or
        /// OMD/CMD number, depending on message type.
        /// </summary>
        /// <remarks>
        /// <para>
        /// ND-05.017.01 section 3.3.1 splits the information byte as
        /// <c>E K M S | code(3..0)</c> and states that <b>CMD numbers run 0 to 15</b>,
        /// which pins the code field at 4 bits. So for multibyte SOMB/EOMB frames
        /// this - not <see cref="NumberMask"/> - is the correct mask, and it is what
        /// the ND-5000 station uses to route OMD 0/3.
        /// </para>
        /// <para>
        /// <b>Deliberately NOT applied to kick/ident numbers.</b> The same table
        /// marks M and S as don't-care for kicks and idents, which leaves it genuinely
        /// open whether their numbering is 4 bits or reaches up into those bits. The
        /// existing kick decode uses a 6-bit mask; that is preserved rather than
        /// "corrected", because nothing available settles it and a real kick has M=S=0
        /// so both readings agree in practice.
        /// </para>
        /// </remarks>
        CodeMask = (1 << 4) - 1
    }
}
