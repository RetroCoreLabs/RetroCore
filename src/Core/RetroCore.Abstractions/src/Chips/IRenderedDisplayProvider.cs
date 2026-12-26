//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// Implemented by a host that knows which display surface it is actually painting, including
    /// a stand-in surface the machine itself does not own.
    /// </summary>
    /// <remarks>
    /// <para>A machine with console ports but no framebuffer (ACCP, CP/M, ND-100) is rendered
    /// through a console renderer supplied by the host, not through
    /// <c>IGraphicsMachine.Display</c> — the machine has none. Commands that capture or describe
    /// "the screen" must therefore ask the host what is on it, or they report that there is no
    /// display while the user is plainly looking at one.</para>
    /// <para>Optional: a host that cannot substitute a surface simply does not register it, and
    /// the commands fall back to the machine's own display.</para>
    /// </remarks>
    public interface IRenderedDisplayProvider
    {
        /// <summary>
        /// The display chip whose frames the host is currently painting, or <see langword="null"/>
        /// when nothing is being rendered.
        /// </summary>
        IDisplayChip? RenderedDisplay { get; }
    }
}
