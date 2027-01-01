//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Tormod Volden, README of the FUZIX port "dragon-nx32": the nx32 cartridge, its window and its two addresses
//   Tormod Volden, "The spinx512 board for FUZIX", World of Dragon forum, 14 to 16 December 2015: 512 KB, n = 16
//   Tormod Volden, "32K memory expansion cartridge", World of Dragon forum, 10 January 2015: only in map type 0
//   Motorola, SN74LS783/MC6883 Synchronous Address Multiplexer data sheet: Map Type, Figure 14
//

using RetroCore.SystemBus;

namespace RetroCore.Machines.Dragon.Cartridge
{
    /// <summary>
    /// The nx32 memory cartridge with 512 KB: 16 banks of 32 KB, one at a time at $8000-$FEFF.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A write to $FFBF takes the bank number from the data and puts the bank in the window. A write to $FFBE takes
    /// the window away. The cartridge hides the ROM and RAM of the computer with its EXMEM line, which cannot stop
    /// a write to the computer's RAM, so it stays away while the SAM is in map type 1 (all RAM). It follows the TY bit
    /// of the SAM: a write to $FFDE clears it and a write to $FFDF sets it, whatever the data.
    /// </para>
    /// <para>
    /// No document tells these: a bank number above 15 (the high four bits are left out here, as 512 KB has four
    /// bank lines), the bank after a write to $FFBE (its data is taken too), what a read of $FFBE or $FFBF gives
    /// (not answered), and the state after a reset (no window, bank 0; the memory keeps its contents).
    /// </para>
    /// </remarks>
    public sealed class Nx32Expansion : IMemoryIntercept
    {
        /// <summary>
        /// The number of banks.
        /// </summary>
        public const int BankCount = 16;

        /// <summary>
        /// The bytes in a bank. The last 256 do not show in the window.
        /// </summary>
        public const int BankSize = 0x8000;

        private const uint WindowStart = 0x8000;
        private const uint WindowSize = 0x7F00;
        private const uint MapOff = 0xFFBE;
        private const uint MapOn = 0xFFBF;
        private const uint TyClear = 0xFFDE;
        private const uint TySet = 0xFFDF;

        private readonly byte[] _memory = new byte[BankCount * BankSize];
        private uint _bankStart;
        private uint _visible;      // the bytes that show in the window: all or none
        private bool _mapped;
        private bool _allRam;

        /// <summary>
        /// Gets the number of the bank last chosen, 0 to 15.
        /// </summary>
        public int SelectedBank => (int)(_bankStart / BankSize);

        /// <summary>
        /// Gets a value indicating whether the cartridge answers at $8000-$FEFF.
        /// </summary>
        public bool WindowActive => _visible != 0;

        /// <summary>
        /// Gets the 512 KB, bank after bank.
        /// </summary>
        public byte[] Memory => _memory;

        /// <summary>
        /// A reset of the computer: no window, bank 0. The SAM clears its TY bit too. The memory keeps its contents.
        /// </summary>
        public void Reset()
        {
            _bankStart = 0;
            _mapped = false;
            _allRam = false;
            _visible = 0;
        }

        /// <inheritdoc/>
        public bool TryReadMemory(uint address, out byte value)
        {
            uint offset = address - WindowStart;
            if (offset < _visible)
            {
                value = _memory[_bankStart + offset];
                return true;
            }

            value = 0;
            return false;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The writes for the SAM are only watched: they go on to the SAM.
        /// </remarks>
        public bool TryWriteMemory(uint address, byte value)
        {
            uint offset = address - WindowStart;
            if (offset < _visible)
            {
                _memory[_bankStart + offset] = value;
                return true;
            }

            if (address < MapOff) return false;

            switch (address)
            {
                case MapOff:
                case MapOn:
                    _bankStart = (uint)(value % BankCount * BankSize);
                    _mapped = address == MapOn;
                    break;
                case TyClear:
                case TySet:
                    _allRam = address == TySet;
                    break;
                default:
                    return false;
            }

            _visible = _mapped && !_allRam ? WindowSize : 0;
            return address <= MapOn;
        }
    }
}
