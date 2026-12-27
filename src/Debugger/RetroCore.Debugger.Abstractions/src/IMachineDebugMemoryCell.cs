//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Abstractions
{
    /// <summary>
    /// Implemented by a machine whose memory is not addressed byte by byte, so that
    /// <c>[address]</c> in a break point condition gives what the machine's own programs find
    /// at that address. The Norsk Data ND-100 is such a machine: one address holds a 16-bit word.
    /// </summary>
    /// <remarks>
    /// For a machine without this interface <c>[address]</c> gives one byte, read the way the
    /// debugger reads memory for display. Nothing here may change what the running program
    /// sees: no page fault, no "used" mark on a page.
    /// </remarks>
    public interface IMachineDebugMemoryCell
    {
        /// <summary>
        /// Gives what stands at one address as the running program sees it now.
        /// </summary>
        /// <param name="address">The address, in the machine's own unit.</param>
        /// <param name="value">Receives the value.</param>
        /// <returns><see langword="false"/> when nothing can be read there (no page behind it).</returns>
        bool TryReadDebugMemoryCell(uint address, out ulong value);
    }
}
