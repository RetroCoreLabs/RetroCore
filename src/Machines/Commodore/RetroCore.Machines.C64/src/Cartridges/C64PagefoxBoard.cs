//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.C64.Cartridges
{
    /// <summary>
    /// Pagefox by Scanntronik (type 53): two EPROMs of 32 KB and 32 KB of RAM, seen 16 KB at a time at
    /// $8000-$BFFF.
    /// </summary>
    /// <remarks>
    /// Register at $DE80, write only, from the notes in the writeram program of the C64 test collection:
    /// bit 1 the 16 KB half, bits 2-3 the chip (0 and 1 the EPROMs, 2 the RAM, 3 nothing), bit 4
    /// takes the cartridge off the bus. A write to $8000-$BFFF goes to the cartridge's RAM and the C64's RAM
    /// at once. That the register answers in all of $DE80-$DEFF is how other implementations have it; it is
    /// not measured. With chip 3 a real one gives the byte left on the bus; here it reads $FF.
    /// </remarks>
    internal sealed class C64PagefoxBoard : C64CartridgeBoard
    {
        private const int HalfSize = 2 * BankSize;
        private const int Ram = 2;
        private const int Nothing = 3;

        private readonly byte[] _ram = new byte[2 * HalfSize];

        // Where the 16 KB of RAM that is shown starts, or -1 while no RAM is shown.
        private int _ramStart = -1;

        internal C64PagefoxBoard(C64CrtImage image)
            : base(image)
        {
        }

        /// <inheritdoc/>
        internal override string TypeName => "Pagefox";

        /// <inheritdoc/>
        internal override string Banking => "switched through the $DE80 register";

        /// <inheritdoc/>
        internal override void Reset() => SetRegister(0);

        /// <inheritdoc/>
        internal override bool WriteIo(uint address, byte value)
        {
            if (address < 0xDE80 || address > 0xDEFF)
            {
                return false;
            }
            SetRegister(value);
            return true;
        }

        /// <inheritdoc/>
        internal override bool WriteMemory(uint address, byte value)
        {
            int offset = (int)(address - 0x8000);
            _ram[_ramStart + offset] = value;
            (offset < BankSize ? RomLow : RomHigh)[offset % BankSize] = value;
            return false;
        }

        private void SetRegister(byte value)
        {
            int half = (value >> 1) & 1;
            int chip = (value >> 2) & 3;
            bool off = (value & 0x10) != 0;

            SetLines(off, off);
            _ramStart = !off && chip == Ram ? half * HalfSize : -1;
            WatchMemory(_ramStart >= 0);
            if (_ramStart >= 0)
            {
                Array.Copy(_ram, _ramStart, RomLow, 0, BankSize);
                Array.Copy(_ram, _ramStart + BankSize, RomHigh, 0, BankSize);
            }
            else if (chip == Nothing)
            {
                Array.Fill(RomLow, (byte)0xFF);
                Array.Fill(RomHigh, (byte)0xFF);
            }
            else
            {
                ShowRomBank((chip * 2) + half);
            }
        }
    }
}
