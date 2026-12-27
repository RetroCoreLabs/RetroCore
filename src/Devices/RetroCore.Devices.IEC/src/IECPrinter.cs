//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Printing;
using RetroCore.Buses.IEC;

namespace RetroCore.Devices.IEC
{
    /// <summary>
    /// Raised when the printer completes a line (on a carriage return).
    /// </summary>
    /// <param name="line">
    /// The finished text line.
    /// </param>
    public delegate void PrinterLinePrinted(string line);

    /// <summary>
    /// A Commodore MPS-803 dot-matrix printer on the IEC bus (device 4-7): the bus side of the
    /// printer, with the printer model (<see cref="CommodoreMpsPrinter"/>) and its outputs behind it.
    /// </summary>
    /// <remarks>
    /// <para>Like <see cref="IECDiskDrive"/>, the byte-level CLK/DATA handshake that delivers bytes
    /// over the wired-OR bus is the protocol-FSM layer; the logical <see cref="AcceptByte"/> entry
    /// point here is what that FSM (or a KERNAL trap) feeds. The secondary address selects the
    /// character set: 0 = upper case / graphics, 7 = lower case / business (MPS-803 user's guide,
    /// p.22 and p.24).</para>
    /// <para><b>The three layers.</b> This class is the port: it hands every byte to
    /// <see cref="Printer"/> (<see cref="PortPrinter"/>, port id <c>iecN</c>), which feeds the
    /// MPS-803 model and the outputs. On the IEC bus the printer is the device itself, so the model
    /// cannot be changed (<see cref="PortPrinter.ModelFixed"/>). A <c>CLOSE</c> of the printer's
    /// channel ends the print job.</para>
    /// <para><b>No idle end while a channel is open.</b> A computer that sent an <c>OPEN</c>
    /// (F0h + channel) will send a <c>CLOSE</c>, so between the two a pause does not end the job
    /// (<see cref="PortPrinter.IdleMilliseconds"/> is 0 until the CLOSE or a reset). The case
    /// that needs it: the GEOS printer driver "MPS-803" opens channel 7 for a page and, after the
    /// first line, runs at least 5.64 million 6502 cycles of its own before the next byte
    /// (measured on the driver's code), longer than the 5 second idle time at 1 MHz; cut there,
    /// the rest of the page would start a new sheet. BASIC's <c>OPEN 4,4</c> puts no OPEN on the
    /// bus (C64 KERNAL, F3D9h: with a file name of length 0 the serial OPEN returns before its
    /// LISTEN), so for it the idle time ends a job as before. This rule is ours, not the
    /// printer's: the printer has no print jobs.</para>
    /// <para>The text members (<see cref="Lines"/>, <see cref="Segments"/>, <see cref="Mode"/>,
    /// <see cref="ToPdf"/>) read the model, so the printer window and the <c>machine.print.*</c>
    /// commands see what they always saw.</para>
    /// </remarks>
    public sealed class IECPrinter : IecSerialDevice, IPrinterDevice
    {
        // ── Fields ──

        private readonly CommodoreMpsPrinter _model;
        private readonly PortPrinter _port;

        private bool _imListener;

        // True from an OPEN of a printer channel to its CLOSE; while it is, the port's idle time is
        // switched off and its setting is kept here (see the class remarks).
        private bool _channelOpen;
        private int _idleMillisecondsKept;

        // ── Events ──

        /// <summary>
        /// Raised when a line is finished (carriage return received).
        /// </summary>
        public event PrinterLinePrinted? OnLinePrinted;

        /// <inheritdoc/>
        public event PrinterLineHandler? LinePrinted;

        // ── Constructors ──

        /// <summary>
        /// Builds an IEC printer at the given address (4-7).
        /// </summary>
        /// <param name="deviceNumber">
        /// IEC bus address (4-7 for printers).
        /// </param>
        public IECPrinter(int deviceNumber = 4) : base(deviceNumber)
        {
            _model = new CommodoreMpsPrinter();
            _port = new PortPrinter("iec" + deviceNumber, "IEC printer (device " + deviceNumber + ")", PrinterConnection.CommodoreIec, _model)
            {
                ModelFixed = true,
            };
            _model.LinePrinted += OnModelLinePrinted;
        }

        /// <summary>
        /// Builds an IEC printer whose idle time is measured on a clock of the caller's, for tests.
        /// </summary>
        /// <param name="deviceNumber">
        /// IEC bus address (4-7 for printers).
        /// </param>
        /// <param name="clock">
        /// The clock, in milliseconds.
        /// </param>
        public IECPrinter(int deviceNumber, PrinterClock clock) : base(deviceNumber)
        {
            _model = new CommodoreMpsPrinter();
            _port = new PortPrinter("iec" + deviceNumber, "IEC printer (device " + deviceNumber + ")", PrinterConnection.CommodoreIec, _model, clock)
            {
                ModelFixed = true,
            };
            _model.LinePrinted += OnModelLinePrinted;
        }

        // ── Properties ──

        /// <inheritdoc/>
        public string Name => _port.Name;

        /// <summary>
        /// Gets the printer behind the bus: the MPS-803 model, its outputs and its print jobs.
        /// </summary>
        public PortPrinter Printer => _port;

        /// <summary>
        /// Gets the MPS-803 printer model.
        /// </summary>
        public CommodoreMpsPrinter Model => _model;

        /// <summary>
        /// Gets the current character set / mode.
        /// </summary>
        public PrinterMode Mode => _model.Mode;

        /// <summary>
        /// Gets a value indicating whether the printer is in MPS bit image (dot-matrix graphics) mode.
        /// </summary>
        public bool BitImageActive => _model.BitImageActive;

        /// <summary>
        /// Gets the completed text lines so far.
        /// </summary>
        public IReadOnlyList<string> Lines => _model.Lines;

        /// <summary>
        /// Gets the captured printout as ordered segments (text lines + bit image strips), for
        /// rendering.
        /// </summary>
        public IReadOnlyList<PrinterSegment> Segments => _model.Segments;

        // ── Public methods ──

        /// <summary>
        /// Selects the printer mode from the IEC secondary address used when the host opened the
        /// channel (0 = upper case / graphics, 7 = lower case / business).
        /// </summary>
        /// <param name="secondary">
        /// The secondary address.
        /// </param>
        public void SelectChannel(int secondary)
        {
            _model.SelectChannel(secondary);
        }

        /// <summary>
        /// Feeds one byte from the guest's CHROUT stream to the printer.
        /// </summary>
        /// <param name="value">
        /// The byte sent to the printer.
        /// </param>
        public void AcceptByte(byte value)
        {
            _port.Receive(value);
        }

        /// <summary>
        /// Feeds a run of bytes from the guest.
        /// </summary>
        /// <param name="bytes">
        /// The bytes to print.
        /// </param>
        public void AcceptBytes(byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                AcceptByte(bytes[i]);
            }
        }

        /// <summary>
        /// Gets the captured output as plain text.
        /// </summary>
        /// <returns>
        /// The text, lines joined with newlines (including any unterminated current line).
        /// </returns>
        public string GetText() => _model.GetText();

        /// <summary>
        /// Renders the captured output, text lines and bit image strips in print order, to a
        /// single-page PDF document.
        /// </summary>
        /// <returns>
        /// The PDF bytes.
        /// </returns>
        public byte[] ToPdf() => _model.ToPdf();

        /// <summary>
        /// Clears all captured output.
        /// </summary>
        public void Clear()
        {
            _model.Clear();
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            base.Reset();
            _port.Flush();
            ReleaseJobHold();
            Clear();
            _model.ResetMode();
            _imListener = false;
        }

        // ── Protected methods ──

        /// <inheritdoc/>
        protected override void OnCommand(IECCommandInfo command)
        {
            switch (command.Command)
            {
                case IECCommand.Listen:
                    if (command.Address == DeviceNumber)
                    {
                        _imListener = true;
                        BecomeListener();
                    }
                    else
                    {
                        _imListener = false;
                        StopListening();
                    }
                    break;

                case IECCommand.Unlisten:
                    _imListener = false;
                    StopListening();
                    break;

                case IECCommand.Open:
                    // The secondary address selects the character set (0 = graphics, 7 = business),
                    // and from here to the CLOSE a pause does not end the print job.
                    if (_imListener)
                    {
                        SelectChannel(command.Address);
                        HoldJobUntilClose();
                    }
                    break;

                case IECCommand.Secondary:
                    // The secondary address selects the character set (0 = graphics, 7 = business).
                    if (_imListener)
                    {
                        SelectChannel(command.Address);
                    }
                    break;

                case IECCommand.Close:
                    // CLOSE of the printer's channel: the print job is over.
                    if (_imListener)
                    {
                        _port.PortClosed();
                        ReleaseJobHold();
                    }
                    break;
            }
        }

        /// <inheritdoc/>
        protected override void OnDataReceived(byte data, bool eoi)
        {
            AcceptByte(data);
        }

        /// <inheritdoc/>
        protected override bool OnTalkByte(out byte data, out bool eoi)
        {
            // The printer is a listener-only device; it has nothing to talk.
            data = 0;
            eoi = false;
            return false;
        }

        // ── Private methods ──

        // A channel was opened: the idle time is switched off until ReleaseJobHold. A job that was
        // already left alone for the idle time ends first, so the new printout does not join it.
        private void HoldJobUntilClose()
        {
            if (_channelOpen)
            {
                return;
            }
            _port.CheckIdle();
            _channelOpen = true;
            _idleMillisecondsKept = _port.IdleMilliseconds;
            _port.IdleMilliseconds = 0;
        }

        // The channel was closed, or the printer reset: the idle time counts again.
        private void ReleaseJobHold()
        {
            if (!_channelOpen)
            {
                return;
            }
            _channelOpen = false;
            _port.IdleMilliseconds = _idleMillisecondsKept;
        }

        // The model finished a text line: pass it on through both events.
        private void OnModelLinePrinted(string line)
        {
            OnLinePrinted?.Invoke(line);
            LinePrinted?.Invoke(line);   // machine-agnostic IPrinterDevice surface
        }
    }
}
