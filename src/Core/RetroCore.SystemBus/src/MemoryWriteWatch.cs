//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.SystemBus
{
    /// <summary>Told about a write to the watched address.</summary>
    /// <param name="value">The byte the processor wrote.</param>
    public delegate void MemoryWriteSeen(byte value);

    /// <summary>
    /// A memory intercept that only listens: it reports every write to ONE address and takes
    /// nothing, so the write goes on to whatever is mapped there as if nobody listened.
    /// </summary>
    /// <remarks>
    /// For a device that sits on the bus beside the address decoder and reacts to a write meant
    /// for something else. The case it was made for: a Commodore RAM expansion unit can start its
    /// transfer on a write to <c>$FF00</c>, which is plain RAM on the C64 and the MMU on the
    /// C128. Install it with <see cref="SystemBus.SetMemoryIntercept"/>; reads are never touched.
    /// A bus has room for one intercept, so a machine that already uses one cannot add this.
    /// </remarks>
    public sealed class MemoryWriteWatch : IMemoryIntercept
    {
        private readonly uint _address;
        private readonly MemoryWriteSeen _seen;

        /// <summary>Watches one address.</summary>
        /// <param name="address">The address to watch, as the bus sees it.</param>
        /// <param name="seen">Called with the value for every write to that address.</param>
        public MemoryWriteWatch(uint address, MemoryWriteSeen seen)
        {
            _address = address;
            _seen = seen ?? throw new ArgumentNullException(nameof(seen));
        }

        /// <inheritdoc/>
        public bool TryReadMemory(uint address, out byte value)
        {
            value = 0;
            return false;
        }

        /// <inheritdoc/>
        public bool TryWriteMemory(uint address, byte value)
        {
            if (address == _address)
            {
                _seen(value);
            }
            return false;   // never taken: the write still reaches its normal target
        }
    }
}
