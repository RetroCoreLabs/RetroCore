//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Opt-in capability interface for machines that expose a primary display chip
    /// to the host UI. The generic graphics runner (<c>Apps\GraphicsMachineRunner</c>)
    /// queries machines for this interface; machines that don't implement it still
    /// run, but no framebuffer is pulled and the runner shows a status-only window.
    ///
    /// <para>Intentionally minimal — just <see cref="Display"/>. Multi-display
    /// machines (C128 with the VIC-II + VDC) expose their primary display through
    /// this interface and their secondary via a separate accessor; the runner
    /// picks up the primary and ignores the rest.</para>
    /// </summary>
    public interface IGraphicsMachine
    {
        /// <summary>
        /// Primary display chip exposed to the host UI. Returns the chip that
        /// produces the framebuffer the user expects to see by default. Never
        /// null on a correctly-composed machine.
        /// </summary>
        IDisplayChip Display { get; }
    }
}
