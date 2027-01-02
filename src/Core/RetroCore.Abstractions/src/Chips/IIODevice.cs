//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// Interface for I/O port-mapped devices (Z80, x86 IN/OUT instructions)
    /// </summary>
    public interface IIODevice : IChip
    {
        /// <summary>First I/O port owned by this device (inclusive).</summary>
        uint StartPort { get; }

        /// <summary>Last I/O port owned by this device (inclusive).</summary>
        uint EndPort { get; }

        /// <summary>Read one byte from the given I/O port. May mutate chip state — for example, a UART status register clears its interrupt-pending bit on read.</summary>
        byte ReadPort(uint port);

        /// <summary>
        /// Read one byte WITHOUT mutating chip state. Used by debug tooling
        /// (the Cli <c>chip.read</c> browser, register inspectors, snapshot
        /// dumpers) so peeking at a status register doesn't accidentally
        /// clear it. NEVER called on the normal execution/boot path — only by
        /// debug surfaces — so overriding it cannot change emulation behaviour.
        /// <para>Every device writes its own. It gives the value <see cref="ReadPort"/> would give and leaves out
        /// everything else that read does: moving on a queue, clearing a flag or an interrupt, moving a register pointer.
        /// A register whose real read does such a thing is tagged <c>RegisterAccess.ReadHasSideEffects</c>.</para>
        /// </summary>
        /// <param name="port">I/O port to peek.</param>
        byte PeekPort(uint port);

        /// <summary>Write one byte to the given I/O port.</summary>
        void WritePort(uint port, byte value);

        /// <summary>True when <paramref name="port"/> is handled by this device.</summary>
        bool IsMappedPort(uint port);
    }
}
