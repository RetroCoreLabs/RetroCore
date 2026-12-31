//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500
{
    // Break points on physical addresses and in one program: see CpuBase.BreakpointPlace.cs.
    public partial class CpuND500
    {
        /// <inheritdoc/>
        /// <remarks>
        /// 0: a look at the ND-500's page tables without any effect is not there yet, so a break point on a
        /// physical address is refused.
        /// </remarks>
        public override uint PhysicalFetchAddressMask => 0;
    }
}
