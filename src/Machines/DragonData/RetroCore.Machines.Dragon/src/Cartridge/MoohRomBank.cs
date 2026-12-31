//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.Dragon.Cartridge
{
    /// <summary>
    /// The MOOH cartridge ROM bank register at $FF64 and the 64 KB ROM it pages into the cartridge window.
    /// </summary>
    /// <remarks>
    /// The MOOH has a socket for a 27C512 (64 KB) EPROM "offering software selection of multiple ROM images"
    /// (tormod.me/mooh.html; Tormod Volden in the MOOH forum thread, 15 September 2017: "some kind of software
    /// selection of what comes up at $C000"). Neither says how; the register layout below is from XRoar 0.36.2
    /// src/mooh.c (Tormod Volden and Ciaran Anscomb), mooh_write and mooh_read:
    ///
    /// - $FF64 is write-only and takes the low five bits. Once bit 4 (lock) is 1, further writes are ignored until
    ///   reset.
    /// - Bit 3 = 0: an 8 KB bank, bits 2-0, fills the window; the CPU address bits 12-0 index it, so the bank shows
    ///   twice in $C000-$FEFF.
    /// - Bit 3 = 1: a 16 KB bank, bits 2-1, and CPU address bits 13-0.
    /// - Reset: 0 (8 KB bank 0, unlocked).
    ///
    /// The ROM answers where the Dragon's SAM selects the cartridge ROM (reads of $C000-$FEFF in map type 0); the
    /// machine owns that decision through the "CartROM" overlay, as it does for every Dragon cartridge.
    /// </remarks>
    [Chip(894_886,
        Name = "MOOH ROM bank",
        Description = "MOOH cartridge ROM bank register ($FF64): 8 or 16 KB banks of a 64 KB EPROM, with a lock bit",
        Manufacturer = "Tormod Volden",
        PartNumber = "MOOH",
        Year = 2017)]
    [ChipRegisterMap(typeof(MoohRomBankRegister))]
    public sealed class MoohRomBank : ChipBase, IMemoryDevice
    {
        /// <summary>
        /// Address of the bank register.
        /// </summary>
        public const uint RegisterAddress = 0xFF64;

        /// <summary>
        /// First address of the cartridge ROM window.
        /// </summary>
        public const uint WindowStart = 0xC000;

        /// <summary>
        /// Last address of the cartridge ROM window.
        /// </summary>
        public const uint WindowEnd = 0xFEFF;

        /// <summary>
        /// Size of the EPROM the socket takes.
        /// </summary>
        public const int RomSize = 0x10000;

        private readonly byte[] _rom = new byte[RomSize];
        private readonly byte[] _window = new byte[WindowEnd - WindowStart + 1];
        private ushort _memoryType;
        private byte _config;

        /// <summary>
        /// Creates the bank register with its EPROM image.
        /// </summary>
        /// <remarks>
        /// A 64 KB image fills the socket. A smaller 8, 16 or 32 KB image is repeated to fill 64 KB: a 2764, 27128 or
        /// 27256 in a 27C512 socket has no pin for the extra high address lines (on those parts the pins are VPP,
        /// PGM or not connected), so the chip ignores them. That is what the pinouts say; it was not measured on a
        /// MOOH.
        /// </remarks>
        /// <param name="image">
        /// The EPROM image: 8, 16, 32 or 64 KB.
        /// </param>
        /// <exception cref="ArgumentException">
        /// The image is not one of those sizes.
        /// </exception>
        public MoohRomBank(byte[] image)
        {
            if (image == null)
            {
                throw new ArgumentNullException(nameof(image));
            }

            if (image.Length != 0x2000 && image.Length != 0x4000 && image.Length != 0x8000 && image.Length != RomSize)
            {
                throw new ArgumentException("The MOOH ROM socket takes an 8, 16, 32 or 64 KB EPROM image; this one is "
                    + image.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + " bytes.", nameof(image));
            }

            for (int i = 0; i < RomSize; i += image.Length)
            {
                Array.Copy(image, 0, _rom, i, image.Length);
            }

            Name = "MOOH ROM bank";
            Reset();
        }


        /// <summary>
        /// The bytes the CPU sees at $C000-$FEFF for the current bank. The machine installs this array as its
        /// "CartROM" overlay; it is refilled in place when the bank changes.
        /// </summary>
        public byte[] Window => _window;

        /// <summary>
        /// The last value latched by $FF64 (five bits).
        /// </summary>
        public byte Config => _config;

        /// <inheritdoc/>
        public uint StartAddress => RegisterAddress;

        /// <inheritdoc/>
        public uint EndAddress => RegisterAddress;

        /// <inheritdoc/>
        public uint Size => 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address == RegisterAddress;

        /// <summary>
        /// Reset: 8 KB bank 0, unlocked.
        /// </summary>
        public override void Reset()
        {
            _config = 0;
            FillWindow();
        }

        /// <summary>
        /// Returns the EPROM offset the CPU reads at an address in the window, for the current bank.
        /// </summary>
        /// <param name="address">
        /// A CPU address in $C000-$FEFF.
        /// </param>
        /// <returns>
        /// The offset in the 64 KB EPROM.
        /// </returns>
        public int RomOffset(uint address)
        {
            if ((_config & 0x08) != 0)
            {
                return ((_config & 0x06) << 13) | (int)(address & 0x3FFF);
            }

            return ((_config & 0x07) << 13) | (int)(address & 0x1FFF);
        }

        /// <summary>
        /// The CPU writes $FF64.
        /// </summary>
        /// <param name="value">
        /// The byte written.
        /// </param>
        public void Write(byte value)
        {
            if ((_config & 0x10) != 0)
            {
                return; // locked until reset
            }

            byte next = (byte)(value & 0x1F);
            if (next == _config)
            {
                return;
            }

            _config = next;
            FillWindow();
        }

        /// <inheritdoc/>
        /// <remarks>
        /// $FF64 is write-only; nothing on the cartridge drives the bus when it is read. The browser shows it through
        /// the write-only flag; this returns $FF.
        /// </remarks>
        public byte ReadByte(uint address) => 0xFF;

        /// <summary>
        /// The register for the chip tools: what was written, though a program reads $FF.
        /// </summary>
        /// <param name="address">
        /// The CPU address.
        /// </param>
        /// <returns>
        /// <see cref="Config"/> at $FF64, $FF elsewhere.
        /// </returns>
        public byte PeekByte(uint address) => address == RegisterAddress ? _config : (byte)0xFF;

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            if (address == RegisterAddress)
            {
                Write(value);
            }
        }

        private void FillWindow()
        {
            for (int i = 0; i < _window.Length; i++)
            {
                _window[i] = _rom[RomOffset(WindowStart + (uint)i)];
            }
        }
    }

    /// <summary>
    /// The MOOH ROM bank register, as an offset from $FF64.
    /// </summary>
    public enum MoohRomBankRegister
    {
        /// <summary>
        /// ROM bank configuration, write-only.
        /// </summary>
        [System.ComponentModel.Description("ROM bank: bits 2-0 8 KB bank, bit 3 16 KB mode, bit 4 lock until reset. Write-only; shows what was written")]
        [ChipRegisterBits(typeof(MoohRomBankFields))]
        Config = 0,
    }

    /// <summary>
    /// Bits of the MOOH ROM bank register.
    /// </summary>
    [Flags]
    public enum MoohRomBankBits : byte
    {
        /// <summary>
        /// Bank bit 0 (8 KB mode only).
        /// </summary>
        [System.ComponentModel.Description("Bank bit 0 (8 KB mode only)")]
        Bank0 = 1 << 0,

        /// <summary>
        /// Bank bit 1.
        /// </summary>
        [System.ComponentModel.Description("Bank bit 1")]
        Bank1 = 1 << 1,

        /// <summary>
        /// Bank bit 2.
        /// </summary>
        [System.ComponentModel.Description("Bank bit 2")]
        Bank2 = 1 << 2,

        /// <summary>
        /// 16 KB bank mode.
        /// </summary>
        [System.ComponentModel.Description("1 = 16 KB banks (bits 2-1), 0 = 8 KB banks (bits 2-0)")]
        SixteenK = 1 << 3,

        /// <summary>
        /// Lock: ignore further writes until reset.
        /// </summary>
        [System.ComponentModel.Description("Lock: further writes ignored until reset")]
        Lock = 1 << 4,
    }
}
