//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// Access semantics for a single chip register, declared via
    /// <see cref="ChipRegisterBitsAttribute.Access"/> on the register-enum
    /// value. The Cli chip browser (and any other tool that mass-reads chip
    /// state) honours these flags so it does not unintentionally trigger
    /// side-effecting register reads.
    /// </summary>
    public enum RegisterAccess
    {
        /// <summary>
        /// No access declared. Tools may read or write the register but should
        /// assume normal semantics. This is the implicit default.
        /// </summary>
        Unspecified = 0,

        /// <summary>
        /// Read-only. Writes are ignored or undefined. Reads have no side effects.
        /// </summary>
        ReadOnly,

        /// <summary>
        /// Write-only. Reads are undefined or return latched / sentinel values.
        /// Tools must not attempt to read this register.
        /// </summary>
        WriteOnly,

        /// <summary>
        /// Read/write. Reads have no observable side effects.
        /// </summary>
        ReadWrite,

        /// <summary>
        /// Read-allowed but the read mutates chip state — e.g., a UART status
        /// register that clears pending interrupt flags on read, or a FIFO
        /// data port whose read advances the FIFO. Bulk-snapshot tools (e.g.,
        /// <c>chip.dump</c>) must skip these; explicit <c>chip.read</c>
        /// invocations may require a <c>--force</c> flag.
        /// </summary>
        ReadHasSideEffects
    }
}
