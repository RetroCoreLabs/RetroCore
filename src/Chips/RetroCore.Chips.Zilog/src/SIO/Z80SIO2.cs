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

#define LOG_INT // Log debug info for interrupt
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
using System.Collections.Generic;
using System.Diagnostics;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Common;


// Reference implementation:
// Similar to Z80Dart

namespace RetroCore.Chips.Zilog.SIO
{
    /// <summary>
    /// Zilog Z80 SIO/2 (Z8440/Z8470) — dual-channel serial I/O controller.
    /// MAME-compatible port from z80sio_device (z80sio.cpp). Provides two
    /// independent full-duplex channels (A and B) with programmable baud rate,
    /// data format, and interrupt logic for Z80 IM 2 daisy-chain.
    /// </summary>
    // Chip browser metadata (retrocore-chip-cli-decoration):
    //   The Z80 SIO/2 uses the same INDIRECT WRn register-pointer protocol as
    //   the Z8530 SCC, so it is decorated with [ChipIndirectRegisterMap] +
    //   IIndirectRegisterFile (ChannelCount = 2). PeekIndirectRegister reads a
    //   logical RR0..RR2 per channel via the side-effect-free do_sioreg_rrN
    //   assemblers (SioChannel.PeekReadRegister) without touching the WR0
    //   pointer. Debug-only — never called on the execution/boot path, so it
    //   cannot disturb the interrupt/daisy-chain logic.
    [Chip(4_000_000,
        Name = "Z80 SIO/2",
        Description = "Serial I/O Controller — dual full-duplex channels, async/sync, Mode-2 interrupts",
        Manufacturer = "Zilog",
        PartNumber = "Z8440",
        Year = 1977)]
    [ChipRegisterMap(typeof(Z80SioPort))]
    // The channels carry the letters of the data sheet. Zilog Z80 Family CPU Peripherals User Manual
    // (UM008101-0601), chapter "Serial Input/Output", pin description: "B/A Channel A or B Select (input, High
    // selects Channel B). This input defines which channel is accessed during a data transfer between the CPU and
    // the Z80 SIO." PeekIndirectRegister takes 0 for channel A and 1 for channel B.
    [ChipIndirectRegisterMap(typeof(Z80SioRegister), RegionName = "Channel registers", ChannelCount = 2, ChannelNames = new[] { "channel A", "channel B" })]
    public class Z80SIO2 : ChipBase, IIODevice, IIndirectRegisterFile
    {

        /// <summary>Named delegate raised when a channel transmits a byte. Per Z8440 Technical Manual §5 — Transmit Data.</summary>
        public delegate void TransmitData(byte index, byte value);
        /// <summary>Raised when either channel transmits a data byte.</summary>
        public event TransmitData? OnTransmitData;

        /// <summary>Named delegate for serial data output from TxD pin.</summary>
        public delegate void DeviceDataSend(byte index, byte value);
        /// <summary>Named delegate for modem/handshake pin state changes (DTR, RTS, /WAIT, /INT).</summary>
        public delegate void DevicePinState(byte index, byte state);

        /// <summary>Raised when TxD output changes — per Z8440 pin 26 (channel A) / pin 24 (channel B).</summary>
        public event DeviceDataSend? OnTxd;
        /// <summary>Raised when DTR/REQ output changes — per Z8440 pin 22 (ch A) / pin 20 (ch B).</summary>
        public event DevicePinState? OnDTR;
        /// <summary>Raised when RTS output changes — per Z8440 pin 23 (ch A) / pin 21 (ch B).</summary>
        public event DevicePinState? OnRTS;
        /// <summary>Raised when /WAIT/READY output changes — per Z8440 pin 25.</summary>
        public event DevicePinState? OnReady;
        /// <summary>Raised when /INT output changes — per Z8440 pin 16, active low open-drain.</summary>
        public event DevicePinState? OnInterrupt;

        SioChannel m_chanA = null!;
        SioChannel m_chanB = null!;
        private DeviceType _deviceType;

        int[] m_int_state = new int[8]; // interrupt state
        int[] m_int_source = new int[8]; // interrupt source

        private readonly uint _startPort;
        private readonly uint _endPort;

        /// <inheritdoc/>
        public uint StartPort => _startPort;
        /// <inheritdoc/>
        public uint EndPort => _endPort;
        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port >= _startPort && port <= _endPort;
        /// <inheritdoc/>
        public byte ReadPort(uint port) => Read(port);

        /// <summary>
        /// Reads a port for a debugger: no character leaves the receive FIFO, no interrupt is cleared
        /// and the register pointer in WR0 stays.
        /// </summary>
        /// <param name="port">
        /// The port number.
        /// </param>
        /// <returns>
        /// The byte <see cref="ReadPort"/> would return.
        /// </returns>
        public override byte PeekPort(uint port)
        {
            switch ((Registers)((port - _startPort) & 0x0F))
            {
                case Registers.Channel_A_Data: return m_chanA.PeekData();
                case Registers.Channel_A_Command: return m_chanA.PeekControl();
                case Registers.Channel_B_Data: return m_chanB.PeekData();
                case Registers.Channel_B_Command: return m_chanB.PeekControl();
                default: return 0x00;
            }
        }
        /// <inheritdoc/>
        public void WritePort(uint port, byte value) => Write(port, value);

        #region PUBLIC API
        /// <summary>Construct a Z80 SIO/2 at the given I/O port base. Four consecutive ports are claimed (data A, control A, data B, control B). Per Z8440 Technical Manual §2 — Pin Description, AD0-AD7 address/data bus.</summary>
        public Z80SIO2(uint startPort, string name, DeviceType deviceType = DeviceType.Z80SIO)
        {
            Name = name;
            _startPort = startPort;
            _endPort = startPort + 3;
            m_chanA = new SioChannel(CHANNEL.A, deviceType, this);
            m_chanB = new SioChannel(CHANNEL.B, deviceType, this);
            m_chanA.Reset();
            m_chanB.Reset();
            _deviceType = deviceType;
        }

        /// <inheritdoc/>
        public override void Tick()
        {
            // Clocked via channel TX/RX clocks
        }

        /// <summary>
        /// Set clock signal to both TX and RX clock lines for a channel.
        /// </summary>
        /// <param name="channel">Channel A or B</param>
        /// <param name="state">High or Low</param>
        public void SetTXRXClock(CHANNEL channel, bool state)
        {
            SetTXC(channel, state);
            SetRXC(channel, state);
        }


        /// <summary>
        /// Set TX clock signal for a channel
        /// </summary>
        /// <param name="channel">Channel A or B</param>
        /// <param name="state">High or Low</param>
        public void SetTXC(CHANNEL channel, bool state)
        {
            switch (channel)
            {
                case CHANNEL.A:
                    m_chanA.txc_w(state ? 1 : 0);
                    break;
                case CHANNEL.B:
                    m_chanB.txc_w(state ? 1 : 0);
                    break;
                default:
                    break;
            }
        }

        /// <summary>
        /// Set RX clock signal for a channel
        /// </summary>
        /// <param name="channel">Channel A or B</param>
        /// <param name="state">High or Low</param>
        public void SetRXC(CHANNEL channel, bool state)
        {
            switch (channel)
            {
                case CHANNEL.A:
                    m_chanA.rxc_w(state ? 1 : 0);
                    break;
                case CHANNEL.B:
                    m_chanB.rxc_w(state ? 1 : 0);
                    break;
                default:
                    break;
            }
        }


        /// <inheritdoc/>
        public override void Reset()
        {
            m_chanA.Reset();
            m_chanB.Reset();
        }

        /// <summary>
        /// Whether a text for the chip log would be read by anybody. Asked before a text is built:
        /// <see cref="Logger.Log"/> looks at the level only after its text is made.
        /// </summary>
        private static bool LogOn => Logger.IsLogEnabled(Logger.LogLevel.Device);

        /// <summary>CPU-side register read. Address bits 0-1 decode into channel (A/B) and register (data/control). Per Z8440 Technical Manual §3 — Read Register Functions.</summary>
        public byte Read(uint address)
        {
            Registers r = (Registers)((address - _startPort) & 0x0F);
            byte retval = 0x00;


            switch (r)
            {
                case Registers.Channel_A_Data:
                    retval = m_chanA.data_read();
                    break;
                case Registers.Channel_A_Command:
                    retval = m_chanA.control_read();
                    break;
                case Registers.Channel_B_Data:
                    retval = m_chanB.data_read();
                    break;
                case Registers.Channel_B_Command:
                    retval = m_chanB.control_read();
                    break;
                default:
                    break;
            }
            if (LogOn) Logger.Log($"{Name}: Read V:{retval:X2} <= A:{address:X4} Register:{r}", Logger.LogLevel.Device);
            return retval;
        }

        /// <summary>
        /// Read a logical Read-Register (RR0..RR2) on the requested channel
        /// without side effects — powers the Cli chip browser
        /// (<see cref="IIndirectRegisterFile"/>). Does not advance the FIFO,
        /// clear status, or touch the WR0 register pointer.
        /// </summary>
        /// <param name="channel">0 = channel A, 1 = channel B.</param>
        /// <param name="registerIndex">Logical register 0..2 (see <see cref="Z80SioRegister"/>).</param>
        /// <returns>Register value, side-effect free; 0 for out-of-range indices.</returns>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            if (channel < 0 || channel > 1 || registerIndex < 0)
                return 0;

            SioChannel ch = channel == 0 ? m_chanA : m_chanB;
            // 16 and up: what was last written to WR0 and up (Z80SioRegister).
            if (registerIndex >= 16) return ch.PeekWriteRegister(registerIndex - 16);
            return ch.PeekReadRegister(registerIndex);
        }

        /// <summary>CPU-side register write. Address bits 0-1 decode into channel (A/B) and register (data/control). Per Z8440 Technical Manual §3 — Write Register Functions.</summary>
        public void Write(uint address, byte value)
        {
            Registers r = (Registers)((address - _startPort) & 0x0F);
            if (LogOn) Logger.Log($"{Name}: Write V:{value:X2}  => A:{address:X4} Register:{r}", Logger.LogLevel.Device);

            switch (r)
            {
                case Registers.Channel_A_Data:
                    m_chanA.data_write(value);
                    break;
                case Registers.Channel_A_Command:
                    m_chanA.control_write(value);
                    break;
                case Registers.Channel_B_Data:
                    m_chanB.data_write(value);
                    break;
                case Registers.Channel_B_Command:
                    m_chanB.control_write(value);
                    break;
                default:
                    break;
            }
        }

        #endregion PUBLIC API

        #region Serial Port PIN update

        /// <summary>
        /// Bytes given to <see cref="SetRXByte"/> for a channel that its receive clock has not yet
        /// moved into the FIFO.
        /// </summary>
        /// <param name="c">
        /// A or B.
        /// </param>
        /// <returns>
        /// The number of bytes still waiting.
        /// </returns>
        public int PendingReceiveCount(CHANNEL c)
        {
            return (c == CHANNEL.A ? m_chanA : m_chanB).PendingReceiveCount;
        }


        /// <summary>
        /// Set RX input signal (full byte) - emulates a full byte received on the RX line 
        /// </summary>
        /// <param name="c">A or B</param>
        /// <param name="data">8 bites data</param>
        public void SetRXByte(CHANNEL c, byte data)
        {

            // Get the channel
            var channel = (c == CHANNEL.A) ? m_chanA : m_chanB;

            channel.receive_byte(data);
        }


        /// <summary>
        /// Set RX input signal (1 bit)
        /// </summary>
        /// <param name="c"></param>
        /// <param name="state"></param>
        public void SetRX(CHANNEL c, byte state)
        {
            // Get the channel
            var channel = (c == CHANNEL.A) ? m_chanA : m_chanB;

            channel.set_rx_bit(state);
        }



        /// <summary>
        /// Set CTS input signal 
        /// </summary>
        /// <param name="c">A or B</param>
        /// <param name="state">0 or 1</param>
        public void SetCTS(CHANNEL c, int state)
        {
            switch (c)
            {
                case CHANNEL.A:
                    m_chanA.cts_w(state);
                    break;
                case CHANNEL.B:
                    m_chanB.cts_w(state);
                    break;
                default:
                    break;
            }
        }

        /// <summary>
        /// Set DCD input signal 
        /// </summary>
        /// <param name="c">A or B</param>
        /// <param name="state">0 or 1</param>
        public void SetDCD(CHANNEL c, int state)
        {
            switch (c)
            {
                case CHANNEL.A:
                    m_chanA.dcd_w(state);
                    break;
                case CHANNEL.B:
                    m_chanB.dcd_w(state);
                    break;
                default:
                    break;
            }
        }

        #endregion


        #region Internal API's - Called from the Channel

        internal readonly byte Z80_DAISY_INT = 0x01;       // interrupt request mask
        internal readonly byte Z80_DAISY_IEO = 0x02;       // interrupt disable mask (IEO)



        /// <summary>
        /// z80daisy_irq_state - get interrupt status
        /// </summary>
        /// <returns></returns>
        internal int z80daisy_irq_state()
        {

            int[] prio = interrupt_priorities();
#if LOG_INT
            if (LogOn) Logger.Log($"Z80SIO z80daisy_irq_state Hi->Lo: {m_int_state[prio[0]]} {m_int_state[prio[1]]} {m_int_state[prio[2]]} {m_int_state[prio[3]]} {m_int_state[prio[4]]} {m_int_state[prio[5]]}", Logger.LogLevel.Device);
#endif

            // loop over all interrupt sources
            int state = 0;
            for (int i = 0; prio.Length > i; ++i)
            {
                // if we're servicing a request, don't indicate more interrupts
                if ((m_int_state[prio[i]] & Z80_DAISY_IEO) != 0)
                {
                    state |= Z80_DAISY_IEO;
                    break;
                }
                state |= m_int_state[prio[i]];
            }

            //LOGINT("Interrupt State %u\n", state);
#if LOG_INT
            if (LogOn) Logger.Log($"Z80SIO Interrupt State {state}", Logger.LogLevel.Device);
#endif
            return state;
        }


        /// <summary>
        /// z80daisy_irq_ack - interrupt acknowledge
        /// </summary>
        /// <returns></returns>
        internal int z80daisy_irq_ack()
        {

            if (_deviceType == DeviceType.I8274)
            {
                return i8274_device_z80daisy_irq_ack();
            }

#if LOG_INT
            Logger.Log($"Z80SIO z80daisy_irq_ack", Logger.LogLevel.Device);
#endif

            // loop over all interrupt sources
            int[] prio = interrupt_priorities();
            for (int i = 0; prio.Length > i; ++i)
            {
                // find the first channel with an interrupt requested
                if ((m_int_state[prio[i]] & Z80_DAISY_INT) != 0)
                {
                    m_int_state[prio[i]] |= Z80_DAISY_IEO; // Set IUS bit (called IEO in z80 daisy lingo)
                    byte vector = read_vector();

#if LOG_INT
                    //LOGINT(" - Found an INT request, returning RR2: %02x\n", vector);
                    Logger.Log($"Z80SIO  - Found an INT request, returning RR2: 0x{vector:X2}", Logger.LogLevel.Error);
#endif


                    check_interrupts();
                    return vector;
                }
            }

            // Did we not find a vector? Get the notion of a default vector from the CPU implementation

#if LOG_INT
            //logerror(" - failed to find an interrupt to ack!\n");
            Logger.Log($"Z80SIO Failed to find an interrupt to ack!", Logger.LogLevel.Error);
#endif
            //if (m_hostcpu)
            //{
            //	// default irq vector is -1 for 68000 but 0 for z80 for example...
            //	int const ret = m_hostcpu->default_irq_vector(INPUT_LINE_IRQ0);
            //	LOGINT(" - failed to find an interrupt to ack [%s], returning default IRQ vector: %02x\n", m_hostcpu->tag(), ret);
            //	return ret;
            //}

            // indicate default vector
            return -1;
        }

        int i8274_device_z80daisy_irq_ack()
        {
            // FIXME: we're not modelling the full behaviour of this chip
            // The 8274 is designed to work with Intel processors with multiple interrupt acknowledge cycles
            // Values placed on the bus depend on WR2 A mode bits and /IPI input
            // +----+----+----+------+--------------+-------+--------+
            // | D5 | D4 | D3 | /IPI | Mode         | Cycle | Data   |
            // +----+----+----+------+--------------+-------+--------+
            // | 0  | -  | -  | -    | non-vectored | -     | hi-Z   |
            // +----+----+----+------+--------------+-------+--------+
            // | 1  | 0  | 0  | 0    | 8085 (1)     | 1     | 0xcd   |
            // |    |    |    |      |              | 2     | vector |
            // |    |    |    |      |              | 3     | 0x00   |
            // +----+----+----+------+--------------+-------+--------+
            // | 1  | 0  | 0  | 1    | 8085 (1)     | 1     | 0xcd   |
            // |    |    |    |      |              | 2     | hi-Z   |
            // |    |    |    |      |              | 3     | hi-Z   |
            // +----+----+----+------+--------------+-------+--------+
            // | 1  | 0  | 1  | 0    | 8085 (2)     | 1     | hi-Z   |
            // |    |    |    |      |              | 2     | vector |
            // |    |    |    |      |              | 3     | 0x00   |
            // +----+----+----+------+--------------+-------+--------+
            // | 1  | 0  | 1  | 1    | 8085 (2)     | 1     | hi-Z   |
            // |    |    |    |      |              | 2     | hi-Z   |
            // |    |    |    |      |              | 3     | hi-Z   |
            // +----+----+----+------+--------------+-------+--------+
            // | 1  | 1  | 0  | 0    | 8086         | 1     | hi-Z   |
            // |    |    |    |      |              | 2     | vector |
            // +----+----+----+------+--------------+-------+--------+
            // | 1  | 1  | 0  | 1    | 8086         | 1     | hi-Z   |
            // |    |    |    |      |              | 2     | hi-Z   |
            // +----+----+----+------+--------------+-------+--------+
            //LOGINT("%s \n", FUNCNAME);


            // don't do this in non-vectored mode
            if ((m_chanB.m_wr2 & WR2.WR2_VECTORED_INT) != 0)
            {
                // loop over all interrupt sources
                int[] prio = interrupt_priorities();
                for (int i = 0; prio.Length > i; ++i)
                {
                    // find the first channel with an interrupt requested
                    if ((m_int_state[prio[i]] & Z80_DAISY_INT) != 0)
                    {
                        m_int_state[prio[i]] |= Z80_DAISY_IEO; // Set IUS bit (called IEO in z80 daisy lingo)
                        byte vector = read_vector();
                        //LOGINT(" - Found an INT request, returning RR2: %02x\n", vector);
#if LOG_INT
                        if (LogOn) Logger.Log($"Z80SIO Found an INT request, returning RR2: 0x{vector:X2}", Logger.LogLevel.Device);
#endif
                        check_interrupts();
                        return vector;
                    }
                }

                // Did we not find a vector? Get the notion of a default vector from the CPU implementation
                //logerror(" - failed to find an interrupt to ack!\n");
#if LOG_INT
                Logger.Log($"Z80SIO Failed to find an interrupt to ack!", Logger.LogLevel.Error);
#endif

            }

#if _has_cpu_
			if (m_hostcpu)
			{
				// default irq vector is -1 for 68000 but 0 for z80 for example...
				int const ret = m_hostcpu->default_irq_vector(INPUT_LINE_IRQ0);
				LOGINT(" - failed to find an interrupt to ack [%s], returning default IRQ vector: %02x\n", m_hostcpu->tag(), ret);
				return ret;
			}
#endif // _has_cpu_

            // indicate default vector
            return -1;
        }


        /// <summary>
        /// z80daisy_irq_reti - return from interrupt
        /// </summary>
        void z80daisy_irq_reti()
        {
            if (_deviceType == DeviceType.I8274)
            {
                i8274_device_z80daisy_irq_reti();
                return;
            }

#if LOG_INT
            Logger.Log($"Z80SIO z80daisy_irq_reti", Logger.LogLevel.Device);
#endif
            return_from_interrupt();
        }

        /// <summary>
        /// z80daisy_irq_reti - return from interrupt (for i8274)
        /// </summary>
        void i8274_device_z80daisy_irq_reti()
        {
#if LOG_INT
            Logger.Log($"Z80SIO z80daisy_irq_reti - 8274/uPD7201 lacks RETI detection, no action taken", Logger.LogLevel.Device);
#endif
        }


        /// <summary>
        /// check_interrupts -
        /// </summary>
        internal void check_interrupts()
        {
#if LOG_INT
            Logger.Log($"Z80SIO check_interrupts", Logger.LogLevel.Device);
#endif
            //LOGINT("%s %s \n", FUNCNAME, tag());
            byte state = ((z80daisy_irq_state() & Z80_DAISY_INT) != 0) ? (byte)line_state.ASSERT_LINE : (byte)line_state.CLEAR_LINE;
            m_out_int_cb(state);
        }


        //-------------------------------------------------
        //  device_validity_check - device-specific validation
        //-------------------------------------------------
        //void device_validity_check(validity_checker &valid) 
        //{
        //	if ((m_hostcpu.finder_tag() != finder_base::DUMMY_TAG) && !m_hostcpu)
        //		osd_printf_error("Host CPU configured but not found.\n");
        //}



        internal void reset_interrupts()
        {


#if LOG_INT
            Logger.Log($"Z80SIO reset_interrupts", Logger.LogLevel.Device);
#endif

            //LOGINT("%s %s \n", FUNCNAME, tag());
            // reset internal interrupt sources			

            //for (auto & elem : m_int_state)
            //{
            //	elem = 0;
            //}

            for (int i = 0; m_int_state.Length > i; i++)
            {
                m_int_state[i] = 0;
            }

            check_interrupts();
        }


        /// <summary>
        /// trigger_interrupt - interrupt has fired
        /// </summary>
        /// <param name="index"></param>
        /// <param name="type"></param>
        internal void trigger_interrupt(int index, int type)
        {
            //LOGINT("%s Chan:%c Type:%s\n", FUNCNAME, 'A' + index, std::array < char const *, 3 >
            //	   { { "INT_TRANSMIT", "INT_EXTERNAL", "INT_RECEIVE"} }
            //[type]);

#if LOG_INT
            if (LogOn) Logger.Log($"Z80SIO Channel trigger_interrupt {(CHANNEL)index} Type:{intModes[type]} ", Logger.LogLevel.Device);
#endif

            // trigger interrupt
            if ((m_int_state[(index * 3) + type] & Z80_DAISY_INT) != 0)
                return;


            m_int_state[(index * 3) + type] |= Z80_DAISY_INT;
            m_chanA.m_rr0 |= RR0.RR0_INTERRUPT_PENDING;

            // check for interrupt
            check_interrupts();
        }



        string[] intModes = { "INT_TRANSMIT", "INT_EXTERNAL", "INT_RECEIVE" };
        /// <summary>
        /// clear_interrupt - interrupt has been cleared
        /// </summary>
        /// <param name="index"></param>
        /// <param name="type"></param>
        internal void clear_interrupt(int index, int type)
        {
            //LOGINT("%s Chan:%c Type:%s\n", FUNCNAME, 'A' + index, std::array < char const *, 3 >
            //	   { { "INT_TRANSMIT", "INT_EXTERNAL", "INT_RECEIVE"} }
            //[type]);

#if LOG_INT
            if (LogOn) Logger.Log($"Z80SIO Channel clear_interrupt {(CHANNEL)index} Type:{intModes[type]}", Logger.LogLevel.Device);
#endif


            // clear interrupt
            if ((m_int_state[(index * 3) + type] & Z80_DAISY_INT) == 0)
                return;


            m_int_state[(index * 3) + type] &= ~Z80_DAISY_INT;

            //if (std::find_if(std::begin(m_int_state), std::end(m_int_state), [](int state)
            //{
            //	return bool(state & Z80_DAISY_INT);
            //}) == std::end(m_int_state))

            // C++ code converted to this statement //TODO: Validate
            //if (Array.FindIndex(m_int_state, state => (state & Z80_DAISY_INT) != 0) == -1) ;
            //for (int i = 0; i < m_int_state.Length; i++)
            //{
            //	int state = m_int_state[i];
            //	if ((state & Z80_DAISY_INT)!=0)
            //	{
            //		m_chanA.m_rr0 = (byte)(m_chanA.m_rr0 & ~(byte)RR0.RR0_INTERRUPT_PENDING);
            //	}
            //}

            if (Array.FindIndex(m_int_state, state => (state & Z80_DAISY_INT) != 0) == -1)
                m_chanA.m_rr0 = m_chanA.m_rr0 & ~RR0.RR0_INTERRUPT_PENDING;


            // update interrupt output
            check_interrupts();
        }


        /// <summary>
        ///  return_from_interrupt - reset interrupt under
        ///  service latch
        /// </summary>
        internal void return_from_interrupt()
        {
            // loop over all interrupt sources
            int[] prio = interrupt_priorities();
            // The loop runs over the priority table, not over m_int_state: the Z80 SIO table has 6
            // entries (2 channels x 3 sources) where m_int_state has 8 slots, and prio[6] threw on
            // every RETI with no interrupt under service (that exception used to be caught here).
            for (int i = 0; prio.Length > i; ++i)
            {
                // find the first channel with an interrupt requested
                if ((m_int_state[prio[i]] & Z80_DAISY_IEO) != 0)
                {
                    // clear the IEO state and update the IRQs
                    m_int_state[prio[i]] &= ~Z80_DAISY_IEO;
                    check_interrupts();

#if LOG_INT
                    //LOGINT("%s - cleared IEO\n", FUNCNAME);
                    Logger.Log($" - Cleared IEO", Logger.LogLevel.Device);
#endif
                    return;
                }
            }

#if LOG_INT
            //LOGINT("%s - failed to find an interrupt to clear IEO on!", FUNCNAME);
            Logger.Log($" - Failed to find an interrupt to clear IEO on!", Logger.LogLevel.Device);
#endif

        }


        /// <summary>
        /// read_vector - read modified interrupt vector
        /// </summary>
        /// <returns></returns>
        internal byte read_vector()
        {
            if (_deviceType == DeviceType.I8274)
            {
                return i8274_device_read_vector();
            }
            byte vec = (byte)m_chanB.m_wr2;

            // if status doesn't affect vector, return unmodified value
            if ((m_chanB.m_wr1 & WR1.WR1_STATUS_VECTOR) == 0)
                return vec;

            // modify vector for highest-priority pending interrupt
            int[] prio = interrupt_priorities();
            vec &= 0xF1; // Clear some bits

            for (int i = 0; prio.Length > i; ++i)
            {
                if ((m_int_state[prio[i]] & Z80_DAISY_INT) != 0)
                {
                    switch (prio[i])
                    {
                        case 0 + (byte)Interrupts.INT_TRANSMIT:
                            return (byte)(vec | 0x08);
                        case 0 + (byte)Interrupts.INT_EXTERNAL:
                            return (byte)(vec | 0x0a);
                        case 0 + (int)Interrupts.INT_RECEIVE:
                            if ((m_chanA.m_rr1 & m_chanA.get_special_rx_mask()) != 0)
                                return (byte)(vec | 0x0e);
                            else
                                return (byte)(vec | 0x0c);
                        case 3 + (byte)Interrupts.INT_TRANSMIT:
                            return (byte)(vec | 0x00);
                        case 3 + (int)Interrupts.INT_EXTERNAL:
                            return (byte)(vec | 0x02);
                        case 3 + (int)Interrupts.INT_RECEIVE:
                            if ((m_chanB.m_rr1 & m_chanB.get_special_rx_mask()) != 0)
                                return (byte)(vec | 0x06);
                            else
                                return (byte)(vec | 0x04);
                    }
                }
            }

            // no interrupt pending - stuff 011 in the variable bits
            return (byte)(vec | 0x06);
        }

        /*
		   8274: "RR2 contains the vector which gets modified to indicate the source of interrupt. However, the state of
		   the vector does not change if no new interrupts are generated. The contents of RR2 are only changed when
		   a new interrupt is generated. In order to get the correct information, RR2 must be read only after an
		   interrrupt is generated, otherwise it will indicate the previous state."
		   8274: "If RR2 is specified but not read, no internal interrupts, regardless of priority, are accepted."
		*/
        byte i8274_device_read_vector()
        {
            //// 8086 and 8085 modes have different variable bits
            bool aff = (m_chanB.m_wr1 & WR1.WR1_STATUS_VECTOR) != 0;
            int shift = (((m_chanA.m_wr2 & WR2.WR2_MODE_MASK) == WR2.WR2_MODE_8086_8088) ? 0 : 2);
            byte vec = (byte)m_chanB.m_wr2;

            //// if status doesn't affect vector, return unmodified value
            if (aff)
                vec = (byte)(vec & ~(0x07 << shift));

            //// modify vector for highest-priority pending interrupt
            int[] prio = interrupt_priorities();
            for (int i = 0; prio.Length > i; ++i)
            {
                if ((m_int_state[prio[i]] & Z80_DAISY_INT) != 0)
                {
                    const RR1 RR1_SPECIAL = RR1.RR1_RX_OVERRUN_ERROR | RR1.RR1_CRC_FRAMING_ERROR | RR1.RR1_END_OF_FRAME;

                    // in non-vectored mode this serves the same function as the end of the second acknowldege cycle
                    //if (!(m_chanB.m_wr2 & (byte)WR2.WR2_VECTORED_INT) && !machine().side_effects_disabled())
                    if ((m_chanB.m_wr2 & WR2.WR2_VECTORED_INT) == 0) // && !machine().side_effects_disabled())
                    {
                        m_int_state[prio[i]] |= Z80_DAISY_IEO;
                        check_interrupts();
                    }

                    // if status doesn't affect vector return unmodified value
                    if (!aff)
                        return vec;

                    switch (prio[i])
                    {
                        case 0 + (byte)Interrupts.INT_TRANSMIT:
                            return (byte)(vec | (0x04U << shift));
                        case 0 + (byte)Interrupts.INT_EXTERNAL:
                            return (byte)(vec | (0x05U << shift));
                        case 0 + (byte)Interrupts.INT_RECEIVE:
                            if (
                                ((m_chanA.m_wr1 & WR1.WR1_RX_INT_MODE_MASK) == WR1.WR1_RX_INT_ALL_PARITY) &&
                                ((m_chanA.m_rr1 & RR1_SPECIAL | RR1.RR1_PARITY_ERROR) != 0)
                                )
                                return (byte)(vec | (0x07U << shift));
                            else if (
                                ((m_chanA.m_wr1 & WR1.WR1_RX_INT_MODE_MASK) == WR1.WR1_RX_INT_ALL) &&
                                ((m_chanA.m_rr1 & RR1_SPECIAL) != 0)
                                )
                                return (byte)(vec | (0x07U << shift));
                            else
                                return (byte)(vec | (0x06U << shift));
                        case 3 + (byte)Interrupts.INT_TRANSMIT:
                            return (byte)(vec | (0x00U << shift));
                        case 3 + (byte)Interrupts.INT_EXTERNAL:
                            return (byte)(vec | (0x01U << shift));
                        case 3 + (byte)Interrupts.INT_RECEIVE:
                            if (
                                ((m_chanB.m_wr1 & WR1.WR1_RX_INT_MODE_MASK) == WR1.WR1_RX_INT_ALL_PARITY) &&
                                ((m_chanB.m_rr1 & (RR1_SPECIAL | RR1.RR1_PARITY_ERROR)) != 0)
                                )
                                return (byte)(vec | (0x03U << shift));
                            else if (
                                ((m_chanB.m_wr1 & WR1.WR1_RX_INT_MODE_MASK) == WR1.WR1_RX_INT_ALL) &&
                                ((m_chanB.m_rr1 & RR1_SPECIAL) != 0)
                                )
                                return (byte)(vec | (0x03U << shift));
                            else
                                return (byte)(vec | (0x02U << shift));
                    }
                }
            }

            // no interrupt pending - stuff 111 in the variable bits
            return (byte)(aff ? (vec | (0x07 << shift)) : vec);
        }

        static int[] prio = new int[]
        {
            0 + (byte)Interrupts.INT_RECEIVE,
            0 + (byte)Interrupts.INT_TRANSMIT,
            0 + (byte)Interrupts.INT_EXTERNAL,
            3 + (byte)Interrupts.INT_RECEIVE,
            3 + (byte)Interrupts.INT_TRANSMIT,
            3 + (byte)Interrupts.INT_EXTERNAL,
/*
			// Pad to 8 elements as the C++ code uses "EQUIVALENT_ARRAY" macro
			0,
			0
*/
		};

        /// <summary>
        ///  interrupt_priorities - get interrupt indexes
        ///  in priority order
        /// </summary>
        /// <returns></returns>
        int[] interrupt_priorities()
        {

            if (_deviceType == DeviceType.I8274)
            {
                return i8274_device_interrupt_priorities();
            }


            return prio;
        }

        static int[] prio_a = new int[]
            {
                0 + (byte)Interrupts.INT_RECEIVE,
                3 + (byte)Interrupts.INT_RECEIVE,
                0 + (byte)Interrupts.INT_TRANSMIT,
                3 + (byte)Interrupts.INT_TRANSMIT,
                0 + (byte)Interrupts.INT_EXTERNAL,
                3 + (byte)Interrupts.INT_EXTERNAL,

				// Pad to 8 elements as the C++ code uses "EQUIVALENT_ARRAY" macro
				0,
                0
            };

        static int[] prio_b = new int[]
        {
            0 + (byte)Interrupts.INT_RECEIVE,
            0 + (byte)Interrupts.INT_TRANSMIT,
            3 + (byte)Interrupts.INT_RECEIVE,
            3 + (byte)Interrupts.INT_TRANSMIT,
            0 + (byte)Interrupts.INT_EXTERNAL,
            3 + (byte)Interrupts.INT_EXTERNAL,

			// Pad to 8 elements as the C++ code uses "EQUIVALENT_ARRAY" macro
			0,
            0

        };
        int[] i8274_device_interrupt_priorities()
        {
            return ((m_chanA.m_wr2 & WR2.WR2_PRIORITY) != 0) ? prio_a : prio_b;
        }


        /// <summary>
        /// Call this to acknowledge that you have received an interrupt
        /// </summary>
        public void AcknowledgeInterrupt()
        {
            m1_r();
        }


        /// <summary>
        /// m1_r - interrupt acknowledge
        /// </summary>
        /// <returns></returns>
        int m1_r()
        {
#if LOG_INT
            Logger.Log($"Z80SIO m1_r", Logger.LogLevel.Device);
#endif
            //LOGINT("%s %s \n", FUNCNAME, tag());
            return z80daisy_irq_ack();
        }
        #endregion Called from the Channel


        #region Events out from UART

        /// <summary>
        /// Send a whole byte
        /// </summary>
        /// <param name="index"></param>
        /// <param name="tx"></param>
        internal void m_out_tx_data_cb(byte index, byte tx)
        {
            if (OnTransmitData != null)
            {
                OnTransmitData(index, tx);
            }

        }


        /// <summary>
        /// Send a TXD bit
        /// </summary>
        /// <param name="index"></param>
        /// <param name="tx"></param>
        internal void m_out_txd_cb(byte index, byte tx)
        {
            if (OnTxd != null)
            {
                OnTxd(index, tx);
            }
        }



        internal void m_out_dtr_cb(byte index, byte state)
        {

            if (OnDTR != null)
            {
                OnDTR(index, state);
            }
        }

        internal void m_out_rts_cb(byte index, byte state)
        {
            if (OnRTS != null)
            {
                OnRTS(index, state);
            }

        }



        internal void m_out_wrdy_cb(byte index, byte state)
        {
            if (OnReady != null)
            {
                OnReady(index, state);
            }
        }


        internal void m_out_sync_cb(byte index, byte state)
        {

        }
        internal void m_out_int_cb(byte state)
        {

            if (OnInterrupt != null)
            {
                OnInterrupt(0xFF, state);
            }
        }

        internal void m_out_rxdrq_cb(byte index, int v)
        {

        }
        internal void m_out_txdrq_cb(byte index, int v)
        {

        }




        #endregion Events out from UART
    }
}
