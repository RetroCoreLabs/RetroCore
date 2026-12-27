//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

// Implementation of the CIA Serial Shift register.
//
// Originally a "fake" that only generated the SP interrupt after the correct
// number of cycles so the C128 Kernal fast-serial turnaround loop at $E5BC
// would continue. It is now a full bidirectional shift register driving the SP
// (data) and CNT (clock) pins, which is what the C128 + 1571/1581 burst-mode
// fast serial transfer needs.
//
// Datasheet behaviour (MOS 6526, register $0C SDR, controlled by CRA bit 6):
//  - CRA bit 6 = 1 (output): a byte written to SDR is shifted out MSB-first on
//    SP. Timer A is the bit-rate source; the chip must see two Timer A
//    underflows per bit, and drives CNT as the output clock. The SP interrupt
//    (ICR bit 3) is raised as the last bit begins, so the next byte can be
//    written in time to follow without a gap.
//  - CRA bit 6 = 0 (input): bits are clocked in on positive CNT edges, sampling
//    the SP pin, MSB-first. After eight bits the assembled byte is latched into
//    SDR and the SP interrupt is raised.
//
// The delays between those steps (two clocks from a write to the shift register,
// two from an underflow to CNT, two from the last bit to the interrupt) and what
// a change of direction in mid-byte does are not in the datasheet. Other
// implementations agree on them, and the shiftregister programs of the C64 test
// collection check them.
namespace RetroCore.Chips.MOS.CIA.MOS6526
{

    /// <summary>
    /// The C128 uses the CIA #1 Serial data register for fast serial bus communication
    /// </summary>
    internal class Serial
    {
        // SDR register: on read it returns the last byte shifted in; on write it
        // holds the byte queued for transmission.
        byte sdr;

        // Internal shift register, distinct from the SDR latch. Bit 8 is on the SP pin.
        int shiftReg;

        // Output state. Two half bits per bit: odd counts have CNT low.
        int halfBitsLeft;         // half bits still to send, 0 = nothing being sent
        byte byteOut;             // the byte whose last bit is on the pin
        bool lastBitOut;          // its last bit is being sent
        bool byteWaiting;         // a second byte was written while one is being sent
        bool cntOut;              // current CNT output level (serial output clock)
        bool spOut;               // current SP output level (serial output data)

        // Things on their way: one bit for each clock still to wait, shifted down every clock,
        // bit 0 is due now.
        int loadWait;             // the written byte goes to the shift register
        int toggleWait;           // CNT changes level
        int skipWait;             // an underflow that came too soon after the last one to be seen
        int irqWait;              // the SP interrupt
        int cntHistory;           // CNT on the last four clocks, newest in bit 0
        bool finishForced;        // the direction was changed while CNT was still settling

        readonly CiaInterrupt interrupts;

        // Input state.
        int bitsInCount;          // bits accumulated on the input shift path
        bool cntInPrev;           // last sampled CNT input level (for positive-edge detection)
        bool spIn;                // current SP input level

        bool serialDirectionWrite; // CRA bit 6: false = input (read), true = output (write)

        // Pin outputs forwarded out of the chip. Named delegates, no EventArgs.
        public event CiaLineOutput? OnCntOutput;
        public event CiaLineOutput? OnSpOutput;
        // CRA bit 6 changed: true = output. Not raised by a reset.
        public event CiaLineOutput? OnDirectionChanged;
        public event CiaSerialByteSent? OnByteSent;
        public event CiaSerialByteReceived? OnByteReceived;
        // Diagnostic: per-bit shift-in (the SP level sampled at a CNT rising edge). Null/zero-cost.
        public event CiaLineOutput? OnBitReceived;

        /// <summary>Creates the serial part.</summary>
        /// <param name="interrupts">Where the SP interrupt goes.</param>
        public Serial(CiaInterrupt interrupts)
        {
            this.interrupts = interrupts;
            Reset();
        }


        internal void Reset()
        {
            sdr = 0;
            shiftReg = 0;
            halfBitsLeft = 0;
            lastBitOut = false;
            byteWaiting = false;
            loadWait = 0;
            toggleWait = 0;
            skipWait = 0;
            irqWait = 0;
            cntHistory = 0xF;
            finishForced = false;
            cntOut = true;   // CNT idles high
            spOut = true;    // SP idles high
            bitsInCount = 0;
            cntInPrev = true;
            spIn = true;
            serialDirectionWrite = false;
        }

        /// <summary>
        ///  SDR - Serial shift register
        /// </summary>
        /// <returns>The most recently received serial byte.</returns>
        internal byte ReadSDR()
        {
            // Reading the SDR returns the most recently received byte (the value
            // assembled by the input shift path). The "fake" implementation used
            // to return 0x00; a real chip returns the latched receive byte.
            return sdr;
        }

        internal void WriteSDR(byte data)
        {
            sdr = data;

            // When the line is set to be an output, data written to this register will be transferred into the internal shift register and
            // then sent out a bit at a time over the SP line. Timer A determines the rate at which bits will be sent. The transmission will
            // begin immediately if timer A is running; otherwise, it begins when the timer is started. Bits will be written on the serial line
            // at one-half the countdown rate of timer A. That is, timer A must underflow twice for each bit sent. This clock signal appears
            // as output on the CNT line.After all eight bits are sent, an interrupt will be indicated in bit 3 of the CIA interrupt register
            // (56333/$DC0D) to indicate that another byte can be sent.
            //
            // Boot of C128 will loop hard on $E5BC - https://klasek.at/c64/c128-rom-listing.html
            // Waiting for bit 3 to be set in $DC0D (https://www.c64-wiki.de/aay64/#DC0D)
            //
            // Page 477 in "Mapping the 128.pdf"

            // See also https://www.c64-wiki.de/aay64/#DC00

            // A second byte written while one is being sent follows it.
            if (serialDirectionWrite)
            {
                loadWait |= 2;
            }
        }


        /// <summary>
        /// Update serial shift direction
        /// </summary>
        /// <param name="timerA_ControlRegister"></param>
        /// https://www.c64-wiki.com/wiki/CIA
        internal void SetSerialShiftDirection(byte timerA_ControlRegister)
        {
            /*
                Bit 5: 0 = Timer counts system cycles, 1 = Timer counts positive slope at CNT - pin
                Bit 6: Direction of the serial shift register, 0 = SP - pin is input(read), 1 = SP - pin is output(write)
                Bit 7: Real Time Clock, 0 = 60 Hz, 1 = 50 Hz
            */

            bool newDirectionWrite = (timerA_ControlRegister & 0x40) != 0; //Bit 6: Direction of the serial shift register, 0 = SP - pin is input(read), 1 = SP - pin is output(write)

            if (newDirectionWrite == serialDirectionWrite)
            {
                return;
            }

            // Changing direction in the middle of a byte raises the interrupt as if it had been sent.
            if ((halfBitsLeft > 1 && halfBitsLeft < 15) || (halfBitsLeft == 15 && (cntHistory & 4) == 0))
            {
                irqWait |= 4;
            }
            if (!newDirectionWrite)
            {
                // CNT that is about to change, or has just changed, raises it at the next change of
                // direction.
                finishForced = (cntHistory & 6) != 6 || (halfBitsLeft != 2 && toggleWait == 1);
            }
            else if (finishForced)
            {
                irqWait |= 4;
                finishForced = false;
            }

            // The transfer under way is given up.
            halfBitsLeft = 0;
            lastBitOut = false;
            byteWaiting = false;
            bitsInCount = 0;
            toggleWait = 0;
            skipWait = 0;
            serialDirectionWrite = newDirectionWrite;
            if (!cntOut)
            {
                cntOut = true;
                OnCntOutput?.Invoke(true);
            }
            OnDirectionChanged?.Invoke(newDirectionWrite);
        }


        /// <summary>
        /// Called by Timer A on every underflow. In serial-output mode the shift
        /// register advances one half-bit per underflow (two underflows per bit),
        /// driving CNT as the output clock and SP as the output data.
        /// </summary>
        internal void OnTimerAUnderflow()
        {
            if (!serialDirectionWrite || (halfBitsLeft == 0 && !byteWaiting))
            {
                // Input mode, where CNT edges drive the shifting, or nothing to send.
                return;
            }
            if (((toggleWait | skipWait) & 1) != 0)
            {
                skipWait |= 2;
            }
            else
            {
                toggleWait |= 2;
            }
        }


        /// <summary>
        /// True when nothing is on its way, so a clock changes nothing.
        /// </summary>
        internal bool IsIdle => (loadWait | toggleWait | skipWait | irqWait) == 0 && (cntHistory == 0xF || cntHistory == 0);

        /// <summary>
        /// Runs the end of a clock: what was due on it, after the CPU had its access.
        /// </summary>
        internal void Clock()
        {
            if (IsIdle)
            {
                return;
            }

            if ((loadWait & 1) != 0)
            {
                if (halfBitsLeft == 0)
                {
                    halfBitsLeft = 16;
                    shiftReg = sdr << 1;
                }
                else if (halfBitsLeft == 1)
                {
                    halfBitsLeft = 17;
                    shiftReg |= sdr;
                }
                else
                {
                    byteWaiting = true;
                }
            }

            // Read before the shift: a last bit that begins now asks for its interrupt in two clocks.
            bool irqDue = (irqWait & 1) != 0;
            if ((toggleWait & 1) != 0)
            {
                SendHalfBit();
            }
            if (irqDue)
            {
                interrupts.Request(CiaInterruptSource.Serial);
            }

            loadWait >>= 1;
            toggleWait >>= 1;
            skipWait >>= 1;
            irqWait >>= 1;
            cntHistory = ((cntHistory << 1) & 0xF) | (cntOut ? 1 : 0);
        }

        private void SendHalfBit()
        {
            if (halfBitsLeft != 0)
            {
                halfBitsLeft--;
            }
            if ((halfBitsLeft & 1) == 0)
            {
                // CNT rises: the receiver samples SP on this edge.
                shiftReg = (shiftReg << 1) & 0xFFFF;
                cntOut = true;
                OnCntOutput?.Invoke(true);
                if (lastBitOut)
                {
                    lastBitOut = false;
                    OnByteSent?.Invoke(byteOut);
                }
                return;
            }

            // CNT falls, and SP shows the next bit.
            spOut = (shiftReg & 0x100) != 0;
            OnSpOutput?.Invoke(spOut);
            cntOut = false;
            OnCntOutput?.Invoke(false);

            if (halfBitsLeft == 1)
            {
                irqWait |= 4;
                byteOut = (byte)(shiftReg >> 8);
                lastBitOut = true;
                if (byteWaiting)
                {
                    shiftReg |= sdr;
                    byteWaiting = false;
                    halfBitsLeft = 17;
                }
            }
        }


        /// <summary>
        /// Drive the SP (serial data) input pin level. Sampled on each positive
        /// CNT edge while the shift register is in input mode.
        /// </summary>
        /// <param name="level">New SP pin level.</param>
        internal void SetSpInput(bool level)
        {
            spIn = level;
        }


        /// <summary>
        /// Drive the CNT pin input level. In serial-input mode a positive edge
        /// clocks the current SP level into the shift register (MSB-first); after
        /// eight bits the assembled byte is latched into SDR and the SP interrupt
        /// is raised.
        /// </summary>
        /// <param name="level">New CNT pin level.</param>
        internal void SetCntInput(bool level)
        {
            if (serialDirectionWrite)
            {
                // Output mode: CNT is driven by the chip, external level ignored.
                cntInPrev = level;
                return;
            }

            bool rising = !cntInPrev && level;
            cntInPrev = level;
            if (!rising) return;

            shiftReg = ((shiftReg << 1) & 0xFFFF) | (spIn ? 1 : 0);
            OnBitReceived?.Invoke(spIn);
            bitsInCount++;
            if (bitsInCount == 8)
            {
                sdr = (byte)shiftReg;
                bitsInCount = 0;
                interrupts.Request(CiaInterruptSource.Serial);
                OnByteReceived?.Invoke(sdr);
            }
        }


        /// <summary>
        /// Convenience for byte-at-a-time consumers (e.g. the HLE IEC bus): deliver
        /// a whole received byte directly, latch it into SDR and raise the SP
        /// interrupt, bypassing the per-bit CNT/SP handshake.
        /// </summary>
        /// <param name="data">Received byte.</param>
        internal void QueueSerialInput(byte data)
        {
            sdr = data;
            bitsInCount = 0;
            interrupts.Request(CiaInterruptSource.Serial);
            OnByteReceived?.Invoke(sdr);
        }


        /// <summary>Current CNT output level (valid in serial-output mode).</summary>
        internal bool CntOutput => cntOut;

        /// <summary>Current SP output level (valid in serial-output mode).</summary>
        internal bool SpOutput => spOut;

    }
}
