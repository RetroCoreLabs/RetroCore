//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported from umac, src/scc.c:
//   https://github.com/evansm7/umac
//   Copyright 2024 Matt Evans, MIT licence
// Ported in part, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/z80scc.cpp
//   license:BSD-3-Clause, copyright-holders:Joakim Larsson Edstrom
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;
using RetroCore.Common;

namespace RetroCore.Chips.Zilog.SCC.Z8530
{
    /*

	                                       _________________________
                         /      <--> D7 --|                         |-- TxDA --->      \ Serial        \
                         |      <--> D6 --|                         |-- RxDA <---      / Data	        |
                         |      <--> D5 --|                         |-- /TRxCA <-->    \ Channel        |
                         |      <--> D4 --|                         |-- /RTxCA <---    / Clocks         |
        DATA BUS         |      <--> D3 --|                         |-- /SYNCA <-->    \                | CHANNEL A
                         |      <--> D2 --|                         |-- /W/REQA --->    | Channel       |
                         |      <--> D1 --|                         |-- /DTR/REQA --->  | controls      |
                         \      <--> D0 --|                         |-- /RTSA --->      | for modem,    |
        BUS TIMING       /      --> /RD --|                         |-- /CTSA <---      | DMA and other |
        AND RESET        \      --> /WR --|                         |-- /DCDA <---     /               /
                         /      --> A/B --|                         |-- TxDB  --->     \ Serial        \
        CONTROL          |      --> /CE --|                         |-- /RxDB <---     / Data			|
                         \      --> D/C --|                         |-- /TRxCB <-->    \ Channel        |
                         /      <-- INT --|                         |-- /RTxCB <---    / Clocks         |
        INTERRUPT        |  --> /INTACK --|                         |-- /SYNCB <-->    \                | CHANNEL B
                         |      --> IEI --|                         |-- /W/REQB   --->  | Channel       |
                         \      <-- IEO --|                         |-- /DTR/REQB --->  | controls      |
			                              |                         |-- /RTSB     --->  | for modem,    |
                                          |                         |-- /CTSB <---      | for modem,    |
                                          |                         |-- /DCDB <---     / DMA and other  /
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



	Product specification
		https://www.zilog.com/docs/serial/ps0117.pdf

	Other doc:
		https://www.versalogic.com/wp-content/themes/vsl-new/assets/pdf/manuals/M7312-4.pdf

	Wikipedia
		https://en.wikipedia.org/wiki/Zilog_SCC

	Ported from:
		https://github.com/evansm7/umac/blob/main/src/scc.c

	Reference
		Mame: https://github.com/mamedev/mame/blob/master/src/devices/machine/z80scc.cpp




	 */

    /// <summary>
    /// Raised when the Z8530 SCC interrupt output (/INT pin) changes state.
    /// True = asserted (an interrupt is pending and the master interrupt enable is set),
    /// false = released. The host wires this to the CPU interrupt input.
    /// </summary>
    /// <param name="asserted">New state of the /INT pin (logical, not electrical).</param>
    public delegate void Z8530InterruptChanged(bool asserted);

    /// <summary>
    /// Raised when the SCC transmits a byte on a channel's TxD pin. The host
    /// wires this to whatever consumes the channel (terminal, modem, mouse, etc.).
    /// </summary>
    /// <param name="data">Byte the guest wrote to the transmit register.</param>
    public delegate void Z8530ByteTransmitted(byte data);

    /// <summary>
    /// Raised when a channel's receive queue has room again.
    /// </summary>
    public delegate void Z8530ReceiveRoom();

    /// <summary>
    /// Z8530 Serial Communications Controller (SCC) — dual-channel async/SDLC UART.
    /// </summary>
    /// <remarks>
    /// The chip exposes two independent serial channels (A and B) sharing one set of
    /// shared registers (interrupt vector, master interrupt control). Each channel
    /// has its own full set of read/write registers, a 16-byte receive FIFO, and
    /// modem-control input pins (DCD, CTS).
    ///
    /// Address decoding on real hardware uses two address pins, A/B (channel select)
    /// and D/Č (data vs. control). Different host systems wire these to different
    /// CPU address bits — for example the Macintosh 128/512/Plus skips A0 and uses
    /// A1/A2, and the Sun-2 uses A2/A1. The constructor takes the index of these
    /// two address bits so the chip handles the decoding itself.
    /// </remarks>
    // NOTE on chip browser metadata (retrocore-chip-cli-decoration):
    // The Z8530 uses INDIRECT register access — the bus only exposes 4 ports
    // (channel A/B × data/control), and a control-port access targets whichever
    // internal register WR0's "register pointer" currently selects (16 logical
    // Read/Write registers per channel). The pin positions of A/B and D/Č are
    // wired differently per host (Sun-2 A2/A1, Sun-4m A1/A2, Mac A1/A2 skipping
    // A0, ...) so there is NO fixed bus-offset → register mapping that the flat
    // [ChipRegisterMap] could describe — hence [ChipIndirectRegisterMap] plus
    // the IIndirectRegisterFile capability below, which the Cli `chip.ireg`
    // command uses to read any RRn on either channel without disturbing the
    // live register pointer. (The plain `chip.read SCC <offset>` still returns
    // whatever register the guest last pointed to.)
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
        Registers regs;

        // The scheduler's call that brings this chip up to the present before a register
        // access, a received byte or a pin change, while it sleeps. Null when the chip is
        // ticked by hand.
        private DeviceWake? _wake;

        /// <summary>
        /// Raised when the SCC interrupt output changes state. The host wires this
        /// to the CPU interrupt input (e.g. an MC68K IRQ level).
        /// </summary>
        public event Z8530InterruptChanged? OnInterruptChanged;

        /// <summary>
        /// Raised when channel A transmits a byte on its TxD pin.
        /// </summary>
        public event Z8530ByteTransmitted? OnChannelATransmit;

        /// <summary>
        /// Raised when channel B transmits a byte on its TxD pin.
        /// </summary>
        public event Z8530ByteTransmitted? OnChannelBTransmit;

        /// <summary>
        /// Raised when channel A's receive queue has room again: the machine has read a byte from it,
        /// or has reset the channel.
        /// </summary>
        /// <remarks>
        /// For a device whose byte <see cref="TryQueueReceiveData"/> refused, to send it now.
        /// </remarks>
        public event Z8530ReceiveRoom? OnChannelAReceiveRoom;

        /// <summary>
        /// Optional register-access trace event. Fired from <see cref="ReadByte"/>
        /// and <see cref="WriteByte"/>, never from <see cref="PeekByte"/>. Lets a
        /// host or test hook every CPU-side bus access for diagnostics (RX-path
        /// inspection during a kernel hang at multi-user login). Off by default
        /// — null delegate is a single branch-predicted compare. The address is
        /// the full bus address (not an offset), preserving channel/data-vs-
        /// control decoding the test may want to interpret.
        /// </summary>
        public delegate void Z8530RegisterAccess(uint address, byte value, bool isWrite);

        /// <summary>
        /// Register-access trace event. See <see cref="Z8530RegisterAccess"/>.
        /// </summary>
        public event Z8530RegisterAccess? OnRegisterAccess;

        // ── Task #26 diagnostic counters for the IRQ-storm investigation ──
        // The new port was observed firing 84× more chip-side OnInterruptChanged
        // events per RX byte than legacy. These counters record which RR3 bit
        // was the apparent cause of each IRQ rise so we can fix the source.
        /// <summary>Per-source IRQ rise counts. Indices: 0=ChA_Rx, 1=ChA_Tx, 2=ChA_Ext, 3=ChB_Rx, 4=ChB_Tx, 5=ChB_Ext.</summary>
        public readonly long[] IrqRiseSourceCounts = new long[6];
        /// <summary>Total IRQ rise transitions (CurrentIRQStatus false -> true).</summary>
        public long IrqRiseTotalCount;
        /// <summary>Total IRQ fall transitions (CurrentIRQStatus true -> false).</summary>
        public long IrqFallTotalCount;

        #region External input signals on pin DCD and CTS
        /// <summary>
        /// Channel A DCD input PIN
        /// </summary>
        public bool DCD_A { get { return regs.ChannelA.DCD; } set { _wake?.Invoke(); regs.ChannelA.DCD = value; CheckIrq(); } }

        /// <summary>
        /// Channel B DCD input PIN
        /// </summary>
        public bool DCD_B { get { return regs.ChannelB.DCD; } set { _wake?.Invoke(); regs.ChannelB.DCD = value; CheckIrq(); } }

        /// <summary>
        /// Channel A CTS input PIN
        /// </summary>
        public bool CTS_A { get { return regs.ChannelA.CTS; } set { _wake?.Invoke(); regs.ChannelA.CTS = value; CheckIrq(); } }

        /// <summary>
        /// Channel B CTS input PIN
        /// </summary>
        public bool CTS_B { get { return regs.ChannelB.CTS; } set { _wake?.Invoke(); regs.ChannelB.CTS = value; CheckIrq(); } }
        #endregion External input signals on pin DCD and CTS

        private uint _startAddress;
        private uint _endAddress;
        private ushort _memoryType;

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _endAddress;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// Construct a new Z8530 SCC. Address-bus decoding is configurable: the
        /// channel-select pin and data/command pin are typically wired to A0/A1
        /// but real systems often use other pairs (e.g. A1/A2 on Mac, A2/A1 on Sun-2).
        ///
        /// The owning machine attaches the chip to its address space via
        /// <c>bus.AttachMemoryDevice(chip, start, end)</c>; this constructor does
        /// not own an address range.
        /// </summary>
        /// <param name="name">Diagnostic name shown in logs / UI.</param>
        /// <param name="channelPin">Index of the address bit selecting channel A vs B (default 0 = A0).</param>
        /// <param name="dataCommandPin">Index of the address bit selecting Data vs Control (default 1 = A1).</param>
        public Z8530SCC(string name = "Z8530SCC", byte channelPin = 0, byte dataCommandPin = 1)
        {
            Name = name;
            regs = new Registers();
            regs.ChannelPin = channelPin;
            regs.DataCommandPin = dataCommandPin;
        }


        // ── IMemoryDevice (configures the address window the bus maps this chip into) ─

        /// <summary>
        /// Configure the address window owned by this chip on the system bus.
        /// Called by the host machine when attaching the chip; the chip otherwise
        /// reports an empty range.
        /// </summary>
        /// <param name="startAddress">First address (inclusive).</param>
        /// <param name="endAddress">Last address (inclusive).</param>
        public void SetAddressRange(uint startAddress, uint endAddress)
        {
            _startAddress = startAddress;
            _endAddress = endAddress;
            OnAddressesChanged();
        }


        // To save some performance, don't check every CPU tick
        int checkFifoTicks = 0;
        int MAX_TICKS_WAIT_FIFO_CHECK = 1000;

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

        /// <summary>
        /// One SCC clock: both baud-rate generators count, then the receive check.
        /// </summary>
        private void AdvanceOneClock()
        {
            // Advance the baud-rate generators FIRST, BEFORE the RX-poll early-out below.
            // The BRG must keep counting even while an IRQ is already asserted — the IIci POST
            // services each zero-count interrupt and relies on the generator producing the next
            // one on schedule. Gating the BRG behind `CurrentIRQStatus == false` would stall the
            // cadence exactly when the guest is in its ISR (per the MAME z80scc BRG model).
            TickBrg(regs.ChannelA, ChannelSelector.ChannelA);
            TickBrg(regs.ChannelB, ChannelSelector.ChannelB);

            // If we don't have active IRQ's, lets check if we have received some data in our FIFO's
            if (regs.CurrentIRQStatus == false)
            {
                checkFifoTicks++;
                if (checkFifoTicks > MAX_TICKS_WAIT_FIFO_CHECK)
                {
                    checkFifoTicks = 0;

                    // Channel A RX: set pending if FIFO has data AND either
                    // WR1 enables RX interrupts OR WR0 cmd 4 (Enable Int on
                    // Next RX char) armed a one-shot. The one-shot clears
                    // after firing so the next chars don't keep latching it.
                    bool aRxEnabled = (regs.ChannelA.WriteRegister1 & WR1Flags.MASK_INTERRUPT_RX) != WR1Flags.FUNC_RX_INT_DISABLE;
                    if (regs.ChannelA.receiveQueue.Count > 0 && (aRxEnabled || regs.ChannelA.RxIntOnNextChar))
                    {
                        regs.InterruptPending |= RR3Flags.ChannelA_Rx;
                        regs.ChannelA.RxIntOnNextChar = false;
                    }
                    else if (regs.ChannelA.receiveQueue.Count == 0)
                    {
                        regs.InterruptPending &= ~RR3Flags.ChannelA_Rx;
                    }

                    // Channel B RX: same.
                    bool bRxEnabled = (regs.ChannelB.WriteRegister1 & WR1Flags.MASK_INTERRUPT_RX) != WR1Flags.FUNC_RX_INT_DISABLE;
                    if (regs.ChannelB.receiveQueue.Count > 0 && (bRxEnabled || regs.ChannelB.RxIntOnNextChar))
                    {
                        regs.InterruptPending |= RR3Flags.ChannelB_Rx;
                        regs.ChannelB.RxIntOnNextChar = false;
                    }
                    else if (regs.ChannelB.receiveQueue.Count == 0)
                    {
                        regs.InterruptPending &= ~RR3Flags.ChannelB_Rx;
                    }


                    if (regs.InterruptPending != RR3Flags.NONE)
                        CheckIrq();
                }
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
            long next = long.MaxValue;
            if (regs.ChannelA.BrgRunning)
            {
                next = Math.Max(regs.ChannelA.BrgCounter, 1);
            }
            if (regs.ChannelB.BrgRunning)
            {
                next = Math.Min(next, Math.Max(regs.ChannelB.BrgCounter, 1));
            }
            // The receive check counts only while /INT is not asserted. With both receive
            // queues empty and nothing pending it only puts its counter back to 0, so it is
            // not work, and SkipClocks counts it round.
            if (!regs.CurrentIRQStatus && !ReceiveCheckIsIdle())
            {
                next = Math.Min(next, Math.Max(MAX_TICKS_WAIT_FIFO_CHECK + 1 - checkFifoTicks, 1));
            }
            return next;
        }

        /// <summary>
        /// Tells whether the receive check would change nothing.
        /// </summary>
        /// <returns>
        /// True when both receive queues are empty and no interrupt source is pending.
        /// </returns>
        private bool ReceiveCheckIsIdle()
        {
            return regs.ChannelA.receiveQueue.Count == 0
                && regs.ChannelB.receiveQueue.Count == 0
                && regs.InterruptPending == RR3Flags.NONE;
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
            if (regs.ChannelA.BrgRunning)
            {
                regs.ChannelA.BrgCounter -= (int)clocks;
            }
            if (regs.ChannelB.BrgRunning)
            {
                regs.ChannelB.BrgCounter -= (int)clocks;
            }
            if (!regs.CurrentIRQStatus)
            {
                // The counter runs 0..1000 and the clock that would take it to 1001 puts
                // it back to 0, so it moves on modulo 1001; an idle check in the span only
                // does that reset.
                checkFifoTicks = (int)((checkFifoTicks + clocks) % (MAX_TICKS_WAIT_FIFO_CHECK + 1));
            }
        }

        /// <summary>
        /// Queue data to be received by the SCC from external device
        /// (From Terminal, Keyboard, mouse,++)
        /// </summary>
        /// <remarks>
        /// The byte raises the receive interrupt the moment it is in the FIFO, when receive
        /// interrupts are enabled, the same as <see cref="TryQueueReceiveData"/>. It used to wait
        /// for the FIFO poll in <see cref="Tick"/>, which looks only every thousand ticks; at the
        /// chip's own clock that was longer than a CPU waits for a byte (2026-11-03).
        /// </remarks>
        /// <param name="channelA">True to push into channel A's RX FIFO; false for channel B.</param>
        /// <param name="data">Byte to enqueue.</param>
        public void QueueReceiveData(bool channelA, byte data)
        {
            TryQueueReceiveData(channelA, data);
        }

        /// <summary>
        /// Queue data into the receive FIFO of the requested channel,
        /// honestly returning <c>false</c> when the FIFO is full. Equivalent
        /// to <see cref="QueueReceiveData(bool, byte)"/> but exposes the
        /// back-pressure signal the underlying channel already produces —
        /// callers that need accurate flow-control feedback (queue
        /// renderers, network bridges, terminal adapters) rely on this
        /// rather than the void variant.
        /// </summary>
        /// <param name="channelA">True for channel A's RX FIFO; false for channel B.</param>
        /// <param name="data">Byte to enqueue.</param>
        /// <returns><c>true</c> when the byte was accepted, <c>false</c> when the FIFO was full and the byte was dropped.</returns>
        public bool TryQueueReceiveData(bool channelA, byte data)
        {
            _wake?.Invoke();
            Channel activeChannel = channelA ? regs.ChannelA : regs.ChannelB;
            bool inserted = activeChannel.InsertDataInFIFO(data);
            if (inserted)
            {
                // Eager IRQ raise. InsertDataInFIFO sets RR0.RxCharAvail,
                // but until this call only the periodic Tick() poll would
                // fire OnInterruptChanged -- and only when CurrentIRQStatus
                // was false. That meant a host that queued bytes faster than
                // the guest ack'd them stalled silently (e.g. SunOS 4.1.1
                // keyboard input at `login:` -- byte landed in FIFO but no
                // IRQ ever re-fired). Mirroring the same per-channel
                // RX-INT-enable checks the Tick poll uses here so we raise
                // the IRQ on the SAME instruction the byte arrived.
                RaiseRxInterruptIfEnabled(channelA ? ChannelSelector.ChannelA : ChannelSelector.ChannelB);
            }
            return inserted;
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
        /// null character in the receive FIFO (Zilog SCC Technical Manual, September 1986, pages
        /// 4-6 and 5-1).
        /// </remarks>
        public void SetReceiveBreak(bool channelA, bool active)
        {
            _wake?.Invoke();
            ChannelSelector cs = channelA ? ChannelSelector.ChannelA : ChannelSelector.ChannelB;
            Channel channel = channelA ? regs.ChannelA : regs.ChannelB;
            if (!channel.SetBreak(active))
            {
                return;
            }
            CheckIrq();
            if (!active)
            {
                RaiseRxInterruptIfEnabled(cs);
            }
        }

        // The clock on the PCLK pin of the Sun boards: there SunOS gets 1200 bits per second with 0x7E.
        private const int PclkHz = 4_915_200;

        // One start bit, eight data bits and one stop bit.
        private const int LineCharacterBits = 10;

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
        /// bit, and waits half a bit more after a framing error (Zilog SCC Technical Manual,
        /// September 1986, section 5.1.1 and RR1 bit 6).
        /// The character goes in as it is, as <see cref="QueueReceiveData"/> does, when the receiver
        /// is not set up for eight bits without parity from its own baud rate generator on PCLK:
        /// its speed is not known then. A character with a framing error that is not a break goes in
        /// without its error bit, because the receive FIFO here holds no error bits.
        /// </remarks>
        public void ReceiveCharacter(bool channelA, byte data, int bitsPerSecond)
        {
            int receiver = (channelA ? regs.ChannelA : regs.ChannelB).ReceiverBitsPerSecond(PclkHz);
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

        // The level of the line at a time; after the character it rests at 1.
        private static int LineLevel(int line, long time, long lineBit)
        {
            long bit = time / lineBit;
            return bit >= LineCharacterBits ? 1 : (line >> (int)bit) & 1;
        }

        /// <summary>
        /// Re-arms a channel's baud-rate generator after a WR12/WR13/WR14/WR15 write or a reset.
        /// </summary>
        /// <remarks>
        /// The BRG runs (and can raise the zero-count External/Status interrupt) only when BOTH
        /// WR14 baud-rate-generator-enable (bit 0) AND WR15 Zero-Count interrupt-enable (bit 1)
        /// are set — mirroring MAME's <c>update_baudtimer</c> arming gate (z80scc.cpp). When the
        /// generator is disabled the counter is cleared. The counter is (re)loaded from the
        /// WR13:WR12 time constant only when it is currently idle, so re-touching WR12/WR13
        /// mid-run does not perturb an in-flight count.
        /// </remarks>
        /// <param name="ch">The channel whose baud-rate generator to re-arm.</param>
        private void UpdateBaudTimer(Channel ch)
        {
            bool brgEnabled = (ch.WriteRegister14 & WR14Flags.BRGEnable) != 0;
            bool zcEnabled = (ch.InterruptEnable & R15Flags.ZeroCount_IE) != 0;
            if (brgEnabled && zcEnabled)
            {
                ch.BrgRunning = true;
                if (ch.BrgCounter <= 0)
                {
                    ch.BrgCounter = ch.BrgReload();
                }
            }
            else
            {
                ch.BrgRunning = false;
                ch.BrgCounter = 0;
            }
        }

        /// <summary>
        /// Advances a channel's baud-rate generator by one tick and raises the zero-count
        /// External/Status interrupt on underflow.
        /// </summary>
        /// <remarks>
        /// On underflow the counter reloads (period = WR13:WR12 + 2) and RR0 bit 1 (Zero Count)
        /// is set per the Z8530 datasheet. The External/Status interrupt is raised only when the
        /// WR1 Ext-int-enable (bit 0) and WR15 Zero-Count-IE (bit 1) group enables are set;
        /// <see cref="CheckIrq"/> then applies the WR9 master-interrupt-enable gate. One decrement
        /// per call models one CPU instruction, so the inter-interrupt spacing in instructions
        /// equals the programmed reload.
        /// </remarks>
        /// <param name="ch">The channel whose baud-rate generator to advance.</param>
        /// <param name="cs">Selects which channel's RR3 External pending bit to set.</param>
        private void TickBrg(Channel ch, ChannelSelector cs)
        {
            if (!ch.BrgRunning)
            {
                return;
            }
            if (--ch.BrgCounter > 0)
            {
                return;
            }

            // Underflow: reload for the next period and pulse the RR0 Zero-Count status bit.
            ch.BrgCounter = ch.BrgReload();
            ch.ReadRegister0 |= RR0Flags.ZeroCount;

            // Group enables: WR1 Ext-int-enable + WR15 Zero-Count-IE must both be set. (MAME gates
            // brg_tick only on WR9 MIE, but the datasheet requires the WR1/WR15 group enables too;
            // the IIci POST sets both, so this is faithful and strictly correct.)
            bool extEnabled = (ch.WriteRegister1 & WR1Flags.ExtIntEnable) != 0;
            bool zcEnabled = (ch.InterruptEnable & R15Flags.ZeroCount_IE) != 0;
            if (!extEnabled || !zcEnabled)
            {
                return;
            }

            if (cs == ChannelSelector.ChannelA)
            {
                regs.InterruptPending |= RR3Flags.ChannelA_Ext;
            }
            else
            {
                regs.InterruptPending |= RR3Flags.ChannelB_Ext;
            }
            CheckIrq();
        }

        /// <summary>
        /// Raises the receive interrupt for <paramref name="cs"/> when that channel has RX
        /// interrupts enabled.
        /// </summary>
        /// <remarks>
        /// RX interrupts are enabled by WR1's Rx-int mode (on-all / on-first) or the WR0
        /// command-4 "Enable Int on Next Rx Char" one-shot. This sets the RR3 Rx
        /// interrupt-pending bit, clears the one-shot, and re-evaluates the /INT line (still
        /// gated by the WR9 master interrupt enable in <see cref="CheckIrq"/>).
        /// Shared by BOTH receive paths so a byte raises /INT on the exact access it arrives:
        ///  - the external-arrival path (<see cref="TryQueueReceiveData"/>) — host keyboard/terminal bytes.
        ///  - the WR14 local-loopback Tx path (<see cref="WriteData"/>) — a transmitted byte tied back to RxD, so it is a received character.
        /// Without the loopback path raising it eagerly, only the lazy <see cref="Tick"/> poll
        /// would assert /INT — too late for the Mac IIci POST's tight timeout loop, which then
        /// drops the boot into the SCC diagnostic monitor (first OUR-vs-MAME divergence at
        /// <c>ROM+0x44D6C</c>).
        /// </remarks>
        /// <param name="cs">
        /// The channel whose receive interrupt to raise.
        /// </param>
        private void RaiseRxInterruptIfEnabled(ChannelSelector cs)
        {
            Channel ch = cs == ChannelSelector.ChannelA ? regs.ChannelA : regs.ChannelB;
            bool rxIntEnabled = (ch.WriteRegister1 & WR1Flags.MASK_INTERRUPT_RX) != WR1Flags.FUNC_RX_INT_DISABLE
                                || ch.RxIntOnNextChar;
            if (!rxIntEnabled)
            {
                return;
            }

            if (cs == ChannelSelector.ChannelA)
            {
                regs.InterruptPending |= RR3Flags.ChannelA_Rx;
            }
            else
            {
                regs.InterruptPending |= RR3Flags.ChannelB_Rx;
            }
            ch.RxIntOnNextChar = false;
            CheckIrq();
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            _wake?.Invoke();
            byte value = ReadByteImpl(address, peek: false);
            OnRegisterAccess?.Invoke(address, value, isWrite: false);
            return value;
        }

        /// <summary>
        /// Debug-safe read used by the Cli <c>chip.read</c> browser. Returns
        /// the same byte <see cref="ReadByte"/> would return but skips every
        /// side effect: no FIFO advance, no RR0 status-bit latching, no RR2
        /// interrupt-pending clear, no register-pointer reset, no IRQ
        /// re-evaluation. Required because the SCC has heavily side-effecting
        /// reads and the chip browser must not disturb the running guest.
        /// </summary>
        public override byte PeekByte(uint address) => ReadByteImpl(address, peek: true);

        private byte ReadByteImpl(uint address, bool peek)
        {

            ChannelSelector cs = (ChannelSelector)((address >> regs.ChannelPin) & 0x1); // Value 1 = A, 0 = B
            DataControlSelector dcs = (DataControlSelector)((address >> (regs.DataCommandPin)) & 0x1); // Value 1=Data, 0=Control
            Channel activeChannel = (cs == ChannelSelector.ChannelA) ? regs.ChannelA : regs.ChannelB;

            byte value = 0;

            string verbose = "";

            bool SDLC_Enabled = activeChannel.InterruptEnable.HasFlag(R15Flags.SDLC_FIFO_ENABLE);

            if (dcs == DataControlSelector.Data)
            {

                if (peek)
                {
                    value = activeChannel.PeekDataFromFIFO();
                }
                else
                {
                    value = activeChannel.ReadDataFromFIFO();

                    // When FIFO empties after a read, clear the Rx interrupt pending flag
                    // and re-evaluate IRQ state so the interrupt line de-asserts.
                    if (activeChannel.receiveQueue.Count == 0)
                    {
                        if (cs == ChannelSelector.ChannelA)
                            regs.InterruptPending &= ~RR3Flags.ChannelA_Rx;
                        else
                            regs.InterruptPending &= ~RR3Flags.ChannelB_Rx;
                        CheckIrq();
                    }
                    if (cs == ChannelSelector.ChannelA)
                    {
                        OnChannelAReceiveRoom?.Invoke();
                    }
                }
#if DEBUG_DETAIL
				Logger.Log($"[{address:X8}] Data read [{cs}] 0x{value:X2}", Logger.LogLevel.Device);
#endif
            }
            else
            {

                ReadRegister reg = (ReadRegister)regs.RegisterPtr;

                if (!SDLC_Enabled)
                {
                    // Remap to mirror registers when SDLC is not used
                    switch (reg)
                    {
                        case ReadRegister.REG_RR4_WR4_OR_RR0:
                            reg = ReadRegister.RR0_STATUS;
                            break;
                        case ReadRegister.REG_RR5_WR5_OR_RR1:
                            reg = ReadRegister.RR1_SPEC_RCV_COND;
                            break;
                        case ReadRegister.REG_RR6_LSB_OR_RR2:
                            reg = ReadRegister.RR2_INTERRUPT_VECT;
                            break;
                        case ReadRegister.REG_RR7_MSB_OR_RR3:
                            reg = ReadRegister.RR3_INTERUPPT_PEND;
                            break;
                        case ReadRegister.REG_RR9_WR3_OR_RR13:
                            reg = ReadRegister.REG_RR13_HI_TIME_CONST;
                            break;
                        case ReadRegister.REG_RR11_WR10_OR_RR15:
                            reg = ReadRegister.RR15_EXTERNALSTATUS_IRQCONTROL;
                            break;
                        case ReadRegister.REG_RR14_WR7_OR_R10:
                            reg = ReadRegister.RR10_MISC_STATUS;
                            break;
                        default:
                            break;
                    }
                }

                switch (reg)
                {
                    case ReadRegister.RR0_STATUS:
                        if (!peek)
                        {
                            activeChannel.ReadRegister0 |= RR0Flags.TxBufferEmpty;
                            // Update RxCharAvail based on actual FIFO state.
                            // Only SET it if data is present — don't CLEAR it here.
                            // The bit is also set by "Reset Ext/Status" command (cmd 2)
                            // and cleared when data is read from the FIFO (ReadDataFromFIFO).
                            // The Mac IIci ROM port detection at 0x400009C0 expects this
                            // bit to stay set after Reset Ext/Status until explicitly read.
                            if (activeChannel.receiveQueue.Count > 0)
                            {
                                activeChannel.ReadRegister0 |= RR0Flags.RxCharAvail;
                            }
                        }

                        value = (byte)activeChannel.ReadRegister0;
                        verbose = activeChannel.ReadRegister0.ToString();
                        break;
                    case ReadRegister.RR1_SPEC_RCV_COND:
                        //activeChannel.ReadRegister1 |= RR1Flags.AllSent; // Always emulate that everything is sent
                        value = (byte)activeChannel.ReadRegister1;
                        verbose = activeChannel.ReadRegister1.ToString();
                        break;
                    case ReadRegister.RR2_INTERRUPT_VECT:
                        // RR2 on channel B clears the highest pending InterruptPending bit
                        // (vector-modification handshake). Skip on peek so the chip browser
                        // doesn't silently consume an interrupt.
                        value = peek
                            ? (byte)regs.InterruptVector
                            : (byte)ReadRegister2(cs, activeChannel);
                        break;

                    case ReadRegister.RR3_INTERUPPT_PEND:
                        // RR3: Interrupt Pending Register (A only, B is always 0)
                        if (cs == ChannelSelector.ChannelA)
                        {
                            value = (byte)regs.InterruptPending;
                            verbose = regs.InterruptPending.ToString();
                        }
                        ;
                        break;

                    case ReadRegister.REG_RR4_WR4_OR_RR0:
                        value = (byte)activeChannel.WriteRegister4;
                        break;
                    case ReadRegister.REG_RR5_WR5_OR_RR1:
                        value = (byte)activeChannel.WriteRegister5;
                        break;
                    case ReadRegister.REG_RR6_LSB_OR_RR2:
                        value = (byte)activeChannel.WriteRegister6;
                        break;
                    case ReadRegister.REG_RR7_MSB_OR_RR3:
                        value = (byte)activeChannel.WriteRegister7;
                        break;
                    case ReadRegister.RR8_RECEIVE_DATA:
                        value = peek ? activeChannel.PeekDataFromFIFO() : activeChannel.ReadDataFromFIFO();
                        if (!peek && cs == ChannelSelector.ChannelA)
                        {
                            OnChannelAReceiveRoom?.Invoke();
                        }
#if DEBUG_DETAIL
						Logger.Log($"[{address:X8}] Data read RR8 [{cs}] 0x{value:X2}  = '{(char)value}'", Logger.LogLevel.Device);
#endif
                        break;

                    case ReadRegister.REG_RR9_WR3_OR_RR13:
                        value = (byte)activeChannel.WriteRegister3;
                        break;
                    case ReadRegister.RR10_MISC_STATUS:
                        value = (byte)activeChannel.WriteRegister10;
                        break;
                    case ReadRegister.REG_RR11_WR10_OR_RR15:
                        value = (byte)activeChannel.WriteRegister10;
                        break;
                    case ReadRegister.REG_RR12_LO_TIME_CONST:
                        value = (byte)activeChannel.WriteRegister12;
                        break;
                    case ReadRegister.REG_RR13_HI_TIME_CONST:
                        value = (byte)activeChannel.WriteRegister13;
                        break;
                    case ReadRegister.REG_RR14_WR7_OR_R10:
                        value = (byte)activeChannel.WriteRegister7;
                        break;
                    case ReadRegister.RR15_EXTERNALSTATUS_IRQCONTROL:

                        // Clear zero bits ZERO MASK (always 0)
                        value = (byte)(activeChannel.InterruptEnable & R15Flags.ZERO_MASK);

                        verbose = activeChannel.InterruptEnable.ToString();
                        break;
                    default:
                        Logger.Log("Unknown register", Logger.LogLevel.Device);
                        break;

                }

#if DEBUG_DETAIL
				Logger.Log($"[{address:X8}] Read [{cs}] Register[{reg}] Value[{Numeric.Num2Str(value)}] [{verbose}]", Logger.LogLevel.Device);
#endif
            }

            // Reads always reset the pointer — but only on live reads;
            // a peek must not advance the chip's internal register-pointer state.
            if (!peek)
                regs.RegisterPtr = 0;
            return value;
        }

        /// <summary>
        /// Read a logical Read-Register (RR0..RR15) on the requested channel
        /// without any side effect — no FIFO advance, no IRQ-pending clear, no
        /// register-pointer change. Powers the Cli <c>chip.ireg</c> browser
        /// (see <see cref="IIndirectRegisterFile"/>). Mirrors the peek values of
        /// <see cref="ReadByteImpl"/> but is selected by explicit channel +
        /// register index instead of the live bus address / register pointer.
        /// </summary>
        /// <param name="channel">0 = channel A, 1 = channel B.</param>
        /// <param name="registerIndex">
        /// Logical register number 0..15 (see <see cref="ReadRegister"/>), or 16..31 for what was last written to
        /// WR0..WR15 (see <see cref="Z8530Register"/>).
        /// </param>
        /// <returns>The register's current value, side-effect free; 0 for out-of-range indices.</returns>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            if (channel >= 0 && channel <= 1 && registerIndex >= FirstWriteRegister && registerIndex < FirstWriteRegister + 16)
                return PeekWriteRegister(channel == 0 ? regs.ChannelA : regs.ChannelB, registerIndex - FirstWriteRegister);

            if (channel < 0 || channel > 1 || registerIndex < 0 || registerIndex > 15)
                return 0;

            ChannelSelector cs = channel == 0 ? ChannelSelector.ChannelA : ChannelSelector.ChannelB;
            Channel activeChannel = cs == ChannelSelector.ChannelA ? regs.ChannelA : regs.ChannelB;
            ReadRegister reg = (ReadRegister)registerIndex;

            // Apply the same RR4-RR14 → mirror remap as a live control read when
            // the SDLC FIFO is not enabled, so the browser sees the same registers.
            bool sdlcEnabled = activeChannel.InterruptEnable.HasFlag(R15Flags.SDLC_FIFO_ENABLE);
            if (!sdlcEnabled)
            {
                switch (reg)
                {
                    case ReadRegister.REG_RR4_WR4_OR_RR0: reg = ReadRegister.RR0_STATUS; break;
                    case ReadRegister.REG_RR5_WR5_OR_RR1: reg = ReadRegister.RR1_SPEC_RCV_COND; break;
                    case ReadRegister.REG_RR6_LSB_OR_RR2: reg = ReadRegister.RR2_INTERRUPT_VECT; break;
                    case ReadRegister.REG_RR7_MSB_OR_RR3: reg = ReadRegister.RR3_INTERUPPT_PEND; break;
                    case ReadRegister.REG_RR9_WR3_OR_RR13: reg = ReadRegister.REG_RR13_HI_TIME_CONST; break;
                    case ReadRegister.REG_RR11_WR10_OR_RR15: reg = ReadRegister.RR15_EXTERNALSTATUS_IRQCONTROL; break;
                    case ReadRegister.REG_RR14_WR7_OR_R10: reg = ReadRegister.RR10_MISC_STATUS; break;
                    default: break;
                }
            }

            switch (reg)
            {
                case ReadRegister.RR0_STATUS: return (byte)activeChannel.ReadRegister0;
                case ReadRegister.RR1_SPEC_RCV_COND: return (byte)activeChannel.ReadRegister1;
                case ReadRegister.RR2_INTERRUPT_VECT: return (byte)regs.InterruptVector;
                case ReadRegister.RR3_INTERUPPT_PEND:
                    return cs == ChannelSelector.ChannelA ? (byte)regs.InterruptPending : (byte)0;
                case ReadRegister.REG_RR4_WR4_OR_RR0: return (byte)activeChannel.WriteRegister4;
                case ReadRegister.REG_RR5_WR5_OR_RR1: return (byte)activeChannel.WriteRegister5;
                case ReadRegister.REG_RR6_LSB_OR_RR2: return (byte)activeChannel.WriteRegister6;
                case ReadRegister.REG_RR7_MSB_OR_RR3: return (byte)activeChannel.WriteRegister7;
                case ReadRegister.RR8_RECEIVE_DATA: return activeChannel.PeekDataFromFIFO();
                case ReadRegister.REG_RR9_WR3_OR_RR13: return (byte)activeChannel.WriteRegister3;
                case ReadRegister.RR10_MISC_STATUS: return (byte)activeChannel.WriteRegister10;
                case ReadRegister.REG_RR11_WR10_OR_RR15: return (byte)activeChannel.WriteRegister10;
                case ReadRegister.REG_RR12_LO_TIME_CONST: return (byte)activeChannel.WriteRegister12;
                case ReadRegister.REG_RR13_HI_TIME_CONST: return (byte)activeChannel.WriteRegister13;
                case ReadRegister.REG_RR14_WR7_OR_R10: return (byte)activeChannel.WriteRegister7;
                case ReadRegister.RR15_EXTERNALSTATUS_IRQCONTROL:
                    return (byte)(activeChannel.InterruptEnable & R15Flags.ZERO_MASK);
                default: return 0;
            }
        }

        // In the register numbers of PeekIndirectRegister, WR0 comes after RR15.
        private const int FirstWriteRegister = 16;

        // What was last written to a write register. WR0 is a command and WR8 the send buffer: nothing of them is kept
        // here, and Z8530Register does not list them. WR2 and WR9 are one register for both channels.
        private byte PeekWriteRegister(Channel channel, int number)
        {
            switch (number)
            {
                case 1: return (byte)channel.WriteRegister1;
                case 2: return (byte)regs.InterruptVector;
                case 3: return (byte)channel.WriteRegister3;
                case 4: return (byte)channel.WriteRegister4;
                case 5: return (byte)channel.WriteRegister5;
                case 6: return (byte)channel.WriteRegister6;
                case 7: return (byte)channel.WriteRegister7;
                case 9: return (byte)regs.MasterInterruptControl;
                case 10: return (byte)channel.WriteRegister10;
                case 11: return (byte)channel.WriteRegister11;
                case 12: return (byte)channel.WriteRegister12;
                case 13: return (byte)channel.WriteRegister13;
                case 14: return (byte)channel.WriteRegister14;
                case 15: return (byte)channel.InterruptEnable;
                default: return 0;
            }
        }


        /// <summary>
        /// Read Register 2 - Interrupt Vector
        /// </summary>
        /// <param name="cs"></param>
        /// <param name="activeChannel"></param>
        /// <returns></returns>
        private byte ReadRegister2(ChannelSelector cs, Channel activeChannel)
        {

            byte vec = (byte)regs.InterruptVector;

            /*
			RR2 contains the interrupt vector written into WR2. When the register is accessed in Channel A,
			the vector returned is the vector actually stored in WR2.

			When this register is accessed in Channel B, the vector returned includes status information
			in bits 1, 2 and 3 or in bits 6, 5 and 4, depending on the state of the Status High/Status Low bit
			in WR9 and independent of the state of the VIS bit in WR9.

			*/
            if (cs == ChannelSelector.ChannelA)
            {
                // Read vector from A: unmodified vector written to WR2.
                return vec;
            }

            // RR2 on Channel B returns the WR2 vector MODIFIED by the
            // highest-priority interrupt that is CURRENTLY PENDING (independent
            // of the VIS bit). Two real-Z8530 rules are critical here and were
            // previously violated -- they caused a Sun-3 IPL-6 interrupt storm
            // (SunOS read RR2, got 0x00 == the "Ch B Tx Buffer Empty" code 000,
            // serviced a phantom Tx forever):
            //
            //   1. When NO interrupt is pending, RR2 returns the UNMODIFIED
            //      vector -- it must NOT synthesise a status code. Returning
            //      0x00 (== code 000 == Ch B Tx Buffer Empty) makes a host ISR
            //      believe a Tx interrupt is pending when none is.
            //   2. Reading RR2 is NON-DESTRUCTIVE: it does NOT clear the
            //      interrupt-pending (RR3) bit. The source's own clear path
            //      retires it -- data-register read (Rx), Reset-Tx-Int (Tx),
            //      Reset-Ext/Status (Ext).
            //
            // Verified against MAME z80scc.cpp do_sccreg_rr2 (lines 1466-1499)
            // + modify_vector (lines 679-712): m_rr2 starts as the unmodified
            // WR2 and is only modified when an int_state entry is pending; the
            // pending bit is not cleared by the read.

            byte status;
            if (regs.InterruptPending.HasFlag(RR3Flags.ChannelA_Ext))
                status = 0b101;  // Ch A External/Status Change
            else if (regs.InterruptPending.HasFlag(RR3Flags.ChannelA_Rx))
                status = 0b110;  // Ch A Receive Char. Available
            else if (regs.InterruptPending.HasFlag(RR3Flags.ChannelA_Tx))
                status = 0b100;  // Ch A Transmit Buffer Empty
            else if (regs.InterruptPending.HasFlag(RR3Flags.ChannelB_Ext))
                status = 0b001;  // Ch B External/Status Change
            else if (regs.InterruptPending.HasFlag(RR3Flags.ChannelB_Rx))
                status = 0b010;  // Ch B Receive Char. Available
            else if (regs.InterruptPending.HasFlag(RR3Flags.ChannelB_Tx))
                status = 0b000;  // Ch B Transmit Buffer Empty
            else
                // NO interrupt pending -> the "null" status code 011 (Ch B
                // Special Receive). This is the CRITICAL value: the Z8530
                // returns 011 when nothing is pending, and host SCC interrupt
                // dispatchers rely on it. SunOS's level-6 handler reads this
                // modified vector and, on the special-receive code
                // (iinf & 6 == 6), POLLS every SCC via RR3 to find the real
                // interrupter -- see SunOS 4.1.x sundev/zs_common.c:476-532
                // (zslevel6intr): "This vector is used BOTH for special receive
                // interrupts and to indicate NO interrupt pending. In the no
                // interrupt pending case we must poll the other SCCs to find
                // the interrupter." Returning 000 (Ch B Tx) here instead made
                // SunOS service a phantom Ch B Tx on this SCC forever and never
                // poll, so the real interrupt (console RX on the OTHER SCC,
                // both sharing IPL 6) was never serviced -> Sun-3 IPL-6
                // interrupt storm that hung the keyboard.
                status = 0b011;

            // Place the 3-bit status code per the Status High/Low bit in WR9.
            if (regs.MasterInterruptControl.HasFlag(WR9Flags.StatusHigh))
                return (byte)((vec & 0x8f) | (status << 4)); // status in bits 6:4
            else
                return (byte)((vec & 0xf1) | (status << 1)); // status in bits 3:1
        }
        private Reg2Flags ReadModifiedVector(ChannelSelector cs, Channel c, byte src)
        {
            byte vec = (byte)regs.InterruptVector;


            // src = type interrupt

            Reg2Flags r2 = 0;
            /*
				Interrupt Vector Modification
				V3 V2 V1 Status High/Status Low =0
				V4 V5 V6 Status High/Status Low =1
				0  0  0 Ch B Transmit Buffer Empty
				0  0  1 Ch B External/Status Change
				0  1  0 Ch B Receive Char. Available
				0  1  1 Ch B Special Receive Condition
				1  0  0 Ch A Transmit Buffer Empty
				1  0  1 Ch A External/Status Change
				1  1  0 Ch A Receive Char. Available
				1  1  1 Ch A Special Receive Condition
						*/


            if (cs == ChannelSelector.ChannelA)
            {
                src |= 1 << 2; // Set bit 2 to signal this is Channel A
            }
            return r2;
        }


        /// <inheritdoc/>
        public override void Reset()
        {
            _wake?.Invoke();
            regs.Clear();
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            _wake?.Invoke();
            OnRegisterAccess?.Invoke(address, value, isWrite: true);

            ChannelSelector cs = (ChannelSelector)((address >> regs.ChannelPin) & 0x1); // Value 1 = A, 0 = B
            DataControlSelector dcs = (DataControlSelector)((address >> (regs.DataCommandPin)) & 0x1); // Value 1=Data, 0=Control

            Channel activeChannel = (cs == ChannelSelector.ChannelA) ? regs.ChannelA : regs.ChannelB;
            string verbose = "";

            if (dcs == DataControlSelector.Data)
            {

#if DEBUG_DETAIL
				Logger.Log($"[{address:X8}] Write DATA [{cs}] Value[{Numeric.Num2Str(value)}]", Logger.LogLevel.Device);
#endif

                WriteData(cs, activeChannel, value);
            }
            else
            {
                WriteRegister reg = (WriteRegister)regs.RegisterPtr;


                byte new_reg_ptr = 0;

                switch (reg)
                {
                    case WriteRegister.WR0_COMMAND_REGPT:
                        new_reg_ptr = (byte)(value & 7);

                        int cmd = (value >> 3) & 0x07;
                        switch (cmd)
                        {
                            case 0: // Null
                                break;
                            case 1: // Point high
                                new_reg_ptr |= 8;
                                break;
                            case 2: // Reset Ext/Status Interrupts
                                // Per Z8530 datasheet: this command re-arms
                                // the ext/status interrupt latch and clears
                                // the DCD/CTS-changed shadows on the channel.
                                // RR0 status bits themselves reflect the CURRENT
                                // pin / chip state — they are NOT artificially
                                // forced by this command. Earlier ports added an
                                // asymmetric hack here that set RxCharAvail on
                                // ChB to satisfy an IIci ROM port-detect loop;
                                // that hack lied to the ROM about chip state
                                // and is removed in favour of correct behaviour.
                                if (cs == ChannelSelector.ChannelA)
                                    regs.InterruptPending &= ~RR3Flags.ChannelA_Ext;
                                else
                                    regs.InterruptPending &= ~RR3Flags.ChannelB_Ext;
                                activeChannel.DcdChanged = false;
                                activeChannel.CtsChanged = false;
                                activeChannel.BreakChanged = false;
                                // Open the External/Status latches. An enabled CTS or DCD that
                                // changed an odd number of times while they were closed closes
                                // them again at once and sets its changed flag, so CheckIrq below
                                // raises the interrupt again (Zilog SCC Technical Manual,
                                // September 1986, section 4.2.3 page 4-7).
                                activeChannel.OpenExtLatches();
                                // Un-latch the BRG zero-count status so the next underflow can
                                // re-raise it (the IIci POST issues Reset-Ext/Status between waits).
                                activeChannel.ReadRegister0 &= ~RR0Flags.ZeroCount;
                                CheckIrq();
                                break;

                            case 3: // Send Abort (SDLC)
                                // SDLC mode only — transmit an abort sequence
                                // (8+ continuous 1's on the line). We don't
                                // model SDLC line states, so no-op.
                                break;

                            case 4: // Enable Int on Next RX Character
                                // Forces an RX interrupt on the next received
                                // byte, regardless of WR1's "first / all chars"
                                // mode. Used by drivers to wake after a quiet
                                // period. Tracked as a per-channel one-shot.
                                activeChannel.RxIntOnNextChar = true;
                                break;

                            case 5: // Reset Tx Interrupt Pending
                                // Clears the per-channel TX-pending bit in RR3
                                // so the driver can confirm it has acknowledged
                                // a tx-buffer-empty IRQ. Does NOT touch RR0's
                                // TxBufferEmpty status bit.
                                if (cs == ChannelSelector.ChannelA)
                                    regs.InterruptPending &= ~RR3Flags.ChannelA_Tx;
                                else
                                    regs.InterruptPending &= ~RR3Flags.ChannelB_Tx;
                                CheckIrq();
                                break;

                            case 6: // Error Reset
                                // Clears RR1 bits 4-6 (Parity, RxOverrun,
                                // CrcFraming) latched from prior errors.
                                activeChannel.ReadRegister1 &= ~(RR1Flags.ParityError
                                                              | RR1Flags.RxOverrunError
                                                              | RR1Flags.CrcFramingError);
                                break;

                            case 7: // Reset Highest IUS
                                // Vectored-interrupt acknowledge handshake:
                                // clears the highest-priority bit in the IUS
                                // chain that was set by InterruptAck. We model
                                // IUS as the same set as InterruptPending; the
                                // host driver normally does this in its IRQ
                                // service routine. With no separate IUS field
                                // to track, this is a best-effort no-op — the
                                // host's explicit per-source RR3 acks (cmd 5
                                // for tx, RR2-mod-on-ChB for vec, cmd 2 for
                                // ext) already do the heavy lifting.
                                break;

                            default:
                                break;
                        }

                        int resetCmd = (value >> 6) & 0x03;
                        switch (resetCmd)
                        {
                            case 0:
                                //null code
                                break;
                            case 1:
                                //Reset Rx CRC Checker
                                break;

                            case 2:
                                //Reset Tx CRC Checker
                                break;
                            case 3:
                                // Reset TX Underrun/EOM Latch: clears TxUnderrun (bit 6) in RR0
                                activeChannel.ReadRegister0 &= ~RR0Flags.TxUnderrun;
                                break;
                            default:
                                break;
                        }

                        break;
                    case WriteRegister.REG_WR1_INT_DMA_ENABLE:
                        activeChannel.WriteRegister1 = (WR1Flags)value;
                        verbose = activeChannel.WriteRegister1.ToString();
                        break;
                    case WriteRegister.WR2_INTERRUPT_VECTOR:
                        // Interrupt vector V0-V7
                        // There is only one vector register in the SCC, and its on the A channel.
                        // (But it can be accessed through both channels)
                        regs.InterruptVector = (Reg2Flags)value;
                        verbose = regs.InterruptVector.ToString();
                        break;

                    case WriteRegister.REG_WR3_RX_CONTROL:
                        activeChannel.WriteRegister3 = (WR3Flags)value;
                        verbose = activeChannel.WriteRegister3.ToString();
                        break;

                    case WriteRegister.REG_WR4_RX_TX_MODES:
                        // RX/TX modes (8N1)
                        activeChannel.WriteRegister4 = (WR4Flags)value;
                        verbose = activeChannel.WriteRegister4.ToString();
                        break;

                    case WriteRegister.REG_WR5_TX_CONTROL:
                        activeChannel.WriteRegister5 = (WR5Flags)value;
                        verbose = activeChannel.WriteRegister5.ToString();
                        break;

                    case WriteRegister.REG_WR6_SYNC_OR_SDLC_A:
                        activeChannel.WriteRegister6 = (WR6Flags)value;
                        verbose = activeChannel.WriteRegister6.ToString();
                        break;

                    case WriteRegister.REG_WR7_SYNC_OR_SDLC_F:
                        activeChannel.WriteRegister7 = (WR7Flags)value;
                        verbose = activeChannel.WriteRegister7.ToString();
                        break;

                    case WriteRegister.REG_WR8_TRANSMIT_DATA:
                        WriteData(cs, activeChannel, value);
                        break;

                    case WriteRegister.REG_WR9_MASTER_INT_CTRL:
                        WriteRegister9(value);
                        verbose = regs.MasterInterruptControl.ToString();
                        break;

                    case WriteRegister.REG_WR10_MSC_RX_TX_CTRL:
                        activeChannel.WriteRegister10 = (WR10Flags)value;
                        break;
                    case WriteRegister.REG_WR11_CLOCK_MODES:
                        activeChannel.WriteRegister11 = (WR11Flags)value;
                        break;
                    case WriteRegister.REG_WR12_LO_BAUD_GEN:
                        activeChannel.WriteRegister12 = (WR12Flags)value;
                        // Re-arm so a fresh time constant is picked up while idle.
                        UpdateBaudTimer(activeChannel);
                        break;
                    case WriteRegister.REG_WR13_HI_BAUD_GEN:
                        activeChannel.WriteRegister13 = (WR13Flags)value;
                        UpdateBaudTimer(activeChannel);
                        break;
                    case WriteRegister.REG_WR14_MISC_CTRL:
                        activeChannel.WriteRegister14 = (WR14Flags)value;
                        // WR14 bit0 (BRG enable) gates the generator — re-arm/stop it.
                        UpdateBaudTimer(activeChannel);
                        break;
                    case WriteRegister.WR15_EXTERNALSTATUS_IRQCONTROL:
                        activeChannel.InterruptEnable = (R15Flags)value & R15Flags.ZERO_MASK;
                        verbose = activeChannel.InterruptEnable.ToString();
                        // WR15 bit1 (Zero-Count-IE) gates the generator — re-arm/stop it.
                        UpdateBaudTimer(activeChannel);
                        break;
                    default:
                        break;
                }

#if DEBUG_DETAIL
				Logger.Log($"[{address:X8}] Write CONTROL [{cs}] Register[{reg}] Value[{Numeric.Num2Str(value)}] [{verbose}]", Logger.LogLevel.Device);
#endif

                regs.RegisterPtr = new_reg_ptr; // Update the register pointer, or set to 0
            }

            CheckIrq();

        }

        /// <summary>DIAG task #26: count actual kernel-side TX byte writes on Channel A.</summary>
        public long WriteDataCount_ChA;
        /// <summary>DIAG task #26: count actual kernel-side TX byte writes on Channel B.</summary>
        public long WriteDataCount_ChB;
        /// <summary>DIAG task #26: histogram of TX byte values written to Channel A. Index = byte value 0..255.</summary>
        public readonly long[] WriteDataHistogram_ChA = new long[256];

        private void WriteData(ChannelSelector cs, Channel activeChannel, byte value)
        {
            if (cs == ChannelSelector.ChannelA)
            {
                WriteDataCount_ChA++;
                WriteDataHistogram_ChA[value]++;
                // Transmit data on channel A
                OnChannelATransmit?.Invoke(value);
            }
            else
            {
                WriteDataCount_ChB++;
                // Transmit data on channel B
                OnChannelBTransmit?.Invoke(value);
            }

            // Local Loopback (WR14 bit 4) per Z8530 datasheet: TxD pin is
            // internally tied to RxD. Drivers enable this for self-test then
            // disable it for normal traffic. We mirror exactly that — no
            // global "always loopback" override.
            if (activeChannel.WriteRegister14.HasFlag(WR14Flags.LocalLoopback))
            {
                activeChannel.InsertDataInFIFO(value);
                // The looped-back byte is a RECEIVED character — raise the Rx interrupt on THIS
                // write, exactly like an externally-arriving byte (TryQueueReceiveData). Without
                // this the Mac IIci POST SCC self-test (which waits in a tight timeout loop for
                // the receive interrupt after a loopback Tx) never sees /INT and drops to DiagMon.
                RaiseRxInterruptIfEnabled(cs);
            }

            activeChannel.ReadRegister1 |= RR1Flags.AllSent;
            activeChannel.ReadRegister0 |= RR0Flags.TxBufferEmpty;

            // Per Z8530 datasheet: when the transmit buffer becomes empty and TX
            // interrupts are enabled (WR1 TxIntEnable), set the TX pending bit in
            // RR3 and re-evaluate the interrupt line.
            if (activeChannel.WriteRegister1.HasFlag(WR1Flags.TxIntEnable))
            {
                if (cs == ChannelSelector.ChannelA)
                    regs.InterruptPending |= RR3Flags.ChannelA_Tx;
                else
                    regs.InterruptPending |= RR3Flags.ChannelB_Tx;
                CheckIrq();
            }
        }

        private void WriteRegister9(byte value)
        {

            WR9Flags wr9 = (WR9Flags)value;
            regs.MasterInterruptControl = wr9 & ~WR9Flags.FUNC_MASK;

            wr9 &= WR9Flags.FUNC_MASK;


            // Reset commands per Z8530 datasheet:
            //   Channel A/B reset: clears that channel's RR0/RR1 status,
            //     drops its RX FIFO, clears DCD/CTS-changed latches. Leaves
            //     master interrupt control (WR9 MIE), interrupt vector (WR2),
            //     and the other channel untouched.
            //   Force hardware reset: equivalent to the /RESET pin — clears
            //     BOTH channels, vector, master interrupt state, and the
            //     register pointer.
            switch (wr9)
            {
                case WR9Flags.FUNC_NO_RESET:
                    break;

                case WR9Flags.FUNC_CHANNEL_RESET_B:
                    regs.ChannelB.Reset();
                    regs.InterruptPending &= ~(RR3Flags.ChannelB_Rx | RR3Flags.ChannelB_Tx | RR3Flags.ChannelB_Ext);
                    CheckIrq();
                    break;

                case WR9Flags.FUNC_CHANNEL_RESET_A:
                    regs.ChannelA.Reset();
                    regs.InterruptPending &= ~(RR3Flags.ChannelA_Rx | RR3Flags.ChannelA_Tx | RR3Flags.ChannelA_Ext);
                    CheckIrq();
                    OnChannelAReceiveRoom?.Invoke();
                    break;

                case WR9Flags.FUNC_FORCE_HARDWARE_RESET:
                    regs.Clear();
                    CheckIrq();
                    OnChannelAReceiveRoom?.Invoke();
                    break;

                default:
                    break;
            }
        }

        void SetIRQ(bool state)
        {
#if DEBUG_DETAIL_IRQ
			Logger.Log($"Raising IRQ {state}", Logger.LogLevel.Device);
#endif
            if (OnInterruptChanged != null)
            {
                OnInterruptChanged(state);
            }
        }


        private void CheckIrq()
        {

            #region Check for DCD Interrupt

            if (regs.ChannelA.WriteRegister1.HasFlag(WR1Flags.ExtIntEnable))
            {
                if (regs.ChannelA.DcdChanged && (regs.ChannelA.InterruptEnable.HasFlag(R15Flags.DCD_IE)))
                {
                    regs.InterruptPending |= RR3Flags.ChannelA_Ext;
                    regs.ChannelA.DcdChanged = false;
                }
            }

            if (regs.ChannelB.WriteRegister1.HasFlag(WR1Flags.ExtIntEnable))
            {
                if (regs.ChannelB.DcdChanged && (regs.ChannelB.InterruptEnable.HasFlag(R15Flags.DCD_IE)))
                {
                    regs.InterruptPending |= RR3Flags.ChannelB_Ext;
                    regs.ChannelB.DcdChanged = false;
                }
            }
            #endregion Check for DCD Interrupt

            #region Check for CTS Interrupt

            // A change on CTS raises an External/Status interrupt like a change on DCD, when WR1
            // bit 0 and the CTS enable in WR15 (bit 5) are set (Zilog Z8030/Z8530 SCC Technical
            // Manual, September 1986, section 4.2.3 page 4-6, and RR0 bit 5 page 7-19).
            // The latches that hold RR0 bits 5 and 3 until Reset External/Status Interrupts
            // are in Channel.cs ("External/Status latches"); a changed flag is only set when
            // an enabled input closes them.
            if (regs.ChannelA.WriteRegister1.HasFlag(WR1Flags.ExtIntEnable))
            {
                if (regs.ChannelA.CtsChanged && (regs.ChannelA.InterruptEnable.HasFlag(R15Flags.CTS_IE)))
                {
                    regs.InterruptPending |= RR3Flags.ChannelA_Ext;
                    regs.ChannelA.CtsChanged = false;
                }
            }

            if (regs.ChannelB.WriteRegister1.HasFlag(WR1Flags.ExtIntEnable))
            {
                if (regs.ChannelB.CtsChanged && (regs.ChannelB.InterruptEnable.HasFlag(R15Flags.CTS_IE)))
                {
                    regs.InterruptPending |= RR3Flags.ChannelB_Ext;
                    regs.ChannelB.CtsChanged = false;
                }
            }
            #endregion Check for CTS Interrupt

            // Both changes of a break raise the External/Status interrupt (page 4-6, RR0 bit 7 page 7-18).
            // The enable in WR15 was checked when the change closed the latches (Channel.SetBreak).
            if (regs.ChannelA.BreakChanged && regs.ChannelA.WriteRegister1.HasFlag(WR1Flags.ExtIntEnable))
            {
                regs.InterruptPending |= RR3Flags.ChannelA_Ext;
                regs.ChannelA.BreakChanged = false;
            }
            if (regs.ChannelB.BreakChanged && regs.ChannelB.WriteRegister1.HasFlag(WR1Flags.ExtIntEnable))
            {
                regs.InterruptPending |= RR3Flags.ChannelB_Ext;
                regs.ChannelB.BreakChanged = false;
            }

            if (((regs.InterruptPending != RR3Flags.NONE)) && (regs.MasterInterruptControl.HasFlag(WR9Flags.MIE)))
            {
#if DEBUG_DETAIL_IRQ
				Logger.Log($"IRQ Pending[{regs.InterruptPending}] Enabled[{regs.MasterInterruptControl}]", Logger.LogLevel.Device);
#endif
                // IRQ!
                // Trigger interrupt

                if (regs.CurrentIRQStatus)
                {
                    // Already asserted — no new edge produced. Track for stuck-IRQ diagnosis.
                    DiagCheckIrqAlreadyAssertedCount++;
                }
                if (!regs.CurrentIRQStatus)
                {
                    // DIAGNOSTIC task #26: record which RR3 bit caused this rise.
                    RR3Flags _p = regs.InterruptPending;
                    if ((_p & RR3Flags.ChannelA_Rx) != 0) IrqRiseSourceCounts[0]++;
                    if ((_p & RR3Flags.ChannelA_Tx) != 0) IrqRiseSourceCounts[1]++;
                    if ((_p & RR3Flags.ChannelA_Ext) != 0) IrqRiseSourceCounts[2]++;
                    if ((_p & RR3Flags.ChannelB_Rx) != 0) IrqRiseSourceCounts[3]++;
                    if ((_p & RR3Flags.ChannelB_Tx) != 0) IrqRiseSourceCounts[4]++;
                    if ((_p & RR3Flags.ChannelB_Ext) != 0) IrqRiseSourceCounts[5]++;
                    IrqRiseTotalCount++;

                    regs.CurrentIRQStatus = true;
                    SetIRQ(regs.CurrentIRQStatus);
#if DEBUG_DETAIL_IRQ
					Logger.Log($"IRQ state now {regs.CurrentIRQStatus}", Logger.LogLevel.Device);
#endif
                }
            }
            else
            {
                // No IRQ.
                // Clear IRQ to the CPU if it was set
                if (regs.CurrentIRQStatus)
                {
                    IrqFallTotalCount++;
                    regs.CurrentIRQStatus = false;
                    SetIRQ(regs.CurrentIRQStatus);
#if DEBUG_DETAIL_IRQ
					Logger.Log($"IRQ state now {regs.CurrentIRQStatus}", Logger.LogLevel.Device);
#endif
                }
            }


        }

        /// <summary>
        /// True when this SCC chip is currently driving its /INT output low
        /// (i.e. has an unacknowledged interrupt pending). Hosts that share
        /// IPL 6 between two SCCs (Sun-3 zs0+zs1) read this to decide which
        /// chip(s) to call <see cref="InterruptAck"/> on after a CPU IACK.
        /// </summary>
        public bool HasPendingInterrupt => regs.CurrentIRQStatus;

        /// <summary>DIAG (task #26 stuck-IRQ probe): RR3 InterruptPending bitmask as a byte.</summary>
        public byte DiagInterruptPendingByte => (byte)regs.InterruptPending;

        /// <summary>DIAG: count of CheckIrq calls that did not fire a rising edge because CurrentIRQStatus was already true.</summary>
        public long DiagCheckIrqAlreadyAssertedCount;

        /// <summary>DIAG: raw WR1 byte of channel A. Use <see cref="WR1Flags.MASK_INTERRUPT_RX"/> to test whether the kernel left RX-IRQ enabled on this channel.</summary>
        public byte DiagChannelA_WR1 => (byte)regs.ChannelA.WriteRegister1;

        /// <summary>DIAG: raw WR1 byte of channel B.</summary>
        public byte DiagChannelB_WR1 => (byte)regs.ChannelB.WriteRegister1;

        /// <summary>
        /// Reads write register 5 (transmit parameters and controls) of one channel without side
        /// effects. Bits 6 and 5 are the transmit character length: 00 five bits or fewer, 01 seven,
        /// 10 six, 11 eight (Zilog Z85230/Z80230 ESCC Technical Manual, 1991, Figure 18, p.24,
        /// the same register as the Z8530's). A device at the far end of the line uses it to know
        /// how many data bits of each byte the chip sends.
        /// </summary>
        /// <param name="channelA">True for channel A, false for channel B.</param>
        /// <returns>The WR5 byte the guest last wrote to that channel.</returns>
        public byte PeekWriteRegister5(bool channelA)
        {
            return channelA ? (byte)regs.ChannelA.WriteRegister5 : (byte)regs.ChannelB.WriteRegister5;
        }

        /// <summary>
        /// Reads, without side effects, a write register that sets a channel's clocks: WR4 (clock
        /// mode in bits 7 and 6), WR11 (clock sources), WR12 and WR13 (the baud-rate generator's
        /// time constant, low and high) or WR14 (bit 1: the generator's source, 1 PCLK, 0 RTxC;
        /// bit 0: generator enabled). A device at the far end of the line (a modem) uses them to
        /// know the speed the guest set.
        /// </summary>
        /// <param name="channelA">True for channel A, false for channel B.</param>
        /// <param name="register">4, 11, 12, 13 or 14.</param>
        /// <returns>The value the guest last wrote.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Another register number.</exception>
        public byte PeekClockRegister(bool channelA, int register)
        {
            Channel ch = channelA ? regs.ChannelA : regs.ChannelB;
            switch (register)
            {
                case 4: return (byte)ch.WriteRegister4;
                case 11: return (byte)ch.WriteRegister11;
                case 12: return (byte)ch.WriteRegister12;
                case 13: return (byte)ch.WriteRegister13;
                case 14: return (byte)ch.WriteRegister14;
                default: throw new ArgumentOutOfRangeException(nameof(register), "WR" + register + " is not a clock register (4, 11, 12, 13 or 14).");
            }
        }

        /// <summary>DIAG: current RX FIFO depth on channel A.</summary>
        public int DiagChannelA_FifoCount => regs.ChannelA.receiveQueue.Count;

        /// <summary>DIAG: current RX FIFO depth on channel B.</summary>
        public int DiagChannelB_FifoCount => regs.ChannelB.receiveQueue.Count;

        /// <summary>DIAG: WR9 master interrupt control byte.</summary>
        public byte DiagWR9 => (byte)regs.MasterInterruptControl;

        /// <summary>
        /// Acknowledge a pending interrupt. Called by the host when the CPU
        /// services the SCC's interrupt vector. De-asserts /INT and re-evaluates
        /// any still-active interrupt sources (which will re-assert immediately).
        /// </summary>
        /// <param name="vector">Interrupt vector being acknowledged (informational; SCC has only one /INT line).</param>
        /// <returns>True if an interrupt was pending and has been acknowledged; false if no interrupt was active.</returns>
        public bool InterruptAck(byte vector)
        {
            _wake?.Invoke();
            if (!regs.CurrentIRQStatus) return false;

            // De-assert the IRQ line and reset CurrentIRQStatus so Tick() can
            // run again. Do NOT clear InterruptPending — any sources that are
            // still active (e.g. DCD held, RX data in FIFO) will re-trigger
            // on the next CheckIrq() call from Tick() or a register write.
            regs.CurrentIRQStatus = false;
            regs.serialport_interrupt_pending = false;
            SetIRQ(false);

            // Re-evaluate: if there are still pending sources, re-assert immediately
            CheckIrq();

#if DEBUG_DETAIL_IRQ
			Logger.Log($"IRQ state is {regs.CurrentIRQStatus}  [InterruptAck]", Logger.LogLevel.Device);
#endif
            return true;
        }

        /// <summary>
        /// Drive the DCD input pins of both channels at once and re-evaluate
        /// interrupt state. Equivalent to setting <see cref="DCD_A"/> and
        /// <see cref="DCD_B"/> independently but only triggers one IRQ check.
        /// </summary>
        /// <param name="dcd_a">New DCD level for channel A.</param>
        /// <param name="dcd_b">New DCD level for channel B.</param>
        public void SetDCD(bool dcd_a, bool dcd_b)
        {
            _wake?.Invoke();
            //Logger.Log($"SetDCD A[{dcd_a}] B[{dcd_b}]", Logger.LogLevel.Device);

            regs.ChannelA.SetDCD(dcd_a);
            regs.ChannelB.SetDCD(dcd_b);
            CheckIrq();
        }
    }
}
