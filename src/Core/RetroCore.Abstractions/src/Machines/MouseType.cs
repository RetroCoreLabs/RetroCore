//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Machines
{
    /// <summary>Mouse protocol used by an emulated machine.</summary>
    /// <remarks>
    /// Determines button count, serial encoding, and how the host UI captures and
    /// routes mouse events. Numeric values are stable and exchanged across the API
    /// boundary; do not renumber existing entries — append new variants only.
    /// </remarks>
    public enum MouseType
    {
        /// <summary>No mouse support — host mouse is not captured.</summary>
        None = 0,

        /// <summary>Mac 128/512/Plus/SE — 1-button, quadrature via SCC DCD + VIA.</summary>
        MacQuadrature = 1,

        /// <summary>Sun Type-3/4 — 3-button, MouseSystems 5-byte serial on zs1 Channel B.</summary>
        SunMouseSystems = 2,

        /// <summary>Atari ST — 2-button, IKBD serial protocol (left + right).</summary>
        AtariIKBD = 3,

        /// <summary>Apple Desktop Bus — 1-button relative mouse (Mac SE/II/IIci, address 3, handler 0x23).</summary>
        AppleADB = 4,

        /// <summary>
        /// Microsoft serial mouse — 2-button, 3-byte packets at 1200 baud 7N1 on a serial port,
        /// 'M' after RTS rises (PC/AT with a port set to <c>mouse</c>).
        /// </summary>
        MicrosoftSerial = 5,

        /// <summary>
        /// Commodore 1351 — 2-button proportional mouse in a control port of the C64 or C128:
        /// position counters on the two paddle lines (SID POTX / POTY), left button on the FIRE
        /// line, right button on the UP line.
        /// </summary>
        Commodore1351 = 6,
    }
}
