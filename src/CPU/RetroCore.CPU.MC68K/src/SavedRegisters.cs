//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// The registers a bus or address error puts back: D0-D7, A0-A6, USP, SSP and MSP, which lie one after
    /// the other in <see cref="CpuState"/>.
    /// </summary>
    /// <remarks>
    /// They are kept before every instruction. As one block that is three moves of the host; field by field
    /// it was 18 reads and 18 writes.
    /// </remarks>
    [InlineArray(RegisterCount)]
    internal struct SavedRegisters
    {
        /// <summary>
        /// How many 32-bit registers there are.
        /// </summary>
        public const int RegisterCount = 18;

        private uint _first;

        /// <summary>
        /// The block inside a CPU's state.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <returns>
        /// A reference to the registers themselves: reading it copies them out, writing it puts them back.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ref SavedRegisters Of(ref CpuState cpu) => ref Unsafe.As<uint, SavedRegisters>(ref cpu.D0);
    }
}
