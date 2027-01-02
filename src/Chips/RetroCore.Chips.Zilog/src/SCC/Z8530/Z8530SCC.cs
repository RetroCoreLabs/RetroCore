//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Zilog Z8030/Z8530 SCC Serial Communications Controller Technical Manual, 00-2057-03, September 1986
//   Zilog SCC User's Manual, 1992
//   Zilog Z80C30/Z85C30 CMOS SCC Product Specification PS0117: https://www.zilog.com/docs/serial/ps0117.pdf
//   VersaLogic M7312 manual, a board with the chip:
//     https://www.versalogic.com/wp-content/themes/vsl-new/assets/pdf/manuals/M7312-4.pdf
//   https://en.wikipedia.org/wiki/Zilog_SCC
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Zilog.SCC.Z8530
{
    /*
                                           _________________________
                         /      <--> D7 --|                         |-- TxDA --->      \ Serial        \
                         |      <--> D6 --|                         |-- RxDA <---      / Data           |
                         |      <--> D5 --|                         |-- /TRxCA <-->    \ Channel        |
                         |      <--> D4 --|                         |-- /RTxCA <---    / Clocks         |
        DATA BUS         |      <--> D3 --|                         |-- /SYNCA <-->    \                | CHANNEL A
                         |      <--> D2 --|                         |-- /W/REQA --->    | Channel       |
                         |      <--> D1 --|                         |-- /DTR/REQA --->  | controls      |
                         \      <--> D0 --|                         |-- /RTSA --->      | for modem,    |
        BUS TIMING       /      --> /RD --|                         |-- /CTSA <---      | DMA and other |
        AND RESET        \      --> /WR --|                         |-- /DCDA <---     /               /
                         /      --> A/B --|                         |-- TxDB  --->     \ Serial        \
        CONTROL          |      --> /CE --|                         |-- RxDB <---      / Data           |
                         \      --> D/C --|                         |-- /TRxCB <-->    \ Channel        |
                         /      <-- INT --|                         |-- /RTxCB <---    / Clocks         |
        INTERRUPT        |  --> /INTACK --|                         |-- /SYNCB <-->    \                | CHANNEL B
                         |      --> IEI --|                         |-- /W/REQB   --->  | Channel       |
                         \      <-- IEO --|                         |-- /DTR/REQB --->  | controls      |
                                          |                         |-- /RTSB     --->  | for modem,    |
                                          |                         |-- /CTSB <---      | DMA and other |
                                          |                         |-- /DCDB <---     /               /
                                          |_________________________|
                                                 Z85C30 pin functions



                                            ___________    __________
                                           |           \__/          |
                                           |                         |
                                D1 ----> 1 |                         | 40 ----> D0
                                D3 ----> 2 |                         | 39 ----> D2
                                D5 ----> 3 |                         | 38 ----> D4
                                D7 ----> 4 |                         | 37 ----> D6
                               INT ----> 5 |                         | 36 ----> RD
                               IEO ----> 6 |                         | 35 ----> WR
                               IEI ----> 7 |                         | 34 ----> A/B
                               INTACK -> 8 |                         | 33 ----> CE
                               +5V ----> 9 |         Z85C30          | 32 ----> D/Č
                               W/REQA ->10 |                         | 31 ----> GND
                               SYNCA -> 11 |                         | 30 ----> W/REQB
                               RTxCA -> 12 |                         | 29 ----> SYNCB
                              RxDA ---->13 |                         | 28 ----> RTxCB
                               TRxCA -> 14 |                         | 27 ----> RxDB
                              TxDA ---->15 |                         | 26 ----> TRxCB
                              DTR/REQA->16 |                         | 25 ----> TxDB
                              RTSA ---->17 |                         | 24 ----> DTR/REQB
                              CTSA ---->18 |                         | 23 ----> RTSB
                              DCDA ---->19 |                         | 22 ----> CTSB
                              PCLK ---->20 |                         | 21 ----> DCDB
                                           |_________________________|

                                            Z8530 DIP Pin Assignments
    */

    /// <summary>
    /// Zilog Z8530 Serial Communications Controller (SCC): two serial channels, asynchronous and synchronous.
    /// </summary>
    /// <remarks>
    /// <para><b>Channels and registers</b></para>
    /// The chip has two channels, A and B, each with its own write registers (WR), read registers (RR), receive queue
    /// and CTS and DCD inputs (<see cref="Z8530Channel"/>). The interrupt vector (WR2), the master interrupt control
    /// (WR9) and the interrupt pending bits (RR3) are there once, for both.
    /// The bus sees four places: control and data of each channel. A control access goes to the register the register
    /// pointer names. The pointer is set by a write to WR0 and is 0 again after the next control access, so every
    /// register but WR0 and RR0 takes two accesses (section 3.5).
    /// <para><b>Address pins</b></para>
    /// A/B chooses the channel and D/C data or control. Each computer wires them to address lines of its own: the
    /// Macintosh 128, 512 and Plus to A1 and A2, the Sun-2 to A2 and A1. The constructor takes the two line numbers.
    /// <para><b>What is not modelled</b></para>
    /// A byte written is sent at once, so the transmit buffer is always empty. SDLC, the other synchronous modes, the
    /// phase-locked loop and the SYNC pins have no line behind them. The interrupt-under-service bits are not kept, so
    /// "Reset Highest IUS" has nothing to do.
    /// Page and table numbers are those of the Zilog SCC Technical Manual, September 1986.
    /// </remarks>
    // For the chip browser (chip.ireg): which register a control access reaches depends on the register pointer, and the
    // place of the two address pins depends on the computer, so no table of bus offsets can describe the registers. The
    // indirect register map and IIndirectRegisterFile below show any register of a channel without touching the pointer.
    // chip.read at a bus address still gives the register the program last pointed at.
    [Chip(PclkHz,
        Name = "Z8530 SCC",
        Description = "Serial Communications Controller — dual-channel async/SDLC UART",
        Manufacturer = "Zilog",
        PartNumber = "Z8530",
        Year = 1981)]
    // The channels carry the letters of the data sheet. Zilog SCC User's Manual (1992), section 1.4.2 "Pin
    // Descriptions (Z85X30 Only)", page 1-8: "A//B. Channel A/Channel B (input). This signal selects the channel in
    // which the read or write operation occurs. High selects channel A and Low selects channel B."
    // PeekIndirectRegister takes 0 for channel A and 1 for channel B.
    [ChipIndirectRegisterMap(typeof(Z8530Register), ChannelCount = 2, ChannelNames = new[] { "channel A", "channel B" })]
    public class Z8530SCC : ChipBase, IMemoryDevice, IIndirectRegisterFile, IWakeableDevice
    {
        /// <summary>
        /// How often each interrupt source was pending when /INT went active: receive, transmit and External/Status of
        /// channel A, then the same three of channel B.
        /// </summary>
        public readonly long[] IrqRiseSourceCounts = new long[6];

        /// <summary>
        /// How often each byte value was sent on channel A, by value.
        /// </summary>
        public readonly long[] WriteDataHistogram_ChA = new long[256];

        private readonly Z8530Channel _channelA = new Z8530Channel(
            Z8530PendingBits.ChannelAReceive, Z8530PendingBits.ChannelATransmit, Z8530PendingBits.ChannelAExternalStatus);

        private readonly Z8530Channel _channelB = new Z8530Channel(
            Z8530PendingBits.ChannelBReceive, Z8530PendingBits.ChannelBTransmit, Z8530PendingBits.ChannelBExternalStatus);

        // The address lines the A/B and the D/C pin are wired to.
        private readonly byte _channelPin;
        private readonly byte _dataPin;

        /// <summary>
        /// How often /INT went active.
        /// </summary>
        public long IrqRiseTotalCount;

        /// <summary>
        /// How often /INT went inactive because nothing was pending any more or the interrupts were switched off.
        /// </summary>
        public long IrqFallTotalCount;

        /// <summary>
        /// How often an interrupt was looked for and found while /INT was active already.
        /// </summary>
        public long DiagCheckIrqAlreadyAssertedCount;

        /// <summary>
        /// Bytes the program sent on channel A.
        /// </summary>
        public long WriteDataCount_ChA;

        /// <summary>
        /// Bytes the program sent on channel B.
        /// </summary>
        public long WriteDataCount_ChB;

        // The registers both channels share: the register pointer, WR2, WR9 without its reset command, and RR3.
        private int _registerPointer;
        private byte _interruptVector;
        private Z8530MasterBits _masterInterruptControl;
        private Z8530PendingBits _interruptPending;

        // True while /INT is active.
        private bool _interruptAsserted;

        // Clocks since the last receive check.
        private int _receiveCheckClocks;

        // The scheduler's call that brings this chip up to the present before a register
        // access, a received byte or a pin change, while it sleeps. Null when the chip is
        // ticked by hand.
        private DeviceWake? _wake;

        // The clock on the PCLK pin of the Sun boards: there SunOS gets 1200 bits per second with 0x7E.
        private const int PclkHz = 4_915_200;

        // One start bit, eight data bits and one stop bit.
        private const int LineCharacterBits = 10;

        // A receive check is made on every 1001st clock while /INT is not active.
        private const int ReceiveCheckPeriod = 1001;

        // In the register numbers of PeekIndirectRegister, WR0 comes after RR15.
        private const int FirstWriteRegister = Z8530Channel.RegisterCount;

        /// <summary>
        /// Tells about one access of the program to the chip.
        /// </summary>
        /// <param name="address">
        /// The full bus address, not an offset, so the channel and data or control can be told from it.
        /// </param>
        /// <param name="value">
        /// The byte read or written.
        /// </param>
        /// <param name="isWrite">
        /// <c>true</c> for a write.
        /// </param>
        public delegate void Z8530RegisterAccess(uint address, byte value, bool isWrite);

        /// <summary>
        /// Raised when the interrupt output changes. The host wires it to an interrupt input of the CPU.
        /// </summary>
        public event Z8530InterruptChanged? OnInterruptChanged;

        /// <summary>
        /// Raised when channel A sends a byte on its TxD pin.
        /// </summary>
        public event Z8530ByteTransmitted? OnChannelATransmit;

        /// <summary>
        /// Raised when channel B sends a byte on its TxD pin.
        /// </summary>
        public event Z8530ByteTransmitted? OnChannelBTransmit;

        /// <summary>
        /// Raised when the receive queue of channel A has room again: the program has read a byte from it, or has reset
        /// the channel.
        /// </summary>
        /// <remarks>
        /// For a device whose byte <see cref="TryQueueReceiveData"/> refused, to send it now.
        /// </remarks>
        public event Z8530ReceiveRoom? OnChannelAReceiveRoom;

        /// <summary>
        /// Raised on each <see cref="ReadByte"/> and <see cref="WriteByte"/>, never on <see cref="PeekByte"/>, to follow
        /// what the program does with the chip.
        /// </summary>
        public event Z8530RegisterAccess? OnRegisterAccess;

        /// <summary>
        /// Makes an SCC.
        /// </summary>
        /// <remarks>
        /// The machine puts the chip in its address space with <c>bus.AttachMemoryDevice(chip, start, end)</c>.
        /// </remarks>
        /// <param name="name">
        /// The name shown in logs and windows.
        /// </param>
        /// <param name="channelPin">
        /// The address line on the A/B pin: 1 is channel A.
        /// </param>
        /// <param name="dataCommandPin">
        /// The address line on the D/C pin: 1 is data, 0 control.
        /// </param>
        public Z8530SCC(string name = "Z8530SCC", byte channelPin = 0, byte dataCommandPin = 1)
        {
            Name = name;
            _channelPin = channelPin;
            _dataPin = dataCommandPin;
            ResetChip();
        }

        /// <inheritdoc/>
        public uint StartAddress { get; private set; }

        /// <inheritdoc/>
        public uint EndAddress { get; private set; }

        /// <inheritdoc/>
        public uint Size => EndAddress - StartAddress + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; }

        /// <summary>
        /// The DCD input of channel A.
        /// </summary>
        public bool DCD_A
        {
            get => _channelA.Dcd;
            set => SetPin(_channelA, Z8530StatusBits.Dcd, value);
        }

        /// <summary>
        /// The DCD input of channel B.
        /// </summary>
        public bool DCD_B
        {
            get => _channelB.Dcd;
            set => SetPin(_channelB, Z8530StatusBits.Dcd, value);
        }

        /// <summary>
        /// The CTS input of channel A.
        /// </summary>
        public bool CTS_A
        {
            get => _channelA.Cts;
            set => SetPin(_channelA, Z8530StatusBits.Cts, value);
        }

        /// <summary>
        /// The CTS input of channel B.
        /// </summary>
        public bool CTS_B
        {
            get => _channelB.Cts;
            set => SetPin(_channelB, Z8530StatusBits.Cts, value);
        }

        /// <summary>
        /// Tells whether the chip drives its /INT output now.
        /// </summary>
        /// <remarks>
        /// A computer with two SCCs on one interrupt level, such as the Sun-3, reads this to know which of them to
        /// acknowledge with <see cref="InterruptAck"/>.
        /// </remarks>
        public bool HasPendingInterrupt => _interruptAsserted;

        /// <summary>
        /// The interrupt pending bits, as RR3 of channel A shows them.
        /// </summary>
        public byte DiagInterruptPendingByte => (byte)_interruptPending;

        /// <summary>
        /// What was last written to WR1 of channel A. Bits 4 and 3 are 0 when its receive interrupts are off.
        /// </summary>
        public byte DiagChannelA_WR1 => _channelA.Written(1);

        /// <summary>
        /// What was last written to WR1 of channel B.
        /// </summary>
        public byte DiagChannelB_WR1 => _channelB.Written(1);

        /// <summary>
        /// Bytes waiting in the receive queue of channel A.
        /// </summary>
        public int DiagChannelA_FifoCount => _channelA.ReceivedCount;

        /// <summary>
        /// Bytes waiting in the receive queue of channel B.
        /// </summary>
        public int DiagChannelB_FifoCount => _channelB.ReceivedCount;

        /// <summary>
        /// The master interrupt control, WR9.
        /// </summary>
        public byte DiagWR9 => (byte)_masterInterruptControl;

        #region IMemoryDevice

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= StartAddress && address <= EndAddress;

        /// <summary>
        /// Sets the addresses the chip answers to. The machine calls it when it puts the chip on the bus; before that
        /// the range is empty.
        /// </summary>
        /// <param name="startAddress">
        /// The first address.
        /// </param>
        /// <param name="endAddress">
        /// The last address.
        /// </param>
        public void SetAddressRange(uint startAddress, uint endAddress)
        {
            StartAddress = startAddress;
            EndAddress = endAddress;
            OnAddressesChanged();
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            _wake?.Invoke();
            Z8530Channel channel = ChannelAt(address);
            byte value;
            if (IsData(address))
            {
                value = ReadReceivedByte(channel);
            }
            else
            {
                int number = ReadRegisterNumber(channel, _registerPointer);
                value = number == (int)Z8530Register.RR8ReceiveData
                    ? ReadReceivedByte(channel)
                    : PeekReadRegister(channel, number);
            }

            // The pointer names RR0 and WR0 again after every access but the write to WR0 that sets it (section 3.5).
            _registerPointer = 0;
            OnRegisterAccess?.Invoke(address, value, isWrite: false);
            return value;
        }

        /// <summary>
        /// Gives the byte <see cref="ReadByte"/> would give and changes nothing: no byte leaves the receive queue, the
        /// register pointer stays and /INT does not move.
        /// </summary>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <returns>
        /// The byte a read would give now.
        /// </returns>
        public override byte PeekByte(uint address)
        {
            Z8530Channel channel = ChannelAt(address);
            return IsData(address)
                ? channel.PeekReceived()
                : PeekReadRegister(channel, ReadRegisterNumber(channel, _registerPointer));
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            _wake?.Invoke();
            OnRegisterAccess?.Invoke(address, value, isWrite: true);

            Z8530Channel channel = ChannelAt(address);
            bool roomInChannelA = false;
            if (IsData(address))
            {
                Transmit(channel, value);
            }
            else
            {
                int number = _registerPointer;
                _registerPointer = 0;
                roomInChannelA = WriteRegister(channel, number, value);
            }

            UpdateInterruptOutput();
            if (roomInChannelA)
            {
                OnChannelAReceiveRoom?.Invoke();
            }
        }

        #endregion IMemoryDevice

        #region IIndirectRegisterFile

        /// <summary>
        /// Gives a register of a channel by its number and changes nothing.
        /// </summary>
        /// <param name="channel">
        /// 0 for channel A, 1 for channel B.
        /// </param>
        /// <param name="registerIndex">
        /// 0 to 15 for RR0 to RR15, or 16 to 31 for what was last written to WR0 to WR15 (see
        /// <see cref="Z8530Register"/>).
        /// </param>
        /// <returns>
        /// The value of the register, or 0 when there is no such channel or register.
        /// </returns>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            if (channel < 0 || channel > 1 || registerIndex < 0 || registerIndex >= FirstWriteRegister + Z8530Channel.RegisterCount)
            {
                return 0;
            }

            Z8530Channel chosen = Select(channel == 0);
            return registerIndex < FirstWriteRegister
                ? PeekReadRegister(chosen, ReadRegisterNumber(chosen, registerIndex))
                : PeekWriteRegister(chosen, registerIndex - FirstWriteRegister);
        }

        #endregion IIndirectRegisterFile

        #region Clock and sleep

        /// <inheritdoc/>
        public override void Reset()
        {
            _wake?.Invoke();
            ResetChip();
            UpdateInterruptOutput();
        }

        /// <inheritdoc/>
        public override void Tick()
        {
            AdvanceOneClock();
        }

        /// <summary>
        /// Runs the clocks the call stands for, sleeping through the ones on which nothing
        /// but a counter moves.
        /// </summary>
        /// <remarks>
        /// A clock does real work only when a running baud-rate generator reaches zero, or
        /// when the receive check every thousand clocks has something to look at. Between
        /// those clocks both counters only count, so they are moved on in one step and the
        /// chip does exactly what as many single clocks would do.
        /// </remarks>
        /// <param name="tick">
        /// The scheduler tick; its clock count is how many SCC clocks have passed.
        /// </param>
        public override void Clock(in SchedulerTick tick)
        {
            long clocks = tick.Clocks;
            while (clocks > 0)
            {
                long next = ClocksToNextEvent();
                if (next > clocks)
                {
                    SkipClocks(clocks);
                    return;
                }
                SkipClocks(next - 1);
                AdvanceOneClock();
                clocks -= next;
            }
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
        }

        /// <summary>
        /// Answers how many clocks pass before one of them has work to do.
        /// </summary>
        /// <remarks>
        /// The answer is the nearer of the running baud-rate generators' zero counts and,
        /// while the receive check has something to look at, the next check. Anything that
        /// changes either one comes through a register access, a received byte, a pin change
        /// or a reset, and each of those wakes the chip first.
        /// </remarks>
        /// <returns>
        /// The clocks to skip, or <see cref="IWakeableDevice.NoWorkUntilWoken"/>.
        /// </returns>
        public long ClocksUntilWork()
        {
            long next = ClocksToNextEvent();
            return next == long.MaxValue ? IWakeableDevice.NoWorkUntilWoken : next - 1;
        }

        #endregion Clock and sleep

        #region The far end of the lines

        /// <summary>
        /// A byte comes in on a channel from the device at the far end: a terminal, a keyboard, a mouse.
        /// </summary>
        /// <remarks>
        /// It makes its receive interrupt at once, when those are on, as <see cref="TryQueueReceiveData"/> does. The
        /// receive check of <see cref="Tick"/> comes only every thousand clocks, which at the chip's own clock is longer
        /// than a CPU waits for a byte.
        /// </remarks>
        /// <param name="channelA">
        /// <c>true</c> for channel A; <c>false</c> for channel B.
        /// </param>
        /// <param name="data">
        /// The byte. It is lost when the receive queue is full.
        /// </param>
        public void QueueReceiveData(bool channelA, byte data)
        {
            TryQueueReceiveData(channelA, data);
        }

        /// <summary>
        /// A byte comes in on a channel, and the caller learns whether there was room for it.
        /// </summary>
        /// <remarks>
        /// For a sender that can wait: a queue of typed keys, a network bridge, a terminal.
        /// The interrupt is raised on the same access the byte arrives on. A host can send bytes faster than the program
        /// takes them, and with the receive check alone the bytes after the first would wait without an interrupt.
        /// </remarks>
        /// <param name="channelA">
        /// <c>true</c> for channel A; <c>false</c> for channel B.
        /// </param>
        /// <param name="data">
        /// The byte.
        /// </param>
        /// <returns>
        /// <c>true</c> when the byte was taken, <c>false</c> when the receive queue was full and it was not.
        /// </returns>
        public bool TryQueueReceiveData(bool channelA, byte data)
        {
            _wake?.Invoke();
            Z8530Channel channel = Select(channelA);
            if (!channel.Receive(data))
            {
                return false;
            }
            SetReceivePending(channel);
            UpdateInterruptOutput();
            return true;
        }

        /// <summary>
        /// The receive line of a channel goes into a break, or comes out of it: what the BREAK key of a terminal does.
        /// </summary>
        /// <param name="channelA">
        /// <c>true</c> for channel A; <c>false</c> for channel B.
        /// </param>
        /// <param name="active">
        /// <c>true</c> when the break begins, <c>false</c> when the line is back at 1.
        /// </param>
        /// <remarks>
        /// The caller holds the line for as long as the terminal would. RR0 bit 7 shows the break,
        /// each change raises an External/Status interrupt when enabled, and the end leaves one
        /// null character in the receive FIFO (pages 4-6 and 5-1).
        /// </remarks>
        public void SetReceiveBreak(bool channelA, bool active)
        {
            _wake?.Invoke();
            Z8530Channel channel = Select(channelA);
            if (!channel.SetBreak(active))
            {
                return;
            }
            if (!active)
            {
                SetReceivePending(channel);
            }
            UpdateInterruptOutput();
        }

        /// <summary>
        /// A character comes in on a channel's receive line at the speed of its sender: eight data
        /// bits, no parity, one stop bit.
        /// </summary>
        /// <param name="channelA">
        /// <c>true</c> for channel A; <c>false</c> for channel B.
        /// </param>
        /// <param name="data">
        /// The character sent.
        /// </param>
        /// <param name="bitsPerSecond">
        /// The sender's speed.
        /// </param>
        /// <remarks>
        /// A receiver set to another speed samples the line at its own bit times, so it reads other
        /// characters, and a break where the line stays at 0 for longer than its character. SunOS
        /// finds the speed of the mouse by those breaks.
        /// The receiver starts at the falling edge, samples the middle of each bit, checks one stop
        /// bit, and waits half a bit more after a framing error (section 5.1.1 and RR1 bit 6).
        /// The character goes in as it is, as <see cref="QueueReceiveData"/> does, when the receiver
        /// is not set up for eight bits without parity from its own baud rate generator on PCLK:
        /// its speed is not known then. A character with a framing error that is not a break goes in
        /// without its error bit, because the receive FIFO here holds no error bits.
        /// </remarks>
        public void ReceiveCharacter(bool channelA, byte data, int bitsPerSecond)
        {
            int receiver = Select(channelA).ReceiverBitsPerSecond(PclkHz);
            if (receiver == 0)
            {
                QueueReceiveData(channelA, data);
                return;
            }

            // Time in units that make both kinds of bit a whole number of them.
            long lineBit = 2L * receiver;
            long halfReceiverBit = bitsPerSecond;
            int line = (data << 1) | (1 << (LineCharacterBits - 1));
            long now = 0;
            while (now < LineCharacterBits * lineBit)
            {
                if (LineLevel(line, now, lineBit) != 0)
                {
                    now = ((now / lineBit) + 1) * lineBit;
                    continue;
                }
                int received = 0;
                for (int bit = 0; bit < 8; bit++)
                {
                    received |= LineLevel(line, now + (halfReceiverBit * ((2 * bit) + 3)), lineBit) << bit;
                }
                now += halfReceiverBit * ((2 * LineCharacterBits) - 1);
                if (LineLevel(line, now, lineBit) != 0)
                {
                    QueueReceiveData(channelA, (byte)received);
                }
                else if (received != 0)
                {
                    QueueReceiveData(channelA, (byte)received);
                    now += halfReceiverBit;
                }
                else
                {
                    SetReceiveBreak(channelA, true);
                    while (LineLevel(line, now, lineBit) == 0)
                    {
                        now = ((now / lineBit) + 1) * lineBit;
                    }
                    SetReceiveBreak(channelA, false);
                }
            }
        }

        /// <summary>
        /// Sets the DCD inputs of both channels at the same moment, so one interrupt tells of both.
        /// </summary>
        /// <param name="dcd_a">
        /// The level for channel A.
        /// </param>
        /// <param name="dcd_b">
        /// The level for channel B.
        /// </param>
        public void SetDCD(bool dcd_a, bool dcd_b)
        {
            _wake?.Invoke();
            _channelA.SetPin(Z8530StatusBits.Dcd, dcd_a);
            _channelB.SetPin(Z8530StatusBits.Dcd, dcd_b);
            UpdateInterruptOutput();
        }

        /// <summary>
        /// Reads write register 5 (transmit parameters and controls) of one channel without side
        /// effects.
        /// </summary>
        /// <remarks>
        /// Bits 6 and 5 are the transmit character length: 00 five bits or fewer, 01 seven,
        /// 10 six, 11 eight (Zilog Z85230/Z80230 ESCC Technical Manual, 1991, Figure 18, p.24,
        /// the same register as the Z8530's). A device at the far end of the line uses it to know
        /// how many data bits of each byte the chip sends.
        /// </remarks>
        /// <param name="channelA">
        /// <c>true</c> for channel A; <c>false</c> for channel B.
        /// </param>
        /// <returns>
        /// The byte the program last wrote to WR5 of that channel.
        /// </returns>
        public byte PeekWriteRegister5(bool channelA)
        {
            return Select(channelA).Written(5);
        }

        /// <summary>
        /// Reads, without side effects, a write register that sets the clocks of a channel.
        /// </summary>
        /// <remarks>
        /// WR4 has the clock mode in bits 7 and 6, WR11 the clock sources, WR12 and WR13 the time constant of the baud
        /// rate generator, low and high, and WR14 the source of the generator (bit 1: 1 is PCLK, 0 RTxC) and its enable
        /// (bit 0). A device at the far end of the line, such as a modem, uses them to know the speed the program set.
        /// </remarks>
        /// <param name="channelA">
        /// <c>true</c> for channel A; <c>false</c> for channel B.
        /// </param>
        /// <param name="register">
        /// 4, 11, 12, 13 or 14.
        /// </param>
        /// <returns>
        /// The byte the program last wrote.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="register"/> is another number.
        /// </exception>
        public byte PeekClockRegister(bool channelA, int register)
        {
            if (register != 4 && (register < 11 || register > 14))
            {
                throw new ArgumentOutOfRangeException(nameof(register), "WR" + register + " is not a clock register (4, 11, 12, 13 or 14).");
            }
            return Select(channelA).Written(register);
        }

        #endregion The far end of the lines

        /// <summary>
        /// The CPU acknowledges the interrupt: /INT goes inactive, and active again at once when something is still
        /// pending.
        /// </summary>
        /// <param name="vector">
        /// The vector the CPU takes. The chip has one /INT output and does not look at it.
        /// </param>
        /// <returns>
        /// <c>true</c> when the chip was asking for an interrupt.
        /// </returns>
        public bool InterruptAck(byte vector)
        {
            _wake?.Invoke();
            if (!_interruptAsserted)
            {
                return false;
            }

            // The pending bits stay: a pending bit goes away when its cause is served, not by the acknowledge (section 4.2).
            _interruptAsserted = false;
            OnInterruptChanged?.Invoke(false);
            UpdateInterruptOutput();
            return true;
        }

        // The level of the line at a time; after the character it rests at 1.
        private static int LineLevel(int line, long time, long lineBit)
        {
            long bit = time / lineBit;
            return bit >= LineCharacterBits ? 1 : (line >> (int)bit) & 1;
        }

        /// <summary>
        /// Tells which read register a number names on this channel.
        /// </summary>
        /// <remarks>
        /// The Z8530 has no RR4 to RR7, RR9, RR11 and RR14. The numbers reach other registers: 4 to 7 the same as 0 to 3,
        /// and 9, 11 and 14 the same as 13, 15 and 10. On the CMOS chip bit 2 of WR15 turns on the SDLC frame FIFO, and
        /// with it those numbers have registers of their own; see <see cref="PeekReadRegister"/>.
        /// </remarks>
        /// <param name="channel">
        /// The channel, for its WR15.
        /// </param>
        /// <param name="number">
        /// The number in the register pointer, 0 to 15.
        /// </param>
        /// <returns>
        /// The number of the register that answers.
        /// </returns>
        private static int ReadRegisterNumber(Z8530Channel channel, int number)
        {
            if ((channel.ExternalEnable & Z8530ExternalEnableBits.SdlcFifoEnable) != 0)
            {
                return number;
            }
            switch (number)
            {
                case 4:
                case 5:
                case 6:
                case 7:
                    return number - 4;
                case 9:
                    return (int)Z8530Register.RR13TimeConstantHigh;
                case 11:
                    return (int)Z8530Register.RR15ExternalEnable;
                case 14:
                    return (int)Z8530Register.RR10MiscStatus;
                default:
                    return number;
            }
        }

        private Z8530Channel Select(bool channelA)
        {
            return channelA ? _channelA : _channelB;
        }

        private Z8530Channel ChannelAt(uint address)
        {
            return Select(((address >> _channelPin) & 1) != 0);
        }

        private bool IsData(uint address)
        {
            return ((address >> _dataPin) & 1) != 0;
        }

        private void SetPin(Z8530Channel channel, Z8530StatusBits pin, bool level)
        {
            _wake?.Invoke();
            channel.SetPin(pin, level);
            UpdateInterruptOutput();
        }

        /// <summary>
        /// Gives the value of a read register and changes nothing.
        /// </summary>
        /// <param name="channel">
        /// The channel.
        /// </param>
        /// <param name="number">
        /// The register, as <see cref="ReadRegisterNumber"/> gave it.
        /// </param>
        /// <returns>
        /// The value.
        /// </returns>
        private byte PeekReadRegister(Z8530Channel channel, int number)
        {
            switch ((Z8530Register)number)
            {
                case Z8530Register.RR0Status:
                    return (byte)channel.Status;

                case Z8530Register.RR1SpecialReceive:
                    return (byte)channel.SpecialReceive;

                case Z8530Register.RR2Vector:
                    return channel == _channelA ? _interruptVector : VectorWithStatus();

                case Z8530Register.RR3Pending:
                    // "This register exists only in Channel A. If this register is accessed in Channel B, all 0s are
                    // returned" (page 7-21).
                    return channel == _channelA ? (byte)_interruptPending : (byte)0;

                case Z8530Register.RR8ReceiveData:
                    return channel.PeekReceived();

                case Z8530Register.RR10MiscStatus:
                    // On Loop, Loop Sending and the two missing-clock bits. They are 0 in every mode but the SDLC loop and
                    // the phase-locked loop (pages 7-21 and 7-22), which are not modelled.
                    return 0;

                case Z8530Register.RR12TimeConstantLow:
                case Z8530Register.RR13TimeConstantHigh:
                case Z8530Register.RR15ExternalEnable:
                    // These give back what was written to the write register of the same number (page 7-22).
                    return channel.Written(number);

                default:
                    // The numbers that have registers of their own with the SDLC frame FIFO on: 9 shows WR3, 11 WR10,
                    // 14 WR7, and 4 to 7 the write registers of the same number.
                    int shown = number == 9 ? 3 : number == 11 ? 10 : number == 14 ? 7 : number;
                    return channel.Written(shown);
            }
        }

        // What was last written to a write register. WR0 is a command and WR8 the transmit buffer: nothing of them is kept,
        // and Z8530Register does not list them. WR2 and WR9 are one register for both channels.
        private byte PeekWriteRegister(Z8530Channel channel, int number)
        {
            switch (number)
            {
                case 2:
                    return _interruptVector;
                case 9:
                    return (byte)_masterInterruptControl;
                default:
                    return channel.Written(number);
            }
        }

        /// <summary>
        /// Takes the next received byte for the program.
        /// </summary>
        /// <param name="channel">
        /// The channel read from.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        private byte ReadReceivedByte(Z8530Channel channel)
        {
            byte value = channel.TakeReceived();
            if (channel.ReceivedCount == 0)
            {
                // The last byte has been read, so the cause of the receive interrupt is gone.
                _interruptPending &= ~channel.ReceivePending;
                UpdateInterruptOutput();
            }
            if (channel == _channelA)
            {
                OnChannelAReceiveRoom?.Invoke();
            }
            return value;
        }

        /// <summary>
        /// Gives the interrupt vector with the status of the chip in it, as RR2 of channel B shows it.
        /// </summary>
        /// <remarks>
        /// The status is that of the interrupt with the highest priority that is pending now. The order is channel A
        /// before channel B, and in a channel receive, transmit, External/Status (table 4-1, page 4-2). Reading it
        /// clears nothing, and it is there whatever the VIS bit of WR9 says (sections 4.2 and 7.2.3).
        /// With nothing pending the status is 011, the code of a special receive condition on channel B. Programs
        /// depend on that: with two SCCs on one interrupt level, SunOS takes this code to mean "not this chip" and
        /// looks at the other one. A code of 000 would be read as "channel B transmit buffer empty" and be served over
        /// and over.
        /// </remarks>
        /// <returns>
        /// The vector with the three status bits put in.
        /// </returns>
        private byte VectorWithStatus()
        {
            // Table 4-2, page 4-3, in the order of the priority.
            int status =
                (_interruptPending & Z8530PendingBits.ChannelAReceive) != 0 ? 0b110 :
                (_interruptPending & Z8530PendingBits.ChannelATransmit) != 0 ? 0b100 :
                (_interruptPending & Z8530PendingBits.ChannelAExternalStatus) != 0 ? 0b101 :
                (_interruptPending & Z8530PendingBits.ChannelBReceive) != 0 ? 0b010 :
                (_interruptPending & Z8530PendingBits.ChannelBTransmit) != 0 ? 0b000 :
                (_interruptPending & Z8530PendingBits.ChannelBExternalStatus) != 0 ? 0b001 :
                0b011;

            if ((_masterInterruptControl & Z8530MasterBits.StatusHigh) == 0)
            {
                // Status Low: the code stands in V3 V2 V1.
                return (byte)((_interruptVector & ~0x0E) | (status << 1));
            }

            // Status High: the code stands in V4 V5 V6, so its first bit is the lowest of the three. The manual gives the
            // same for nothing pending: "V3, V2, V1 = 011, or V6, V5, V4 = 110" (section 7.2.3).
            int turned = (status >> 2) | (status & 0b010) | ((status & 1) << 2);
            return (byte)((_interruptVector & ~0x70) | (turned << 4));
        }

        /// <summary>
        /// Carries out a write to a control register.
        /// </summary>
        /// <param name="channel">
        /// The channel written to.
        /// </param>
        /// <param name="number">
        /// The register, 0 to 15.
        /// </param>
        /// <param name="value">
        /// The byte written.
        /// </param>
        /// <returns>
        /// <c>true</c> when the write emptied the receive queue of channel A.
        /// </returns>
        private bool WriteRegister(Z8530Channel channel, int number, byte value)
        {
            switch (number)
            {
                case 0:
                    Command(channel, value);
                    return false;

                case 2:
                    // One vector for the chip; it can be written through either channel (page 7-5).
                    _interruptVector = value;
                    return false;

                case 8:
                    Transmit(channel, value);
                    return false;

                case 9:
                    return WriteMasterInterruptControl((Z8530MasterBits)value);

                default:
                    channel.Write(number, value);
                    return false;
            }
        }

        /// <summary>
        /// Carries out the commands in a byte written to WR0 (section 7.1.1).
        /// </summary>
        /// <param name="channel">
        /// The channel written to.
        /// </param>
        /// <param name="value">
        /// Bits 2-0 the register for the next access, bits 5-3 a command, bits 7-6 a reset code.
        /// </param>
        private void Command(Z8530Channel channel, byte value)
        {
            _registerPointer = value & 0x07;
            switch ((value >> 3) & 0x07)
            {
                case 0b001:
                    // Point High: the register for the next access is one of WR8 to WR15 or RR8 to RR15.
                    _registerPointer += 8;
                    break;

                case 0b010:
                    // Reset External/Status Interrupts. A source that has changed again since makes its interrupt again.
                    _interruptPending &= ~channel.ExternalPending;
                    channel.ResetExternalStatus();
                    break;

                case 0b011:
                    channel.SendAbort();
                    break;

                case 0b100:
                    channel.EnableInterruptOnNextCharacter();
                    break;

                case 0b101:
                    // Reset Tx Interrupt Pending: no transmit interrupt until after the next byte written.
                    _interruptPending &= ~channel.TransmitPending;
                    break;

                case 0b110:
                    channel.ResetErrors();
                    break;

                default:
                    // 000 is the null command. 111, Reset Highest IUS, is for the interrupt-under-service bits, which are
                    // not modelled.
                    break;
            }

            // The reset codes 01 and 10 start the two CRC circuits again, which are not modelled.
            if ((value >> 6) == 0b11)
            {
                channel.ResetTransmitUnderrun();
            }
        }

        /// <summary>
        /// Carries out a write to WR9: the interrupt settings of the chip, and its reset commands (section 7.1.10).
        /// </summary>
        /// <param name="value">
        /// The byte written.
        /// </param>
        /// <returns>
        /// <c>true</c> when channel A was reset.
        /// </returns>
        private bool WriteMasterInterruptControl(Z8530MasterBits value)
        {
            const Z8530MasterBits KeptByHardwareReset =
                Z8530MasterBits.MasterInterruptEnable | Z8530MasterBits.StatusHigh | Z8530MasterBits.DisableLowerChain;

            switch ((byte)value >> 6)
            {
                case 0b01:
                    _masterInterruptControl = value & ~Z8530MasterBits.ResetCommand;
                    ResetChannel(_channelB);
                    return false;

                case 0b10:
                    _masterInterruptControl = value & ~Z8530MasterBits.ResetCommand;
                    ResetChannel(_channelA);
                    return true;

                case 0b11:
                    // Force Hardware Reset: as the reset pins, but these three "take the programmed values that
                    // accompany this command" (page 7-11).
                    ResetChip();
                    _masterInterruptControl = value & KeptByHardwareReset;
                    return true;

                default:
                    _masterInterruptControl = value;
                    return false;
            }
        }

        /// <summary>
        /// Puts one channel in its reset state and forgets its interrupts. The other channel, the vector and the master
        /// interrupt control stay.
        /// </summary>
        /// <param name="channel">
        /// The channel.
        /// </param>
        private void ResetChannel(Z8530Channel channel)
        {
            channel.Reset();
            _interruptPending &= ~(channel.ReceivePending | channel.TransmitPending | channel.ExternalPending);
        }

        /// <summary>
        /// Puts both channels and the registers they share in the reset state. The caller then lets /INT follow.
        /// </summary>
        private void ResetChip()
        {
            _registerPointer = 0;
            _interruptVector = 0;
            _masterInterruptControl = 0;
            ResetChannel(_channelA);
            ResetChannel(_channelB);
        }

        /// <summary>
        /// Sends a byte written to the transmit buffer of a channel.
        /// </summary>
        /// <param name="channel">
        /// The channel.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        private void Transmit(Z8530Channel channel, byte value)
        {
            if (channel == _channelA)
            {
                WriteDataCount_ChA++;
                WriteDataHistogram_ChA[value]++;
                OnChannelATransmit?.Invoke(value);
            }
            else
            {
                WriteDataCount_ChB++;
                OnChannelBTransmit?.Invoke(value);
            }

            // Local Loopback: what is sent goes to the receiver of the same channel as well as to the TxD pin (page 7-17).
            // It is a received character like any other and makes its interrupt on this write: the self-test of the
            // Macintosh IIci waits for it in a short loop.
            if ((channel.Generator & Z8530GeneratorBits.LocalLoopback) != 0)
            {
                channel.Receive(value);
                SetReceivePending(channel);
            }

            // The buffer is empty again at once, and its going from full to empty is the cause of the transmit interrupt
            // (page 4-2).
            if ((channel.InterruptMode & Z8530InterruptModeBits.TxInterruptEnable) != 0)
            {
                _interruptPending |= channel.TransmitPending;
            }
        }

        /// <summary>
        /// Sets the receive interrupt of a channel pending, when its receive interrupts are on.
        /// </summary>
        /// <param name="channel">
        /// The channel a character has come in on.
        /// </param>
        private void SetReceivePending(Z8530Channel channel)
        {
            if (channel.TakeReceiveInterrupt())
            {
                _interruptPending |= channel.ReceivePending;
            }
        }

        /// <summary>
        /// Lets the /INT output follow the pending bits and the master interrupt enable.
        /// </summary>
        /// <remarks>
        /// A change of an External/Status source becomes a pending bit here. /INT is active while any pending bit is set
        /// and the master interrupt enable of WR9 is on (section 4.2).
        /// </remarks>
        private void UpdateInterruptOutput()
        {
            if (_channelA.TakeExternalChange())
            {
                _interruptPending |= _channelA.ExternalPending;
            }
            if (_channelB.TakeExternalChange())
            {
                _interruptPending |= _channelB.ExternalPending;
            }

            bool asserted = _interruptPending != 0
                && (_masterInterruptControl & Z8530MasterBits.MasterInterruptEnable) != 0;
            if (asserted == _interruptAsserted)
            {
                if (asserted)
                {
                    DiagCheckIrqAlreadyAssertedCount++;
                }
                return;
            }

            if (asserted)
            {
                CountInterruptSources();
            }
            else
            {
                IrqFallTotalCount++;
            }
            _interruptAsserted = asserted;
            OnInterruptChanged?.Invoke(asserted);
        }

        // Counts the sources that are pending as /INT goes active, in the order of IrqRiseSourceCounts.
        private void CountInterruptSources()
        {
            IrqRiseTotalCount++;
            for (int i = 0; i < 2; i++)
            {
                Z8530Channel channel = Select(i == 0);
                IrqRiseSourceCounts[i * 3] += (_interruptPending & channel.ReceivePending) != 0 ? 1 : 0;
                IrqRiseSourceCounts[(i * 3) + 1] += (_interruptPending & channel.TransmitPending) != 0 ? 1 : 0;
                IrqRiseSourceCounts[(i * 3) + 2] += (_interruptPending & channel.ExternalPending) != 0 ? 1 : 0;
            }
        }

        /// <summary>
        /// One SCC clock: both baud rate generators count, then the receive check.
        /// </summary>
        private void AdvanceOneClock()
        {
            // The generators count whether or not /INT is active: a program that serves one zero count depends on the
            // next one coming in time.
            CountGenerator(_channelA);
            CountGenerator(_channelB);

            if (_interruptAsserted || ++_receiveCheckClocks < ReceiveCheckPeriod)
            {
                return;
            }
            _receiveCheckClocks = 0;
            CheckReceived(_channelA);
            CheckReceived(_channelB);
            if (_interruptPending != 0)
            {
                UpdateInterruptOutput();
            }
        }

        private void CountGenerator(Z8530Channel channel)
        {
            if (channel.CountOneClock())
            {
                _interruptPending |= channel.ExternalPending;
                UpdateInterruptOutput();
            }
        }

        // The receive check finds the bytes that came in while the receive interrupts of a channel were off and that wait
        // in its queue when they are switched on.
        private void CheckReceived(Z8530Channel channel)
        {
            if (channel.ReceivedCount == 0)
            {
                _interruptPending &= ~channel.ReceivePending;
            }
            else if (channel.ReceiveInterruptWanted)
            {
                SetReceivePending(channel);
            }
        }

        /// <summary>
        /// Counts the clocks up to and including the next one that does work.
        /// </summary>
        /// <returns>
        /// One or more, or <see cref="long.MaxValue"/> when no clock has work.
        /// </returns>
        private long ClocksToNextEvent()
        {
            long next = Math.Min(_channelA.ClocksToZeroCount, _channelB.ClocksToZeroCount);

            // The receive check counts only while /INT is not active. With both receive queues empty and nothing pending it
            // only puts its counter back to 0, so it is not work, and SkipClocks counts it round.
            if (!_interruptAsserted && !ReceiveCheckIsIdle())
            {
                next = Math.Min(next, ReceiveCheckPeriod - _receiveCheckClocks);
            }
            return next;
        }

        /// <summary>
        /// Tells whether the receive check would change nothing.
        /// </summary>
        /// <returns>
        /// <c>true</c> when both receive queues are empty and no interrupt source is pending.
        /// </returns>
        private bool ReceiveCheckIsIdle()
        {
            return _channelA.ReceivedCount == 0 && _channelB.ReceivedCount == 0 && _interruptPending == 0;
        }

        /// <summary>
        /// Moves both counters on by clocks on which neither of them reaches its event.
        /// </summary>
        /// <param name="clocks">
        /// Clocks to count, fewer than <see cref="ClocksToNextEvent"/> answers.
        /// </param>
        private void SkipClocks(long clocks)
        {
            if (clocks <= 0)
            {
                return;
            }
            _channelA.CountClocks((int)clocks);
            _channelB.CountClocks((int)clocks);
            if (!_interruptAsserted)
            {
                // An idle receive check in the span only puts the counter back to 0.
                _receiveCheckClocks = (int)((_receiveCheckClocks + clocks) % ReceiveCheckPeriod);
            }
        }
    }
}
