//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// The plain text printer model: printable ASCII in lines, nothing else. It keeps the text as
    /// lines for the printer window and lays it out on Letter pages for the outputs.
    /// </summary>
    /// <remarks>
    /// <para>This is a model of our own, not of a real printer, so no manual stands behind it; every
    /// value below is our choice. It is the model a parallel or serial port gets until a real
    /// printer language (Epson, HP LaserJet) is picked.</para>
    /// <para><b>The bytes.</b> A line feed (<c>0x0A</c>) finishes the current line; a carriage
    /// return (<c>0x0D</c>) is ignored, so a CR+LF pair (as CP/M list devices emit) gives exactly one
    /// line break. A form feed (<c>0x0C</c>) ends the page AND the print job (the job-end rule of
    /// the printer plan, decided 2026-11-16). Printable ASCII (<c>0x20</c>..<c>0x7E</c>) is added to
    /// the line; every other byte is dropped. Machines needing a richer character set (Commodore
    /// PETSCII) use their own model.</para>
    /// <para><b>The text view</b> (<see cref="Lines"/>, <see cref="GetText"/>, <see cref="ToPdf"/>)
    /// is the whole capture since the last <see cref="Clear"/>, as one list of lines; a form feed
    /// does not show in it.</para>
    /// <para><b>The pages</b> (our values): US Letter, 8.5 by 11 inches; Courier 12 point, which is
    /// 10 characters per inch; 6 lines per inch, 66 lines per page; the first character a quarter
    /// inch from the left edge, the first line's cell at the top edge. A line longer than the paper
    /// runs off its right edge (there is no wrap, as in the text view). The PDF shows the text in the
    /// standard PDF Courier font, a stand-in: this model has no printer font.</para>
    /// </remarks>
    [PrinterModel(Id = ModelId, Name = "Plain text printer", Connections = PrinterConnection.Parallel | PrinterConnection.Serial,
        Description = "Printable ASCII only, one line per line feed, a form feed ends the page and the job; Courier 10 characters per inch on Letter paper.")]
    public sealed class TextPrinterCapture : IPrinterEmulation
    {
        // ── Fields ──

        private readonly List<string> _lines = new List<string>();
        private readonly StringBuilder _current = new StringBuilder();

        // The page being printed, the line on it the next text goes to (0 = top), whether anything
        // moved on it, and how many characters of the current line are on it already.
        private PrinterPage? _page;
        private int _row;
        private bool _pageUsed;
        private int _placed;
        private int _pageNumber;

        // ── Constants ──

        /// <summary>
        /// The model's id in settings and the <c>.ini</c> command.
        /// </summary>
        public const string ModelId = "text";

        /// <summary>
        /// The font size in points: Courier 12 point is 10 characters per inch.
        /// </summary>
        public const double FontSize = 12.0;

        /// <summary>
        /// The width of one character in points (Courier is 0.6 of its size wide).
        /// </summary>
        public const double CharacterWidth = 7.2;

        /// <summary>
        /// The distance between two lines in points: 6 lines per inch.
        /// </summary>
        public const double LineHeight = 12.0;

        /// <summary>
        /// The lines on one page: 11 inches at 6 lines per inch.
        /// </summary>
        public const int LinesPerPage = 66;

        /// <summary>
        /// The left edge of the first character, in points: a quarter inch.
        /// </summary>
        public const double LeftMargin = 18.0;

        /// <summary>
        /// The baseline below the top of a line's cell, in points.
        /// </summary>
        public const double Baseline = 9.0;

        private const byte LineFeed = 0x0A;
        private const byte FormFeed = 0x0C;
        private const byte CarriageReturn = 0x0D;

        // ── Events ──

        /// <inheritdoc/>
        public event PrinterLineHandler? LinePrinted;

        /// <inheritdoc/>
        public event PrinterPageDoneHandler? PageDone;

        /// <inheritdoc/>
        public event PrinterJobDoneHandler? JobDone;

        // ── Constructors ──

        /// <summary>
        /// Builds the model with its own name, for the model catalogue.
        /// </summary>
        public TextPrinterCapture()
            : this("Plain text printer")
        {
        }

        /// <summary>
        /// Builds the model with a display name.
        /// </summary>
        /// <param name="name">
        /// Human-readable name, for example <c>Centronics printer</c> or <c>LPT1</c>.
        /// </param>
        public TextPrinterCapture(string name)
        {
            Name = name;
        }

        // ── Properties ──

        /// <inheritdoc/>
        public string Name { get; }

        /// <inheritdoc/>
        public IReadOnlyList<string> Lines => _lines;

        /// <inheritdoc/>
        public PrinterPage? PageInProgress => _page;

        // ── Public methods ──

        /// <summary>
        /// Feeds one byte from the printer stream (the same as <see cref="Receive"/>).
        /// </summary>
        /// <param name="value">
        /// The byte the guest sent to the printer.
        /// </param>
        public void AcceptByte(byte value)
        {
            Receive(value);
        }

        /// <inheritdoc/>
        public void Receive(byte value)
        {
            if (value == LineFeed)
            {
                PlacePending();
                FinishLine();
                AdvanceLine();
                return;
            }
            if (value == CarriageReturn)
            {
                // Swallowed: CR+LF collapses to a single line break.
                return;
            }
            if (value == FormFeed)
            {
                // The page ends here, and with it the print job. The text view does not show it.
                PlacePending();
                _pageUsed = true;
                FinishPage();
                RaiseJobDone();
                return;
            }
            if (value >= 0x20 && value < 0x7F)
            {
                _current.Append((char)value);
                _pageUsed = true;
            }
            // Other control codes (tab, escapes) are dropped.
        }

        /// <inheritdoc/>
        public void EndJob()
        {
            PlacePending();
            FinishPage();
            RaiseJobDone();
        }

        /// <inheritdoc/>
        public string GetText()
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < _lines.Count; i++)
            {
                sb.Append(_lines[i]);
                sb.Append('\n');
            }
            if (_current.Length > 0)
            {
                sb.Append(_current);
            }
            return sb.ToString();
        }

        /// <inheritdoc/>
        public byte[] ToPdf()
        {
            List<string> all = new List<string>(_lines);
            if (_current.Length > 0)
            {
                all.Add(_current.ToString());
            }
            return PrinterPdf.Build(all);
        }

        /// <inheritdoc/>
        public void Clear()
        {
            _lines.Clear();
            _current.Clear();
            _page = null;
            _row = 0;
            _pageUsed = false;
            _placed = 0;
        }

        // ── Private methods ──

        // A line feed: the line is done in the text view.
        private void FinishLine()
        {
            string line = _current.ToString();
            _lines.Add(line);
            _current.Clear();
            _placed = 0;
            LinePrinted?.Invoke(line);
        }

        // Puts the characters of the current line that are not on the page yet onto it, at the
        // column they were typed in.
        private void PlacePending()
        {
            if (_current.Length <= _placed)
            {
                return;
            }
            PrinterPage page = Page();
            string text = _current.ToString(_placed, _current.Length - _placed);
            page.Add(PrinterPageItem.TextRun(LeftMargin + _placed * CharacterWidth, _row * LineHeight + Baseline,
                text, "Courier", FontSize, PrinterTextStyle.None));
            _placed = _current.Length;
        }

        // The paper moves one line; past the last line the page is done.
        private void AdvanceLine()
        {
            _pageUsed = true;
            _row++;
            if (_row >= LinesPerPage)
            {
                FinishPage();
            }
        }

        // The page in progress goes out when anything moved on it; the next one starts at the top.
        private void FinishPage()
        {
            PrinterPage? page = _page;
            bool used = _pageUsed;
            _page = null;
            _row = 0;
            _pageUsed = false;
            if (used)
            {
                PageDone?.Invoke(page ?? NewPage());
            }
        }

        // The page in progress, started when needed.
        private PrinterPage Page()
        {
            if (_page == null)
            {
                _page = NewPage();
            }
            return _page;
        }

        // The job is over: the next job's pages count from 1 again.
        private void RaiseJobDone()
        {
            _pageNumber = 0;
            JobDone?.Invoke();
        }

        private PrinterPage NewPage()
        {
            _pageNumber++;
            return new PrinterPage(_pageNumber, PrinterPage.LetterWidth, PrinterPage.LetterHeight, 0, 0);
        }
    }
}
