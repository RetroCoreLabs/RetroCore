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
    // slot; the CIAs follow the 68000's slow E clock; the ROM never waits.
    internal sealed class AmigaBusTiming : IBusArbiter
    {
        // The E clock is a tenth of the processor clock. A CIA access waits for step 2 of the ten and
        // then takes ten clocks, with the data at the fourth. A normal access is four clocks with the
        // data at the second, so the data comes 2 later and the end 4 later still (not in the
        // Commodore manuals, which give only the E clock's rate).
        private const int EClocks = 10;
        private const int EStep = 2;
        private const int LateData = 2;
        private const int LateEnd = 4;
        private const int ClocksBeforeData = 2;

        private readonly DeviceScheduler _scheduler;
        private readonly Agnus8371 _agnus;
        private bool _ciaInStep;
        private int _owed;

        public AmigaBusTiming(DeviceScheduler scheduler, Agnus8371 agnus)
        {
            _scheduler = scheduler;
            _agnus = agnus;
        }

        // While the ROM covers the low addresses they do not go through Agnus.
        public bool RomAtZero { get; set; }

        public void Reset()
        {
            _ciaInStep = false;
            _owed = 0;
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
            if (bank < 0x20) return RomAtZero ? 0 : WaitForSlot();
            if (bank >= 0xA0 && bank < 0xC0) return WaitForCia();
            if ((bank >= 0xC0 && bank < 0xD8) || bank == 0xDE || bank == 0xDF) return WaitForSlot();
            return 0;
        }

        // A colour clock is two processor clocks; Agnus gives each slot away on the even ones.
        private int WaitForSlot()
        {
            if ((_scheduler.CurrentTick & 1) != 0) return 1;
            return _agnus.TryTakeSlot() ? 0 : 2;
        }

        private int WaitForCia()
        {
            if (_ciaInStep)
            {
                _ciaInStep = false;
                _owed = LateEnd;
                return 0;
            }
            _ciaInStep = true;
            long step = (_scheduler.CurrentTick - ClocksBeforeData + EClocks) % EClocks;
            return (int)((EStep - step + EClocks) % EClocks) + LateData;
        }
    }
}
