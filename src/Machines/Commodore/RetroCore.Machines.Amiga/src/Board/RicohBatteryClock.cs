//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Chips.MOS.Rtc.RP5C01A;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.Amiga.Board
{
    // The battery clock of the Amiga 4000. Fat Gary selects it in the lower half of the area only (amiga-internals,
    // components/battery-clock.md).
    // The place of the clock on the bus. The clock chip is a part of its own in the chip list, with its maker and part number.
    // No Commodore document for the boards with Fat Gary was found: the text rests on the code and on the note named above.
    [Chip(0,
        Name = "Battery clock port $DC0000 (Fat Gary)",
        Description = "The place on the bus of the battery clock of a board with Fat Gary: address lines A2 to A5 pick a register of the clock chip, on the low four bits of each odd byte.")]
    internal sealed class RicohBatteryClock : BatteryClock
    {
        public RicohBatteryClock()
            : base(0xDC7FFF)
        {
        }

        // The machine gives it its own time.
        public RP5C01A Chip { get; } = new RP5C01A(() => DateTime.Now, "Battery clock");

        public override IReadOnlyList<object> ChipsOnBoard => new object[] { Chip };

        protected override byte Read(int register) => Chip.Read(register);

        // The chip numbers its registers with the page in front; the low two bits of the mode register pick the page.
        protected override byte Peek(int register)
        {
            int page = Chip.PeekIndirectRegister(0, RP5C01A.RegMode) & 3;
            return Chip.PeekIndirectRegister(0, (page << 4) | (register & 0x0F));
        }

        protected override void Write(int register, byte value) => Chip.Write(register, value);
    }
}
