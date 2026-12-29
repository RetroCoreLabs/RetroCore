//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Machines.OperatorPanel;

namespace RetroCore.Abstractions.Iec
{
    /// <summary>
    /// A drive on the serial bus with buttons and lamps on its front (the CMD HD). A window draws them
    /// and a command presses them; neither knows the drive.
    /// </summary>
    public interface IIecFrontPanel
    {
        /// <summary>
        /// Gets the front of the drive: an <see cref="OperatorKey"/> for each button and an
        /// <see cref="OperatorLamp"/> for each lamp, in the order to show them. The list never changes.
        /// </summary>
        IReadOnlyList<OperatorPanelElement> FrontPanel { get; }
    }
}
