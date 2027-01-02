//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Chips.MOS.Rtc.RTC72421;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.Amiga.Board
{
    // The battery clock of the A501 memory card: an OKI MSM6242B, whose registers are those of the RTC-72421. The year counts
    // from 1900, so that its tens digit goes past 9 (not in the Commodore manuals).
    // The place of the clock on the bus. The clock chip is a part of its own in the chip list, with its maker and part number.
    [Chip(0,
        Name = "Battery clock port $DC0000 (A501)",
        Description = "The place on the bus of the battery clock of the A501 memory card: address lines A2 to A5 pick a register of the clock chip, on the low four bits of each odd byte.")]
    internal sealed class OkiBatteryClock : BatteryClock
    {
        public OkiBatteryClock()
            : base(0xDCFFFF)
        {
        }

        public RTC72421 Chip { get; } = new RTC72421(null, "Battery clock") { YearFrom1900 = true };

        public override IReadOnlyList<object> ChipsOnBoard => new object[] { Chip };

        protected override byte Read(int register) => Chip.Read(register);

        protected override byte Peek(int register) => Chip.PeekIndirectRegister(0, register & 0x0F);

        protected override void Write(int register, byte value) => Chip.Write(register, value);
    }
}
