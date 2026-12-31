//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Chips.MOS.Rtc.RP5C01A;

namespace RetroCore.Machines.Amiga.Board
{
    // The battery clock of the Amiga 4000. Fat Gary selects it in the lower half of the area only (amiga-internals,
    // components/battery-clock.md).
    internal sealed class RicohBatteryClock : BatteryClock
    {
        public RicohBatteryClock()
            : base(0xDC7FFF)
        {
        }

        // The machine gives it its own time.
        public RP5C01A Chip { get; } = new RP5C01A(() => DateTime.Now, "Battery clock");

        protected override byte Read(int register) => Chip.Read(register);

        protected override void Write(int register, byte value) => Chip.Write(register, value);
    }
}
