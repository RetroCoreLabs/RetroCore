//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.SystemBus
{
    /// <summary>
    /// Deferred overlay definition used by <see cref="MachineBuilder"/>. Parallel
    /// to <see cref="FastMemoryDef"/> but destined for the overlay tier so the
    /// machine can toggle it at runtime.
    /// </summary>
    internal struct OverlayDef
    {
        /// <summary>First address of the overlay region (inclusive).</summary>
        public uint StartAddress;

        /// <summary>Last address of the overlay region (inclusive).</summary>
        public uint EndAddress;

        /// <summary>Backing byte array for the overlay.</summary>
        public byte[] Data;

        /// <summary>True for ROM overlays (writes pass through to the underlying device).</summary>
        public bool ReadOnly;

        /// <summary>Initial enabled state — machines typically enable the boot ROM and disable it once the overlay is no longer needed.</summary>
        public bool Enabled;

        /// <summary>
        /// See <see cref="MemoryOverlay.DropsWrites"/>.
        /// </summary>
        public bool DropsWrites;

        /// <summary>Friendly name used for <see cref="SystemBus.SetOverlayEnabled"/> lookups.</summary>
        public string Name;
    }
}
