//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Machines;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Opt-in capability interface for machines that drive more than one display at once.
    /// </summary>
    /// <remarks>
    /// Most machines have a single screen and only implement <see cref="IGraphicsMachine"/>. A few
    /// drive several heads simultaneously — the Commodore 128 runs the VIC-II (40-column composite)
    /// and the VDC (80-column RGBI) at the same time, and some Sun framebuffers support multiple
    /// monitors. Such a machine implements this interface in addition to <see cref="IGraphicsMachine"/>.
    ///
    /// <para>The contract:</para>
    ///  - <see cref="Displays"/> lists every display the machine drives, in a stable order.
    ///  - The first entry is conventionally the same chip <see cref="IGraphicsMachine.Display"/>
    ///    returns (the primary the user sees by default); the rest are secondaries.
    ///  - Each display's <see cref="DisplayCapabilities.Type"/> distinguishes primary from secondary
    ///    so the host can label and place windows appropriately.
    ///
    /// The host pulls a framebuffer from each display independently, so the heads can differ in
    /// resolution and refresh behaviour without affecting one another.
    ///
    /// <para>The <c>screens</c> option is declared here rather than on each machine, so every
    /// machine that implements this interface offers it in its Configure dialog. See
    /// <see cref="ScreenLayoutOption"/>.</para>
    /// </remarks>
    [MachineOption(Name = ScreenLayoutOption.OptionName, Default = ScreenLayoutOption.Tabs,
        Values = "tabs|windows", RequiresReset = false,
        Description = "How the machine's screens are shown. 'tabs' puts every screen in a tab of the main window; drag a tab out of the window to give that screen a window of its own, and drag it back to dock it. 'windows' opens each extra screen in a window of its own.")]
    public interface IMultiDisplayMachine
    {
        /// <summary>
        /// Gets every display the machine drives, in a stable order with the primary first.
        /// </summary>
        /// <value>
        /// The machine's displays; never empty for a correctly-composed multi-display machine.
        /// </value>
        IReadOnlyList<IDisplayChip> Displays { get; }

        /// <summary>
        /// Gets what the user calls one of the screens, for its tab or window.
        /// </summary>
        /// <param name="index">
        /// The place of the screen in <see cref="Displays"/>.
        /// </param>
        /// <returns>
        /// The name, or null to show the name of the display chip.
        /// </returns>
        string? ScreenName(int index) => null;
    }
}
