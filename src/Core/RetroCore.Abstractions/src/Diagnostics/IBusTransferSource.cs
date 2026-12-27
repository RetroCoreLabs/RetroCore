//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>
    /// A bus trace that can group its records into transfers. Call from the machine thread or under
    /// the emulation engine's lock, as every member of <see cref="IBusTraceSource"/>.
    /// </summary>
    public interface IBusTransferSource
    {
        /// <summary>
        /// Gets the transfers since the trace was last cleared, oldest first. The list and the
        /// transfers in it are the trace's own and go on changing while the machine runs: a caller
        /// on another thread copies what it needs while it holds the lock.
        /// </summary>
        IReadOnlyList<BusTransfer> Transfers { get; }

        /// <summary>Gives a member of the bus its name, e.g. <c>drive 8</c>, or <c>computer</c> for -1.</summary>
        /// <param name="member">The number.</param>
        /// <returns>The name.</returns>
        string MemberName(int member);

        /// <summary>Gives the character a data byte is on this bus, for a listing of the bytes.</summary>
        /// <param name="value">The byte.</param>
        /// <returns>The character; a full stop for a byte that is none.</returns>
        char Character(byte value) => value >= 0x20 && value < 0x7F ? (char)value : '.';
    }
}
