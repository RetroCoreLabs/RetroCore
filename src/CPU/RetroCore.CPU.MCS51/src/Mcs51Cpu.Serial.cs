//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.MCS51
{
    /// <summary>
    /// The serial port (pages 3-14 to 3-22).
    /// </summary>
    /// <remarks>
    /// <para>Transmit is modelled at frame level: the bits are not put on TXD/RXD (P3.0, P3.1),
    /// but TI is set at the machine cycle the manual gives and <see cref="SerialTransmitted"/> is
    /// raised with the byte and the ninth bit. Receive is modelled at pin level: the receiver
    /// samples RXD (the P3.0 pin, which the board drives through <see cref="SetPortInput"/>) at
    /// the times the manual gives.</para>
    ///
    /// <para>The baud clocks: mode 0 shifts one bit per machine cycle (1/12 of the oscillator).
    /// Mode 2 runs at 1/64 (SMOD = 0) or 1/32 (SMOD = 1) of the oscillator, which is a 16x clock
    /// of 3 or 6 ticks per machine cycle. Modes 1 and 3 take the timer 1 overflow rate divided
    /// by 32 (SMOD = 0) or 16 (SMOD = 1), which is a 16x clock of one tick every second overflow
    /// or every overflow (pages 3-15 and 3-16).</para>
    /// </remarks>
    public partial class Mcs51Cpu
    {
        /// <summary>
        /// A write to SBUF: load the transmitter and start a frame (pages 3-17, 3-19 and 3-20).
        /// </summary>
        /// <param name="value">
        /// The byte written.
        /// </param>
        /// <remarks>
        /// A write while a frame is still being sent starts a new frame; the manual does not say
        /// what the hardware does then (see Nuget/BUGS.md).
        /// </remarks>
        private void StartTransmit(byte value)
        {
            ref CpuStateMcs51 s = ref _regs.State;
            s.SbufTransmit = value;
            s.TxBusy = true;
            s.TxCount = 0;
        }

        /// <summary>
        /// One machine cycle of the serial port.
        /// </summary>
        /// <param name="s">
        /// The hot state.
        /// </param>
        /// <param name="timer1Overflow">
        /// True when timer 1 overflowed in this machine cycle.
        /// </param>
        /// <param name="rxd">
        /// The RXD pin (P3.0) as sampled in this machine cycle.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void StepSerialPort(ref CpuStateMcs51 s, bool timer1Overflow, bool rxd)
        {
            int mode = s.SCON >> 6;
            if (mode == 0)
            {
                StepSerialMode0(ref s, rxd);
                return;
            }

            // The divide-by-16 counter runs all the time, transmitting or not, because a frame
            // starts at its next rollover after the write to SBUF (page 3-19).
            int ticks;
            if (mode == 2)
            {
                ticks = (s.PCON & Mcs51Sfr.PconSMOD) != 0 ? 6 : 3;
            }
            else
            {
                ticks = 0;
                if (timer1Overflow)
                {
                    if ((s.PCON & Mcs51Sfr.PconSMOD) != 0)
                    {
                        ticks = 1;
                    }
                    else
                    {
                        s.SerialTimer1Half = !s.SerialTimer1Half;
                        if (!s.SerialTimer1Half) ticks = 1;
                    }
                }
            }

            for (int i = 0; i < ticks; i++) SerialTick(ref s, mode, rxd);
        }

        /// <summary>
        /// Mode 0, the shift register mode: one bit per machine cycle (page 3-17).
        /// </summary>
        /// <param name="s">
        /// The hot state.
        /// </param>
        /// <param name="rxd">
        /// The RXD pin (P3.0) as sampled in this machine cycle.
        /// </param>
        private void StepSerialMode0(ref CpuStateMcs51 s, bool rxd)
        {
            if (s.TxBusy)
            {
                // "deactivate SEND and set TI ... at S1P1 of the 10th machine cycle after 'write
                // to SBUF'." The write lands at the end of the instruction's last cycle, so the
                // 10th cycle is the 10th call here.
                s.TxCount++;
                if (s.TxCount >= 10)
                {
                    s.TxBusy = false;
                    s.SCON |= Mcs51Sfr.SconTI;
                    RaiseSerialTransmitted(s.SbufTransmit, false);
                }
            }

            if (!s.RxBusy)
            {
                // "Reception is initiated by the condition REN = 1 and RI = 0." The cycle after the
                // instruction that made the condition true is the first cycle of the reception.
                if ((s.SCON & (Mcs51Sfr.SconREN | Mcs51Sfr.SconRI)) != Mcs51Sfr.SconREN) return;
                s.RxBusy = true;
                s.RxBitIndex = 1;
                s.RxShift = 0;
                return;
            }

            // Cycle 1 loads the shift register and activates RECEIVE; cycles 2 to 9 each shift in
            // the value of P3.0 sampled at S5P2 of that cycle (data LSB first); at S1P1 of the
            // 10th cycle RECEIVE is cleared, SBUF loaded and RI set.
            s.RxBitIndex++;
            int index = s.RxBitIndex;
            if (index >= 2 && index <= 9)
            {
                if (rxd) s.RxShift |= (ushort)(1 << (index - 2));
            }
            else if (index >= 10)
            {
                s.RxBusy = false;
                s.SbufReceive = (byte)s.RxShift;
                s.SCON |= Mcs51Sfr.SconRI;
            }
        }

        /// <summary>
        /// One tick of the 16x clock in modes 1, 2 and 3: the transmitter's divide-by-16 counter
        /// and the receiver's bit detector (pages 3-19 to 3-22).
        /// </summary>
        /// <param name="s">
        /// The hot state.
        /// </param>
        /// <param name="mode">
        /// The serial mode, 1 to 3.
        /// </param>
        /// <param name="rxd">
        /// The RXD pin (P3.0).
        /// </param>
        private void SerialTick(ref CpuStateMcs51 s, int mode, bool rxd)
        {
            // ── Transmit: TI at the 10th (mode 1) or 11th (modes 2 and 3) divide-by-16 rollover
            // after the write to SBUF.
            s.TxDivide16 = (byte)((s.TxDivide16 + 1) & 0x0F);
            if (s.TxBusy && s.TxDivide16 == 0)
            {
                s.TxCount++;
                if (s.TxCount >= (mode == 1 ? 10 : 11))
                {
                    s.TxBusy = false;
                    s.SCON |= Mcs51Sfr.SconTI;
                    RaiseSerialTransmitted(s.SbufTransmit, mode != 1 && (s.SCON & Mcs51Sfr.SconTB8) != 0);
                }
            }

            // ── Receive.
            if (!s.RxBusy)
            {
                // "Reception is initiated by a detected 1-to-0 transition at RXD. ... When a
                // transition is detected, the divide-by-16 counter is immediately reset."
                bool start = (s.SCON & Mcs51Sfr.SconREN) != 0 && s.RxdSample && !rxd;
                s.RxdSample = rxd;
                if (!start) return;
                s.RxBusy = true;
                s.RxDivide16 = 0;
                s.RxBitIndex = 0;
                s.RxShift = 0;
                s.RxVotes = 0;
                return;
            }

            s.RxdSample = rxd;
            s.RxDivide16 = (byte)((s.RxDivide16 + 1) & 0x0F);
            int state = s.RxDivide16;

            // "At the 7th, 8th, and 9th counter states of each bit time, the bit detector samples
            // the value of RXD. The value accepted is the value that was seen in at least 2 of
            // the 3 samples."
            if (state >= 7 && state <= 9)
            {
                if (rxd) s.RxVotes |= (byte)(1 << (state - 7));
                if (state != 9) return;

                int votes = s.RxVotes;
                bool bit = votes == 3 || votes == 5 || votes == 6 || votes == 7;
                s.RxVotes = 0;
                int index = s.RxBitIndex;

                if (index == 0)
                {
                    // "If the value accepted during the first bit time is not 0, the receive
                    // circuits are reset and the unit goes back to looking for another 1-to-0
                    // transition."
                    if (bit) s.RxBusy = false;
                    return;
                }

                if (index <= 8)
                {
                    if (bit) s.RxShift |= (ushort)(1 << (index - 1));
                    return;
                }

                if (index == 9)
                {
                    // Bit time 9 is the stop bit in mode 1 and the ninth data bit in modes 2 and 3.
                    // It is the final shift: load SBUF and RB8 and set RI only if RI = 0 and either
                    // SM2 = 0 or this bit is 1 (pages 3-20 and 3-22). The time of the final shift
                    // inside the bit is taken as the vote (see Nuget/BUGS.md).
                    byte scon = s.SCON;
                    if ((scon & Mcs51Sfr.SconRI) == 0 && ((scon & Mcs51Sfr.SconSM2) == 0 || bit))
                    {
                        s.SbufReceive = (byte)s.RxShift;
                        scon = bit ? (byte)(scon | Mcs51Sfr.SconRB8) : (byte)(scon & ~Mcs51Sfr.SconRB8);
                        s.SCON = (byte)(scon | Mcs51Sfr.SconRI);
                    }

                    // Mode 1: "At this time ... the unit goes back to looking for a 1-to-0
                    // transition". Modes 2 and 3: "One bit time later" (the stop bit).
                    if (mode == 1) s.RxBusy = false;
                    return;
                }

                // Bit time 10 of modes 2 and 3: the stop bit is not looked at.
                s.RxBusy = false;
                return;
            }

            if (state == 0) s.RxBitIndex++;
        }

        /// <summary>
        /// Raise <see cref="SerialTransmitted"/>.
        /// </summary>
        /// <param name="data">
        /// The 8 data bits sent.
        /// </param>
        /// <param name="ninthBit">
        /// The ninth data bit (TB8) in modes 2 and 3; false in modes 0 and 1.
        /// </param>
        private void RaiseSerialTransmitted(byte data, bool ninthBit)
        {
            Mcs51SerialTransmitHandler? handler = SerialTransmitted;
            if (handler != null) handler(data, ninthBit);
        }
    }
}
