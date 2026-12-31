//
// SPDX-License-Identifier: BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/mc68901.cpp
//   license:BSD-3-Clause, copyright-holders:Curt Coder, AJR
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

namespace RetroCore.Chips.Motorola.MFP.MC68901
{
    internal class Registers
    {
        #region Events

        /// <summary>
        /// Output pin state changed
        /// </summary>
        public event TimerOutput? OnTimerOutput;

        /// <summary>
        /// Trigger interrupt
        /// </summary>
        public event TakeInterrupt? OnTakeInterrupt;

        #endregion Events

        #region Internal registers
        /// <summary>
        /// GPIP
        /// General Purpose I/O register
        /// </summary>
        internal byte gpip { get; set; }

        /// <summary>
        /// AER
        /// Active Edge Register
        /// </summary>
        internal byte aer { get; set; }

        /// <summary>
        /// DDR
        /// Data Direction Register
        /// </summary>
        internal byte ddr { get; set; }

        /// <summary>
        /// IER
        /// Interrupt Enable Register
        /// </summary>
        internal InterruptVectorNumber ier { get; set; }

        /// <summary>
        /// Interrupt Enable A
        /// (Byte register for easy read/write)
        /// </summary>
        internal byte ierA
        {
            get => (byte)((ushort)ier >> 8);
            set => ier = (InterruptVectorNumber)((value << 8) | ((ushort)ier & 0xff));
        }

        /// <summary>
        /// Interrupt Enable B
        /// (Byte register for easy read/write)
        /// </summary>
        internal byte ierB
        {
            get => (byte)((ushort)ier & 0xff);
            set => ier = (InterruptVectorNumber)(((ushort)ier & 0xff00) | value);
        }

        /// <summary>
        /// Interrupt Pending Register
        /// </summary>
        internal InterruptVectorNumber ipr { get; set; }

        /// <summary>
        /// Interrupt Pending A
        /// (Byte register for easy read/write)
        /// </summary>
        internal byte iprA
        {
            get => (byte)((ushort)ipr >> 8);
            set => ipr = (InterruptVectorNumber)(((ushort)value << 8) | ((ushort)ipr & 0xff));
        }

        /// <summary>
        /// Interrupt Pending B
        /// (Byte register for easy read/write)
        /// </summary>
        internal byte iprB
        {
            get => (byte)((ushort)ipr & 0xff);
            set => ipr = (InterruptVectorNumber)(((ushort)ipr & 0xff00) | value);
        }

        /// <summary>
        /// Interrupt In-service Register
        /// </summary>
        internal InterruptVectorNumber isr { get; set; }

        /// <summary>
        /// Interrupt In-service A
        /// (Byte register for easy read/write)
        /// </summary>
        internal byte isrA
        {
            get => (byte)((ushort)isr >> 8);
            set => isr = (InterruptVectorNumber)(((ushort)value << 8) | ((ushort)isr & 0xff));
        }

        /// <summary>
        /// Interrupt In-service B
        /// (Byte register for easy read/write)
        /// </summary>
        internal byte isrB
        {
            get => (byte)((ushort)isr & 0xff);
            set => isr = (InterruptVectorNumber)(((ushort)isr & 0xff00) | (ushort)value);
        }


        /// <summary>
        /// Interrupt Mask Register
        /// </summary>
        internal InterruptVectorNumber imr { get; set; }


        /// <summary>
        /// Interrupt Mask A
        /// (Byte register for easy read/write)
        /// </summary>
        internal byte imrA
        {
            get => (byte)((ushort)imr >> 8);
            set => imr = (InterruptVectorNumber)(((ushort)value << 8) | ((ushort)imr & 0xff));
        }

        /// <summary>
        /// Interrupt Mask B
        /// (Byte register for easy read/write)
        /// </summary>
        internal byte imrB
        {
            get => (byte)((ushort)imr & 0xff);
            set => imr = (InterruptVectorNumber)(((ushort)imr & 0xff00) | value);
        }


        /// <summary>
        /// Vector Register
        /// </summary>
        internal byte vr { get; set; }




        /// <summary>
        /// GPIO input pins
        /// </summary>
        internal byte gpio_input { get; set; }

        /// <summary>
        /// GPIO output pins
        /// </summary>
        internal byte gpio_output { get; set; }
        #endregion Internal registers

        #region timer state

        /// <summary>
        /// Timer A
        /// </summary>
        internal MfpTimer timerA { get; private set; }

        /// <summary>
        /// Timer B
        /// </summary>
        internal MfpTimer timerB { get; private set; }

        /// <summary>
        /// Timer C
        /// </summary>
        internal MfpTimer timerC { get; private set; }

        /// <summary>
        /// Timer D
        /// </summary>
        internal MfpTimer timerD { get; private set; }


        MfpTimer[] timers = new MfpTimer[4];


        public Usart usart => _usart;

        Usart _usart = new Usart();

        public void Tick()
        {
            for (int i = 0; i < timers.Length; i++)
            {
                timers[i].Tick();
            }
        }

        // The timer clocks up to and including the next one on which a timer runs out; long.MaxValue
        // when none counts on this clock.
        internal long ClocksUntilTimeout()
        {
            long soonest = long.MaxValue;
            for (int i = 0; i < timers.Length; i++)
            {
                soonest = Math.Min(soonest, timers[i].ClocksUntilTimeout());
            }
            return soonest;
        }

        // Counts clocks on which no timer runs out: fewer than ClocksUntilTimeout.
        internal void SkipClocks(long clocks)
        {
            for (int i = 0; i < timers.Length; i++)
            {
                timers[i].SkipClocks(clocks);
            }
        }

        #endregion timer state


        #region CTOR and Clear
        public Registers()
        {
            timerA = new MfpTimer(MfpTimerName.A);
            timerB = new MfpTimer(MfpTimerName.B);
            timerC = new MfpTimer(MfpTimerName.C);
            timerD = new MfpTimer(MfpTimerName.D);

            timerA.OnTimerOutput += Timers_OnTimerOutput;
            timerB.OnTimerOutput += Timers_OnTimerOutput;
            timerC.OnTimerOutput += Timers_OnTimerOutput;
            timerD.OnTimerOutput += Timers_OnTimerOutput;

            timerA.OnTimerElapsed += Timer_OnTimerElapsed;
            timerB.OnTimerElapsed += Timer_OnTimerElapsed;
            timerC.OnTimerElapsed += Timer_OnTimerElapsed;
            timerD.OnTimerElapsed += Timer_OnTimerElapsed;

            timers[0] = timerA;
            timers[1] = timerB;
            timers[2] = timerC;
            timers[3] = timerD;

            Clear();
        }

        private void Timer_OnTimerElapsed(MfpTimerName name)
        {
            InterruptVectorNumber ivn = Mapper.INT_MASK_TIMER[(int)name];

            if (OnTakeInterrupt != null)
                OnTakeInterrupt(ivn);
        }

        public void Clear()
        {
            usart.Clear();

            ipr = imr = 0;

            for (int i = 0; i < timers.Length; i++)
            {
                timers[i].Clear();
            }

            gpip = 0;
            aer = 0;
            ddr = 0;
            ier = 0;
            ipr = 0;
            isr = 0;
            imr = 0;
            vr = 0;
            gpio_input = 0;
            gpio_output = 0xff;  // Outputs default high (per MAME reference)
        }

        private void Timers_OnTimerOutput(MfpTimerName name, bool state)
        {
            if (OnTimerOutput != null)
                OnTimerOutput(name, state);

        }
        #endregion CTOR and Clear
    }
}
