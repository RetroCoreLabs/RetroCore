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

        /// <summary>
        /// The state at power-on: everything at its starting value, also what a reset keeps. The data sheet gives no
        /// values for power-on; the timer data registers, the counters and the data register of the serial port start at 0.
        /// </summary>
        public void Clear()
        {
            usart.Clear();

            for (int i = 0; i < timers.Length; i++)
            {
                timers[i].Clear();
            }

            ClearOwnRegisters();
        }

        /// <summary>
        /// The RESET pin. "All internal MFP registers are cleared except for the timer data registers (TADR, TBDR, TCDR,
        /// and TDDR), the USART data register (UDR), the transmitter status register (TSR) and the interrupt vector
        /// register. All timers are stopped and the USART receiver and transmitter are disabled." (MC68901 data sheet,
        /// Motorola, January 1984, section 2.2.3, page 2-8.) The same section: "the timer outputs are driven low".
        /// </summary>
        /// <remarks>
        /// The outputs TAO, TBO, TCO and TDO go low last, when every register has its reset value, because each
        /// output that was high raises <see cref="OnTimerOutput"/> and a listener may read the chip from there.
        /// </remarks>
        public void Reset()
        {
            usart.Reset();

            for (int i = 0; i < timers.Length; i++)
            {
                timers[i].Reset();
            }

            ClearOwnRegisters();

            for (int i = 0; i < timers.Length; i++)
            {
                timers[i].DriveOutputLowAtReset();
            }
        }

        // The registers that power-on and the RESET pin set alike.
        private void ClearOwnRegisters()
        {
            gpip = 0;
            aer = 0;
            ddr = 0;
            ier = 0;
            ipr = 0;
            isr = 0;
            imr = 0;
            // The data sheet gives two values for the vector register after a reset. Figure 3-2 (page 3-2) lists
            // "Reset" as a way V7-V4 and S are cleared and says the unused bits 2 to 0 "are read as zero": $00.
            // Section 2.2.3 (page 2-8) says "The interrupt vector register is initialized to a $0F", which would set S
            // and the three bits that read as zero. Both agree on V7-V4 = 0. The value of the figure is used, because
            // it is the one given bit by bit; which of the two a real chip has is not known from the data sheet.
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
