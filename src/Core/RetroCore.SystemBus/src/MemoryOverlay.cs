//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.SystemBus
{
    /// <summary>
    /// Runtime-toggleable memory overlay for ROM / GFX banking.
    /// Checked BEFORE fast-path RAM by <see cref="SystemBus"/> — when
    /// <see cref="Enabled"/> is true the overlay intercepts reads/writes at
    /// overlapping addresses. When false the overlay is invisible and the
    /// fast-path or slow-path handles the address normally.
    ///
    /// <para>Uses direct byte[] access with no virtual dispatch so the
    /// hot-path cost is a single array bounds check when no overlays are
    /// installed, and a pair of address compares per overlay when some are.</para>
    ///
    /// <para>Mutable struct — held in a <c>MemoryOverlay[]</c> inside the bus
    /// and toggled via <c>SetOverlayEnabled(name, bool)</c>. Do not copy
    /// instances; always access via <c>ref</c> / <c>ref readonly</c> in hot
    /// code.</para>
    /// </summary>
    public struct MemoryOverlay
    {
        /// <summary>Start address of the overlay region (inclusive).</summary>
        public uint StartAddress;

        /// <summary>End address of the overlay region (inclusive).</summary>
        public uint EndAddress;

        /// <summary>Backing byte array. For ROM overlays this is the ROM image; for video-RAM overlays this is the VRAM.</summary>
        public byte[] Data;

        /// <summary>True for ROM overlays — writes pass through to the underlying device so VRAM beneath a ROM overlay remains writable.</summary>
        public bool ReadOnly;

        /// <summary>When true, the overlay intercepts accesses. When false, it is invisible.</summary>
        public bool Enabled;
        /// <summary>
        /// When true, the first write into the overlay's range while it is enabled switches it
        /// off (and the write then reaches the memory underneath). This is how the Macintosh SE
        /// leaves its power-on ROM overlay: not through a port bit, but by the first write to
        /// RAM address space.
        /// </summary>
        public bool DisableOnWrite;

        /// <summary>
        /// True when a write into the range of the enabled read-only overlay is lost instead of reaching the
        /// memory underneath: the board then does not select that memory at all (Amiga, Kickstart at 0).
        /// </summary>
        public bool DropsWrites;

        /// <summary>Friendly identifier matching <c>SetOverlayEnabled</c> / <c>IsOverlayEnabled</c>.</summary>
        public string Name;
    }
}
