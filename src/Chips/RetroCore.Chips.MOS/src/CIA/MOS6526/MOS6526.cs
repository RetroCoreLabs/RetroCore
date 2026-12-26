//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

//---

//#define _debug_read_write_
// if you want debug output for register read-write define it!

using System;
using RetroCore.Abstractions.Chips;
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
    public class MOS6526 : ChipBase, IMemoryDevice
    {
        /// <summary>
        /// Raised when the CIA IRQ output line changes state. Wire to the CPU
        /// interrupt input (IRQ for CIA #1, NMI for CIA #2 in the C64).
        /// </summary>
        public event CiaInterruptChanged? OnInterruptChanged;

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
        public bool SerialInputMode => (state.ta.cr & 0x40) == 0;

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
        /// Set if the Cia has triggered IRQ
        /// </summary>
        public bool FlagIrq { get; private set; }

        /// <summary>
        /// True when the serial-port (SP) interrupt is ENABLED in the interrupt mask (ICR bit 3).
        /// A board can use this to model gating the fast-serial clock input: a device only takes
        /// the serial shift register's CNT clock when it has armed the SP interrupt (i.e. it is
        /// genuinely listening for a fast-serial byte), not from idle bus-clock chatter.
        /// </summary>
        public bool SerialInterruptEnabled => (state.intr.imr1 & 0x08) != 0;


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
        bool _flagNegEdge;            // a negative edge occurred since the last tick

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
        {
            Name = name;
            WireState();
        }

        /// <summary>
        /// Wire the (re-created) <see cref="State"/> object's port and serial
        /// events out of the chip. Called from the constructor and after
        /// <see cref="Reset"/> rebuilds the state.
        /// </summary>
        private void WireState()
        {
            state = new();

            state.pa.OnPortRead += OnPortReadHandler;
            state.pa.OnPortWrite += OnPortWriteHandler;

            state.pb.OnPortRead += OnPortReadHandler;
            state.pb.OnPortWrite += OnPortWriteHandler;

            state.serial.OnByteSent += data => OnSerialOutput?.Invoke(data);
            state.serial.OnByteReceived += data => OnSerialInput?.Invoke(data);
            state.serial.OnBitReceived += bit => OnSerialBitInput?.Invoke(bit);
            state.serial.OnCntOutput += level => OnCntOutput?.Invoke(level);
            state.serial.OnSpOutput += level => OnSpOutput?.Invoke(level);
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
        public void SetSpInput(bool level) => state.serial.SetSpInput(level);

        /// <summary>
        /// Drive the CNT pin input level. In serial-input mode a positive edge
        /// clocks the current SP level into the shift register.
        /// </summary>
        /// <param name="level">New CNT level.</param>
        public void SetCntInput(bool level) => state.serial.SetCntInput(level);

        /// <summary>
        /// Deliver a whole received serial byte at once (byte-level convenience for
        /// the HLE IEC bus) — latches into SDR and raises the SP interrupt.
        /// </summary>
        /// <param name="data">Received byte.</param>
        public void QueueSerialInput(byte data) => state.serial.QueueSerialInput(data);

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
            state.serial.QueueSerialInput(data);
            return true;
        }

        /// <summary>
        /// Configure how many φ2 cycles make up one tenth-of-a-second for the TOD
        /// clock (typically the CIA clock in Hz divided by ten). Defaults to the
        /// 1 MHz value (100000); a machine with a different CIA clock, or a test
        /// that wants a fast TOD, calls this.
        /// </summary>
        /// <param name="cyclesPerTenth">φ2 cycles per tenth-of-a-second.</param>
        public void SetTodCyclesPerTenth(uint cyclesPerTenth) => state.tod.SetCyclesPerTenth(cyclesPerTenth);

        /// <summary>
        /// Drive the /FLAG input pin. A negative (high-to-low) edge sets ICR bit 4
        /// (FLG) and may raise the interrupt. On the C64 this is the IEC SRQ line.
        /// </summary>
        /// <param name="level">New FLAG pin level (true = high).</param>
        public void SetFlagInput(bool level)
        {
            if (_flagLine && !level)
            {
                // High-to-low transition: latch a FLAG edge to be serviced on the
                // next tick (matches the negative-edge trigger in the datasheet).
                _flagNegEdge = true;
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
            /* merge timer state bits into data byte */
            if (c.ta.PBON(c.ta.cr))
            {
                data &= (byte)(~(1 << 6) & 0xFF);

                if (c.ta.OUTMODE_TOGGLE(c.ta.cr))
                {
                    /* timer A toggle state into bit 6 */
                    if (c.ta.t_bit)
                    {
                        data |= (1 << 6);
                    }
                }
                else
                {
                    /* timer A output state into bit 6 */
                    if (c.ta.t_out)
                    {
                        data |= (1 << 6);
                    }
                }
            }
            if (c.tb.PBON(c.tb.cr))
            {

                data &= (~(1 << 7) & 0xFF);

                if (c.tb.OUTMODE_TOGGLE(c.tb.cr))
                {
                    /* timer B toggle state into bit 7 */
                    if (c.tb.t_bit)
                    {
                        data |= (1 << 7);
                    }
                }
                else
                {
                    /* timer B output state into bit 7 */
                    if (c.tb.t_out)
                    {
                        data |= (1 << 7);
                    }
                }
            }
            return data;
        }


        /* Interrupt implementation */

        /// <summary>
        /// Write Interrupt control register
        /// </summary>
        /// <param name="c"></param>
        /// <param name="data"></param>
        void _m6526_write_icr(State c, byte data)
        {
            /* from datasheet: When writing to the MASK register, if bit 7 (SET/CLEAR)
               of data written is a ZERO, any mask bit written with a on will be cleared,
               while those mask bits written with a zero will be unaffected. If bit 7
               of the data written is a ONE, any mask bit written with a one will be set,
               while those mask bits written with a zero will be unaffected.
            */

            // Bit 0-4 = MASK bits
            byte mask = (byte)(data & 0b00011111);

            if ((data & 0x80) == 0)
            {
                // Bit 7=0, bits 0..4 are clearing the according mask bit.
                c.intr.imr1 &= (byte)~mask;

            }
            else
            {
                //  Bit7=1, bits 0..4 are setting the according mask bit.
                //  If all bits 0..4 are cleared, there will be no change to the mask.
                c.intr.imr1 |= mask;
            }

            /* from WLorenz Test Suite readme:
                When a condition in the ICR is true, setting the corresponding bit in
                the IMR must also set the interrupt. Clearing the bit in the IMR may
                not clear the interrupt. Only reading the ICR may clear the interrupt.
            */
            if ((c.intr.icr & c.intr.imr1) > 0)
            {
                c.intr.pip_set(m6526_int.M6526_PIP_IRQ, 1);
            }
        }



        byte _m6526_read_icr(State c)
        {
            /* the icr register is cleared after reading, this will also cause the
               IRQ line to go inactive, also the irq 1-cycle-delay pipeline is
               set to cleared state.
               see Figure 5 https://ist.uwaterloo.ca/~schepers/MJK/cia6526.html
            */
            byte data = c.intr.icr;
            c.intr.icr = 0;

            /* cancel an interrupt pending in the pipeline */
            c.intr.pip_reset(m6526_int.M6526_PIP_IRQ);

            /* remember reads from ICR to implement "Timer B Bug" */
            c.intr.pip_set(m6526_int.M6526_PIP_READ_ICR, 0);

            return data;
        }


        void _m6526_update_irq(State c)
        {
            /* see Figure 5 https://ist.uwaterloo.ca/~schepers/MJK/cia6526.html */

            /* timer A underflow interrupt? */
            if (c.ta.t_out)
            {
                c.intr.icr |= (1 << 0);

                // Every A timer underflow we advance the serial shift register
                c.serial.OnTimerAUnderflow();
            }
            /* timer B underflow interrupt flag? */
            if (c.tb.t_out)
            {
                /* "Timer B Bug": reads from ICR block timer B interrupt generation */

                if (!c.intr.pip_test(m6526_int.M6526_PIP_READ_ICR, 0))
                {
                    c.intr.icr |= (1 << 1);
                }
            }


            if (c.tod.IrqRequest())
            {
                c.intr.icr |= (1 << 2);
                c.tod.ClearIrqRequest();
            }

            if (c.serial.IrqRequest())
            {
                c.intr.icr |= (1 << 3);
                c.serial.ClearIrqRequest();
            }

            /* check for FLAG pin trigger (negative edge) */
            // The /FLAG pin is defined as a negative-edge IRQ input. On the C64 it
            // is wired to the IEC bus SRQ line; the C128 uses it for the fast serial
            // handshake. SetFlagInput latches the negative edge for us.
            if (_flagNegEdge)
            {
                c.intr.icr |= (1 << 4);
                _flagNegEdge = false;
            }

            /* FIXME: ALARM, SP interrupt conditions */

            /* handle main interrupt bit */
            if (c.intr.pip_test(m6526_int.M6526_PIP_IRQ, 0))
            {
                c.intr.icr |= (1 << 7);
            }


            // ADDED logic: Set the IRQ flag

            /* update IRQ pin */
            if ((c.intr.icr & (1 << 7)) != 0)
            {
                FlagIrq = true;
            }
            else
            {
                FlagIrq = false;
            }
        }



        static void _m6526_tick_pipeline(State c)
        {
            /* timer A counter pipeline (FIXME: CNT) */
            if (c.ta.TA_INMODE_PHI2(c.ta.cr))
            {
                c.ta.pip_set(m6526_timer.PIP_TIMER_COUNT, 2);
            }

            if (!c.ta.TIMER_STARTED(c.ta.cr))
            {
                c.ta.pip_clr(m6526_timer.PIP_TIMER_COUNT, 2);
            }
            /* timer A load-from-latch pipeline */

            if (c.ta.FORCE_LOAD(c.ta.cr))
            {
                byte v4 = (1 << 4);
                c.ta.pip_set(m6526_timer.PIP_TIMER_LOAD, 1);

                c.ta.cr &= (byte)~v4;
            }
            /* timer A oneshot pipeline */
            if (c.ta.RUNMODE_ONESHOT(c.ta.cr))
            {
                c.ta.pip_set(m6526_timer.PIP_TIMER_ONESHOT, 1);
            }


            /* timer B counter pipeline (FIMXE: CNT) */
            bool tb_active = false;
            if (c.tb.TB_INMODE_PHI2(c.tb.cr))
            {
                tb_active = true;
            }
            else if (c.tb.TB_INMODE_TA(c.tb.cr))
            {
                tb_active = c.ta.t_out;
            }
            else if (c.tb.TB_INMODE_CNT(c.tb.cr))
            {
                tb_active = false;   // FIXME: CNT always high for now
            }
            else if (c.tb.TB_INMODE_TACNT(c.tb.cr))
            {
                tb_active = c.ta.t_out; // FIXME: CNT always high for now
            }
            if (tb_active)
            {
                c.tb.pip_set(m6526_timer.PIP_TIMER_COUNT, 2);
            }
            else
            {
                c.tb.pip_clr(m6526_timer.PIP_TIMER_COUNT, 2);
            }


            if (!c.tb.TIMER_STARTED(c.tb.cr))
            {
                c.tb.pip_clr(m6526_timer.PIP_TIMER_COUNT, 2);
            }

            /* timer B load-from-latch pipeline */
            if (c.tb.FORCE_LOAD(c.tb.cr))
            {
                c.tb.pip_set(m6526_timer.PIP_TIMER_LOAD, 1);

                c.tb.cr &= (byte)(~(1 << 4) & 0xFF);
            }

            /* timer B oneshot pipeline */
            if (c.tb.RUNMODE_ONESHOT(c.tb.cr))
            {
                c.tb.pip_set(m6526_timer.PIP_TIMER_ONESHOT, 1);
            }

            /* interrupt pipeline */
            if ((c.intr.icr & c.intr.imr) > 0)
            {
                c.intr.pip_set(m6526_int.M6526_PIP_IRQ, 1);                // TODO: Trigger IRQ ?
            }
            c.intr.imr = c.intr.imr1;

            /* tick pipelines forward */
            c.ta.pip = (c.ta.pip >> 1) & 0x7F7F7F7F;
            c.tb.pip = (c.tb.pip >> 1) & 0x7F7F7F7F;
            c.intr.pip = (c.intr.pip >> 1) & 0x7F7F7F7F;
        }

        void _m6526_tick(State c)
        {
            c.ta._m6526_tick_timer();
            c.tb._m6526_tick_timer();
            c.tod.tick_timer();

            _m6526_update_irq(c);

            _m6526_tick_pipeline(c);
        }



        /* read a register */
        byte _m6526_read(State c, byte addr)
        {
            byte data = 0xFF;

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
                    data = (byte)(c.ta.counter & 0xFF);
                    break;
                case M6526_REG_TAHI:
                    data = (byte)(c.ta.counter >> 8);
                    break;
                case M6526_REG_TBLO:
                    data = (byte)(c.tb.counter & 0xFF);
                    break;
                case M6526_REG_TBHI:
                    data = (byte)(c.tb.counter >> 8);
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
                    data = _m6526_read_icr(c);
                    break;
                case M6526_REG_CRA:
                    /* force-load bit always returns zero */
                    data = (byte)(c.ta.cr & ~(1 << 4));
                    break;
                case M6526_REG_CRB:
                    /* force-load bit always returns zero */
                    data = (byte)(c.tb.cr & ~(1 << 4));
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
                    c.ta.latch = (ushort)((c.ta.latch & 0xFF00) | data);
                    break;
                case M6526_REG_TAHI:
                    c.ta.latch = (ushort)((data << 8) | (c.ta.latch & 0x00FF));
                    /* if timer is not running, writing hi-byte load counter form latch */
                    if (!c.ta.TIMER_STARTED(c.ta.cr))
                    {
                        c.ta.pip_set(m6526_timer.PIP_TIMER_LOAD, 1);
                    }
                    break;
                case M6526_REG_TBLO:
                    c.tb.latch = (ushort)((c.tb.latch & 0xFF00) | data);
                    break;
                case M6526_REG_TBHI:
                    c.tb.latch = (ushort)((data << 8) | (c.tb.latch & 0x00FF));
                    /* if timer is not running, writing hi-byte writes latch */

                    if (!c.tb.TIMER_STARTED(c.tb.cr))
                    {
                        c.tb.pip_set(m6526_timer.PIP_TIMER_LOAD, 1);
                    }
                    break;

                case M6526_REG_TOD10TH:   // 10ths of seconds register
                    c.tod.SetTod(data, (c.tb.cr & 0x80) != 0, TimeOfDayRegister.Tenths);
                    break;
                case M6526_REG_TODSEC:   // seconds register
                    c.tod.SetTod(data, (c.tb.cr & 0x80) != 0, TimeOfDayRegister.Seconds);
                    break;
                case M6526_REG_TODMIN:   // minutes register
                    c.tod.SetTod(data, (c.tb.cr & 0x80) != 0, TimeOfDayRegister.Minutes);
                    break;
                case M6526_REG_TODHR:   // hours am/pm register
                    c.tod.SetTod(data, (c.tb.cr & 0x80) != 0, TimeOfDayRegister.Hours);
                    break;

                case M6526_REG_SDR:
                    c.serial.WriteSDR(data);
                    // Fast-serial shortcut hook: every SDR write may hand the whole byte to
                    // the peer CIA (see OnSdrWrite). The bit-level Timer-A shift-out still runs for any
                    // consumer that wants the real pin waveform, but the C128 burst path uses this.
                    OnSdrWrite?.Invoke(data);
                    break;

                case M6526_REG_ICR:
                    _m6526_write_icr(c, data);
                    break;
                case M6526_REG_CRA:
                    c.ta._m6526_write_cr(data);
                    c.serial.SetSerialShiftDirection(c.ta.cr);
                    c.tod.SetClockRate(c.ta.cr);
                    break;
                case M6526_REG_CRB:
                    c.tb._m6526_write_cr(data);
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

            if (FlagIrq != _lastIrq)
            {
                _lastIrq = FlagIrq;
                OnInterruptChanged?.Invoke(FlagIrq);
            }
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            byte reg = (byte)((address - _startAddress) & 0x0F);
            byte value = _m6526_read(state, reg);
            OnRegisterRead?.Invoke(reg, value);
            return value;
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            byte reg = (byte)((address - _startAddress) & 0x0F);
            _m6526_write(state, reg, value);
        }

        /// <summary>
        /// Reset the chip to its power-on state. The state object is rebuilt and
        /// its events are re-wired; the IRQ line is de-asserted.
        /// </summary>
        public override void Reset()
        {
            // Delete and re-create state object, then re-wire its events.
            WireState();
            _flagLine = true;
            _flagNegEdge = false;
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
            uint localAddress = (address - _startAddress) & 0x0F;

            // For debugging, we want to read values without side effects.
            // Most CIA register reads are safe, but ICR reading clears interrupt flags
            // So we'll provide the current state without clearing anything
            byte addr = (byte)localAddress;
            byte data = 0xFF;

            switch (addr)
            {
                case M6526_REG_PRA:
                    data = state.pa.ReadPort();
                    break;
                case M6526_REG_PRB:
                    data = state.pb.ReadPort();
                    data = _m6526_merge_pb67(state, data);
                    break;
                case M6526_REG_DDRA:
                    data = state.pa.ReadDDR();
                    break;
                case M6526_REG_DDRB:
                    data = state.pb.ReadDDR();
                    break;
                case M6526_REG_TALO:
                    data = (byte)(state.ta.counter & 0xFF);
                    break;
                case M6526_REG_TAHI:
                    data = (byte)(state.ta.counter >> 8);
                    break;
                case M6526_REG_TBLO:
                    data = (byte)(state.tb.counter & 0xFF);
                    break;
                case M6526_REG_TBHI:
                    data = (byte)(state.tb.counter >> 8);
                    break;
                case M6526_REG_TOD10TH:
                    data = state.tod.ReadTod(TimeOfDayRegister.Tenths);
                    break;
                case M6526_REG_TODSEC:
                    data = state.tod.ReadTod(TimeOfDayRegister.Seconds);
                    break;
                case M6526_REG_TODMIN:
                    data = state.tod.ReadTod(TimeOfDayRegister.Minutes);
                    break;
                case M6526_REG_TODHR:
                    data = state.tod.ReadTod(TimeOfDayRegister.Hours);
                    break;
                case M6526_REG_SDR:
                    data = state.serial.ReadSDR();
                    break;
                case M6526_REG_ICR:
                    // Return current ICR value without clearing it (debug safe)
                    data = state.intr.icr;
                    break;
                case M6526_REG_CRA:
                    data = (byte)(state.ta.cr & ~(1 << 4)); // Force-load bit always returns zero
                    break;
                case M6526_REG_CRB:
                    data = (byte)(state.tb.cr & ~(1 << 4)); // Force-load bit always returns zero
                    break;
            }

            return data;
        }
    }
}
