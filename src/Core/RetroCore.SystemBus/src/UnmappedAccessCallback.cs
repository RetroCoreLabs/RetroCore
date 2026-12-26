//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.SystemBus
{
    /// <summary>
    /// Callback invoked by <see cref="SystemBus"/> when a per-space read or
    /// write lands on an address that is not claimed by any installed fast-
    /// path range or slow-path <see cref="MemoryMapper"/> device. Allows the
    /// host machine to implement architecture-specific unmapped-access
    /// behaviour (latch a cause register, increment a bus-error counter,
    /// throw a CPU-specific <c>BusErrorException</c>, etc.) without coupling
    /// <see cref="SystemBus"/> to any particular CPU's exception model.
    /// </summary>
    /// <param name="physicalAddress">Physical address (post-MMU) at which the access landed.</param>
    /// <param name="space">Memory-space discriminator the access targeted.</param>
    /// <param name="isRead"><c>true</c> for a read, <c>false</c> for a write.</param>
    /// <remarks>
    /// <para>The handler is invoked AFTER the slow-path mapper has confirmed
    /// the address has no claimant. If the handler throws, the throw
    /// propagates out of <c>SystemBus.ReadPhysical*</c> / <c>WritePhysical*</c>
    /// to the calling CPU; if the handler returns normally (or is null), the
    /// read returns the per-space configured default byte (default
    /// <c>0xFF</c>) and the write is silently discarded.</para>
    ///
    /// <para>Modelled on the legacy Sun-3 per-space dispatch documented at
    /// <c>Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs</c> lines 2292-2310
    /// (read) and 2426-2440 (write): OBMEM and VME spaces latch a bus-error
    /// cause byte and raise a CPU bus error, while OBIO and the FC=3 control
    /// space silently return <c>0xFF</c> on unmapped reads.</para>
    /// </remarks>
    public delegate void UnmappedAccessCallback(uint physicalAddress, int space, bool isRead);
}
