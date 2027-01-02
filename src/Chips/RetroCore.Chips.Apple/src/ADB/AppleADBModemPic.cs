//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/mame/apple/adbmodem.cpp
//   license:BSD-3-Clause, copyright-holders:R. Belmont
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using RetroCore.Abstractions;
using RetroCore.CPU.PIC16C5x;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Apple.ADB
{
    /// <summary>
    /// Low-level-emulation (LLE) variant of the Apple 342S0440-B ADB Modem: it runs the
    /// REAL PIC1654S firmware on a <see cref="Pic16C5xCpu"/> core and bridges the chip's
    /// host pins to the machine: the levels of CB1 and CB2, the interrupt and the two state lines.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A machine can have either the hand-written HLE (the base class), connected with an
    /// <see cref="AdbModemCable"/>, or this class, whose wires go straight to the VIA.
    /// </para>
    ///
    /// <para><b>Pin mapping</b></para>
    /// Verbatim from the reference ADB-modem device model:
    ///  - PORTA read: RA0/RA1 = newaction (host PB4/PB5), RA3 = ADB line in.
    ///  - PORTA write: RA2 = ADB line out (inverted, open-drain).
    ///  - PORTB write: RB2 = CB1 (serial shift clock to VIA1), RB3 = CB2 (serial data,
    ///    bidirectional), RB4 = IRQ to VIA1 PB3 (inverted — RB4 low asserts IRQ).
    ///  - PORTB read: RB3 = CB2 data in (host → modem).
    ///
    /// <para><b>The wires to the VIA</b></para>
    /// <para>The transceiver always gives the clock on CB1. CB2 is one wire
    /// that both ends can pull low: the VIA in shift mode 7 when the Macintosh sends, RB3 when the
    /// transceiver sends. The program leaves RB3 high while it receives.</para>
    ///
    /// <para><b>Bit-level ADB device traffic</b></para>
    /// <para>The firmware bit-bangs the ADB BUS itself on
    /// RA2 (out) / RA3 (in) at the line-timing level. RA2 transitions are pushed into
    /// <see cref="ADBBus.LineChangeW"/> (the line-level receive state machine, a port of MAME
    /// <c>macadb.cpp</c>'s <c>adb_linechange_w</c>), which decodes the attention / sync / 8 command
    /// bits, and on a TALK to the keyboard (addr 2) / mouse (addr 3) drives the device's response
    /// back onto the line; that response is reflected onto RA3 via <c>ADBBus.OnDataLineChanged</c>.
    /// The timebase is 1 ADB tick = 1 PIC instruction step (the PIC core runs at ~the
    /// 342S0440's clock, matching the 2 MHz timebase ADBBus's pulse-width thresholds were derived
    /// for). This is the LLE path that carries real keyboard/mouse traffic to/from the System.</para>
    /// </remarks>
    // Part number 342S0440-B: DOCS/ADB_Transceiver_Protocol.md of this package ("Apple 342S0440-B ADB Transceiver"), and the
    // label on the chip of a Macintosh SE/30 as the Tinker Different forum thread "Macintosh SE - PLCC ADB Adapter board"
    // gives it.
    // What it is: "ADB transceiver IC, a 4-bit microcontroller that drives the bus and reads the status of the ADB devices"
    // (Guide to the Macintosh Family Hardware, second edition, page 289). The book and the program in the chip do not agree
    // on the kind of processor: the book says 4-bit, the program is PIC1654S code (the package document).
    // No maker and no year are stated: no document was found that says who made the chip or when.
    [Chip(0,
        Name = "Apple ADB Modem",
        Description = "ADB transceiver between the Macintosh and its keyboard and mouse line, run from the chip's own PIC1654S program.",
        PartNumber = "342S0440-B")]
    public sealed class AppleADBModemPic : AppleADBModem
    {
        #region Fields

        /// <summary>
        /// The clock on the pin OSC of the chip in the Macintosh, in Hz: 3.672 MHz.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Apple, "Guide to the Macintosh Family Hardware", second edition, 1990. Macintosh IIci, page 116:
        /// the RBV chip "generates the 3.672 MHz clock used by the microprocessor in the ADB transceiver and
        /// used by the SCC to set communication rates". Macintosh SE, page 112, says the same of the BBU chip.
        /// The circuit diagrams of the ADB interface show 3.672 MHz going into the pin OSC of the transceiver:
        /// Figure 8-2, page 293 (Macintosh SE and SE/30), and Figure 8-3, page 294 (Macintosh II, IIx, IIcx
        /// and IIci).
        /// </para>
        /// <para>
        /// The data sheet of the PIC1654S allows 0.5 to 4.0 MHz (Microchip DS33013A, "1990 Data Book",
        /// page 4-47), so 3.672 MHz is inside what the part can take.
        /// </para>
        /// </remarks>
        public const double OscillatorHz = 3_672_000.0;

        /// <summary>
        /// Instruction cycles of the chip in one second: 459 000, one cycle for eight clocks.
        /// </summary>
        /// <remarks>
        /// <para>
        /// "Instruction cycle period (tCY) equals eight times the input oscillator time base period"
        /// (DS33013A, page 4-47, note 1). An instruction takes one cycle, or two when it skips or changes the
        /// program counter (page 4-39).
        /// </para>
        /// <para>
        /// The program in the chip agrees with this clock. Counted in the program image 342s0440-b.bin, from
        /// one write of port A (file 5) to the next in the loop that sends a byte (program addresses 09Eh to
        /// 0C4h): the line is low for 16 cycles for a 1 and for 30 cycles for a 0, and a whole bit takes
        /// 46 cycles (47 after a 1). At 459 000 cycles a second that is 34.9, 65.4 and 100.2 microseconds.
        /// Apple's Table 8-14, "ADB timing specifications" (page 319 of the guide), asks for 35, 65 and
        /// 100 microseconds, the last within 3 percent. The attention pulse before a command is 365 cycles
        /// (366 before a listen command, program addresses 165h to 16Fh), 795 and 797 microseconds, and the
        /// sync time after it 30 cycles, 65.4 microseconds; the table asks for 800 and 65. The same numbers
        /// come out when the program is run: the test EveryCommandOfTheHost_GoesOutOnTheKeyboardLine of
        /// the package RetroCore.CPU.PIC16C5x checks them for all 256 commands.
        /// </para>
        /// </remarks>
        public const double InstructionCycleHz = OscillatorHz / 8.0;

        // ── The real silicon: a PIC1654S running 342S0440-B firmware. ──
        private readonly Pic16C5xCpu _pic;

        // How many instruction CYCLES of the PIC pass in one host Clock(1) tick: a fraction, so that the
        // program runs at the speed of the real chip. A machine gives InstructionCycleHz divided by the
        // rate of its own ticks: 459 000 / 25 000 000 = 0.01836 on the Macintosh IIci, one cycle about
        // every 54 processor clocks. The chip is advanced in such small steps because the Macintosh and
        // the chip answer each other bit by bit on the CB1 and CB2 lines of the VIA.
        // The default of 4.0 (four cycles every tick, far faster than the real chip) is kept for tests
        // that make the chip directly and only want the program to get on. See Clock().
        private readonly double _picInstrPerHostTick;

        // Cycles owed to the PIC: each tick adds its share, each instruction takes away the one or two
        // cycles it used. So the chip keeps its rate exactly over a long run, whatever the tick size.
        private double _picInstrAccum;

        // ── Host/bus input pins presented to the firmware via ReadPort. ──
        private byte _newAction;        // RA0/RA1 (host PB4/PB5)
        private bool _cb2In = true;     // RB3 — VIA CB2 line the firmware reads (idle HIGH: open-drain pull-up,
                                        // matching MOS6522 Registers.CB2State default + MAME m_via_data idle)
        private bool _adbIn = true;     // RA3 — ADB line idles high (released)

        // RA2 ADB line out (true = modem pulling the open-drain ADB line low). Pushed to the ADB bus's
        // line-level receive state machine (ADBBus.LineChangeW) so attached devices decode the command
        // and drive their responses back onto RA3 (_adbIn) — the LLE keyboard/mouse path.
        private bool _adbOut;

        // The ADB bus carrying the keyboard/mouse devices + the line-level protocol state machine.
        // Held directly (the base also has it) so this variant can drive LineChangeW / Clock in
        // PIC-STEP time units — see the Clock() loop.
        private readonly ADBBus _adbBusRef;

        // Monotonic PIC-instruction-step counter used as the ADB timebase. ADBBus measures the line
        // pulse widths (dtime) in these units and times its response bits off them, so 1 PIC step = 1
        // ADB timebase tick. The PIC core runs at ~the 342S0440's clock, so this matches the 2 MHz
        // timebase ADBBus's AdbShort/AdbLong/AdbSrq thresholds were derived for.
        private ulong _adbStepCounter;

        // ── Levels on the wires to the VIA. ──
        private bool _cb1Out = true;    // RB2, the clock on CB1
        private bool _cb2Out = true;    // RB3, high = let go

        private byte _wireByte;         // the last bits seen on the wire, for the counters
        private int _wireBits;          // how many of them (0..7)

        // ── DIAG: host↔firmware bridge traffic counters (compare real-rate vs over-tick to find why
        //    the firmware idles instead of polling at the real PIC rate). Zero-cost increments. ──
        /// <summary>
        /// DIAG: count of whole bytes the host sent to the firmware.
        /// </summary>
        public long DbgHostBytes;
        /// <summary>
        /// DIAG: the last whole command byte the host shifted to the firmware (the real command, MSB first).
        /// </summary>
        public byte DbgLastHostCommand;
        /// <summary>
        /// DIAG: count of whole bytes the firmware sent to the host.
        /// </summary>
        public long DbgHostBytesOut;
        /// <summary>
        /// DIAG: count of CB1 rising edges (the host/firmware serial shift clock).
        /// </summary>
        public long DbgCb1Rising;
        /// <summary>
        /// DIAG: count of newaction (RA0/RA1) changes the host drove via VIA1 PB4/PB5.
        /// </summary>
        public long DbgNewActionChanges;
        /// <summary>
        /// DIAG: last newaction value (0..3) the host drove.
        /// </summary>
        public byte DbgLastNewAction;

        /// <summary>
        /// The clock wire, CB1 of the VIA, has a new level.
        /// </summary>
        public event ShiftLineLevel? OnCb1Level;

        /// <summary>
        /// The transceiver puts a new level on the data wire, CB2 of the VIA. High is let go.
        /// </summary>
        public event ShiftLineLevel? OnCb2Level;

        /// <summary>
        /// Asks the VIA for its direction. Only the byte counters use it: on the wire itself nobody can
        /// tell which end sends a 1.
        /// </summary>
        public HostSendsQuery? HostSends { get; set; }

        #endregion Fields

        #region Constructor

        /// <summary>
        /// Create the firmware-backed ADB modem, loading the real 342S0440-B image onto a
        /// PIC1654S core.
        /// </summary>
        /// <param name="picBus">
        /// A system bus required by the PIC core's base class. The PIC is Harvard (its program
        /// ROM is internal) so the bus is never used for fetch — the machine may pass its own bus.
        /// </param>
        /// <param name="adbBus">
        /// The ADB bus carrying keyboard/mouse devices (shared with the base class).
        /// </param>
        /// <param name="firmware">
        /// The raw <c>342s0440-b.bin</c> image (little-endian 12-bit words, 1024 bytes).
        /// </param>
        /// <param name="picInstrPerHostTick">
        /// Instruction cycles of the PIC in one host <see cref="Clock(int)"/> tick; a fraction. A machine
        /// passes <see cref="InstructionCycleHz"/> divided by the rate of its ticks (0.01836 at 25 MHz), so
        /// that the program runs at the speed of the real chip. The default of <c>4.0</c> is far faster than
        /// the real chip and is for tests that make the chip directly.
        /// </param>
        /// <param name="name">
        /// Optional debug name.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="picBus"/> or <paramref name="firmware"/> is null.
        /// </exception>
        public AppleADBModemPic(ISystemBus picBus, ADBBus adbBus, ReadOnlySpan<byte> firmware,
            double picInstrPerHostTick = 4.0, string name = "AppleADBModemPic")
            : base(adbBus, name)
        {
            if (picBus == null)
            {
                throw new ArgumentNullException(nameof(picBus));
            }
            if (firmware.Length == 0)
            {
                throw new ArgumentNullException(nameof(firmware));
            }

            _picInstrPerHostTick = picInstrPerHostTick > 0.0 ? picInstrPerHostTick : 4.0;
            _adbBusRef = adbBus;

            // When an attached ADB device (keyboard/mouse) drives the open-drain ADB line — either the
            // echo of our own drive or, during a TALK reply, the device's response bits — reflect that
            // onto the firmware's RA3 input so the PIC reads the device traffic. "asserted" = line HIGH
            // (idle/released); the firmware reads RA3 high when the line is released.
            adbBus.OnDataLineChanged += OnAdbLineFromBus;

            _pic = new Pic16C5xCpu(picBus, Pic16C5xVariant.Pic1654S);
            _pic.LoadProgram(firmware);
            _pic.OnPortRead = ReadPort;
            _pic.OnPortWrite += WritePort;
            _pic.Reset();
        }

        /// <summary>
        /// Reflect the ADB bus line level onto the firmware's RA3 input. Called whenever the ADB bus
        /// drives the open-drain line (echo of our drive, or a device response bit).
        /// </summary>
        /// <param name="lineHigh">
        /// True when the line is high (idle / released), false when pulled low.
        /// </param>
        private void OnAdbLineFromBus(bool lineHigh)
        {
            _adbIn = lineHigh;
        }

        #endregion Constructor

        #region Properties

        /// <summary>
        /// The underlying PIC1654S core (for cycle / PC inspection in tests).
        /// </summary>
        public Pic16C5xCpu Pic => _pic;

        /// <summary>
        /// The current ADB line-out level driven by the firmware on RA2 (true = the modem is
        /// pulling the open-drain ADB line low). Exposed for tests and future bit-level ADB
        /// device wiring.
        /// </summary>
        public bool AdbLineOut => _adbOut;

        /// <summary>
        /// Total PIC firmware instructions executed since construction (one per <c>_pic.ExecuteOne</c>).
        /// </summary>
        /// <remarks>
        /// Used by the test that checks the program runs at the speed of the real chip and not about a
        /// hundred times too fast, as it did when four instructions ran in every 68030 clock. These are
        /// instructions, not cycles: an instruction that skips or jumps takes two cycles, so at
        /// <see cref="InstructionCycleHz"/> fewer than 459 000 instructions run in a second.
        /// </remarks>
        public ulong PicInstructionsExecuted => _adbStepCounter;

        #endregion Properties

        #region Public methods — AppleADBModem overrides

        /// <summary>
        /// Reset the firmware core and the pin/byte bridge state. Also resets the shared
        /// ADB bus via the base class.
        /// </summary>
        public override void Reset()
        {
            base.Reset(); // resets the ADB bus (HLE fields are harmless on this variant)

            // The PIC field is null while the base constructor runs Reset(); guard for it.
            if (_pic != null)
            {
                _pic.Reset();
            }

            _newAction = 0x00;
            _cb2In = true;              // VIA CB2 idles HIGH (pull-up); see field declaration
            _adbIn = true;
            _adbStepCounter = 0;
            _picInstrAccum = 0.0;

            // The port pins of the PIC are high after a reset.
            _cb1Out = true;
            _cb2Out = true;
            OnCb1Level?.Invoke(true);
            OnCb2Level?.Invoke(true);

            _wireByte = 0;
            _wireBits = 0;
        }

        /// <summary>
        /// The level the VIA gives to CB2, the data wire that RB3 reads.
        /// </summary>
        /// <param name="level">
        /// The level, high when the VIA lets go.
        /// </param>
        public void SetVia1Cb2(bool level)
        {
            _cb2In = level;
        }

        /// <summary>
        /// Drive the firmware's newaction input (RA0/RA1) from the host's VIA1 PB4/PB5.
        /// The firmware samples this in its main loop and dispatches accordingly.
        /// </summary>
        /// <param name="newaction">
        /// Newaction value (0..3) extracted from PB4/PB5.
        /// </param>
        public override void SetViaState(byte newaction)
        {
            byte na = (byte)(newaction & 0x03);
            if (na != _newAction) { DbgNewActionChanges++; DbgLastNewAction = na; }
            _newAction = na;
        }

        /// <summary>
        /// Does nothing: this transceiver takes the bits from the wire itself.
        /// </summary>
        /// <param name="data">
        /// Not used.
        /// </param>
        public override void OnByteFromHost(byte data)
        {
        }

        /// <summary>
        /// Advance the modem: step the ADB bus (base) and run the PIC core forward.
        /// </summary>
        /// <param name="elapsedTicks">
        /// Host device ticks elapsed (the machine passes 1 per 68030 instruction).
        /// </param>
        public override void Clock(int elapsedTicks)
        {
            // NOTE: deliberately NOT calling base.Clock(elapsedTicks). The base advances the ADB bus
            // timer in host-tick units, but this variant drives the bus in PIC-STEP units so the
            // line-level bit timing (command decode dtime + response-bit generation) matches the
            // firmware's bit-bang loop rate. We interleave one bus tick per PIC step: the bus may drive
            // a response bit onto _adbIn (RA3), then the firmware executes one instruction and may drive
            // RA2 (handled in WritePort → LineChangeW).
            // The PIC runs at its real rate: this tick adds its share of instruction cycles, and an
            // instruction runs whenever a whole cycle is owed. The instruction then takes away what it
            // used: one cycle, or two when it skips or changes the program counter (DS33013A, page 4-39).
            // The bus of the devices still counts one tick for an instruction, not for a cycle; its
            // pulse lengths (ADBBus.ApplyPicFirmwareCalibration) were measured in that unit.
            _picInstrAccum += elapsedTicks * _picInstrPerHostTick;
            while (_picInstrAccum >= 1.0)
            {
                _adbStepCounter++;
                _adbBusRef.Clock(1);   // advance the ADB response timer one tick; may update _adbIn
                int cycles = _pic.ExecuteOne();     // firmware samples RA3 (_adbIn) and may drive RA2 (_adbOut)
                // A CPU the debugger has stopped reports 0 cycles; time passes for it all the same.
                _picInstrAccum -= cycles > 0 ? cycles : 1;
            }
        }

        #endregion Public methods — AppleADBModem overrides

        #region Private methods — PIC port hooks

        /// <summary>
        /// Provide the firmware with the external pin levels when it reads PORTA/PORTB.
        /// </summary>
        /// <param name="port">
        /// Port selector (<see cref="Pic16C5xPort.PortA"/> or <see cref="Pic16C5xPort.PortB"/>).
        /// </param>
        /// <returns>
        /// The pin-level byte for the requested port.
        /// </returns>
        private byte ReadPort(Pic16C5xPort port)
        {
            if (port == Pic16C5xPort.PortA)
            {
                // RA0/RA1 newaction, RA3 ADB line in.
                return (byte)(_newAction | (_adbIn ? 0x08 : 0x00));
            }
            if (port == Pic16C5xPort.PortB)
            {
                // RB3 is the wire itself: high unless the VIA or the transceiver pulls it low.
                return (byte)(_cb2In && _cb2Out ? 0x08 : 0x00);
            }
            return 0x00;
        }

        /// <summary>
        /// The firmware drives PORTA or PORTB: put the levels on the wires to the VIA, the interrupt
        /// line and the ADB line.
        /// </summary>
        /// <param name="port">
        /// Port index being written.
        /// </param>
        /// <param name="value">
        /// The value the firmware drove onto the port latch.
        /// </param>
        /// <param name="trisMask">
        /// Direction mask for the port — 1 bits are inputs (not driven by the chip).
        /// </param>
        private void WritePort(Pic16C5xPort port, byte value, byte trisMask)
        {
            if (port == Pic16C5xPort.PortA)
            {
                // RA2 → ADB line out. The ADB line is open-drain (pulled up to +5V) and RA2 is the
                // INVERTED drive: MAME adbmodem.cpp porta_w does write_linechange(BIT(data,2) ^ 1), so
                //   RA2 latch bit2 = 0  →  line level 1 (released / idle HIGH)
                //   RA2 latch bit2 = 1  →  line level 0 (modem pulls the line LOW / asserted)
                // (and porta_r / m_adb_in treat 1 = high because the line floats to +5V). ADBBus.LineChangeW
                // uses the SAME convention (1 = idle/high, 0 = asserted/low), so we pass the line level
                // straight through. This was previously inverted — the firmware's idle (latch 0xFB) was
                // mis-driven LOW and its release (0xF7) HIGH, which made the HLE frame the firmware's
                // host-paced idle-wait as a spurious "attention" pulse (the over-tick boot artifact).
                int adbLineLevel = (~(value >> 2)) & 0x01;   // == BIT(data,2) ^ 1
                _adbOut = adbLineLevel == 0;                 // AdbLineOut: true = modem pulling line low

                // Push the new line level into the ADB bus's line-level receive state machine. LineChangeW
                // de-dups (ignores no-change), decodes the command bit-by-bit, and on a TALK drives the
                // device response back via OnDataLineChanged → RA3.
                _adbBusRef.LineChangeW(adbLineLevel, _adbStepCounter);
                return;
            }
            if (port != Pic16C5xPort.PortB)
            {
                return;
            }

            // ── PORTB: CB1 (RB2), CB2 (RB3), IRQ (RB4). ──
            bool cb1 = (value & 0x04) != 0;     // RB2 serial clock to the VIA
            bool cb2 = (value & 0x08) != 0;     // RB3 serial data
            bool irq = (value & 0x10) == 0;     // RB4 inverted — IRQ asserted when RB4 low

            // IRQ → VIA1 PB3 (active low), only on a real change (DriveIrq de-dups).
            DriveIrq(irq);

            // The data first: a write that changes both must have the bit there when the clock rises.
            if (cb2 != _cb2Out)
            {
                _cb2Out = cb2;
                OnCb2Level?.Invoke(cb2);
            }

            if (cb1 != _cb1Out)
            {
                _cb1Out = cb1;
                if (cb1)
                {
                    CountBit(_cb2In && cb2);
                }

                OnCb1Level?.Invoke(cb1);
            }
        }

        // Counts the bytes on the wire. It has no effect on the transfer.
        private void CountBit(bool bit)
        {
            DbgCb1Rising++;
            _wireByte = (byte)((_wireByte << 1) | (bit ? 1 : 0));
            _wireBits++;
            if (_wireBits < 8)
            {
                return;
            }

            _wireBits = 0;
            if (HostSends != null && HostSends())
            {
                DbgHostBytes++;
                DbgLastHostCommand = _wireByte;
            }
            else
            {
                DbgHostBytesOut++;
                RaiseDataToHost(_wireByte);
            }
        }

        #endregion Private methods — PIC port hooks
    }
}
