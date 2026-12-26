//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.RiscV
{
    /// <summary>
    /// Every instruction handler, one method per instruction, split over files by group.
    /// </summary>
    /// <remarks>
    /// <para><b>How to add an instruction.</b></para>
    /// Copy the encoding from the spec's opcode listing into an <see cref="OpcodeAttribute"/>
    /// (fixed bits into Mask, their values into Match), name the method <c>Op</c> plus the
    /// mnemonic, and write the body. The decode table finds it; no decoder code changes.
    /// <para><b>Rules for a body.</b></para>
    /// PC already points past the instruction when a handler runs (see
    /// <see cref="CpuRiscV.ExecuteOne"/>). Handlers whose result depends on the register width
    /// are generic over <see cref="IXlen"/> and pass every result through <c>X.Fix</c>.
    /// rd is written last (see <see cref="RegisterAccess"/>).
    /// </remarks>
    internal static partial class Instructions
    {
        /// <summary>
        /// Any encoding no enabled instruction claims: raises an illegal-instruction trap.
        /// </summary>
        /// <param name="cpu">
        /// The hart's state.
        /// </param>
        /// <param name="ir">
        /// The instruction word, reported in <c>mtval</c>.
        /// </param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void OpILLEGAL(ref CpuStateRiscV cpu, uint ir)
        {
            TrapHandling.RaiseException(ref cpu, ExceptionCause.IllegalInstruction, ir);
        }
    }
}
