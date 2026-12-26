//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Hosting.Abstractions;

namespace RetroCore.Hosting.Machines.Display
{
    /// <summary>
    /// Host-owned state selecting WHICH display of a multi-display machine the single SDL window paints.
    /// Written by the <c>display.*</c> commands (<see cref="DisplaySwitchCommandModule"/>), read by the
    /// render loop each frame. Index 0 is the primary display; higher indices are the extra heads (e.g. the
    /// C128's VDC 80-column screen at index 1). The render loop clamps out-of-range indices to the
    /// primary, so a stale index after a machine switch is harmless.
    /// </summary>
    /// <remarks>
    /// Both the writer (a CLI command dispatched on the main loop thread) and the reader (the same main
    /// loop's render step) run on the SDL main thread, so a plain field needs no synchronization.
    /// Implements <see cref="IActiveDisplayProvider"/> so the host-agnostic built-in <c>display.save</c> /
    /// <c>display.info</c> commands operate on the ACTIVE head (what the window blits) rather than always
    /// the primary — registered in the host's ExtraServices, resolved by those commands' optional ctor.
    /// </remarks>
    public sealed class DisplaySelectionState : IActiveDisplayProvider
    {
        /// <summary>The index of the display to paint. 0 = primary; reset to 0 on every machine attach.</summary>
        public int ActiveIndex;

        /// <inheritdoc/>
        public int ActiveDisplayIndex => ActiveIndex;
    }
}
