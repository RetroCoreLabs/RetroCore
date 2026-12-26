//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// Which end of the strobe pulse the printer takes the byte on the data lines at.
    /// </summary>
    public enum CentronicsStrobeEdge
    {
        /// <summary>
        /// When the strobe becomes active (the -STROBE pin goes LOW).
        /// </summary>
        Start,

        /// <summary>
        /// When the strobe ends (the -STROBE pin goes back HIGH), and only for a pulse whose start
        /// the port saw.
        /// </summary>
        End,
    }

    /// <summary>
    /// Raised when the printer has taken a byte and answers on its acknowledge line.
    /// </summary>
    public delegate void CentronicsAcknowledgeHandler();

    /// <summary>
    /// The printer end of a simple Centronics printer cable: eight data lines, the strobe, the busy
    /// line and the acknowledge pulse, with the printer (<see cref="Printer"/>) behind them.
    /// </summary>
    /// <remarks>
    /// <para>The machine's own wiring (which chip pins drive the data lines and the strobe, and
    /// where busy and acknowledge go back to) stays in the machine; it sets <see cref="Data"/>
    /// and calls <see cref="SetStrobe"/> with the strobe's level, and this class does the part
    /// every such port shares: watching the strobe for the edge the printer takes the byte on,
    /// handing the byte to the printer, and answering with an acknowledge.</para>
    /// <para><b>Strobe.</b> A level that does not change is no strobe: the byte is taken only on
    /// a change of level, at the end <see cref="TakesByteOn"/> names. With
    /// <see cref="CentronicsStrobeEdge.End"/>, only a pulse whose start the port saw prints, so a
    /// strobe held active from power on does not print a byte when it ends.</para>
    /// <para><b>Busy and acknowledge.</b> The printer is never busy (<see cref="PortPrinter.IsReady"/>
    /// is always true), so <see cref="Busy"/> reads false and every byte taken is answered at once
    /// with <see cref="Acknowledged"/>. A machine whose port does not use the acknowledge line
    /// does not subscribe.</para>
    /// <para>A printer whose own handshake is timed to its manual (the IBM PC printer behind the
    /// PC/AT's parallel card, with BUSY and ACKNLG times in microseconds) does not use this class.</para>
    /// <para>Single-threaded: the machine's thread calls every member.</para>
    /// </remarks>
    public sealed class CentronicsPort
    {
        // ── Fields ──

        private readonly bool _strobeActiveFromReset;
        private readonly byte _dataFromReset;

        private bool _strobeActive;

        // True from a strobe start the port saw until the strobe ends.
        private bool _startSeen;

        // ── Events ──

        /// <summary>
        /// Raised after the printer took a byte and is ready for the next one: the printer's
        /// acknowledge pulse.
        /// </summary>
        public event CentronicsAcknowledgeHandler? Acknowledged;

        // ── Constructors ──

        /// <summary>
        /// Puts a printer on the cable, with the plain text printer model until the machine's
        /// printer settings choose another.
        /// </summary>
        /// <param name="portId">
        /// The port's id for settings, the <c>machine.print.setup</c> command and file names.
        /// </param>
        /// <param name="name">
        /// The printer's name, as the printer window shows it.
        /// </param>
        /// <param name="takesByteOn">
        /// The end of the strobe pulse the printer takes the byte at.
        /// </param>
        /// <param name="strobeActiveFromReset">
        /// The strobe's level from power on: true when the machine's pins hold it active.
        /// </param>
        /// <param name="dataFromReset">
        /// The data lines from power on.
        /// </param>
        public CentronicsPort(string portId, string name, CentronicsStrobeEdge takesByteOn, bool strobeActiveFromReset, byte dataFromReset)
        {
            TakesByteOn = takesByteOn;
            _strobeActiveFromReset = strobeActiveFromReset;
            _dataFromReset = dataFromReset;
            Printer = PortPrinter.WithTextPrinter(portId, name, PrinterConnection.Parallel);
            _strobeActive = strobeActiveFromReset;
            Data = dataFromReset;
        }

        // ── Properties ──

        /// <summary>
        /// Gets the printer on the cable: its model, its outputs and its pages.
        /// </summary>
        public PortPrinter Printer { get; }

        /// <summary>
        /// Gets the end of the strobe pulse the printer takes the byte at.
        /// </summary>
        public CentronicsStrobeEdge TakesByteOn { get; }

        /// <summary>
        /// Gets or sets the levels on the eight data lines, a 1 bit a HIGH line.
        /// </summary>
        public byte Data { get; set; }

        /// <summary>
        /// Gets a value indicating whether the strobe is active now.
        /// </summary>
        public bool StrobeActive => _strobeActive;

        /// <summary>
        /// Gets a value indicating whether the printer's busy line is HIGH: it cannot take a byte.
        /// </summary>
        public bool Busy => !Printer.IsReady;

        // ── Public methods ──

        /// <summary>
        /// Sets the strobe's level; on the edge <see cref="TakesByteOn"/> names, the printer takes
        /// the byte on the data lines.
        /// </summary>
        /// <param name="active">
        /// True while the strobe is active (the -STROBE pin LOW).
        /// </param>
        public void SetStrobe(bool active)
        {
            if (active == _strobeActive)
            {
                return;
            }
            _strobeActive = active;
            if (active)
            {
                _startSeen = true;
                if (TakesByteOn == CentronicsStrobeEdge.Start)
                {
                    Take();
                }
                return;
            }
            bool seen = _startSeen;
            _startSeen = false;
            if (TakesByteOn == CentronicsStrobeEdge.End && seen)
            {
                Take();
            }
        }

        /// <summary>
        /// Power-on reset: the lines go back to their levels from power on, and the print job in
        /// progress ends, so its outputs get all of it. The pages already printed stay.
        /// </summary>
        public void Reset()
        {
            _strobeActive = _strobeActiveFromReset;
            _startSeen = false;
            Data = _dataFromReset;
            Printer.Flush();
        }

        // ── Private methods ──

        // The printer takes the byte on the data lines and acknowledges it when it is ready again.
        private void Take()
        {
            Printer.Receive(Data);
            if (Printer.IsReady)
            {
                Acknowledged?.Invoke();
            }
        }
    }
}
