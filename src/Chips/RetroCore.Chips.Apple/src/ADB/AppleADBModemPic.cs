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

namespace RetroCore.Chips.Apple.ADB
{
    /// <summary>
    /// Delegate for the faithful bit-level CB1/CB2 → host shift path: raised once per CB1 active edge
    /// while the firmware drives CB2 as an output, carrying the single CB2 data bit (MSB first). The
    /// machine wires this to <c>MOS6522VIA.ExternalShiftInBit</c> so the host VIA shifts the byte in
    /// exactly as on real hardware — instead of the modem assembling a whole byte and injecting it
    /// (which could overwrite an un-read byte and was timing-sensitive at the real PIC rate).
    /// </summary>
    /// <param name="bit">The CB2 data bit on this CB1 active edge.</param>
    public delegate void AdbShiftBitToHost(bool bit);

    /// <summary>
    /// Delegate for the live host→firmware pull: on each firmware CB1 edge, returns the next bit of the host
    /// VIA's shift-out byte (MSB first, recirculating) for the firmware to read on CB2, or -1 when the VIA is
    /// not shifting out (the firmware is the SENDER this edge). The machine wires this to
    /// <c>MOS6522VIA.ExternalShiftOutBit</c>. The host VIA's SR mode is the authoritative sender/receiver
    /// discriminator because the GI NMOS PIC1654S is a wired-AND port with no real TRIS direction.
    /// </summary>
    /// <returns>-1 if the host VIA is not shifting out; otherwise the CB2 data bit (0 or 1).</returns>
    public delegate int AdbPullHostBit();

    /// <summary>
    /// Low-level-emulation (LLE) variant of the Apple 342S0440-B ADB Modem: it runs the
    /// REAL PIC1654S firmware on a <see cref="Pic16C5xCpu"/> core and bridges the chip's
    /// host pins (CB1/CB2/IRQ + newaction) onto the SAME byte-level surface the hand-written
    /// HLE base class (<see cref="AppleADBModem"/>) exposes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This subclass exists so the Mac IIci machine can be constructed with EITHER the
    /// hand-written HLE (the base class) OR the firmware-accurate LLE (this class) selected
    /// at runtime — with NO change to the machine's VIA1 wiring, because both drive the same
    /// <see cref="AppleADBModem.OnDataToHost"/> / <see cref="AppleADBModem.OnIrqChanged"/>
    /// events and consume the same <see cref="SetViaState"/> / <see cref="OnByteFromHost"/>
    /// methods. The HLE-vs-LLE boot comparison itself lives ONLY in unit tests (boot two
    /// machines, diff the traces) — never in the live machine.
    /// </para>
    ///
    /// <para><b>Pin mapping</b> (verbatim from the reference ADB-modem device model):</para>
    /// <list type="bullet">
    ///   <item>
    ///     <description>
    ///     PORTA read: RA0/RA1 = newaction (host PB4/PB5), RA3 = ADB line in.
    ///     </description>
    ///   </item>
    ///   <item>
    ///     <description>
    ///     PORTA write: RA2 = ADB line out (inverted, open-drain).
    ///     </description>
    ///   </item>
    ///   <item>
    ///     <description>
    ///     PORTB write: RB2 = CB1 (serial shift clock to VIA1), RB3 = CB2 (serial data,
    ///     bidirectional), RB4 = IRQ to VIA1 PB3 (inverted — RB4 low asserts IRQ).
    ///     </description>
    ///   </item>
    ///   <item>
    ///     <description>
    ///     PORTB read: RB3 = CB2 data in (host → modem).
    ///     </description>
    ///   </item>
    /// </list>
    ///
    /// <para><b>Pin ↔ byte bridge</b>. The host VIA shift register exchanges whole bytes,
    /// while the firmware exchanges individual bits on CB1/CB2. Direction is taken from the
    /// PIC's RB3 (CB2) TRIS bit — the firmware drives CB2 as an OUTPUT when sending a byte to
    /// the host and configures it as an INPUT when receiving:</para>
    /// <list type="bullet">
    ///   <item>
    ///     <description>
    ///     CB2 is OUTPUT → on each CB1 rising edge sample the firmware's CB2-out bit (MSB
    ///     first); after 8 bits raise <see cref="AppleADBModem.OnDataToHost"/> with the byte.
    ///     </description>
    ///   </item>
    ///   <item>
    ///     <description>
    ///     CB2 is INPUT → present the next bit (MSB first) of a queued host byte on CB2-in at
    ///     each CB1 rising edge so the firmware reads it on its following PORTB read.
    ///     </description>
    ///   </item>
    /// </list>
    ///
    /// <para><b>Bit-level ADB device traffic.</b> The firmware bit-bangs the ADB BUS itself on
    /// RA2 (out) / RA3 (in) at the line-timing level. RA2 transitions are pushed into
    /// <see cref="ADBBus.LineChangeW"/> (the line-level receive state machine, a port of MAME
    /// <c>macadb.cpp</c>'s <c>adb_linechange_w</c>), which decodes the attention / sync / 8 command
    /// bits, and on a TALK to the keyboard (addr 2) / mouse (addr 3) drives the device's response
    /// back onto the line; that response is reflected onto RA3 via <c>ADBBus.OnDataLineChanged</c>.
    /// The timebase is <b>1 ADB tick = 1 PIC instruction step</b> (the PIC core runs at ~the
    /// 342S0440's clock, matching the 2 MHz timebase ADBBus's pulse-width thresholds were derived
    /// for). This is the LLE path that carries real keyboard/mouse traffic to/from the System.</para>
    /// </remarks>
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

        // ── Output-pin shadows for level-change / edge detection. ──
        private bool _cb1Out;           // RB2 last driven CB1 level
        private bool _cb2IsOutput;      // true when RB3 TRIS = output (firmware driving CB2)
        private bool _havePortB;        // a PORTB write has occurred (shadows valid)

        // ── Modem → host byte assembly (CB2 output sampled on CB1 rising edges). ──
        private byte _txByte;           // byte being shifted out to the host, MSB first
        private int _txBits;            // number of bits assembled so far (0..7)

        // ── Host → modem byte feed (host byte presented on CB2-in, MSB first). ──
        private readonly byte[] _rxQueue = new byte[8]; // pending host bytes (ring)
        private int _rxHead;            // dequeue index
        private int _rxTail;            // enqueue index
        private int _rxCount;           // bytes pending
        private byte _rxByte;           // byte currently being fed out bit-by-bit (HLE-base fallback only)
        private int _rxBits;            // bits of _rxByte already presented (0..8)
        private bool _rxActive;         // a byte is mid-feed
        private int _txInBits;          // FAITHFUL host→fw path: bits pulled from the VIA SR so far (0..7)
        private byte _txInByte;         // DIAG: the host command byte being reassembled (MSB first)

        // ── DIAG: host↔firmware bridge traffic counters (compare real-rate vs over-tick to find why
        //    the firmware idles instead of polling at the real PIC rate). Zero-cost increments. ──
        /// <summary>DIAG: count of whole bytes the host VIA shifted to the firmware (OnByteFromHost).</summary>
        public long DbgHostBytes;
        /// <summary>DIAG: the last whole command byte the host shifted to the firmware (the real command, MSB first).</summary>
        public byte DbgLastHostCommand;
        /// <summary>DIAG: count of whole bytes the firmware shifted to the host (RaiseDataToHost).</summary>
        public long DbgHostBytesOut;
        /// <summary>DIAG: count of CB1 rising edges (the host/firmware serial shift clock).</summary>
        public long DbgCb1Rising;
        /// <summary>DIAG: count of newaction (RA0/RA1) changes the host drove via VIA1 PB4/PB5.</summary>
        public long DbgNewActionChanges;
        /// <summary>DIAG: last newaction value (0..3) the host drove.</summary>
        public byte DbgLastNewAction;

        /// <summary>
        /// Faithful bit-level modem→host shift clock: raised once per CB1 active (rising) edge while the
        /// firmware drives CB2 as an output. The machine wires this to the VIA1 SR external-clock input.
        /// When subscribed, this is the delivery path; the legacy whole-byte <see cref="AppleADBModem.OnDataToHost"/>
        /// is still raised (harmless if unsubscribed) so direct unit tests and the HLE base keep working.
        /// </summary>
        public event AdbShiftBitToHost? OnShiftBitToHost;

        /// <summary>
        /// Live host→firmware pull (see <see cref="AdbPullHostBit"/>): wired to the VIA1 SR external shift-out.
        /// When subscribed, the host VIA's SR mode discriminates send vs receive on every firmware CB1 edge and
        /// the firmware reads the host's command bits straight off the VIA shift register — replacing the
        /// out-of-band whole-byte RX queue (which could never tell send from receive on the wired-AND port).
        /// </summary>
        public event AdbPullHostBit? OnPullHostBit;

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
        /// <param name="lineHigh">True when the line is high (idle / released), false when pulled low.</param>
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

            _cb1Out = false;
            _cb2IsOutput = false;
            _havePortB = false;

            _txByte = 0;
            _txBits = 0;

            _rxHead = 0;
            _rxTail = 0;
            _rxCount = 0;
            _rxByte = 0;
            _rxBits = 0;
            _rxActive = false;
            _txInBits = 0;
            _txInByte = 0;
        }

        /// <summary>
        /// Drive the firmware's CB2-in (RB3) from the host VIA1's CB2 OUTPUT line — the bidirectional
        /// CB2 data line the firmware samples in its receive loop (PORTB read RB3). This is the
        /// VIA→modem direction MAME wires as <c>via1.cb2_handler → adbmodem::set_via_data</c>.
        /// </summary>
        /// <remarks>
        /// <para>MAME RACE-FIX (adbmodem.cpp set_via_data): on fast CPUs like the IIci, the 68k can write
        /// the VIA ACR (driving the CB2/data line high) before the PIC has sampled the final shifted bit,
        /// which made TALK commands land on register 1 instead of 0 — the device then reports "no data"
        /// wrongly and the InitADB device-scan never settles. The fix: only latch the VIA's CB2 level when
        /// the LAST CB1 the PIC drove was 0 (the VIA transmits on the clock's falling edge), so a CB2
        /// change arriving while CB1 is high is ignored until the PIC's sampling phase. <c>_cb1Out</c> is
        /// our shadow of the PIC's RB2/CB1 output (set in <see cref="WritePort"/>), == MAME m_last_via_clock.</para>
        /// </remarks>
        /// <param name="level">The VIA1 CB2 output level (true = high).</param>
        public void SetVia1Cb2(bool level)
        {
            if (!_cb1Out)
            {
                _cb2In = level;
            }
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
        /// Accept a byte the host VIA shifted out, queuing it to be fed to the firmware
        /// bit-by-bit on CB2-in as the firmware clocks CB1.
        /// </summary>
        /// <param name="data">
        /// The byte the host just shifted out of VIA1's shift register.
        /// </param>
        public override void OnByteFromHost(byte data)
        {
            DbgHostBytes++;
            if (_rxCount < _rxQueue.Length)
            {
                _rxQueue[_rxTail] = data;
                _rxTail = (_rxTail + 1) % _rxQueue.Length;
                _rxCount++;
            }
            // If nothing is mid-feed, prime the next byte so the first input CB1 edge presents it.
            if (!_rxActive)
            {
                LoadNextRxByte();
            }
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
                // RB3 = CB2 data in (host → modem).
                return (byte)(_cb2In ? 0x08 : 0x00);
            }
            return 0x00;
        }

        /// <summary>
        /// Observe the firmware driving PORTA/PORTB and translate the pin changes into the
        /// byte-level host events (data-to-host, IRQ) and the ADB line out.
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
            bool cb2Out = (value & 0x08) != 0;  // RB3 driven level (valid only when RB3 is output)
            bool irq = (value & 0x10) == 0;     // RB4 inverted — IRQ asserted when RB4 low
            _cb2IsOutput = (trisMask & 0x08) == 0; // RB3 TRIS 0 = output (firmware drives CB2)

            // IRQ → VIA1 PB3 (active low), only on a real change (DriveIrq de-dups).
            DriveIrq(irq);

            // Detect a CB1 rising edge — the serial shift clock.
            bool cb1Rising = _havePortB && !_cb1Out && cb1;
            _cb1Out = cb1;
            _havePortB = true;

            if (!cb1Rising)
            {
                return;
            }
            DbgCb1Rising++;

            // Sender vs receiver is decided by the HOST VIA's shift-register MODE, NOT by the PIC port
            // direction: the GI NMOS PIC1654S is a wired-AND port (no real TRIS — _cb2IsOutput is always
            // "output"), so it cannot tell us which way CB2 is flowing. The host knows: it puts its SR in
            // shift-OUT mode to send a command (firmware RECEIVES, function_011) and shift-IN mode to read a
            // reply (firmware SENDS, function_009). OnPullHostBit returns the next host SR bit when the VIA is
            // shifting out, or -1 when it is not.
            if (OnPullHostBit != null)
            {
                int hostBit = OnPullHostBit();
                if (hostBit >= 0)
                {
                    // Firmware is RECEIVING: present the host's command bit (live off the VIA SR) on CB2-in so
                    // the firmware samples the REAL byte the host shifted out (not the idle-high line = 0xFF).
                    _cb2In = hostBit != 0;
                    // DIAG: reassemble the byte (MSB first, as pulled) so a test can compare the EXACT command
                    // the host sent against what the firmware bit-bangs / ADBBus decodes (alignment check).
                    _txInByte = (byte)((_txInByte << 1) | (hostBit != 0 ? 1 : 0));
                    if (++_txInBits >= 8)
                    {
                        _txInBits = 0;
                        DbgHostBytes++;
                        DbgLastHostCommand = _txInByte;
                        _txInByte = 0;
                    }
                }
                else
                {
                    // Firmware is SENDING (function_009): push its CB2 bit into the host VIA SR (ExternalShift
                    // InBit — the VIA completes the byte + fires its SR IRQ on the 8th edge) and assemble the
                    // whole byte for the HLE-base / direct-test surface.
                    OnShiftBitToHost?.Invoke(cb2Out);
                    _txInBits = 0;
                    _txByte = (byte)((_txByte << 1) | (cb2Out ? 1 : 0));
                    _txBits++;
                    if (_txBits >= 8)
                    {
                        DbgHostBytesOut++;
                        RaiseDataToHost(_txByte);
                        _txByte = 0;
                        _txBits = 0;
                    }
                }
                return;
            }

            // ── Fallback (no live pull wired — HLE base / direct unit tests): the legacy TRIS-driven model. ──
            if (_cb2IsOutput)
            {
                // Firmware is SENDING: shift this CB2 bit into the host VIA SR + assemble the whole byte.
                OnShiftBitToHost?.Invoke(cb2Out);
                _txByte = (byte)((_txByte << 1) | (cb2Out ? 1 : 0));
                _txBits++;
                if (_txBits >= 8)
                {
                    DbgHostBytesOut++;
                    RaiseDataToHost(_txByte);
                    _txByte = 0;
                    _txBits = 0;
                }
            }
            else
            {
                // Firmware is RECEIVING: present the next bit of the queued host byte on CB2-in.
                if (!_rxActive)
                {
                    LoadNextRxByte();
                }
                if (_rxActive)
                {
                    _cb2In = ((_rxByte >> (7 - _rxBits)) & 0x01) != 0;
                    _rxBits++;
                    if (_rxBits >= 8)
                    {
                        _rxActive = false;
                        LoadNextRxByte();
                    }
                }
            }
        }

        /// <summary>
        /// Dequeue the next pending host byte into the bit-feed register, if any.
        /// </summary>
        private void LoadNextRxByte()
        {
            if (_rxCount > 0)
            {
                _rxByte = _rxQueue[_rxHead];
                _rxHead = (_rxHead + 1) % _rxQueue.Length;
                _rxCount--;
                _rxBits = 0;
                _rxActive = true;
            }
        }

        #endregion Private methods — PIC port hooks
    }
}
