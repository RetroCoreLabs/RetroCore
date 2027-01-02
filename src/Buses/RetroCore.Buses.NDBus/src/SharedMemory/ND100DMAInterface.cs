//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus.SharedMemory
{
    /// <summary>
    /// DMA interface device for ND-100 to access ND-500 shared memory
    ///
    /// Architecture:
    /// - ND-100 uses 24-bit addressing (16-bit word address space)
    /// - Bank addressing: (bank &lt;&lt; 16) | offset
    /// - Banks 0x100-0x1FF map to ND-500 shared memory (configurable)
    /// - Translates ND-100 addresses to ND-500 physical addresses
    ///
    /// Memory Layout:
    /// ND-100 Address Space:
    ///   0x000000 - 0x0FFFFF : Local RAM (16MB)
    ///   0x100000 - 0x1FFFFF : Shared Memory DMA Region (banks 0x100-0x1FF)
    ///
    /// ND-500 Address Space:
    ///   0x30000000 : Cached shared segment (128MB)
    ///   0x38000000 : No-cache shared segment (128MB)
    ///
    /// Translation:
    /// - ND-100 accesses via bank:offset addressing
    /// - DMA interface translates to ND-500 virtual addresses
    /// - ND-500 MMU translates to physical RAM
    /// </summary>
    public class ND100DMAInterface : IMemoryDevice
    {
        private readonly NDSharedMemory sharedMemory;

        // Configuration
        private uint sharedBankStart;    // First bank number that maps to shared memory
        private uint sharedBankCount;    // Number of banks in shared region
        private uint bankSize;           // Size of each bank in bytes
        private bool useCachedSegment;   // Use cached (0x30000000) vs no-cache (0x38000000)

        // IMemoryDevice properties
        public string Name { get; }
        public string ChipType => "DMA Controller";
        public bool IsEnabled { get; set; }

        /// <summary>
        /// Start of DMA address range in ND-100 24-bit address space
        /// </summary>
        public uint StartAddress { get; private set; }

        /// <summary>
        /// End of DMA address range in ND-100 24-bit address space
        /// </summary>
        public uint EndAddress { get; private set; }

        /// <summary>
        /// Total size of DMA region
        /// </summary>
        public uint Size => EndAddress - StartAddress;

        /// <summary>
        /// Architecture-specific memory type code (16-bit integer).
        /// Default: 0 (unknown/unmapped)
        /// </summary>
        public ushort MemoryType { get; set; } = 0;

        /// <summary>
        /// Create DMA interface with default configuration
        /// </summary>
        /// <param name="sharedMemory">The shared memory instance</param>
        /// <param name="name">Device name for debugging</param>
        public ND100DMAInterface(NDSharedMemory sharedMemory, string name = "ND100-DMA")
            : this(sharedMemory, name, 0x100, 256, 0x10000, false)
        {
        }

        /// <summary>
        /// Create DMA interface with custom configuration
        /// </summary>
        /// <param name="sharedMemory">The shared memory instance</param>
        /// <param name="name">Device name for debugging</param>
        /// <param name="sharedBankStart">First bank number (e.g., 0x100 = bank 256)</param>
        /// <param name="sharedBankCount">Number of banks (e.g., 256 banks = 16MB if 64KB banks)</param>
        /// <param name="bankSize">Size of each bank in bytes (typically 0x10000 = 64KB)</param>
        /// <param name="useCachedSegment">Use cached segment (true) or no-cache segment (false)</param>
        public ND100DMAInterface(
            NDSharedMemory sharedMemory,
            string name,
            uint sharedBankStart,
            uint sharedBankCount,
            uint bankSize,
            bool useCachedSegment)
        {
            this.sharedMemory = sharedMemory;
            this.Name = name;
            this.sharedBankStart = sharedBankStart;
            this.sharedBankCount = sharedBankCount;
            this.bankSize = bankSize;
            this.useCachedSegment = useCachedSegment;
            this.IsEnabled = true;

            // Calculate address range in ND-100 24-bit space
            StartAddress = sharedBankStart << 16;                         // Bank start << 16
            EndAddress = (sharedBankStart + sharedBankCount) << 16;       // Bank end << 16

            Logger.Log($"[{Name}] DMA Interface initialized:", Logger.LogLevel.Device);
            Logger.Log($"  ND-100 Address Range: {Numeric.Num2Str(StartAddress)} - {Numeric.Num2Str(EndAddress)}", Logger.LogLevel.Device);
            Logger.Log($"  Bank Range: {Numeric.Num2Str(sharedBankStart)} - {Numeric.Num2Str(sharedBankStart + sharedBankCount - 1)}", Logger.LogLevel.Device);
            Logger.Log($"  Bank Size: {Numeric.Num2Str(bankSize)} bytes", Logger.LogLevel.Device);
            Logger.Log($"  ND-500 Segment: {(useCachedSegment ? "Cached (0x30000000)" : "No-Cache (0x38000000)")}", Logger.LogLevel.Device);
        }

        /// <summary>
        /// Check if address is within DMA region
        /// </summary>
        public bool IsMappedAddress(uint address)
        {
            return address >= StartAddress && address < EndAddress;
        }

        /// <summary>
        /// Read byte from shared memory via DMA
        /// Translates ND-100 address to ND-500 virtual address
        /// </summary>
        public byte ReadByte(uint address)
        {
            if (!IsEnabled)
                return 0xFF;

            uint nd500Address = TranslateAddress(address);
            byte value = sharedMemory.ReadByte(nd500Address);

            return value;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public byte PeekByte(uint address) => ReadByte(address);

        /// <summary>
        /// Write byte to shared memory via DMA
        /// Translates ND-100 address to ND-500 virtual address
        /// </summary>
        public void WriteByte(uint address, byte value)
        {
            if (!IsEnabled)
                return;

            uint nd500Address = TranslateAddress(address);
            sharedMemory.WriteByte(nd500Address, value);
        }

        /// <summary>
        /// Translate ND-100 24-bit address to ND-500 virtual address
        ///
        /// ND-100 Address Format (24-bit):
        ///   Bits 23-16: Bank number (0-255)
        ///   Bits 15-0:  Offset within bank (0-65535)
        ///
        /// Translation Steps:
        /// 1. Extract bank and offset from ND-100 address
        /// 2. Calculate offset within shared memory region
        /// 3. Map to ND-500 virtual address (0x30000000 or 0x38000000)
        /// 4. Account for word-to-byte addressing (ND-100 is word-addressed)
        /// </summary>
        private uint TranslateAddress(uint nd100Address)
        {
            // Extract bank number (upper 8 bits)
            uint bank = (nd100Address >> 16) & 0xFF;

            // Extract offset within bank (lower 16 bits)
            uint offset = nd100Address & 0xFFFF;

            // Calculate position within shared memory region
            // (bank - sharedBankStart) gives us the bank index (0-255)
            // Multiply by bankSize to get byte offset of bank start
            // Add offset within bank
            uint relativeOffset = ((bank - sharedBankStart) * bankSize) + offset;

            // ND-100 is word-addressed (16-bit), but ND-500 is byte-addressed
            // Multiply by 2 to convert word offset to byte offset
            relativeOffset *= 2;

            // Map to appropriate ND-500 segment
            uint nd500BaseAddress = useCachedSegment
                ? NDSharedMemory.SHARED_SEG_START
                : NDSharedMemory.NO_CACHE_SEG_START;

            uint nd500Address = nd500BaseAddress + relativeOffset;

            return nd500Address;
        }

        /// <summary>
        /// Read 16-bit word from shared memory (ND-100 native word size)
        /// Uses big-endian byte order (ND-100 convention)
        /// </summary>
        public ushort ReadWord16(uint address)
        {
            if (!IsEnabled)
                return 0xFFFF;

            uint nd500Address = TranslateAddress(address);
            return sharedMemory.ReadWord16(nd500Address);
        }

        /// <summary>
        /// Write 16-bit word to shared memory (ND-100 native word size)
        /// Uses big-endian byte order (ND-100 convention)
        /// </summary>
        public void WriteWord16(uint address, ushort value)
        {
            if (!IsEnabled)
                return;

            uint nd500Address = TranslateAddress(address);
            sharedMemory.WriteWord16(nd500Address, value);
        }

        /// <summary>
        /// Reset DMA interface
        /// </summary>
        public void Reset()
        {
            // DMA interface has no internal state to reset
            // Shared memory is managed by NDSharedMemory class
        }

        /// <summary>
        /// Get configuration information for debugging
        /// </summary>
        public string GetConfigInfo()
        {
            return $"{Name} Configuration:\n" +
                   $"  ND-100 Address Range: {Numeric.Num2Str(StartAddress)} - {Numeric.Num2Str(EndAddress)}\n" +
                   $"  Bank Range: {Numeric.Num2Str(sharedBankStart)} - {Numeric.Num2Str(sharedBankStart + sharedBankCount - 1)}\n" +
                   $"  Bank Size: {Numeric.Num2Str(bankSize)} bytes ({bankSize / 1024}KB)\n" +
                   $"  Total Size: {Numeric.Num2Str(Size)} bytes ({Size / (1024 * 1024)}MB)\n" +
                   $"  ND-500 Segment: {(useCachedSegment ? "Cached (0x30000000)" : "No-Cache (0x38000000)")}\n" +
                   $"  Enabled: {IsEnabled}";
        }

        /// <summary>
        /// Dump address translation for debugging
        /// Shows how ND-100 address maps to ND-500 address
        /// </summary>
        public string DumpAddressTranslation(uint nd100Address)
        {
            if (!IsMappedAddress(nd100Address))
                return $"Address {Numeric.Num2Str(nd100Address)} is outside DMA region";

            uint bank = (nd100Address >> 16) & 0xFF;
            uint offset = nd100Address & 0xFFFF;
            uint nd500Address = TranslateAddress(nd100Address);

            return $"Address Translation:\n" +
                   $"  ND-100 Address: {Numeric.Num2Str(nd100Address)}\n" +
                   $"  Bank: {Numeric.Num2Str(bank)} (decimal {bank})\n" +
                   $"  Offset: {Numeric.Num2Str(offset)} (decimal {offset})\n" +
                   $"  ND-500 Address: {Numeric.Num2Str(nd500Address)}";
        }
    }
}
