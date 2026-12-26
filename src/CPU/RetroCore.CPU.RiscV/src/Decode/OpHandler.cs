//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.RiscV
{
    /// <summary>
    /// An instruction handler: executes the instruction word <paramref name="ir"/>.
    /// </summary>
    /// <param name="cpu">
    /// The hart's state.
    /// </param>
    /// <param name="ir">
    /// The 32-bit instruction word.
    /// </param>
    internal delegate void OpHandler(ref CpuStateRiscV cpu, uint ir);
}
