//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// Contract for a chip that decides, live, whether a controller-gated I/O
    /// region is currently visible. Implemented by the C128 MOS 8722 MMU, which
    /// gates the <c>$D000-$DFFF</c> window: it is the I/O chips when
    /// configuration-register bit 0 is clear, otherwise the character ROM (when
    /// the high ROM is banked in) or plain RAM.
    /// </summary>
    /// <remarks>
    /// The historical paged mapper made any device at <c>$FF00</c> or above an
    /// unconditional priority-3 I/O device. The C128 needs the I/O device's
    /// VISIBILITY to be controller-driven so that, when I/O is banked out, the
    /// region falls through to the lower priority tiers (ROM body / base RAM)
    /// instead of always winning. A region declared <c>MachineBuilder</c>-side
    /// as "I/O gated by this controller" consults this hook before letting its
    /// I/O device answer.
    /// </remarks>
    public interface IIoVisibilityController
    {
        /// <summary>
        /// Returns whether the named controller-gated I/O region is currently
        /// visible (its I/O device should answer the access).
        /// </summary>
        /// <param name="regionName">Stable region identifier (e.g. <c>"IO"</c>).</param>
        /// <returns><c>true</c> when the I/O device is currently banked in; otherwise <c>false</c>.</returns>
        bool IsIoVisible(string regionName);
    }
}
