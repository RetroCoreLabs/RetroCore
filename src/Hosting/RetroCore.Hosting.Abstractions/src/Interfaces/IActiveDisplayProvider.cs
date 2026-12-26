//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Hosting.Abstractions
{
    /// <summary>
    /// Reports which display head of a multi-display machine the host is currently
    /// painting into its single window, so host-agnostic commands (e.g.
    /// <c>display.save</c> / <c>display.info</c>) can operate on the SAME display the
    /// user is looking at rather than always assuming the primary.
    /// </summary>
    /// <remarks>
    /// A machine like the Commodore 128 drives two displays at once — the VIC-IIe
    /// 40-column screen (index 0, primary) and the VDC 80-column screen (index 1) — but
    /// the host paints only one into its window at a time (chosen with
    /// <c>display.show</c> / <c>display.next</c>). The built-in <c>display.*</c> commands
    /// live in a host-agnostic assembly and have no visibility into that host-owned
    /// choice; a host that supports switching registers this service so those commands
    /// resolve the ACTIVE head instead of the primary. Hosts with no display switching
    /// simply do not register it, and the commands fall back to the primary display.
    /// This is an OPTIONAL service — module constructors take it via an overload that the
    /// reflection discoverer only selects when the service is registered.
    /// </remarks>
    public interface IActiveDisplayProvider
    {
        /// <summary>
        /// The zero-based index of the display head the host is currently painting.
        /// <c>0</c> is the primary display; higher indices are the extra heads (the
        /// C128 VDC 80-column screen is index 1). Consumers must still clamp this
        /// against the attached machine's actual display count, because the value can be
        /// stale for one frame across a machine switch.
        /// </summary>
        int ActiveDisplayIndex { get; }
    }
}
