//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// Interface for 16-bit word-oriented I/O devices.
    /// Used by ND-100 IOX instruction and similar architectures.
    ///
    /// Design:
    /// - IOBase/IOLength define the port range (word addresses)
    /// - ReadPort16/WritePort16 handle 16-bit word operations
    /// - Clock() called each CPU cycle for delayed operations
    /// - InterruptBits/IdentCode/Identify() are ND-specific but included here
    ///   because all ND devices need them. Other architectures can ignore these.
    /// </summary>
    public interface IIODevice16 : IChip
    {
        /// <summary>Base IO address (word address)</summary>
        uint IOBase { get; }

        /// <summary>Number of IO registers</summary>
        uint IOLength { get; }

        /// <summary>Check if port is handled by this device</summary>
        bool IsMappedPort(uint port);

        /// <summary>Read 16-bit word from IO port</summary>
        ushort ReadPort16(uint port);

        /// <summary>
        /// The word a read of the port would give, with nothing in the device changed: no interrupt cleared, no buffer
        /// moved on, no flag dropped, no line in a log.
        /// </summary>
        /// <remarks>
        /// For debuggers and tools. There is no default that reads the port: a device that has not been looked at must
        /// not be read by a debugger.
        /// </remarks>
        /// <param name="port">
        /// The port, a word address.
        /// </param>
        /// <returns>
        /// The word.
        /// </returns>
        ushort PeekPort16(uint port);

        /// <summary>Write 16-bit word to IO port</summary>
        void WritePort16(uint port, ushort value);

        /// <summary>
        /// Clock tick - process delayed operations, update state.
        /// No InterruptInfo parameter - machine reads InterruptBits after calling Clock().
        /// </summary>
        void Clock();

        // ═══════════════════════════════════════════════════════════════════════
        // ND-100 SPECIFIC: Interrupt support
        // Other architectures may use different interrupt mechanisms
        // ═══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// Active interrupt bits. Bits 10-13 = device interrupt levels.
        /// Device sets bit when interrupt condition occurs.
        /// Bit is cleared when CPU acknowledges via IDENT.
        /// </summary>
        ushort InterruptBits { get; }

        /// <summary>Device identification code (returned by IDENT instruction)</summary>
        ushort IdentCode { get; }

        /// <summary>
        /// Handle IDENT instruction - returns IdentCode and clears interrupt bit.
        /// Called when CPU executes IDENT and this device has active interrupt.
        /// </summary>
        ushort Identify(ushort level);
    }
}
