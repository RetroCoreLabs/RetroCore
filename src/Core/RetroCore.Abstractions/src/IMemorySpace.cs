//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Abstractions
{
    /// <summary>
    /// Cold-metadata view of one memory space on an MMU-based machine. Every
    /// MC68K function-code space, SPARC ASI, ND-100 PIL context, etc. is one
    /// <see cref="IMemorySpace"/>. The hot read/write path is NOT on this
    /// interface — CPUs dispatch through the concrete bus's per-space
    /// <c>ReadPhysical</c> / <c>WritePhysical</c> with the space index, and
    /// the bus implementation folds the per-space access into a direct call
    /// to its concrete space type. This interface only carries the cold
    /// information a debugger / chip browser / DAP frontend needs to
    /// understand WHAT is in each space.
    /// </summary>
    /// <remarks>
    /// <para>Naming convention: short and self-explanatory at a register
    /// listing, e.g. <c>"Control"</c>, <c>"OBIO"</c>, <c>"OBMEM"</c>,
    /// <c>"VME_D16"</c>. The name is what <c>chip.list</c> renders in its
    /// Space column and what the DAP variable browser shows next to each
    /// device's address window.</para>
    ///
    /// <para>Machines plumb names through their fluent builder (e.g.
    /// <c>.Space(SpaceObmem, "OBMEM")</c>); the bus implementation surfaces
    /// the result here. New machines that add an MMU MUST name their spaces
    /// — there is no silent default.</para>
    /// </remarks>
    public interface IMemorySpace
    {
        /// <summary>Slot index this space occupies inside <see cref="ISystemBus.MemorySpaces"/>. Equal to the <c>space</c> argument the CPU passes to the concrete bus's <c>ReadPhysical</c>.</summary>
        int Index { get; }

        /// <summary>Human-readable name, set by the machine builder.</summary>
        string Name { get; }

        /// <summary>Snapshot of devices installed in this space, in registration (first-wins) order.</summary>
        /// <returns>The space's device list.</returns>
        IReadOnlyList<IMemoryDevice> GetDevices();

        /// <summary>True when <paramref name="address"/> resolves inside this space (fast RAM/ROM range or installed device).</summary>
        /// <param name="address">Address to test.</param>
        /// <returns>True when the address is mapped.</returns>
        bool IsAddressMapped(uint address);
    }
}
