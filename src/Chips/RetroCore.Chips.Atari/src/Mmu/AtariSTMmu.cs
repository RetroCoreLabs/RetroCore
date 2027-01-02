//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Atari.Mmu
{
    /// <summary>
    /// Register offsets of the Atari ST MMU memory-configuration window.
    /// </summary>
    /// <remarks>
    /// The MMU decodes a two-byte window at <c>$FF8000-$FF8001</c>. Only the odd
    /// byte (<c>$FF8001</c>) is a functional register; the even byte is the
    /// high half of the word access TOS issues and carries no state.
    /// </remarks>
    public enum AtariSTMmuRegister
    {
        /// <summary>High byte of the word window — not a functional register.</summary>
        [Description("Nothing here")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Unused = 0,

        /// <summary>Memory configuration register ($FF8001).</summary>
        [Description("How much memory is in the two banks")]
        [ChipRegisterBits(typeof(AtariSTMmuBankBits), Access = RegisterAccess.ReadWrite)]
        MemoryConfiguration = 1,
    }

    /// <summary>
    /// Atari ST MMU — the custom gate array that decodes the DRAM banks and owns
    /// the <c>$FF8001</c> memory-configuration register.
    /// </summary>
    /// <remarks>
    /// On the Atari ST the MMU (and GLUE) sit between the 68000 and the DRAM.
    /// The single software-visible register is the memory-configuration byte at
    /// <c>$FF8001</c>: two 2-bit fields select the size of each of the two DRAM
    /// banks. TOS writes this register during the power-on memory sizing routine
    /// and reads it back. The bank-size encoding (per the Atari ST hardware
    /// documentation) is:
    ///
    ///  - <c>00</c> — 128 KB bank.
    ///  - <c>01</c> — 512 KB bank.
    ///  - <c>10</c> — 2 MB bank.
    ///  - <c>11</c> — reserved / invalid.
    ///
    /// Bits 3-2 select bank 0, bits 1-0 select bank 1, so the total configured
    /// RAM is the sum of the two banks (e.g. <c>$05</c> = 512 KB + 512 KB = 1 MB,
    /// <c>$0A</c> = 2 MB + 2 MB = 4 MB).
    ///
    /// This emulation models the register as plain read/write state — the actual
    /// RAM extent is owned by the machine's RAM region and its bus-error policy,
    /// so writing the configuration register does not re-map memory here; it is
    /// the readable/writable register TOS probes plus the decode helpers
    /// (<see cref="ConfiguredRamBytes"/>) the machine can consult.
    /// </remarks>
    [Chip(8_000_000,
        Name = "Atari ST MMU",
        Description = "Custom MMU gate array — DRAM bank decode + $FF8001 memory configuration register",
        Manufacturer = "Atari",
        PartNumber = "ST-MMU",
        Year = 1985)]
    [ChipRegisterMap(typeof(AtariSTMmuRegister))]
    public sealed class AtariSTMmu : ChipBase, IMemoryDevice
    {
        // Memory-configuration register ($FF8001). Power-on value is undefined on
        // real hardware; TOS writes it during memory sizing. We reset it to 0.
        private byte _memConfig;

        private readonly uint _startAddress;
        private readonly uint _endAddress;
        private ushort _memoryType;

        /// <summary>
        /// Construct the MMU at its standard Atari ST register window.
        /// </summary>
        /// <param name="startAddress">First byte of the window (default <c>0xFF8000</c>).</param>
        /// <param name="length">Window length in bytes (default 2, covering $FF8000-$FF8001).</param>
        /// <param name="name">Diagnostic name shown in logs / UI.</param>
        public AtariSTMmu(uint startAddress = 0xFF8000, uint length = 2, string name = "AtariST-MMU")
        {
            Name = name;
            _startAddress = startAddress;
            _endAddress = startAddress + length - 1;
        }

        /// <summary>The raw <c>$FF8001</c> memory-configuration byte as last written.</summary>
        public byte MemoryConfiguration => _memConfig;

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _endAddress;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// Decode a single 2-bit bank-size field into a byte count.
        /// </summary>
        /// <param name="field">The 2-bit field value (0-3).</param>
        /// <returns>128 KB, 512 KB, 2 MB, or 0 for the reserved encoding.</returns>
        public static uint BankSizeBytes(int field)
        {
            switch (field & 0x03)
            {
                case 0: return 128u * 1024u;   // 00 → 128 KB
                case 1: return 512u * 1024u;   // 01 → 512 KB
                case 2: return 2048u * 1024u;  // 10 → 2 MB
                default: return 0u;            // 11 → reserved / invalid
            }
        }

        /// <summary>
        /// Total RAM size the current <c>$FF8001</c> value selects — the sum of
        /// the two bank-size fields (bits 3-2 = bank 0, bits 1-0 = bank 1).
        /// </summary>
        /// <returns>Configured RAM size in bytes.</returns>
        public uint ConfiguredRamBytes()
        {
            int bank0 = (_memConfig >> 2) & 0x03;
            int bank1 = _memConfig & 0x03;
            return BankSizeBytes(bank0) + BankSizeBytes(bank1);
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _memConfig = 0;
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            uint reg = address - _startAddress;
            // Odd byte ($FF8001) is the configuration register; the even byte
            // ($FF8000) is the high half of the word access and reads back 0.
            return reg == 1 ? _memConfig : (byte)0x00;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            uint reg = address - _startAddress;
            // Only the odd byte ($FF8001) latches; the even byte is ignored.
            if (reg == 1)
            {
                _memConfig = value;
            }
        }
    }
}
