//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References, both by Tormod Volden, who made the board:
//   [page]   "The MOOH", tormod.me/mooh.html: a socket for a 27C512, one of several ROM images chosen by software
//   [forum]  "The MOOH memory & SPI board", World of Dragon forum, 15 September 2017 (topic 5629): 64 KB, shown at $C000
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.Dragon.Cartridge
{
    /// <summary>
    /// The register of the MOOH ROM socket, as an offset from $FF64.
    /// </summary>
    public enum MoohRomBankRegister
    {
        /// <summary>
        /// $FF64: which part of the EPROM shows at $C000.
        /// </summary>
        [Description("Which part of the EPROM shows at $C000. Write only; shows the value last taken")]
        [ChipRegisterBits(typeof(MoohRomBankFields))]
        Config = 0x00,
    }

    /// <summary>
    /// The bits of the MOOH ROM bank register.
    /// </summary>
    [Flags]
    public enum MoohRomBankBits : byte
    {
        /// <summary>
        /// Bank number, bit 0. Not used with banks of 16 KB.
        /// </summary>
        [Description("Bank number, bit 0; not used with banks of 16 KB")]
        Bank0 = 1 << 0,

        /// <summary>
        /// Bank number, bit 1.
        /// </summary>
        [Description("Bank number, bit 1")]
        Bank1 = 1 << 1,

        /// <summary>
        /// Bank number, bit 2.
        /// </summary>
        [Description("Bank number, bit 2")]
        Bank2 = 1 << 2,

        /// <summary>
        /// Banks of 16 KB; 0 is banks of 8 KB.
        /// </summary>
        [Description("1 = banks of 16 KB, 0 = banks of 8 KB")]
        SixteenK = 1 << 3,

        /// <summary>
        /// The register takes no more writes until a reset.
        /// </summary>
        [Description("1 = no more writes are taken until a reset")]
        Lock = 1 << 4,
    }

    /// <summary>
    /// The ROM socket of the MOOH: a 64 KB EPROM, of which one bank shows at $C000-$FEFF.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The maker's pages tell that the socket takes a 64 KB EPROM, that it acts like the ROM of a normal cartridge,
    /// and that software chooses which of several images comes up at $C000 ([page], [forum]).
    /// </para>
    /// <para>
    /// ASSUMPTION: how the software chooses. The address $FF64, the meaning of its bits, bank 0 after a reset, the
    /// repeat of an 8 KB bank in the 16 KB window and the lock are not on those pages. They are in the manual that
    /// came printed with the board, for which no copy was found.
    /// </para>
    /// </remarks>
    [Chip(894886,
        Name = "MOOH ROM bank",
        Description = "MOOH cartridge ROM socket: a 64 KB EPROM, one bank of 8 or 16 KB at $C000",
        Manufacturer = "Tormod Volden",
        PartNumber = "MOOH",
        Year = 2017)]
    [ChipRegisterMap(typeof(MoohRomBankRegister))]
    public sealed class MoohRomBank : ChipBase, IMemoryDevice
    {
        /// <summary>
        /// The address of the register.
        /// </summary>
        public const uint RegisterAddress = 0xFF64;

        /// <summary>
        /// The first address the ROM shows at.
        /// </summary>
        public const uint WindowStart = 0xC000;

        /// <summary>
        /// The last address the ROM shows at: the SAM gives the cartridge $C000-$FEFF.
        /// </summary>
        public const uint WindowEnd = 0xFEFF;

        /// <summary>
        /// The bytes in the EPROM.
        /// </summary>
        public const int RomSize = 0x10000;

        private const int SmallBank = 0x2000;
        private const int LargeBank = 0x4000;
        private const byte BankMask = (byte)(MoohRomBankBits.Bank0 | MoohRomBankBits.Bank1 | MoohRomBankBits.Bank2);
        private const byte AllBits = BankMask | (byte)MoohRomBankBits.SixteenK | (byte)MoohRomBankBits.Lock;

        private readonly byte[] _rom = new byte[RomSize];
        private readonly byte[] _window = new byte[WindowEnd - WindowStart + 1];
        private byte _config;
        private ushort _memoryType;

        /// <summary>
        /// Puts an EPROM in the socket.
        /// </summary>
        /// <param name="image">
        /// The bytes: 8, 16, 32 or 64 KB. A short image is repeated until the 64 KB are full, as the boot ROM for the
        /// board is made (gitlab.com/tormod/sdboot, branch mooh, bootrom/Makefile, eprom8.rom).
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// <paramref name="image"/> is null.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// <paramref name="image"/> has another size.
        /// </exception>
        public MoohRomBank(byte[] image)
        {
            ArgumentNullException.ThrowIfNull(image);
            if (image.Length is not (0x2000 or 0x4000 or 0x8000 or RomSize))
            {
                throw new ArgumentException("The MOOH EPROM image must be 8, 16, 32 or 64 KB.", nameof(image));
            }

            for (int start = 0; start < RomSize; start += image.Length)
            {
                image.CopyTo(_rom, start);
            }

            Name = "MOOH ROM bank";
            Reset();
        }

        /// <summary>
        /// Gets the bytes that show at $C000-$FEFF. It is always the same array; a change of bank fills it again.
        /// </summary>
        public byte[] Window => _window;

        /// <summary>
        /// Gets the register as last taken.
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
        /// A reset of the computer: bank 0 of 8 KB, and the register can be written again.
        /// </summary>
        public override void Reset() => SetConfig(0);

        /// <summary>
        /// Finds the byte of the EPROM that shows at an address.
        /// </summary>
        /// <param name="address">
        /// An address in the window, $C000-$FEFF.
        /// </param>
        /// <returns>
        /// The place in the 64 KB.
        /// </returns>
        public int RomOffset(uint address)
        {
            int bank = _config & BankMask;
            return (_config & (byte)MoohRomBankBits.SixteenK) != 0
                ? ((bank >> 1) * LargeBank) + (int)(address & (LargeBank - 1))
                : (bank * SmallBank) + (int)(address & (SmallBank - 1));
        }

        /// <summary>
        /// Writes the register. Nothing happens while it is locked.
        /// </summary>
        /// <param name="value">
        /// The byte, see <see cref="MoohRomBankBits"/>.
        /// </param>
        public void Write(byte value)
        {
            if ((_config & (byte)MoohRomBankBits.Lock) == 0) SetConfig((byte)(value & AllBits));
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The maker's pages do not tell whether the register can be read. It is not answered here.
        /// </remarks>
        public byte ReadByte(uint address) => 0xFF;

        /// <inheritdoc/>
        public override byte PeekByte(uint address) => address == RegisterAddress ? _config : (byte)0xFF;

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            if (address == RegisterAddress) Write(value);
        }

        private void SetConfig(byte config)
        {
            _config = config;

            // The window is two halves: in 8 KB mode both show the same bank. The last page of it is I/O.
            _rom.AsSpan(RomOffset(WindowStart), SmallBank).CopyTo(_window);
            _rom.AsSpan(RomOffset(WindowStart + SmallBank), _window.Length - SmallBank).CopyTo(_window.AsSpan(SmallBank));
        }
    }
}
