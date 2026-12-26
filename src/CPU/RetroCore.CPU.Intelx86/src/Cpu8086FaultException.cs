//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.Intelx86
{
    /// <summary>
    /// Internal control-flow signal used to abort the instruction currently
    /// executing and deliver a CPU fault. Thrown from deep inside the
    /// memory-access path (e.g. a word operand that straddles the 64 KB
    /// segment limit on the 80286+) and caught once in
    /// <see cref="Cpu8086.ExecuteOne"/>, which restores the
    /// instruction-start IP and vectors through the fault handler.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This mirrors the MC68K core's trap-exception unwind: faults are an
    /// error path, never normal control flow, so the cost of throwing is
    /// irrelevant — it only happens on the rare faulting access. Using an
    /// exception (rather than a polled flag) guarantees the partially-decoded
    /// instruction is abandoned BEFORE it mutates any register or memory, so
    /// the pushed fault frame is the only architectural change — exactly what
    /// real silicon produces for a restartable fault.
    /// </para>
    /// </remarks>
    internal sealed class Cpu8086FaultException : Exception
    {
        /// <summary>Interrupt vector to deliver (e.g. 13 = #GP).</summary>
        public readonly byte Vector;

        /// <summary>Error code to push (protected mode only; ignored by the real-mode IVT path).</summary>
        public readonly ushort ErrorCode;

        /// <summary>True when <see cref="ErrorCode"/> should be pushed (protected-mode delivery).</summary>
        public readonly bool HasErrorCode;

        /// <summary>
        /// Construct a fault signal.
        /// </summary>
        /// <param name="vector">Interrupt vector to deliver.</param>
        /// <param name="errorCode">Error code to push in protected mode.</param>
        /// <param name="hasErrorCode">True when the error code applies.</param>
        public Cpu8086FaultException(byte vector, ushort errorCode, bool hasErrorCode)
        {
            Vector = vector;
            ErrorCode = errorCode;
            HasErrorCode = hasErrorCode;
        }
    }
}
