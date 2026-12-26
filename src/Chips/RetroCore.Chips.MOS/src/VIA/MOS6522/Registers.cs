//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.VIA.MOS6522
{
    internal class Registers
    {
        internal byte IRA { get; set; }
        internal byte ORA { get; set; }
        internal byte IRB { get; set; }
        internal byte ORB { get; set; }
        internal byte DDRB { get; set; }
        internal byte DDRA { get; set; }
        internal byte T1CL { get; set; }
        internal byte T1CH { get; set; }
        internal byte T1LL { get; set; }
        internal byte T1LH { get; set; }
        internal byte T2CL { get; set; }
        internal byte T2CH { get; set; }

        /// <summary>
        /// Auxiliary Control Register Format and Operation
        /// </summary>
        internal ACRFlags ACR { get; set; }

        /// <summary>
        /// Peripheral Control Register
        /// </summary>
        internal byte PCR { get; set; }

        /// <summary>
        /// Interrupt Flag Register
        /// </summary>
        internal IrqFlags IFR { get; set; }

        /// <summary>
        /// Interrupt Enable Register
        /// </summary>
        internal IrqFlags IER { get; set; }


        // Runtime

        internal bool irq_status { get; set; } = false;

        // CA2/CB2 handshake output state (active high)
        internal bool CA2State { get; set; } = true;
        internal bool CB2State { get; set; } = true;

        // External pin states for edge detection (Signal API)
        internal bool CA1Pin { get; set; }
        internal bool CA2Pin { get; set; }
        internal bool CB1Pin { get; set; }
        internal bool CB2Pin { get; set; }

        // Input latches (captured on CA1/CB1 active edge when ACR bit 0/1 set)
        internal byte LatchA { get; set; }
        internal byte LatchB { get; set; }

        // Host-driven Port A / Port B input pin levels (replaces legacy IOPorts).
        internal byte PortAInput { get; set; }
        internal byte PortBInput { get; set; }

        // PB7 Timer 1 output (ACR bit 7)
        internal bool PB7State { get; set; } = true;
        internal bool PB7Output { get; set; }

        public Registers()
        {
            Clear();
        }

        /// <summary>
        /// Reset per Rockwell spec: clears ports, DDR, ACR, PCR, IFR, IER.
        /// Timer counters/latches and shift register are preserved.
        /// </summary>
        public void Clear()
        {
            IRB = 0;
            ORB = 0;
            IRA = 0;
            ORA = 0;
            DDRB = 0;
            DDRA = 0;
            // Timer counters/latches preserved per Rockwell spec
            ACR = 0;
            PCR = 0;
            IFR = 0;
            IER = 0;
            CA2State = true;
            CB2State = true;
            CA1Pin = false;
            CA2Pin = false;
            CB1Pin = false;
            CB2Pin = false;
            LatchA = 0;
            LatchB = 0;
            PB7State = true;
            PB7Output = false;
        }
    }
}
