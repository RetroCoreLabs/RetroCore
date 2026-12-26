//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.MOS.CIA.MOS6526
{

    /// <summary>
    /// Interrupt state
    /// </summary>
    internal class m6526_int
    {

        public const byte M6526_PIP_IRQ = 0;
        public const byte M6526_PIP_READ_ICR = 8;

        internal byte imr;            /* interrupt mask */
        internal byte imr1;           /* one cycle delay for imr updates */
        internal byte icr;            /* interrupt control register */
        /* merged delay pipelines:
            1-cycle delay pipeline to request irq:  bits 0..7
            timer B bug: remember reads from ICR:   bits 8..15
        */
        internal uint pip;


        /// <summary>
        /// last state of flag bit, to detect edge
        /// </summary>
        internal bool flag;


        /// <summary>
        /// Ctor
        /// </summary>
        public m6526_int()
        {
            imr = 0;
            imr1 = 0;
            icr = 0;
            pip = 0;
            flag = false;
        }

        internal void pip_set(ushort offset, ushort pos)
        {
            int calc = (int)(offset + pos);
            pip |= (uint)1 << calc;
        }
        internal void pip_clr(ushort offset, ushort pos)
        {
            int calc = (int)(offset + pos);
            // Clear ONLY bit `calc`. NOTE the parentheses: `~(uint)1 << calc` would bind as
            // `(~1) << calc` and wrongly clear bits 0..calc; we want `~(1 << calc)`.
            pip &= ~((uint)1 << calc);
        }

        internal void pip_reset(short offset)
        {
            uint calc = (uint)(0xFF << offset);
            pip &= ~calc;
        }
        internal bool pip_test(short offset, ushort pos)
        {
            int v = offset + pos;
            int calc = ((int)(pip & (1 << v)));

            return (calc != 0);

        }

    }

}
