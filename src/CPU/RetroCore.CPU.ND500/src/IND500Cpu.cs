//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.CPU.ND500.SharedMemory;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// Interface for ND-500 CPU implementations (real and simulated)
    /// Provides minimal contract needed for bus interface integration
    /// </summary>
    public interface IND500Cpu
    {
        /// <summary>
        /// MPM (Multiport Memory) address bit mask.
        /// When bit 31 is set in a DATA memory address, the access is routed
        /// to the MPM shared memory (Port B) instead of normal memory.
        /// The actual offset is the address with bit 31 cleared.
        /// </summary>
        public const uint MPM_ADDRESS_BIT = 0x80000000;

        /// <summary>
        /// MPM address mask to get the offset (clears bit 31)
        /// </summary>
        public const uint MPM_OFFSET_MASK = 0x7FFFFFFF;
        /// <summary>
        /// ND-500 CPU Register enum for type-safe register access
        /// Maps to all accessible CPU registers (37 total)
        /// Nested inside interface to make it part of the interface contract and prevent duplication
        /// </summary>
        public enum ND500Register
        {
            // Core registers
            PC,      // Program Counter
            ST1,     // Status Register (lower 32 bits)
            ST2,     // Status Register (upper 32 bits)

            // Integer registers
            I1, I2, I3, I4,

            // Float accumulators
            A1, A2, A3, A4,

            // Float extensions
            E1, E2, E3, E4,

            // Addressing registers
            P,       // Program Counter (alias for PC)
            L,       // Link register
            B,       // Base register
            R,       // Record register

            // Special purpose registers
            TOS,     // Top of Stack
            LL,      // Low Limit
            HL,      // High Limit
            THA,     // Trap Handler Address

            // Memory management registers
            CED,     // Current Executing Domain
            CAD,     // Current Alternative Domain
            PS,      // Process Segment
            DITBASE, // Domain Information Table base
            PSTP,    // Physical Segment Table Pointer - MMS chip register 0 (ND-05.020.01 sec 6.6).
                     // ONE global register for the whole system, unlike CED/CAD/PS which are
                     // per-process. Loaded by the microprogram at start-up from the patched
                     // control-store cell PSTBASE (0o21). NOTE the unit: the hardware register
                     // holds a PAGE number ("shifted 11 places to the left, points to the start
                     // of the Physical Segment Table"); this interface carries the resolved
                     // physical BYTE address, matching nd500x's cpu->PSTP.

            // Control registers (64-bit pairs)
            OTE1, OTE2,     // Own Trap Enable
            CTE1, CTE2,     // Child Trap Enable
            MTE1, MTE2,     // Mother Trap Enable
            TEMM1, TEMM2    // Trap Enable Modification Mask
        }

        /// <summary>
        /// Get CPU registers (compatible with NDBusND500IF)
        /// </summary>
        RegistersBase CpuRegisters { get; }

        /// <summary>
        /// Reset CPU to initial state
        /// </summary>
        void Reset();

        /// <summary>
        /// Read CPU register by enum
        /// </summary>
        uint ReadRegister(ND500Register register);

        /// <summary>
        /// Write CPU register by enum
        /// </summary>
        void WriteRegister(ND500Register register, uint value);

        /// <summary>
        /// Event raised when ND-500 writes to its TAG register.
        /// The NDBusND500IF should subscribe to this to implement
        /// the ND-500 → ND-100 communication path.
        /// The ushort parameter contains the TAG value (code + process number).
        /// </summary>
        event Action<ushort> TagWritten;

        /// <summary>
        /// Write to the TAG register (triggers TagWritten event).
        /// Called by ND-500 microcode to signal the ND-100.
        /// </summary>
        /// <param name="tagValue">TAG value: bits 0-4 = code, bits 8-11 = process number</param>
        void WriteTag(ushort tagValue);

        /// <summary>
        /// Set the MPM (Multiport Memory) for Port B access.
        /// Called by NDBusND500IF when attaching the CPU.
        /// The ND-500 accesses MPM via addresses with bit 31 set.
        /// </summary>
        /// <param name="mpmMemory">The MPM RAM object (same as NDBusND500IF.DeviceRAM)</param>
        /// <param name="mpmSize">Size of MPM in bytes</param>
        void SetMpmMemory(RAM mpmMemory, uint mpmSize);

        /// <summary>
        /// Read byte from MPM via Port B (ND-500 side).
        /// Address should have bit 31 set; offset is address &amp; 0x7FFFFFFF.
        /// </summary>
        /// <param name="offset">Offset into MPM (0 to mpmSize-1)</param>
        /// <returns>Byte value at offset</returns>
        byte ReadMpmByte(uint offset);

        /// <summary>
        /// Write byte to MPM via Port B (ND-500 side).
        /// Address should have bit 31 set; offset is address &amp; 0x7FFFFFFF.
        /// </summary>
        /// <param name="offset">Offset into MPM (0 to mpmSize-1)</param>
        /// <param name="value">Value to write</param>
        void WriteMpmByte(uint offset, byte value);

        /// <summary>
        /// Read 32-bit word from MPM via Port B (ND-500 side, big-endian).
        /// </summary>
        /// <param name="offset">Offset into MPM (0 to mpmSize-4)</param>
        /// <returns>32-bit value at offset</returns>
        uint ReadMpmWord32(uint offset);

        /// <summary>
        /// Write 32-bit word to MPM via Port B (ND-500 side, big-endian).
        /// </summary>
        /// <param name="offset">Offset into MPM (0 to mpmSize-4)</param>
        /// <param name="value">Value to write</param>
        void WriteMpmWord32(uint offset, uint value);

        /// <summary>
        /// Check if an address targets MPM (bit 31 set).
        /// </summary>
        /// <param name="address">Address to check</param>
        /// <returns>True if address has bit 31 set (MPM access)</returns>
        static bool IsMpmAddress(uint address) => (address & MPM_ADDRESS_BIT) != 0;

        /// <summary>
        /// Get MPM offset from an address (clears bit 31).
        /// </summary>
        /// <param name="address">Address with bit 31 potentially set</param>
        /// <returns>Offset into MPM</returns>
        static uint GetMpmOffset(uint address) => address & MPM_OFFSET_MASK;
    }
}
