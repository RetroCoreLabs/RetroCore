//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Base
{
    public abstract partial class MachineBase
    {
        /// <summary>
        /// Says which ROM the fitted graphics card has not got, or null when nothing is missing.
        /// </summary>
        /// <remarks>
        /// For a machine that runs without that ROM but draws nothing, with its text on the first
        /// serial port (a Sun whose SBus card has no FCode PROM). A host then opens on that
        /// terminal, and shows this text on the screen that would be black. It can change while the
        /// machine is attached: an option can fit another card. Hosts read it once a frame, so it
        /// must not build a new string each time.
        /// </remarks>
        public virtual string? MissingScreenRom => null;
    }
}
