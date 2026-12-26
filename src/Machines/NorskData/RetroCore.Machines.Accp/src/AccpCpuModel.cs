//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.ComponentModel;

namespace RetroCore.Machines.Accp
{
    /// <summary>
    /// ND-5000-family CPU model codes, as held in the identity word at
    /// <c>0x001131F8</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>These are the model number read as hex digits</b>, not opaque magic
    /// values: <c>0x5800</c> is ND-5800, <c>0x5400</c> is ND-5400, and so on. The
    /// firmware prints the word straight after the string <c>"$CPU model: ND-"</c>
    /// (descriptor 0x12C86, printed at 0xA522-0xA542), so the console line
    /// <c>CPU model: ND-5800</c> is literally this word rendered in hex.
    /// </para>
    /// <para>
    /// This was an open question in the RE notes for some time — <c>0x795A</c>
    /// compares the word against <c>0x5400</c> / <c>0x5500</c> and the meaning was
    /// recorded as "NOT established, do not guess". Resolved 2026-07-28 by finding
    /// the print site: they are model codes.
    /// </para>
    /// <para>
    /// Not a <c>[Flags]</c> enum — these are mutually exclusive identities, not bits.
    /// </para>
    /// </remarks>
    public enum AccpCpuModel : ushort
    {
        /// <summary>No model set — the word is still zero.</summary>
        [Description("unset (identity word still zero)")]
        None = 0x0000,

        /// <summary>ND-5400. Checked by the control-latch variant path at firmware 0x795A / 0x78CA.</summary>
        [Description("ND-5400 — takes the variant path in 0x795A/0x78CA (latch bit 0 handling)")]
        Nd5400 = 0x5400,

        /// <summary>ND-5500. Checked alongside <see cref="Nd5400"/> by the same variant path.</summary>
        [Description("ND-5500 — same variant path as ND-5400")]
        Nd5500 = 0x5500,

        /// <summary>
        /// ND-5800 — the value the firmware hard-codes as its DEFAULT at 0x11DA,
        /// before consulting any hardware.
        /// </summary>
        [Description("ND-5800 — firmware default, written at 0x11DA before any hardware is consulted")]
        Nd5800 = 0x5800,

        /// <summary>ND-5900. Accepted alongside <see cref="Nd5800"/> as a valid controller-reported model.</summary>
        [Description("ND-5900 — the other model the controller may report and have accepted")]
        Nd5900 = 0x5900,
    }
}
