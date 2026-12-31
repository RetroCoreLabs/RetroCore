//
// SPDX-License-Identifier: MIT AND Zlib
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from chips, chips/m6526.h:
//   https://github.com/floooh/chips
//   Copyright (c) 2018 Andre Weissflog, Zlib licence
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

//---

//#define _debug_read_write_
// if you want debug output for register read-write define it!

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;


// This MOS 6526 emulation is a port and refactoring of the:
//
//   "MOS Technology 6526 Complex Interface Adapter (CIA)" found at https://github.com/floooh/chips/blob/master/chips/m6526.h
//   Latest commit fdef73e on May 30, 2020
//   Copyright (c) 2018 Andre Weissflog (zlib/libpng license)
//
// License file:  https://github.com/floooh/chips/blob/master/LICENSE
namespace RetroCore.Chips.MOS.CIA.MOS6526
{


    /// <summary>
    /// The CIA (Complex Interface Adapter).
    /// It controls most of the I/O processes and contains as well the internal timer (clock).
    /// Inside the C64 there are two CIA 6526 chips used; later C64-versions may also use the 6526A or the 8521.
    /// </summary>
    /// <remarks>
    /// CIA #1's timer generates an IRQ while CIA #2's timer an NMI. In this chip the
    /// distinction is left to the host: <see cref="OnInterruptChanged"/> simply
    /// reports the IRQ output line, and the owning machine wires CIA #1 to the CPU
    /// IRQ input and CIA #2 to the NMI input.
    ///
    /// The owning machine attaches the chip to its address space via
    /// <c>bus.AttachMemoryDevice(cia, start, end)</c> and calls
    /// <see cref="SetAddressRange(uint, uint)"/>; register selection uses the low
    /// 4 bits of the offset from <see cref="StartAddress"/>.
    ///
    ///          * Table 8-8. CIA Chip Registers
    ///         CIA #1      CIA #2
    ///         56320/$DC00 56576/$DD00 Port A data I/O register
    ///         56321/$DC01 56577/$DD01 Port B data I/O register
    ///         56322/$DC02 56578/$DD02 Port A data direction register
    ///         56323/$DC03 56579/$DD03 Port B data direction register
    ///         56324/$DC04 56580/$DD04 Timer A latch/counter(low byte)
    ///         56325/$DC05 56581/$DD05 Timer A latch/counter(high byte)
    ///         56326/$DC06 56582/$DD06 Timer B latch/counter(low byte)
    ///         56327/$DC07 56583/$DD07 Timer B latch/counter(high byte)
    ///         56328/$DC08 56584/$DD08 Time-of-day dock(1/10 seconds)
    ///         56329/$DC09 56585/$DD09 Time-of-day clock(seconds)
    ///         56330/$DC0A 56586/$DD0A Time-of-day dock(minutes)
    ///         56331/$DC0B 56587/$DD0B Time-of-day dock(hours)
    ///         56332/$DC0C 56588/$DD0C Serial data register
    ///         56333/$DC0D 56589/$DD0D Interrupt control register
    ///         56334/$DC0E 56590/$DD0E Control register A
    ///         56335/$DC0F 56591/$DD0F Control register B
    ///
    /// Reference:
    /// http://www.unusedino.de/ec64/technical/project64/mapping_c64.html
    /// https://ist.uwaterloo.ca/~schepers/MJK/cia6526.html
    /// http://www.oxyron.de/html/registers_cia.html
    /// </remarks>
    [Chip(1000000,
        Name = "MOS 6526 CIA",
        Description = "Complex Interface Adapter (CIA) — two ports, two timers, TOD clock, serial shift register",
        Manufacturer = "MOS Technology",
        PartNumber = "MOS6526",
        Year = 1979)]
    [ChipRegisterMap(typeof(Register))]
    [ChipIndirectRegisterMap(typeof(CiaWrittenRegister), RegionName = "Written")]
    public class MOS6526 : ChipBase, IMemoryDevice, IInterruptSource, IWakeableDevice, IIndirectRegisterFile
    {
        // Brings the chip up to now. Called before anything from outside looks at or changes what
        // moves with the clock, because the scheduler skips the clocks that only count.
        private DeviceWake? _wake;

        /// <summary>
        /// Raised when the CIA IRQ output line changes state. Wire to the CPU
        /// interrupt input (IRQ for CIA #1, NMI for CIA #2 in the C64).
        /// </summary>
        public event InterruptLineChanged? OnInterruptChanged;

        /// <summary>
        /// Raised when the guest writes a parallel port output register (PRA/PRB).
        /// </summary>
        public event CiaPortWrite? OnPortWrite;

        /// <summary>
        /// Pull-style hook fired when the guest reads a parallel port; the host
        /// supplies the external pin levels. Required for the C64 keyboard matrix.
        /// </summary>
        public event CiaPortRead? OnPortRead;

        /// <summary>
        /// DEBUG/TRACE hook fired on EVERY register read, AFTER the value is resolved. The
        /// argument is the 0-15 register offset and the byte the guest receives. Null in normal use
        /// (the invocation is a single null-check on the hot path), it exists purely so a diagnostic can
        /// observe exactly which registers a guest routine (e.g. a CP/M keyboard scan) reads.
        /// </summary>
        public event CiaRegisterRead? OnRegisterRead;

        /// <summary>
        /// Raised when the serial shift register clocks a complete byte OUT over SP.
        /// </summary>
        public event CiaSerialByteSent? OnSerialOutput;

        /// <summary>
        /// Raised when the serial shift register clocks a complete byte IN over SP (input mode).
        /// </summary>
        public event CiaSerialByteReceived? OnSerialInput;

        /// <summary>Diagnostic: raised per bit shifted IN (the SP level sampled at a CNT rising edge).</summary>
        public event CiaLineOutput? OnSerialBitInput;

        /// <summary>
        /// Raised when the serial output clock pin (CNT) changes in output mode.
        /// </summary>
        public event CiaLineOutput? OnCntOutput;

        /// <summary>
        /// Raised when the serial output data pin (SP) changes in output mode.
        /// </summary>
        public event CiaLineOutput? OnSpOutput;

        /// <summary>
        /// Raised when the program turns the serial port round (control register A, bit 6): true when it
        /// becomes an output, false when it becomes an input again.
        /// </summary>
        /// <remarks>
        /// For a device that watches who holds the SP line. A reset makes the port an input without this event.
        /// </remarks>
        public event CiaLineOutput? OnSerialDirectionChanged;

        /// <summary>
        /// Raised on EVERY write to the serial data register (SDR, $0C) — carries the byte written.
        /// This is the hook for the "fast serial" whole-byte CIA-to-CIA shortcut (C128 burst): on every
        /// SDR write the WHOLE byte is handed straight to the peer CIA's shift register — the IEC DATA/SRQ
        /// wires are bypassed for the fast byte. The consumer gates direction (host FSDIR / drive ser-dir)
        /// and delivers to the peer via <see cref="DeliverFastSerialByte"/>. Named delegate, null/zero-cost
        /// when unused. (Clean-room reference behaviour; never copied.)
        /// </summary>
        public event CiaSerialByteSent? OnSdrWrite;

        /// <summary>
        /// True when the serial shift register is in INPUT mode (CRA bit 6 = 0) — i.e. the chip is a
        /// fast-serial LISTENER. The whole-byte shortcut only delivers into a CIA that is listening
        /// (clean-room reference: the SDR shortcut guards on serial-port = input mode).
        /// </summary>
        public bool SerialInputMode => (state.ta.Control & 0x40) == 0;

        /// <summary>
        /// Read the raw Port A latch value (what was written, before DDR masking).
        /// Used by VIC bank selection which needs ~latch &amp; 3, not the DDR-masked output.
        /// </summary>
        public byte ReadPortALatch() => state.pa.regs.latch;

        /// <summary>
        /// Set the external pull-down mask applied to Port A reads (bits clear in
        /// <paramref name="mask"/> read back 0 regardless of data-direction / latch).
        /// </summary>
        /// <remarks>
        /// Models an external circuit switching pins to ground — e.g. a C64 digital
        /// joystick on the control port, whose switches pull Port A bits low even
        /// while the KERNAL drives Port A as a keyboard-column output. ANDed in by
        /// the port read path (the <c>mask_value</c> term).
        /// </remarks>
        /// <param name="mask">Active-low pin mask (1 = pin free, 0 = pin forced low).</param>
        public void SetPortAInputMask(byte mask) => state.pa.regs.mask_value = mask;

        /// <summary>
        /// Set the external pull-down mask applied to Port B reads (bits clear in
        /// <paramref name="mask"/> read back 0). The Port B counterpart of
        /// <see cref="SetPortAInputMask"/> — used for the second C64 control port.
        /// </summary>
        /// <param name="mask">Active-low pin mask (1 = pin free, 0 = pin forced low).</param>
        public void SetPortBInputMask(byte mask) => state.pb.regs.mask_value = mask;

        /// <summary>
        /// The level of the port B pins, without the side effects of a register read: outputs drive
        /// their latch, inputs follow what is connected.
        /// </summary>
        /// <returns>The port B pins (bit 0 is PB0).</returns>
        public byte PeekPortB()
        {
            IsPeeking = true;
            byte pins = _m6526_merge_pb67(state, state.pb.ReadPort(peek: true));
            IsPeeking = false;
            return pins;
        }

        /// <summary>
        /// True while <see cref="OnPortRead"/> is raised for a peek and not for a register read. A
        /// board that counts reads (the keyboard queue counts them as scans) must not count this one.
        /// </summary>
        public bool IsPeeking { get; private set; }


        /// <summary>
        /// Set if the Cia has triggered IRQ
        /// </summary>
        public bool FlagIrq { get; private set; }

        /// <summary>
        /// True when the serial-port (SP) interrupt is ENABLED in the interrupt mask (ICR bit 3).
        /// A board can use this to model gating the fast-serial clock input: a device only takes
        /// the serial shift register's CNT clock when it has armed the SP interrupt (i.e. it is
        /// genuinely listening for a fast-serial byte), not from idle bus-clock chatter.
        /// </summary>
        public bool SerialInterruptEnabled => (state.intr.Mask & 0x08) != 0;


        /// <summary>
        /// OBject holding state information for the CIA
        /// </summary>
        State state = new();

        // Last reported IRQ output level, for edge detection on the OnInterruptChanged event.
        bool _lastIrq;

        // FLAG pin edge detection. The /FLAG input is negative-edge triggered and
        // sets ICR bit 4. On the C64 it connects to the IEC SRQ line; on the C128
        // it is part of the fast serial handshake.
        bool _flagLine = true;        // current FLAG pin level (idles high)

        /* chip-specific control pins (kept for reference) */
        const UInt64 M6526_CS = (1 << 40);
        const UInt64 M6526_FLAG = (1 << 41);
        const UInt64 M6526_PC = (1 << 42);
        const UInt64 M6526_SP = (1 << 43);
        const UInt64 M6526_TOD = (1 << 44);
        const UInt64 M6526_CNT = (1 << 45);


        /* register indices */
        const byte M6526_REG_PRA = 0;     /* peripheral data reg A */
        const byte M6526_REG_PRB = 1;     /* peripheral data reg B */
        const byte M6526_REG_DDRA = 2;     /* data direction reg A */
        const byte M6526_REG_DDRB = 3;     /* data direction reg B */
        const byte M6526_REG_TALO = 4;     /* timer A low register */
        const byte M6526_REG_TAHI = 5;     /* timer A high register */
        const byte M6526_REG_TBLO = 6;     /* timer B low register */
        const byte M6526_REG_TBHI = 7;     /* timer B high register */
        const byte M6526_REG_TOD10TH = 8;     /* 10ths of seconds register */
        const byte M6526_REG_TODSEC = 9;     /* seconds register */
        const byte M6526_REG_TODMIN = 10;    /* minutes register */
        const byte M6526_REG_TODHR = 11;    /* hours am/pm register */
        const byte M6526_REG_SDR = 12;    /* serial data register */
        const byte M6526_REG_ICR = 13;    /* interrupt control register */
        const byte M6526_REG_CRA = 14;    /* control register A */
        const byte M6526_REG_CRB = 15;    /* control register B */

        // How the board feeds the TOD pin; it stays so through a reset.
        private uint _todClockRate;
        private uint _todPulseRate;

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
        /// Construct a new MOS 6526 CIA. The chip does not own an address range;
        /// the host machine attaches it to the bus and calls
        /// <see cref="SetAddressRange(uint, uint)"/>.
        /// </summary>
        /// <param name="name">Diagnostic name shown in logs / UI.</param>
        public MOS6526(string name = "MOS6526")
            : this(name, DeviceType.CIA6526R1)
        {
        }

        /// <summary>
        /// Construct one of the chips of the family.
        /// </summary>
        /// <remarks>
        /// The 8520 differs from the 6526 in three things (Amiga Hardware Reference Manual,
        /// appendix F): a 24-bit event counter instead of the clock of day, control register A bit 7
        /// is not used, and in one-shot mode a write to a timer's high byte starts it.
        /// </remarks>
        /// <param name="name">
        /// Diagnostic name shown in logs / UI.
        /// </param>
        /// <param name="device">
        /// The part on the board.
        /// </param>
        public MOS6526(string name, DeviceType device)
        {
            Name = name;
            Device = device;
            WireState();
        }

        /// <summary>
        /// The part this chip is.
        /// </summary>
        public DeviceType Device { get; }

        private bool Is8520 => Device == DeviceType.CIA8520;

        // Level of the TOD pin of the 8520, which has a pull-up; the counter counts rising edges.
        private bool _todLine = true;
        private bool _todRollOverFault;

        /// <summary>
        /// 8520 only: true for the older parts, whose event counter compares a wrong value with the
        /// alarm for a moment when its low 12 bits roll over. The A500 and A2000 have those parts, the
        /// A1200, A3000 and A4000 do not (not in the Commodore manuals).
        /// </summary>
        public bool TodRollOverFault
        {
            get => _todRollOverFault;
            set
            {
                _todRollOverFault = value;
                state.events.HasRollOverFault = value;
            }
        }

        /// <summary>
        /// 8520 only: drive the TOD pin. Each rising edge moves the event counter on by one.
        /// </summary>
        /// <param name="level">
        /// New level of the pin (true = high).
        /// </param>
        public void SetTodInput(bool level)
        {
            if (level && !_todLine)
            {
                _wake?.Invoke();
                state.events.Pulse();
            }
            _todLine = level;
        }

        /// <summary>
        /// Wire the (re-created) <see cref="State"/> object's port and serial
        /// events out of the chip. Called from the constructor and after
        /// <see cref="Reset"/> rebuilds the state.
        /// </summary>
        private void WireState()
        {
            state = new();
            state.tod.SetPinRate(_todClockRate, _todPulseRate);
            state.events.HasRollOverFault = _todRollOverFault;
            state.ta.HighByteStartsOneShot = Is8520;
            state.tb.HighByteStartsOneShot = Is8520;

            state.pa.OnPortRead += OnPortReadHandler;
            state.pa.OnPortWrite += OnPortWriteHandler;

            state.pb.OnPortRead += OnPortReadHandler;
            state.pb.OnPortWrite += OnPortWriteHandler;

            state.serial.OnByteSent += data => OnSerialOutput?.Invoke(data);
            state.serial.OnByteReceived += data => OnSerialInput?.Invoke(data);
            state.serial.OnBitReceived += bit => OnSerialBitInput?.Invoke(bit);
            state.serial.OnCntOutput += level => OnCntOutput?.Invoke(level);
            state.serial.OnSpOutput += level => OnSpOutput?.Invoke(level);
            state.serial.OnDirectionChanged += output => OnSerialDirectionChanged?.Invoke(output);
        }

        /// <summary>
        /// Configure the address window owned by this chip on the system bus.
        /// </summary>
        /// <param name="startAddress">First address (inclusive).</param>
        /// <param name="endAddress">Last address (inclusive).</param>
        public void SetAddressRange(uint startAddress, uint endAddress)
        {
            _startAddress = startAddress;
            _endAddress = endAddress;
            OnAddressesChanged();
        }

        private void OnPortWriteHandler(PortType pt, byte value)
        {
            OnPortWrite?.Invoke(pt, value);
        }

        private void OnPortReadHandler(PortType pt, ref byte value)
        {
            OnPortRead?.Invoke(pt, ref value);
        }

        // ── Serial / FLAG pin inputs (driven by the host / IEC bus) ──

        /// <summary>
        /// Drive the SP (serial data) input pin level for the shift register.
        /// </summary>
        /// <param name="level">New SP level.</param>
        public void SetSpInput(bool level) => state.serial.SetSpInput(level);   // only noted; CNT takes it in

        /// <summary>
        /// Drive the CNT pin input level. In serial-input mode a positive edge
        /// clocks the current SP level into the shift register.
        /// </summary>
        /// <param name="level">New CNT level.</param>
        public void SetCntInput(bool level)
        {
            _wake?.Invoke();
            state.serial.SetCntInput(level);
        }

        /// <summary>
        /// Deliver a whole received serial byte at once (byte-level convenience for
        /// the HLE IEC bus) — latches into SDR and raises the SP interrupt.
        /// </summary>
        /// <param name="data">Received byte.</param>
        public void QueueSerialInput(byte data)
        {
            _wake?.Invoke();
            state.serial.QueueSerialInput(data);
        }

        /// <summary>
        /// Fast-serial whole-byte delivery (the SDR-shortcut, clean-room reference). Hands a complete
        /// burst byte straight into this CIA's SDR and raises the SP interrupt (ICR bit 3) — but ONLY when
        /// the chip is a LISTENER (serial port in INPUT mode). Returns true if the byte was accepted. The talker's
        /// SDR write fires <see cref="OnSdrWrite"/>; the machine routes that byte here on the peer CIA,
        /// gated by the fast-serial direction (host FSDIR / drive ser-dir).
        /// </summary>
        /// <param name="data">The whole fast-serial byte from the peer CIA.</param>
        /// <returns>True if accepted (listener in input mode); false if dropped (chip is talking).</returns>
        public bool DeliverFastSerialByte(byte data)
        {
            if (!SerialInputMode)
            {
                return false;   // chip is the talker (output mode) — the reference drops the inbound byte
            }
            QueueSerialInput(data);
            return true;
        }

        /// <summary>
        /// Configure how many φ2 cycles make up one tenth-of-a-second for the TOD
        /// clock (typically the CIA clock in Hz divided by ten). Defaults to the
        /// 1 MHz value (100000); a machine with a different CIA clock, or a test
        /// that wants a fast TOD, calls this.
        /// </summary>
        /// <param name="cyclesPerTenth">φ2 cycles per tenth-of-a-second.</param>
        public void SetTodCyclesPerTenth(uint cyclesPerTenth)
        {
            _wake?.Invoke();
            state.tod.SetCyclesPerTenth(cyclesPerTenth);
        }

        /// <summary>
        /// Say how the TOD pin of the chip is fed: the time-of-day clock then counts its pulses, five
        /// or six to a tenth as CRA bit 7 says. Without this the clock runs from φ2, see
        /// <see cref="SetTodCyclesPerTenth"/>.
        /// </summary>
        /// <param name="clockRate">φ2 clocks a second.</param>
        /// <param name="pulseRate">Pulses a second on the pin: the mains frequency, 50 or 60.</param>
        public void SetTodPinRate(uint clockRate, uint pulseRate)
        {
            _wake?.Invoke();
            _todClockRate = clockRate;
            _todPulseRate = pulseRate;
            state.tod.SetPinRate(clockRate, pulseRate);
        }

        /// <summary>
        /// Drive the /FLAG input pin. A negative (high-to-low) edge sets ICR bit 4
        /// (FLG) and may raise the interrupt. On the C64 this is the IEC SRQ line.
        /// </summary>
        /// <param name="level">New FLAG pin level (true = high).</param>
        public void SetFlagInput(bool level)
        {
            if (_flagLine && !level)
            {
                _wake?.Invoke();
                state.intr.Request(CiaInterruptSource.Flag);
            }
            _flagLine = level;
        }


        /// <summary>
        /// Read: Bit 6: Timer A: Toggle/Impulse output (see register 14 bit 2)
        /// Read: Bit 7: Timer B: Toggle/Impulse output(see register 15 bit 2)
        /// https://www.c64-wiki.com/wiki/CIA
        /// </summary>
        /// <param name="c"></param>
        /// <param name="data"></param>
        /// <returns></returns>
        byte _m6526_merge_pb67(State c, byte data)
        {
            if (c.ta.DrivesPortB)
            {
                data = (byte)(c.ta.Output ? data | 0x40 : data & ~0x40);
            }
            if (c.tb.DrivesPortB)
            {
                data = (byte)(c.tb.Output ? data | 0x80 : data & ~0x80);
            }
            return data;
        }

        // True when timer B counts the underflows of timer A (CRB bit 6). With bit 5 set as well it
        // counts them only while CNT is high; CNT is always high here.
        private static bool TimerBCountsTimerA(State c)
        {
            return (c.tb.Control & 0x40) != 0;
        }

        // Runs one clock. The serial register and the clock of day finish the clock before first:
        // what they do then comes after the CPU's access of that clock.
        private void _m6526_tick(State c)
        {
            c.serial.Clock();
            if (!Is8520) c.tod.tick_timer();   // the 8520's counter moves with its pin only

            c.ta.Clock();
            c.tb.Clock();
            if (c.ta.Underflow)
            {
                c.intr.Request(CiaInterruptSource.TimerA);
                c.serial.OnTimerAUnderflow();
                if (TimerBCountsTimerA(c))
                {
                    c.tb.Step();
                }
            }
            if (c.tb.Underflow)
            {
                c.intr.Request(CiaInterruptSource.TimerB);
            }
            c.intr.Clock();
        }

        // CRB bit 7: writes to registers 8 and up go to the alarm.
        private static bool AlarmSelected(State c) => (c.tb.Control & 0x80) != 0;

        // Hands a change of the interrupt line to the board.
        private void UpdateInterruptLine()
        {
            FlagIrq = state.intr.Line;
            if (FlagIrq != _lastIrq)
            {
                _lastIrq = FlagIrq;
                OnInterruptChanged?.Invoke(FlagIrq);
            }
        }



        /* read a register */
        byte _m6526_read(State c, byte addr)
        {
            byte data = 0xFF;

            if (Is8520 && addr >= M6526_REG_TOD10TH && addr <= M6526_REG_TODHR)
            {
                // Register $B does not exist and reads $FF (not in the Commodore manuals).
                return addr == M6526_REG_TODHR ? data : c.events.Read(addr - M6526_REG_TOD10TH, AlarmSelected(c));
            }

            switch (addr)
            {
                case M6526_REG_PRA:


                    data = state.pa.ReadPort();

                    //data = (byte)(((data & ~c.pa.ddr) | (c.pa.latch & c.pa.ddr)) & c.pa.mask_value);
                    //c.pa.port_in = data;


                    break;
                case M6526_REG_PRB:

                    //data = (byte)(((data & ~c.pb.ddr) | (c.pb.latch & c.pb.ddr)) & c.pb.mask_value);
                    //c.pb.port_in = data;

                    data = state.pb.ReadPort();

                    //data = _m6526_merge_pb67(c, c.pb.port_in);
                    data = _m6526_merge_pb67(c, data);


                    break;
                case M6526_REG_DDRA:
                    data = c.pa.ReadDDR();
                    break;
                case M6526_REG_DDRB:
                    data = c.pb.ReadDDR();
                    break;
                case M6526_REG_TALO:
                    data = (byte)(c.ta.Counter & 0xFF);
                    break;
                case M6526_REG_TAHI:
                    data = (byte)(c.ta.Counter >> 8);
                    break;
                case M6526_REG_TBLO:
                    data = (byte)(c.tb.Counter & 0xFF);
                    break;
                case M6526_REG_TBHI:
                    data = (byte)(c.tb.Counter >> 8);
                    break;


                case M6526_REG_TOD10TH:   // 10ths of seconds register
                    data = c.tod.ReadTod(TimeOfDayRegister.Tenths);
                    break;
                case M6526_REG_TODSEC:   // seconds register
                    data = c.tod.ReadTod(TimeOfDayRegister.Seconds);
                    break;
                case M6526_REG_TODMIN:   // minutes register
                    data = c.tod.ReadTod(TimeOfDayRegister.Minutes);
                    break;
                case M6526_REG_TODHR:   // hours am/pm register
                    data = c.tod.ReadTod(TimeOfDayRegister.Hours);
                    break;

                case M6526_REG_SDR: // Serial register
                    data = c.serial.ReadSDR();
                    break;

                case M6526_REG_ICR:
                    data = c.intr.Read();
                    UpdateInterruptLine();
                    break;
                case M6526_REG_CRA:
                    data = c.ta.Control;
                    break;
                case M6526_REG_CRB:
                    data = c.tb.Control;
                    break;
            }
            return data;
        }


        /// <summary>
        /// Write to CIA register
        /// </summary>
        /// <param name="c"></param>
        /// <param name="addr"></param>
        /// <param name="data"></param>
        void _m6526_write(State c, byte addr, byte data)
        {
            if (Is8520)
            {
                if (addr >= M6526_REG_TOD10TH && addr <= M6526_REG_TODHR)
                {
                    if (addr != M6526_REG_TODHR) c.events.Write(addr - M6526_REG_TOD10TH, data, AlarmSelected(c));
                    return;
                }
                if (addr == M6526_REG_CRA) data &= 0x7F;   // bit 7 is not stored
            }

            switch (addr)
            {
                case M6526_REG_PRA:
                    c.pa.WritePort(data);

                    //c.pa.latch = data;
                    //c.pa.port_out = (byte)((data & c.pa.ddr) | (c.pa.port_in & ~c.pa.ddr));



                    break;
                case M6526_REG_PRB:

                    //c.pb.latch = data;
                    //c.pb.port_out = (byte)((data & c.pb.ddr) | (c.pb.port_in & ~c.pb.ddr));

                    // cia_update_pc() ?

                    c.pb.WritePort(data);


                    break;
                case M6526_REG_DDRA:
                    c.pa.WriteDDR(data);
                    break;
                case M6526_REG_DDRB:
                    c.pb.WriteDDR(data);
                    break;
                case M6526_REG_TALO:
                    c.ta.WriteLow(data);
                    break;
                case M6526_REG_TAHI:
                    c.ta.WriteHigh(data);
                    break;
                case M6526_REG_TBLO:
                    c.tb.WriteLow(data);
                    break;
                case M6526_REG_TBHI:
                    c.tb.WriteHigh(data);
                    break;

                case M6526_REG_TOD10TH:   // 10ths of seconds register
                    c.tod.SetTod(data, (c.tb.Control & 0x80) != 0, TimeOfDayRegister.Tenths);
                    break;
                case M6526_REG_TODSEC:   // seconds register
                    c.tod.SetTod(data, (c.tb.Control & 0x80) != 0, TimeOfDayRegister.Seconds);
                    break;
                case M6526_REG_TODMIN:   // minutes register
                    c.tod.SetTod(data, (c.tb.Control & 0x80) != 0, TimeOfDayRegister.Minutes);
                    break;
                case M6526_REG_TODHR:   // hours am/pm register
                    c.tod.SetTod(data, (c.tb.Control & 0x80) != 0, TimeOfDayRegister.Hours);
                    break;

                case M6526_REG_SDR:
                    c.serial.WriteSDR(data);
                    // Fast-serial shortcut hook: every SDR write may hand the whole byte to
                    // the peer CIA (see OnSdrWrite). The bit-level Timer-A shift-out still runs for any
                    // consumer that wants the real pin waveform, but the C128 burst path uses this.
                    OnSdrWrite?.Invoke(data);
                    break;

                case M6526_REG_ICR:
                    c.intr.WriteMask(data);
                    break;
                case M6526_REG_CRA:
                    c.ta.WriteControl(data, (data & 0x20) == 0);
                    c.serial.SetSerialShiftDirection(data);
                    c.tod.SetClockRate(data);
                    break;
                case M6526_REG_CRB:
                    c.tb.WriteControl(data, (data & 0x60) == 0);
                    break;
            }
        }




        /// <summary>
        /// Advance the chip one φ2 cycle. Pulsing: 1 MHz (6526) or 2 MHz (6526A).
        /// The IRQ output is edge-detected and surfaced via
        /// <see cref="OnInterruptChanged"/>.
        /// </summary>
        public override void Tick()
        {
            _m6526_tick(state);
            UpdateInterruptLine();
        }

        /// <summary>
        /// Runs the clocks of one call from the scheduler: those that only count at once, the others
        /// one by one.
        /// </summary>
        /// <param name="tick">The call; it stands for one clock and those skipped before it.</param>
        public override void Clock(in SchedulerTick tick)
        {
            long clocks = tick.Clocks;
            while (clocks > 0)
            {
                long idle = clocks == 1 ? 0 : Math.Min(ClocksUntilWork(), clocks);
                if (idle > 0)
                {
                    SkipClocks(idle);
                    clocks -= idle;
                }
                else
                {
                    Tick();
                    clocks--;
                }
            }
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        /// <summary>
        /// The clocks until a timer runs out or the time of day moves on. 0 while a change of a
        /// register, an interrupt or a serial bit is on its way through the chip.
        /// </summary>
        /// <returns>The clocks that only count.</returns>
        public long ClocksUntilWork()
        {
            if (!state.intr.IsIdle || !state.serial.IsIdle)
            {
                return 0;
            }
            long clocks = Math.Min(state.ta.ClocksUntilWork(), state.tb.ClocksUntilWork());
            return Is8520 ? clocks : Math.Min(clocks, state.tod.ClocksUntilWork());
        }

        private void SkipClocks(long clocks)
        {
            state.ta.Skip(clocks);
            state.tb.Skip(clocks);
            if (!Is8520)
            {
                state.tod.Skip(clocks);
            }
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            _wake?.Invoke();
            byte reg = (byte)((address - _startAddress) & 0x0F);
            byte value = _m6526_read(state, reg);
            OnRegisterRead?.Invoke(reg, value);
            return value;
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            _wake?.Invoke();
            byte reg = (byte)((address - _startAddress) & 0x0F);
            _m6526_write(state, reg, value);
        }

        /// <summary>
        /// Reset the chip to its power-on state. The state object is rebuilt and
        /// its events are re-wired; the IRQ line is de-asserted.
        /// </summary>
        public override void Reset()
        {
            _wake?.Invoke();
            // Delete and re-create state object, then re-wire its events.
            WireState();
            _flagLine = true;
                        if (FlagIrq)
            {
                FlagIrq = false;
            }
            if (_lastIrq)
            {
                _lastIrq = false;
                OnInterruptChanged?.Invoke(false);
            }
        }

        /// <summary>
        /// Safe read that doesn't affect chip state or trigger side effects.
        /// Mirrors <see cref="ReadByte(uint)"/> but never clears the ICR (which a
        /// normal read does) and never invokes the pull-style port-read hook with
        /// observable consequences.
        /// </summary>
        /// <param name="address">Full bus address.</param>
        /// <returns>Register value, side-effect free.</returns>
        public byte PeekByte(uint address)
        {
            _wake?.Invoke();   // the timers move with time
            uint localAddress = (address - _startAddress) & 0x0F;

            // For debugging, we want to read values without side effects.
            // Most CIA register reads are safe, but ICR reading clears interrupt flags
            // So we'll provide the current state without clearing anything
            byte addr = (byte)localAddress;
            byte data = 0xFF;

            if (Is8520 && addr >= M6526_REG_TOD10TH && addr <= M6526_REG_TODHR)
            {
                return addr == M6526_REG_TODHR ? data : state.events.Peek(addr - M6526_REG_TOD10TH);
            }

            switch (addr)
            {
                case M6526_REG_PRA:
                    IsPeeking = true;
                    data = state.pa.ReadPort(peek: true);
                    IsPeeking = false;
                    break;
                case M6526_REG_PRB:
                    data = PeekPortB();
                    break;
                case M6526_REG_DDRA:
                    data = state.pa.ReadDDR();
                    break;
                case M6526_REG_DDRB:
                    data = state.pb.ReadDDR();
                    break;
                case M6526_REG_TALO:
                    data = (byte)(state.ta.Counter & 0xFF);
                    break;
                case M6526_REG_TAHI:
                    data = (byte)(state.ta.Counter >> 8);
                    break;
                case M6526_REG_TBLO:
                    data = (byte)(state.tb.Counter & 0xFF);
                    break;
                case M6526_REG_TBHI:
                    data = (byte)(state.tb.Counter >> 8);
                    break;
                case M6526_REG_TOD10TH:
                    data = state.tod.PeekTod(TimeOfDayRegister.Tenths);
                    break;
                case M6526_REG_TODSEC:
                    data = state.tod.PeekTod(TimeOfDayRegister.Seconds);
                    break;
                case M6526_REG_TODMIN:
                    data = state.tod.PeekTod(TimeOfDayRegister.Minutes);
                    break;
                case M6526_REG_TODHR:
                    data = state.tod.PeekTod(TimeOfDayRegister.Hours);
                    break;
                case M6526_REG_SDR:
                    data = state.serial.ReadSDR();
                    break;
                case M6526_REG_ICR:
                    // Return current ICR value without clearing it (debug safe)
                    data = state.intr.Peeked;
                    break;
                case M6526_REG_CRA:
                    data = state.ta.Control;
                    break;
                case M6526_REG_CRB:
                    data = state.tb.Control;
                    break;
            }

            return data;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The interrupt mask, which a program can write and not read: its address reads as the interrupt flags.
        /// </remarks>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            return channel == 0 && registerIndex == (int)CiaWrittenRegister.InterruptMask ? state.intr.Mask : (byte)0;
        }
    }
}
