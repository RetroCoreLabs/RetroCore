//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.C64.Cartridges
{
    /// <summary>
    /// A game cartridge with several ROM banks and a register in I/O 1 ($DE00-$DEFF) that picks one.
    /// The registers have not been checked against documents of the makers.
    /// </summary>
    internal abstract class C64BankedRomBoard : C64CartridgeBoard
    {
        /// <summary>Creates the board.</summary>
        /// <param name="image">The parsed .crt file.</param>
        protected C64BankedRomBoard(C64CrtImage image)
            : base(image)
        {
        }

        /// <inheritdoc/>
        internal override string Banking => "switched through the $DE00 register";

        /// <summary>Tells whether an address is in I/O 1.</summary>
        /// <param name="address">The address.</param>
        /// <returns><see langword="true"/> for $DE00-$DEFF.</returns>
        protected static bool IsIo1(uint address) => (address & 0xFF00) == 0xDE00;
    }

    /// <summary>Ocean (type 5): bits 0-5 of the byte written to I/O 1 are the bank.</summary>
    internal sealed class C64OceanBoard : C64BankedRomBoard
    {
        internal C64OceanBoard(C64CrtImage image)
            : base(image)
        {
        }

        /// <inheritdoc/>
        internal override string TypeName => "Ocean";

        /// <inheritdoc/>
        internal override bool WriteIo(uint address, byte value)
        {
            if (!IsIo1(address))
            {
                return false;
            }
            ShowRomBank(value & 0x3F);
            return true;
        }
    }

    /// <summary>
    /// Magic Desk (type 19): bits 0-6 of the byte written to I/O 1 are the bank, bit 7 takes the cartridge
    /// off the bus.
    /// </summary>
    internal sealed class C64MagicDeskBoard : C64BankedRomBoard
    {
        internal C64MagicDeskBoard(C64CrtImage image)
            : base(image)
        {
        }

        /// <inheritdoc/>
        internal override string TypeName => "Magic Desk";

        /// <inheritdoc/>
        internal override bool WriteIo(uint address, byte value)
        {
            if (!IsIo1(address))
            {
                return false;
            }
            bool off = (value & 0x80) != 0;
            SetLines(game: true, exrom: off);
            if (!off)
            {
                ShowRomBank(value & 0x7F);
            }
            return true;
        }
    }

    /// <summary>C64GS (type 15): any access to I/O 1 picks the bank by its address, bits 0-5.</summary>
    internal sealed class C64GsBoard : C64BankedRomBoard
    {
        internal C64GsBoard(C64CrtImage image)
            : base(image)
        {
        }

        /// <inheritdoc/>
        internal override string TypeName => "C64GS";

        /// <inheritdoc/>
        internal override bool WriteIo(uint address, byte value)
        {
            if (!IsIo1(address))
            {
                return false;
            }
            ShowRomBank((int)(address & 0x3F));
            return true;
        }

        /// <inheritdoc/>
        internal override bool TryReadIo(uint address, bool peek, out byte value, out bool changed)
        {
            value = 0x00;
            changed = !peek && WriteIo(address, 0);
            return IsIo1(address);
        }
    }

    /// <summary>Dinamic (type 17): a read of $DE00-$DE0F picks the bank by its address.</summary>
    internal sealed class C64DinamicBoard : C64BankedRomBoard
    {
        private const uint LastBankAddress = 0xDE0F;

        internal C64DinamicBoard(C64CrtImage image)
            : base(image)
        {
        }

        /// <inheritdoc/>
        internal override string TypeName => "Dinamic";

        /// <inheritdoc/>
        internal override bool TryReadIo(uint address, bool peek, out byte value, out bool changed)
        {
            value = 0x00;
            changed = !peek && IsIo1(address) && address <= LastBankAddress;
            if (changed)
            {
                ShowRomBank((int)(address & 0x0F));
            }
            return IsIo1(address);
        }
    }
}
