//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.CIA.MOS6526
{

    /// <summary>
    /// 6526 State
    /// </summary>
    internal class State
    {
        internal Port pa;
        internal Port pb;
        internal CiaTimer ta;
        internal CiaTimer tb;
        internal CiaInterrupt intr;
        internal TimeOfDay tod;
        internal CiaEventCounter events;   // 8520 only, in place of tod
        internal Serial serial;

        public State()
        {

            pa = new(this, PortType.PORT_A);
            pb = new(this, PortType.PORT_B);
            ta = new();
            tb = new();
            intr = new();
            tod = new(intr);
            events = new(intr);
            serial = new(intr);

        }
    }
}
