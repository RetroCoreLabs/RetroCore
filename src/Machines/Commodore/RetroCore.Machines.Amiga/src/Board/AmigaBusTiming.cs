//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Commodore.Agnus;
using RetroCore.Machines.Base.Scheduler;

namespace RetroCore.Machines.Amiga.Board
{
    // How long the processor waits for each address. Memory and registers behind Agnus need a memory
    // slot; the CIAs follow the slow E clock; the ROM never waits.
    internal sealed class AmigaBusTiming : IBusArbiter
    {
        // The E clock is a tenth of the 68000's clock. A CIA access waits for step 2 of the ten and
        // then takes ten clocks, with the data at the fourth. A normal access is four clocks with the
        // data at the second, so the data comes 2 later and the end 4 later still (not in the
        // Commodore manuals, which give only the E clock's rate). A 68020 board makes the same E clock, so
        // these are counted in 68000 clocks there too. (ASSUMPTION: the same steps; no source was found.)
        private const int EClocks = 10;
        private const int EStep = 2;
        private const int LateData = 2;
        private const int LateEnd = 4;
        private const int ClocksBeforeData = 2;

        // The ROM covers $000000-$1FFFFF after a reset.
        private const uint RomBanks = 0x20;

        private readonly DeviceScheduler _scheduler;
        private readonly AgnusBase _agnus;
        private readonly bool _is32Bits;
        private readonly bool _isFatGary;
        private readonly int _colorClock;

        // Processor clocks in a clock of the 68000.
        private readonly int _scale;
        private bool _ciaInStep;
        private int _owed;
        private bool _slotAsked;

        public AmigaBusTiming(DeviceScheduler scheduler, AgnusBase agnus, AmigaModel model)
        {
            _scheduler = scheduler;
            _agnus = agnus;
            _is32Bits = model.Has32DataLines;
            _isFatGary = model.BoardChip == AmigaBoardChip.FatGary;
            _colorClock = model.ClocksPerColorClock;
            _scale = _colorClock / 2;
        }

        // While the ROM covers the low addresses they do not go through Agnus.
        public bool RomAtZero { get; set; }

        // How many times 64 KB of chip memory there are from address 0, with its repeats.
        public uint ChipRamBanks { get; set; } = RomBanks;

        public void Reset()
        {
            _ciaInStep = false;
            _owed = 0;
            _slotAsked = false;
        }

        // The chip memory, the ROM and the memory of a card in the trapdoor ($200000-$9FFFFF) have 32 data lines on
        // the boards with a 68020; the registers and the CIAs have not.
        public bool Is32BitsWide(uint address)
        {
            uint bank = (address >> 16) & 0xFF;
            return _is32Bits && (bank < 0xA0 || bank >= 0xF8 || (bank >= 0xE0 && bank < 0xE8) || (bank >= 0xA8 && bank < 0xB8));
        }

        public int RequestBus(uint address, bool isWrite)
        {
            // The clocks a CIA access still takes after its data come before the next access.
            if (_owed > 0)
            {
                int wait = _owed;
                _owed = 0;
                return wait;
            }
            uint bank = (address >> 16) & 0xFF;
            if (bank < ChipRamBanks) return RomAtZero && bank < RomBanks ? 0 : WaitForSlot();
            if (_is32Bits)
            {
                if (bank == 0xBF) return WaitForCia();
                return bank == 0xDF || (_isFatGary && bank >= 0xC0 && bank < 0xD0) ? WaitForSlot() : 0;
            }
            if (bank >= 0xA0 && bank < 0xC0) return WaitForCia();
            if ((bank >= 0xC0 && bank < 0xD8) || bank == 0xDE || bank == 0xDF) return WaitForSlot();
            return 0;
        }

        // Agnus gives each slot away at the start of a colour clock, and the 68000 can have it at once.
        private int WaitForSlot()
        {
            if (_is32Bits) return WaitForSlotOf32Bits();
            if ((_scheduler.CurrentTick & 1) != 0) return 1;
            return _agnus.TryTakeSlot() ? 0 : 2;
        }

        // Between a 68020 and the chips' bus lies one more colour clock in each direction, so that at most
        // every second slot can be the processor's: about 7 MB in a second (not in the Commodore documents).
        private int WaitForSlotOf32Bits()
        {
            if (!_slotAsked)
            {
                _slotAsked = true;
                // The access was asked for one clock before now.
                long first = _scheduler.CurrentTick - 1 + _colorClock;
                return (int)(((first + _colorClock - 1) / _colorClock * _colorClock) - _scheduler.CurrentTick);
            }
            if (!_agnus.TryTakeSlot()) return _colorClock;
            _slotAsked = false;
            return 0;
        }

        private int WaitForCia()
        {
            if (_ciaInStep)
            {
                _ciaInStep = false;
                _owed = LateEnd * _scale;
                return 0;
            }
            _ciaInStep = true;
            int whole = EClocks * _scale;
            long step = (_scheduler.CurrentTick - (ClocksBeforeData * _scale) + whole) % whole;
            return (int)(((EStep * _scale) - step + whole) % whole) + (LateData * _scale);
        }
    }
}
