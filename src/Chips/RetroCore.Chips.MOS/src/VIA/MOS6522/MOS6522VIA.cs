//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;
using RetroCore.Common;

/*

Description

The MCS6522 Versatile Interface Adapter (VIA) provides all of the capability of the MCS6520.

In addition, this device contains a pair of very powerful interval timers, a serial-to-parallel/
parallel-to-serial shift register and input data latching on the peripheral ports. Expanded
handshaking capability allows control of bi-directional data transfers between VIA's in multiple
processor systems.

Control of peripheral devices is handled primarily through two 8-bit bi-directional ports.
Each of these lines can be programmed to act as either an input or an output. Also, several
peripheral I/O lines can be controlled directly from the interval timers for generating
programmable-frequency square waves and for counting externally generated pulses. To facilitate
control of the many powerful features of this chip, the internal registers have been organized
into an interrupt flag register, an interrupt enable register and a pair of function control
registers.


Datas Sheet (PDF)
	MOS
		https://web.archive.org/web/20160108173129if_/http://archive.6502.org/datasheets/mos_6522_preliminary_nov_1977.pdf

	Western Design Center
		https://www.westerndesigncenter.com/wdc/documentation/w65c22.pdf
		https://www.westerndesigncenter.com/wdc/w65c22-chip.php

	Rockwell
		https://web.archive.org/web/20160611083305if_/http://archive.6502.org/datasheets/rockwell_r6522_via.pdf

Wikipedia
	https://en.wikipedia.org/wiki/MOS_Technology_6522

Introduction
	https://lateblt.tripod.com/bit67.txt

Timers
	* The VIA provides two 16-bit timer/counters

Shift register
	* The VIA's shift register is bidirectional, 8 bits wide, and can run from either a timer-generated clock (from timer 2), the CPU clock, or an external source on line CB1.
	* The serial input/output is on line CB2, and CB1 can also be programmed to output a bit clock for external clocked serial devices.

IRQ output
	* The NMOS 6522 has an open drain IRQ output that may be used in wired-OR interrupt circuits.
 */
namespace RetroCore.Chips.MOS.VIA.MOS6522
{
    /// <summary>
    /// MCS 6522 Versatile Interface Adapter (VIA)
    /// </summary>
    /// <remarks>
    /// Two 8-bit bi-directional ports (A, B), two 16-bit interval timers (T1, T2),
    /// an 8-bit shift register, four control lines (CA1, CA2, CB1, CB2), and a
    /// vectored interrupt output. Used by the Apple II, BBC Micro, Commodore 1541
    /// disk drive, the original Macintosh family (128K / 512K / Plus / SE) and
    /// many other 6502/68K-based systems.
    ///
    /// The owning machine attaches the chip to its address space via
    /// <c>bus.AttachMemoryDevice(via, start, end)</c>; this constructor does not
    /// own an address range. Register selection uses the low 4 bits of the
    /// offset from <see cref="StartAddress"/>.
    /// <para><b>Sleeping</b></para>
    /// While the timers only count, the chip tells the scheduler to leave those clocks out
    /// (<see cref="ClocksUntilWork"/>). A register access, also a debugger's, wakes it first, so that a
    /// read shows the count of this moment. It stays awake while the shift register is clocked by the
    /// chip itself.
    /// </remarks>
    [Chip(0,
        Name = "MOS 6522 VIA",
        Description = "Versatile Interface Adapter — two parallel ports, two timers, shift register",
        Manufacturer = "MOS Technology",
        PartNumber = "MOS6522",
        Year = 1977)]
    [ChipRegisterMap(typeof(Register))]
    public class MOS6522VIA : ChipBase, IMemoryDevice, IWakeableDevice
    {
        readonly Timer _timer1 = new Timer();
        readonly Timer _timer2 = new Timer();

        // The scheduler's call that ends a sleep; null when the chip is clocked by hand.
        DeviceWake? _wake;

        /// <summary>
        /// Raised when the 6522 IRQ output line changes state. Wire to the CPU
        /// interrupt input — true = asserted, false = released.
        /// </summary>
        public event Mos6522InterruptChanged? OnInterruptChanged;

        /// <summary>
        /// Raised when the guest writes Port A — <c>data</c> is the ORA value,
        /// <c>mask</c> is the DDRA (set bits = output pins).
        /// </summary>
        public event Mos6522PortOutput? OnPortAOutput;

        /// <summary>
        /// Raised when the guest READS Port A (RA / RA_ALT, real bus access only). Used by the 1571 LLE
        /// drive to FORCE GCR byte-ready on a data-port read while the drive CPU is in 2 MHz mode.
        /// </summary>
        public event Mos6522PortReadNotify? OnPortARead;

        /// <summary>
        /// Raised on EVERY guest write of Port A through the handshake register (ORA, register 1),
        /// also when the byte written equals the one already there. <see cref="OnPortAOutput"/> is
        /// raised only when the byte changed, which is not enough for a device that reacts to the
        /// write itself: on the 1571 disk drive each write of the head data port drops the
        /// byte-ready latch, and two equal bytes in a row are normal on a disk. <c>data</c> is the
        /// ORA value, <c>mask</c> is the DDRA (set bits = output pins).
        /// </summary>
        public event Mos6522PortOutput? OnPortAWrite;

        /// <summary>
        /// Raised when the guest READS Port B (register 0, real bus access only, not a debugger
        /// peek), with the value the read returned. Used by the 1571 disk drive, where a read of
        /// the disk control port drops the byte-ready latch.
        /// </summary>
        public event Mos6522PortReadNotify? OnPortBRead;

        /// <summary>
        /// Raised when the guest writes Port B — <c>data</c> is the ORB value,
        /// <c>mask</c> is the DDRB (set bits = output pins).
        /// </summary>
        public event Mos6522PortOutput? OnPortBOutput;

        /// <summary>
        /// Raised when CA2 (in any output mode) toggles state.
        /// </summary>
        public event Mos6522ControlOutput? OnCa2Output;

        /// <summary>
        /// Raised when CB2 (in any output mode) toggles state.
        /// </summary>
        public event Mos6522ControlOutput? OnCb2Output;

        /// <summary>
        /// Raised when the shift register has clocked out a complete byte via CB2.
        /// </summary>
        public event Mos6522ShiftOutput? OnShiftOutput;

        /// <summary>
        /// Raised just before an internal-clock shift-IN samples CB2 (SR modes 001 / 010). A
        /// peripheral serially scanned over the SR (a matrix keyboard, e.g. the Commodore LCD)
        /// subscribes and drives the next bit onto CB2 via <see cref="SetCb2Input"/>.
        /// </summary>
        public event Mos6522ShiftInClock? OnShiftInClock;

        Registers regs = new Registers();
        ShiftRegister sr;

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

        // ── Port-register snoops (side-effect-free reads of the latched output state) ──
        //
        // A peripheral wired to the VIA's parallel ports as an open-collector bus (the
        // 1541/1571 IEC port on VIA1) needs to know what the guest is driving on its
        // OUTPUT pins so it can pull the shared bus lines. The OnPortBOutput event only
        // fires on an ORB write; if the ROM changes DDRB alone the effective output set
        // moves with no event. These read-only snoops let the peripheral recompute its
        // bus contribution from the live (ORB & DDRB) at any time, regardless of write
        // ordering. They are pure register reads — no IFR clear, no handshake, no IRQ.

        /// <summary>The latched Port A output register (ORA), side-effect-free.</summary>
        public byte PortAOutputRegister => regs.ORA;

        /// <summary>The Port A data-direction register (DDRA): set bits = output pins.</summary>
        public byte PortADirection => regs.DDRA;

        /// <summary>The latched Port B output register (ORB), side-effect-free.</summary>
        public byte PortBOutputRegister => regs.ORB;

        /// <summary>
        /// The level on the PB7 pin right now: timer 1's output while ACR bit 7 is set (the
        /// square wave in free-run mode, the one-shot pulse otherwise), else output register
        /// bit 7 while DDRB makes the bit an output, else high: an input pin, pulled up, that
        /// nothing drives from outside here.
        /// </summary>
        /// <remarks>
        /// The compact Macintosh wires PB7 to its sound-enable line and lets timer 1 toggle it for
        /// the Sound Driver's square-wave beeps, so the machine needs the pin, not the register:
        /// the toggles happen inside the chip and never pass through a port write.
        /// </remarks>
        public bool PortBPin7 => regs.PB7Output ? regs.PB7State : ((regs.DDRB & 0x80) == 0 || (regs.ORB & 0x80) != 0);

        /// <summary>The Port B data-direction register (DDRB): set bits = output pins.</summary>
        public byte PortBDirection => regs.DDRB;

        /// <summary>
        /// When true, a Port A read models the real 6522 "Port A reads the actual pin levels"
        /// behaviour combined with an OPEN-DRAIN peripheral wired to Port A: an external device may
        /// pull a pin LOW even on a bit the VIA is driving as an OUTPUT high. The read therefore
        /// becomes a wired-AND of the driven value with <see cref="SetPortAInput"/>:
        /// <c>value = PortAInput &amp; ((DDRA &amp; ORA) | ~DDRA)</c>. With <c>PortAInput</c> left at its
        /// all-ones (released) default this is identical to the standard read, so it is a no-op for
        /// every machine except one that opts in and actively drives <c>PortAInput</c> low.
        /// </summary>
        /// <remarks>
        /// Needed by the Commodore LCD: its MSM58321 RTC sits on VIA Port A as a 4-bit open-drain
        /// data bus. The KERNAL reads the clock WITHOUT switching DDRA to input — it leaves PA0-3 as
        /// outputs driving 1, and the RTC pulls the nibble lines low. The standard read would return
        /// the driven ORA (all ones) and the clock would read back as <c>$F</c> on every nibble.
        /// </remarks>
        public bool PortAOpenDrainInput { get; set; }

        /// <summary>
        /// Construct a new MOS 6522 VIA. The chip does not own an address range;
        /// the host machine attaches it to the bus and calls
        /// <see cref="SetAddressRange(uint, uint)"/>.
        /// </summary>
        /// <param name="name">Diagnostic name shown in logs / UI.</param>
        public MOS6522VIA(string name = "MOS6522VIA")
        {
            Name = name;
            sr = new ShiftRegister(regs); // Shift register needs access to regs info.

            sr.OnShiftRegisterTX += data =>
            {
                // Forward the interrupt from ShiftRegister out of the chip
                if (OnShiftOutput != null)
                {
                    OnShiftOutput(data);
                }
            };

            // Forward the per-bit shift-in clock so a serially-scanned peripheral can present CB2.
            sr.OnShiftInClock += () => OnShiftInClock?.Invoke();
        }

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
        }

        /// <inheritdoc/>
        public override void Tick()
        {
            sr.Clock();

            // Timer 1: decrement counter, check underflow
            if (_timer1.Clock())
            {
                regs.IFR |= IrqFlags.Timer1;

                // PB7 Timer 1 output (ACR bit 7)
                if (regs.PB7Output)
                {
                    bool freeRun = ((byte)regs.ACR & 0x40) != 0;
                    if (freeRun)
                        regs.PB7State = !regs.PB7State; // Toggle for square wave
                    else
                        regs.PB7State = true; // Go high on underflow for one-shot
                }

                CheckIrq();
            }

            // Timer 2: decrement counter (only in timed mode, not PB6 pulse counting)
            // ACR bit 5: 0 = timed interrupt, 1 = count PB6 pulses
            if (Timer2CountsClocks) // timed interrupt mode
            {
                if (_timer2.Clock())
                {
                    regs.IFR |= IrqFlags.Timer2;
                    CheckIrq();
                }
            }
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
        }

        /// <summary>
        /// Answers how many clocks can pass before a timer underflows or the shift register shifts.
        /// </summary>
        /// <returns>
        /// The clocks to skip; <see cref="IWakeableDevice.NoWorkUntilWoken"/> when nothing counts.
        /// </returns>
        public long ClocksUntilWork()
        {
            if (sr.IsClocking) return 0;
            long quiet = _timer1.QuietClocks();
            return Timer2CountsClocks ? Math.Min(quiet, _timer2.QuietClocks()) : quiet;
        }

        /// <inheritdoc/>
        public override void Clock(in SchedulerTick tick)
        {
            long clocks = tick.Clocks;
            while (clocks > 0)
            {
                // The clocks that only count are taken in one step, the one after them by itself.
                long quiet = Math.Min(clocks, ClocksUntilWork());
                if (quiet > 0)
                {
                    _timer1.Skip(quiet);
                    if (Timer2CountsClocks) _timer2.Skip(quiet);
                    clocks -= quiet;
                    if (clocks == 0) return;
                }
                Tick();
                clocks--;
            }
        }

        // ACR bit 5: 0 = timer 2 counts clocks, 1 = it counts pulses on PB6.
        private bool Timer2CountsClocks => ((byte)regs.ACR & 0x20) == 0;

        /// <summary>
        /// Drive the Port A input pins. The guest reads
        /// (DDRA AND ORA) OR (NOT DDRA AND PortAInput); bits where DDRA is 0
        /// reflect this input value.
        /// </summary>
        /// <param name="data">External pin levels for Port A.</param>
        public void SetPortAInput(byte data)
        {
            regs.PortAInput = data;
        }

        /// <summary>
        /// Drive the Port B input pins. The guest reads
        /// (DDRB AND ORB) OR (NOT DDRB AND PortBInput); bits where DDRB is 0
        /// reflect this input value.
        /// </summary>
        /// <param name="data">External pin levels for Port B.</param>
        public void SetPortBInput(byte data)
        {
            regs.PortBInput = data;
        }

        /// <summary>
        /// Queue a complete byte for shift-in via the SR (external-clock shift-in
        /// mode only). Convenience for hosts that produce whole bytes at a time
        /// (e.g. Macintosh keyboard).
        /// </summary>
        /// <param name="data">Byte to deliver to the shift register.</param>
        public void QueueShiftInput(byte data)
        {
            sr.ReceiveSerialData(data);
            CheckIrq();
        }

        /// <summary>
        /// Reset the SR shift state for a serially-scanned peripheral's "start of transfer" strobe.
        /// </summary>
        /// <remarks>
        /// For a peripheral whose own strobe (not CB1) begins the frame — the Commodore LCD keyboard
        /// controller, triggered by the SL line. Halting and re-zeroing the shift freezes the just-
        /// latched data until the device's first read re-arms the transfer, so the first assembled byte
        /// is the clean high byte. Only meaningful in an internal-clock shift-in mode (ACR SRC = 001 / 010).
        /// </remarks>
        public void ResetShiftInTransfer()
        {
            sr.ResetShiftInTransfer();
        }

        /// <summary>
        /// Feed ONE externally-clocked serial bit into the shift register (CB1 active edge, CB2 data).
        /// Faithful bit-level alternative to <see cref="QueueShiftInput(byte)"/> for a peripheral that
        /// bit-bangs CB1/CB2 itself (the Mac ADB transceiver). Shifts MSB-first; after 8 bits the SR
        /// interrupt fires. No-op unless the SR is in shift-in-under-external-clock mode (ACR SRC=011).
        /// Unlike <see cref="QueueShiftInput(byte)"/> this cannot lose or overwrite a byte before the
        /// host reads it, and its timing is inherently rate-independent (the byte completes exactly on
        /// the 8th CB1 edge), which the whole-byte inject could not guarantee.
        /// </summary>
        /// <param name="bit">The CB2 data bit on this CB1 active edge.</param>
        public void ExternalShiftInBit(bool bit)
        {
            sr.ExternalShiftInBit(bit);
            CheckIrq();
        }

        /// <summary>
        /// Opt-in: when set, a shift-out-under-external-clock (ACR SRC = 111) SR write delivers the byte to
        /// the peripheral immediately (in addition to the instant SR interrupt the guest relies on), so a
        /// peripheral that clocks the byte out itself (the Mac IIci LLE ADB modem) actually receives it.
        /// Leaving it <c>false</c> preserves the deliver-on-ack behaviour for every other VIA user.
        /// </summary>
        public bool ExternalShiftOutEnabled
        {
            get => sr.ExternalShiftOutEnabled;
            set => sr.ExternalShiftOutEnabled = value;
        }

        /// <summary>
        /// Pull ONE serial bit OUT of the shift register on a peripheral-driven CB1 edge — the live model of a
        /// peripheral reading the host's shift-out byte over CB2. Returns -1 when the SR is not in external
        /// shift-out mode (the peripheral is the sender this edge), otherwise the recirculating data bit (MSB
        /// first). Does not raise the SR interrupt. Pairs with <see cref="ExternalShiftInBit(bool)"/> for the
        /// other direction; only meaningful when <see cref="ExternalShiftOutEnabled"/> is set.
        /// </summary>
        /// <returns>-1 if not in external-clock shift-out mode; otherwise the CB2 data bit (0 or 1).</returns>
        public int ExternalShiftOutBit() => sr.ExternalShiftOutBit();

        /// <summary>
        /// DIAG: true when the shift register is currently in external-clock shift-OUT mode (ACR SRC = 111) —
        /// i.e. the guest is driving a byte out under an external CB1 clock. Side-effect-free; used by tests to
        /// measure how long the host holds the SR in shift-out (the window a peripheral has to read the byte).
        /// </summary>
        public bool SrModeIsShiftOut => (regs.ACR & ACRFlags.SRC_MASK) == ACRFlags.SRC_ShiftOutClock;

        /// <summary>
        /// DIAG: count of externally-clocked reply bits dropped by <see cref="ExternalShiftInBit(bool)"/>
        /// because the SR was not in shift-in mode when the bit arrived (the peripheral shifted ahead of the
        /// host enabling shift-in). A non-zero value during a reply window means the byte the host latches is
        /// mis-framed relative to what the peripheral emitted — a transport bug, not a host-software bug.
        /// </summary>
        public long DbgExtShiftInDropped => sr.DbgExtShiftInDropped;

        /// <summary>
        /// DIAG: count of externally-clocked reply bits actually shifted into the host SR.
        /// </summary>
        public long DbgExtShiftInAccepted => sr.DbgExtShiftInAccepted;

        /// <summary>
        /// DIAG: count of whole bytes the host SR latched via the bit-level external-clock shift-in path (the
        /// bytes the host CPU actually reads). Compare against the peripheral's own byte counter: divergence
        /// proves the two assemblers desynced.
        /// </summary>
        public long DbgExtShiftInBytes => sr.DbgExtShiftInBytes;

        /// <summary>
        /// DIAG: the most recent byte the host SR latched via the bit-level external-clock shift-in path.
        /// </summary>
        public byte DbgLastExtShiftInByte => sr.DbgLastExtShiftInByte;

        /// <summary>
        /// DIAG: copy the ring of the last 16 bytes the host SR latched into <paramref name="destination"/>,
        /// oldest-first. Returns the number of bytes written (up to 16). Side-effect-free.
        /// </summary>
        /// <param name="destination">Buffer to receive the latched-byte history; must hold at least 16 bytes.</param>
        /// <returns>The number of bytes copied (16 when the ring is full).</returns>
        public int DbgCopyExtShiftInRing(Span<byte> destination)
        {
            int n = 0;
            for (int i = 0; i < 16 && n < destination.Length; i++)
            {
                // Oldest-first: start at the next write position (the oldest entry) and wrap.
                int idx = (sr.DbgExtShiftInRingPos + i) & 0x0F;
                destination[n++] = sr.DbgExtShiftInRing[idx];
            }
            return n;
        }

        /// <summary>
        /// Count of real (non-peek) bus accesses to this VIA since construction — one per
        /// <see cref="ReadByte(uint)"/> and <see cref="WriteByte"/>.
        /// </summary>
        /// <remarks>
        /// On 68k-Mac-style hardware the CPU access to a 6522 is synchronised to the chip's slow E-clock
        /// (phase-2), so every access stalls the CPU for a fixed number of fast-CPU cycles. The machine
        /// reads the delta of this counter per instruction and charges that E-clock penalty to its
        /// scheduler, so ROM VIA-poll delay loops take the correct wall-clock time. Debug peeks
        /// (<see cref="PeekByte"/>) do NOT count.
        /// </remarks>
        public ulong AccessCount;

        /// <inheritdoc/>
        public byte ReadByte(uint address) => ReadByte(address, peek: false);

        /// <summary>
        /// Debug-safe read used by the Cli chip browser. Returns the same value
        /// <see cref="ReadByte(uint)"/> would, but suppresses every side effect:
        /// no IFR flag clears (RB/RA/T1CL/T2CL/SR), no underflow-flag reset on the
        /// timer counters, and no IRQ-line re-evaluation.
        /// </summary>
        /// <param name="address">Full bus address.</param>
        /// <returns>Register value, side-effect free.</returns>
        public byte PeekByte(uint address) => ReadByte(address, peek: true);

        /// <summary>
        /// Core read implementation shared by <see cref="ReadByte(uint)"/> and
        /// <see cref="PeekByte"/>. When <paramref name="peek"/> is true every
        /// state mutation (IFR flag clears, timer underflow reset, IRQ recompute)
        /// is suppressed so a debugger can inspect the chip safely.
        /// </summary>
        /// <param name="address">Full bus address.</param>
        /// <param name="peek">True for a side-effect-free debug read.</param>
        /// <returns>Register value.</returns>
        private byte ReadByte(uint address, bool peek)
        {
            _wake?.Invoke(); // the counters move with time: bring them up to now
            if (!peek) AccessCount++; // real bus access — charged the E-clock penalty by the machine
            Register r = (Register)((address - _startAddress) & 0x0F);
            byte value = 0;

            switch (r)
            {
                case Register.RB:
                    // PB input latch decision must read the CB1 interrupt flag BEFORE the read
                    // clears it (MAME 6522via.cpp:638 gates on `m_ifr & INT_CB1`).
                    bool pbLatchActive = ((byte)regs.ACR & 0x02) != 0 && (regs.IFR & IrqFlags.CB1) != IrqFlags.NONE;
                    // Reading Port B clears CB1 and CB2 IFR flags (per datasheet)
                    if (!peek)
                    {
                        regs.IFR &= ~IrqFlags.CB1;
                        if (!IsCB2IndependentInput())
                        {
                            regs.IFR &= ~IrqFlags.CB2;
                        }
                    }
                    // PB input latching (ACR bit 1): when enabled AND a CB1 active edge has armed
                    // the latch (CB1 IFR set), the read returns the WHOLE latched port value that
                    // input_pb() captured on that edge — NOT a live recompose (MAME 6522via.cpp
                    // read() VIA_PB :638-645 returns m_latch_b directly). The IIci machine
                    // classifier relies on this: it drives Port B as output, latches it via a CB1
                    // edge, then reads the latched byte back with DDRB=0. Otherwise: live value.
                    if (pbLatchActive)
                        value = regs.LatchB;
                    else
                        value = (byte)((regs.DDRB & regs.ORB) | (~regs.DDRB & regs.PortBInput));
                    // PB7 Timer 1 output overrides bit 7 regardless of DDRB
                    if (regs.PB7Output)
                    {
                        value = (byte)((value & 0x7F) | (regs.PB7State ? 0x80 : 0x00));
                    }
                    if (!peek) { OnPortBRead?.Invoke(value); }
                    break;
                case Register.RA:
                    // Reading Port A clears CA1 and CA2 IFR flags (per datasheet)
                    // RA_ALT does NOT clear handshake flags
                    if (!peek)
                    {
                        regs.IFR &= ~IrqFlags.CA1;
                        if (!IsCA2IndependentInput())
                        {
                            regs.IFR &= ~IrqFlags.CA2;
                        }
                        // CA2 handshake / pulse output fires on a READ of ORA too, not only a
                        // write (Rockwell datasheet PCR modes 100/101: CA2 goes low on a "read
                        // OR write of the Peripheral A Output Register"; MAME 6522via.cpp read()
                        // VIA_PA lines 670-677). Mirrors the write-path logic below.
                        if (IsCA2Handshake())
                        {
                            regs.CA2State = false;
                            OnCa2Output?.Invoke(false);
                            if (IsCA2PulseMode())
                            {
                                regs.CA2State = true;
                                OnCa2Output?.Invoke(true);
                            }
                        }
                    }
                    // Input latching: if ACR bit 0 set, use latched value for input bits
                    if (((byte)regs.ACR & 0x01) != 0)
                        value = (byte)((regs.DDRA & regs.ORA) | (~regs.DDRA & regs.LatchA));
                    else if (PortAOpenDrainInput)
                        // Open-drain peripheral can pull even driven (output) bits low — wired-AND.
                        value = (byte)(regs.PortAInput & ((regs.DDRA & regs.ORA) | (byte)~regs.DDRA));
                    else
                        value = (byte)((regs.DDRA & regs.ORA) | (~regs.DDRA & regs.PortAInput));
                    if (!peek) { OnPortARead?.Invoke(value); }
                    break;
                case Register.RA_ALT:
                    // No handshake — does not clear CA1/CA2 flags
                    if (((byte)regs.ACR & 0x01) != 0)
                        value = (byte)((regs.DDRA & regs.ORA) | (~regs.DDRA & regs.LatchA));
                    else if (PortAOpenDrainInput)
                        value = (byte)(regs.PortAInput & ((regs.DDRA & regs.ORA) | (byte)~regs.DDRA));
                    else
                        value = (byte)((regs.DDRA & regs.ORA) | (~regs.DDRA & regs.PortAInput));
                    if (!peek) { OnPortARead?.Invoke(value); }
                    break;
                case Register.DDRB:
                    value = regs.DDRB;
                    break;
                case Register.DDRA:
                    value = regs.DDRA;
                    break;
                case Register.T1CL:
                    // Reading T1C-L clears Timer 1 IFR flag
                    value = peek ? _timer1.PeekCounterLow() : _timer1.ReadCounterLow();
                    if (!peek)
                        regs.IFR &= ~IrqFlags.Timer1;
                    break;
                case Register.T1CH:
                    value = _timer1.ReadCounterHigh();
                    break;
                case Register.T1LL:
                    value = regs.T1LL;
                    break;
                case Register.T1LH:
                    value = regs.T1LH;
                    break;
                case Register.T2CL:
                    // Reading T2C-L clears Timer 2 IFR flag
                    value = peek ? _timer2.PeekCounterLow() : _timer2.ReadCounterLow();
                    if (!peek)
                        regs.IFR &= ~IrqFlags.Timer2;
                    break;
                case Register.T2CH:
                    value = _timer2.ReadCounterHigh();
                    break;
                case Register.SR:
                    value = sr.Read();
                    // Only clear SR flag if it was actually set (matches VICE behavior)
                    if (!peek && (regs.IFR & IrqFlags.ShiftRegister) != 0)
                    {
                        regs.IFR &= ~IrqFlags.ShiftRegister;
                    }
                    break;
                case Register.ACR:
                    value = (byte)regs.ACR;
                    break;
                case Register.PCR:
                    value = regs.PCR;
                    break;
                case Register.IFR:
                    IrqFlags tmpIFR = (regs.IFR & IrqFlags.MASK_ALL);

                    // Bit 7 set only when an enabled interrupt is pending (IFR & IER)
                    if ((regs.IFR & regs.IER & IrqFlags.MASK_ALL) != IrqFlags.NONE)
                    {
                        tmpIFR |= IrqFlags.IrqBit7;
                    }
                    value = (byte)tmpIFR;
                    break;
                case Register.IER:
                    IrqFlags tmpIER = regs.IER;
                    tmpIER |= IrqFlags.IrqBit7;
                    value = (byte)tmpIER;
                    break;

                default:
                    Logger.Log("Unknown register", Logger.LogLevel.Device);
                    break;
            }

            // CheckIrq() can toggle the IRQ output line — suppress on peek.
            if (!peek)
                CheckIrq();
            return value;
        }

        /// <summary>
        /// Reset per Rockwell spec: clears ports, DDR, ACR, PCR, IFR, IER.
        /// Timer counters/latches and shift register are preserved.
        /// </summary>
        public override void Reset()
        {
            // The clocks slept through belong to the timers as they were before the reset.
            _wake?.Invoke();
            regs.Clear();
            // Per Rockwell spec, timer counter/latch VALUES are preserved on reset,
            // but timers are stopped (VICE also unsets alarms on reset).
            _timer1.Stop();
            _timer2.Stop();
            sr.Clear();

            // De-assert IRQ if it was asserted (no enabled interrupts after reset).
            if (regs.irq_status)
            {
                regs.irq_status = false;
                SetIRQ(false);
            }
            lastActiveFlags = IrqFlags.NONE;
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            _wake?.Invoke(); // a write can load or start a timer, or the shift register
            AccessCount++; // real bus access — charged the E-clock penalty by the machine
            Register r = (Register)((address - _startAddress) & 0x0F);

            switch (r)
            {
                case Register.RB:
                    // Writing Port B clears CB1 and CB2 IFR flags (per datasheet)
                    regs.IFR &= ~IrqFlags.CB1;
                    if (!IsCB2IndependentInput())
                    {
                        regs.IFR &= ~IrqFlags.CB2;
                    }
                    if (IsCB2Handshake())
                    {
                        regs.CB2State = false;
                        OnCb2Output?.Invoke(false);
                        if (IsCB2PulseMode())
                        {
                            regs.CB2State = true;
                            OnCb2Output?.Invoke(true);
                        }
                    }
                    // Always call the port B callback, even if value hasn't changed.
                    // The CUDA bit-bang protocol at ROM+0x0B254 writes the same ORB
                    // value multiple times (move.b D3,(A1) followed by bset #1,(A1)).
                    // If D3 has the same value as ORB, the old optimization skipped
                    // the callback — but the CUDA needs every write to detect clock edges.
                    regs.ORB = value;
                    OnPortBOutput?.Invoke(value, regs.DDRB);
                    break;
                case Register.RA:
                    // Writing Port A clears CA1 and CA2 IFR flags (per datasheet)
                    regs.IFR &= ~IrqFlags.CA1;
                    if (!IsCA2IndependentInput())
                    {
                        regs.IFR &= ~IrqFlags.CA2;
                    }
                    // The new byte is on the port before CA2 goes low: in write handshaking CA2
                    // is the "data ready" signal (BBC Microcomputer Advanced User Guide, section
                    // 22.2.2), so whatever it strobes (a printer) must find the byte written by
                    // this very write. Until 2026-11-17 the register was set after the strobe,
                    // and a printer strobed by CA2 read the previous byte. The port-change event
                    // still fires only when the byte changed.
                    bool portAChanged = (value ^ regs.ORA) != 0;
                    regs.ORA = value;
                    if (IsCA2Handshake())
                    {
                        regs.CA2State = false;
                        OnCa2Output?.Invoke(false);
                        if (IsCA2PulseMode())
                        {
                            regs.CA2State = true;
                            OnCa2Output?.Invoke(true);
                        }
                    }
                    if (portAChanged)
                    {
                        OnPortAOutput?.Invoke(value, regs.DDRA);
                    }
                    OnPortAWrite?.Invoke(value, regs.DDRA);
                    break;
                case Register.RA_ALT:
                    // RA_ALT: no handshake, no IFR clearing
                    if ((value ^ regs.ORA) != 0)
                    {
                        regs.ORA = value;
                        OnPortAOutput?.Invoke(value, regs.DDRA);
                    }
                    break;
                case Register.DDRB:
                    regs.DDRB = value;
                    break;
                case Register.DDRA:
                    regs.DDRA = value;
                    break;
                case Register.T1CL:
                    // Writing T1C-L loads the low-order latch (does NOT start timer)
                    _timer1.WriteCounterLow(value);
                    regs.T1LL = value; // Also update the latch register
                    break;
                case Register.T1CH:
                // Writing T1C-H: load latches into counter, start timer, clear IFR
                // ACR bit 6: 0 = one-shot, 1 = free-running
                {
                    bool freeRun = ((byte)regs.ACR & 0x40) != 0;
                    _timer1.WriteLatchLow(regs.T1LL);
                    _timer1.WriteCounterHigh(value, freeRun);
                    regs.IFR &= ~IrqFlags.Timer1;
                    // PB7: goes low on T1CH write (per datasheet)
                    if (regs.PB7Output)
                    {
                        regs.PB7State = false;
                    }
                }
                break;
                case Register.T1LL:
                    // Writing T1L-L: load low-order latch
                    regs.T1LL = value;
                    _timer1.WriteLatchLow(value);
                    break;
                case Register.T1LH:
                    // Writing T1L-H: load high-order latch, clear IFR Timer1
                    regs.T1LH = value;
                    _timer1.WriteLatchHigh(value);
                    regs.IFR &= ~IrqFlags.Timer1;
                    break;
                case Register.T2CL:
                    // Writing T2C-L: load low-order latch (does NOT start timer)
                    _timer2.WriteCounterLow(value);
                    regs.T2CL = value; // Store latch value for T2CH to use
                    break;
                case Register.T2CH:
                    // Writing T2C-H: update latches and clear IFR
                    _timer2.WriteLatchLow(regs.T2CL);
                    // Only start timer in timed interrupt mode, not in PB6 pulse counting mode
                    if (((byte)regs.ACR & 0x20) == 0)
                    {
                        _timer2.WriteCounterHigh(value, false); // Timer 2 is always one-shot
                    }
                    else
                    {
                        // PB6 pulse-counting mode: load counter from latches but don't auto-decrement.
                        _timer2.WriteCounterHigh(value, false);
                        // Pulse counting decrements only on PB6 negative edges, not in Tick().
                    }
                    regs.IFR &= ~IrqFlags.Timer2;
                    break;
                case Register.SR:
                    // Writing the Shift Register clears the SR interrupt flag (datasheet: SR
                    // flag "cleared by reading or writing the Shift Register"; MAME 6522via.cpp
                    // write() VIA_SR clear_int(INT_SR) :961-992). Clear FIRST, then sr.Write —
                    // the SRC=111 Mac shortcut inside ShiftRegister.Write deliberately re-sets
                    // the flag to signal a pending TX byte, so it survives this clear.
                    if ((regs.IFR & IrqFlags.ShiftRegister) != 0)
                        regs.IFR &= ~IrqFlags.ShiftRegister;
                    sr.Write(value);
                    break;
                case Register.ACR:
                    regs.ACR = (ACRFlags)value;
                    regs.PB7Output = (value & 0x80) != 0;
                    // The real 6522 decides Timer 1 reload-vs-stop at underflow from the
                    // LIVE ACR bit 6, so an ACR write takes effect immediately on a timer
                    // already counting. Without this, a T1 armed in continuous mode keeps
                    // auto-reloading after the program switches to one-shot — the BBC Exile
                    // raster roll (OS armed T1 continuous, the game switched ACR to one-shot
                    // without re-arming; T1 must then stop at the next underflow, not free-
                    // run at 100 Hz beating the 50 Hz field). T2 is always one-shot.
                    _timer1.SetFreeRunning((value & 0x40) != 0);
                    break;
                case Register.PCR:
                    regs.PCR = value;
                    // Manual (fixed) CA2 output mode — PCR bits 3:2 = 11; bit 1 holds the level
                    // (110 = held low, 111 = held high). The PCR write itself establishes the
                    // line level. Datasheet PCR table modes 110/111; MAME 6522via.cpp write()
                    // VIA_PCR CA2_FIX_OUTPUT/CA2_OUTPUT_LEVEL (:999-1008, macros :57-58/:67-70).
                    if ((value & 0x0C) == 0x0C)
                    {
                        bool ca2Level = (value & 0x02) != 0;
                        if (regs.CA2State != ca2Level)
                        {
                            regs.CA2State = ca2Level;
                            OnCa2Output?.Invoke(ca2Level);
                        }
                    }
                    // Manual (fixed) CB2 output mode — PCR bits 7:6 = 11; bit 5 holds the level.
                    if ((value & 0xC0) == 0xC0)
                    {
                        bool cb2Level = (value & 0x20) != 0;
                        if (regs.CB2State != cb2Level)
                        {
                            regs.CB2State = cb2Level;
                            OnCb2Output?.Invoke(cb2Level);
                        }
                    }
                    break;
                case Register.IFR:
                    IrqFlags tmpF = (IrqFlags)value;
                    regs.IFR &= ~tmpF;

                    if (tmpF.HasFlag(IrqFlags.ShiftRegister))
                        sr.IrqAcked();

                    break;
                case Register.IER:
                    IrqFlags tmpI = (IrqFlags)value;

                    if (tmpI.HasFlag(IrqFlags.IrqBit7))
                    {
                        regs.IER |= (tmpI & IrqFlags.MASK_ALL);
                    }
                    else
                    {
                        regs.IER &= ~(tmpI & IrqFlags.MASK_ALL);
                    }
                    break;

                default:
                    break;
            }

            CheckIrq();
        }

        // ── PCR decode helpers (match VICE macros) ──

        /// <summary>CA2 is in independent input mode (PCR bits 3:1 = x1x, not output)</summary>
        private bool IsCA2IndependentInput() => (regs.PCR & 0x0A) == 0x02;

        /// <summary>CA2 is in input mode (PCR bit 3 = 0)</summary>
        private bool IsCA2Input() => (regs.PCR & 0x08) == 0;

        /// <summary>CA2 is in handshake output mode (PCR bits 3:2 = 10)</summary>
        private bool IsCA2Handshake() => (regs.PCR & 0x0C) == 0x08;

        /// <summary>CA2 is in toggle mode (PCR bits 3:1 = 100)</summary>
        private bool IsCA2ToggleMode() => (regs.PCR & 0x0E) == 0x08;

        /// <summary>CA2 is in pulse mode (PCR bits 3:1 = 101)</summary>
        private bool IsCA2PulseMode() => (regs.PCR & 0x0E) == 0x0A;

        /// <summary>CB2 is in independent input mode (PCR bits 7:5 = x1x, not output)</summary>
        private bool IsCB2IndependentInput() => (regs.PCR & 0xA0) == 0x20;

        /// <summary>CB2 is in input mode (PCR bit 7 = 0)</summary>
        private bool IsCB2Input() => (regs.PCR & 0x80) == 0;

        /// <summary>CB2 is in handshake output mode (PCR bits 7:6 = 10)</summary>
        private bool IsCB2Handshake() => (regs.PCR & 0xC0) == 0x80;

        /// <summary>CB2 is in toggle mode (PCR bits 7:5 = 100)</summary>
        private bool IsCB2ToggleMode() => (regs.PCR & 0xE0) == 0x80;

        /// <summary>CB2 is in pulse mode (PCR bits 7:5 = 101)</summary>
        private bool IsCB2PulseMode() => (regs.PCR & 0xE0) == 0xA0;

        // ── Pin-input API (host drives external control lines) ──

        /// <summary>
        /// Drive the CA1 pin to a new state. Per 6522 datasheet: PCR bit 0
        /// determines which edge is active (0 = falling, 1 = rising). An active
        /// edge sets IFR.CA1, restores CA2 in toggle mode, and latches Port A
        /// when ACR bit 0 is set.
        /// </summary>
        /// <param name="state">New CA1 pin state (true = high, false = low).</param>
        public void SetCa1(bool state)
        {
            bool oldState = regs.CA1Pin;
            regs.CA1Pin = state;
            // PCR bit 0: 0 = negative edge (falling), 1 = positive edge (rising)
            bool positiveEdge = (regs.PCR & 0x01) != 0;
            if (IsActiveEdge(oldState, state, positiveEdge))
            {
                // Active CA1 edge restores CA2 if in toggle mode
                if (IsCA2ToggleMode() && !regs.CA2State)
                {
                    regs.CA2State = true;
                    OnCa2Output?.Invoke(true);
                }
                regs.IFR |= IrqFlags.CA1;
                // Input latching: capture Port A on CA1 active edge
                if (((byte)regs.ACR & 0x01) != 0)
                {
                    regs.LatchA = regs.PortAInput;
                }
                CheckIrq();
            }
        }

        /// <summary>
        /// Drive the CA2 pin to a new state when CA2 is configured as an input
        /// (PCR bit 3 = 0). Active edge (per PCR bit 2) sets IFR.CA2.
        /// </summary>
        /// <param name="state">New CA2 pin state.</param>
        public void SetCa2Input(bool state)
        {
            bool oldState = regs.CA2Pin;
            regs.CA2Pin = state;
            // Only respond if CA2 is in input mode (PCR bit 3 = 0)
            if (IsCA2Input())
            {
                // PCR bit 2: 0 = negative edge, 1 = positive edge
                bool positiveEdge = (regs.PCR & 0x04) != 0;
                if (IsActiveEdge(oldState, state, positiveEdge))
                {
                    regs.IFR |= IrqFlags.CA2;
                    CheckIrq();
                }
            }
        }

        /// <summary>
        /// Drive the CB1 pin to a new state. Active edge (per PCR bit 4) sets
        /// IFR.CB1, restores CB2 in toggle mode, latches Port B when ACR bit 1
        /// is set, and clocks the shift register in external-clock SR modes.
        /// </summary>
        /// <param name="state">New CB1 pin state.</param>
        public void SetCb1(bool state)
        {
            bool oldState = regs.CB1Pin;
            regs.CB1Pin = state;
            // External SR clock (SRC modes 011/111) advances on EVERY CB1 transition: one
            // shifted bit = one CB1 bit-clock cycle = TWO transitions, and ShiftRegister's
            // phase divider yields 8 bits per 16 transitions. MAME write_cb1 clocks the SR on
            // every CB1 change, NOT only the PCR active edge (6522via.cpp:1163-1197). IFR.CB1
            // + Port-B latching below stay gated on the active edge.
            if (oldState != state)
            {
                ACRFlags srModeExt = regs.ACR & ACRFlags.SRC_MASK;
                if (srModeExt == ACRFlags.SRC_ShiftInClock || srModeExt == ACRFlags.SRC_ShiftOutClock)
                {
                    sr.ExternalClock(state);
                }
            }
            // PCR bit 4: 0 = negative edge, 1 = positive edge
            bool positiveEdge = (regs.PCR & 0x10) != 0;
            if (IsActiveEdge(oldState, state, positiveEdge))
            {
                // Active CB1 edge restores CB2 if in toggle mode
                if (IsCB2ToggleMode() && !regs.CB2State)
                {
                    regs.CB2State = true;
                    OnCb2Output?.Invoke(true);
                }
                regs.IFR |= IrqFlags.CB1;
                // PB input latching: on a CB1 active edge, latch the WHOLE port value — output
                // bits from ORB, input bits from the pin handler — exactly what input_pb() sees
                // (MAME 6522via.cpp:1173 `m_latch_b = input_pb()`). Latching only the input
                // register dropped the driven output bits, so a later all-input read of the latch
                // (the IIci classifier's Port B read-back) lost them.
                if (((byte)regs.ACR & 0x02) != 0)
                {
                    regs.LatchB = (byte)((regs.DDRB & regs.ORB) | (~regs.DDRB & regs.PortBInput));
                }
                CheckIrq();
            }
        }

        /// <summary>
        /// Drive the CB2 pin to a new state when CB2 is configured as an input
        /// (PCR bit 7 = 0). Active edge (per PCR bit 6) sets IFR.CB2.
        /// </summary>
        /// <param name="state">New CB2 pin state.</param>
        public void SetCb2Input(bool state)
        {
            bool oldState = regs.CB2Pin;
            regs.CB2Pin = state;
            // Only respond if CB2 is in input mode (PCR bit 7 = 0)
            if (IsCB2Input())
            {
                // PCR bit 6: 0 = negative edge, 1 = positive edge
                bool positiveEdge = (regs.PCR & 0x40) != 0;
                if (IsActiveEdge(oldState, state, positiveEdge))
                {
                    regs.IFR |= IrqFlags.CB2;
                    CheckIrq();
                }
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static bool IsActiveEdge(bool oldState, bool newState, bool positiveEdge)
        {
            if (positiveEdge)
                return !oldState && newState;  // Rising edge: low-to-high
            else
                return oldState && !newState;  // Falling edge: high-to-low
        }

        IrqFlags lastActiveFlags = 0;

        /// <summary>
        /// Re-evaluate the IRQ output line from current IFR/IER state.
        /// </summary>
        private void CheckIrq()
        {
            // Do we have an IRQ request
            bool irq;

            IrqFlags activeFlags = regs.IER & regs.IFR & IrqFlags.MASK_ALL;
            irq = (activeFlags != IrqFlags.NONE);

            if (activeFlags != lastActiveFlags)
            {
                lastActiveFlags = activeFlags;
            }

            if (irq != regs.irq_status)
            {
                SetIRQ(irq);
                regs.irq_status = irq;
            }
        }

        private void SetIRQ(bool irq)
        {
            if (OnInterruptChanged != null)
            {
                OnInterruptChanged(irq);
            }
        }

        /// <summary>
        /// Force-set IFR flags from outside the chip (used by hosts that bridge
        /// the legacy <c>TriggerIrq</c> API). Re-evaluates the IRQ line.
        /// </summary>
        /// <param name="flags">Flags to OR into IFR.</param>
        public void TriggerIrq(IrqFlags flags)
        {
            regs.IFR |= flags;
            CheckIrq();
        }

        /// <summary>
        /// Acknowledge a pending interrupt. Mirrors the legacy
        /// <c>InterruptAck</c> API: returns the chip's current IRQ state but
        /// does not clear IFR (the CPU clears flags by reading/writing the
        /// appropriate registers per the datasheet).
        /// </summary>
        /// <param name="interruptId">Interrupt vector being acknowledged (informational).</param>
        /// <returns>True if the chip's IRQ output is currently asserted.</returns>
        public bool InterruptAck(byte interruptId)
        {
            return regs.irq_status;
        }

        /// <summary>
        /// Pulse PB6 with a negative edge — used by Timer 2 in pulse-counting mode
        /// (ACR bit 5 = 1), where T2 decrements on each PB6 negative edge.
        /// </summary>
        public void PulsePb6Negative()
        {
            // Only respond when T2 is in pulse-counting mode.
            if (((byte)regs.ACR & 0x20) != 0)
            {
                if (_timer2.ExternalPulse())
                {
                    regs.IFR |= IrqFlags.Timer2;
                    CheckIrq();
                }
            }
        }
    }
}
