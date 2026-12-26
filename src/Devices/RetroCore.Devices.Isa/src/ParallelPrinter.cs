//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Source for this device: IBM Personal Computer Technical Reference, 6025008, August 1981
// (bitsavers: pdf/ibm/pc/pc/6025008_PC_Technical_Reference_Aug81.pdf), the section
// "IBM 80 CPS Matrix Printer":
//  - p.2-71 and 2-72, tables 8 and 9: the DIP switches and their factory settings.
//  - p.2-73: "Data transfer rate: 1000 CPS (max.)"; "Handshaking: ACKNLG or BUSY signals".
//  - p.2-74 to 2-76, table 10: the interface signals (STROBE, DATA 1-8, ACKNLG "Approx. 5us
//    pulse", BUSY, PE, SLCT, AUTO FEED XT, INIT "more than 50us", ERROR, SLCT IN).
//  - p.2-77, figure 18: the timing of BUSY, ACKNLG, DATA and STROBE.
//

using System;
using RetroCore.Abstractions.Printing;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Devices.Isa
{
    /// <summary>
    /// The levels of the five lines a printer drives back to the computer, each true while the
    /// wire is HIGH.
    /// </summary>
    [Flags]
    public enum ParallelPrinterLines
    {
        /// <summary>
        /// No line is high.
        /// </summary>
        None = 0,

        /// <summary>
        /// +BUSY (pin 11): high while the printer cannot take data.
        /// </summary>
        Busy = 1,

        /// <summary>
        /// -ACKNLG (pin 10): high at rest, low for about 5 us when a byte has been taken.
        /// </summary>
        Acknowledge = 2,

        /// <summary>
        /// +PE (pin 12): high when the printer is out of paper.
        /// </summary>
        PaperEnd = 4,

        /// <summary>
        /// +SLCT (pin 13): high while the printer is selected (on line).
        /// </summary>
        Select = 8,

        /// <summary>
        /// -ERROR (pin 15): high at rest, low on paper end, off line or an error.
        /// </summary>
        Error = 16,
    }

    /// <summary>
    /// Raised when a line the printer drives changes level.
    /// </summary>
    public delegate void ParallelPrinterLinesChanged();

    /// <summary>
    /// The printer at the end of a parallel printer cable: the interface of the IBM 80 CPS Matrix
    /// Printer, with every byte it takes going to the printer behind it (<see cref="Capture"/>: the
    /// printer model, its outputs and the text the host shows in its printer window).
    /// </summary>
    /// <remarks>
    /// <para><b>The handshake</b> (Technical Reference p.2-74 and figure 18, p.2-77):</para>
    /// The steps:
    ///  - STROBE going low reads the data in and raises BUSY.
    ///  - When the byte is taken, ACKNLG goes low for about 5 us; BUSY goes low at its end.
    ///  - The book gives no time from STROBE to ACKNLG. Its "Data transfer rate: 1000 CPS (max.)"
    ///    (p.2-73) is taken as the length of one handshake: ACKNLG starts 995 us after the STROBE
    ///    edge and ends 1 ms after it, so the printer takes bytes at its top rate. A reading,
    ///    listed in Nuget/BUGS.md ("Parallel printer").
    /// <para><b>The clock.</b> One clock is 5 us, the length of the ACKNLG pulse, so both
    /// times above are whole clocks (199 and 200). The printer's own controller clock is not in
    /// the book. The printer sleeps between bytes (<see cref="IWakeableDevice"/>) and counts the
    /// clocks it slept, so the INIT pulse is measured to the clock.</para>
    /// <para><b>The switches</b> (tables 8 and 9), at their factory settings: SLCT IN is fixed
    /// inside the printer (switch 1-8 on), so the SLCT IN wire is not looked at; AUTO FEED XT is
    /// taken from the wire (switch 2-3 off); CR prints without a line feed (switch 1-2 on).</para>
    /// <para><b>The other lines.</b> The printer is on line with paper: SLCT high, PE low,
    /// ERROR high. Paper end, off line and error states are not modelled.</para>
    /// <para><b>INIT</b> (p.2-75): while it is low the printer is reset; a byte being taken is
    /// dropped and BUSY and ACKNLG go back to rest. The book asks for a pulse of more than 50 us.
    /// The text already handed to the capture stays there: the printer's own print buffer, which
    /// INIT clears, is not modelled (BUGS row).</para>
    /// <para><b>Not the shared Centronics code.</b> The simpler Centronics ports (Tiki-100, Dragon,
    /// BBC) use the shared <see cref="CentronicsPort"/>, which takes a byte on a strobe edge and
    /// answers at once. This printer keeps its own handshake because its manual times it: BUSY and
    /// ACKNLG in 5 us clocks on the scheduler, INIT width, and the cases below that fail loudly.</para>
    /// <para><b>What fails loudly</b> (<see cref="NotSupportedException"/>, "not modeled yet"),
    /// because the book does not say what the printer does:</para>
    /// The cases:
    ///  - STROBE going low while BUSY is high ("Data transfer must not be carried out by ignoring
    ///    the ACKNLG or BUSY signal", p.2-76, note 4).
    ///  - STROBE going low while INIT is low.
    ///  - STROBE still low when ACKNLG is due.
    ///  - A byte strobed in while AUTO FEED XT is low: the book says only that the paper "is
    ///    automatically fed one line after printing", not which bytes start a print.
    ///  - INIT low for less than 50 us.
    /// </remarks>
    public sealed class ParallelPrinter : IWakeableDevice
    {
        // ── Fields ──

        private readonly PortPrinter _capture;

        // The wake the scheduler hands over (null while the printer is not on a scheduler).
        private DeviceWake? _wake;

        // Clocks counted since the printer was built: every clock, slept or not.
        private long _clock;

        // The inputs, true while the line is at its active level.
        private bool _strobe;
        private bool _autoFeed;
        private bool _init;

        // The data lines, and the byte the last STROBE read in.
        private byte _dataLines;
        private byte _taken;

        // Where the handshake is, and the clocks until its next step.
        private HandshakeStep _step;
        private long _countdown;

        // The clock INIT went low on.
        private long _initSince;

        // ── Constants ──

        /// <summary>
        /// The printer's clock: one clock is 5 us, the length of the ACKNLG pulse (p.2-74).
        /// </summary>
        public const double ClockHz = 200_000;

        /// <summary>
        /// The clocks from the STROBE edge to the start of ACKNLG: 995 us (see the class remarks).
        /// </summary>
        public const int ClocksToAcknowledge = 199;

        /// <summary>
        /// The clocks ACKNLG stays low: about 5 us (p.2-74).
        /// </summary>
        public const int AcknowledgeClocks = 1;

        /// <summary>
        /// The shortest INIT pulse the printer is specified for, in clocks: more than 50 us (p.2-75).
        /// </summary>
        public const int MinimumInitClocks = 10;

        // ── Events ──

        /// <summary>
        /// Raised when BUSY or ACKNLG changes level.
        /// </summary>
        public event ParallelPrinterLinesChanged? LinesChanged;

        // ── Constructors ──

        /// <summary>
        /// Builds a printer that is on line, with paper, at rest, with port id <c>parallel</c>.
        /// </summary>
        /// <param name="name">
        /// The name the host's printer window shows.
        /// </param>
        public ParallelPrinter(string name)
            : this("parallel", name)
        {
        }

        /// <summary>
        /// Builds a printer that is on line, with paper, at rest, behind which sits the plain text
        /// printer model until the machine's printer settings pick another.
        /// </summary>
        /// <param name="portId">
        /// The port's short id for settings and file names (for example <c>parallel1</c>).
        /// </param>
        /// <param name="name">
        /// The name the host's printer window shows.
        /// </param>
        public ParallelPrinter(string portId, string name)
        {
            _capture = PortPrinter.WithTextPrinter(portId, name, PrinterConnection.Parallel);
        }

        // ── Properties ──

        /// <summary>
        /// Gets the printer behind the interface: the printer model, its outputs, and what it has
        /// printed as text.
        /// </summary>
        public PortPrinter Capture => _capture;

        /// <summary>
        /// Gets the clocks the printer has counted.
        /// </summary>
        public long Clocks => _clock;

        // ── Public methods ──

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// At rest there is nothing to do until a line from the computer changes, which wakes the
        /// printer. During a handshake the clocks before the next step only count.
        /// </remarks>
        public long ClocksUntilWork()
        {
            if (_step == HandshakeStep.Rest)
            {
                return IWakeableDevice.NoWorkUntilWoken;
            }
            return _countdown - 1;
        }

        /// <inheritdoc/>
        /// <exception cref="NotSupportedException">
        /// Thrown when ACKNLG is due while STROBE is still low.
        /// </exception>
        public void Clock(in SchedulerTick tick)
        {
            long clocks = tick.Clocks;
            while (clocks > 0)
            {
                if (_step == HandshakeStep.Rest)
                {
                    _clock += clocks;
                    return;
                }
                long step = clocks < _countdown ? clocks : _countdown;
                _countdown -= step;
                _clock += step;
                clocks -= step;
                if (_countdown == 0)
                {
                    NextStep();
                }
            }
        }

        /// <summary>
        /// Reads the lines the printer drives, after bringing the printer up to this moment.
        /// </summary>
        /// <returns>
        /// The lines that are high.
        /// </returns>
        public ParallelPrinterLines ReadLines()
        {
            _wake?.Invoke();
            return PeekLines();
        }

        /// <summary>
        /// Reads the lines the printer drives without waking it (for a debugger, and from inside
        /// the printer's own clock).
        /// </summary>
        /// <returns>
        /// The lines that are high.
        /// </returns>
        public ParallelPrinterLines PeekLines()
        {
            // On line with paper: SLCT high, PE low, ERROR high (class remarks).
            ParallelPrinterLines lines = ParallelPrinterLines.Select | ParallelPrinterLines.Error;
            if (_step != HandshakeStep.Rest)
            {
                lines |= ParallelPrinterLines.Busy;
            }
            if (_step != HandshakeStep.Acknowledging)
            {
                lines |= ParallelPrinterLines.Acknowledge;
            }
            return lines;
        }

        /// <summary>
        /// Sets the eight data lines (DATA 1-8, pins 2-9 of the adapter).
        /// </summary>
        /// <param name="value">
        /// The byte on the lines, a 1 bit being a high line.
        /// </param>
        public void SetData(byte value)
        {
            // The lines are read only when STROBE goes low, so nothing moves with time here.
            _dataLines = value;
        }

        /// <summary>
        /// Sets the four control lines from the computer, each true while it is at its active
        /// (low) level, after bringing the printer up to this moment.
        /// </summary>
        /// <param name="strobe">
        /// True while -STROBE is low.
        /// </param>
        /// <param name="autoFeed">
        /// True while -AUTO FEED XT is low.
        /// </param>
        /// <param name="init">
        /// True while -INIT is low.
        /// </param>
        /// <param name="selectIn">
        /// True while -SLCT IN is low (not looked at: switch 1-8 fixes it inside the printer).
        /// </param>
        /// <exception cref="NotSupportedException">
        /// Thrown for the cases the class remarks list.
        /// </exception>
        public void SetControl(bool strobe, bool autoFeed, bool init, bool selectIn)
        {
            _wake?.Invoke();
            _autoFeed = autoFeed;
            // selectIn is not looked at: switch 1-8 fixes SLCT IN inside the printer.

            if (init != _init)
            {
                if (init)
                {
                    _initSince = _clock;
                    _init = true;
                    if (_step != HandshakeStep.Rest)
                    {
                        // Reset to the initial state: the byte being taken is dropped.
                        _step = HandshakeStep.Rest;
                        _countdown = 0;
                        LinesChanged?.Invoke();
                    }
                }
                else
                {
                    long width = _clock - _initSince;
                    _init = false;
                    if (width < MinimumInitClocks)
                    {
                        throw new NotSupportedException("Parallel printer: not modeled yet: an INIT pulse of " + (width * 5)
                            + " us; the printer asks for more than 50 us (IBM PC Technical Reference p.2-75) and what a shorter one does is not in the book.");
                    }
                }
            }

            bool falling = strobe && !_strobe;
            _strobe = strobe;
            if (!falling)
            {
                return;
            }
            if (_init)
            {
                throw new NotSupportedException("Parallel printer: not modeled yet: STROBE while INIT is low; what the printer does then is not in the book.");
            }
            if (_step != HandshakeStep.Rest)
            {
                throw new NotSupportedException("Parallel printer: not modeled yet: STROBE while BUSY is high (IBM PC Technical Reference p.2-76, note 4:"
                    + " data must not be sent ignoring ACKNLG or BUSY); what the printer does then is not in the book.");
            }
            if (_autoFeed)
            {
                throw new NotSupportedException("Parallel printer: not modeled yet: a byte sent with AUTO FEED XT low; the book (p.2-75) does not say"
                    + " which bytes start the print the line feed follows.");
            }
            _taken = _dataLines;
            _step = HandshakeStep.Busy;
            _countdown = ClocksToAcknowledge;
            LinesChanged?.Invoke();
        }

        // ── Private methods ──

        // The countdown of the current step ran out: ACKNLG starts (the byte is taken), or ends
        // together with BUSY.
        private void NextStep()
        {
            if (_step == HandshakeStep.Busy)
            {
                if (_strobe)
                {
                    throw new NotSupportedException("Parallel printer: not modeled yet: STROBE still low when ACKNLG is due; the book does not say what the printer does.");
                }
                _capture.Receive(_taken);
                _step = HandshakeStep.Acknowledging;
                _countdown = AcknowledgeClocks;
            }
            else
            {
                _step = HandshakeStep.Rest;
                _countdown = 0;
            }
            LinesChanged?.Invoke();
        }

        // ── Nested types ──

        // The steps of one handshake.
        private enum HandshakeStep
        {
            // BUSY low, ACKNLG high: ready for a byte.
            Rest,

            // BUSY high, ACKNLG high: the byte is being taken.
            Busy,

            // BUSY high, ACKNLG low: the byte has been taken.
            Acknowledging,
        }
    }
}
