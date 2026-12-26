//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Devices.S370.Comm3705.NcpHle
{
    /// <summary>
    /// What the high-level emulation of NCP needs to know that a real NCP takes from its
    /// generation (GC30-3008-5 chapter 3: BUILD SUBAREA, MAXSUBA, the load module name) and from
    /// the switched 3274 that dials in (its terminal identification, GA23-0061-2 page 5-59).
    /// </summary>
    /// <remarks>
    /// The high-level emulation acts for two NCPs: the local one, channel attached, and the remote
    /// one behind it (TK5 defines both for every 3705: N07 with N08, T07 with T08, and so on). Their
    /// lines, physical units and logical units are what the host's definitions say; the emulation
    /// has no generation of its own and takes the host's word for them (a choice, README).
    /// </remarks>
    public sealed class NcpHleSettings
    {
        /// <summary>The highest MAXSUBA value of the 3705 generation macros, 255 (GC30-3008-5, BUILD MAXSUBA).</summary>
        public const int HighestMaxSubarea = 255;

        /// <summary>Gets or sets the local NCP's load module name, at most eight characters (RSP(ACTPU) contents ID, GA27-3136-5 page 4-16 and the response formats).</summary>
        public string LocalName { get; set; } = "NCP1";

        /// <summary>Gets or sets the remote NCP's load module name, or empty for no remote NCP.</summary>
        public string RemoteName { get; set; } = string.Empty;

        /// <summary>Gets or sets the local NCP's subarea (BUILD SUBAREA).</summary>
        public int LocalSubarea { get; set; } = 2;

        /// <summary>Gets or sets the remote NCP's subarea; used only with <see cref="RemoteName"/>.</summary>
        public int RemoteSubarea { get; set; } = 3;

        /// <summary>
        /// Gets or sets MAXSUBA (BUILD MAXSUBA, GC30-3008-5): the highest subarea in the network. It
        /// sets how many of the 16 bits of a network address are the subarea; the rest are the element.
        /// </summary>
        public int MaxSubarea { get; set; } = 31;

        /// <summary>Gets or sets the terminal identification (IDNUM, 20 bits) of the switched 3274 that dials in; its block number is the 3274's X'017'.</summary>
        public uint TerminalId { get; set; } = 0x00017;

        /// <summary>Gets or sets the display logical units of that 3274, 1 to 32.</summary>
        public int Units { get; set; } = 4;

        /// <summary>Gets or sets the 3278 model of its displays, 2 to 5.</summary>
        public int DisplayModel { get; set; } = 2;

        /// <summary>
        /// Gets or sets the bytes before each PIU in a buffer read by the host (HOST BFRPAD,
        /// GC30-3008-5 page 3-21: 28 for OS/VS VTAM, at least 17 for OS/VS TCAM).
        /// </summary>
        public int BufferPad { get; set; } = 28;

        /// <summary>Gets the number of bits of a network address that hold the subarea: the fewest that hold <see cref="MaxSubarea"/>.</summary>
        public int SubareaBits
        {
            get
            {
                int bits = 1;
                while ((1 << bits) <= MaxSubarea) bits++;
                return bits;
            }
        }

        /// <summary>Check the values.</summary>
        /// <exception cref="ArgumentException">A value out of range.</exception>
        public void Validate()
        {
            if (LocalName.Length == 0 || LocalName.Length > 8) throw new ArgumentException("an NCP name has 1 to 8 characters, not '" + LocalName + "'.");
            if (RemoteName.Length > 8) throw new ArgumentException("an NCP name has 1 to 8 characters, not '" + RemoteName + "'.");
            if (MaxSubarea < 1 || MaxSubarea > HighestMaxSubarea) throw new ArgumentException("MAXSUBA is 1 to 255, not " + MaxSubarea + ".");
            if (LocalSubarea < 1 || LocalSubarea > MaxSubarea) throw new ArgumentException("the local subarea must be 1 to MAXSUBA (" + MaxSubarea + "), not " + LocalSubarea + ".");
            if (RemoteName.Length > 0 && (RemoteSubarea < 1 || RemoteSubarea > MaxSubarea || RemoteSubarea == LocalSubarea))
            {
                throw new ArgumentException("the remote subarea must be 1 to MAXSUBA (" + MaxSubarea + ") and not the local one, not " + RemoteSubarea + ".");
            }

            if (Units < 1 || Units > 32) throw new ArgumentException("the switched 3274 has 1 to 32 logical units, not " + Units + ".");
            if (DisplayModel < 2 || DisplayModel > 5) throw new ArgumentException("a 3278 is model 2, 3, 4 or 5, not " + DisplayModel + ".");
            if (TerminalId > 0xFFFFF) throw new ArgumentException("IDNUM has 20 bits (at most FFFFF).");
            if (BufferPad < 0 || BufferPad > 255) throw new ArgumentException("the buffer pad is 0 to 255 bytes, not " + BufferPad + ".");
        }
    }
}
