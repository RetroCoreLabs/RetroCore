//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.C64.Cartridges
{
    /// <summary>
    /// Super Games (type 8): four banks of 16 KB and one register in I/O 2 ($DF00-$DFFF).
    /// </summary>
    /// <remarks>
    /// Register, write only: bits 0-1 the bank, bit 2 takes the ROM off the bus, bit 3 locks the register
    /// until the next RESET. This is what the supergames program of the C64 test collection expects. The
    /// notes on the .crt format (P. Schepers, CRT.TXT) say that bit 2 alone leaves 8 KB at $8000 and only
    /// bits 2 and 3 together switch the ROM off; which of the two a real cartridge does is not measured.
    /// </remarks>
    internal sealed class C64SuperGamesBoard : C64CartridgeBoard
    {
        private const int BankBits = 0x03;
        private const int RomOff = 0x04;
        private const int Lock = 0x08;

        private bool _locked;

        internal C64SuperGamesBoard(C64CrtImage image)
            : base(image)
        {
        }

        /// <inheritdoc/>
        internal override string TypeName => "Super Games";

        /// <inheritdoc/>
        internal override string Banking => "switched through the $DF00 register";

        /// <inheritdoc/>
        internal override void Reset()
        {
            _locked = false;
            SetLines(game: false, exrom: false);
            ShowRomBank(0);
        }

        /// <inheritdoc/>
        internal override bool WriteIo(uint address, byte value)
        {
            if (address < 0xDF00 || _locked)
            {
                return false;
            }
            bool off = (value & RomOff) != 0;
            _locked = (value & Lock) != 0;
            SetLines(off, off);
            ShowRomBank(value & BankBits);
            return true;
        }
    }
}
