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
        /// <para>Default implementation forwards to <see cref="ReadPort"/>.
        /// MUST be overridden whenever the real <see cref="ReadPort"/> has ANY
        /// side effect — FIFO advance, interrupt/flag clear, register-pointer
        /// move, etc. Before relying on the default, check the chip's ReadPort
        /// for such effects; if present, override here to return the same value
        /// while skipping every mutation. A register so affected should also be
        /// tagged <c>RegisterAccess.ReadHasSideEffects</c>.</para>
        /// </summary>
        /// <param name="port">I/O port to peek.</param>
        byte PeekPort(uint port) => ReadPort(port);

        /// <summary>Write one byte to the given I/O port.</summary>
        void WritePort(uint port, byte value);

        /// <summary>True when <paramref name="port"/> is handled by this device.</summary>
        bool IsMappedPort(uint port);
    }
}
