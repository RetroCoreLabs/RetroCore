//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Base.Cassette
{
    /// <summary>
    /// The MC6809 registers the ROM tape routines use, as <see cref="CasRomQuickLoader"/> takes and gives them.
    /// </summary>
    /// <remarks>
    /// This package does not know the processor's own register class, so the machine copies its registers in before
    /// the call and out after it. Y and U are not here: the routines do not touch them.
    /// </remarks>
    public struct CasRomCpu
    {
        /// <summary>
        /// The program counter.
        /// </summary>
        public ushort PC;

        /// <summary>
        /// The hardware stack pointer.
        /// </summary>
        public ushort S;

        /// <summary>
        /// The X index register.
        /// </summary>
        public ushort X;

        /// <summary>
        /// Accumulator A.
        /// </summary>
        public byte A;

        /// <summary>
        /// Accumulator B.
        /// </summary>
        public byte B;

        /// <summary>
        /// The direct page register.
        /// </summary>
        public byte DP;

        /// <summary>
        /// The condition codes: E F H I N Z V C from bit 7 down.
        /// </summary>
        public byte CC;
    }
}
