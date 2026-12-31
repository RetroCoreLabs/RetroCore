//
// SPDX-License-Identifier: BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/z80sio.cpp
//   license:BSD-3-Clause, copyright-holders:Curt Coder, Joakim Larsson Edstrom
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

#define LOG_SETUP // Log debug info during setup
#define LOG_CMD // Log debug info for commands
#define LOG_INT // Log debug info for interrupt
#define LOG_TX // Log debug info for transmit
/*
 * 
 *  This is a port of the Z80SIO code from MAME
 *  https://github.com/mamedev/mame/blob/master/src/devices/machine/z80sio.cpp
 *  
 ***************************************************************************
 * license:BSD-3-Clause
 * copyright-holders:Curt Coder, Joakim Larsson Edstrom
 ***************************************************************************
 * 
 * Ported to C# by Ronny Hansen, January 2023.
 * I claim ownership to all bugs
 */

using System;
using System.Collections;
using System.Collections.Generic;
using RetroCore.Common;

#pragma warning disable CS0162 // MAME port: unreachable code from compile-time LOG_xxx switches

namespace RetroCore.Chips.Zilog.SIO
{
    internal class SioChannel
    {


        /// <summary>
        /// Bytes handed in by <see cref="receive_byte"/> waiting for the receive clock to move them
        /// into the three-byte receive FIFO, one per character time, in a ring.
        /// </summary>
        /// <remarks>
        /// The chip is single-threaded: <see cref="receive_byte"/> and <see cref="rxc_w"/> both run
        /// on the machine thread. A host's transports run on their own threads and hand their bytes
        /// to the console port, which queues them until the machine thread delivers them before
        /// the CPU runs; nothing reaches this chip from another thread. When the ring is full the
        /// byte is dropped, which is the overrun a real line would show.
        /// </remarks>
        private readonly byte[] _rxRing = new byte[RxRingSize];
        private int _rxRingHead;   // consumer index, advanced by rxc_w
        private int _rxRingTail;   // producer index, advanced by receive_byte

        /// <summary>
        /// Rising receive-clock edges left before the next ring byte may enter the FIFO: one
        /// character time. A byte on a real line takes start + data + parity + stop bit times, each
        /// of clock-mode clocks; handing the FIFO a byte on every edge fed the CPU sixteen times
        /// faster than the programmed rate and overflowed the terminal firmware's 256-byte buffer.
        /// </summary>
        private int _rxRingEdgesToNext;

        /// <summary>
        /// Bytes handed in by <see cref="receive_byte"/> that the receive clock has not yet moved
        /// into the FIFO.
        /// </summary>
        internal int PendingReceiveCount => (_rxRingTail - _rxRingHead) & (RxRingSize - 1);

        /// <summary>
        /// Size of the receive ring, a power of two.
        /// </summary>
        private const int RxRingSize = 8192;

        #region Internal variables and constants
        internal readonly int TX_SR_MASK = 0xfffff;
        internal readonly int SDLC_RESIDUAL = 0x1d0f;


        // Register state
        // read registers     enum
        internal RR0 m_rr0; // REG_RR0_STATUS
        internal RR1 m_rr1; // REG_RR1_SPEC_RCV_COND

        // write registers    enum
        WR0 m_wr0; // REG_WR0_COMMAND_REGPT
        internal WR1 m_wr1; // REG_WR1_INT_DMA_ENABLE
        internal WR2 m_wr2; // REG_WR2_INT_VECTOR
        WR3 m_wr3; // REG_WR3_RX_CONTROL
        WR4 m_wr4; // REG_WR4_RX_TX_MODES
        WR5 m_wr5; // REG_WR5_TX_CONTROL
        byte m_wr6; // REG_WR6_SYNC_OR_SDLC_A
        byte m_wr7; // REG_WR7_SYNC_OR_SDLC_F


        // receiver state
        int m_rx_fifo_depth;
        uint m_rx_data_fifo;
        uint m_rx_error_fifo;

        int m_rx_clock;     // receive clock line state
        int m_rx_count;     // clocks until next sample
        bool m_dlyd_rxd;    // delayed RxD
        int m_rx_bit;       // receive data bit (0 = start bit, 1 = LSB, etc.)
        int m_rx_bit_limit; // bits to assemble for next character (sync/SDLC)
        FSMStates m_rx_sync_fsm;  // Sync/SDLC FSM state
        byte m_rx_one_cnt;   // SDLC: counter to delete stuffed zeros
        ushort m_rx_sr;   // receive shift register
        byte m_rx_sync_sr;   // rx sync SR
        byte m_rx_crc_delay; // rx CRC delay SR
        ushort m_rx_crc;  // rx CRC accumulator
        bool m_rx_crc_en;   // rx CRC enabled
        bool m_rx_parity;   // accumulated parity

        bool m_rx_first;    // first character received

        internal int m_rxd;

        // transmitter state
        byte m_tx_data;

        int m_tx_clock;     // transmit clock line state
        int m_tx_count;     // clocks until next bit transition
        bool m_tx_phase;    // phase of bit clock
        bool m_tx_parity;   // accumulated parity
        bool m_tx_in_pkt;   // In active part of packet (sync mode)
        bool m_tx_forced_sync;  // Force sync/flag
        uint m_tx_sr;   // transmit shift register
        ushort m_tx_crc;  // calculated transmit checksum
        byte m_tx_hist;  // transmit history (for bitstuffing)
        FlagBitmap m_tx_flags; // internal transmit control flags
        byte m_tx_delay; // 2-bit tx delay (4 half-bits)
        byte m_all_sent_delay;   // SR for all-sent delay

        byte m_txd;
        byte m_dtr;          // data terminal ready
        byte m_rts;          // request to send

        // external/status monitoring
        bool m_ext_latched; // changed data lines
        bool m_brk_latched; // break status latched
        int m_cts;          // clear to send line state
        int m_dcd;          // data carrier detect line state
        int m_sync;         // sync line state

        RR1 m_rr1_auto_reset; //

        // synchronous state

        CHANNEL m_index;
        Z80SIO2 m_uart; // Reference to the parent device, so we can call its methods/events

        DeviceType m_deviceType;
        string m_tag = "";

        #endregion Internal variables and constants

        #region variables for mk68564
        bool m_tx_auto_enable;
#pragma warning disable CS0414 // MAME port: assigned in Reset, used when MK68564 BRG is implemented
        byte m_brg_tc;
        byte m_brg_control;
        bool m_brg_state;
#pragma warning restore CS0414
        //emu_timer* m_brg_timer;
        #endregion variables for mk68564

        #region internal enums
        internal enum InterruptBits
        {
            INT_TRANSMIT = 0,
            INT_EXTERNAL,
            INT_RECEIVE
        };

        internal enum PriLvl
        {
            INT_RCV_SPC_PRI_LVL = 0,
            INT_TRANSMIT_PRI_LVL = 1,
            INT_EXTERNAL_PRI_LVL = 2
        };

        // Read registers
        internal enum ReadRegisters
        {
            /// <summary>
            /// status register
            /// </summary>
            REG_RR0_STATUS = 0,
            /// <summary>
            /// Special Receive Conditions
            /// </summary>
            REG_RR1_SPEC_RCV_COND = 1,

            /// <summary>
            /// Interrupt Vector
            /// </summary>
            REG_RR2_INTERRUPT_VECT = 2
        };

        // Write registers
        enum WriteRegisters
        {
            REG_WR0_COMMAND_REGPT = 0,
            REG_WR1_INT_DMA_ENABLE = 1,
            REG_WR2_INT_VECTOR = 2,
            REG_WR3_RX_CONTROL = 3,
            REG_WR4_RX_TX_MODES = 4,
            REG_WR5_TX_CONTROL = 5,
            REG_WR6_SYNC_OR_SDLC_A = 6,
            REG_WR7_SYNC_OR_SDLC_F = 7
        };

        // used in a flag bitmap variable
        enum FlagBitmap
        {
            TX_FLAG_NONE = 0,      // no flags set
            TX_FLAG_CRC = 1 << 0,  // include in checksum calculation
            TX_FLAG_FRAMING = 1 << 1,  // transmitting framing bits
            TX_FLAG_ABORT_TX = 1 << 2,  // transmitting abort sequence
            TX_FLAG_CRC_TX = 1 << 3,  // transmitting CRC value
            TX_FLAG_DATA_TX = 1 << 4   // transmitting frame data
        };

        // Sync/SDLC FSM states
        enum FSMStates
        {
            SYNC_FSM_HUNT = 0,  // Hunt for start sync/flag
            SYNC_FSM_EVICT = 1, // Evict flag from sync SR
            SYNC_FSM_1ST_CHAR = 2,  // Receiving 1st character
            SYNC_FSM_IN_FRAME = 3   // Inside a frame
        };

        #endregion internal enums

        #region Public API - Contstructor and Reset


        /// <summary>
        /// Constructor for SioChannel
        /// </summary>
        /// <param name="channel"></param>
        /// <param name="deviceType"></param>
        /// <param name="device"></param>
        /// <exception cref="Exception"></exception>
        public SioChannel(CHANNEL channel, DeviceType deviceType, Z80SIO2 device)
        {

            if (deviceType == DeviceType.MK68564)
                throw new Exception("mk68564 is not yet ported to C#");


            m_uart = device; // TODO: Here we might have a circular reference, so this should be unreferenced in the destructor

            if (channel == CHANNEL.A)
            {
                m_tag = "cha";
                m_index = CHANNEL.A;
            }
            else
            {
                m_tag = "chb";
                m_index = CHANNEL.B;
            }

            m_deviceType = deviceType;

            switch (m_deviceType)
            {
                case DeviceType.Z80SIO:
                case DeviceType.Z80Dart:
                case DeviceType.MK68564:
                    m_rr1_auto_reset = RR1.RR1_END_OF_FRAME | RR1.RR1_CRC_FRAMING_ERROR | RR1.RR1_RESIDUE_CODE_MASK;
                    break;

                case DeviceType.I8274:
                    m_rr1_auto_reset = RR1.RR1_RX_OVERRUN_ERROR;
                    break;
                default:
                    break;
            }



            if (m_deviceType == DeviceType.MK68564)
            {
                //			, m_tx_auto_enable(false)
                //, m_brg_tc(0)
                //, m_brg_control(0)
                //, m_brg_state(false)
                //, m_brg_timer(nullptr)
            }


            // Reset all registers
            m_rr0 = 0;
            m_rr1 = 0;
            m_wr0 = 0;
            m_wr1 = 0;
            m_wr2 = 0;
            m_wr3 = 0;
            m_wr4 = 0;

            m_wr5 = 0;
            m_wr6 = 0;
            m_wr7 = 0;

            m_rxd = 1; // RxD is high by default (MARK)
            m_txd = 1; // TxD is high by default (MARK)
        }

        public void Reset()
        {
            device_reset();
        }

        #endregion Public API - Contstructor and Reset

        /// <summary>
        /// device_reset
        /// </summary>
        void device_reset()
        {

            _rxRingHead = _rxRingTail; // Clear the pending receive ring

            // Reset RS232 emulation
            m_rx_fifo_depth = 0;
            m_rx_data_fifo = m_rx_error_fifo = 0U;
            m_rx_bit = 0;
            m_rx_one_cnt = 0;
            m_rx_sync_fsm = FSMStates.SYNC_FSM_HUNT;
            m_tx_count = 0;
            m_rr0 &= ~RR0.RR0_RX_CHAR_AVAILABLE;
            m_rr0 |= RR0.RR0_SYNC_HUNT;
            m_rr1 &= ~(RR1.RR1_PARITY_ERROR | RR1.RR1_RX_OVERRUN_ERROR | RR1.RR1_CRC_FRAMING_ERROR | RR1.RR1_END_OF_FRAME);

            // disable receiver
            m_wr3 &= ~WR3.WR3_RX_ENABLE;

            // disable transmitter
            m_wr5 &= ~WR5.WR5_TX_ENABLE;
            m_rr0 |= (RR0.RR0_TX_BUFFER_EMPTY | RR0.RR0_TX_UNDERRUN);
            m_rr1 |= RR1.RR1_ALL_SENT;
            m_tx_flags = 0;
            m_tx_delay = 0xFF; // ~0
            m_all_sent_delay = 0;
            m_tx_in_pkt = false;
            m_tx_forced_sync = true;
            m_txd = 1;
            out_txd_cb(1);
            m_tx_sr = (uint)0xFFFFFFFF; // ~0

            // Disable wait & ready
            m_wr1 &= ~WR1.WR1_WRDY_ENABLE;
            update_wait_ready();

            // reset external lines
            m_rts = 1;
            m_dtr = 1;
            out_rts_cb(m_rts);
            out_dtr_cb(m_dtr);

            // reset interrupts
            m_uart.clear_interrupt((byte)m_index, (byte)InterruptBits.INT_TRANSMIT);
            m_uart.clear_interrupt((byte)m_index, (byte)InterruptBits.INT_RECEIVE);
            reset_ext_status();

            //// FIXME: should this actually reset all the interrupts, or just the prioritization (daisy chain) logic?
            if (m_index == CHANNEL.A)
                m_uart.reset_interrupts();

            if (m_deviceType == DeviceType.MK68564)
            {
                m_tx_auto_enable = false;
                m_brg_tc = 0;
                m_brg_control = 0;
                m_brg_state = false;

                //TODO: m_brg_timer->adjust(attotime::never);
            }
        }


        bool is_tx_idle()
        {
            return (m_tx_sr & TX_SR_MASK) == TX_SR_MASK;
        }


        /// <summary>
        /// transmit_enable - start transmission if conditions met
        /// </summary>
        void transmit_enable()
        {
            //LOGTX("%s\n", FUNCNAME);

            if (transmit_allowed())
            {
                if (is_tx_idle())
                {
                    if ((m_wr4 & WR4.WR4_STOP_BITS_MASK) == WR4.WR4_STOP_BITS_SYNC)
                    {
                        //LOGTX("Channel %c synchronous transmit enabled - load sync pattern\n", 'A' + m_index);
                        tx_setup_idle();
                        m_tx_forced_sync = false;
                        update_wait_ready();
                    }
                    else if ((m_rr0 & RR0.RR0_TX_BUFFER_EMPTY) == 0)
                        async_tx_setup();
                }
            }
            else
            {
                // Send at least 1 sync once tx is re-enabled
                m_tx_forced_sync = true;
                //LOGBIT("tx forced set 1\n");

                // If tx is disabled during CRC transmission, flag/sync is sent for the remaining bits
                if ((m_tx_flags & FlagBitmap.TX_FLAG_CRC_TX) != FlagBitmap.TX_FLAG_NONE)
                {
                    m_tx_flags = FlagBitmap.TX_FLAG_FRAMING;
                    set_tx_empty(false, (m_rr0 & RR0.RR0_TX_BUFFER_EMPTY) != 0);
                }
                m_tx_in_pkt = false;
                // Not sure if RR0_TX_UNDERRUN is set when tx is disabled. It certainly makes sense to be that way.
                m_rr0 |= RR0.RR0_TX_UNDERRUN;
            }
        }

        /// <summary>
        /// transmit_complete - transmit shift register empty
        /// </summary>
        void transmit_complete()
        {
            //if (m_rts==0) LOGTX("%s %s\n", FUNCNAME, tag());

            if ((m_wr4 & WR4.WR4_STOP_BITS_MASK) == WR4.WR4_STOP_BITS_SYNC)
                sync_tx_sr_empty();
            else if (transmit_allowed() && ((m_rr0 & RR0.RR0_TX_BUFFER_EMPTY) == 0))
                async_tx_setup(); // async mode, with data available
                                  //else
                                  //	LOGTX("%s() \"%s \"Channel %c Transmit buffer empty m_wr5:%02x\n", FUNCNAME, owner()->tag(), 'A' + m_index, m_wr5);
        }



        /// <summary>
        /// sync_tx_sr_empty - set up next chunk of bits to send
        /// </summary>
        void sync_tx_sr_empty()
        {

            if (m_deviceType == DeviceType.Z80Dart)
            {
                //LOG("%s (sync mode not supported by DART)\n", FUNCNAME);
                return;
            }



            if (!transmit_allowed())
            {
                //if (m_rts==0) LOGTX("%s() Channel %c Transmitter Disabled m_wr5:%02x\n", FUNCNAME, 'A' + m_index, m_wr5);
                m_tx_flags = 0;
            }
            else if (m_tx_forced_sync ||
                     ((m_rr0 & RR0.RR0_TX_BUFFER_EMPTY) != 0 && (((m_rr0 & RR0.RR0_TX_UNDERRUN) != 0) || (m_wr5 & WR5.WR5_TX_CRC_ENABLE) == 0)))
            {
                //LOGBIT("tx forced = %d\n", m_tx_forced_sync);
                m_tx_forced_sync = false;

                if ((m_rr0 & RR0.RR0_TX_UNDERRUN) == 0)
                {
                    m_rr0 |= RR0.RR0_TX_UNDERRUN;
                    trigger_ext_int();
                }
                // TODO: Check
                // if ((m_tx_flags & (TX_FLAG_CRC_TX | TX_FLAG_DATA_TX)) && (m_wr1 & WR1_TX_INT_ENABLE))
                //  // At the beginning of the sync/flag sequence that closes a frame, send tx interrupt
                //  m_uart->trigger_interrupt(m_index, INT_TRANSMIT);
                if ((m_tx_flags & FlagBitmap.TX_FLAG_CRC_TX) != 0)
                {
                    // At the end of CRC transmission, set tx empty
                    m_tx_flags = 0;
                    set_tx_empty(false, (m_rr0 & RR0.RR0_TX_BUFFER_EMPTY) != 0);
                }
                tx_setup_idle();
            }
            else if ((m_rr0 & RR0.RR0_TX_BUFFER_EMPTY) == 0)
            {
                //LOGTX("%s() Channel %c Transmit Data Byte '%02x' m_wr5:%02x\n", FUNCNAME, 'A' + m_index, m_tx_data, m_wr5);
                tx_setup(m_tx_data, get_tx_word_length(), false, false, false);
                // empty transmit buffer
                set_tx_empty(false, true);
            }
            else
            {
                //LOGTX("%s() Channel %c Transmit FCS '%04x' m_wr5:%02x\n", FUNCNAME, 'A' + m_index, m_tx_crc, m_wr5);

                // Send CRC. 16 bits are counted by loading 2 flag/sync bytes into tx SR (these bits
                // are actually sent out when tx is disabled during CRC transmission)
                ushort flags = 0;
                switch ((WR4)(m_wr4 & WR4.WR4_SYNC_MODE_MASK))
                {
                    case WR4.WR4_SYNC_MODE_8_BIT:
                    case WR4.WR4_SYNC_MODE_EXT:
                        flags = (ushort)(m_wr6 << 8 | m_wr6);
                        break;
                    case WR4.WR4_SYNC_MODE_16_BIT:
                        flags = (ushort)(m_wr6 | m_wr7 << 8);
                        break;
                    case WR4.WR4_SYNC_MODE_SDLC:
                        flags = 0x7e7e;
                        // In SDLC mode, invert CRC before sending it out
                        m_tx_crc = (ushort)~m_tx_crc;
                        // In addition, ensure at least 1 flag is sent out before next frame
                        m_tx_forced_sync = true;
                        break;
                }
                tx_setup(flags, 16, false, true, false);
                set_tx_empty(true, true);
                //LOGBIT("Send CRC=%04x\n", m_tx_crc);

                // set the underrun flag so it will send sync next time
                m_rr0 |= RR0.RR0_TX_UNDERRUN;
                trigger_ext_int();
            }
        }


        bool get_tx_empty()
        {
            // During CRC transmission, tx buffer is shown as full
            return ((m_rr0 & RR0.RR0_TX_BUFFER_EMPTY) != 0) &&
                ((m_tx_flags & FlagBitmap.TX_FLAG_CRC_TX) == 0);
        }

        void set_tx_empty(bool prev_state, bool new_state)
        {
            if (new_state)
                m_rr0 |= RR0.RR0_TX_BUFFER_EMPTY;
            else
                m_rr0 = m_rr0 & ~RR0.RR0_TX_BUFFER_EMPTY;

            update_wait_ready();

            bool curr_tx_empty = get_tx_empty();

            if (!prev_state && curr_tx_empty && ((m_wr1 & WR1.WR1_TX_INT_ENABLE) != 0))
            {
                m_uart.trigger_interrupt((byte)m_index, (byte)InterruptBits.INT_TRANSMIT);
            }
        }

        /// <summary>
        /// Update CRC
        /// </summary>
        /// <param name="crc"></param>
        /// <param name="bit"></param>
        void update_crc(ref ushort crc, bool bit)
        {

            bool crc16 = (m_wr5 & WR5.WR5_CRC16) != 0;

            if (BIT(crc, 15) ^ bit)
                crc = (ushort)((crc << 1) ^ (crc16 ? 0x8005 : 0x1021));
            else
                crc <<= 1;
        }

        /// <summary>
        ///  async_tx_setup - set up for asynchronous
        ///  transmission
        /// </summary>
        void async_tx_setup()
        {
#if LOG_TX
            if (LogOn) Logger.Log($"Z80SIO async_tx_setup Channel {(CHANNEL)m_index} Transmit Data Byte '0x{m_tx_data:X2}' m_wr5 [{m_wr5}]", Logger.LogLevel.Device);
            //LOGTX("%s() Channel %c Transmit Data Byte '%02x' m_wr5:%02x\n", FUNCNAME, 'A' + m_index, m_tx_data, m_wr5);
#endif

            // 5 bits: | 11x 1 | tx_data (8 bits) | 0 |
            // 6 bits: | 10x 1 | 000 | tx_data (6 bits) | 0 |
            // 7 bits: |  9x 1 | 000 | tx_data (7 bits) | 0 |
            // 8 bits: |  8x 1 | 000 | tx_data (8 bits) | 0 |
            // Add start bit on the right
            m_tx_sr = (uint)(m_tx_data) << 1;
            int wl = get_tx_word_length();
            if (wl != 5)
            {
                // Filter out bits to be ignored in m_tx_data				
                m_tx_sr = (uint)(m_tx_sr & ~((unchecked((uint)~0)) << (wl + 1)));
            }

            // Add 1s on the left
            m_tx_sr |= (uint)(0xFFFF << (wl + 4));

#if LOG_TX
            if (LogOn) Logger.Log($" - TX_SR {m_tx_sr & TX_SR_MASK:X5} TX_D 0x{m_tx_data:X2}", Logger.LogLevel.Device);
            //LOGBIT("TX_SR %05x TX_D %02x\n", m_tx_sr & TX_SR_MASK, m_tx_data);
#endif

            m_tx_parity = false;

            m_tx_flags = FlagBitmap.TX_FLAG_DATA_TX;

            // empty transmit buffer
            set_tx_empty(false, true);
            m_rr1 &= ~RR1.RR1_ALL_SENT;
            m_all_sent_delay = 0;
        }


        /// <summary>
        ///  reset_ext_status - reset external/status
        ///  condiotions
        /// </summary>
        void reset_ext_status()
        {
            // this will clear latched external pin state
            m_ext_latched = false;
            m_brk_latched = false;
            read_ext();

            // Clear any pending External interrupt
            m_uart.clear_interrupt((byte)m_index, (byte)InterruptBits.INT_EXTERNAL);
        }


        /// <summary>
        /// read_ext - copy external status to register
        /// </summary>
        void read_ext()
        {
            // clear to send
            if (m_cts != 0)
                m_rr0 = (m_rr0 & ~RR0.RR0_CTS);
            else
                m_rr0 |= RR0.RR0_CTS;

            // data carrier detect
            if (m_dcd != 0)
                m_rr0 = m_rr0 & ~RR0.RR0_DCD;
            else
                m_rr0 |= RR0.RR0_DCD;

            // sync is a general-purpose input in asynchronous mode
            if ((m_wr4 & WR4.WR4_STOP_BITS_MASK) != WR4.WR4_STOP_BITS_SYNC)
            {
                if (m_sync != 0)
                    m_rr0 = m_rr0 & ~RR0.RR0_SYNC_HUNT;
                else
                    m_rr0 |= RR0.RR0_SYNC_HUNT;
            }
        }

        /// <summary>
        ///  trigger_ext_int - trigger external signal
        ///  interrupt
        /// </summary>
        void trigger_ext_int()
        {
            // update line
            if (!m_ext_latched)
                read_ext();
            m_ext_latched = true;

            // trigger interrupt if enabled
            if ((m_wr1 & WR1.WR1_EXT_INT_ENABLE) != 0)
                m_uart.trigger_interrupt((byte)m_index, (byte)InterruptBits.INT_EXTERNAL);
        }


        /// <summary>
        /// get_clock_mode - get clock divisor
        /// </summary>
        /// <returns></returns>
        int get_clock_mode()
        {
            //LOG("%s %s\n",FUNCNAME, tag());
            int clocks = 1;

            switch (m_wr4 & WR4.WR4_CLOCK_RATE_MASK)
            {
                case WR4.WR4_CLOCK_RATE_X1: clocks = 1; break;
                case WR4.WR4_CLOCK_RATE_X16: clocks = 16; break;
                case WR4.WR4_CLOCK_RATE_X32: clocks = 32; break;
                case WR4.WR4_CLOCK_RATE_X64: clocks = 64; break;
            }

            return clocks;
        }

        /*
   From "uPD7201/7201A MULTI PROTOCOL SERIAL COMMUNICATION CONTROLLER" by NEC:
   "RTSA (Request to Send A): The state of the RTS bit (01 of the CR5 register) controls this pin. If
   the RTS bit is reset in the asynchronous mode, a high level will not be output on the RTS pin until
   all transmit characters are written and the all sent bit (D0 of the SR1 register) is set. In the
   synchronous mode, the state of the RTS bit is used as is. That is, when the RTS bit is 0, the RTS
   pin is 1. When the RTS bit is 1, the RTS pin is O."
   CR5 = m_wr5 and SR1 = m_rr1
*/
        void update_dtr_rts_break()
        {
            // //LOG("%s(%d) \"%s\" Channel %c \n", FUNCNAME, state, owner()->tag(), 'A' + m_index);
            //LOG("%s() \"%s\" Channel %c \n", FUNCNAME, owner()->tag(), 'A' + m_index);

            // RTS is affected by transmit queue state in asynchronous mode
            if ((m_wr5 & WR5.WR5_RTS) != 0)
                set_rts(0); // when the RTS bit is set, the _RTS output goes low
            else if (((m_wr4 & WR4.WR4_STOP_BITS_MASK) == WR4.WR4_STOP_BITS_SYNC) || ((m_rr1 & RR1.RR1_ALL_SENT) != 0))
                set_rts(1); // in synchronous mode, there's no automatic RTS

            // break immediately forces spacing condition on TxD output
            out_txd_cb(m_wr5.HasFlag(WR5.WR5_SEND_BREAK) ? (byte)0 : m_txd);

            // data terminal ready output follows the state programmed into the DTR bit
            set_dtr(m_wr5.HasFlag(WR5.WR5_DTR) ? (byte)0 : (byte)1);
        }


        /// <summary>
        /// get_rx_word_length - get receive word length
        /// </summary>
        /// <returns></returns>
        int get_rx_word_length()
        {
            //LOG("%s %s\n", FUNCNAME, tag());
            int bits = 5;

            switch (m_wr3 & WR3.WR3_RX_WORD_LENGTH_MASK)
            {
                case WR3.WR3_RX_WORD_LENGTH_5: bits = 5; break;
                case WR3.WR3_RX_WORD_LENGTH_6: bits = 6; break;
                case WR3.WR3_RX_WORD_LENGTH_7: bits = 7; break;
                case WR3.WR3_RX_WORD_LENGTH_8: bits = 8; break;
            }

            return bits;
        }


        /// <summary>
        /// get_tx_word_length - get transmit word length
        /// </summary>
        /// <returns></returns>
        int get_tx_word_length()
        {
            //LOG("%s\n", FUNCNAME);

            switch (m_wr5 & WR5.WR5_TX_WORD_LENGTH_MASK)
            {
                case WR5.WR5_TX_WORD_LENGTH_5: return 5;
                case WR5.WR5_TX_WORD_LENGTH_6: return 6;
                case WR5.WR5_TX_WORD_LENGTH_7: return 7;
                case WR5.WR5_TX_WORD_LENGTH_8: return 8;
            }

            return 5;
        }


        /// <summary>
        /// This register contains the status of the receive and transmit buffers; the
        /// DCD, CTS, and SYNC inputs; the Transmit Underrun/EOM latch; and the
        /// Break/Abort latch. 
        ///
        /// </summary>
        /// <returns></returns>
        RR0 do_sioreg_rr0()
        {
            RR0 tmp = m_rr0 & ~RR0.RR0_TX_BUFFER_EMPTY;
            if (get_tx_empty())
                tmp |= RR0.RR0_TX_BUFFER_EMPTY;

            //LOGR("%s: %02x\n", FUNCNAME, tmp);
            return tmp;
        }

        /*
		 * This register contains the Special Receive condition status bits and Residue
		 * codes for the I-Field in the SDLC Receive Mode. */
        RR1 do_sioreg_rr1()
        {
            //LOGR("%s\n", FUNCNAME);
            return m_rr1;
        }

        /* Z80-SIO Technical Manual: "This register contains the interrupt vector
		   written into WR2 if the Status Affects Vector control bit is not set.
		   If the control bit is set, it contains the modified vector listed in
		   the Status Affects Vector paragraph of the Write Register 1 section.
		   When this register is read, the vector returned is modified by the
		   highest priority interrupting condition at the time of the read. If
		   no interrupts are pending, the vector is modified with V3 = 0, V2 = 1, and
		   V1 = 1. This register is read only through Channel B."
		   Intel 8274 datasheet: "RR2 - Channel B: Interrupt Vector - Contains the interrupt
		   vector programmed in into WR2. If the status affects vector mode is selected (WR1:D2),
		   it containes the modified vector for the highest priority interrupt pending.
		   If no interrupts are pending the variable bits in the vector are set to one."
		   NEC upd7201 MPSC2 Technical Manual: "When the MPSC2 is used in vectored mode, the
		   contents of this register are placed on the bus during the appropriate portion of
		   interrupt acknowledge sequence. You can read the value of CR2B at any time.
		   This is particularly useful in determining the cause of an interrupt when using the
		   MPSC2 in Non-vectored mode."
		*/
        byte do_sioreg_rr2()
        {
            //LOGINT("%s %s Chan:%c\n", tag(), FUNCNAME, 'A' + m_index);

            // channel B only, channel A returns 0
            if (m_index == CHANNEL.A)
                return 0;
            else
                return m_uart.read_vector();
        }

        /// <summary>
        /// Reads the data port for a debugger: the character at the head of the receive FIFO, which
        /// stays there.
        /// </summary>
        /// <returns>
        /// The character <see cref="data_read"/> would return.
        /// </returns>
        internal byte PeekData() => (byte)m_rx_data_fifo;

        /// <summary>
        /// Reads the control port for a debugger: the register WR0 points at, with the pointer left as
        /// it is (a read puts it back to 0).
        /// </summary>
        /// <returns>
        /// The byte <see cref="control_read"/> would return.
        /// </returns>
        internal byte PeekControl() => PeekReadRegister((int)(m_wr0 & WR0.WR0_REGISTER_MASK));

        /// <summary>
        /// Debug-safe read of a logical Read-Register (RR0..RR2) for the Cli
        /// chip browser. Returns the same value a control read would, computed
        /// via the side-effect-free do_sioreg_rrN assemblers, without touching
        /// the WR0 register pointer. Never called on the execution path.
        /// </summary>
        /// <param name="rr">Logical register 0..2.</param>
        /// <returns>Register value, side-effect free; 0 for out-of-range.</returns>
        internal byte PeekReadRegister(int rr)
        {
            switch (rr)
            {
                case 0: return (byte)do_sioreg_rr0();
                case 1: return (byte)do_sioreg_rr1();
                case 2: return do_sioreg_rr2();
                default: return 0;
            }
        }

        /// <summary>
        /// Reads what was last written to a write register, for the chip browser.
        /// </summary>
        /// <param name="wr">
        /// The register number, 1 to 7. WR0 is a command, of which nothing is kept to look at.
        /// </param>
        /// <returns>
        /// The byte, or 0 for another number.
        /// </returns>
        internal byte PeekWriteRegister(int wr)
        {
            switch (wr)
            {
                case 1: return (byte)m_wr1;
                case 2: return (byte)m_wr2;
                case 3: return (byte)m_wr3;
                case 4: return (byte)m_wr4;
                case 5: return (byte)m_wr5;
                case 6: return m_wr6;
                case 7: return m_wr7;
                default: return 0;
            }
        }

#if false
		/// <summary>
		/// control_read - read control register
		/// REPLACED BY ReadStatus()
		/// </summary>
		/// <returns></returns>
		byte control_read()
		{
			byte data = 0;
			WR0 reg = m_wr0 & WR0.WR0_REGISTER_MASK;

			//LOG("%s %s\n",FUNCNAME, tag());

			// mask out register index
			//if (!machine().side_effects_disabled())
			//	m_wr0 = (m_wr0 & ~WR0.WR0_REGISTER_MASK);

			switch ((ReadRegisters)reg)
			{
				case ReadRegisters.REG_RR0_STATUS: data = (byte)do_sioreg_rr0(); break;
				case ReadRegisters.REG_RR1_SPEC_RCV_COND: data = (byte)do_sioreg_rr1(); break;
				case ReadRegisters.REG_RR2_INTERRUPT_VECT: data = do_sioreg_rr2(); break;
				default:
					//logerror("Z80SIO \"%s\" Channel %c : Unsupported RRx register:%02x\n", owner()->tag(), 'A' + m_index, reg);
					//LOG("%s %s unsupported register:%02x\n", FUNCNAME, tag(), reg);
					break;
			}

			//LOGR(" * %s %c Reg %02x -> %02x - %s\n", tag(), 'A' + m_index, reg, data, std::array < char const *, 3 >
			//	 { { "RR0 status register", "RR1 - Special Receive Conditions", "RR2 - Interrupt Vector"} }
			//[reg]);
			return data;
		}
#endif
        #region Control Write


        /// <summary>
        /// SIO CRC Initialization Code handling - candidate for breaking out in a z80sio_base class
        /// Handle the WR0 CRC Reset/Init bits separatelly, needed by derived devices separatelly from the commands */
        /// </summary>
        /// <param name="data"></param>
        void do_sioreg_wr0_resets(WR0 data)
        {
            //LOG("%s\n", FUNCNAME);			
            switch (data & WR0.WR0_CRC_RESET_CODE_MASK)
            {
                case WR0.WR0_CRC_RESET_NULL:
                    //LOGCMD("Z80SIO Channel %c : CRC_RESET_NULL\n", 'A' + m_index);
                    break;

                case WR0.WR0_CRC_RESET_RX: /* In Synchronous mode: all Os (zeros) (CCITT-O CRC-16) */
                    //LOGCMD("Z80SIO Channel %c : CRC_RESET_RX\n", 'A' + m_index);

                    m_rx_crc = (ushort)(((m_wr4 & WR4.WR4_SYNC_MODE_MASK) == WR4.WR4_SYNC_MODE_SDLC) ? ~0 : 0);
                    m_rx_crc_en = false;
                    break;

                case WR0.WR0_CRC_RESET_TX: /* In HDLC mode: all 1s (ones) (CCITT-1) */
                    //LOGCMD("Z80SIO Channel %c : CRC_RESET_TX\n", 'A' + m_index);

                    m_tx_crc = (ushort)(((m_wr4 & WR4.WR4_SYNC_MODE_MASK) == WR4.WR4_SYNC_MODE_SDLC) ? ~0 : 0);
                    break;
                case WR0.WR0_CRC_RESET_TX_UNDERRUN: /* Resets Tx underrun/EOM bit (D6 of the SRO register) */
                    //LOGCMD("Z80SIO Channel %c : CRC_RESET_TX_UNDERRUN\n", 'A' + m_index);

                    // Command is accepted in active part of packet only
                    if (m_tx_in_pkt)
                        m_rr0 &= ~RR0.RR0_TX_UNDERRUN;
                    //					else
                    //						LOGCMD(" - not accepted as not in active part of packet\n");
                    break;
                default: /* Will not happen unless someone messes with the mask */
                    //logerror("Z80SIO Channel %c : %s Wrong CRC reset/init command:%02x\n", 'A' + m_index, FUNCNAME, data & WR0_CRC_RESET_CODE_MASK);
                    break;
            }
        }

        void do_sioreg_wr0(WR0 data)
        {
            m_wr0 = data;

#if LOG_SETUP
            if (LogOn && (data & WR0.WR0_COMMAND_MASK) != WR0.WR0_NULL)
                Logger.Log($"Z80SIO Channel {(CHANNEL)m_index} Reg 0 <- {data}", Logger.LogLevel.Device);
            //	LOGSETUP("\n * %s %c Reg %02x <- %02x \n", owner()->tag(), 'A' + m_index, 0, data);
#endif

            switch (data & WR0.WR0_COMMAND_MASK)
            {
                case WR0.WR0_NULL:
#if LOG_SETUP
                    if (LogOn) Logger.Log($"Z80SIO Channel {(CHANNEL)m_index} Null command", Logger.LogLevel.Device);
#endif

                    //LOGCMD("%s Ch:%c : Null command\n", FUNCNAME, 'A' + m_index);
                    break;
                case WR0.WR0_SEND_ABORT:
                    // TODO: what actually happens if you try this in a mode other than SDLC?
                    if ((m_wr4 & (WR4.WR4_STOP_BITS_MASK | WR4.WR4_SYNC_MODE_MASK)) != (WR4.WR4_STOP_BITS_SYNC | WR4.WR4_SYNC_MODE_SDLC))
                    {
                        //LOGCMD("%s Ch:%c : Send abort command (not in SDLC mode, ignored)\n", FUNCNAME, 'A' + m_index);
#if LOG_CMD
                        if (LogOn) Logger.Log($"Z80SIO Channel {(CHANNEL)m_index} Send abort command (not in SDLC mode, ignored)", Logger.LogLevel.Device);
#endif

                    }
                    else
                    {
                        //LOGCMD("%s Ch:%c : Send abort command\n", FUNCNAME, 'A' + m_index);
#if LOG_CMD
                        if (LogOn) Logger.Log($"Z80SIO Channel {(CHANNEL)m_index} Send abort command", Logger.LogLevel.Device);
#endif
                        bool prev_tx_empty = get_tx_empty();
                        tx_setup(0xff, 8, true, false, true);
                        set_tx_empty(prev_tx_empty, true);
                    }
                    break;
                case WR0.WR0_RESET_EXT_STATUS:
                    reset_ext_status();
                    //LOGINT("%s Ch:%c : Reset External/Status Interrupt\n", FUNCNAME, 'A' + m_index);
#if LOG_INT
                    if (LogOn) Logger.Log($"Z80SIO Channel {(CHANNEL)m_index} Reset External/Status Interrupt", Logger.LogLevel.Device);
#endif

                    break;
                case WR0.WR0_CHANNEL_RESET:
                    // channel reset
                    //LOGCMD("%s Ch:%c : Channel Reset\n", FUNCNAME, 'A' + m_index);
#if LOG_CMD
                    if (LogOn) Logger.Log($"Z80SIO Channel {(CHANNEL)m_index} Channel Reset", Logger.LogLevel.Device);
#endif

                    device_reset();
                    break;
                case WR0.WR0_ENABLE_INT_NEXT_RX:
                    // enable interrupt on next receive character
                    //LOGINT("%s Ch:%c : Enable Interrupt on Next Received Character\n", FUNCNAME, 'A' + m_index);
#if LOG_INT
                    if (LogOn) Logger.Log($"Z80SIO Channel {(CHANNEL)m_index} Enable Interrupt on Next Received Character", Logger.LogLevel.Device);
#endif

                    m_rx_first = true;
                    break;
                case WR0.WR0_RESET_TX_INT:
#if LOG_CMD
                    if (LogOn) Logger.Log($"Z80SIO Channel {(CHANNEL)m_index} Reset Transmitter Interrupt Pending", Logger.LogLevel.Device);
#endif
                    //LOGCMD("%s Ch:%c : Reset Transmitter Interrupt Pending\n", FUNCNAME, 'A' + m_index);
                    // reset transmitter interrupt pending
                    m_uart.clear_interrupt((int)m_index, (byte)InterruptBits.INT_TRANSMIT);
                    break;
                case WR0.WR0_ERROR_RESET:
                    // error reset
                    //LOGCMD("%s Ch:%c : Error Reset\n", FUNCNAME, 'A' + m_index);
#if LOG_CMD
                    if (LogOn) Logger.Log($"Z80SIO Channel {(CHANNEL)m_index} Error Reset", Logger.LogLevel.Device);
#endif


                    bool b1 = WR1.WR1_RX_INT_FIRST == (m_wr1 & WR1.WR1_RX_INT_MODE_MASK);
                    bool b2 = (m_rr1 & (RR1.RR1_CRC_FRAMING_ERROR | RR1.RR1_RX_OVERRUN_ERROR | RR1.RR1_END_OF_FRAME)) != 0;

                    if (b1 && b2)
                    {
                        // clearing framing and overrun errors advances the FIFO
                        // TODO: Intel 8274 manual doesn't mention this behaviour - is it specific to Z80 SIO?
                        m_rr1 &= ~(RR1.RR1_END_OF_FRAME | RR1.RR1_CRC_FRAMING_ERROR | RR1.RR1_RX_OVERRUN_ERROR | RR1.RR1_PARITY_ERROR);
                        advance_rx_fifo();
                    }
                    else
                    {
                        m_rr1 &= ~(RR1.RR1_END_OF_FRAME | RR1.RR1_CRC_FRAMING_ERROR | RR1.RR1_RX_OVERRUN_ERROR | RR1.RR1_PARITY_ERROR);
                        update_rx_int();
                    }
                    break;
                case WR0.WR0_RETURN_FROM_INT:
#if LOG_INT
                    if (LogOn) Logger.Log($"Z80SIO Channel {(CHANNEL)m_index} Return from interrupt", Logger.LogLevel.Device);
#endif
                    //LOGINT("%s Ch:%c : Return from interrupt\n", FUNCNAME, 'A' + m_index);
                    if (m_index == CHANNEL.A)
                        m_uart.return_from_interrupt();
                    break;
                default:
                    //LOG("Z80SIO Channel %c : Unsupported WR0 command %02x mask %02x\n", 'A' + m_index, data, WR0_REGISTER_MASK);
                    if (LogOn) Logger.Log($"Z80SIO Channel {(CHANNEL)m_index} Unsupported WR0 command 0x{(byte)data:X2} [{data}] mask 0x{(WR0.WR0_REGISTER_MASK)}", Logger.LogLevel.Device);
                    break;

            }
            do_sioreg_wr0_resets(data);
        }


        private readonly string[] intModes = { "Disabled", "on First Character", "on All Characters, Parity Affects Vector", "on All Characters" };

        void do_sioreg_wr1(WR1 data)
        {
            /* TODO: implement vector modifications when WR1 bit D2 is changed */
            m_wr1 = data;

#if LOG_SETUP
            if (LogOn) Logger.Log($"Z80SIO Channel {(CHANNEL)m_index}", Logger.LogLevel.Device);

            if (LogOn) Logger.Log($" - External Interrupt Enable: {(data & WR1.WR1_EXT_INT_ENABLE) != 0}", Logger.LogLevel.Device);
            if (LogOn) Logger.Log($" - Transmit Interrupt Enable: {(data & WR1.WR1_TX_INT_ENABLE) != 0}", Logger.LogLevel.Device);
            if (LogOn) Logger.Log($" - Status Affects Vector: {(data & WR1.WR1_STATUS_VECTOR) != 0}", Logger.LogLevel.Device);
            if (LogOn) Logger.Log($" - Wait/Ready Enable: {(data & WR1.WR1_WRDY_ENABLE) != 0}", Logger.LogLevel.Device);
            if (LogOn) Logger.Log($" - Wait/Ready Function: {(((data & WR1.WR1_WRDY_FUNCTION) != 0) ? "Ready" : "Wait")}", Logger.LogLevel.Device);
            if (LogOn) Logger.Log($" - Wait/Ready on: {(((data & WR1.WR1_WRDY_ON_RX_TX) != 0) ? "Rx" : "Tx")}", Logger.LogLevel.Device);
            if (LogOn) Logger.Log($" - Receiver Interrupt: {intModes[((byte)m_wr2 >> 3) & 0x03]}", Logger.LogLevel.Device);


            //LOGSETUP("Z80SIO \"%s\" Channel %c :\n", owner()->tag(), 'A' + m_index);
            //LOGSETUP(" - External Interrupt Enable %u\n", (data & WR1_EXT_INT_ENABLE) ? 1 : 0);
            //LOGSETUP(" - Transmit Interrupt Enable %u\n", (data & WR1_TX_INT_ENABLE) ? 1 : 0);
            //LOGSETUP(" - Status Affects Vector %u\n", (data & WR1_STATUS_VECTOR) ? 1 : 0);
            //LOGSETUP(" - Wait/Ready Enable %u\n", (data & WR1_WRDY_ENABLE) ? 1 : 0);
            //LOGSETUP(" - Wait/Ready Function %s\n", (data & WR1_WRDY_FUNCTION) ? "Ready" : "Wait");
            //LOGSETUP(" - Wait/Ready on %s\n", (data & WR1_WRDY_ON_RX_TX) ? "Rx" : "Tx");
            //LOGSETUP(" - Receiver Interrupt %s\n", std::array < char const *, 4 >
            //	 { { "Disabled", "on First Character", "on All Characters, Parity Affects Vector", "on All Characters"} }
            //[(m_wr2 >> 3) &0x03]);
#endif

            update_wait_ready();
        }

        void do_sioreg_wr2(WR2 data)
        {
            m_wr2 = data;

#if LOG_SETUP
            if (LogOn) Logger.Log($"Z80SIO Channel {(CHANNEL)m_index}", Logger.LogLevel.Device);

            if (m_index == CHANNEL.A)
            {

                // RONY TODO: Finish logging
                if (LogOn) Logger.Log($" - INT/DMA priority and mode: 0x{((byte)m_wr2 & 0x07):X2}", Logger.LogLevel.Device);
                Logger.Log($" - Interrupt mode:    x", Logger.LogLevel.Device);
                Logger.Log($" - Vector mode:       x", Logger.LogLevel.Device);
                Logger.Log($" - WRx INT mask:      x", Logger.LogLevel.Device);
                Logger.Log($" - Pin 10:            x", Logger.LogLevel.Device);
            }
            else
            {
                if (LogOn) Logger.Log($" - Interrupt Vector 0x{((byte)data):X2}", Logger.LogLevel.Device);
            }
#endif
            //LOGSETUP("Z80SIO \"%s\" Channel %c : ", owner()->tag(), 'A' + m_index);
            //if (m_index == 0)
            //{
            //	LOGSETUP(" - INT/DMA priority and mode: %02x\n", m_wr2 & 0x07);
            //	LOGSETUP(" - Interrupt mode: %s\n", std::array < char const *, 4 > { { "85-1", "85-2", "85-3", "86"} }
            //	[(m_wr2 >> 3) &0x03]);
            //	LOGSETUP(" - Vector mode: %s\n", (m_wr2 & 0x20) ? "Vectored" : "Non-vectored");
            //	LOGSETUP(" - Rx INT mask: %d\n", (m_wr2 >> 6) & 0x01);
            //	LOGSETUP(" - Pin 10: %s\n", (m_wr2 & 0x80) ? "SYNCB" : "RTSB");
            //}
            //else
            //{
            //	LOGSETUP("Interrupt Vector %02x\n", m_wr2);
            //}
        }

        void do_sioreg_wr3(WR3 data)
        {

#if LOG_SETUP
            if (LogOn) Logger.Log($"Z80SIO Channel {(CHANNEL)m_index}", Logger.LogLevel.Device);

            if (LogOn) Logger.Log($" - Receiver Enable: {(data & WR3.WR3_RX_ENABLE) != 0}", Logger.LogLevel.Device);
            if (LogOn) Logger.Log($" - Sync Character Load Inhibit: {(data & WR3.WR3_SYNC_CHAR_LOAD_INHIBIT) != 0}", Logger.LogLevel.Device);
            if (LogOn) Logger.Log($" - Receive CRC Enable: {(data & WR3.WR3_RX_CRC_ENABLE) != 0}", Logger.LogLevel.Device);
            if (LogOn) Logger.Log($" - Auto Enables: {(data & WR3.WR3_AUTO_ENABLES) != 0}", Logger.LogLevel.Device);
            if (LogOn) Logger.Log($" - Enter Hunt Phase: {(data & WR3.WR3_ENTER_HUNT_PHASE) != 0}", Logger.LogLevel.Device);


            //LOGSETUP("Z80SIO Channel %c : Receiver Enable %u\n", 'A' + m_index, (data & WR3_RX_ENABLE) ? 1 : 0);
            //LOGSETUP("Z80SIO Channel %c : Sync Character Load Inhibit %u\n", 'A' + m_index, (data & WR3_SYNC_CHAR_LOAD_INHIBIT) ? 1 : 0);
            //LOGSETUP("Z80SIO Channel %c : Receive CRC Enable %u\n", 'A' + m_index, (data & WR3_RX_CRC_ENABLE) ? 1 : 0);
            //LOGSETUP("Z80SIO Channel %c : Auto Enables %u\n", 'A' + m_index, (data & WR3_AUTO_ENABLES) ? 1 : 0);
            //LOGSETUP("Z80SIO Channel %c : Enter Hunt Phase %u\n", 'A' + m_index, (data & WR3_ENTER_HUNT_PHASE) ? 1 : 0);

#endif

            bool was_allowed = receive_allowed();
            m_wr3 = data;
            if (LogOn) Logger.Log($"Z80SIO Channel {(CHANNEL)m_index} - Receiver Bits/Character: {get_rx_word_length()}", Logger.LogLevel.Device);// depends on m_wr3 being updated


            if (!was_allowed && receive_allowed())
            {
                receive_enabled();
            }
            else if ((data & WR3.WR3_ENTER_HUNT_PHASE) != 0 && ((m_wr4 & WR4.WR4_STOP_BITS_MASK) == WR4.WR4_STOP_BITS_SYNC))
            {
                // TODO: should this re-initialise hunt logic if already in hunt phase for 8-bit/16-bit/SDLC sync?
                enter_hunt_mode();
            }
        }

        private readonly string[] syncModes = { "Monosync", "Bisync", "HDLC/SDLC", "External" };

        void do_sioreg_wr4(WR4 data)
        {
            m_wr4 = data;

#if LOG_SETUP
            if (LogOn) Logger.Log($"Z80SIO Channel {(CHANNEL)m_index}", Logger.LogLevel.Device);
            if (LogOn) Logger.Log($" - Parity Enable: {(data & WR4.WR4_PARITY_ENABLE) != 0}", Logger.LogLevel.Device);

            string strParity = ((data & WR4.WR4_PARITY_EVEN)) != 0 ? "EVEN" : "ODD";
            if (LogOn) Logger.Log($" - Parity: {strParity}", Logger.LogLevel.Device);

            //LOGSETUP("Z80SIO \"%s\" Channel %c : Parity Enable %u\n", owner()->tag(), 'A' + m_index, (data & WR4_PARITY_ENABLE) ? 1 : 0);
            //LOGSETUP("Z80SIO \"%s\" Channel %c : Parity %s\n", owner()->tag(), 'A' + m_index, (data & WR4_PARITY_EVEN) ? "Even" : "Odd");


            if ((m_wr4 & WR4.WR4_STOP_BITS_MASK) == WR4.WR4_STOP_BITS_SYNC)
            {
                string activeMode = syncModes[((byte)m_wr4 >> 4) & 0x03];
                if (LogOn) Logger.Log($" - Synchronous Mode: {activeMode}", Logger.LogLevel.Device);
            }

            //			LOGSETUP("Z80SIO \"%s\" Channel %c : Synchronous Mode %s\n", owner()->tag(), 'A' + m_index,
            //				std::array < char const *, 4 > {  }
            //		[(m_wr4 >> 4) &0x03]);
            else
            {
                int bits = ((((byte)(m_wr4 & WR4.WR4_STOP_BITS_MASK)) >> 2) + 1) / 2;

                if (LogOn) Logger.Log($" - Stop Bits: {bits}", Logger.LogLevel.Device);
                if (LogOn) Logger.Log($" - Clock Mode: 0x{get_clock_mode():X2}", Logger.LogLevel.Device);

                //			LOGSETUP("Z80SIO \"%s\" Channel %c : Stop Bits %g\n", owner()->tag(), 'A' + m_index,.);
                //		LOGSETUP("Z80SIO \"%s\" Channel %c : Clock Mode %uX\n", owner()->tag(), 'A' + m_index, );
            }
#endif
        }

        void do_sioreg_wr5(WR5 data)
        {
            m_wr5 = data;

#if LOG_SETUP
            bool txEnable = ((data & WR5.WR5_TX_ENABLE) != 0);

            if (LogOn) Logger.Log($"Z80SIO Channel {(CHANNEL)m_index}", Logger.LogLevel.Device);
            if (LogOn) Logger.Log($" - Transmitter Enable: {txEnable}", Logger.LogLevel.Device);
            if (LogOn) Logger.Log($" - Transmitter Bits/Character: {get_tx_word_length()}", Logger.LogLevel.Device);
            if (LogOn) Logger.Log($" - Transmit CRC Enable: {(data & WR5.WR5_TX_CRC_ENABLE) != 0}", Logger.LogLevel.Device);

            bool polynomial = (data & WR5.WR5_CRC16) != 0;
            string poly = polynomial ? "CRC-16" : "SDLC";
            if (LogOn) Logger.Log($" - {poly} Frame Check Polynomial ", Logger.LogLevel.Device);

            if (LogOn) Logger.Log($" - Send Break: {(data & WR5.WR5_SEND_BREAK) != 0}", Logger.LogLevel.Device);
            if (LogOn) Logger.Log($" - Request to Send: {(data & WR5.WR5_RTS) != 0}", Logger.LogLevel.Device);
            if (LogOn) Logger.Log($" - Data Terminal Ready: {(data & WR5.WR5_DTR) != 0}", Logger.LogLevel.Device);
#endif

            if ((~data & WR5.WR5_TX_ENABLE) != 0)
                m_uart.clear_interrupt((int)m_index, (byte)InterruptBits.INT_TRANSMIT);
        }

        void do_sioreg_wr6(byte data)
        {
#if LOG_SETUP
            if (LogOn) Logger.Log($"Z80SIO Channel {(CHANNEL)m_index}", Logger.LogLevel.Device);
            if (LogOn) Logger.Log($" - Transmit Sync/Sync 1/SDLC Address: 0x{data:X2}", Logger.LogLevel.Device);

            //LOGSETUP("Z80SIO \"%s\" Channel %c : Transmit Sync/Sync 1/SDLC Address %02x\n", owner()->tag(), 'A' + m_index, data);
#endif
            m_wr6 = data;
        }

        void do_sioreg_wr7(byte data)
        {
            //LOGSETUP("Z80SIO \"%s\" Channel %c : Receive Sync/Sync 2/SDLC Flag %02x\n", owner()->tag(), 'A' + m_index, data);
            m_wr7 = data;
        }


        /// <summary>
        /// Whether a text for the chip log would be read by anybody. Asked before a text is built:
        /// <see cref="Logger.Log"/> looks at the level only after its text is made.
        /// </summary>
        private static bool LogOn => Logger.IsLogEnabled(Logger.LogLevel.Device);

        /// <summary>
        /// Write to the SIO channel's control (command) register. The first write
        /// selects which internal Write Register (WR0-WR7) to target; subsequent
        /// writes go to that register. Per Zilog Z8440 Technical Manual §3.
        /// </summary>
        /// <param name="data">Byte value to write to the selected write register.</param>
        public void control_write(byte data)
        {
            WriteRegisters reg = ((WriteRegisters)(m_wr0 & WR0.WR0_REGISTER_MASK));

            if (reg != 0)
            {
                if (LogOn) Logger.Log($"Z80SIO Channel {(CHANNEL)m_index} Reg {reg} <- 0x{data:X2}", Logger.LogLevel.Device);
                //LOGSETUP(" * %s %c Reg %02x <- %02x - %s\n", tag(), 'A' + m_index, reg, data, std::array < char const *, 8 > { { "WR0", "WR1", "WR2", "WR3", "WR4", "WR5", "WR6", "WR7"} } [reg]);

                // mask out register index
                m_wr0 = m_wr0 & ~WR0.WR0_REGISTER_MASK;
            }

            //LOG("%s(%02x) reg %02x\n", FUNCNAME, data, reg);

            switch (reg)
            {
                case WriteRegisters.REG_WR0_COMMAND_REGPT:
                    do_sioreg_wr0((WR0)data);
                    break;
                case WriteRegisters.REG_WR1_INT_DMA_ENABLE:
                    do_sioreg_wr1((WR1)data);
                    m_uart.check_interrupts();
                    break;

                case WriteRegisters.REG_WR2_INT_VECTOR:
                    do_sioreg_wr2((WR2)data);
                    break;

                case WriteRegisters.REG_WR3_RX_CONTROL:
                    do_sioreg_wr3((WR3)data);
                    break;

                case WriteRegisters.REG_WR4_RX_TX_MODES:
                    do_sioreg_wr4((WR4)data);
                    update_dtr_rts_break();
                    break;

                case WriteRegisters.REG_WR5_TX_CONTROL:
                    do_sioreg_wr5((WR5)data);
                    update_dtr_rts_break();
                    transmit_enable();
                    break;

                case WriteRegisters.REG_WR6_SYNC_OR_SDLC_A:
                    do_sioreg_wr6(data);
                    break;

                case WriteRegisters.REG_WR7_SYNC_OR_SDLC_F:
                    do_sioreg_wr7(data);
                    break;
                default:
                    if (LogOn) Logger.Log($"Z80SIO {m_tag} : Unsupported WRx register:{(byte)reg:X2}", Logger.LogLevel.Device);
                    break;
            }
        }



        #endregion Control Write

        #region Data Read

        /// <summary>
        /// data_read - read data register
        /// </summary>
        /// <returns></returns>
        public byte data_read()
        {
            byte rx = (byte)m_rx_data_fifo;



            //if (!machine().side_effects_disabled())
            {
                // framing and overrun errors need to be cleared to advance the FIFO in interrupt-on-first mode
                // TODO: Intel 8274 manual doesn't mention this behaviour - is it specific to Z80 SIO?
                if ((WR1.WR1_RX_INT_FIRST != (m_wr1 & WR1.WR1_RX_INT_MODE_MASK)) || (m_rr1 & (RR1.RR1_CRC_FRAMING_ERROR | RR1.RR1_RX_OVERRUN_ERROR)) == 0)
                    advance_rx_fifo();

                //LOG("Z80SIO \"%s\" Channel %c : Data Register Read '%02x'\n", owner()->tag(), 'A' + m_index, data);
            }

            return rx;

        }

        #endregion Data Read

        #region Data Write
        /// <summary>
        /// data_write - write data register
        /// </summary>
        /// <param name="data"></param>
        public void data_write(byte data)
        {
            if (LogOn && (m_rr0 & RR0.RR0_TX_BUFFER_EMPTY) == 0)
                Logger.Log($"Z80SIO {m_tag} Channel A : Dropped Data Byte '{m_tx_data:X2}'", Logger.LogLevel.Device);

            if (LogOn) Logger.Log($"Z80SIO Channel {m_tag} : Queue Data Byte '{data:X2}'", Logger.LogLevel.Device);

            // Call OnTransmitData delegate when data is queued for transmission (for BYTE oriented integrations)
            m_uart.m_out_tx_data_cb((byte)m_index, data);


            // fill transmit buffer
            m_tx_data = data;
            set_tx_empty(get_tx_empty(), false);


            if ((m_wr4 & WR4.WR4_STOP_BITS_MASK) == WR4.WR4_STOP_BITS_SYNC)
            {
                Logger.Log("Z80SIO: WR4_STOP_BITS_SYNC detected", Logger.LogLevel.Device);
                m_tx_in_pkt = true;
            }
            else
            {
                // ALL_SENT is only meaningful in async mode, in sync mode it's always 1
                Logger.Log("Z80SIO: WR4_STOP_BITS_SYNC *not* detected", Logger.LogLevel.Device);

                m_rr1 &= ~RR1.RR1_ALL_SENT;
                m_all_sent_delay = 0;
            }

            bool async = ((m_wr4 & WR4.WR4_STOP_BITS_MASK) != WR4.WR4_STOP_BITS_SYNC);

            // clear transmit interrupt
            m_uart.clear_interrupt((int)m_index, (byte)InterruptBits.INT_TRANSMIT);

            // may be possible to transmit immediately (synchronous mode will load when sync pattern completes)
            if (async && is_tx_idle() && transmit_allowed())
                async_tx_setup();
        }

        #endregion Data Write



        #region Read Status


        /// <summary>
        /// control_read - read control register
        /// </summary>
        /// <returns></returns>
        public byte control_read()
        {

            byte data = 0;
            WR0 reg = (m_wr0 & WR0.WR0_REGISTER_MASK);

            //LOG("%s %s\n",FUNCNAME, tag());
            // mask out register index
            //			if (!machine().side_effects_disabled())
            m_wr0 &= ~WR0.WR0_REGISTER_MASK;

            switch ((ReadRegisters)reg)
            {
                case ReadRegisters.REG_RR0_STATUS:
                    data = (byte)do_sioreg_rr0();
                    if (LogOn) Logger.Log($"Z80SIO {m_tag} Read Status: 0x{data:X2}", Logger.LogLevel.Device);
                    break;

                case ReadRegisters.REG_RR1_SPEC_RCV_COND:
                    if (LogOn) Logger.Log($"Z80SIO {m_tag} Read Special Cond: 0x{data:X2}", Logger.LogLevel.Device);
                    data = (byte)do_sioreg_rr1();
                    break;

                case ReadRegisters.REG_RR2_INTERRUPT_VECT:
                    data = do_sioreg_rr2();
                    if (LogOn) Logger.Log($"Z80SIO {m_tag} Read Interrupt vector: 0x{data:X2}", Logger.LogLevel.Device);
                    break;

                default:
                    Logger.Log($"Z80SIO {m_tag} : Unsupported RRx register: {reg:X2}", Logger.LogLevel.Error);
                    break;
            }
            return data;
        }



        #endregion Read Status




        #region Helper functions


        /// <summary>
        /// Helper function to receive a full byte of data
        /// (Bypassing bit RX pin and clock ticking in the bitstream)
        /// </summary>
        /// <param name="data"></param>
        public void receive_byte(byte data)
        {

            int tail = _rxRingTail;
            int next = (tail + 1) & (RxRingSize - 1);
            if (next == _rxRingHead)
            {
                return; // full: the line overran, the byte is lost
            }
            _rxRing[tail] = data;
            _rxRingTail = next;

            /*
						// Set the data bit
						m_rxd = data;


						// Set up state to make it think we're receiving a complete byte
						m_rx_bit = 0;  // Start bit position
						m_rx_count = 0; // Ready to sample
						m_rx_sr = 0;    // Clear shift register

						rxc_w(1); // Rising edge to sample
						rxc_w(0); // Falling edge
			*/
        }

        /// <summary>
        /// Helper function to set the RX data bit input
        /// </summary>
        /// <param name="bit"></param>

        public void set_rx_bit(int bit)
        {
            m_rxd = bit;
        }

        /// <summary>
        /// advance_rx_fifo - move to next received byte
        /// </summary>
        void advance_rx_fifo()
        {
            if (m_rx_fifo_depth != 0)
            {
                if ((--m_rx_fifo_depth) != 0)
                {
                    // shift the FIFO
                    m_rx_data_fifo >>= 8;
                    m_rx_error_fifo >>= 8;

                    // load error status from the FIFO
                    m_rr1 = (m_rr1 & ~m_rr1_auto_reset) | ((RR1)(m_rx_error_fifo & 0xff) & ~RR1.RR1_HIDDEN_1ST_MARKER);


                }
                else
                {
                    // no more characters available in the FIFO
                    m_rr0 &= ~RR0.RR0_RX_CHAR_AVAILABLE;
                    update_wait_ready();
                }
            }
            update_rx_int();
        }

        internal RR1 get_special_rx_mask()
        {

#if true // new code 28.05.2025

            if ((m_wr1 & WR1.WR1_RX_INT_MODE_MASK) == WR1.WR1_RX_INT_DISABLE)
            {
                return 0;
            }
            else
            {
                RR1 mask = (((m_wr4 & WR4.WR4_STOP_BITS_MASK) == WR4.WR4_STOP_BITS_SYNC) ?
                    (RR1.RR1_RX_OVERRUN_ERROR | RR1.RR1_END_OF_FRAME) :
                    (RR1.RR1_RX_OVERRUN_ERROR | RR1.RR1_CRC_FRAMING_ERROR));

                if ((m_wr1 & WR1.WR1_RX_INT_MODE_MASK) == WR1.WR1_RX_INT_ALL_PARITY)
                    mask |= RR1.RR1_PARITY_ERROR;
                return mask;
            }


#else
			return (((m_wr4 & WR4.WR4_STOP_BITS_MASK) == WR4.WR4_STOP_BITS_SYNC) ?
				(RR1.RR1_RX_OVERRUN_ERROR | RR1.RR1_END_OF_FRAME) :
				(RR1.RR1_RX_OVERRUN_ERROR | RR1.RR1_CRC_FRAMING_ERROR));
#endif
        }



        void update_rx_int()
        {
            bool state = false;

            WR1 rx_int_mode = (m_wr1 & WR1.WR1_RX_INT_MODE_MASK);
            if (rx_int_mode != WR1.WR1_RX_INT_DISABLE)
            {
                if ((m_rr1 & get_special_rx_mask()) != 0)
                    state = true;
                else if (m_rx_fifo_depth > 0)
                {
                    // FIFO not empty
                    if (rx_int_mode != WR1.WR1_RX_INT_FIRST)
                        state = true;
                    else if ((m_rx_error_fifo & (byte)RR1.RR1_HIDDEN_1ST_MARKER) != 0)
                        state = true;
                }
            }

#if LOG_INT
            if (LogOn) Logger.Log($"rx {state} wr1 [{m_wr1}] rr1 [{m_rr1}] fd {m_rx_fifo_depth} ref {m_rx_error_fifo:X6}", Logger.LogLevel.Device);
#endif

            if (state)
                m_uart.trigger_interrupt((byte)m_index, (byte)InterruptBits.INT_RECEIVE);
            else
                m_uart.clear_interrupt((byte)m_index, (byte)InterruptBits.INT_RECEIVE);
        }




        /// <summary>
        /// receive_enabled - conditions have changed allowing reception to begin
        /// </summary>
        void receive_enabled()
        {
            bool sync_mode = ((m_wr4 & WR4.WR4_STOP_BITS_MASK) == WR4.WR4_STOP_BITS_SYNC);
            m_rx_count = sync_mode ? 0 : ((get_clock_mode() - 1) / 2);
            m_rx_bit = 0;
            if (sync_mode)
                enter_hunt_mode();
        }

        void enter_hunt_mode()
        {
            if (m_deviceType == DeviceType.Z80Dart)
            {
                //LOG("%s (sync mode not supported by DART)\n", FUNCNAME);
                return;
            }

            if (((m_rr0 & RR0.RR0_SYNC_HUNT)) == 0)
            {
                m_rx_sync_fsm = FSMStates.SYNC_FSM_HUNT;
                m_rr0 |= RR0.RR0_SYNC_HUNT;
                trigger_ext_int();
            }
        }

        /// <summary>
        /// sync_receive - synchronous reception handler
        /// </summary>
        void sync_receive()
        {
            return; // not supported yet..

            if (m_deviceType == DeviceType.Z80Dart)
            {
                //LOG("%s (sync mode not supported by DART)\n", FUNCNAME);
                return;
            }

            //LOGBIT("%.6f Channel %c Sync Received Bit %d, sync=%02x, sr=%03x, crc_dly=%02x, crc=%04x, FSM=%d, bit=%d, limit=%d\n", machine().time().as_double(), 'A' + m_index, m_dlyd_rxd, m_rx_sync_sr, m_rx_sr, m_rx_crc_delay, m_rx_crc, m_rx_sync_fsm, m_rx_bit, m_rx_bit_limit);

            bool sync_sr_out = BIT(m_rx_sync_sr, 0);


            m_rx_sync_sr = (byte)((m_rx_sync_sr >> 1) & 0x7f);
            if (m_dlyd_rxd)
                m_rx_sync_sr |= 0x80;

            bool wr7_matched = m_rx_sync_sr == m_wr7;

            switch ((FSMStates)m_rx_sync_fsm)
            {
                case FSMStates.SYNC_FSM_HUNT:
                {
                    bool got_sync = false;
                    switch ((WR4)(m_wr4 & WR4.WR4_SYNC_MODE_MASK))
                    {
                        case WR4.WR4_SYNC_MODE_8_BIT:
                            if (wr7_matched)
                            {
                                //LOGRCV("Channel %c 8-bit Sync Acquired\n", 'A' + m_index);
                                got_sync = true;
                            }
                            break;

                        case WR4.WR4_SYNC_MODE_16_BIT:
                        {
                            m_rx_sr = (ushort)((m_rx_sr >> 1) & 0x7f);
                            if (sync_sr_out)
                                m_rx_sr |= 0x80;
                            if ((m_rx_sr & 0xff) == m_wr6 && wr7_matched)
                            {
                                //LOGRCV("Channel %c 16-bit Sync Acquired\n", 'A' + m_index);
                                got_sync = true;
                            }
                            break;
                        }

                        case WR4.WR4_SYNC_MODE_EXT:
                            // Not entirely correct: sync input is synchronized 2 bits off in the real hw
                            got_sync = m_sync != 0;
                            break;

                        default:
                            break;
                    }
                    if (got_sync)
                    {
                        if ((m_rr0 & RR0.RR0_SYNC_HUNT) != 0)
                        {
                            m_rr0 = (m_rr0 & ~RR0.RR0_SYNC_HUNT);
                            trigger_ext_int();
                        }
                        m_rx_sync_fsm = FSMStates.SYNC_FSM_1ST_CHAR;
                        m_rx_crc_en = false;
                        m_rx_bit = 0;
                        m_rx_bit_limit = get_rx_word_length() + (((m_wr4 & WR4.WR4_PARITY_ENABLE)) != 0 ? 1 : 0);
                        m_rx_parity = false;
                    }
                }
                break;

                case FSMStates.SYNC_FSM_1ST_CHAR:
                case FSMStates.SYNC_FSM_IN_FRAME:
                {
                    bool rx_sr_out = BIT(m_rx_sr, 0);
                    bool rx_crc_delay_out = BIT(m_rx_crc_delay, 0);
                    m_rx_crc_delay = (byte)(m_rx_crc_delay >> 1);
                    if (rx_sr_out)
                        m_rx_crc_delay |= 0x80;
                    if (m_rx_crc_en)
                        update_crc(ref m_rx_crc, rx_crc_delay_out);
                    m_rx_sr = (ushort)((m_rx_sr >> 1) & ((1 << (m_rx_bit_limit - 1)) - 1));
                    if (m_dlyd_rxd)
                    {
                        m_rx_sr |= ((ushort)(1 << (m_rx_bit_limit - 1)));
                        m_rx_parity = !m_rx_parity;
                    }
                    if (++m_rx_bit == m_rx_bit_limit)
                    {
                        if ((m_wr3 & WR3.WR3_SYNC_CHAR_LOAD_INHIBIT) == 0 ||
                            ((m_rx_sr & 0xff) != m_wr6 && !wr7_matched))
                        {
                            RR1 status_byte = 0;
                            if (m_rx_crc != 0)
                                status_byte |= RR1.RR1_CRC_FRAMING_ERROR;
                            if ((m_wr4 & WR4.WR4_PARITY_EVEN) != 0)
                                m_rx_parity = !m_rx_parity;
                            if (m_rx_parity && ((m_wr4 & WR4.WR4_PARITY_ENABLE)) == 0)
                                status_byte |= RR1.RR1_PARITY_ERROR;
                            byte data = (byte)(m_rx_sr & 0xff);
                            if (m_rx_bit_limit < 8)
                                // Fill the unused part of character with ones
                                data |= (byte)(~((1 << m_rx_bit_limit) - 1));
                            queue_received(data, (uint)status_byte);
                        }
                        m_rx_bit = 0;
                        m_rx_bit_limit = get_rx_word_length() + ((m_wr4 & WR4.WR4_PARITY_ENABLE) != 0 ? 1 : 0);
                        m_rx_parity = false;
                        m_rx_crc_en = (m_rx_sync_fsm == FSMStates.SYNC_FSM_IN_FRAME) && ((m_wr3 & WR3.WR3_RX_CRC_ENABLE) != 0);
                        m_rx_sync_fsm = FSMStates.SYNC_FSM_IN_FRAME;
                    }
                    break;
                }

                default:
                    //LOG("Invalid Sync FSM state (%d)\n", m_rx_sync_fsm);
                    m_rx_sync_fsm = FSMStates.SYNC_FSM_HUNT;
                    break;
            }

            m_dlyd_rxd = m_rxd != 0;
        }


        //-------------------------------------------------
        //  sdlc_receive - SDLC reception handler
        //-------------------------------------------------
        void sdlc_receive()
        {

            if (m_deviceType == DeviceType.Z80Dart)
            {
                //logerror("%s (sync mode not supported by DART)\n", FUNCNAME);
                return;
            }

            //LOGBIT("Channel %c SDLC Received Bit %d, sync=%02x, sr=%03x, FSM=%d, bit=%d, limit=%d\n", 'A' + m_index, m_rxd, m_rx_sync_sr, m_rx_sr, m_rx_sync_fsm, m_rx_bit, m_rx_bit_limit);

            // Check for flag
            bool flag_matched = m_rx_sync_sr == m_wr7;

            // Shift RxD into sync SR
            bool sync_sr_out = BIT(m_rx_sync_sr, 0);
            m_rx_sync_sr >>= 1;
            if (m_rxd != 0)
                m_rx_sync_sr |= 0x80;

            // Zero deletion & abort detection
            bool zero_deleted = false;
            if (sync_sr_out)
            {
                m_rx_sr = (ushort)((m_rx_sr >> 1) | (1 << 10));
                if (m_rx_one_cnt < 7 && ++m_rx_one_cnt == 7)
                {
                    //LOGRCV("SDLC Abort detected\n");
                    m_rr0 |= RR0.RR0_BREAK_ABORT;
                    if (!m_brk_latched)
                    {
                        m_brk_latched = true;
                        trigger_ext_int();
                    }
                    enter_hunt_mode();
                }
            }
            else if (m_rx_one_cnt == 5)
            {
                m_rx_one_cnt = 0;
                // Ignore the zero
                zero_deleted = true;
            }
            else
            {
                m_rx_sr >>= 1;
                m_rx_one_cnt = 0;
                if ((m_rr0 & RR0.RR0_BREAK_ABORT) != 0)
                {
                    m_rr0 = (m_rr0 & ~RR0.RR0_BREAK_ABORT);
                    if (!m_brk_latched)
                    {
                        m_brk_latched = true;
                        trigger_ext_int();
                    }
                }
            }

            switch (m_rx_sync_fsm)
            {
                case FSMStates.SYNC_FSM_HUNT:
                case FSMStates.SYNC_FSM_EVICT:
                    if (flag_matched)
                    {
                        // Got sync
                        m_rx_sync_fsm = FSMStates.SYNC_FSM_EVICT;
                        m_rx_bit = 0;
                        m_rx_bit_limit = 7;
                        //LOGRCV("Channel %c SDLC Sync Acquired\n", 'A' + m_index);
                        if ((m_rr0 & RR0.RR0_SYNC_HUNT) != 0)
                        {
                            m_rr0 = (m_rr0 & ~RR0.RR0_SYNC_HUNT);
                            trigger_ext_int();
                        }
                    }
                    else if (m_rx_sync_fsm == FSMStates.SYNC_FSM_EVICT && ++m_rx_bit == m_rx_bit_limit)
                    {
                        m_rx_sync_fsm = FSMStates.SYNC_FSM_1ST_CHAR;
                        m_rx_crc = unchecked((ushort)~0);
                        m_rx_bit = 0;
                        m_rx_bit_limit = 11;
                    }
                    break;

                case FSMStates.SYNC_FSM_1ST_CHAR:
                case FSMStates.SYNC_FSM_IN_FRAME:
                    if (zero_deleted)
                        break;
                    if (++m_rx_bit == m_rx_bit_limit)
                        m_rx_bit = 0;
                    if (flag_matched)
                    {
                        // Got closing flag
                        if (m_rx_sync_fsm != FSMStates.SYNC_FSM_1ST_CHAR)
                        {
                            // Frame ended
                            //LOGRCV("SDLC frame ended, CRC=%04x, residual=%d\n", m_rx_crc, m_rx_bit);
                            byte status_byte = (byte)RR1.RR1_END_OF_FRAME;
                            if (m_rx_crc != SDLC_RESIDUAL)
                                status_byte |= (byte)RR1.RR1_CRC_FRAMING_ERROR;
                            // The residue code is nothing but the bit-reversed accumulated bit count
                            if (BIT(m_rx_bit, 0))
                                status_byte |= 0x08;
                            if (BIT(m_rx_bit, 1))
                                status_byte |= 0x04;
                            if (BIT(m_rx_bit, 2))
                                status_byte |= 0x02;
                            // Is the last character masked according to rx word length?
                            // We don't mask it here, after all it just holds a (useless) part of CRC
                            queue_received((ushort)(m_rx_sr & 0xff), status_byte);
                        }
                        // else: frame ended before 11 bits are received, discard it
                        m_rx_sync_fsm = FSMStates.SYNC_FSM_EVICT;
                        m_rx_bit = 0;
                        m_rx_bit_limit = 7;
                    }
                    else
                    {
                        // Update rx CRC
                        update_crc(ref m_rx_crc, sync_sr_out);
                        //LOGBIT("SDLC CRC=%04x/%d\n", m_rx_crc, sync_sr_out);

                        if (m_rx_bit == 0)
                        {
                            // Check for address byte
                            if (m_rx_sync_fsm == FSMStates.SYNC_FSM_1ST_CHAR &&
                                ((m_wr3 & WR3.WR3_ADDRESS_SEARCH_MODE) != 0) &&
                                (m_rx_sr & 0xff) != 0xff && (m_rx_sr & 0xff) != m_wr6)
                            {
                                //LOGRCV("Channel %c SDLC Address %02x not matching %02x\n", 'A' + m_index, m_rx_sr & 0xff, m_wr6);
                                // Address not matching, ignore this frame
                                m_rx_sync_fsm = FSMStates.SYNC_FSM_HUNT;
                            }
                            else
                            {
                                m_rx_bit_limit = get_rx_word_length();
                                byte data = (byte)(m_rx_sr & 0xff);
                                if (m_rx_bit_limit != 8)
                                    // Fill the unused part of character with ones
                                    data |= (byte)(~((1 << m_rx_bit_limit) - 1));
                                //LOGRCV("SDLC rx data=%02x (%d bits)\n", data, m_rx_bit_limit);
                                queue_received(data, 0);
                                m_rx_sync_fsm = FSMStates.SYNC_FSM_IN_FRAME;
                            }
                        }
                    }
                    break;

                default:
                    //LOG("Invalid SDLC FSM state (%d)\n", m_rx_sync_fsm);
                    m_rx_sync_fsm = FSMStates.SYNC_FSM_HUNT;
                    break;
            }
        }

        /// <summary>
        /// Queue a received character into the SIO channel's receive FIFO.
        /// Per Zilog Z8440 Technical Manual §4 — received data + error status.
        /// </summary>
        /// <param name="data">Received character (may include parity in upper bits).</param>
        /// <param name="err">Error flags from RR1 (parity, overrun, framing).</param>
        void queue_received(ushort data, uint err)
        {
            RR1 error = (RR1)err;


            if ((m_wr1 & WR1.WR1_RX_INT_MODE_MASK) == (WR1.WR1_RX_INT_FIRST) && m_rx_first)
            {
                // insert a hidden marker for 1st received character
                error |= RR1.RR1_HIDDEN_1ST_MARKER;
                m_rx_first = false;
            }

            if (3 == m_rx_fifo_depth)
            {
                Logger.Log($"Receive FIFO overrun detected", Logger.LogLevel.Device);
                // receive overrun error detected
                error |= RR1.RR1_RX_OVERRUN_ERROR;

                m_rx_data_fifo = (m_rx_data_fifo & 0x0000ffff) | ((uint)(data & 0x00ff) << 16);
                m_rx_error_fifo = (m_rx_error_fifo & 0x0000ffff) | ((uint)error << 16);
            }
            else
            {
                // store received character and error status into FIFO
                if (m_rx_fifo_depth == 0)
                    m_rx_data_fifo = m_rx_error_fifo = 0U;
                m_rx_data_fifo |= (uint)(data & 0x00ffU) << (8 * m_rx_fifo_depth);
                m_rx_error_fifo |= (uint)error << (8 * m_rx_fifo_depth);
                if (m_rx_fifo_depth == 0)
                    m_rr1 = ((m_rr1 & ~m_rr1_auto_reset) | (error & ~RR1.RR1_HIDDEN_1ST_MARKER));

                ++m_rx_fifo_depth;
            }

            m_rr0 |= RR0.RR0_RX_CHAR_AVAILABLE;
            update_wait_ready();

            // receive interrupt
            update_rx_int();
        }


        #endregion Helper functions


        #region Write Line Members

        /// <summary>
        /// cts_w - clear to send handler
        /// </summary>
        internal void cts_w(int state)
        {
            if (ToBool(m_cts) != ToBool(state))
            {
                //LOGCTS("Z80SIO Channel %c : CTS %u\n", 'A' + m_index, state);

                m_cts = state;
                trigger_ext_int();

                // this may enable/disable transmission
                transmit_enable();
            }
        }


        /// <summary>
        /// dcd_w - data carrier detected handler
        /// </summary>
        /// <param name="state"></param>
        internal void dcd_w(int state)
        {
            if (ToBool(m_dcd) != ToBool(state))
            {
                //LOGDCD("Z80SIO Channel %c : DCD %u\n", 'A' + m_index, state);

                bool was_allowed = receive_allowed();
                m_dcd = state;
                trigger_ext_int();

                // in auto-enable mode, this can start the receiver
                if (!was_allowed && receive_allowed())
                    receive_enabled();
            }
        }

        /// <summary>
        /// sh_w - Sync Hunt handler
        /// </summary>
        /// <param name="state"></param>
        internal void sync_w(int state)
        {
            if (ToBool(m_sync) != ToBool(state))
            {
                //LOGSYNC("Z80SIO Channel %c : Sync %u\n", 'A' + m_index, state);

                m_sync = state;

                // sync is a general-purpose input in asynchronous mode
                if ((m_wr4 & WR4.WR4_STOP_BITS_MASK) != WR4.WR4_STOP_BITS_SYNC)
                    trigger_ext_int();
            }
        }


        /// <summary>
        /// rxc_w - receive clock
        /// </summary>
        /// <param name="state">0=Falling edge</param>
        internal void rxc_w(int state)
        {

            #region Helper funcitonality to support receive byte from QUEUE
            // Receive byte from the receive ring at the programmed character rate: one byte per
            // (start + data + parity + stop) bit times of clock-mode rising edges. The ring is the
            // line: a byte arrives every character time whether or not the CPU has read the last
            // ones, so a fourth unread byte is a receive overrun in queue_received (RR1 bit 5), as
            // on the real chip with its three-byte FIFO (Zilog UM0081, Receive Overrun Error).
            // Before 2026-12-09 a byte left the ring only once the FIFO was empty, so this chip
            // could never overrun and hid lost bytes. Flow control (XOFF, DTR, RTS) belongs to the
            // console port in front of the chip, which holds bytes back while the machine says
            // stop; nothing here waits for the CPU.
            if (ToBool(state) && m_rx_clock == 0)
            {
                if (_rxRingEdgesToNext > 0)
                {
                    _rxRingEdgesToNext--;
                }
                int head = _rxRingHead;
                if (_rxRingEdgesToNext == 0 && head != _rxRingTail)
                {
                    byte data = _rxRing[head];
                    _rxRingHead = (head + 1) & (RxRingSize - 1);
                    queue_received(data, 0);
                    int bitsPerChar = 1 + get_rx_word_length() + 1
                        + ((m_wr4 & WR4.WR4_PARITY_ENABLE) != 0 ? 1 : 0)
                        + ((m_wr4 & WR4.WR4_STOP_BITS_MASK) == WR4.WR4_STOP_BITS_2 ? 1 : 0);
                    _rxRingEdgesToNext = bitsPerChar * get_clock_mode();
                }
            }
            #endregion Helper funcitonality to support receive byte from QUEUE

            int word_length;

            //LOG("Z80SIO \"%s\" Channel %c : Receiver Clock Pulse\n", owner()->tag(), m_index + 'A');
            //if ((receive_allowed() || m_rx_bit != 0) && state && !m_rx_clock)
            if (receive_allowed() && ToBool(state) && m_rx_clock == 0)
            {
                // RxD sampled on rising edge
                int clocks = get_clock_mode() - 1;

                if ((m_wr4 & WR4.WR4_STOP_BITS_MASK) == WR4.WR4_STOP_BITS_SYNC)
                {
                    // synchronous receive is a different beast
                    if (m_rx_count == 0)
                    {
                        if ((m_wr4 & WR4.WR4_SYNC_MODE_MASK) == WR4.WR4_SYNC_MODE_SDLC)
                            sdlc_receive();
                        else
                            sync_receive();
                        m_rx_count = clocks;
                    }
                    else
                    {
                        --m_rx_count;
                    }
                }
                else if (((m_rr0 & RR0.RR0_BREAK_ABORT) == 0) || (m_rxd != 0))
                {
                    // break termination detection
                    if (((m_rr0 & RR0.RR0_BREAK_ABORT) != 0) && (m_rxd != 0))
                    {
                        //LOGRCV("Break termination detected\n");

                        m_rr0 = (m_rr0 & ~RR0.RR0_BREAK_ABORT);
                        if (!m_brk_latched)
                        {
                            m_brk_latched = true;
                            trigger_ext_int();
                        }
                    }
                    if (m_rx_bit == 0)
                    {
                        // look for start bit
                        if (m_rxd != 0)
                        {
                            // line idle
                            //m_rx_count = (std::max)(m_rx_count, (clocks / 2) + 1) - 1;
                            m_rx_count = int.Max(m_rx_count, ((clocks / 2) + 1) - 1);
                        }
                        else if (m_rx_count == 0)
                        {
                            // half a bit period expired, start shifting bits
                            m_rx_count = clocks;
                            ++m_rx_bit;
                            m_rx_sr = unchecked((ushort)~0);
                        }
                        else
                        {
                            // ensure start bit lasts long enough
                            --m_rx_count;
                        }
                    }
                    else if (m_rx_count == 0)
                    {
                        // sample a data/parity/stop bit
                        if (m_rxd == 0)
                            m_rx_sr = (ushort)(m_rx_sr & ~(1 << (m_rx_bit - 1)));
                        word_length = get_rx_word_length() + (((m_wr4 & WR4.WR4_PARITY_ENABLE) != 0) ? 1 : 0);
                        bool stop_reached = (word_length + 1 == m_rx_bit);

                        //LOGBIT("%s() Channel %c Received %s Bit %d\n", FUNCNAME, 'A' + m_index, stop_reached ? "Stop" : "Data", m_rxd);
                        if (LogOn) Logger.Log($"rxc_w() Channel {'A' + m_index} Received Bit {m_rxd}", Logger.LogLevel.Device);

                        if (stop_reached)
                        {
                            // this is the stop bit - framing error adds a half bit period
                            m_rx_count = m_rxd != 0 ? (clocks / 2) : clocks;
                            m_rx_bit = 0;




                            if (LogOn) Logger.Log($"rxc_w() Channel {'A' + m_index} Received Data 0x{m_rx_sr & 0xff:X2}", Logger.LogLevel.Device);
                            //LOGRCV("%s() Channel %c Received Data %02x\n", FUNCNAME, 'A' + m_index, {m_rx_sr & 0xff);

                            // check framing errors and break condition
                            ushort stop_bit = (ushort)(1 << word_length);
                            bool brk = (m_rx_sr & ((stop_bit << 1) - 1)) == 0;
                            RR1 error = (brk || ((m_rx_sr & stop_bit) != 0) ? 0 : RR1.RR1_CRC_FRAMING_ERROR);

                            if ((m_wr4 & WR4.WR4_PARITY_ENABLE) != 0)
                            {
                                word_length = get_rx_word_length();
                                ushort par = m_rx_sr;
                                for (int i = 1; word_length >= i; ++i)
                                    par = (ushort)(par ^ (BIT(par, i) ? 1 : 0));

                                if (BIT(par, 0) == m_wr4.HasFlag(WR4.WR4_PARITY_EVEN))
                                {
                                    //LOGRCV("  Parity error detected\n");
                                    Logger.Log($"Parity error detected", Logger.LogLevel.Device);
                                    error |= RR1.RR1_PARITY_ERROR;
                                }
                            }

                            queue_received((ushort)(m_rx_sr | stop_bit), (byte)error);

                            // break interrupt
                            if (brk && !m_brk_latched && ((m_rr0 & RR0.RR0_BREAK_ABORT) == 0))
                            {
                                //LOGRCV("Break detected\n");
                                Logger.Log($"Break detected", Logger.LogLevel.Device);
                                m_rr0 |= RR0.RR0_BREAK_ABORT;
                                m_brk_latched = true;
                                trigger_ext_int();
                            }
                        }
                        else
                        {
                            // wait a whole bit period for the next bit
                            m_rx_count = clocks;
                            ++m_rx_bit;
                        }
                    }
                    else
                    {
                        // bit period hasn't expired
                        --m_rx_count;
                    }
                }
            }
            m_rx_clock = state;
        }

        /// <summary>
        /// txc_w - transmit clock
        /// </summary>
        /// <param name="state">0=Falling Edge</param>
        internal void txc_w(int state)
        {
            //LOG("Z80SIO \"%s\" Channel %c : Transmitter Clock Pulse\n", owner()->tag(), m_index + 'A');
            if ((state == 0) && (m_tx_clock != 0))
            {
                // falling edge active
                if (m_tx_count == 0)
                {
                    // x1 clock
                    m_tx_phase = true;
                    // Shift delay by a half bit and duplicate last input bit
                    m_tx_delay = (byte)((m_tx_delay << 1) | (m_tx_delay & 1));
                }
                else
                    m_tx_count--;

                if (m_tx_count == 0)
                {
                    m_tx_phase = !m_tx_phase;
                    // Load delay for half bit
                    m_tx_count = get_clock_mode() / 2;
                    // Send out a delayed half bit
                    byte new_txd = (byte)(BIT(m_tx_delay, 3) ? 1 : 0);

                    //if ((m_wr4 & WR4.WR4_STOP_BITS_MASK) == WR4.WR4_STOP_BITS_SYNC || ((m_rr1 & RR1.RR1_ALL_SENT)==0))
                    //	LOGBIT("%.6f TX %d DLY %x\n", machine().time().as_double(), new_txd, m_tx_delay & 0xf);

                    if (new_txd != m_txd && ((m_wr5 & WR5.WR5_SEND_BREAK) == 0))
                    {
                        out_txd_cb(new_txd);
                    }
                    m_txd = new_txd;
                    // Check for ALL SENT condition
                    if (((m_rr1 & RR1.RR1_ALL_SENT) == 0) && BIT(m_all_sent_delay, 3))
                    {
                        //LOGBIT("%.6f ALL_SENT\n", machine().time().as_double());
                        m_rr1 |= RR1.RR1_ALL_SENT;
                        if ((m_wr5 & WR5.WR5_RTS) == 0)
                            set_rts(1);
                    }
                    // Shift delay by a half bit and duplicate last input bit
                    // When m_tx_phase is false, LSB is replaced by new bit (see below)
                    m_tx_delay = (byte)((m_tx_delay << 1) | (m_tx_delay & 1));
                    m_all_sent_delay <<= 1;
                    if (!m_tx_phase)
                    {
                        // Generate a new bit
                        bool new_bit = false;
                        if ((m_wr4 & (WR4.WR4_SYNC_MODE_MASK | WR4.WR4_STOP_BITS_MASK)) == (WR4.WR4_SYNC_MODE_SDLC | WR4.WR4_STOP_BITS_SYNC) &&
                            ((m_tx_flags & FlagBitmap.TX_FLAG_FRAMING) == 0) && (m_tx_hist & 0x1f) == 0x1f)
                            // SDLC, not sending framing & 5 ones in a row: do zero insertion
                            new_bit = false;
                        else
                        {
                            bool get_out = false;
                            while (!get_out)
                            {
                                // Pattern for parity bit in SR?
                                // 17x 1 || 000
                                if ((m_tx_sr & TX_SR_MASK) == 0xffff8)
                                {
                                    if ((m_wr4 & WR4.WR4_PARITY_ENABLE) != 0 &&
                                        (m_tx_flags & FlagBitmap.TX_FLAG_DATA_TX) != 0)
                                    {
                                        new_bit = m_tx_parity;
                                        if ((m_wr4 & WR4.WR4_PARITY_EVEN) == 0)
                                            new_bit = !new_bit;
                                        get_out = true;
                                    }
                                }
                                // Pattern for 1st stop bit?
                                // 18x 1 || 00
                                else if ((m_tx_sr & TX_SR_MASK) == 0xffffc)
                                {
                                    if ((m_wr4 & WR4.WR4_STOP_BITS_MASK) != WR4.WR4_STOP_BITS_SYNC)
                                    {
                                        new_bit = true;
                                        get_out = true;
                                    }
                                }
                                // Pattern for 2nd stop bit?
                                // 19x 1 || 0
                                else if ((m_tx_sr & TX_SR_MASK) == 0xffffe)
                                {
                                    if ((m_wr4 & WR4.WR4_STOP_BITS_MASK) == WR4.WR4_STOP_BITS_1_5 ||
                                        (m_wr4 & WR4.WR4_STOP_BITS_MASK) == WR4.WR4_STOP_BITS_2)
                                    {
                                        new_bit = true;
                                        if ((m_wr4 & WR4.WR4_STOP_BITS_MASK) == WR4.WR4_STOP_BITS_1_5)
                                            // Force current stop bit to last for 1/2 bit time
                                            m_tx_phase = true;
                                        get_out = true;
                                    }
                                }
                                // Pattern for idle tx?
                                // 20x 1
                                else if (is_tx_idle())
                                {
                                    transmit_complete();
                                    if (is_tx_idle())
                                    {
                                        new_bit = true;
                                        get_out = true;
                                    }
                                    else
                                        continue;
                                }
                                else if ((m_tx_flags & FlagBitmap.TX_FLAG_CRC_TX) != 0)
                                {
                                    // CRC bits (from MSB to LSB)
                                    new_bit = BIT(m_tx_crc, 15);
                                    m_tx_crc <<= 1;
                                    if ((m_wr4 & WR4.WR4_SYNC_MODE_MASK) == WR4.WR4_SYNC_MODE_SDLC)
                                        m_tx_crc |= 1;
                                    get_out = true;
                                }
                                else
                                {
                                    // Start bit or data bits
                                    new_bit = BIT((int)m_tx_sr, 0);
                                    // Update parity
                                    if (new_bit)
                                        m_tx_parity = !m_tx_parity;
                                    // Update CRC
                                    if ((m_tx_flags & FlagBitmap.TX_FLAG_CRC) != 0)
                                    {
                                        //LOGBIT("CRC %04x/%d\n", m_tx_crc, new_bit);
                                        update_crc(ref m_tx_crc, new_bit);
                                    }
                                    get_out = true;
                                }
                                // Shift right 1 bit && insert 1 at MSB
                                m_tx_sr = (m_tx_sr >> 1) | 0x80000;
                            }
                            if ((m_wr4 & WR4.WR4_STOP_BITS_MASK) != WR4.WR4_STOP_BITS_SYNC && is_tx_idle() && ((m_rr0 & RR0.RR0_TX_BUFFER_EMPTY) != 0))
                                m_all_sent_delay |= 1;
                            else
                                m_all_sent_delay = 0;
                        }
                        if ((m_tx_flags & FlagBitmap.TX_FLAG_FRAMING) != 0)
                            m_tx_hist = 0;
                        else
                            m_tx_hist = (byte)((m_tx_hist << 1) | (new_bit ? 1 : 0));
                        // Insert new bit in delay register
                        m_tx_delay = (byte)((m_tx_delay & ~1) | (new_bit ? 1 : 0));
                    }
                }
            }
            m_tx_clock = state;
        }

        #endregion Write Line Members


        #region  MK68564 REGISTER INTERFACE
#if _68564_
//-------------------------------------------------
uint8_t mk68564_channel::rcvctl_r()
{
	return bitswap<8>(m_wr3, 6, 7, 5, 4, 3, 2, 1, 0) & ~WR3_ENTER_HUNT_PHASE;
}


//-------------------------------------------------
//  rcvctl_w - write to receiver control register
//-------------------------------------------------
void mk68564_channel::rcvctl_w(uint8_t data)
{
	do_sioreg_wr3(bitswap<8>(data, 6, 7, 5, 4, 3, 2, 1, 0));
}


//-------------------------------------------------
//  xmtctl_r - read from transmitter control
//  register
//-------------------------------------------------
uint8_t mk68564_channel::xmtctl_r()
{
	uint8_t xmtctl = 0;
	if (m_wr5 & WR5_TX_ENABLE)
		xmtctl |= 0x01;
	if (m_wr5 & WR5_RTS)
		xmtctl |= 0x02;
	if (m_wr5 & WR5_DTR)
		xmtctl |= 0x04;
	if (m_wr5 & WR5_TX_CRC_ENABLE)
		xmtctl |= 0x08;
	if (m_wr5 & WR5_SEND_BREAK)
		xmtctl |= 0x10;
	if (m_tx_auto_enable)
		xmtctl |= 0x20;
	xmtctl |= (m_wr5 & 0x40) << 1;
	xmtctl |= (m_wr5 & 0x80) >> 1;
	return xmtctl;
}


//-------------------------------------------------
//  xmtctl_w - write to transmitter control
//  register
//-------------------------------------------------
void mk68564_channel::xmtctl_w(uint8_t data)
{
	uint8_t control =
		(BIT(data, 0) ? WR5_TX_ENABLE : 0) |
		(BIT(data, 1) ? WR5_RTS : 0) |
		(BIT(data, 2) ? WR5_DTR : 0) |
		(BIT(data, 3) ? WR5_TX_CRC_ENABLE : 0) |
		(BIT(data, 4) ? WR5_SEND_BREAK : 0) |
		(data & 0x40) << 1 |
		(data & 0x80) >> 1 |
		(m_wr5 & WR5_CRC16);
	do_sioreg_wr5(control);

	m_tx_auto_enable = BIT(data, 5);
}


//-------------------------------------------------
//  tcreg_r - read from time constant register
//-------------------------------------------------
uint8_t mk68564_channel::tcreg_r()
{
	return m_brg_tc;
}


//-------------------------------------------------
//  tcreg_w - write to time constant register
//-------------------------------------------------
void mk68564_channel::tcreg_w(uint8_t data)
{
	m_brg_tc = data;
}


//-------------------------------------------------
//  brgctl_r - read from baud rate generator
//  control register
//-------------------------------------------------
uint8_t mk68564_channel::brgctl_r()
{
	// unused bits are all zero
	return m_brg_control & 0x0f;
}


//-------------------------------------------------
//  brgctl_w - write to baud rate generator
//  control register
//-------------------------------------------------
void mk68564_channel::brgctl_w(uint8_t data)
{
	if (BIT(data, 0))
		LOGBRG("%s: BRG enabled, divide by %d, RxC %sternal, TxC %sternal (TC = %d, %.1f Hz)\n",
			machine().describe_context(),
			BIT(data, 1) ? 64 : 4,
			BIT(data, 2) ? "in" : "ex",
			BIT(data, 3) ? "in" : "ex",
			m_brg_tc,
			clocks_to_attotime((m_brg_tc ? m_brg_tc : 256) * (BIT(data, 1) ? 64 : 4)).as_hz());
	else
		LOGBRG("%s: BRG disabled\n", machine().describe_context());

	m_brg_control = data & 0x0f;
	m_brg_state = false;
	brg_update();
}


//-------------------------------------------------
//  vectrg_w - write to the interrupt vector
//  register (only one exists)
//-------------------------------------------------
void mk68564_device::vectrg_w(uint8_t data)
{
	m_chanB->do_sioreg_wr2(data);
}


//-------------------------------------------------
//  read - 68000 compatible bus read
//-------------------------------------------------
uint8_t mk68564_device::read(offs_t offset)
{
	mk68564_channel &channel = downcast<mk68564_channel &>(BIT(offset, 4) ? *m_chanB : *m_chanA);

	switch (offset & 0x0f)
	{
	case 0x00:
		return channel.cmdreg_r();

	case 0x01:
		return channel.modectl_r();

	case 0x02:
		return channel.intctl_r();

	case 0x03:
		return channel.sync1_r();

	case 0x04:
		return channel.sync2_r();

	case 0x05:
		return channel.rcvctl_r();

	case 0x06:
		return channel.xmtctl_r();

	case 0x07:
		return channel.do_sioreg_rr0();

	case 0x08:
		return channel.do_sioreg_rr1();

	case 0x09:
		return channel.data_read();

	case 0x0a:
		return channel.tcreg_r();

	case 0x0b:
		return channel.brgctl_r();

	case 0x0c: // vector register is addressable through either channel
		return read_vector();

	default: // unused registers read as FF
		return 0xff;
	}
}


//-------------------------------------------------
//  write - 68000 compatible bus write
//-------------------------------------------------
void mk68564_device::write(offs_t offset, uint8_t data)
{
	mk68564_channel &channel = downcast<mk68564_channel &>(BIT(offset, 4) ? *m_chanB : *m_chanA);

	switch (offset & 0x0f)
	{
	case 0x00:
		channel.cmdreg_w(data);
		break;

	case 0x01:
		channel.modectl_w(data);
		break;

	case 0x02:
		channel.intctl_w(data);
		break;

	case 0x03:
		channel.sync1_w(data);
		break;

	case 0x04:
		channel.sync2_w(data);
		break;

	case 0x05:
		channel.rcvctl_w(data);
		break;

	case 0x06:
		channel.xmtctl_w(data);
		break;

	case 0x09:
		channel.data_write(data);
		break;

	case 0x0a:
		channel.tcreg_w(data);
		break;

	case 0x0b:
		channel.brgctl_w(data);
		break;

	case 0x0c: // vector register is addressable through either channel
		vectrg_w(data);
		break;

	default:
		logerror("Write %02X to unused/read-only register %02X\n", data, offset & 0x1f);
		break;
	}
}

//**************************************************************************
//  MK68564 BAUD RATE GENERATOR
//**************************************************************************

void mk68564_device::set_xtal(uint32_t clock)
{
	assert(!configured());
	subdevice<mk68564_channel>(CHANA_TAG)->set_clock(clock);
	subdevice<mk68564_channel>(CHANB_TAG)->set_clock(clock);
}

void mk68564_channel::brg_update()
{
	if (BIT(m_brg_control, 2))
		rxc_w(m_brg_state);
	if (BIT(m_brg_control, 3))
		txc_w(m_brg_state);

	if (BIT(m_brg_control, 0))
		m_brg_timer->adjust(clocks_to_attotime((m_brg_tc ? m_brg_tc : 256) * (BIT(m_brg_control, 1) ? 32 : 2)));
	else
		m_brg_timer->adjust(attotime::never);
}

TIMER_CALLBACK_MEMBER(mk68564_channel::brg_timeout)
{
	m_brg_state = !m_brg_state;
	brg_update();
}

#endif
        #endregion  MK68564 REGISTER INTERFACE

        #region LIVE DEVICE

        void out_txd_cb(byte state)
        {
            m_uart.m_out_txd_cb((byte)m_index, state);
        }

        void out_rts_cb(byte state)
        {
            m_uart.m_out_rts_cb((byte)m_index, state);
        }

        void out_dtr_cb(byte state)
        {
            m_uart.m_out_dtr_cb((byte)m_index, state);
        }




        void update_wait_ready()
        {
            bool ready = false;

            if ((m_wr1 & WR1.WR1_WRDY_ENABLE) != 0)
            {
                if ((m_wr1 & WR1.WR1_WRDY_ON_RX_TX) != 0)
                {
                    // Monitor rx
                    ready = (m_rr0 & RR0.RR0_RX_CHAR_AVAILABLE) != 0;
                }
                else
                {
                    // Monitor tx
                    ready = get_tx_empty();
                }
                if ((m_wr1 & WR1.WR1_WRDY_FUNCTION) == 0)
                {
                    // Ready function has opposite polarity of wait function
                    ready = !ready;
                }
            }

            // ready/wait is active low
            m_uart.m_out_wrdy_cb((byte)m_index, (byte)(ready ? 0 : 1));
        }

        void set_ready(bool ready)
        {
            throw new Exception("NO, use update_wait_ready");
            // WAIT mode not supported yet
            if ((m_wr1 & WR1.WR1_WRDY_FUNCTION) != 0)
                m_uart.m_out_wrdy_cb((byte)m_index, (byte)(ready ? 0 : 1));
        }

        bool receive_allowed()
        {
            bool b1 = (m_wr3 & WR3.WR3_RX_ENABLE) != 0;
            bool b2 = (m_wr3 & WR3.WR3_AUTO_ENABLES) == 0;
            bool b3 = m_dcd == 0;

            return b1 && b2 || b3;
        }

        bool transmit_allowed()
        {

            if (m_deviceType == DeviceType.MK68564)
            {
                return (m_wr5 & WR5.WR5_TX_ENABLE) != 0 && (!m_tx_auto_enable || m_cts == 0);
            }

            bool b1 = (m_wr5 & WR5.WR5_TX_ENABLE) != 0;
            bool b2 = (m_wr3 & WR3.WR3_AUTO_ENABLES) == 0;
            bool b3 = m_cts == 0;

            return b1 && b2 || b3;
        }


        void set_rts(byte state)
        {
            bool b1 = m_rts != 0;
            bool b2 = state != 0;
            if (b1 != b2)
            {
                //LOGRTS("%s(%d) \"%s\" Channel %c \n", FUNCNAME, state, owner()->tag(), 'A' + m_index);
                if (LogOn) Logger.Log($"Set RTS={state} Channel {m_tag}", Logger.LogLevel.Device);
                m_rts = state;
                out_rts_cb(m_rts);
            }
        }

        void set_dtr(byte state)
        {

            bool b1 = m_dtr != 0;
            bool b2 = state != 0;

            if (b1 != b2)
            {
                //LOG("%s(%d) \"%s\" Channel %c \n", FUNCNAME, state, owner()->tag(), 'A' + m_index);
                if (LogOn) Logger.Log($"Set DTR={state} Channel {m_tag}", Logger.LogLevel.Device);
                m_dtr = state;
                out_dtr_cb(m_dtr);
            }
        }

        void tx_setup(ushort data, int bits, bool framing, bool crc_tx, bool abort_tx)
        {
            m_rr1 |= RR1.RR1_ALL_SENT;
            m_tx_parity = false;
            m_tx_sr = data;
            m_tx_sr = (uint)(m_tx_sr & unchecked((ushort)~0) << bits);
            m_tx_sr |= (uint)(unchecked((ushort)~0) << (bits + 3));


            bool b1 = !framing && m_wr5.HasFlag(WR5.WR5_TX_CRC_ENABLE);
            m_tx_flags = (b1 ? FlagBitmap.TX_FLAG_CRC : 0);
            m_tx_flags |= (framing ? FlagBitmap.TX_FLAG_FRAMING : 0);
            m_tx_flags |= (abort_tx ? FlagBitmap.TX_FLAG_ABORT_TX : 0);
            m_tx_flags |= (crc_tx ? FlagBitmap.TX_FLAG_CRC_TX : 0);
            m_tx_flags |= (!framing && !crc_tx && !abort_tx ? FlagBitmap.TX_FLAG_DATA_TX : 0);
            //LOGBIT("%.6f TX_SR %05x data %04x flags %x\n", machine().time().as_double(), m_tx_sr & TX_SR_MASK, data, m_tx_flags);
        }

        void tx_setup_idle()
        {
            //if (_ChannelType == z80dart)
            //	logerror("%s (sync mode not supported by DART)\n", FUNCNAME);

            WR4 w = (WR4)(m_wr4 & WR4.WR4_SYNC_MODE_MASK);
            switch (w)
            {
                case WR4.WR4_SYNC_MODE_8_BIT:
                case WR4.WR4_SYNC_MODE_EXT:
                    // External sync mode sends a single sync byte
                    tx_setup(m_wr6, 8, true, false, false);
                    break;
                case WR4.WR4_SYNC_MODE_16_BIT:
                    tx_setup((ushort)(m_wr6 | m_wr7 << 8), 16, true, false, false);
                    break;
                case WR4.WR4_SYNC_MODE_SDLC:
                    // SDLC transmit examples don't show flag being loaded, implying it's hard-coded on the transmit side
                    //tx_setup(0x7e, 8, true, false, false);
                    // Verified on a 8274, the 0x7e SYNC byte is required in CR7 to start transmitting, other values fails
                    tx_setup(m_wr7, 8, true, false, false);
                    break;
            }
            m_tx_in_pkt = false;
        }

        #endregion LIVE DEVICE


        #region Low level helpers
        bool BIT(int value, int bit)
        {
            return ((value >> bit) & 0x01) != 0;
        }

        bool ToBool(int state)
        {
            return state != 0;
        }
        #endregion Low level helpers
    }
}
