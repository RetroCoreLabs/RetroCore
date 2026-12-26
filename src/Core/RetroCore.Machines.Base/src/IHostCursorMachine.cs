//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// A machine that says whether the host should keep its own mouse cursor visible while the
    /// pointer is over the machine's display.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this is its own interface</b></para>
    /// The answer used to live only on <see cref="IAbsolutePointerMachine"/>, so only a machine
    /// that can place its pointer absolutely (the Macintosh, the Commodore LCD) could ask for the
    /// Windows arrow to be hidden. A machine with a relative mouse that draws its own pointer — a
    /// Sun-3 in SunView, an Atari ST in GEM, a CoCo 3 in MultiVue — had no way to ask, so the user
    /// always saw two arrows that drift apart. <see cref="IAbsolutePointerMachine"/> now extends
    /// this interface, so every machine that takes mouse input answers the same question the same
    /// way.
    ///
    /// <para>A machine exposes the choice through its <c>host-cursor</c> option, spelled and
    /// parsed by <see cref="AbsolutePointerOptions"/>. The default stays with the machine.</para>
    /// </remarks>
    public interface IHostCursorMachine
    {
        /// <summary>
        /// Whether the host should keep its own mouse cursor visible over the machine's display.
        /// </summary>
        /// <value>
        /// <see langword="true"/> to leave the host cursor showing. The right answer is a fact
        /// about the machine, not a taste: it is whether the GUEST draws a pointer of its own.
        /// </value>
        /// <remarks>
        /// A Macintosh draws its own arrow, so the host cursor must be hidden or the user sees
        /// two arrows on the same pixel. A Commodore LCD draws none, so hiding the host cursor
        /// would leave the user pointing at nothing. Machines therefore answer differently, and
        /// the host asks rather than assuming.
        ///
        /// <para>This governs the cursor only while the pointer is OVER the machine's display.
        /// A host must always restore its cursor once the pointer leaves the window, whatever
        /// this says — otherwise the mouse disappears the moment the user reaches for a menu.</para>
        /// </remarks>
        bool ShowHostCursor { get; }
    }
}
