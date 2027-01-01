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
    internal class Usart
    {
        #region Events
        /// <summary>
        /// Serial Output (SO)
        /// This line is the USART transmitter data output. SO is in a high-impedance state z after a device reset.
        /// </summary>
        public event BoolOutput? OnSerialOutput;


        /// <summary>
        /// Set serial output
        /// </summary>
        /// <param name="state"></param>
        void SetSerialOutput(bool state)
        {
            if (state != so)
            {
                so = state;
                OnSerialOutput?.Invoke(state);
            }
        }

        /// <summary>
        /// Trigger interrupt
        /// </summary>
        public event TakeInterrupt? OnTakeInterrupt;

        private void tryTakeInterrupt(InterruptVectorNumber ivn)
        {
            OnTakeInterrupt?.Invoke(ivn);
        }


        #endregion Events


        #region Internal Registers
        /// <summary>
        /// USART control register
        /// </summary>
        internal UCR_FLAGS ucr { get; set; }

        /// <summary>
        /// Transmitter Status Register
        /// </summary>
        internal TSR_FLAGS tsr { get; set; }

        /// <summary>
        /// Receiver Status Register
        /// </summary>
        internal RSR_FLAGS rsr { get; set; }

        /// <summary>
        /// USART Transmitter Data Register
        /// </summary>
        internal byte transmit_buffer { get; set; }

        /// <summary>
        /// USART Receive Data Register
        /// </summary>
        internal byte receive_buffer { get; set; }

        /// <summary>
        /// Synchronous Character Register
        /// </summary>
        internal byte scr { get; set; }

        /// <summary>
        /// Parity of sync character
        /// </summary>
        internal bool scr_parity { get; set; }


        #region  Serial Receiver State

        /// <summary>
        /// Receiver frame shift register
        /// </summary>
        internal ushort rframe { get; set; }

        /// <summary>
        /// Receiver clock counter
        /// </summary>
        internal byte rclk { get; set; }

        /// <summary>
        /// Receiver bit counter
        /// </summary>
        internal byte rbits { get; set; }

        /// <summary>
        /// Receiver bitstream scan
        /// </summary>
        internal byte si_scan { get; set; }

        /// <summary>
        /// Receiver status register latch
        /// </summary>
        internal RSR_FLAGS next_rsr { get; set; }

        /// <summary>
        /// Receiver clock input
        /// </summary>
        internal bool rc { get; set; }

        /// <summary>
        /// Serial data input
        /// </summary>
        internal bool si { get; set; }

        /// <summary>
        /// Synchronized serial data input
        /// </summary>
        internal bool last_si { get; set; }

        /// <summary>
        /// Receiver data parity
        /// </summary>
        internal bool rparity { get; set; }
        #endregion  Serial Receiver State

        #region Serial Transmitter State

        /// <summary>
        /// Output shift register
        /// </summary>
        internal ushort osr { get; set; }

        /// <summary>
        /// Transmit clock counter
        /// </summary>
        internal byte tclk { get; set; }

        /// <summary>
        /// Transmit Bit Counter
        /// </summary>
        internal byte tbits { get; set; }

        /// <summary>
        /// Transmit Clock Input
        /// </summary>
        internal bool tc { get; set; }

        /// <summary>
        /// Serial Data Output
        /// </summary>
        internal bool so { get; set; }

        /// <summary>
        /// Transmit Data Parity
        /// </summary>
        internal bool tparity { get; set; }

        /// <summary>
        /// Underrun preset time
        /// </summary>
        internal bool underrun { get; set; }

        #endregion Serial Transmitter State


        #endregion Internal Registers

        #region CTOR and CLEAR
        public Usart()
        {

        }

        // Power-on: the buffer of the transmitter is empty and the data register holds 0 (the data sheet gives no
        // value), the rest as after a reset.
        internal void Clear()
        {
            tsr = TSR_FLAGS.TSR_BUFFER_EMPTY;
            transmit_buffer = 0;
            receive_buffer = 0;
            Reset();
        }

        // The RESET pin. The data register (UDR) and the transmitter status register (TSR) are not cleared, and "the
        // USART receiver and transmitter are disabled" (MC68901 data sheet, Motorola, January 1984, section 2.2.3,
        // page 2-8).
        internal void Reset()
        {
            // Of the TSR only TE has "Reset" in its list (Figure 6-4, page 6-7). A transmitter that was enabled is
            // disabled by that, and the same figure gives what the disabling does: UE and AT are cleared, END is set.
            // The sending stops here, so END is set at once. BE, B, H and L stay.
            if ((tsr & TSR_FLAGS.TSR_XMIT_ENABLE) != 0)
            {
                tsr &= ~(TSR_FLAGS.TSR_XMIT_ENABLE | TSR_FLAGS.TSR_UNDERRUN_ERROR | TSR_FLAGS.TSR_AUTO_TURNAROUND);
                tsr |= TSR_FLAGS.TSR_END_OF_XMIT;
            }

            rsr = 0;
            underrun = false;
            rclk = 0;
            tclk = 0;
            scr = 0;
            ucr = 0;
            rframe = 0x100;  // Correct initial value (was 0x1000)
            next_rsr = 0;
            si_scan = 0xff;  // Initialize scan register
            si = true;       // Idle state (mark)
            last_si = true;  // Idle state
            rc = true;
            tc = true;
            so = true;       // Mark state (idle high)
            rbits = 0;
            tbits = 0;
            osr = 0;
            rparity = false;
            tparity = false;
        }

        #endregion CTOR and CLEAR


        #region read and write registers
        /// <summary>
        /// Read USART Data Register
        /// </summary>
        /// <returns></returns>
        internal byte ReadUDR()
        {
            {
                // optional ?
                rsr &= ~RSR_FLAGS.RSR_BUFFER_FULL;
                if (next_rsr != 0)
                {
                    rsr |= next_rsr;
                    next_rsr = 0;
                    rx_error();
                }

                if ((rsr.HasFlag(RSR_FLAGS.RSR_BREAK) && (rframe & 1 << 9) != 0))
                {
                    rsr &= ~RSR_FLAGS.RSR_BREAK;
                    rx_error();
                }
            }
            return receive_buffer;
        }

        /// <summary>
        /// Debug-safe peek of the USART receive buffer — returns the same byte
        /// <see cref="ReadUDR"/> would, but does NOT clear buffer-full, process a
        /// pending RSR, or advance the receive state. Used by the chip browser's
        /// peek path; never on the execution path.
        /// </summary>
        /// <returns>Current receive-buffer byte, side-effect free.</returns>
        internal byte PeekUDR() => receive_buffer;
        #endregion read and write registers

        #region TX interrupts

        internal void tx_buffer_empty()
        {
            tryTakeInterrupt(InterruptVectorNumber.IR_XMIT_BUFFER_EMPTY);
        }



        internal void tx_error()
        {
            tryTakeInterrupt(InterruptVectorNumber.IR_XMIT_ERROR);
        }

        internal void rx_buffer_full()
        {
            tryTakeInterrupt(InterruptVectorNumber.IR_RCV_BUFFER_FULL);
        }

        internal void rx_error()
        {
            tryTakeInterrupt(InterruptVectorNumber.IR_RCV_ERROR);
        }


        #endregion

        /// <summary>
        /// RC
        /// Receiver CLOCK input
        /// </summary>
        /// <param name="state"></param>
        internal void set_receiver_clock(bool state)
        {
            if (state != rc)
            {
                // Receiver active on rising edge
                rc = state;

                if (
                    (state) &&
                    (rsr.HasFlag(RSR_FLAGS.RSR_RCV_ENABLE)) &&
                    ((tsr & TSR_FLAGS.TSR_OUTPUT_MASK) != TSR_FLAGS.TSR_OUTPUT_LOOP)
                    )
                {
                    rx_clock(si);
                }
            }
        }

        /// <summary>
        /// SI
        /// Set serial data input
        /// </summary>
        /// <param name="state"></param>
        internal void set_serial_input(bool state)
        {
            si = state;
        }

        /// <summary>
        /// TC
        /// Transmitter CLOCK input
        /// </summary>
        /// <param name="state"></param>
        internal void set_transmitter_clock(bool state)
        {
            if (state != tc)
            {

                tc = state;

                // Transmitter active on falling edge
                // Continue transmitting if enabled OR if not yet at end of transmission
                if ((!state) && ((tsr.HasFlag(TSR_FLAGS.TSR_XMIT_ENABLE)) || (!tsr.HasFlag(TSR_FLAGS.TSR_END_OF_XMIT))))
                {
                    tx_clock();
                }
                else if ((state) && (rsr.HasFlag(RSR_FLAGS.RSR_RCV_ENABLE) && (tsr & TSR_FLAGS.TSR_OUTPUT_LOOP) == TSR_FLAGS.TSR_OUTPUT_LOOP))
                {
                    rx_clock(so);
                }
            }
        }


        /// <summary>
        /// Start a new frame
        /// </summary>
        void rx_frame_start()
        {
            rframe = 0;
            rbits = (byte)((ushort)(ucr & UCR_FLAGS.UCR_WORD_LENGTH_MASK) >> 5);
            rparity = !ucr.HasFlag(UCR_FLAGS.UCR_PARITY_EVEN);
        }

        void rx_sync_found()
        {
            //Usart sync character found
            rsr |= RSR_FLAGS.RSR_FOUND_SEARCH;

            // trigger rx_error
            rx_error();
        }

        /// <summary>
        /// Finish receiving one character in asynchronous mode
        /// </summary>
        void rx_async_frame_complete()
        {
            if (rsr.HasFlag(RSR_FLAGS.RSR_BUFFER_FULL))
            {
                // Buffer is full - set overrun or break in next_rsr for later
                if (rframe == 0 && !last_si)
                    next_rsr |= RSR_FLAGS.RSR_BREAK;
                else
                    next_rsr |= RSR_FLAGS.RSR_OVERRUN_ERROR;
            }
            else if (rsr.HasFlag(RSR_FLAGS.RSR_OVERRUN_ERROR))
            {
                // Already in overrun state - only track break
                if (rframe == 0 && !last_si)
                    rsr |= RSR_FLAGS.RSR_BREAK;
            }
            else
            {
                // Load the receiver buffer
                receive_buffer = (byte)(rframe & 0xff);
                rsr |= RSR_FLAGS.RSR_BUFFER_FULL;

                // Set error flags
                rsr &= ~(RSR_FLAGS.RSR_PARITY_ERROR | RSR_FLAGS.RSR_FRAME_ERROR | RSR_FLAGS.RSR_BREAK);

                if (rparity)
                    rsr |= RSR_FLAGS.RSR_PARITY_ERROR;

                if (!last_si)
                {
                    // Missing stop bit
                    if (rframe == 0)
                        rsr |= RSR_FLAGS.RSR_BREAK;
                    else
                        rsr |= RSR_FLAGS.RSR_FRAME_ERROR;
                }

                // Trigger interrupt - error interrupt if error occurred and error interrupt is enabled
                // Otherwise use buffer full interrupt
                if ((rparity || !last_si) && ((ushort)(InterruptVectorNumber.IR_RCV_ERROR) != 0))
                    rx_error();
                else
                    rx_buffer_full();
            }
        }

        void rx_sync_frame_complete()
        {

        }

        /// <summary>
        /// Process one active transition in the receiver clock (async mode only)
        /// </summary>
        /// <param name="si">Serial input state</param>
        internal void rx_clock(bool si)
        {
            // Increment clock counter
            rclk++;
            if (rclk >= 244)
                rclk &= 15;

            // Shift serial input into scan register for clock synchronization
            si_scan = (byte)((si_scan >> 1) | (si ? 0x80 : 0));

            // Check for clock synchronization
            // Divide by 1: always synchronized
            // Divide by 16: synchronized when we've seen 4+ clocks and majority of recent bits match transition
            bool rclk_sync = ((ucr & UCR_FLAGS.UCR_CLOCK_DIVIDE_16) == UCR_FLAGS.UCR_CLOCK_DIVIDE_1) ||
                             (rclk >= 4 && (si_scan & 0xe0) == (last_si ? 0 : 0xe0));

            // Check if we're in sync mode (start/stop = 0/0 means synchronous)
            bool sync_mode = (ucr & UCR_FLAGS.UCR_START_STOP_1_2) == UCR_FLAGS.UCR_START_STOP_0_0;

            if (rclk_sync)
            {
                last_si = si;

                // Async mode: check for valid 0->1 transition ending break condition
                if (si && !sync_mode && !rsr.HasFlag(RSR_FLAGS.RSR_CHAR_IN_PROGRESS))
                {
                    rframe = 0x100;
                    if (!rsr.HasFlag(RSR_FLAGS.RSR_BUFFER_FULL) && rsr.HasFlag(RSR_FLAGS.RSR_BREAK))
                    {
                        // Valid 0 to 1 transition ends break condition
                        rsr &= ~RSR_FLAGS.RSR_BREAK;
                        rx_error();
                    }
                }
                rclk = 0;
            }

            // Sample at mid-bit (clock 8 for /16 mode, every clock for /1 mode)
            if (((ucr & UCR_FLAGS.UCR_CLOCK_DIVIDE_16) == UCR_FLAGS.UCR_CLOCK_DIVIDE_1) || ((rclk & 15) == 8))
            {
                // Skip sync mode search - we only support async
                if (!sync_mode)
                {
                    if (rsr.HasFlag(RSR_FLAGS.RSR_CHAR_IN_PROGRESS))
                    {
                        // Character reception in progress
                        if (rbits > 8)
                        {
                            // Done receiving - process the frame
                            rx_async_frame_complete();
                            rframe = (ushort)(last_si ? 0x100 : 0);
                            rsr &= ~RSR_FLAGS.RSR_CHAR_IN_PROGRESS;
                        }
                        else
                        {
                            // Shift in next bit
                            rframe = (ushort)((rframe >> 1) | (last_si ? 0x100 : 0));
                            if (last_si)
                                rparity = !rparity;
                            rbits++;

                            if (rbits == 8)
                            {
                                // Adjust for fewer than 8 data bits
                                rframe >>= (int)(((int)ucr & (int)UCR_FLAGS.UCR_WORD_LENGTH_MASK) >> 5);

                                // Adjust for no parity
                                if (!ucr.HasFlag(UCR_FLAGS.UCR_PARITY_ENABLED))
                                {
                                    rframe >>= 1;
                                    rparity = false;
                                    rbits++;
                                }
                            }
                        }
                    }
                    else if (!last_si && ((rframe & 0x100) != 0))
                    {
                        // Start bit detected (transition from 1 to 0 with previous idle high)
                        rsr |= RSR_FLAGS.RSR_CHAR_IN_PROGRESS;
                        rx_frame_start();
                    }
                }
            }
        }

        /// <summary>
        /// Load one character into the transmitter shift register
        /// </summary>
        /// <param name="data"></param>
        void tx_frame_load(byte data)
        {
            osr = data;
            tbits = (byte)(9 - (ushort)(ucr & UCR_FLAGS.UCR_WORD_LENGTH_MASK) >> 5);
            tparity = !ucr.HasFlag(UCR_FLAGS.UCR_PARITY_EVEN);

            if ((ucr & UCR_FLAGS.UCR_START_STOP_1_2) != UCR_FLAGS.UCR_START_STOP_0_0)
            {
                osr = (ushort)(osr << 1 | (1 << tbits));
                tbits = (byte)(tbits + 2);
            }
        }

        /// <summary>
        /// Process one active edge on the transmitter clock (async mode only)
        /// </summary>
        void tx_clock()
        {
            // Handle clock countdown (for longer stop bits)
            if (tclk != 0)
            {
                tclk--;
                return;
            }

            underrun = false;

            // Check if we're in sync mode (start/stop = 0/0 means synchronous)
            bool sync_mode = (ucr & UCR_FLAGS.UCR_START_STOP_1_2) == UCR_FLAGS.UCR_START_STOP_0_0;

            // Inject parity bit at correct position (bit 3 for async, bit 2 for sync)
            if (tbits == (sync_mode ? 2 : 3))
            {
                if (ucr.HasFlag(UCR_FLAGS.UCR_PARITY_ENABLED))
                    osr = (ushort)((osr << 1) | (tparity ? 1 : 0));
                else
                    tbits--;
            }

            bool send_break = !sync_mode && tsr.HasFlag(TSR_FLAGS.TSR_BREAK);
            bool tbusy = false;

            if (tbits != 0)
            {
                tbits--;
                if (tbits != 0)
                {
                    tbusy = true;
                }
                else if (!tsr.HasFlag(TSR_FLAGS.TSR_XMIT_ENABLE))
                {
                    // Transmitter is now effectively disabled
                    tsr |= TSR_FLAGS.TSR_END_OF_XMIT;
                    tx_error();

                    // Automatic turnaround enables the receiver
                    if (tsr.HasFlag(TSR_FLAGS.TSR_AUTO_TURNAROUND))
                    {
                        rsr |= RSR_FLAGS.RSR_RCV_ENABLE;
                        tsr &= ~TSR_FLAGS.TSR_AUTO_TURNAROUND;
                    }
                }
                else if (tsr.HasFlag(TSR_FLAGS.TSR_BUFFER_EMPTY) && !tsr.HasFlag(TSR_FLAGS.TSR_UNDERRUN_ERROR) && !send_break)
                {
                    // Underrun error condition
                    tsr |= TSR_FLAGS.TSR_UNDERRUN_ERROR;
                    underrun = true;
                    tx_error();
                }
            }

            // Load next character if ready
            if (!tbusy && tsr.HasFlag(TSR_FLAGS.TSR_XMIT_ENABLE))
            {
                // Break inhibits reload
                if (!tsr.HasFlag(TSR_FLAGS.TSR_BUFFER_EMPTY) && !send_break)
                {
                    // Empty buffer into shift register
                    tsr |= TSR_FLAGS.TSR_BUFFER_EMPTY;
                    tx_buffer_empty();
                    tx_frame_load(transmit_buffer);
                    tbusy = true;
                }
                // Skip sync mode character loading - we only support async
            }

            if (tbusy)
            {
                // Shift out one bit (LSB first)
                SetSerialOutput((osr & 1) != 0);
                if ((osr & 1) != 0)
                    tparity = !tparity;
                osr >>= 1;

                // Handle 1.5 or 2 stop bits
                if (tbits == 1 && (ucr & UCR_FLAGS.UCR_START_STOP_1_2) >= UCR_FLAGS.UCR_START_STOP_1_15)
                {
                    if (ucr.HasFlag(UCR_FLAGS.UCR_CLOCK_DIVIDE_16))
                        tclk = (byte)(((ucr & UCR_FLAGS.UCR_START_STOP_1_2) == UCR_FLAGS.UCR_START_STOP_1_2) ? 31 : 23);
                    else
                        tclk = (byte)(((ucr & UCR_FLAGS.UCR_START_STOP_1_2) == UCR_FLAGS.UCR_START_STOP_1_2) ? 1 : 0);
                }
                else if (ucr.HasFlag(UCR_FLAGS.UCR_CLOCK_DIVIDE_16))
                {
                    tclk = 15;
                }
            }
            else if (!tsr.HasFlag(TSR_FLAGS.TSR_XMIT_ENABLE))
            {
                // High/low output on SO (Hi-Z not supported)
                SetSerialOutput((tsr & TSR_FLAGS.TSR_OUTPUT_MASK) != TSR_FLAGS.TSR_OUTPUT_LOW);
            }
            else if (send_break)
            {
                // Break - continuous low
                SetSerialOutput(false);
                tbits = 1;
            }
            else
            {
                // Asynchronous marking condition (idle high)
                SetSerialOutput(true);
            }
        }


    }
}
