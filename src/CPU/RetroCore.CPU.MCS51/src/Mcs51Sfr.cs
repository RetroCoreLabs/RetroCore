//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.MCS51
{
    /// <summary>
    /// Special function register addresses and the bits inside them.
    /// </summary>
    /// <remarks>
    /// Source: MCS-51 User's Manual 272383-002, page 2-10 (SFR memory map), page 2-9
    /// (Table 2, contents after reset), pages 2-11 to 2-13 (PSW, PCON, IE, IP bit layouts) and
    /// page 3-11 (TCON). Only the SFRs at addresses that end in 0h or 8h are bit-addressable
    /// (page 1-9).
    /// </remarks>
    public static class Mcs51Sfr
    {
        /// <summary>
        /// Port 0 latch.
        /// </summary>
        public const byte P0 = 0x80;

        /// <summary>
        /// Stack pointer.
        /// </summary>
        public const byte SP = 0x81;

        /// <summary>
        /// Data pointer low byte.
        /// </summary>
        public const byte DPL = 0x82;

        /// <summary>
        /// Data pointer high byte.
        /// </summary>
        public const byte DPH = 0x83;

        /// <summary>
        /// Power control.
        /// </summary>
        public const byte PCON = 0x87;

        /// <summary>
        /// Timer/counter control.
        /// </summary>
        public const byte TCON = 0x88;

        /// <summary>
        /// Timer/counter mode.
        /// </summary>
        public const byte TMOD = 0x89;

        /// <summary>
        /// Timer 0 low byte.
        /// </summary>
        public const byte TL0 = 0x8A;

        /// <summary>
        /// Timer 1 low byte.
        /// </summary>
        public const byte TL1 = 0x8B;

        /// <summary>
        /// Timer 0 high byte.
        /// </summary>
        public const byte TH0 = 0x8C;

        /// <summary>
        /// Timer 1 high byte.
        /// </summary>
        public const byte TH1 = 0x8D;

        /// <summary>
        /// Port 1 latch.
        /// </summary>
        public const byte P1 = 0x90;

        /// <summary>
        /// Serial port control.
        /// </summary>
        public const byte SCON = 0x98;

        /// <summary>
        /// Serial port buffer (receive on read, transmit on write).
        /// </summary>
        public const byte SBUF = 0x99;

        /// <summary>
        /// Port 2 latch.
        /// </summary>
        public const byte P2 = 0xA0;

        /// <summary>
        /// Interrupt enable.
        /// </summary>
        public const byte IE = 0xA8;

        /// <summary>
        /// Port 3 latch.
        /// </summary>
        public const byte P3 = 0xB0;

        /// <summary>
        /// Interrupt priority.
        /// </summary>
        public const byte IP = 0xB8;

        /// <summary>
        /// Timer 2 control (8052 family only).
        /// </summary>
        public const byte T2CON = 0xC8;

        /// <summary>
        /// Timer 2 capture/reload low byte (8052 family only).
        /// </summary>
        public const byte RCAP2L = 0xCA;

        /// <summary>
        /// Timer 2 capture/reload high byte (8052 family only).
        /// </summary>
        public const byte RCAP2H = 0xCB;

        /// <summary>
        /// Timer 2 low byte (8052 family only).
        /// </summary>
        public const byte TL2 = 0xCC;

        /// <summary>
        /// Timer 2 high byte (8052 family only).
        /// </summary>
        public const byte TH2 = 0xCD;

        /// <summary>
        /// Program status word.
        /// </summary>
        public const byte PSW = 0xD0;

        /// <summary>
        /// Accumulator.
        /// </summary>
        public const byte ACC = 0xE0;

        /// <summary>
        /// B register.
        /// </summary>
        public const byte B = 0xF0;

        // ── PSW bits (page 2-11) ─────────────────────────────────────────────

        /// <summary>
        /// PSW.7 carry.
        /// </summary>
        public const byte PswCY = 0x80;

        /// <summary>
        /// PSW.6 auxiliary carry (carry out of bit 3).
        /// </summary>
        public const byte PswAC = 0x40;

        /// <summary>
        /// PSW.5 general purpose flag 0.
        /// </summary>
        public const byte PswF0 = 0x20;

        /// <summary>
        /// PSW.4 and PSW.3 register bank select (RS1, RS0).
        /// </summary>
        public const byte PswRS = 0x18;

        /// <summary>
        /// PSW.2 overflow.
        /// </summary>
        public const byte PswOV = 0x04;

        /// <summary>
        /// PSW.1 user definable flag.
        /// </summary>
        public const byte PswF1 = 0x02;

        /// <summary>
        /// PSW.0 parity of the accumulator (set by hardware).
        /// </summary>
        public const byte PswP = 0x01;

        // ── TCON bits (page 3-11, Figure 8) ──────────────────────────────────

        /// <summary>
        /// TCON.7 timer 1 overflow flag.
        /// </summary>
        public const byte TconTF1 = 0x80;

        /// <summary>
        /// TCON.6 timer 1 run control.
        /// </summary>
        public const byte TconTR1 = 0x40;

        /// <summary>
        /// TCON.5 timer 0 overflow flag.
        /// </summary>
        public const byte TconTF0 = 0x20;

        /// <summary>
        /// TCON.4 timer 0 run control.
        /// </summary>
        public const byte TconTR0 = 0x10;

        /// <summary>
        /// TCON.3 external interrupt 1 flag.
        /// </summary>
        public const byte TconIE1 = 0x08;

        /// <summary>
        /// TCON.2 external interrupt 1 type: 1 falling edge, 0 low level.
        /// </summary>
        public const byte TconIT1 = 0x04;

        /// <summary>
        /// TCON.1 external interrupt 0 flag.
        /// </summary>
        public const byte TconIE0 = 0x02;

        /// <summary>
        /// TCON.0 external interrupt 0 type: 1 falling edge, 0 low level.
        /// </summary>
        public const byte TconIT0 = 0x01;

        // ── SCON bits (page 2-19) ────────────────────────────────────────────

        /// <summary>
        /// SCON.7 serial mode bit 0 (SM0).
        /// </summary>
        public const byte SconSM0 = 0x80;

        /// <summary>
        /// SCON.6 serial mode bit 1 (SM1).
        /// </summary>
        public const byte SconSM1 = 0x40;

        /// <summary>
        /// SCON.5 multiprocessor communication enable.
        /// </summary>
        public const byte SconSM2 = 0x20;

        /// <summary>
        /// SCON.4 receive enable.
        /// </summary>
        public const byte SconREN = 0x10;

        /// <summary>
        /// SCON.3 ninth data bit to transmit in modes 2 and 3.
        /// </summary>
        public const byte SconTB8 = 0x08;

        /// <summary>
        /// SCON.2 ninth data bit received in modes 2 and 3; the stop bit in mode 1.
        /// </summary>
        public const byte SconRB8 = 0x04;

        /// <summary>
        /// SCON.1 transmit interrupt flag.
        /// </summary>
        public const byte SconTI = 0x02;

        /// <summary>
        /// SCON.0 receive interrupt flag.
        /// </summary>
        public const byte SconRI = 0x01;

        // ── IE bits (page 2-12) ──────────────────────────────────────────────

        /// <summary>
        /// IE.7 enable all.
        /// </summary>
        public const byte IeEA = 0x80;

        /// <summary>
        /// IE.5 timer 2 interrupt enable (8052 family only).
        /// </summary>
        public const byte IeET2 = 0x20;

        /// <summary>
        /// IE.4 serial port interrupt enable.
        /// </summary>
        public const byte IeES = 0x10;

        /// <summary>
        /// IE.3 timer 1 interrupt enable.
        /// </summary>
        public const byte IeET1 = 0x08;

        /// <summary>
        /// IE.2 external interrupt 1 enable.
        /// </summary>
        public const byte IeEX1 = 0x04;

        /// <summary>
        /// IE.1 timer 0 interrupt enable.
        /// </summary>
        public const byte IeET0 = 0x02;

        /// <summary>
        /// IE.0 external interrupt 0 enable.
        /// </summary>
        public const byte IeEX0 = 0x01;

        // ── PCON bits (page 3-28, Figure 28) ─────────────────────────────────

        /// <summary>
        /// PCON.7 double baud rate.
        /// </summary>
        public const byte PconSMOD = 0x80;

        /// <summary>
        /// PCON.1 power down (CHMOS parts only).
        /// </summary>
        public const byte PconPD = 0x02;

        /// <summary>
        /// PCON.0 idle (CHMOS parts only).
        /// </summary>
        public const byte PconIDL = 0x01;
    }
}
