//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.SystemBus
{
    /// <summary>
    /// A pre-overlay hook on the <see cref="SystemBus"/> for banked / paged
    /// memory expansions (e.g. the Dragon NX32 512 KB cartridge) whose active
    /// window must override ROM overlays and base RAM.
    /// </summary>
    /// <remarks>
    /// Registered via <see cref="SystemBus.SetMemoryIntercept"/>. The intercept
    /// is consulted at the very top of <see cref="SystemBus.ReadMemory(uint)"/> and
    /// <see cref="SystemBus.WriteMemory(uint, byte)"/> — before overlays, fast ranges and the
    /// mapper — so a banked window (e.g. the NX32 paging $8000-$FEFF from a 512 KB
    /// store) wins over the BASIC/cartridge ROM that would otherwise occupy that
    /// space. When no expansion is installed the bus holds a null reference and
    /// the only hot-path cost is a single null check.
    /// </remarks>
    public interface IMemoryIntercept
    {
        /// <summary>
        /// Supply the byte for <paramref name="address"/>.
        /// </summary>
        /// <param name="address">The (already address-masked) read address.</param>
        /// <param name="value">The byte the intercept supplies when it handles the read.</param>
        /// <returns><c>true</c> when the intercept handled the read (its value
        /// wins); <c>false</c> to let the normal bus path resolve the address.</returns>
        bool TryReadMemory(uint address, out byte value);

        /// <summary>
        /// The debugger's look at <paramref name="address"/> (<see cref="SystemBus.PeekMemory"/>):
        /// the byte a read would give, without anything happening.
        /// </summary>
        /// <remarks>
        /// By default it is the read itself, which is right for a window on a plain memory array.
        /// An intercept whose read does more than that must answer here without doing it.
        /// </remarks>
        /// <param name="address">The (already address-masked) address.</param>
        /// <param name="value">The byte there, when the intercept has the address.</param>
        /// <returns><c>true</c> when the intercept has the address.</returns>
        bool TryPeekMemory(uint address, out byte value) => TryReadMemory(address, out value);

        /// <summary>
        /// Observe and optionally consume a write to <paramref name="address"/>.
        /// </summary>
        /// <param name="address">The (already address-masked) write address.</param>
        /// <param name="value">The byte being written.</param>
        /// <returns><c>true</c> when the intercept consumed the write (the normal
        /// bus write is suppressed); <c>false</c> to let the write ALSO reach the
        /// normal path — used when only snooping a register that another device
        /// also needs (e.g. the SAM TY strobe at $FFDE/$FFDF).</returns>
        bool TryWriteMemory(uint address, byte value);
    }
}
