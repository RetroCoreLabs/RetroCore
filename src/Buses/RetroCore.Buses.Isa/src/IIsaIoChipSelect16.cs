//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.Isa
{
    /// <summary>
    /// An I/O device on the ISA bus that pulls the I/O CS16 line low for some of its ports, so
    /// the board runs a 16-bit I/O cycle to them instead of 8-bit ones.
    /// </summary>
    /// <remarks>
    /// <para>IBM Personal Computer AT Technical Reference (1502494, March 1984), System Board
    /// p.1-27: "-I/O 16 bit Chip Select signals the system board that the present data transfer
    /// is a 16-bit, 1 wait-state, I/O cycle. It is derived from an address decode." Without it a
    /// transfer is 8 bits wide, and "16-bit microprocessor transfers to 8-bit devices will be
    /// converted to two 8-bit transfers" (p.1-23).</para>
    /// <para>A device that does not have this interface never pulls the line: every one of its
    /// ports is an 8-bit device, as the AT's own system board chips are.</para>
    /// </remarks>
    public interface IIsaIoChipSelect16
    {
        /// <summary>
        /// Whether the device pulls I/O CS16 low when the port is addressed.
        /// </summary>
        /// <param name="port">
        /// A port the device decodes.
        /// </param>
        /// <returns>
        /// True for a 16-bit port.
        /// </returns>
        bool DrivesIoChipSelect16(uint port);
    }
}
