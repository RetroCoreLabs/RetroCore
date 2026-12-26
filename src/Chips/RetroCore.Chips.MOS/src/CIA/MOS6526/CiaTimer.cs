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
    /// Timer state
    /// </summary>
    internal class m6526_timer
    {
        public const byte PIP_TIMER_COUNT = 0;
        public const byte PIP_TIMER_ONESHOT = 8;
        public const byte PIP_TIMER_LOAD = 16;

        internal ushort latch;     /* 16-bit initial value latch */
        internal ushort counter;   /* 16-bit counter */
        internal byte cr;         /* control register */
        internal bool t_bit;         /* toggles between true and false when counter underflows */
        internal bool t_out;         /* true for 1 cycle when counter underflow */
        /* merged delay-pipelines:
            2-cycle 'counter active':   bits 0..7
            1-cycle 'oneshot active':   bits 8..15
            1-cycle 'force load':       bits 16..24
        */
        internal uint pip;


        /// <summary>
        /// Ctor
        /// </summary>
        public m6526_timer()
        {
            latch = 0xFFFF;
            counter = 0;
            cr = 0;
            t_bit = false;
            t_out = false;
            pip = 0;
        }

        bool BitSet(byte bit, byte register)
        {

            return ((register & (1 << bit)) != 0);
        }

        bool BitClear(byte bit, byte register)
        {

            return ((register & (1 << bit)) == 0);
        }


        internal bool TIMER_STARTED(byte register)
        {
            return BitSet(0, register);
        }

        internal bool PBON(byte register)
        {
            return BitSet(1, register);

        }

        internal bool OUTMODE_TOGGLE(byte register)
        {
            return BitSet(2, register);

        }
        internal bool RUNMODE_ONESHOT(byte register)
        {
            return BitSet(3, register);

        }
        internal bool FORCE_LOAD(byte register)
        {
            return BitSet(4, register);

        }


        #region Specific for TimerA
        internal bool TA_INMODE_PHI2(byte register)
        {
            return BitClear(5, register);

        }
        internal bool TA_SPMODE_OUTPUT(byte register)
        {
            return BitSet(6, register);

        }

        internal bool TA_TODIN_50HZ(byte register)
        {
            return BitSet(7, register);

        }
        #endregion Specific for TimerA

        #region Specific for TimerB


        internal bool TB_INMODE_PHI2(byte register)
        {
            // #define M6526_TB_INMODE_PHI2(crb)   (0==((crb)&((1<<6)|(1<<5))))
            var b = register & ((1 << 6) | (1 << 5));
            return (b == 0);
        }


        internal bool TB_INMODE_CNT(byte register)
        {
            // #define M6526_TB_INMODE_CNT(crb)    ((1<<5)==((crb)&((1<<6)|(1<<5))))
            var a = (1 << 5);
            var b = register & ((1 << 6) | (1 << 5));
            return (a == b);
        }

        internal bool TB_INMODE_TA(byte register)
        {
            // #define M6526_TB_INMODE_TA(crb)     ((1<<6)==((crb)&((1<<6)|(1<<5))))
            var a = (1 << 6);
            var b = register & ((1 << 6) | (1 << 5));
            return (a == b);
        }


        internal bool TB_INMODE_TACNT(byte register)
        {
            // #define M6526_TB_INMODE_TACNT(crb)  (((1<<6)|(1<<5))==((crb)&((1<<6)|(1<<5))))
            var a = (1 << 6) | (1 << 5);
            var b = register & ((1 << 6) | (1 << 5));
            return (a == b);
        }


        internal bool TB_ALARM_ALARM(byte register)
        {
            // #define M6526_TB_ALARM_ALARM(crb)   (0!=((crb)&(1<<7)))
            var b = register & (1 << 7);
            return (b != 0);
        }
        #endregion Specific for TimerB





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
        internal bool pip_test(ushort offset, ushort pos)
        {
            int v = offset + pos;
            int calc = ((int)(pip & (1 << v)));

            return (calc != 0);

        }


        /*--- timer implementation ---*/

        /* generic timer tick, doesn't handle counter pipeline input
           (since this is different for timer A and B)
           check here for the details: https://ist.uwaterloo.ca/~schepers/MJK/cia6526.html
        */
        internal void _m6526_tick_timer()
        {

            /* decrement counter? */
            if (pip_test(PIP_TIMER_COUNT, 0))
            {
                counter--;
            }

            /* timer undeflow? */
            t_out = (0 == counter) && pip_test(PIP_TIMER_COUNT, 1);
            if (t_out)
            {
                t_bit = !t_bit;
                /* reset started flag if in one-shot mode */
                if (RUNMODE_ONESHOT(cr) || pip_test(PIP_TIMER_ONESHOT, 0))
                {
                    byte calc = (1 << 0);
                    cr &= (byte)~calc;
                }

                pip_set(PIP_TIMER_LOAD, 0);
            }

            /* reload counter from latch? */
            if (pip_test(PIP_TIMER_LOAD, 0))
            {
                counter = latch;
                pip_clr(PIP_TIMER_COUNT, 1);
            }
        }


        internal void _m6526_write_cr(byte data)
        {

            // Calculate if TIMER_STARTED bit (bit 0) is set in the "data"
            var data_started = (data & 0x01) != 0;

            /* if the start bit goes from 0 to 1, set the current toggle-bit-state to 1 */
            if (!TIMER_STARTED(cr) && data_started)
            {
                t_bit = true;
            }
            cr = data;
        }


    }

}
