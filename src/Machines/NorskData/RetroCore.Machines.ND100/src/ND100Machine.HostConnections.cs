//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.ND100
{
    /// <summary>What the ND-100 gives back to the host when the machine is put away.</summary>
    public partial class ND100Machine
    {
        /// <inheritdoc/>
        /// <remarks>
        /// The ND-100 also has its terminal servers and the lines of the HDLC and sync modem cards.
        /// The ND-500 and ND-5000 processors run on threads of their own; those are ended first.
        /// </remarks>
        public override void ReleaseHostResources()
        {
            DetachNd500Cpu();
            DetachAllNd5000Cpus();
            ConnectionManager.CloseAll();
            base.ReleaseHostResources();
        }
    }
}
