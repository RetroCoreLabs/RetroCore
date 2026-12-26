//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Source for this printer: Commodore, "A Friendly Introduction to Your MPS-803 Dot Matrix Printer",
// user's guide, 1984 (zimmers.net / funet.fi: pub/cbm/manuals/printers/MPS-803_Printer_Users_Guide.pdf).
// Pages are the guide's own page numbers:
//  - p.22 and p.24: secondary address 0 prints in graphic mode (upper case and graphics, the
//    default), 7 in business mode (lower and upper case).
//  - p.26, Table 1: the control codes. CHR$(14) enhance on, CHR$(15) enhance off, CHR$(8) bit
//    image, CHR$(18)/CHR$(146) reverse on/off, CHR$(13) carriage return, CHR$(10) line feed,
//    CHR$(17)/CHR$(145) business/graphic mode for the line, CHR$(34) quote, CHR$(16) "nHnL" print
//    position, CHR$(26) repeat graphic, CHR$(27) CHR$(16) dot address.
//  - p.27: "CHR$(14) and CHR$(15) cancel later mentioned bit image graphic printing code
//    [CHR$(8)]. And these control codes give a 1/6 inch line feed."
//  - p.28-29: bit image data. Each byte is one column of 7 dots; the top dot is worth 1, the
//    bottom 64 ("Number 7 consecutive rows ... 1 2 4 8 16 32 64"), and 128 is added to every
//    column ("Now add 128 to total you had for each column").
//  - p.37: "CHR$(26); CHR$(n); CHR$(bit image data) ... specifies the repeated printing of bit
//    image data, n is a binary number (0 through 255) ... When 0 is specified for n, it is read as
//    256."
//  - p.41: "By sending LF code [CHR$(10)] to your printer, all data in the print buffer is printed
//    and the paper is advanced one line. By sending CR code [CHR$(13)] ... all data in the print
//    buffer is printed and the paper is advanced one line. A Carriage Return turns off REVERSE
//    FIELD and quote mode."
//  - p.42: each character is 6 dots wide, 80 characters (480 dots) per line; a full line prints
//    and moves to the next line by itself.
//  - p.49, Appendix A: character matrix 7 x 6, bit image 7 vertical dots; horizontal pitch 1/60
//    inch, vertical pitch 1/72 inch; 10 characters per inch; 6 lines per inch (USA) or 8 (Europe);
//    72/7 lines per inch in bit image printing; paper: cut sheet A4 or letter, continuous 4 to 10
//    inches wide.
//

using System.Collections.Generic;
using System.Text;
using RetroCore.Abstractions.Printing;

namespace RetroCore.Devices.IEC
{
    /// <summary>
    /// The printer's character set / mode (selected by the IEC secondary address, MPS-803 guide
    /// p.22 and p.24).
    /// </summary>
    public enum PrinterMode
    {
        /// <summary>
        /// Upper case and graphics set (secondary address 0), the default.
        /// </summary>
        UppercaseGraphics,

        /// <summary>
        /// Lower and upper case "business" set (secondary address 7).
        /// </summary>
        LowercaseBusiness
    }

    /// <summary>
    /// The Commodore MPS-803 dot-matrix printer model: PETSCII text in both character sets and bit
    /// image graphics, turned into text lines, ordered segments and pages.
    /// </summary>
    /// <remarks>
    /// <para>Built from the MPS-803 user's guide (page numbers in the file header). The MPS-801 is
    /// sold as taking the same codes; its own manual has not been read, so this model is the
    /// MPS-803.</para>
    /// <para><b>What it does, with its source:</b></para>
    /// The codes:
    ///  - CHR$(13) carriage return and CHR$(10) line feed (p.41): print the line and advance the
    ///    paper one line.
    ///  - CHR$(8) (p.28): bit image mode. A byte with bit 7 set is one column of 7 dots, bit 0 the
    ///    top dot (p.28-29).
    ///  - CHR$(14) and CHR$(15) (p.27): cancel bit image mode, and set the line spacing back to
    ///    1/6 inch. Reading: "give a 1/6 inch line feed" is read as the spacing of the next line
    ///    feed, because the guide's own example on p.27 prints "ENHANCE ON" and "ENHANCE OFF" on
    ///    one line.
    ///  - CHR$(26) n (p.37): the next bit image column is printed n times, n = 0 meaning 256.
    ///  - Secondary address 0 or 7 (p.22, p.24) picks the character set.
    /// <para><b>What it does without a basis in the guide</b> (each a row in Nuget/BUGS.md,
    /// "Commodore MPS-803 printer"):</para>
    /// The readings:
    ///  - In bit image mode a byte with bit 7 clear (other than the control codes above) is
    ///    dropped. The guide says only that 128 is added to every column.
    ///  - In bit image mode a carriage return keeps the printer in bit image mode.
    ///  - In the upper case and graphics set, bytes 60h-7Eh print as the ASCII characters of those
    ///    codes, and the PET graphic characters (80h and up) print as nothing; the guide's code
    ///    table (p.23) shows graphic symbols there.
    /// <para><b>Not modelled</b> (BUGS.md): enhance (double width) printing of CHR$(14), reverse
    /// field (CHR$(18)/CHR$(146)), the line's character set (CHR$(17)/CHR$(145)), quote mode
    /// (CHR$(34)), print position (CHR$(16)) and dot address (CHR$(27) CHR$(16)), whose operand
    /// bytes print as text; the automatic print of a full 80-character line (p.42).</para>
    /// <para><b>The text view</b> (<see cref="Lines"/>, <see cref="Segments"/>) keeps one text line
    /// per carriage return or line feed and one segment per graphics strip, as the printer window
    /// and <see cref="ToPdf"/> show them.</para>
    /// <para><b>The pages</b> follow the guide's geometry: dots 1/60 inch apart across (1.2 points),
    /// 1/72 inch down (1 point); a character is 6 dots wide (7.2 points, 10 per inch); a line feed
    /// is 1/6 inch (12 points) for text and 7/72 inch (7 points) in bit image mode, so strips meet.
    /// Our values: US Letter sheets of 11 inches (the guide gives no length for continuous paper)
    /// and the first dot column a quarter inch from the left edge; 6 lines per inch (the USA
    /// setting). Text is drawn in the standard PDF Courier font at 12 points, a stand-in: the
    /// printer's 7 x 6 dot font is not used yet.</para>
    /// </remarks>
    [PrinterModel(Id = ModelId, Name = "Commodore MPS-803", Maker = "Commodore", Connections = PrinterConnection.CommodoreIec,
        Description = "PETSCII dot-matrix printer: upper case and graphics or business character set, 7-dot bit image graphics.")]
    public sealed class CommodoreMpsPrinter : IPrinterEmulation
    {
        // ── Fields ──

        private readonly List<string> _lines = new List<string>();
        private readonly StringBuilder _current = new StringBuilder();

        // Print-ordered segments (text lines + bit-image graphics strips) used to render the single
        // page ToPdf; _lines above is the text-only view kept for GetText / Lines.
        private readonly List<PrinterSegment> _segments = new List<PrinterSegment>();
        private readonly List<byte> _gfxColumns = new List<byte>();

        // The text run and the graphics strip printed on the page's current line but not yet placed
        // on it (see the page fields below).
        private readonly StringBuilder _run = new StringBuilder();
        private readonly List<byte> _strip = new List<byte>();

        private bool _bitMode;
        private bool _repeatArm;   // saw CHR$(26); the next byte is the repeat count
        private int _repeatCount = 1;

        // The page being printed: the print head's dot column across, the line's top in points, the
        // columns the unplaced text run and strip start at, and whether anything moved on the page.
        private PrinterPage? _page;
        private int _pageNumber;
        private int _headColumn;
        private double _lineTop;
        private bool _pageUsed;
        private int _runColumn;
        private int _stripColumn;

        // ── Constants ──

        /// <summary>
        /// The model's id in settings and the <c>.ini</c> command.
        /// </summary>
        public const string ModelId = "mps803";

        /// <summary>
        /// The distance between two dot columns in points: 1/60 inch (p.49).
        /// </summary>
        public const double DotWidth = 1.2;

        /// <summary>
        /// The distance between two dot rows in points: 1/72 inch (p.49).
        /// </summary>
        public const double DotHeight = 1.0;

        /// <summary>
        /// The dot columns of one character: 6 (p.42, p.49).
        /// </summary>
        public const int CharacterColumns = 6;

        /// <summary>
        /// The dots of a bit image column: 7 (p.28, p.49).
        /// </summary>
        public const int ColumnDots = 7;

        /// <summary>
        /// A text line feed in points: 1/6 inch (p.27, p.49, the USA setting).
        /// </summary>
        public const double TextLineFeed = 12.0;

        /// <summary>
        /// A bit image line feed in points: 7/72 inch (p.49, "72/7 lines/inch in bit image printing").
        /// </summary>
        public const double BitImageLineFeed = 7.0;

        /// <summary>
        /// The left edge of the first dot column in points: a quarter inch, our choice.
        /// </summary>
        public const double LeftMargin = 18.0;

        private const byte CtrlLineFeed = 0x0A;        // CHR$(10) - print and advance (p.41)
        private const byte CarriageReturn = 0x0D;      // CHR$(13) - print and advance (p.41)
        private const byte CtrlEnterBitImage = 0x08;   // CHR$(8)  - enter bit-image mode (p.28)
        private const byte CtrlDoubleWidth = 0x0E;     // CHR$(14) - enhance ON, cancels bit-image (p.27)
        private const byte CtrlStandardMode = 0x0F;    // CHR$(15) - enhance OFF, cancels bit-image (p.27)
        private const byte CtrlBitImageRepeat = 0x1A;  // CHR$(26) n - repeat the next column n times (p.37)

        // ── Events ──

        /// <inheritdoc/>
        public event PrinterLineHandler? LinePrinted;

        /// <inheritdoc/>
        public event PrinterPageDoneHandler? PageDone;

        /// <inheritdoc/>
        public event PrinterJobDoneHandler? JobDone;

        // ── Properties ──

        /// <inheritdoc/>
        public string Name => "Commodore MPS-803";

        /// <summary>
        /// Gets the current character set / mode.
        /// </summary>
        public PrinterMode Mode { get; private set; } = PrinterMode.UppercaseGraphics;

        /// <summary>
        /// Gets a value indicating whether the printer is in bit image mode.
        /// </summary>
        public bool BitImageActive => _bitMode;

        /// <inheritdoc/>
        public IReadOnlyList<string> Lines => _lines;

        /// <summary>
        /// Gets the captured printout as ordered segments (text lines + bit image strips), for the
        /// single-page <see cref="ToPdf"/>.
        /// </summary>
        public IReadOnlyList<PrinterSegment> Segments => _segments;

        /// <inheritdoc/>
        public PrinterPage? PageInProgress => _page;

        // ── Public methods ──

        /// <summary>
        /// Selects the character set from the IEC secondary address the computer opened the
        /// printer with: 7 is business mode, anything else graphic mode (p.22, p.24).
        /// </summary>
        /// <param name="secondary">
        /// The secondary address.
        /// </param>
        public void SelectChannel(int secondary)
        {
            Mode = secondary == 7 ? PrinterMode.LowercaseBusiness : PrinterMode.UppercaseGraphics;
        }

        /// <summary>
        /// Puts the character set back to its power-on setting, graphic mode.
        /// </summary>
        public void ResetMode()
        {
            Mode = PrinterMode.UppercaseGraphics;
        }

        /// <inheritdoc/>
        public void Receive(byte value)
        {
            // CHR$(26) n: the byte after the repeat code is the repeat count for the next bit image
            // column; 0 means 256 (p.37).
            if (_repeatArm)
            {
                _repeatCount = value == 0 ? 256 : value;
                _repeatArm = false;
                return;
            }

            switch (value)
            {
                case CtrlEnterBitImage:
                    // Entering graphics flushes any pending text on this line first, so the text
                    // and the following strip are in the right order in the segments. On the page
                    // the strip follows the text on the same line.
                    FinishTextLine(force: false);
                    _bitMode = true;
                    return;

                case CtrlStandardMode:
                case CtrlDoubleWidth:
                    // Both cancel bit image mode (p.27). Flush the strip captured so far. The
                    // double width printing of CHR$(14) is not modelled (class remarks).
                    FlushGraphicsStrip();
                    PlaceStrip();
                    _bitMode = false;
                    return;

                case CtrlBitImageRepeat:
                    _repeatArm = true;
                    return;

                case CarriageReturn:
                case CtrlLineFeed:
                    // Both print the buffer and advance the paper one line (p.41). A CR ends the
                    // current graphics band (if any) or the current text line. That bit image
                    // mode stays on after it has no basis in the guide (class remarks).
                    if (_bitMode || _gfxColumns.Count > 0)
                    {
                        FlushGraphicsStrip();
                    }
                    else
                    {
                        FinishTextLine(force: true);
                    }
                    PageLineFeed();
                    return;
            }

            if (_bitMode)
            {
                // A byte with bit 7 set is a 7-dot column (bit 0 = top dot, bit 6 = bottom; p.28-29).
                // A byte without bit 7 is dropped: no basis in the guide (class remarks). Honour
                // any pending CHR$(26) repeat count.
                if ((value & 0x80) != 0)
                {
                    int n = _repeatCount <= 0 ? 1 : _repeatCount;
                    byte column = (byte)(value & 0x7F);
                    PlaceRun();
                    if (_strip.Count == 0)
                    {
                        _stripColumn = _headColumn;
                    }
                    for (int i = 0; i < n; i++)
                    {
                        _gfxColumns.Add(column);
                        _strip.Add(column);
                    }
                    _headColumn += n;
                    _pageUsed = true;
                }
                _repeatCount = 1;
                return;
            }

            char c = PetsciiToChar(value);
            if (c != '\0')
            {
                _current.Append(c);
                PlaceStrip();
                if (_run.Length == 0)
                {
                    _runColumn = _headColumn;
                }
                _run.Append(c);
                _headColumn += CharacterColumns;
                _pageUsed = true;
            }
        }

        /// <inheritdoc/>
        public void EndJob()
        {
            PlaceRun();
            PlaceStrip();
            FinishPage();
            _pageNumber = 0;
            JobDone?.Invoke();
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

        /// <summary>
        /// Renders the captured output, text lines and bit image strips in print order, to a
        /// single-page PDF document.
        /// </summary>
        /// <returns>
        /// The PDF bytes.
        /// </returns>
        public byte[] ToPdf()
        {
            List<PrinterSegment> all = new List<PrinterSegment>(_segments);
            // Include any not-yet-terminated trailing text / graphics.
            if (_gfxColumns.Count > 0)
            {
                all.Add(PrinterSegment.ForGraphics(_gfxColumns.ToArray()));
            }
            if (_current.Length > 0)
            {
                all.Add(PrinterSegment.ForText(_current.ToString()));
            }
            return PrinterPdf.Build(all);
        }

        /// <inheritdoc/>
        public void Clear()
        {
            _lines.Clear();
            _current.Clear();
            _segments.Clear();
            _gfxColumns.Clear();
            _bitMode = false;
            _repeatArm = false;
            _repeatCount = 1;
            _page = null;
            _pageNumber = 0;
            _headColumn = 0;
            _lineTop = 0;
            _pageUsed = false;
            _run.Clear();
            _strip.Clear();
        }

        // ── Private methods ──

        private void FinishTextLine(bool force)
        {
            // When flushing before entering graphics mid-line, skip an empty line so a pure-graphics
            // line doesn't emit a spurious blank text row. A real CR (force) always finishes the
            // line.
            if (!force && _current.Length == 0)
            {
                return;
            }
            string line = _current.ToString();
            _lines.Add(line);
            _segments.Add(PrinterSegment.ForText(line));
            _current.Clear();
            LinePrinted?.Invoke(line);
        }

        private void FlushGraphicsStrip()
        {
            if (_gfxColumns.Count == 0)
            {
                return;
            }
            _segments.Add(PrinterSegment.ForGraphics(_gfxColumns.ToArray()));
            _gfxColumns.Clear();
            _repeatCount = 1;
        }

        // A carriage return or line feed on paper: what is held is printed, the head goes back to
        // the left and the paper moves 1/6 inch, or 7/72 inch in bit image mode (p.41, p.49).
        private void PageLineFeed()
        {
            PlaceRun();
            PlaceStrip();
            _pageUsed = true;
            _headColumn = 0;
            _lineTop += _bitMode ? BitImageLineFeed : TextLineFeed;
            double next = _bitMode ? ColumnDots * DotHeight : TextLineFeed;
            if (_lineTop + next > PrinterPage.LetterHeight)
            {
                FinishPage();
            }
        }

        // Puts the text typed since the last placement on the page, at the column it started.
        private void PlaceRun()
        {
            if (_run.Length == 0)
            {
                return;
            }
            // The 7-dot character stands on the line's top: its baseline is 7 dots down.
            Page().Add(PrinterPageItem.TextRun(LeftMargin + _runColumn * DotWidth, _lineTop + ColumnDots * DotHeight,
                _run.ToString(), "Courier", 12.0, PrinterTextStyle.None));
            _run.Clear();
        }

        // Puts the bit image columns printed since the last placement on the page.
        private void PlaceStrip()
        {
            if (_strip.Count == 0)
            {
                return;
            }
            int width = _strip.Count;
            int rowBytes = (width + 7) / 8;
            byte[] dots = new byte[rowBytes * ColumnDots];
            for (int x = 0; x < width; x++)
            {
                int column = _strip[x];
                for (int y = 0; y < ColumnDots; y++)
                {
                    if (((column >> y) & 1) != 0)
                    {
                        dots[y * rowBytes + (x >> 3)] |= (byte)(0x80 >> (x & 7));
                    }
                }
            }
            Page().Add(PrinterPageItem.BitImage(LeftMargin + _stripColumn * DotWidth, _lineTop, width, ColumnDots, DotWidth, DotHeight, dots));
            _strip.Clear();
        }

        // The page in progress goes out when anything moved on it; the next starts at the top.
        private void FinishPage()
        {
            PrinterPage? page = _page;
            bool used = _pageUsed;
            _page = null;
            _lineTop = 0;
            _pageUsed = false;
            if (used)
            {
                PageDone?.Invoke(page ?? NewPage());
            }
        }

        private PrinterPage Page()
        {
            if (_page == null)
            {
                _page = NewPage();
            }
            return _page;
        }

        private PrinterPage NewPage()
        {
            _pageNumber++;
            return new PrinterPage(_pageNumber, PrinterPage.LetterWidth, PrinterPage.LetterHeight, 60, 72);
        }

        private char PetsciiToChar(byte b)
        {
            // The printable ASCII span maps directly. Letters depend on the mode: graphic mode has
            // A-Z at $41-$5A; business mode has a-z at $41-$5A and A-Z at $C1-$DA (p.24-25 code
            // table).
            if (Mode == PrinterMode.LowercaseBusiness)
            {
                if (b >= 0x41 && b <= 0x5A)
                {
                    return (char)(b + 0x20); // a-z
                }
                if (b >= 0xC1 && b <= 0xDA)
                {
                    return (char)(b - 0x80); // A-Z
                }
            }

            if (b >= 0x20 && b < 0x7F)
            {
                // 60h-7Eh as ASCII in graphic mode has no basis in the guide (class remarks).
                return (char)b;
            }
            // Other control codes and the PET graphic characters are dropped (class remarks).
            return '\0';
        }
    }
}
