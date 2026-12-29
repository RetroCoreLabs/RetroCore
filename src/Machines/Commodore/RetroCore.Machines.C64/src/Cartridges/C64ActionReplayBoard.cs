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
    /// Action Replay 4 to 6 (type 1), and Atomic Power and Nordic Power (type 9), which add one mode:
    /// 32 KB of ROM, 8 KB of RAM and a register in I/O 1. <see cref="C64RetroReplayBoard"/> builds on it.
    /// </summary>
    /// <remarks>
    /// The register, from the technical notes on ar.c64.org ("Action Replay v4.x"): bit 0 pulls GAME low,
    /// bit 1 lets EXROM go high, bit 2 switches the cartridge off until RESET, bits 3-4 are the bank, bit 5
    /// puts the RAM in the place of the ROM at $8000 and in I/O 2, bit 6 ends the freeze mode. I/O 2 shows
    /// the last page of what is at $8000. The same 8 KB of ROM are at $8000 and at $A000 or $E000.
    ///
    /// What is read and written in each mode is from the table of measured cartridges in the readme of the
    /// nordicpower programs of the C64 test collection. For the value $22 it says:
    ///
    /// - Action Replay: no line is low, yet the RAM still answers at $8000 together with the C64's RAM. Both
    ///   drive the bus at once, which can damage a real one. The byte read is taken as the two ORed, as
    ///   the test program does.
    /// - Atomic and Nordic Power: ROM at $8000, the cartridge's RAM at $A000, and a write to $A000 does not
    ///   reach the C64's RAM.
    ///
    /// The freeze button (<see cref="C64FreezeButton"/>) puts ROM bank 0 at $E000 and nothing at $8000 (measured on
    /// Retro and Nordic Replays, readme of the ultimax programs of the same collection; taken to be the same
    /// on the older ones). Bits 0 and 1 of the register do nothing until bit 6 is written.
    ///
    /// The ROMs switch the cartridge off with bit 2 before they start a program, and the button has to work in
    /// that program. So it is taken to switch the cartridge on again, and bit 2 to end a freeze; no document
    /// says either. Of the 32 KB in the Atomic Power and Nordic Power ROMs only bank 0 has vectors into
    /// $E000-$FFFF, and that handler writes $43, then $23, to $DE00.
    ///
    /// A read of I/O 1, which writes a stray byte into the register of a
    /// real Action Replay, gives the byte left on the bus and changes nothing here.
    /// </remarks>
    internal class C64ActionReplayBoard : C64CartridgeBoard
    {
        /// <summary>The first address of I/O 2.</summary>
        protected const uint Io2First = 0xDF00;

        private const int GameLow = 0x01;
        private const int ExromHigh = 0x02;
        private const int SwitchOff = 0x04;
        private const int RamOn = 0x20;
        private const int FreezeEnd = 0x40;

        // The mode of the Atomic and Nordic Power: RAM on, EXROM high, GAME high, not switched off.
        private const int RamAtA000Mask = RamOn | SwitchOff | ExromHigh | GameLow;
        private const int RamAtA000Value = RamOn | ExromHigh;

        // Where in the 8 KB bank the two I/O pages are taken from: $9E00 and $9F00.
        private const int IoPages = 0x1E00;

        private readonly bool _canPutRamAtA000;
        private readonly byte[] _ram;
        private byte _control;
        private bool _off;
        private bool _isFrozen;     // the "Freeze Done" flip-flop

        internal C64ActionReplayBoard(C64CrtImage image, bool canPutRamAtA000)
            : this(image, canPutRamAtA000, BankSize)
        {
        }

        /// <summary>Creates the board with a RAM of another size.</summary>
        /// <param name="image">The parsed .crt file.</param>
        /// <param name="canPutRamAtA000">Whether it has the extra mode of the Atomic and Nordic Power.</param>
        /// <param name="ramSize">The size of its RAM.</param>
        protected C64ActionReplayBoard(C64CrtImage image, bool canPutRamAtA000, int ramSize)
            : base(image)
        {
            _canPutRamAtA000 = canPutRamAtA000;
            _ram = new byte[ramSize];
        }

        /// <inheritdoc/>
        internal override string TypeName => _canPutRamAtA000 ? "Atomic Power / Nordic Power" : "Action Replay";

        /// <inheritdoc/>
        internal override string Banking => "switched through the $DE00 register";

        /// <summary>Gets a value indicating whether the register switched the cartridge off.</summary>
        protected bool IsOff => _off;

        /// <summary>Gets the ROM bank the register picks.</summary>
        protected virtual int RomBank => (_control >> 3) & 3;

        /// <summary>Gets the RAM bank at $8000 or $A000.</summary>
        protected virtual int RamBank => 0;

        /// <summary>Gets the RAM bank in the I/O area.</summary>
        protected virtual int RamBankInIo => 0;

        private bool IsRamOn => !_off && (_control & RamOn) != 0;

        private bool IsRamAtA000 => _canPutRamAtA000 && !_off && !_isFrozen && (_control & RamAtA000Mask) == RamAtA000Value;

        private bool AreLinesHigh => Game && Exrom;

        /// <inheritdoc/>
        internal override bool HasFreezeButton => true;

        /// <inheritdoc/>
        internal override bool CanFreeze => !_isFrozen;

        /// <inheritdoc/>
        internal override void Reset()
        {
            _isFrozen = false;
            SetControl(0);
        }

        /// <inheritdoc/>
        internal override void Freeze()
        {
            _isFrozen = true;
            SetControl(0);
        }

        /// <inheritdoc/>
        internal override bool WriteIo(uint address, byte value)
        {
            if (_off)
            {
                return false;
            }
            if (address < Io2First)
            {
                SetControl(value);
                return true;
            }
            WriteIoRam(address, value);
            return false;
        }

        /// <inheritdoc/>
        internal override bool TryReadIo(uint address, bool peek, out byte value, out bool changed)
        {
            changed = false;
            value = 0;
            if (_off || address < Io2First)
            {
                return false;
            }
            value = ReadIoMemory(address);
            return true;
        }

        /// <inheritdoc/>
        internal override bool TryReadMemory(uint address, bool selected, byte otherByte, out byte value)
        {
            if (_isFrozen)
            {
                value = otherByte;
                return address < 0xA000;    // $E000 is the ROM the PLA selects
            }
            // Both the cartridge and the C64 drive the bus; see the remarks of the class.
            bool both = AreLinesHigh && address < 0xA000;
            value = both ? (byte)(otherByte | RomLow[address & (BankSize - 1)]) : (byte)0;
            return both;
        }

        /// <inheritdoc/>
        internal override bool WriteMemory(uint address, byte value)
        {
            if (!IsRamOn || _isFrozen || address >= 0xC000)
            {
                return false;       // $E000 in Ultimax mode is ROM; frozen, the RAM is in the I/O area only
            }
            bool atA000 = address >= 0xA000;
            if (atA000 != IsRamAtA000)
            {
                return false;
            }
            int offset = (int)(address & (BankSize - 1));
            _ram[(RamBank * BankSize) + offset] = value;
            (atA000 ? RomHigh : RomLow)[offset] = value;
            return atA000;
        }

        /// <summary>Sets the register at $DE00 and shows what it selects.</summary>
        /// <param name="value">The byte.</param>
        protected void SetControl(byte value)
        {
            _control = value;
            _off = (value & SwitchOff) != 0;
            if (_off || (value & FreezeEnd) != 0)
            {
                _isFrozen = false;
            }
            ShowSelected();
        }

        /// <summary>
        /// Tells whether the RAM takes a write to $8000 outside Ultimax mode. An Action Replay takes it in
        /// every mode, even when neither line is low.
        /// </summary>
        /// <returns><see langword="true"/> when it does.</returns>
        protected virtual bool TakesWritesOutsideUltimax() => true;

        /// <summary>Works out again what is on the bus.</summary>
        protected void ShowSelected()
        {
            ShowRomBank(RomBank);
            Array.Copy(RomLow, RomHigh, BankSize);      // one ROM chip, at both places
            if (_off)
            {
                SetLines(game: true, exrom: true);
                WatchMemory(false);
                return;
            }
            if (_isFrozen)
            {
                SetLines(game: false, exrom: true);
                WatchMemory(true);
                return;
            }
            if (IsRamAtA000)
            {
                SetLines(game: false, exrom: false);
                Array.Copy(_ram, RamBank * BankSize, RomHigh, 0, BankSize);
                WatchMemory(true);
                return;
            }
            SetLines(game: (_control & GameLow) == 0, exrom: (_control & ExromHigh) != 0);
            if (IsRamOn)
            {
                Array.Copy(_ram, RamBank * BankSize, RomLow, 0, BankSize);
            }
            WatchMemory(IsRamOn && TakesWritesOutsideUltimax());
        }

        /// <summary>Reads the RAM or ROM page that an I/O page shows.</summary>
        /// <param name="address">The address, $DE00-$DFFF.</param>
        /// <returns>The byte.</returns>
        protected byte ReadIoMemory(uint address)
        {
            int offset = IoPages + (int)(address & 0x1FF);
            return IsRamOn ? _ram[(RamBankInIo * BankSize) + offset] : Image.RomLowBank(RomBank)[offset];
        }

        /// <summary>Writes the RAM page that an I/O page shows. With the ROM selected nothing happens.</summary>
        /// <param name="address">The address, $DE00-$DFFF.</param>
        /// <param name="value">The byte.</param>
        protected void WriteIoRam(uint address, byte value)
        {
            if (!IsRamOn)
            {
                return;
            }
            int offset = IoPages + (int)(address & 0x1FF);
            _ram[(RamBankInIo * BankSize) + offset] = value;
            if (RamBankInIo == RamBank)
            {
                // The same byte is also to be seen at $9E00-$9FFF, or $BE00-$BFFF.
                (IsRamAtA000 ? RomHigh : RomLow)[offset] = value;
            }
        }
    }
}
