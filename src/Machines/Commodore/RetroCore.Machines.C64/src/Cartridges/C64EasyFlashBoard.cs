//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Chips.Amd;

namespace RetroCore.Machines.C64.Cartridges
{
    /// <summary>
    /// EasyFlash (type 32): 64 banks of 8 KB at $8000 and at $A000 or $E000, a bank register, a mode
    /// register and 256 bytes of RAM in I/O 2. The two halves of a bank are in two flash chips, which a
    /// program can erase and write.
    /// </summary>
    /// <remarks>
    /// The PLA selects the cartridge for writes in Ultimax mode only, so that is the mode in which a program
    /// gives the chips their commands: one chip at $8000, the other at $E000. While a chip is busy, or was
    /// asked who made it, a read gives its answer in place of the stored byte.
    ///
    /// What is written goes into a copy of the .crt file, see <see cref="C64CartridgeSave"/>.
    /// </remarks>
    internal sealed class C64EasyFlashBoard : C64CartridgeBoard
    {
        private const uint Io2First = 0xDF00;

        // The control register $DE02 ("EasyFlash Programmer's Guide", T. Giesel, section 2.5). Bit 7 is the
        // status light, bits 3-6 are reserved.
        private const int GameLowBit = 0x01;             // G: GAME low, when M is set
        private const int ExromLowBit = 0x02;            // X: EXROM low
        private const int GameFromRegisterBit = 0x04;    // M: GAME comes from G, not from the switch

        // The switch on the cartridge (section 2.2). At "Boot" it pulls GAME low, so the machine starts with
        // the program in the cartridge; at "Disable" it leaves GAME high, and the C64 starts as without it.
        // Here it always stands at "Boot".
        private const bool SwitchPullsGameLow = true;

        private readonly Am29F040 _lowChip;
        private readonly Am29F040 _highChip;

        // It keeps its contents through a reset. What it holds at power-on is not known; $FF is a choice.
        private readonly byte[] _ram = new byte[0x100];

        internal C64EasyFlashBoard(C64CrtImage image, MachineTime time)
            : base(image)
        {
            Array.Fill(_ram, (byte)0xFF);
            _lowChip = new Am29F040(time, "EasyFlash $8000");
            _highChip = new Am29F040(time, "EasyFlash $A000/$E000");
            for (int bank = 0; bank < image.BankCount && bank < Am29F040.Size / BankSize; bank++)
            {
                image.RomLowBank(bank).CopyTo(_lowChip.Data.Slice(bank * BankSize));
                image.RomHighBank(bank).CopyTo(_highChip.Data.Slice(bank * BankSize));
            }
        }

        private enum MemoryMode
        {
            /// <summary>EXROM low, GAME high: 8 KB at $8000.</summary>
            Game8K,

            /// <summary>Both low: 16 KB at $8000-$BFFF.</summary>
            Game16K,

            /// <summary>Both high: no cartridge ROM.</summary>
            Off,

            /// <summary>EXROM high, GAME low: the cartridge takes over most of the memory map.</summary>
            Ultimax,
        }

        /// <inheritdoc/>
        internal override string TypeName => "EasyFlash";

        /// <inheritdoc/>
        internal override string Banking => "switched through the $DE00 register";

        /// <inheritdoc/>
        internal override long LastingChanges => _lowChip.Changes + _highChip.Changes;

        /// <inheritdoc/>
        internal override byte[] MakeFile() => Image.WithFlash(_lowChip.Data, _highChip.Data);

        /// <inheritdoc/>
        internal override void Reset()
        {
            // Mode register 0 is Ultimax: its own start code at $E000 runs.
            SetMode(0);
            ShowFlashBank(0);
        }

        /// <inheritdoc/>
        internal override bool WriteIo(uint address, byte value)
        {
            if (address >= Io2First)
            {
                _ram[address & 0xFF] = value;
                return false;
            }
            // Address bit 1 picks the bank register ($DE00) or the mode register ($DE02).
            if ((address & 0x02) == 0)
            {
                ShowFlashBank(value & 0x3F);
            }
            else
            {
                SetMode(value);
            }
            return true;
        }

        /// <inheritdoc/>
        internal override bool TryReadIo(uint address, bool peek, out byte value, out bool changed)
        {
            // The registers in I/O 1 can only be written.
            changed = false;
            value = _ram[address & 0xFF];
            return address >= Io2First;
        }

        /// <inheritdoc/>
        internal override bool TryReadMemory(uint address, bool selected, byte otherByte, out byte value)
        {
            value = 0;
            if (!selected)
            {
                return false;
            }
            value = ChipAt(address).Read(AddressInChip(address));
            FollowChips();
            return true;
        }

        /// <inheritdoc/>
        internal override bool WriteMemory(uint address, byte value)
        {
            if (Game || !Exrom)
            {
                return false;       // selected for writes in Ultimax mode only
            }
            ChipAt(address).Write(AddressInChip(address), value);
            FollowChips();
            return true;
        }

        private Am29F040 ChipAt(uint address) => address < 0xA000 ? _lowChip : _highChip;

        private int AddressInChip(uint address) => (Bank * BankSize) + (int)(address & (BankSize - 1));

        // While both chips simply give the bytes they hold, the bus reads them straight from the two windows.
        private void FollowChips()
        {
            bool busy = !_lowChip.IsReadingData || !_highChip.IsReadingData;
            if (WatchesMemory && !busy)
            {
                ShowFlashBank(Bank);        // the bytes may be other ones now
            }
            WatchMemory(busy);
        }

        private void ShowFlashBank(int bank)
        {
            SetBank(bank);
            _lowChip.Data.Slice(bank * BankSize, BankSize).CopyTo(RomLow);
            _highChip.Data.Slice(bank * BankSize, BankSize).CopyTo(RomHigh);
        }

        private void SetMode(byte value)
        {
            // The guide calls the values with G set and M clear reserved. By the meaning of the bits G does
            // not count then: GAME is what the switch makes it.
            bool gameLow = (value & GameFromRegisterBit) != 0 ? (value & GameLowBit) != 0 : SwitchPullsGameLow;
            bool exromLow = (value & ExromLowBit) != 0;
            MemoryMode mode;
            if (gameLow)
            {
                mode = exromLow ? MemoryMode.Game16K : MemoryMode.Ultimax;
            }
            else
            {
                mode = exromLow ? MemoryMode.Game8K : MemoryMode.Off;
            }

            SetLines(
                game: mode == MemoryMode.Off || mode == MemoryMode.Game8K,
                exrom: mode == MemoryMode.Off || mode == MemoryMode.Ultimax);
        }
    }
}
