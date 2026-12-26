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
//    underflows per bit, and drives CNT as the output clock. After eight bits
//    the SP interrupt (ICR bit 3) is raised so the next byte can be written.
//  - CRA bit 6 = 0 (input): bits are clocked in on positive CNT edges, sampling
//    the SP pin, MSB-first. After eight bits the assembled byte is latched into
//    SDR and the SP interrupt is raised.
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

        // Internal shift register, distinct from the SDR latch.
        byte shiftReg;

        // Output state.
        int bitsLeftOut;          // remaining bits in the byte being transmitted
        bool transmitting;        // an output transfer is in progress
        bool sdrLoaded;           // a byte has been written and is waiting to be (or continue being) sent
        bool underflowToggle;     // toggles each Timer A underflow (two underflows per output bit)
        bool cntOut;              // current CNT output level (serial output clock)
        bool spOut;               // current SP output level (serial output data)

        // Input state.
        int bitsInCount;          // bits accumulated on the input shift path
        bool cntInPrev;           // last sampled CNT input level (for positive-edge detection)
        bool spIn;                // current SP input level

        bool serialDirectionWrite; // CRA bit 6: false = input (read), true = output (write)
        bool pendingIrq;           // SP interrupt pending (8 bits shifted in or out)

        // Pin outputs forwarded out of the chip. Named delegates, no EventArgs.
        public event CiaLineOutput? OnCntOutput;
        public event CiaLineOutput? OnSpOutput;
        public event CiaSerialByteSent? OnByteSent;
        public event CiaSerialByteReceived? OnByteReceived;
        // Diagnostic: per-bit shift-in (the SP level sampled at a CNT rising edge). Null/zero-cost.
        public event CiaLineOutput? OnBitReceived;

        public Serial()
        {
            Reset();
        }


        internal void Reset()
        {
            sdr = 0;
            shiftReg = 0;
            bitsLeftOut = 0;
            transmitting = false;
            sdrLoaded = false;
            underflowToggle = false;
            cntOut = true;   // CNT idles high
            spOut = true;    // SP idles high
            bitsInCount = 0;
            cntInPrev = true;
            spIn = true;
            serialDirectionWrite = false;
            pendingIrq = false;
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

            // Mark a byte as queued. If no transfer is currently running, the next
            // Timer A underflow promotes it to "transmitting" (so it correctly
            // waits for the timer to be started, per the datasheet note above).
            sdrLoaded = true;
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

            // Switching direction aborts any in-flight transfer and resets the bit
            // counters so the new direction starts from a clean phase.
            if (newDirectionWrite != serialDirectionWrite)
            {
                transmitting = false;
                bitsLeftOut = 0;
                bitsInCount = 0;
                underflowToggle = false;
            }

            serialDirectionWrite = newDirectionWrite;
        }


        /// <summary>
        /// Called by Timer A on every underflow. In serial-output mode the shift
        /// register advances one half-bit per underflow (two underflows per bit),
        /// driving CNT as the output clock and SP as the output data.
        /// </summary>
        // Timer a must underflow twice for each bit to be sent
        internal void OnTimerAUnderflow()
        {
            if (!serialDirectionWrite)
            {
                // Input mode: shifting is driven by CNT edges, not Timer A.
                return;
            }

            if (!transmitting)
            {
                // No active transfer — start one only if a byte is queued.
                if (!sdrLoaded) return;
                shiftReg = sdr;
                bitsLeftOut = 8;
                transmitting = true;
                sdrLoaded = false;
                underflowToggle = false;
            }

            underflowToggle = !underflowToggle;

            if (underflowToggle)
            {
                // First underflow of the bit cell: present the next data bit and
                // drive the output clock low.
                spOut = (shiftReg & 0x80) != 0;
                OnSpOutput?.Invoke(spOut);

                cntOut = false;
                OnCntOutput?.Invoke(false);

                shiftReg = (byte)(shiftReg << 1);
            }
            else
            {
                // Second underflow: drive the output clock high — this rising edge
                // is what the receiver samples SP on.
                cntOut = true;
                OnCntOutput?.Invoke(true);

                bitsLeftOut--;
                if (bitsLeftOut == 0)
                {
                    // Eight bits sent: raise the SP interrupt and surface the byte.
                    pendingIrq = true;
                    OnByteSent?.Invoke(sdr);

                    if (sdrLoaded)
                    {
                        // Another byte was queued while sending — chain it.
                        shiftReg = sdr;
                        bitsLeftOut = 8;
                        sdrLoaded = false;
                    }
                    else
                    {
                        transmitting = false;
                    }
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

            shiftReg = (byte)((shiftReg << 1) | (spIn ? 1 : 0));
            OnBitReceived?.Invoke(spIn);
            bitsInCount++;
            if (bitsInCount == 8)
            {
                sdr = shiftReg;
                bitsInCount = 0;
                pendingIrq = true;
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
            pendingIrq = true;
            OnByteReceived?.Invoke(sdr);
        }


        /// <summary>Current CNT output level (valid in serial-output mode).</summary>
        internal bool CntOutput => cntOut;

        /// <summary>Current SP output level (valid in serial-output mode).</summary>
        internal bool SpOutput => spOut;


        // IRQ flags
        internal bool IrqRequest()
        {
            return pendingIrq;
        }

        internal void ClearIrqRequest()
        {
            pendingIrq = false;
        }
    }
}
