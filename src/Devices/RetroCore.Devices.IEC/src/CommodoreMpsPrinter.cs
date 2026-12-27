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
//    default), 7 in business mode (lower and upper case). "The ASCII $00-$1F and $80-$9F are
//    special control characters, so this code table won't print these codes."
//  - p.26, Table 1: the control codes. CHR$(14) enhance on, CHR$(15) enhance off, CHR$(8) bit
//    image, CHR$(18)/CHR$(146) reverse on/off, CHR$(13) carriage return, CHR$(10) line feed,
//    CHR$(17)/CHR$(145) business/graphic mode for the line, CHR$(34) quote, CHR$(16) "nHnL" print
//    position, CHR$(26) repeat graphic, CHR$(27) CHR$(16) dot address.
//  - p.27: after CHR$(14) characters are printed "double-width using dot matrix that is 7 dots
//    high and 12 dots wide"; CHR$(15) is standard character mode. "CHR$(14) and CHR$(15) cancel
//    later mentioned bit image graphic printing code [CHR$(8)]. And these control codes give a 1/6
//    inch line feed."
//  - p.28-29: bit image data. Each byte is one column of 7 dots; the top dot is worth 1, the
//    bottom 64 ("Number 7 consecutive rows ... 1 2 4 8 16 32 64"), and 128 is added to every
//    column ("Now add 128 to total you had for each column").
//  - p.30: a program that sends CHR$(8) once and then three rows of columns, each ended by a
//    carriage return, prints three rows of graphics, "continuous print lines": a carriage return
//    leaves bit image mode on, and the rows meet.
//  - p.32: CHR$(18) "prints white letters on a black background" until CHR$(146).
//  - p.34: CHR$(17) business mode, CHR$(145) graphic mode: "CHR$(17) functions until CHR$(145) or
//    carriage return is detected. CHR$(145) functions until CHR$(17) or carriage return".
//  - p.36-37: CHR$(16) and "a 2-digit number": "the two numbers following the CHR$(16) codes are
//    the print start position of your standard characters" (also with enhance on, example 2).
//  - p.37: "CHR$(26); CHR$(n); CHR$(bit image data) ... specifies the repeated printing of bit
//    image data, n is a binary number (0 through 255) ... When 0 is specified for n, it is read as
//    256."
//  - p.38: CHR$(27);CHR$(16);CHR$(nH);CHR$(nL): "2-byte binary numbers (0 through 639) which
//    indicate dots where printing starts", nH the "higher 2 bits", nL the "lower 8 bits". "When a
//    number greater than 639 is specified, the dot is printed from the beginning of the next
//    line." "If a print start position is specified at a dot where other data is to be printed
//    overstrike takes place."
//  - p.41: "By sending LF code [CHR$(10)] to your printer, all data in the print buffer is printed
//    and the paper is advanced one line. By sending CR code [CHR$(13)] ... all data in the print
//    buffer is printed and the paper is advanced one line. A Carriage Return turns off REVERSE
//    FIELD and quote mode."
//  - p.42: each character is 6 dots wide, 80 characters (480 dots) per line; "When the printer
//    uses up more than 480 dots, then it prints out the line".
//  - p.44: "Line Feeds are executed in accordance with the print mode in effect just prior to the
//    execution of a print command": character and double width modes 6 lines per inch, bit image
//    mode "9 LPI" (the appendix, p.49, gives the exact figure: 72/7 lines per inch).
//  - p.46 and p.51-52: "When an odd number of CHR$(34) is detected in a line, the control codes
//    $00-$1F and $80-$9F will be made visible by printing a reverse character for each of these
//    controls. This will continue until an even number of quotes has been received or until end of
//    this line." The listing on p.46 shows HOME (13h) as a reverse S, CRSR DOWN (11h) as a reverse
//    Q, RVS ON (12h) as a reverse R and CLR (93h) as a reverse heart (73h).
//  - p.49, Appendix A: character matrix 7 x 6, bit image 7 vertical dots; horizontal pitch 1/60
//    inch, vertical pitch 1/72 inch; 10 characters per inch; 6 lines per inch (USA) or 8 (Europe);
//    72/7 lines per inch in bit image printing; paper: cut sheet A4 or letter, continuous 4 to 10
//    inches wide.
//  - p.51-52, Appendix B, the code tables: in business mode 41h-5Ah are the small letters and
//    61h-7Ah the capital letters (as C1h-DAh); in graphic mode 41h-5Ah are the capital letters.
//
// Second source: the GEOS printer driver "MPS-803" (GEOS 128 system disk), whose bytes were read
// and run. It ends a page with CHR$(8) followed by up to 113 CHR$(10) and counts every one as one
// 7-dot line of an 11 inch page, so on the printer it was written for a line feed leaves bit image
// mode on, like the carriage return of p.30.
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
    ///  - CHR$(13) carriage return and CHR$(10) line feed (p.41): print the line, put the head
    ///    back at the left and advance the paper one line. The carriage return also turns off
    ///    reverse, quote mode (p.41) and the line's own character set (p.34).
    ///  - The paper advance follows the mode in effect when the line is printed (p.44): 1/6 inch,
    ///    or 7/72 inch in bit image mode (p.49), so rows of graphics meet (p.30).
    ///  - CHR$(8) (p.28): bit image mode. A byte with bit 7 set is one column of 7 dots, bit 0 the
    ///    top dot (p.28-29). The mode stays on after a carriage return (p.30) and after a line
    ///    feed (the GEOS driver, file header).
    ///  - CHR$(14) and CHR$(15) (p.27): enhance on (characters 12 dots wide) and off; both cancel
    ///    bit image mode.
    ///  - CHR$(16) and two digits (p.36): the head goes to that character column, counted in
    ///    standard 6-dot characters.
    ///  - CHR$(27) CHR$(16) nH nL (p.38): the head goes to that dot column; printing there again
    ///    prints over what is there.
    ///  - CHR$(26) n (p.37): the next bit image column is printed n times, n = 0 meaning 256.
    ///  - CHR$(17) / CHR$(145) (p.34): business / graphic character set until the other one or a
    ///    carriage return.
    ///  - CHR$(18) / CHR$(146) (p.32): reverse on / off. The state is kept; see "the pages" for
    ///    how it looks.
    ///  - CHR$(34) (p.51): after an odd number of quotes in a line the control codes 00h-1Fh and
    ///    80h-9Fh are printed instead of obeyed, as the character of the code + 40h, or the code
    ///    - 20h for 80h-9Fh (p.46). Only the carriage return is still obeyed (p.41).
    ///  - Outside quote mode the codes 00h-1Fh and 80h-9Fh that are no control code of Table 1
    ///    print nothing (p.22). The GEOS driver sends two of them, 9Fh and 1Fh.
    ///  - Automatic printing (p.42): what does not fit in the 480 dots of the line prints the line
    ///    and goes on the next one.
    ///  - Secondary address 0 or 7 (p.22, p.24) picks the character set; in business mode
    ///    61h-7Ah are the capital letters (p.52).
    /// <para><b>Not in the guide, so our choice</b> (each in src/BUGS.md, "Commodore MPS-803
    /// printer"):</para>
    /// The choices:
    ///  - In bit image mode a byte with bit 7 clear that is no control code is dropped.
    ///  - The control codes of Table 1 are obeyed in bit image mode as in character mode.
    ///  - Enhance stays on after a carriage return; reverse has no effect on bit image columns.
    ///  - A carriage return turns reverse, quote mode and the line's character set off; a line
    ///    printed automatically or by a line feed leaves them on.
    ///  - CHR$(16) followed by anything but two digits: both bytes are taken and the head stays.
    ///  - CHR$(27) followed by anything but CHR$(16): the CHR$(27) is forgotten and the byte is
    ///    handled as usual.
    ///  - A dot address or print position past the last dot (the guide says "greater than 639"
    ///    for a line of 480 dots): the next thing printed starts the next line, as p.38 says for
    ///    numbers above 639. Bits 2-7 of nH are not used.
    ///  - A repeat count waits for the next bit image column; leaving bit image mode drops it.
    ///  - A secondary address other than 0 and 7 prints in graphic mode.
    ///  - In the upper case and graphics set, bytes 60h-7Eh print as the ASCII characters of those
    ///    codes, and the graphic characters (A0h and up) print as nothing and take no room; the
    ///    guide's code tables (p.51-52) show graphic symbols there.
    /// <para><b>The text view</b> (<see cref="Lines"/>, <see cref="Segments"/>) keeps one text line
    /// per printed line and one segment per graphics strip, as the printer window's text view
    /// shows them. A move of the head to the right is shown as spaces. <see cref="ToPdf"/> is
    /// not made from this view but from the pages.</para>
    /// <para><b>The pages</b> follow the guide's geometry: dots 1/60 inch apart across (1.2 points),
    /// 1/72 inch down (1 point); a character is 6 dots wide (7.2 points, 10 per inch), 12 with
    /// enhance on; a line feed is 1/6 inch (12 points) for text and 7/72 inch (7 points) in bit
    /// image mode, so strips meet. Our values: US Letter sheets of 11 inches (the guide gives no
    /// length for continuous paper) and the first dot column a quarter inch from the left edge; 6
    /// lines per inch (the USA setting). Text is drawn in the standard PDF Courier font at 12
    /// points, a stand-in: the printer's 7 x 6 dot font is not used yet. So an enhanced character
    /// stands in its 12-dot place but is drawn at normal width, and a reverse character is drawn as
    /// a plain one.</para>
    /// </remarks>
    [PrinterModel(Id = ModelId, Name = "Commodore MPS-803", Maker = "Commodore", Connections = PrinterConnection.CommodoreIec,
        Description = "PETSCII dot-matrix printer: upper case and graphics or business character set, 7-dot bit image graphics.")]
    public sealed class CommodoreMpsPrinter : IPrinterEmulation
    {
        // ── Fields ──

        private readonly List<string> _lines = new List<string>();
        private readonly StringBuilder _current = new StringBuilder();

        // Print-ordered segments (text lines + bit-image graphics strips), the text view the printer
        // window shows; _lines above is the text-only view kept for GetText / Lines. Neither knows
        // where on the paper anything is: the pages do, and ToPdf is made from the pages.
        private readonly List<PrinterSegment> _segments = new List<PrinterSegment>();
        private readonly List<byte> _gfxColumns = new List<byte>();

        // The text run and the graphics strip printed on the page's current line but not yet placed
        // on it (see the page fields below).
        private readonly StringBuilder _run = new StringBuilder();
        private readonly List<byte> _strip = new List<byte>();

        private bool _bitMode;
        private bool _doubleWidth;
        private bool _reverse;
        private bool _quote;

        // The character set CHR$(17) or CHR$(145) picked for this line, null when the secondary
        // address decides (p.34).
        private PrinterMode? _lineMode;

        // What the next byte is when it is the operand of a control code, and the operand bytes
        // taken so far.
        private Operand _operand;
        private byte _operandFirst;
        private int _repeatCount = 1;

        // The page being printed: the print head's dot column across, the line's top in points, the
        // columns the unplaced text run and strip start at, and whether anything moved on the page.
        private PrinterPage? _page;

        // The pages that went out since the last Clear, kept so ToPdf can show the whole printout.
        private readonly List<PrinterPage> _finishedPages = new List<PrinterPage>();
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
        /// The dot columns of one line: 480, 80 characters (p.42).
        /// </summary>
        public const int LineDots = 480;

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

        private const byte CtrlEnterBitImage = 0x08;   // CHR$(8)   - enter bit image mode (p.28)
        private const byte CtrlLineFeed = 0x0A;        // CHR$(10)  - print and advance (p.41)
        private const byte CarriageReturn = 0x0D;      // CHR$(13)  - print and advance (p.41)
        private const byte CtrlDoubleWidth = 0x0E;     // CHR$(14)  - enhance on, cancels bit image (p.27)
        private const byte CtrlStandardMode = 0x0F;    // CHR$(15)  - enhance off, cancels bit image (p.27)
        private const byte CtrlPosition = 0x10;        // CHR$(16)  - print position, two digits follow (p.36)
        private const byte CtrlBusinessLine = 0x11;    // CHR$(17)  - business mode for this line (p.34)
        private const byte CtrlReverseOn = 0x12;       // CHR$(18)  - reverse on (p.32)
        private const byte CtrlBitImageRepeat = 0x1A;  // CHR$(26)  - repeat the next column n times (p.37)
        private const byte CtrlEscape = 0x1B;          // CHR$(27)  - with CHR$(16): dot address (p.38)
        private const byte CtrlQuote = 0x22;           // CHR$(34)  - quote (p.45, p.51)
        private const byte CtrlGraphicLine = 0x91;     // CHR$(145) - graphic mode for this line (p.34)
        private const byte CtrlReverseOff = 0x92;      // CHR$(146) - reverse off (p.32)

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
        /// Gets the character set / mode the secondary address picked.
        /// </summary>
        public PrinterMode Mode { get; private set; } = PrinterMode.UppercaseGraphics;

        /// <summary>
        /// Gets a value indicating whether the printer is in bit image mode.
        /// </summary>
        public bool BitImageActive => _bitMode;

        /// <summary>
        /// Gets a value indicating whether enhance (double width characters, CHR$(14)) is on.
        /// </summary>
        public bool DoubleWidthActive => _doubleWidth;

        /// <summary>
        /// Gets a value indicating whether reverse field (CHR$(18)) is on.
        /// </summary>
        public bool ReverseActive => _reverse;

        /// <summary>
        /// Gets a value indicating whether an odd number of quotes has come in on this line, so
        /// control codes are printed instead of obeyed (p.51).
        /// </summary>
        public bool QuoteModeActive => _quote;

        /// <inheritdoc/>
        public IReadOnlyList<string> Lines => _lines;

        /// <summary>
        /// Gets the captured printout as ordered segments (text lines + bit image strips): the text
        /// view. It does not hold the paper feed; <see cref="ToPdf"/> uses the pages.
        /// </summary>
        public IReadOnlyList<PrinterSegment> Segments => _segments;

        /// <inheritdoc/>
        public PrinterPage? PageInProgress => _page;

        // ── Public methods ──

        /// <summary>
        /// Selects the character set from the IEC secondary address the computer opened the
        /// printer with: 7 is business mode, anything else graphic mode (p.22, p.24; the guide
        /// names only 0 and 7).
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
            // A byte that belongs to the control code before it is never looked at as a code.
            if (_operand != Operand.None && TakeOperand(value))
            {
                return;
            }

            // In bit image mode every byte with bit 7 set is a column (128 is added to each, p.29).
            if (_bitMode && (value & 0x80) != 0)
            {
                PrintColumn((byte)(value & 0x7F));
                return;
            }

            // The carriage return is obeyed in quote mode too: it is what ends it (p.41).
            if (value == CarriageReturn)
            {
                _reverse = false;    // p.41
                _quote = false;      // p.41
                _lineMode = null;    // p.34
                PrintLine();
                return;
            }

            if (!_quote && ObeyControlCode(value))
            {
                return;
            }

            if (_bitMode)
            {
                // Bit 7 clear and no control code: dropped. Not in the guide (class remarks).
                return;
            }

            PrintCharacter(value);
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
            // The PDF is the pages as printed: every item where the paper feed put it (a strip
            // 7/72 inch under the last one, p.49). It was once drawn from the text view, which
            // spaces the strips like text lines and so left white between them (seen 2026-12-26
            // on a page printed from GEOS).
            List<PrinterPage> pages = new List<PrinterPage>(_finishedPages);

            // The page in progress, with what stands on its current line but is not placed yet.
            PrinterPageItem? run = RunItem();
            PrinterPageItem? strip = StripItem();
            if ((_page != null && !_page.IsEmpty) || run != null || strip != null)
            {
                PrinterPage open = _page != null ? _page.Snapshot() : new PrinterPage(_pageNumber + 1, PrinterPage.LetterWidth, PrinterPage.LetterHeight, 60, 72);
                if (run != null)
                {
                    open.Add(run);
                }
                if (strip != null)
                {
                    open.Add(strip);
                }
                pages.Add(open);
            }
            if (pages.Count == 0)
            {
                return PrinterPdf.Build(new List<string>());
            }
            return PrinterPdf.Build(pages);
        }

        /// <inheritdoc/>
        public void Clear()
        {
            _lines.Clear();
            _current.Clear();
            _segments.Clear();
            _gfxColumns.Clear();
            _bitMode = false;
            _doubleWidth = false;
            _reverse = false;
            _quote = false;
            _lineMode = null;
            _operand = Operand.None;
            _repeatCount = 1;
            _page = null;
            _finishedPages.Clear();
            _pageNumber = 0;
            _headColumn = 0;
            _lineTop = 0;
            _pageUsed = false;
            _run.Clear();
            _strip.Clear();
        }

        // ── Private methods ──

        // Takes the byte after a control code that has operands. Returns false when the byte is no
        // operand after all and must be handled as usual.
        private bool TakeOperand(byte value)
        {
            Operand operand = _operand;
            _operand = Operand.None;
            switch (operand)
            {
                case Operand.RepeatCount:
                    // p.37: 0 through 255, 0 read as 256.
                    _repeatCount = value == 0 ? 256 : value;
                    return true;

                case Operand.PositionTens:
                    _operandFirst = value;
                    _operand = Operand.PositionUnits;
                    return true;

                case Operand.PositionUnits:
                    // p.36: a 2-digit number, the position in standard characters. Anything but two
                    // digits: both bytes are taken and the head stays (not in the guide, our choice).
                    if (IsDigit(_operandFirst) && IsDigit(value))
                    {
                        MoveHead(((_operandFirst - '0') * 10 + (value - '0')) * CharacterColumns);
                    }
                    return true;

                case Operand.EscapeCode:
                    if (value == CtrlPosition)
                    {
                        _operand = Operand.DotHigh;
                        return true;
                    }
                    // CHR$(27) is only described with CHR$(16) after it (p.38). With anything else
                    // it is forgotten and the byte is handled as usual (our choice).
                    return false;

                case Operand.DotHigh:
                    _operandFirst = value;
                    _operand = Operand.DotLow;
                    return true;

                case Operand.DotLow:
                    // p.38: nH holds the higher 2 bits, nL the lower 8.
                    MoveHead(((_operandFirst & 0x03) << 8) | value);
                    return true;
            }
            return false;
        }

        // Obeys a control code of Table 1 (p.26). Returns false when the byte is none of them.
        private bool ObeyControlCode(byte value)
        {
            switch (value)
            {
                case CtrlEnterBitImage:
                    // Entering graphics flushes any pending text on this line first, so the text
                    // and the following strip are in the right order in the segments. On the page
                    // the strip follows the text on the same line.
                    FinishTextLine(force: false);
                    _bitMode = true;
                    return true;

                case CtrlLineFeed:
                    PrintLine();
                    return true;

                case CtrlDoubleWidth:
                case CtrlStandardMode:
                    // Both cancel bit image mode (p.27): the strip so far is complete.
                    FlushGraphicsStrip();
                    PlaceStrip();
                    _bitMode = false;
                    _repeatCount = 1;
                    _doubleWidth = value == CtrlDoubleWidth;
                    return true;

                case CtrlPosition:
                    _operand = Operand.PositionTens;
                    return true;

                case CtrlBusinessLine:
                    _lineMode = PrinterMode.LowercaseBusiness;
                    return true;

                case CtrlGraphicLine:
                    _lineMode = PrinterMode.UppercaseGraphics;
                    return true;

                case CtrlReverseOn:
                    _reverse = true;
                    return true;

                case CtrlReverseOff:
                    _reverse = false;
                    return true;

                case CtrlBitImageRepeat:
                    _operand = Operand.RepeatCount;
                    return true;

                case CtrlEscape:
                    _operand = Operand.EscapeCode;
                    return true;
            }
            return false;
        }

        // One bit image column (bit 0 = top dot, bit 6 = bottom; p.28-29), as many times as the
        // repeat count before it says (p.37). A column that would be dot 481 of the line prints the
        // line first (p.42).
        private void PrintColumn(byte column)
        {
            int n = _repeatCount;
            _repeatCount = 1;
            PlaceRun();
            for (int i = 0; i < n; i++)
            {
                if (_headColumn >= LineDots)
                {
                    PrintLine();
                }
                if (_strip.Count == 0)
                {
                    _stripColumn = _headColumn;
                }
                _gfxColumns.Add(column);
                _strip.Add(column);
                _headColumn++;
            }
            _pageUsed = true;
        }

        // One byte in character mode: a character, a control code made visible in quote mode, or
        // nothing.
        private void PrintCharacter(byte value)
        {
            if (value < 0x20 || (value >= 0x80 && value < 0xA0))
            {
                if (!_quote)
                {
                    // p.22: the codes 00h-1Fh and 80h-9Fh are not printed.
                    return;
                }
                // p.51: made visible as a reverse character; p.46 shows which: the code + 40h, and
                // for 80h-9Fh the code - 20h.
                value = (byte)(value < 0x20 ? value + 0x40 : value - 0x20);
            }
            else if (value == CtrlQuote)
            {
                _quote = !_quote;    // p.51: odd / even number of quotes in the line
            }

            char c = PetsciiToChar(value);
            if (c == '\0')
            {
                return;
            }

            // p.27: 12 dots wide with enhance on. p.42: a character that does not fit in the 480
            // dots prints the line and goes on the next one.
            int width = _doubleWidth ? 2 * CharacterColumns : CharacterColumns;
            if (_headColumn + width > LineDots)
            {
                PrintLine();
            }

            _current.Append(c);
            PlaceStrip();
            if (_run.Length == 0)
            {
                _runColumn = _headColumn;
            }
            _run.Append(c);
            _headColumn += width;
            _pageUsed = true;
            if (_doubleWidth)
            {
                // The stand-in font draws a run 6 dots a character, so every 12-dot character is
                // placed on its own.
                PlaceRun();
            }
        }

        // The head goes to a dot column (p.36, p.38). What is printed there later prints over what
        // is there (p.38). A column past the end of the line is kept as it is: the next thing
        // printed does not fit and starts the next line.
        private void MoveHead(int column)
        {
            PlaceRun();
            PlaceStrip();
            _headColumn = column;
            if (!_bitMode)
            {
                // The text view shows a move to the right as spaces.
                int characters = column / CharacterColumns;
                while (_current.Length < characters)
                {
                    _current.Append(' ');
                }
            }
        }

        // A carriage return, a line feed or a full line: what is held is printed, the head goes
        // back to the left and the paper moves one line (p.41, p.42).
        private void PrintLine()
        {
            // A line ends the current graphics band (if any) or the current text line.
            if (_bitMode || _gfxColumns.Count > 0)
            {
                FlushGraphicsStrip();
            }
            else
            {
                FinishTextLine(force: true);
            }
            PageLineFeed();
        }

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
        }

        // The paper side of a printed line: the head goes back to the left and the paper moves 1/6
        // inch, or 7/72 inch when the printer is in bit image mode at that moment (p.44, p.49).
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
            PrinterPageItem? item = RunItem();
            if (item != null)
            {
                Page().Add(item);
                _run.Clear();
            }
        }

        // The text typed since the last placement as a page item, null when there is none.
        private PrinterPageItem? RunItem()
        {
            if (_run.Length == 0)
            {
                return null;
            }
            // The 7-dot character stands on the line's top: its baseline is 7 dots down.
            return PrinterPageItem.TextRun(LeftMargin + _runColumn * DotWidth, _lineTop + ColumnDots * DotHeight,
                _run.ToString(), "Courier", 12.0, PrinterTextStyle.None);
        }

        // Puts the bit image columns printed since the last placement on the page.
        private void PlaceStrip()
        {
            PrinterPageItem? item = StripItem();
            if (item != null)
            {
                Page().Add(item);
                _strip.Clear();
            }
        }

        // The bit image columns printed since the last placement as a page item, null when there
        // are none.
        private PrinterPageItem? StripItem()
        {
            if (_strip.Count == 0)
            {
                return null;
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
            return PrinterPageItem.BitImage(LeftMargin + _stripColumn * DotWidth, _lineTop, width, ColumnDots, DotWidth, DotHeight, dots);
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
                PrinterPage done = page ?? NewPage();
                _finishedPages.Add(done);
                PageDone?.Invoke(done);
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
            // Letters depend on the character set: the line's own (CHR$(17) / CHR$(145), p.34) or
            // the one the secondary address picked. Graphic mode has A-Z at 41h-5Ah; business mode
            // has a-z at 41h-5Ah and A-Z at 61h-7Ah and again at C1h-DAh (p.51-52, code tables).
            PrinterMode mode = _lineMode ?? Mode;
            if (mode == PrinterMode.LowercaseBusiness)
            {
                if (b >= 0x41 && b <= 0x5A)
                {
                    return (char)(b + 0x20); // a-z
                }
                if (b >= 0x61 && b <= 0x7A)
                {
                    return (char)(b - 0x20); // A-Z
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
            // The graphic characters are dropped (class remarks).
            return '\0';
        }

        private static bool IsDigit(byte value)
        {
            return value >= (byte)'0' && value <= (byte)'9';
        }

        // ── Nested types ──

        // What the next byte is, when the byte before it was a control code with operands.
        private enum Operand
        {
            // An ordinary byte.
            None,

            // The count after CHR$(26) (p.37).
            RepeatCount,

            // The first digit after CHR$(16) (p.36).
            PositionTens,

            // The second digit after CHR$(16).
            PositionUnits,

            // The byte after CHR$(27): CHR$(16) starts a dot address (p.38).
            EscapeCode,

            // nH of a dot address.
            DotHigh,

            // nL of a dot address.
            DotLow,
        }
    }
}
