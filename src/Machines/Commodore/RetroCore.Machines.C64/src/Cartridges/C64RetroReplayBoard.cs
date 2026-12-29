//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.C64.Cartridges
{
    /// <summary>
    /// Retro Replay (type 36) and Nordic Replay (type 36, subtype 1) by Individual Computers: an Action
    /// Replay with 64 KB of ROM, 32 KB of RAM and a second register.
    /// </summary>
    /// <remarks>
    /// From the maker's description (wiki.icomp.de, "Retro Replay", Registers and Memory maps):
    ///
    /// - $DE00 write: as the Action Replay, and bit 7 is the third ROM bank bit. The RAM has the bank bits
    ///   3 and 4 too.
    /// - $DE01 write: bits 3, 4 and 7 are the same bank bits. Bits 1, 2 and 6 can be written once after
    ///   RESET: bit 1 (AllowBank) lets the bank bits work on the RAM in the I/O area, which is bank 0
    ///   otherwise; bit 2 switches the freeze button off; bit 6 moves the page from $DF00 to $DE02-$DEFF, so
    ///   that a RAM expansion can have $DF00.
    /// - $DE00 and $DE01 read: the bank bits in 3, 4 and 7, AllowBank in 1, the page choice in 6. Bit 2 is the
    ///   freeze button, also when it is switched off.
    ///
    /// Two differences between the two, measured on real ones (readmes of the aracidtest and ultimax programs
    /// of the C64 test collection): the RAM of a Retro Replay takes no write to $8000 in the 8 KB and 16 KB
    /// modes, and its Ultimax mode holds in the processor's half of the clock only. A Nordic Replay takes the write, and shows the VIC
    /// the Ultimax map; the VIC then finds nothing in the last 4 KB of its bank, where here it finds the ROM.
    ///
    /// The flash mode and the plug for more hardware (bit 0 of $DE01) are not there: they are jumpers and
    /// parts for the owner of a real one. The Nordic Replay has the extra mode of the Nordic Power.
    /// </remarks>
    internal sealed class C64RetroReplayBoard : C64ActionReplayBoard
    {
        private const uint Register0 = 0xDE00;
        private const uint Register1 = 0xDE01;
        private const int RamSize = 4 * BankSize;

        private const int BankBits = 0x98;
        private const int AllowBank = 0x02;
        private const int NoFreeze = 0x04;
        private const int ButtonDown = 0x04;
        private const int PageInIo1 = 0x40;
        private const int WrittenOnceBits = 0x46;

        private readonly bool _isNordic;
        private byte _control;
        private byte _extended;
        private bool _extendedWritten;

        internal C64RetroReplayBoard(C64CrtImage image, bool isNordic)
            : base(image, isNordic, RamSize)
        {
            _isNordic = isNordic;
        }

        /// <inheritdoc/>
        internal override string TypeName => _isNordic ? "Nordic Replay" : "Retro Replay";

        /// <inheritdoc/>
        protected override int RomBank => RamBank | ((_control & 0x80) >> 5);

        /// <inheritdoc/>
        protected override int RamBank => (_control >> 3) & 3;

        /// <inheritdoc/>
        protected override int RamBankInIo => (_extended & AllowBank) != 0 ? RamBank : 0;

        /// <inheritdoc/>
        internal override bool IsUltimaxInVicHalf => _isNordic;

        /// <inheritdoc/>
        internal override void Reset()
        {
            _control = 0;
            _extended = 0;
            _extendedWritten = false;
            base.Reset();
        }

        /// <inheritdoc/>
        internal override bool CanFreeze => base.CanFreeze && (_extended & NoFreeze) == 0;

        /// <inheritdoc/>
        internal override void Freeze()
        {
            _control = 0;
            base.Freeze();
        }

        /// <inheritdoc/>
        internal override bool WriteIo(uint address, byte value)
        {
            if (IsOff)
            {
                return false;
            }
            if (address == Register0)
            {
                _control = value;
            }
            else if (address == Register1)
            {
                _control = (byte)((_control & ~BankBits) | (value & BankBits));
                if (!_extendedWritten)
                {
                    _extended = (byte)(value & WrittenOnceBits);
                    _extendedWritten = true;
                }
            }
            else
            {
                if (IsPage(address))
                {
                    WriteIoRam(address, value);
                }
                return false;
            }
            SetControl(_control);
            return true;
        }

        /// <inheritdoc/>
        internal override bool TryReadIo(uint address, bool peek, out byte value, out bool changed)
        {
            changed = false;
            value = 0;
            if (IsOff)
            {
                return false;
            }
            if (address == Register0 || address == Register1)
            {
                value = (byte)((_control & BankBits) | (_extended & (AllowBank | PageInIo1))
                    | (IsFreezeButtonDown ? ButtonDown : 0));
                return true;
            }
            if (!IsPage(address))
            {
                return false;
            }
            value = ReadIoMemory(address);
            return true;
        }

        /// <inheritdoc/>
        protected override bool TakesWritesOutsideUltimax() => _isNordic && !(Game && Exrom);

        private bool IsPage(uint address) => (address < Io2First) == ((_extended & PageInIo1) != 0);
    }
}
