//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

// Source for this printer: HP, "LaserJet series II Printer Technical Reference Manual", part
// 33440-90905, First Edition May 1987 (bitsavers scan of the August 1989 printing:
// pdf/hp/printer/laserjet/33440-90905_HP_LaserJet_series_II_Technical_Reference_Manual_Aug1989.pdf).
// Pages below are the manual's own "chapter-page" numbers; in that scan the PDF page is the
// manual page plus an offset that grows by chapter (p.2-5 is PDF 36, p.5-12 PDF 67, p.8-18 PDF
// 121, p.10-19 PDF 158, p.13-11 PDF 212). Table A-4 (p.A-10 to A-15) is the command summary every
// command below is checked against; the chapter pages give the detail.
//
// Second source, for what the LaserJet II manual leaves open: HP, "The PCL Implementor's
// Guide", version 6.0 (May 1995), whose "DEVICE NOTE" paragraphs say how each LaserJet model
// differs (found at pic.hallikainen.org/techref/printer/pbpclimp.pdf). Used for the soft font
// left offset: section 8.1 "CAP for Text" and the character descriptor's device notes.
//
// Geometry:
//  - p.2-4: positions are kept in 1/3600 inch and truncated to dots (1/300 inch) when printed; a
//    decipoint is 1/720 inch, a column is the HMI and a row the VMI.
//  - Figures 2-2 and 2-3 (p.2-5, p.2-6): for each paper size and orientation, the physical page
//    (A x B), the logical page (C x D) and the distances E, F, G, H from the paper edges to the
//    printable area. C = A - E - F for every size, so the logical page starts E dots from the left
//    edge and is as wide as the printable area; D = B, so it starts at the top edge.
//  - p.2-3, p.6-2: PCL (0,0) is the left edge of the logical page at the top margin.
//  - p.2-7: a character whose cell is not wholly in the printable area is not printed; raster
//    and rules that start in the printable area are clipped to it.
//  - p.5-12: the first line of print is 72/100 of the line distance below the top margin.
//  - p.11-7: raster rows run along the physical page width whatever the orientation.

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// The HP LaserJet II laser printer: its PCL (level 4, LaserJet II edition) turned into pages of
    /// text runs, dot images and rules, at the positions the LaserJet II Technical Reference gives.
    /// </summary>
    /// <remarks>
    /// <para>Built from the LaserJet series II Technical Reference Manual (33440-90905); every
    /// command cites its page. The command table is Table A-4 (p.A-10 to A-15).</para>
    /// <para><b>What it does</b></para>
    /// Commands:
    ///  - Job control: reset ESC E (p.4-2, p.3-5), number of copies &amp;l#X (p.4-3).
    ///  - Page control: paper source &amp;l#H (p.5-2), page size &amp;l#A (p.5-3), page length
    ///    &amp;l#P (p.5-4, Tables 5-1 and 5-2), orientation &amp;l#O (p.5-6), left and right margins
    ///    &amp;a#L / &amp;a#M and ESC 9 (p.5-9 to 5-11), top margin &amp;l#E (p.5-12), text length
    ///    &amp;l#F (p.5-13), perforation skip &amp;l#L (p.5-14), HMI &amp;k#H (p.5-15), VMI &amp;l#C
    ///    (p.5-16), lines per inch &amp;l#D (p.5-17), alternate pitch &amp;k#S (Table A-4).
    ///  - Cursor: columns &amp;a#C, decipoints &amp;a#H, dots *p#X, rows &amp;a#R, decipoints
    ///    &amp;a#V, dots *p#Y (p.6-4 to 6-10), half-line feed ESC = (p.6-11), CR, SP, BS, HT, LF,
    ///    FF (p.6-7, p.6-12), line termination &amp;k#G (p.6-13), push and pop &amp;f#S (p.6-14).
    ///  - Fonts: symbol set, spacing, pitch, height, style, stroke weight and typeface for the
    ///    primary and secondary font (p.8-6 to 8-17), chosen by the 8 steps of p.8-20 and 8-21, SI
    ///    and SO, the default font (3@ (p.8-22), selection by ID (#X (p.9-6), transparent print
    ///    data &amp;p#X (p.8-23), fixed underline &amp;d#D / &amp;d@ (p.8-24).
    ///  - Soft fonts: font ID *c#D, font control *c#F (p.9-4, 9-5), font descriptor )s#W (p.10-3
    ///    to 10-14), character code *c#E and character descriptor and data (s#W (p.10-15 to
    ///    10-25). Soft font characters are drawn as their own dots, including those whose left
    ///    offset is below zero, which start left of the reference point (PCL Implementor's Guide
    ///    6.0, section 8.1).
    ///  - Graphics: raster resolution *t#R, start *r#A, row *b#W, end *rB (p.11-4 to 11-8);
    ///    rectangle size *c#A, *c#H, *c#B, *c#V, area fill ID *c#G, the solid rule *c0P and the
    ///    100% shaded fill *c100G *c2P, drawn solid black as Figure 11-5 shows it (p.11-12 to
    ///    11-19).
    ///  - Macros: macro ID &amp;f#Y and macro control &amp;f#X - define, execute, call, automatic
    ///    overlay, delete, temporary and permanent (p.12-2 to 12-7).
    ///  - Troubleshooting: end-of-line wrap &amp;s#C (p.13-10), display functions ESC Y / ESC Z
    ///    (p.13-11).
    /// <para><b>The pages</b></para>
    /// <para>Each sheet is one page, the size of the selected paper; a landscape page is the sheet
    /// turned so that its long side is the width. Text in the internal fonts is drawn in the
    /// Courier stand-in font, sized so its advance is the font's pitch, with the baseline at the
    /// cursor; the font names say which LaserJet II font it stands for (no dump of the LaserJet II
    /// font ROM has been found). Soft font characters, raster graphics and rules are real dots.</para>
    /// <para><b>Our values</b></para>
    /// <para>The manual does not give these: the paper in the tray is US Letter (the factory page
    /// size is "the installed tray", p.3-2), and the internal Courier fonts have the character cell
    /// of the manual's own Courier soft font example (30 by 50 dots, baseline 35, p.10-14) with the
    /// reference point at the cell's left edge (Figure 10-6 p.10-19).</para>
    /// <para><b>Not modeled</b></para>
    /// <para>Whatever the manual leaves open throws <see cref="NotSupportedException"/> with "not
    /// modeled yet" and has a row in Nuget/BUGS.md ("HP LaserJet II printer"). The main ones:
    /// shaded and patterned fills (the cells of each shading level are only drawn, at no stated
    /// scale), raster graphics in landscape, the floating underline, a compression method in
    /// *b#M (the LaserJet II has none), proportional backspace, a byte that is no control code and
    /// not printable in the active font, and any value outside the ranges the manual lists.</para>
    /// </remarks>
    [PrinterModel(Id = ModelId, Name = "HP LaserJet II", Maker = "Hewlett-Packard", Connections = PrinterConnection.Parallel | PrinterConnection.Serial,
        Description = "300 dpi laser printer, PCL at LaserJet II level: internal Courier and Line Printer fonts, soft fonts, raster graphics, rules, macros.")]
    public sealed class LaserJet2Printer : IPrinterEmulation
    {
        // ── Fields ──

        // The page sizes of Figures 2-2 and 2-3 (p.2-5, p.2-6), with their &l#A values (p.5-3):
        // portrait width A and length B, then the portrait E, F, G, H in dots. The landscape
        // figure is the same sheet turned: its E and F are the portrait G and H, its G and H the
        // portrait E and F.
        private static readonly PaperSize[] s_sizes =
        {
            new PaperSize(1, "Executive", 2175, 3150, 50, 100, 60, 60),
            new PaperSize(2, "Letter", 2550, 3300, 50, 100, 60, 60),
            new PaperSize(3, "Legal", 2550, 4200, 50, 100, 60, 60),
            new PaperSize(26, "A4", 2480, 3507, 50, 92, 60, 58),
            new PaperSize(80, "Monarch", 1162, 2250, 50, 100, 60, 60),
            new PaperSize(81, "COM-10", 1237, 2850, 50, 100, 60, 60),
            new PaperSize(90, "DL", 1299, 2598, 50, 92, 60, 58),
            new PaperSize(91, "C5", 1913, 2704, 50, 92, 60, 58),
        };

        private readonly List<string> _lines = new List<string>();
        private readonly StringBuilder _textLine = new StringBuilder();
        private readonly List<PrinterPage> _finishedPages = new List<PrinterPage>();
        private readonly List<string> _ignored = new List<string>();
        private readonly Dictionary<int, SoftFont> _softFonts = new Dictionary<int, SoftFont>();
        private readonly Dictionary<int, Macro> _macros = new Dictionary<int, Macro>();

        // The cursor position stack (20 deep, p.6-14).
        private readonly double[] _stackX = new double[CursorStackDepth];
        private readonly double[] _stackY = new double[CursorStackDepth];

        // The fonts and soft fonts placed on the page in progress (16 fonts per page, p.8-3).
        private readonly List<string> _pageFonts = new List<string>();
        private readonly List<int> _pageSoftFonts = new List<int>();

        // The text run being collected, flushed when a character does not follow on.
        private readonly StringBuilder _run = new StringBuilder();

        // The raster rows being collected into one image.
        private readonly List<byte[]> _rasterRows = new List<byte[]>();

        // The modified print environment (p.3-4).
        private Settings _s = new Settings();

        // The parser.
        private Parser _p = new Parser();

        // The cursor, in 1/3600 inch: x from the left edge of the logical page, y from its top
        // (not from the top margin; the commands add the top margin themselves).
        private double _x;
        private double _y;
        private int _stackCount;

        // SO selects the secondary font, SI the primary (p.8-3).
        private bool _shiftOut;
        private bool _display;
        private bool _lastWasEsc;

        // Raster graphics: started by *r#A, ended by *rB (p.11-5, p.11-8).
        private bool _rasterActive;

        // The image being collected: its scale (dots per raster dot), left edge and top in dots
        // from the logical page origin, and its width in raster dots.
        private int _blockScale;
        private int _blockLeft;
        private int _blockTop;
        private int _blockWidth;

        // A macro being defined, where the escape sequence being received began in its body, and
        // how deep macros are running.
        private Macro? _defining;
        private int _escapeMark;
        private int _macroDepth;
        private int _overlayId = -1;
        private bool _inOverlay;

        // The text run being collected: its font, size, style, start and where the next character
        // must be to join it.
        private string _runFont = string.Empty;
        private double _runSize;
        private PrinterTextStyle _runStyle;
        private double _runX;
        private double _runBaseline;
        private double _runAdvance;

        // The underline being collected, in dots from the logical page origin.
        private bool _ulActive;
        private int _ulStart;
        private int _ulEnd;
        private int _ulBaseline;

        // The page in progress and the sheets of the job so far.
        private PrinterPage? _page;
        private int _pageNumber;
        private bool _pageUsed;

        // ── Constants ──

        /// <summary>
        /// The model's id in settings and the <c>.ini</c> command.
        /// </summary>
        public const string ModelId = "laserjet2";

        /// <summary>
        /// The printer's resolution in dots per inch (p.2-4).
        /// </summary>
        public const int DotsPerInch = 300;

        /// <summary>
        /// The internal position unit, per inch: positions are kept in 1/3600 inch (p.2-4).
        /// </summary>
        public const int UnitsPerInch = 3600;

        /// <summary>
        /// The name prefix of the fonts the text runs ask for; the stand-in Courier draws them.
        /// </summary>
        public const string FontPrefix = "LaserJet II ";

        /// <summary>
        /// The size of one dot in points.
        /// </summary>
        public const double DotPoints = PrinterPage.PointsPerInch / DotsPerInch;

        /// <summary>
        /// The pitch of the internal Line Printer font, in characters per inch (Table 8-5 p.8-18).
        /// </summary>
        public const double LinePrinterPitch = 16.66;

        private const int UnitsPerDot = UnitsPerInch / DotsPerInch;
        private const double UnitsPerDecipoint = UnitsPerInch / 720.0;
        private const double UnitsPer120 = UnitsPerInch / 120.0;
        private const double UnitsPer48 = UnitsPerInch / 48.0;
        // Letter in the size table: the paper in the tray (our value).
        private const int LetterIndex = 1;
        private const int CursorStackDepth = 20;
        private const int MaxSoftFonts = 32;
        private const int MaxMacros = 32;
        private const int MaxMacroDepth = 3;
        private const int MaxFontsPerPage = 16;

        // The internal Courier cell, taken from the manual's Courier soft font example (p.10-14).
        private const int CourierCellWidth = 30;
        private const int CourierCellHeight = 50;
        private const int CourierBaseline = 35;

        // How close to a printable edge a Line Printer character may come before its unknown cell
        // could matter: twice its 8.5 point height, in dots.
        private const int LinePrinterGuard = 71;

        // The fixed underline: 5 dots below the baseline, 3 dots thick (p.8-24).
        private const int UnderlineGap = 5;
        private const int UnderlineThickness = 3;

        private const byte Bs = 0x08;
        private const byte Ht = 0x09;
        private const byte Lf = 0x0A;
        private const byte Ff = 0x0C;
        private const byte Cr = 0x0D;
        private const byte So = 0x0E;
        private const byte Si = 0x0F;
        private const byte Esc = 0x1B;
        private const byte Space = 0x20;

        private const int KindCourier = 0;
        private const int KindCourierBold = 1;
        private const int KindLinePrinter = 2;
        private const int KindSoft = 3;

        // ── Events ──

        /// <inheritdoc/>
        public event PrinterLineHandler? LinePrinted;

        /// <inheritdoc/>
        public event PrinterPageDoneHandler? PageDone;

        /// <inheritdoc/>
        public event PrinterJobDoneHandler? JobDone;

        // ── Constructors ──

        /// <summary>
        /// Builds the printer in its factory default environment (Table 3-1 p.3-2).
        /// </summary>
        public LaserJet2Printer()
        {
            _s = DefaultSettings(LetterIndex, 0);
            HomeCursor();
        }

        // ── Properties ──

        /// <inheritdoc/>
        public string Name => "HP LaserJet II";

        /// <inheritdoc/>
        public IReadOnlyList<string> Lines => _lines;

        /// <inheritdoc/>
        /// <remarks>
        /// Reading it places the text run and underline still being collected on the page first.
        /// </remarks>
        public PrinterPage? PageInProgress
        {
            get
            {
                FlushPending();
                return _page;
            }
        }

        /// <summary>
        /// Gets the cursor across, in 1/3600 inch from the left edge of the logical page.
        /// </summary>
        public double CursorX => _x;

        /// <summary>
        /// Gets the cursor down, in 1/3600 inch from the top of the logical page.
        /// </summary>
        public double CursorY => _y;

        /// <summary>
        /// Gets the horizontal motion index in 1/3600 inch.
        /// </summary>
        public double Hmi => _s.Hmi;

        /// <summary>
        /// Gets the vertical motion index in 1/3600 inch.
        /// </summary>
        public double Vmi => _s.Vmi;

        /// <summary>
        /// Gets the top margin in 1/3600 inch from the top of the logical page.
        /// </summary>
        public double TopMargin => _s.TopMargin;

        /// <summary>
        /// Gets the text length in lines.
        /// </summary>
        public int TextLength => _s.TextLength;

        /// <summary>
        /// Gets the left margin in 1/3600 inch from the left edge of the logical page.
        /// </summary>
        public double LeftMargin => _s.LeftMargin;

        /// <summary>
        /// Gets the right margin in 1/3600 inch from the left edge of the logical page.
        /// </summary>
        public double RightMargin => _s.RightMargin;

        /// <summary>
        /// Gets the orientation: 0 portrait, 1 landscape.
        /// </summary>
        public int Orientation => _s.Orientation;

        /// <summary>
        /// Gets the page size as its &amp;l#A value (p.5-3).
        /// </summary>
        public int PageSize => s_sizes[_s.Size].Code;

        /// <summary>
        /// Gets the number of copies printed of each page.
        /// </summary>
        public int Copies => _s.Copies;

        /// <summary>
        /// Gets the logical page width in dots (Figures 2-2 and 2-3, value C).
        /// </summary>
        public int LogicalWidthDots => LogicalWidth();

        /// <summary>
        /// Gets the logical page length in dots (Figures 2-2 and 2-3, value D).
        /// </summary>
        public int LogicalLengthDots => LogicalLength();

        /// <summary>
        /// Gets the distance from the left edge of the sheet to the logical page, in dots (value E).
        /// </summary>
        public int LogicalLeftDots => EdgeLeft();

        /// <summary>
        /// Gets the name of the font the next character prints in.
        /// </summary>
        public string ActiveFontName => FontName(ActiveFont());

        /// <summary>
        /// Gets the number of soft fonts stored.
        /// </summary>
        public int SoftFontCount => _softFonts.Count;

        /// <summary>
        /// Gets the number of macros stored.
        /// </summary>
        public int MacroCount => _macros.Count;

        /// <summary>
        /// Gets the commands received that the LaserJet II does not have and so ignored (p.1-3,
        /// p.13-2), each written as its parameter character, group and termination, for example
        /// <c>*r F</c>.
        /// </summary>
        public IReadOnlyList<string> IgnoredCommands => _ignored;

        // ── Public methods ──

        /// <inheritdoc/>
        public void Receive(byte value)
        {
            ReceiveByte(value);
        }

        /// <inheritdoc/>
        public void EndJob()
        {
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
            if (_textLine.Length > 0)
            {
                sb.Append(_textLine);
            }
            return sb.ToString();
        }

        /// <inheritdoc/>
        public byte[] ToPdf()
        {
            FlushPending();
            List<PrinterPage> pages = new List<PrinterPage>(_finishedPages);
            if (_page != null && !_page.IsEmpty)
            {
                pages.Add(_page.Snapshot());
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
            _textLine.Clear();
            _finishedPages.Clear();
            _run.Clear();
            _rasterRows.Clear();
            _ulActive = false;
            _pageFonts.Clear();
            _pageSoftFonts.Clear();
            _page = null;
            _pageNumber = 0;
            _pageUsed = false;
        }

        // ── Private methods ──

        // ── The byte stream ──

        // One byte from the guest or from a macro body.
        private void ReceiveByte(byte b)
        {
            _defining?.Body.Add(b);
            switch (_p.State)
            {
                case ParseState.Escape:
                    EscapeByte(b);
                    return;
                case ParseState.Group:
                    GroupByte(b);
                    return;
                case ParseState.Value:
                    ValueByte(b);
                    return;
                case ParseState.Data:
                    _p.Data[_p.DataCount++] = b;
                    if (_p.DataCount >= _p.Data.Length)
                    {
                        DataComplete();
                    }
                    return;
            }

            if (_display && _defining == null)
            {
                DisplayByte(b);
                return;
            }
            if (b == Esc)
            {
                _escapeMark = _defining != null ? _defining.Body.Count - 1 : 0;
                _p.State = ParseState.Escape;
                return;
            }
            if (_defining != null)
            {
                // Bytes of a macro being defined are only stored (our reading of p.12-2).
                return;
            }
            Character(b);
        }

        // The byte after ESC: a two-character command, or the parameter character of a
        // parameterized one (p.1-5 to 1-8).
        private void EscapeByte(byte b)
        {
            if (b >= 33 && b <= 47)
            {
                _p.Parameter = (char)b;
                _p.Group = ' ';
                _p.State = ParseState.Group;
                return;
            }
            _p.State = ParseState.Normal;
            if (b >= 48 && b <= 126)
            {
                if (_defining == null)
                {
                    TwoCharacterCommand((char)b);
                }
                return;
            }
            throw NotModeled("ESC followed by byte " + b.ToString(CultureInfo.InvariantCulture) + " (p.1-5 gives ESC only before 33-126)");
        }

        // The group character (96-126), or straight into the value for ( and ) symbol sets, IDs
        // and the default font.
        private void GroupByte(byte b)
        {
            _p.ResetValue();
            _p.State = ParseState.Value;
            if (b >= 96 && b <= 126)
            {
                _p.Group = (char)b;
                return;
            }
            ValueByte(b);
        }

        // A byte of the value field, a parameter character or a termination character.
        private void ValueByte(byte b)
        {
            char c = (char)b;
            if ((c == '+' || c == '-') && !_p.Digits && _p.Sign == 0)
            {
                _p.Sign = c == '+' ? 1 : -1;
                return;
            }
            if (c >= '0' && c <= '9')
            {
                _p.Digits = true;
                if (_p.Scale > 0)
                {
                    _p.Fraction += (c - '0') / _p.Scale;
                    _p.Scale *= 10;
                }
                else
                {
                    _p.Whole = (_p.Whole * 10) + (c - '0');
                }
                return;
            }
            if (c == '.' && _p.Scale == 0)
            {
                _p.Scale = 10;
                return;
            }
            if (b >= 96 && b <= 126)
            {
                // A parameter character: this command is done and another of the same family
                // follows (p.1-7).
                Command(char.ToUpperInvariant(c), true);
                return;
            }
            if (b >= 64 && b <= 94)
            {
                Command(c, false);
                return;
            }
            throw NotModeled("byte " + b.ToString(CultureInfo.InvariantCulture) + " inside an escape sequence (p.1-6 gives only a sign, digits, a point and the parameter or termination character)");
        }

        // A complete command: run it, or start taking its data bytes.
        private void Command(char letter, bool chained)
        {
            _p.Letter = letter;
            _p.Chained = chained;
            double value = _p.Value;
            int dataBytes = DataCount(letter, value);
            if (dataBytes > 0)
            {
                _p.Data = new byte[dataBytes];
                _p.DataCount = 0;
                _p.State = ParseState.Data;
                return;
            }
            AfterCommand(Array.Empty<byte>());
        }

        // The data bytes of a command are all in.
        private void DataComplete()
        {
            byte[] data = _p.Data;
            _p.Data = Array.Empty<byte>();
            AfterCommand(data);
        }

        // Runs the command now its data is in, then goes back to text or on to the next command of
        // the family.
        private void AfterCommand(byte[] data)
        {
            char parameter = _p.Parameter;
            char group = _p.Group;
            char letter = _p.Letter;
            double value = _p.Value;
            bool relative = _p.Sign != 0;
            bool hasValue = _p.Digits;
            if (_p.Chained)
            {
                _p.ResetValue();
                _p.State = ParseState.Value;
            }
            else
            {
                _p.State = ParseState.Normal;
            }

            if (_defining != null)
            {
                // Only the end of the definition is acted on while a macro is defined.
                if (parameter == '&' && group == 'f' && letter == 'X' && value == 1)
                {
                    _defining.Body.RemoveRange(_escapeMark, _defining.Body.Count - _escapeMark);
                    _defining = null;
                }
                return;
            }
            Execute(parameter, group, letter, value, relative, hasValue, data);
        }

        // How many data bytes follow a command: the raster row *b#W, the font descriptor )s#W, the
        // character descriptor (s#W and transparent data &p#X.
        private int DataCount(char letter, double value)
        {
            char parameter = _p.Parameter;
            char group = _p.Group;
            bool data = (parameter == '*' && group == 'b' && letter == 'W') ||
                        (parameter == ')' && group == 's' && letter == 'W') ||
                        (parameter == '(' && group == 's' && letter == 'W') ||
                        (parameter == '&' && group == 'p' && letter == 'X');
            if (!data)
            {
                if (letter == 'W')
                {
                    throw NotModeled("the command " + parameter + group + "#W, which the LaserJet II does not have: the manual does not say whether its bytes are skipped");
                }
                return -1;
            }
            if (value < 0 || value != Math.Floor(value))
            {
                throw NotModeled("a byte count of " + value.ToString(CultureInfo.InvariantCulture) + " in " + parameter + group + "#" + letter);
            }
            if (value > 32767)
            {
                throw NotModeled("a byte count above 32767 in " + parameter + group + "#" + letter + " (p.10-15)");
            }
            return (int)value;
        }

        // ── Two-character commands ──

        private void TwoCharacterCommand(char c)
        {
            switch (c)
            {
                case 'E':
                    if (_macroDepth > 0)
                    {
                        throw NotModeled("ESC E inside a macro (p.12-6 note 3 forbids it)");
                    }
                    Reset();
                    return;
                case '9':
                    // Clear horizontal margins (p.5-11).
                    _s.LeftMargin = 0;
                    _s.RightMargin = LogicalWidth() * UnitsPerDot;
                    return;
                case '=':
                    // Half-line feed (p.6-11).
                    LineFeed(_s.Vmi / 2);
                    return;
                case 'Y':
                    // Display functions on (p.13-11).
                    _display = true;
                    _lastWasEsc = false;
                    return;
                case 'Z':
                    // Display functions off when it is not on: nothing to do.
                    return;
                default:
                    // Commands the printer does not have are ignored (p.1-3, p.13-2).
                    _ignored.Add("ESC " + c);
                    return;
            }
        }

        // ── Parameterized commands ──

        private void Execute(char parameter, char group, char letter, double value, bool relative, bool hasValue, byte[] data)
        {
            switch (parameter)
            {
                case '&':
                    switch (group)
                    {
                        case 'l':
                            PageControl(letter, value);
                            return;
                        case 'a':
                            CursorOrMargin(letter, value, relative);
                            return;
                        case 'k':
                            Motion(letter, value);
                            return;
                        case 'f':
                            StackOrMacro(letter, value);
                            return;
                        case 'd':
                            Underline(letter, value, hasValue);
                            return;
                        case 's':
                            if (letter == 'C')
                            {
                                // End-of-line wrap: 0 on, 1 off (p.13-10).
                                _s.Wrap = Choice("&s#C", value, 0, 1) == 0;
                                return;
                            }
                            break;
                        case 'p':
                            if (letter == 'X')
                            {
                                TransparentData(data);
                                return;
                            }
                            break;
                    }
                    break;
                case '*':
                    switch (group)
                    {
                        case 'p':
                            if (letter == 'X')
                            {
                                MoveX(relative ? _x + (value * UnitsPerDot) : value * UnitsPerDot);
                                return;
                            }
                            if (letter == 'Y')
                            {
                                MoveY(relative ? _y + (value * UnitsPerDot) : _s.TopMargin + (value * UnitsPerDot));
                                return;
                            }
                            break;
                        case 'c':
                            FontIdOrRectangle(letter, value);
                            return;
                        case 't':
                            if (letter == 'R')
                            {
                                RasterResolution(value);
                                return;
                            }
                            break;
                        case 'r':
                            if (letter == 'A')
                            {
                                StartRaster(value);
                                return;
                            }
                            if (letter == 'B')
                            {
                                EndRaster();
                                return;
                            }
                            break;
                        case 'b':
                            if (letter == 'W')
                            {
                                RasterRow(data);
                                return;
                            }
                            if (letter == 'M')
                            {
                                // The LaserJet II has no compression command: method 0 is what it
                                // always does; any other method would make it print the
                                // compressed bytes as dots, which we refuse to fake.
                                if (value != 0)
                                {
                                    throw NotModeled("raster compression method " + value.ToString(CultureInfo.InvariantCulture) + " (*b#M): the LaserJet II has no compression (chapter 11 lists none)");
                                }
                                _ignored.Add("*bM");
                                return;
                            }
                            break;
                    }
                    break;
                case '(':
                case ')':
                    FontCommand(parameter == ')', group, letter, value, hasValue, data);
                    return;
            }
            // Commands the printer does not have are ignored (p.1-3, p.13-2).
            _ignored.Add(parameter.ToString() + group + letter);
        }

        // &l: page control and copies.
        private void PageControl(char letter, double value)
        {
            switch (letter)
            {
                case 'X':
                    // Number of copies, 1-99 (p.4-3).
                    _s.Copies = Choice("&l#X", value, 1, 99);
                    return;
                case 'H':
                    PaperSource(Choice("&l#H", value, 0, 3));
                    return;
                case 'A':
                    SelectPageSize(SizeIndex(value));
                    return;
                case 'P':
                    PageLength(value);
                    return;
                case 'O':
                    SelectOrientation(Choice("&l#O", value, 0, 1));
                    return;
                case 'E':
                    TopMarginCommand(value);
                    return;
                case 'F':
                    TextLengthCommand(value);
                    return;
                case 'L':
                    // Perforation skip: 0 off, 1 on (p.5-14).
                    _s.PerfSkip = Choice("&l#L", value, 0, 1) == 1;
                    return;
                case 'C':
                    // VMI in 1/48 inch, 0-336, 4 decimals (p.5-16).
                    if (value < 0 || value > 336)
                    {
                        throw NotModeled("a VMI of " + value.ToString(CultureInfo.InvariantCulture) + " (p.5-16 allows 0-336)");
                    }
                    _s.Vmi = value * UnitsPer48;
                    return;
                case 'D':
                    // Lines per inch: only the listed values (p.5-17).
                    if (value != 1 && value != 2 && value != 3 && value != 4 && value != 6 && value != 8 && value != 12 && value != 16 && value != 24 && value != 48)
                    {
                        throw NotModeled(value.ToString(CultureInfo.InvariantCulture) + " lines per inch (p.5-17 lists 1, 2, 3, 4, 6, 8, 12, 16, 24, 48)");
                    }
                    _s.Vmi = UnitsPerInch / value;
                    return;
            }
            _ignored.Add("&l" + letter);
        }

        // &a: cursor by columns, decipoints and rows, and the margins.
        private void CursorOrMargin(char letter, double value, bool relative)
        {
            switch (letter)
            {
                case 'C':
                    // Columns of HMI from the logical page left edge, margins ignored (p.6-4).
                    MoveX(relative ? _x + (value * _s.Hmi) : value * _s.Hmi);
                    return;
                case 'H':
                    // Decipoints (p.6-5).
                    MoveX(relative ? _x + (value * UnitsPerDecipoint) : value * UnitsPerDecipoint);
                    return;
                case 'R':
                    // Rows of VMI from the top margin (p.6-8). A positive relative move may leave
                    // the page, which the manual does not describe further.
                    if (relative && value > 0 && _y + (value * _s.Vmi) > LogicalLength() * UnitsPerDot)
                    {
                        throw NotModeled("&a+#R past the bottom of the logical page (p.6-8 says only that the cursor moves off the page)");
                    }
                    MoveY(relative ? _y + (value * _s.Vmi) : _s.TopMargin + (value * _s.Vmi));
                    return;
                case 'V':
                    // Decipoints from the top margin (p.6-9).
                    MoveY(relative ? _y + (value * UnitsPerDecipoint) : _s.TopMargin + (value * UnitsPerDecipoint));
                    return;
                case 'L':
                    {
                        // The left edge of column # (p.5-9); ignored right of the right margin.
                        double margin = value * _s.Hmi;
                        if (value < 0 || margin > _s.RightMargin)
                        {
                            return;
                        }
                        _s.LeftMargin = margin;
                        if (_x < margin)
                        {
                            MoveX(margin);
                        }
                        return;
                    }
                case 'M':
                    {
                        // The right edge of column # (p.5-10), held to the logical page; ignored
                        // left of the left margin.
                        double margin = Math.Min((value + 1) * _s.Hmi, LogicalWidth() * UnitsPerDot);
                        if (value < 0 || margin < _s.LeftMargin)
                        {
                            return;
                        }
                        _s.RightMargin = margin;
                        if (_x > margin)
                        {
                            MoveX(margin);
                        }
                        return;
                    }
            }
            _ignored.Add("&a" + letter);
        }

        // &k: HMI, line termination and the alternate pitch.
        private void Motion(char letter, double value)
        {
            switch (letter)
            {
                case 'H':
                    // HMI in 1/120 inch, 0-840, 4 decimals (p.5-15).
                    if (value < 0 || value > 840)
                    {
                        throw NotModeled("an HMI of " + value.ToString(CultureInfo.InvariantCulture) + " (p.5-15 allows 0-840)");
                    }
                    _s.Hmi = value * UnitsPer120;
                    return;
                case 'G':
                    // Line termination (p.6-13).
                    _s.LineTermination = Choice("&k#G", value, 0, 3);
                    return;
                case 'S':
                    {
                        // Alternate pitch: 0 is 10 pitch, 2 is 16.66 pitch (Table A-4 p.A-14). The
                        // table does not say which font; it is read here as the primary pitch.
                        int choice = Choice("&k#S", value, 0, 2);
                        if (choice == 1)
                        {
                            throw NotModeled("&k1S (Table A-4 lists only 0 and 2)");
                        }
                        _s.Primary.Pitch = choice == 0 ? 10 : LinePrinterPitch;
                        Reselect(false, true);
                        return;
                    }
            }
            _ignored.Add("&k" + letter);
        }

        // &f: the cursor stack and the macros.
        private void StackOrMacro(char letter, double value)
        {
            switch (letter)
            {
                case 'S':
                    PushPop(Choice("&f#S", value, 0, 1));
                    return;
                case 'Y':
                    // Macro ID, 0-32767 (p.12-5).
                    _s.MacroId = Choice("&f#Y", value, 0, 32767);
                    return;
                case 'X':
                    MacroControl(Choice("&f#X", value, 0, 10));
                    return;
            }
            _ignored.Add("&f" + letter);
        }

        // &d: underline (p.8-24).
        private void Underline(char letter, double value, bool hasValue)
        {
            if (letter == '@')
            {
                FlushUnderline();
                _s.Underline = false;
                return;
            }
            if (letter == 'D')
            {
                if (hasValue && value == 3)
                {
                    throw NotModeled("the floating underline &d3D (p.8-24 does not give where it is drawn)");
                }
                if (value != 0)
                {
                    throw NotModeled("&d" + value.ToString(CultureInfo.InvariantCulture) + "D (p.8-24 lists 0 and 3)");
                }
                _s.Underline = true;
                return;
            }
            _ignored.Add("&d" + letter);
        }

        // *c: font ID, character code, font control and the rectangle commands.
        private void FontIdOrRectangle(char letter, double value)
        {
            switch (letter)
            {
                case 'D':
                    _s.FontId = Choice("*c#D", value, 0, 32767);
                    return;
                case 'E':
                    _s.CharCode = Choice("*c#E", value, 0, 255);
                    return;
                case 'F':
                    FontControl(Choice("*c#F", value, 0, 5));
                    return;
                case 'A':
                    // Width in dots (p.11-12).
                    _s.RectWidth = NonNegative("*c#A", value);
                    return;
                case 'H':
                    // Width in decipoints, rounded up to whole dots (p.11-13).
                    _s.RectWidth = Math.Ceiling(NonNegative("*c#H", value) * UnitsPerDecipoint / UnitsPerDot);
                    return;
                case 'B':
                    _s.RectHeight = NonNegative("*c#B", value);
                    return;
                case 'V':
                    _s.RectHeight = Math.Ceiling(NonNegative("*c#V", value) * UnitsPerDecipoint / UnitsPerDot);
                    return;
                case 'G':
                    _s.FillId = Choice("*c#G", value, 0, 100);
                    return;
                case 'P':
                    FillRectangle(Choice("*c#P", value, 0, 3));
                    return;
            }
            _ignored.Add("*c" + letter);
        }

        // ── Job and page control ──

        // ESC E: prints the partial page, restores the user default environment, deletes the
        // temporary fonts and macros and empties the cursor stack (p.4-2, p.3-5).
        private void Reset()
        {
            FinishPage();
            _rasterActive = false;
            _rasterRows.Clear();
            List<int> ids = new List<int>(_softFonts.Keys);
            for (int i = 0; i < ids.Count; i++)
            {
                if (!_softFonts[ids[i]].Permanent)
                {
                    _softFonts[ids[i]].Deleted = true;
                    _softFonts.Remove(ids[i]);
                }
            }
            List<int> macros = new List<int>(_macros.Keys);
            for (int i = 0; i < macros.Count; i++)
            {
                if (!_macros[macros[i]].Permanent)
                {
                    _macros.Remove(macros[i]);
                }
            }
            _overlayId = -1;
            _stackCount = 0;
            _shiftOut = false;
            _s = DefaultSettings(LetterIndex, 0);
            HomeCursor();
        }

        // &l#H: 0 ejects the page; 1-3 pick tray, manual feed or manual envelope feed. Each prints
        // the page and moves the cursor to the next one (p.5-2).
        private void PaperSource(int source)
        {
            FinishPage();
            if (source != 0)
            {
                _s.PaperSource = source;
            }
            _y = FirstLine();
        }

        // &l#A: prints the pages, sets the size and puts the margins, text length and top margin
        // to their defaults; the overlay is turned off and the cursor goes to the next page
        // (p.5-3).
        private void SelectPageSize(int index)
        {
            FinishPage();
            _s.Size = index;
            PageFormatDefaults();
            _overlayId = -1;
            HomeCursor();
        }

        // &l#O: prints the page, then the page length, margins, text length, HMI and VMI are set
        // again for the new orientation, the overlay is turned off and the fonts are chosen again
        // (p.5-6, p.8-5).
        private void SelectOrientation(int orientation)
        {
            FinishPage();
            _s.Orientation = orientation;
            _s.Vmi = 8 * UnitsPer48;
            PageFormatDefaults();
            _overlayId = -1;
            Reselect(false, false);
            Reselect(true, false);
            _s.Hmi = ActiveFont().Hmi;
            HomeCursor();
        }

        // &l#P: the page length in lines picks the paper size (p.5-4, Tables 5-1 and 5-2).
        private void PageLength(double lines)
        {
            if (_s.Vmi == 0)
            {
                return;
            }
            double vmi48 = _s.Vmi / UnitsPer48;
            if (lines * vmi48 / 48.0 > 14.0)
            {
                // Longer than the longest paper: ignored (p.5-4).
                return;
            }
            int code = -1;
            int l = (int)lines;
            bool six = Math.Abs(vmi48 - 8) < 1e-9;
            bool eight = Math.Abs(vmi48 - 6) < 1e-9;
            if (l == lines && (six || eight))
            {
                if (_s.Orientation == 0)
                {
                    if (l == (six ? 66 : 88)) code = 2;
                    else if (l == (six ? 84 : 112)) code = 3;
                    else if (l == (six ? 70 : 93)) code = 26;
                    else if (l == (six ? 63 : 84)) code = 1;
                }
                else
                {
                    if (l == (six ? 51 : 68)) code = 2;
                    else if (l == (six ? 49 : 66)) code = 26;
                    else if (l == (six ? 43 : 58)) code = 1;
                }
            }
            if (code < 0)
            {
                throw NotModeled("a page length of " + lines.ToString(CultureInfo.InvariantCulture) + " lines at a VMI of " + vmi48.ToString(CultureInfo.InvariantCulture) + " (Tables 5-1 and 5-2 p.5-5 list the lengths for 6 and 8 lines per inch only)");
            }
            SelectPageSize(SizeIndex(code));
        }

        // &l#E: the top margin in lines (p.5-12).
        private void TopMarginCommand(double lines)
        {
            if (_s.Vmi == 0 || lines < 0 || lines * _s.Vmi > LogicalLength() * UnitsPerDot)
            {
                return;
            }
            _s.TopMargin = lines * _s.Vmi;
            _s.TextLength = DefaultTextLength();
        }

        // &l#F: the text length in lines (p.5-13).
        private void TextLengthCommand(double lines)
        {
            if (_s.Vmi == 0 || lines < 0 || lines * _s.Vmi > (LogicalLength() * UnitsPerDot) - _s.TopMargin)
            {
                return;
            }
            if (lines != Math.Floor(lines))
            {
                throw NotModeled("a text length of " + lines.ToString(CultureInfo.InvariantCulture) + " lines (p.5-13 counts whole lines)");
            }
            _s.TextLength = (int)lines;
        }

        // The settings a page size, page length or orientation change puts back (p.5-3, p.5-6,
        // p.5-13).
        private void PageFormatDefaults()
        {
            _s.TopMargin = 150 * UnitsPerDot;
            _s.LeftMargin = 0;
            _s.RightMargin = LogicalWidth() * UnitsPerDot;
            _s.TextLength = DefaultTextLength();
        }

        // The user default text length: the whole lines between the top margin and half an inch
        // above the bottom of the logical page (p.5-13).
        private int DefaultTextLength()
        {
            if (_s.Vmi == 0)
            {
                return 0;
            }
            double room = (LogicalLength() * UnitsPerDot) - _s.TopMargin - (UnitsPerInch / 2.0);
            return room <= 0 ? 0 : (int)Math.Floor(room / _s.Vmi + 1e-9);
        }

        // ── Cursor ──

        // The cursor at the start of a page: the left margin on the first line.
        private void HomeCursor()
        {
            _x = _s.LeftMargin;
            _y = FirstLine();
        }

        // The first line of print: 72/100 of the line distance below the top margin (p.5-12).
        private double FirstLine()
        {
            return _s.TopMargin + (0.72 * _s.Vmi);
        }

        // The bottom of the text area.
        private double TextBottom()
        {
            return _s.TopMargin + (_s.TextLength * _s.Vmi);
        }

        // Moves the cursor across, held to the logical page (p.6-4 to 6-6); a move to the right
        // draws the underline (p.8-24).
        private void MoveX(double x)
        {
            double limit = LogicalWidth() * UnitsPerDot;
            if (x < 0) x = 0;
            if (x > limit) x = limit;
            if (x > _x)
            {
                UnderlineTo(_x, x);
            }
            _x = x;
        }

        // Moves the cursor down or up, held to the logical page (p.6-8 to 6-10).
        private void MoveY(double y)
        {
            double limit = LogicalLength() * UnitsPerDot;
            if (y < 0) y = 0;
            if (y > limit) y = limit;
            if (y != _y)
            {
                FlushUnderline();
            }
            _y = y;
        }

        // A line feed or half-line feed of a distance (p.6-12, p.5-14).
        private void LineFeed(double distance)
        {
            FlushUnderline();
            FinishTextLine();
            double y = _y + distance;
            if (_s.PerfSkip && y > TextBottom() + 1e-9)
            {
                // Perforation skip: to the top of the text area on the next page.
                FinishPage();
                _y = FirstLine();
                return;
            }
            if (!_s.PerfSkip && y > (LogicalLength() * UnitsPerDot) + 1e-9)
            {
                throw NotModeled("a line feed past the bottom of the logical page with perforation skip off (p.5-14 says only that such lines are lost)");
            }
            _y = y;
        }

        // A form feed: the page is printed and the cursor goes to the top of the text area of the
        // next page, at the same place across (p.6-12).
        private void FormFeed()
        {
            FinishTextLine();
            FinishPage();
            _y = FirstLine();
        }

        // &f#S: push (0) or pop (1) the cursor position; 20 deep, more is ignored (p.6-14).
        private void PushPop(int what)
        {
            if (what == 0)
            {
                if (_stackCount < CursorStackDepth)
                {
                    _stackX[_stackCount] = _x;
                    _stackY[_stackCount] = _y;
                    _stackCount++;
                }
                return;
            }
            if (_stackCount > 0)
            {
                _stackCount--;
                MoveY(_stackY[_stackCount]);
                FlushUnderline();
                _x = Math.Min(_stackX[_stackCount], LogicalWidth() * UnitsPerDot);
            }
        }

        // ── Bytes that are not escape sequences ──

        // A control code (Table A-2 p.A-2) or a character.
        private void Character(byte b)
        {
            switch (b)
            {
                case Cr:
                    CarriageReturn();
                    if (_s.LineTermination == 1 || _s.LineTermination == 3)
                    {
                        LineFeed(_s.Vmi);
                    }
                    return;
                case Lf:
                    if (_s.LineTermination >= 2)
                    {
                        CarriageReturn();
                    }
                    LineFeed(_s.Vmi);
                    return;
                case Ff:
                    if (_s.LineTermination >= 2)
                    {
                        CarriageReturn();
                    }
                    FormFeed();
                    return;
                case Bs:
                    Backspace();
                    return;
                case Ht:
                    HorizontalTab();
                    return;
                case So:
                case Si:
                    {
                        bool shift = b == So;
                        if (shift != _shiftOut)
                        {
                            _shiftOut = shift;
                            _s.Hmi = ActiveFont().Hmi;
                        }
                        return;
                    }
            }
            Font font = ActiveFont();
            if (b == Space && !(font.Kind == KindSoft && font.Spacing == 1 && font.Soft!.Chars.ContainsKey(Space)))
            {
                // A space control code moves one column (p.6-7).
                SpaceMove(_s.Hmi);
                return;
            }
            if (!LaserJet2SymbolSets.IsPrintable(font.Type, b))
            {
                throw NotModeled("byte " + b.ToString(CultureInfo.InvariantCulture) + ", which is no control code (Table A-2 p.A-2) and not printable in a font of type " + font.Type.ToString(CultureInfo.InvariantCulture) + " (Table 10-1 p.10-5)");
            }
            PrintCode(font, b, false);
        }

        // CR: to the left margin (p.6-7).
        private void CarriageReturn()
        {
            FlushUnderline();
            _x = _s.LeftMargin;
        }

        // BS: back one HMI for a fixed font; nothing at the left margin (p.6-7).
        private void Backspace()
        {
            Font font = ActiveFont();
            if (font.Spacing == 1)
            {
                throw NotModeled("backspace in a proportional font (p.6-7 centres the overstrike without saying on what)");
            }
            if (Math.Abs(_x - _s.LeftMargin) < 1e-9)
            {
                return;
            }
            if (_x < _s.LeftMargin || _x - _s.Hmi < _s.LeftMargin - 1e-9)
            {
                throw NotModeled("backspace that would cross the left margin (p.6-7 covers only the cursor at the margin)");
            }
            FlushUnderline();
            _x -= _s.Hmi;
        }

        // HT: to the next stop at the left margin and every 8th column, held to the right margin;
        // ignored when HMI is 0 (p.6-7).
        private void HorizontalTab()
        {
            if (_s.Hmi == 0)
            {
                return;
            }
            double step = 8 * _s.Hmi;
            double next = _s.LeftMargin;
            while (next <= _x + 1e-9)
            {
                next += step;
            }
            if (next > _s.RightMargin)
            {
                next = _s.RightMargin;
            }
            if (next > _x)
            {
                UnderlineTo(_x, next);
            }
            _x = next;
            _textLine.Append('\t');
        }

        // A space or other move that wraps or clips like a character (p.13-10).
        private void SpaceMove(double advance)
        {
            if (_x + advance > _s.RightMargin + 1e-9)
            {
                if (_s.Wrap)
                {
                    CarriageReturn();
                    LineFeed(_s.Vmi);
                }
                else
                {
                    MoveToRightMargin();
                    return;
                }
            }
            JoinSpace(advance);
            UnderlineTo(_x, _x + advance);
            _x += advance;
            _textLine.Append(' ');
        }

        // A space right after the text run being collected, one character wide, goes into the
        // run so a line of text stays one run.
        private void JoinSpace(double advance)
        {
            if (_run.Length == 0)
            {
                return;
            }
            double x = (EdgeLeft() + Dot(_x)) * DotPoints;
            double next = (EdgeLeft() + Dot(_x + advance)) * DotPoints;
            if (Math.Abs(Dot(_y) * DotPoints - _runBaseline) < 1e-9 &&
                Math.Abs(x - (_runX + (_run.Length * _runAdvance))) < 1e-9 &&
                Math.Abs(next - x - _runAdvance) < 1e-9)
            {
                _run.Append(' ');
            }
        }

        // A clipped character leaves the cursor at the right margin (p.13-10).
        private void MoveToRightMargin()
        {
            if (_s.RightMargin > _x)
            {
                UnderlineTo(_x, _s.RightMargin);
            }
            _x = _s.RightMargin;
        }

        // &p#X: every byte is printed when the font has a character for it, else a space
        // (p.8-23).
        private void TransparentData(byte[] data)
        {
            Font font = ActiveFont();
            for (int i = 0; i < data.Length; i++)
            {
                PrintCode(font, data[i], true);
            }
        }

        // Display functions: every byte is printed; CR is printed and then done as CR-LF, and
        // ESC Z is printed and then ends the mode (p.13-11).
        private void DisplayByte(byte b)
        {
            Font font = ActiveFont();
            PrintCode(font, b, true);
            if (b == Cr)
            {
                CarriageReturn();
                LineFeed(_s.Vmi);
            }
            if (_lastWasEsc && b == (byte)'Z')
            {
                _display = false;
            }
            _lastWasEsc = b == Esc;
        }

        // Prints one character code in a font; with spaceIfMissing a code the font cannot print
        // goes out as a control code space (p.8-23, p.13-11).
        private void PrintCode(Font font, int code, bool spaceIfMissing)
        {
            if (font.Kind == KindSoft)
            {
                SoftFont soft = font.Soft!;
                if (!LaserJet2SymbolSets.IsPrintable(soft.Type, code) && !spaceIfMissing)
                {
                    throw NotModeled("byte " + code.ToString(CultureInfo.InvariantCulture) + " in a soft font of type " + soft.Type.ToString(CultureInfo.InvariantCulture));
                }
                if (!soft.Chars.TryGetValue(code, out SoftChar? ch) || !LaserJet2SymbolSets.IsPrintable(soft.Type, code))
                {
                    // A character that is not there prints a control code space (p.13-5).
                    SpaceMove(_s.Hmi);
                    return;
                }
                PrintSoft(font, soft, ch, code);
                return;
            }

            char glyph = '\0';
            LaserJet2CharacterLookup found = LaserJet2CharacterLookup.Undefined;
            if (LaserJet2SymbolSets.IsPrintable(font.Type, code))
            {
                found = LaserJet2SymbolSets.Lookup(font.SymbolSet, code, out glyph);
            }
            if (found == LaserJet2CharacterLookup.NoTable)
            {
                throw NotModeled("code " + code.ToString(CultureInfo.InvariantCulture) + " in symbol set " + LaserJet2SymbolSets.Name(font.SymbolSet) + ", which the manual has no table for");
            }
            if (found == LaserJet2CharacterLookup.Undefined || glyph == ' ')
            {
                SpaceMove(_s.Hmi);
                return;
            }
            PrintInternal(font, glyph);
        }

        // An internal font character: a text run in the Courier stand-in.
        private void PrintInternal(Font font, char glyph)
        {
            double advance = _s.Hmi;
            if (!WrapOrClip(advance))
            {
                return;
            }
            int xDot = Dot(_x);
            int baseline = Dot(_y);
            if (CellPrintable(font, xDot, baseline))
            {
                UseFont(font);
                double size = PrinterPage.PointsPerInch / font.Pitch / PrinterPageDrawing.CourierAdvance;
                string name = FontName(font);
                PrinterTextStyle style = font.Kind == KindCourierBold ? PrinterTextStyle.Bold : PrinterTextStyle.None;
                double x = (EdgeLeft() + xDot) * DotPoints;
                double y = baseline * DotPoints;
                bool joins = _run.Length > 0 && name == _runFont && Math.Abs(y - _runBaseline) < 1e-9 &&
                             Math.Abs(x - (_runX + (_run.Length * _runAdvance))) < 1e-9;
                if (!joins)
                {
                    FlushRun();
                    _runFont = name;
                    _runSize = size;
                    _runStyle = style;
                    _runX = x;
                    _runBaseline = y;
                    _runAdvance = size * PrinterPageDrawing.CourierAdvance;
                }
                _run.Append(glyph);
                _pageUsed = true;
            }
            UnderlineTo(_x, _x + advance);
            _x += advance;
            _textLine.Append(glyph);
        }

        // A soft font character: its own dots.
        private void PrintSoft(Font font, SoftFont soft, SoftChar ch, int code)
        {
            if (!ch.Complete)
            {
                throw NotModeled("printing soft font character " + code.ToString(CultureInfo.InvariantCulture) + " before all its data arrived");
            }
            double advance = soft.Spacing == 1 ? ch.DeltaDots * (double)UnitsPerDot : _s.Hmi;
            if (!WrapOrClip(advance))
            {
                return;
            }
            int xDot = Dot(_x);
            int baseline = Dot(_y);
            if (CellPrintable(font, xDot, baseline))
            {
                FlushRun();
                UseFont(font);
                int rowBytes = (ch.Width + 7) / 8;
                int left;
                int top;
                int cols;
                int rows;
                byte[] dots;
                if (soft.Orientation == 0)
                {
                    left = xDot + ch.Left;
                    top = baseline - ch.Top;
                    cols = ch.Width;
                    rows = ch.Height;
                    dots = ch.Data;
                }
                else
                {
                    // Landscape: the data runs along the physical page (Figure 10-7 p.10-20). A
                    // dot at row i, column j of the data is (top - i) across and (left + j) down
                    // from the reference point on the turned page.
                    cols = ch.Height;
                    rows = ch.Width;
                    left = xDot + ch.Top - (ch.Height - 1);
                    top = baseline + ch.Left;
                    int outBytes = (cols + 7) / 8;
                    dots = new byte[outBytes * rows];
                    for (int c = 0; c < cols; c++)
                    {
                        int i = ch.Height - 1 - c;
                        for (int r = 0; r < rows; r++)
                        {
                            if ((ch.Data[(i * rowBytes) + (r >> 3)] & (0x80 >> (r & 7))) != 0)
                            {
                                dots[(r * outBytes) + (c >> 3)] |= (byte)(0x80 >> (c & 7));
                            }
                        }
                    }
                }
                Page().Add(PrinterPageItem.BitImage((EdgeLeft() + left) * DotPoints, top * DotPoints, cols, rows, DotPoints, DotPoints, dots));
                _pageUsed = true;
                if (!_pageSoftFonts.Contains(soft.Id))
                {
                    _pageSoftFonts.Add(soft.Id);
                }
            }
            UnderlineTo(_x, _x + advance);
            _x += advance;
            _textLine.Append(code >= 32 && code < 127 ? (char)code : '?');
        }

        // End-of-line wrap or clipping before a character (p.13-10); false when the character is
        // clipped.
        private bool WrapOrClip(double advance)
        {
            if (_x + advance <= _s.RightMargin + 1e-9)
            {
                return true;
            }
            if (_s.Wrap)
            {
                CarriageReturn();
                LineFeed(_s.Vmi);
                return true;
            }
            MoveToRightMargin();
            return false;
        }

        // Whether a character's cell is wholly in the printable area (p.2-7).
        private bool CellPrintable(Font font, int xDot, int baseline)
        {
            int width = LogicalWidth();
            int top = PrintTop();
            int bottom = PrintBottom();
            if (font.Kind == KindLinePrinter)
            {
                // The Line Printer cell is not given anywhere. Its left edge is at the reference
                // point (our reading, as for Courier), so only the right, top and bottom edges
                // can be in doubt.
                if (xDot < 0 || xDot > width - LinePrinterGuard || baseline < top + LinePrinterGuard || baseline > bottom - LinePrinterGuard)
                {
                    throw NotModeled("a Line Printer character near the edge of the printable area: the manual gives no cell for the internal Line Printer font, so whether it prints (p.2-7) is unknown");
                }
                return true;
            }
            int cellWidth = CourierCellWidth;
            int cellHeight = CourierCellHeight;
            int above = CourierBaseline;
            if (font.Kind == KindSoft)
            {
                cellWidth = font.Soft!.CellWidth;
                cellHeight = font.Soft.CellHeight;
                above = font.Soft.Baseline;
            }
            int cellTop = baseline - above;
            return xDot >= 0 && xDot + cellWidth <= width && cellTop >= top && cellTop + cellHeight <= bottom;
        }

        // Counts a font on the page: 16 fonts per page at most (p.8-3).
        private void UseFont(Font font)
        {
            if (_pageFonts.Contains(font.Key))
            {
                return;
            }
            if (_pageFonts.Count >= MaxFontsPerPage)
            {
                throw NotModeled("a 17th font on one page (p.8-3 allows 16)");
            }
            _pageFonts.Add(font.Key);
        }

        // ── Underline ──

        // The fixed underline under a move to the right (p.8-24).
        private void UnderlineTo(double from, double to)
        {
            if (!_s.Underline)
            {
                return;
            }
            int start = Dot(from);
            int end = Dot(to);
            int baseline = Dot(_y);
            if (_ulActive && baseline == _ulBaseline && start == _ulEnd)
            {
                _ulEnd = end;
                return;
            }
            FlushUnderline();
            _ulActive = true;
            _ulStart = start;
            _ulEnd = end;
            _ulBaseline = baseline;
        }

        // Places the underline collected so far, clipped to the printable area.
        private void FlushUnderline()
        {
            if (!_ulActive)
            {
                return;
            }
            _ulActive = false;
            int top = _ulBaseline + UnderlineGap;
            int bottom = top + UnderlineThickness;
            int left = Math.Max(_ulStart, 0);
            int right = Math.Min(_ulEnd, LogicalWidth());
            top = Math.Max(top, PrintTop());
            bottom = Math.Min(bottom, PrintBottom());
            if (right <= left || bottom <= top)
            {
                return;
            }
            FlushRun();
            Page().Add(PrinterPageItem.FilledRectangle((EdgeLeft() + left) * DotPoints, top * DotPoints, (right - left) * DotPoints, (bottom - top) * DotPoints));
            _pageUsed = true;
        }

        // Places the text run collected so far.
        private void FlushRun()
        {
            if (_run.Length == 0)
            {
                return;
            }
            Page().Add(PrinterPageItem.TextRun(_runX, _runBaseline, _run.ToString(), _runFont, _runSize, _runStyle));
            _run.Clear();
        }

        // Places everything still being collected.
        private void FlushPending()
        {
            FlushRun();
            FlushUnderline();
            FlushRaster();
        }

        // ── Raster graphics and rectangles ──

        // *t#R: 75, 100, 150 or 300 dots per inch, fixed while raster graphics runs (p.11-4).
        private void RasterResolution(double value)
        {
            if (value != 75 && value != 100 && value != 150 && value != 300)
            {
                throw NotModeled("a raster resolution of " + value.ToString(CultureInfo.InvariantCulture) + " (p.11-4 lists 75, 100, 150, 300)");
            }
            if (!_rasterActive)
            {
                _s.RasterResolution = (int)value;
            }
        }

        // *r#A: the left raster margin at x 0 or at the cursor (p.11-5).
        private void StartRaster(double value)
        {
            int where = Choice("*r#A", value, 0, 1);
            if (_s.Orientation != 0)
            {
                throw NotModeled("raster graphics in landscape (p.11-7 shows the row direction but not where the margin and the next row go)");
            }
            _s.RasterLeft = where == 0 ? 0 : _x;
            _rasterActive = true;
            CheckStartsPrintable(_s.RasterLeft, _y, "raster graphics");
        }

        // *rB: the end of the raster image (p.11-8).
        private void EndRaster()
        {
            FlushRaster();
            _rasterActive = false;
        }

        // *b#W: one row at the cursor's y from the raster margin; the cursor goes to the next row
        // at the margin (p.11-6).
        private void RasterRow(byte[] data)
        {
            if (!_rasterActive)
            {
                throw NotModeled("a raster row (*b#W) with no start raster graphics command (p.11-5 does not say what happens)");
            }
            int scale = DotsPerInch / _s.RasterResolution;
            int left = Dot(_s.RasterLeft);
            int top = Dot(_y);
            int width = data.Length * 8;
            if (data.Length > 0)
            {
                bool clipped = left + (width * scale) > LogicalWidth() || top < PrintTop() || top + scale > PrintBottom();
                if (clipped)
                {
                    FlushRaster();
                    ClippedRow(data, left, top, scale);
                }
                else
                {
                    if (_rasterRows.Count > 0 && (scale != _blockScale || left != _blockLeft || top != _blockTop + (_rasterRows.Count * _blockScale)))
                    {
                        FlushRaster();
                    }
                    if (_rasterRows.Count == 0)
                    {
                        _blockScale = scale;
                        _blockLeft = left;
                        _blockTop = top;
                        _blockWidth = 0;
                    }
                    _rasterRows.Add(data);
                    if (width > _blockWidth)
                    {
                        _blockWidth = width;
                    }
                }
            }
            FlushUnderline();
            _x = _s.RasterLeft;
            _y += scale * UnitsPerDot;
        }

        // A row that crosses the edge of the printable area, drawn in dots and clipped (p.11-6).
        private void ClippedRow(byte[] data, int left, int top, int scale)
        {
            int width = LogicalWidth();
            int firstColumn = 0;
            int lastColumn = Math.Min((data.Length * 8 * scale) - 1, width - 1 - left);
            int firstRow = Math.Max(top, PrintTop());
            int lastRow = Math.Min(top + scale, PrintBottom()) - 1;
            if (lastColumn < firstColumn || lastRow < firstRow)
            {
                return;
            }
            int columns = lastColumn - firstColumn + 1;
            int rows = lastRow - firstRow + 1;
            int outBytes = (columns + 7) / 8;
            byte[] dots = new byte[outBytes * rows];
            bool any = false;
            for (int c = 0; c < columns; c++)
            {
                int bit = c / scale;
                if ((data[bit >> 3] & (0x80 >> (bit & 7))) == 0)
                {
                    continue;
                }
                any = true;
                for (int r = 0; r < rows; r++)
                {
                    dots[(r * outBytes) + (c >> 3)] |= (byte)(0x80 >> (c & 7));
                }
            }
            if (!any)
            {
                return;
            }
            FlushRun();
            Page().Add(PrinterPageItem.BitImage((EdgeLeft() + left) * DotPoints, firstRow * DotPoints, columns, rows, DotPoints, DotPoints, dots));
            _pageUsed = true;
        }

        // Places the raster rows collected so far as one image at the raster resolution.
        private void FlushRaster()
        {
            if (_rasterRows.Count == 0)
            {
                return;
            }
            int rows = _rasterRows.Count;
            int width = _blockWidth;
            int rowBytes = (width + 7) / 8;
            byte[] dots = new byte[rowBytes * rows];
            bool any = false;
            for (int r = 0; r < rows; r++)
            {
                byte[] row = _rasterRows[r];
                Array.Copy(row, 0, dots, r * rowBytes, row.Length);
                for (int i = 0; i < row.Length && !any; i++)
                {
                    any = row[i] != 0;
                }
            }
            _rasterRows.Clear();
            if (!any)
            {
                return;
            }
            FlushRun();
            double size = _blockScale * DotPoints;
            Page().Add(PrinterPageItem.BitImage((EdgeLeft() + _blockLeft) * DotPoints, _blockTop * DotPoints, width, rows, size, size, dots));
            _pageUsed = true;
        }

        // *c#P: fill the rectangle at the cursor; the cursor does not move (p.11-15 to 11-19).
        // A shaded fill at area fill ID 100 is the 100% level, which Figure 11-5 p.11-16 draws
        // solid black: every dot is printed, the same as a black rule. The Windows 3.1 HPPCL
        // driver draws its underlines and lines this way (*c100g then *c2P).
        private void FillRectangle(int pattern)
        {
            if (pattern == 1)
            {
                throw NotModeled("*c1P (p.11-18 lists 0, 2 and 3)");
            }
            if (pattern == 2 && _s.FillId != 100)
            {
                throw NotModeled("a shaded fill (*c2P, level " + _s.FillId.ToString(CultureInfo.InvariantCulture) + "): Figure 11-5 p.11-16 draws each shading level below 100% but gives no dot cell or scale");
            }
            if (pattern == 3)
            {
                throw NotModeled("a pattern fill (*c3P, pattern " + _s.FillId.ToString(CultureInfo.InvariantCulture) + "): Figure 11-6 p.11-17 draws the six patterns but gives no dot cell or scale");
            }
            int left = Dot(_x);
            int top = Dot(_y);
            int width = (int)_s.RectWidth;
            int height = (int)_s.RectHeight;
            if (width == 0 || height == 0)
            {
                return;
            }
            CheckStartsPrintable(_x, _y, "a rule");
            int right = Math.Min(left + width, LogicalWidth());
            int bottom = Math.Min(top + height, PrintBottom());
            if (right <= left || bottom <= top)
            {
                return;
            }
            FlushRun();
            Page().Add(PrinterPageItem.FilledRectangle((EdgeLeft() + left) * DotPoints, top * DotPoints, (right - left) * DotPoints, (bottom - top) * DotPoints));
            _pageUsed = true;
        }

        // Raster and rules are clipped only when they start in the printable area (p.2-7).
        private void CheckStartsPrintable(double x, double y, string what)
        {
            int xDot = Dot(x);
            int yDot = Dot(y);
            if (xDot < 0 || xDot >= LogicalWidth() || yDot < PrintTop() || yDot >= PrintBottom())
            {
                throw NotModeled(what + " that starts outside the printable area (p.2-7 gives clipping only for a start inside it)");
            }
        }

        // ── Fonts ──

        // ( and ) commands: characteristics, symbol set, ID, default font and the descriptors.
        private void FontCommand(bool secondary, char group, char letter, double value, bool hasValue, byte[] data)
        {
            if (group == 's')
            {
                if (letter == 'W')
                {
                    if (_macroDepth > 0)
                    {
                        throw NotModeled("a font download inside a macro (p.12-6 note 4 forbids it)");
                    }
                    if (secondary)
                    {
                        FontDescriptor(data);
                    }
                    else
                    {
                        CharacterDownload(data);
                    }
                    return;
                }
                Characteristic(secondary, letter, value);
                return;
            }
            if (group != ' ')
            {
                _ignored.Add((secondary ? ")" : "(") + group + letter);
                return;
            }
            if (letter == 'X')
            {
                SelectById(secondary, Choice("(#X", value, 0, 32767));
                return;
            }
            if (letter == '@')
            {
                if (value != 3)
                {
                    throw NotModeled("(" + value.ToString(CultureInfo.InvariantCulture) + "@ (p.8-22 gives only 3@)");
                }
                // The default font's characteristics, all but orientation (p.8-22).
                FontRequest request = DefaultRequest();
                SetRequest(secondary, request);
                Reselect(secondary, true);
                return;
            }
            if (letter < 'A' || letter > 'V' || value < 0 || value > 2047 || value != Math.Floor(value))
            {
                throw NotModeled("the symbol set " + value.ToString(CultureInfo.InvariantCulture) + letter + " (p.10-6 allows 0-2047 and A-V)");
            }
            // A symbol set that no font has leaves the previous one (p.8-6).
            int set = LaserJet2SymbolSets.FromCommand((int)value, letter);
            if (!SymbolSetExists(set))
            {
                return;
            }
            FontRequest r = Request(secondary);
            r.SymbolSet = set;
            SetRequest(secondary, r);
            Reselect(secondary, true);
        }

        // (s and )s characteristics (p.8-9 to 8-17).
        private void Characteristic(bool secondary, char letter, double value)
        {
            FontRequest r = Request(secondary);
            bool resetsHmi = true;
            switch (letter)
            {
                case 'P':
                    r.Spacing = Choice("(s#P", value, 0, 1);
                    break;
                case 'H':
                    if (value <= 0)
                    {
                        throw NotModeled("a pitch of " + value.ToString(CultureInfo.InvariantCulture) + " characters per inch");
                    }
                    r.Pitch = value;
                    break;
                case 'V':
                    if (value <= 0)
                    {
                        throw NotModeled("a height of " + value.ToString(CultureInfo.InvariantCulture) + " points");
                    }
                    r.Height = value;
                    break;
                case 'S':
                    r.Style = Choice("(s#S", value, 0, 1);
                    resetsHmi = false;
                    break;
                case 'B':
                    if (value < -7 || value > 7 || value != Math.Floor(value))
                    {
                        throw NotModeled("a stroke weight of " + value.ToString(CultureInfo.InvariantCulture) + " (p.8-14 allows -7 to 7)");
                    }
                    r.Weight = (int)value;
                    resetsHmi = false;
                    break;
                case 'T':
                    if (value > 255)
                    {
                        // The series II ignores a typeface above 255 (PCL 5 Comparison Guide
                        // 5961-0702, Table 2-7 note 1).
                        return;
                    }
                    r.Typeface = Choice("(s#T", value, 0, 255);
                    resetsHmi = false;
                    break;
                default:
                    _ignored.Add((secondary ? ")s" : "(s") + letter);
                    return;
            }
            SetRequest(secondary, r);
            Reselect(secondary, resetsHmi);
        }

        // (#X / )#X: a soft font by ID. Nothing changes when there is no such font or its
        // orientation is not the page's (p.9-6, p.13-5).
        private void SelectById(bool secondary, int id)
        {
            if (!_softFonts.TryGetValue(id, out SoftFont? soft) || soft.Orientation != _s.Orientation)
            {
                return;
            }
            Font font = soft.Font;
            FontRequest r = Request(secondary);
            double pitch = r.Pitch;
            r = font.AsRequest();
            if (font.Spacing == 1)
            {
                r.Pitch = pitch;
            }
            SetRequest(secondary, r);
            if (secondary) _s.SecondaryFont = font;
            else _s.PrimaryFont = font;
            if (secondary == _shiftOut)
            {
                _s.Hmi = font.Hmi;
            }
        }

        // Chooses the primary or secondary font again from its characteristics; with resetHmi the
        // HMI becomes the pitch of the active font (p.5-15, p.13-4).
        private void Reselect(bool secondary, bool resetHmi)
        {
            Font font = SelectFont(Request(secondary));
            if (secondary) _s.SecondaryFont = font;
            else _s.PrimaryFont = font;
            if (resetHmi && secondary == _shiftOut)
            {
                _s.Hmi = font.Hmi;
            }
        }

        // The eight steps of font selection (p.8-20, p.8-21).
        private Font SelectFont(FontRequest r)
        {
            // 1. Orientation; 2. symbol set, or the previous one when no font has it.
            List<Font> fonts = Candidates(r.SymbolSet);
            if (fonts.Count == 0)
            {
                Font? previous = r.Secondary ? _s.SecondaryFont : _s.PrimaryFont;
                if (previous != null)
                {
                    fonts = Candidates(previous.SymbolSet);
                }
            }
            if (fonts.Count == 0)
            {
                throw NotModeled("font selection when no font has the symbol set " + LaserJet2SymbolSets.Name(r.SymbolSet) + " or the one before it");
            }

            // 3. Spacing and pitch.
            List<Font> wanted = Filter(fonts, r.Spacing);
            if (wanted.Count > 0)
            {
                fonts = wanted;
                if (r.Spacing == 0)
                {
                    fonts = ByPitch(fonts, r.Pitch);
                }
            }
            else if (r.Spacing == 1)
            {
                // Proportional asked, none there: fixed in the current pitch.
                fonts = ByPitch(Filter(fonts, 0), r.Pitch);
            }
            else
            {
                // Fixed asked, none there: proportional, pitch ignored.
                fonts = Filter(fonts, 1);
            }

            // 4. Height: within a quarter point counts as equal, else the closest (ties kept).
            fonts = ByHeight(fonts, r.Height);

            // 5. Style, when there.
            List<Font> styled = new List<Font>();
            for (int i = 0; i < fonts.Count; i++)
            {
                if (fonts[i].Style == r.Style) styled.Add(fonts[i]);
            }
            if (styled.Count > 0) fonts = styled;

            // 6. Stroke weight.
            fonts = ByWeight(fonts, r.Weight);

            // 7. Typeface, when there.
            List<Font> face = new List<Font>();
            for (int i = 0; i < fonts.Count; i++)
            {
                if (fonts[i].Typeface == r.Typeface) face.Add(fonts[i]);
            }
            if (face.Count > 0) fonts = face;

            // 8. Soft font with the lowest ID, then internal (no cartridges here).
            Font best = fonts[0];
            for (int i = 1; i < fonts.Count; i++)
            {
                Font f = fonts[i];
                if (f.Kind == KindSoft && (best.Kind != KindSoft || f.Soft!.Id < best.Soft!.Id))
                {
                    best = f;
                }
            }
            return best;
        }

        // The fonts of the page orientation in a symbol set: the internal fonts when they carry it
        // (Table 8-5 p.8-18), and the soft fonts.
        private List<Font> Candidates(int set)
        {
            List<Font> fonts = new List<Font>();
            if (LaserJet2SymbolSets.IsInternal(set))
            {
                fonts.Add(Font.Internal(KindCourier, set, _s.Orientation));
                fonts.Add(Font.Internal(KindCourierBold, set, _s.Orientation));
                fonts.Add(Font.Internal(KindLinePrinter, set, _s.Orientation));
            }
            List<int> ids = new List<int>(_softFonts.Keys);
            for (int i = 0; i < ids.Count; i++)
            {
                SoftFont soft = _softFonts[ids[i]];
                if (soft.Orientation == _s.Orientation && soft.SymbolSet == set)
                {
                    fonts.Add(soft.Font);
                }
            }
            return fonts;
        }

        private static List<Font> Filter(List<Font> fonts, int spacing)
        {
            List<Font> result = new List<Font>();
            for (int i = 0; i < fonts.Count; i++)
            {
                if (fonts[i].Spacing == spacing) result.Add(fonts[i]);
            }
            return result;
        }

        // The pitch asked for, else the next greater, else the closest lesser (p.8-11).
        private static List<Font> ByPitch(List<Font> fonts, double pitch)
        {
            double exact = double.NaN;
            double greater = double.MaxValue;
            double lesser = double.MinValue;
            for (int i = 0; i < fonts.Count; i++)
            {
                double p = fonts[i].Pitch;
                if (Math.Abs(p - pitch) < 0.005) exact = p;
                else if (p > pitch && p < greater) greater = p;
                else if (p < pitch && p > lesser) lesser = p;
            }
            double pick = !double.IsNaN(exact) ? exact : (greater != double.MaxValue ? greater : lesser);
            List<Font> result = new List<Font>();
            for (int i = 0; i < fonts.Count; i++)
            {
                if (Math.Abs(fonts[i].Pitch - pick) < 0.005) result.Add(fonts[i]);
            }
            return result;
        }

        private static List<Font> ByHeight(List<Font> fonts, double height)
        {
            List<Font> result = new List<Font>();
            for (int i = 0; i < fonts.Count; i++)
            {
                if (Math.Abs(fonts[i].Height - height) <= 0.25) result.Add(fonts[i]);
            }
            if (result.Count > 0)
            {
                return result;
            }
            double best = double.MaxValue;
            for (int i = 0; i < fonts.Count; i++)
            {
                best = Math.Min(best, Math.Abs(fonts[i].Height - height));
            }
            for (int i = 0; i < fonts.Count; i++)
            {
                if (Math.Abs(Math.Abs(fonts[i].Height - height) - best) < 1e-9) result.Add(fonts[i]);
            }
            return result;
        }

        // The weight asked for; else for 0 and up the next thicker, then the closest thinner; for
        // below 0 the next thinner, then the closest thicker (p.8-14).
        private static List<Font> ByWeight(List<Font> fonts, int weight)
        {
            int thicker = int.MaxValue;
            int thinner = int.MinValue;
            bool exact = false;
            for (int i = 0; i < fonts.Count; i++)
            {
                int w = fonts[i].Weight;
                if (w == weight) exact = true;
                else if (w > weight && w < thicker) thicker = w;
                else if (w < weight && w > thinner) thinner = w;
            }
            int pick;
            if (exact) pick = weight;
            else if (weight >= 0) pick = thicker != int.MaxValue ? thicker : thinner;
            else pick = thinner != int.MinValue ? thinner : thicker;
            List<Font> result = new List<Font>();
            for (int i = 0; i < fonts.Count; i++)
            {
                if (fonts[i].Weight == pick) result.Add(fonts[i]);
            }
            return result;
        }

        // Whether any font has a symbol set.
        private bool SymbolSetExists(int set)
        {
            if (LaserJet2SymbolSets.IsInternal(set))
            {
                return true;
            }
            List<int> ids = new List<int>(_softFonts.Keys);
            for (int i = 0; i < ids.Count; i++)
            {
                if (_softFonts[ids[i]].SymbolSet == set) return true;
            }
            return false;
        }

        private FontRequest Request(bool secondary)
        {
            return secondary ? _s.Secondary : _s.Primary;
        }

        private void SetRequest(bool secondary, FontRequest r)
        {
            r.Secondary = secondary;
            if (secondary) _s.Secondary = r;
            else _s.Primary = r;
        }

        // The font the next character prints in.
        private Font ActiveFont()
        {
            return (_shiftOut ? _s.SecondaryFont : _s.PrimaryFont)!;
        }

        // The name a text run asks for.
        private static string FontName(Font font)
        {
            switch (font.Kind)
            {
                case KindCourier:
                    return FontPrefix + "Courier 10";
                case KindCourierBold:
                    return FontPrefix + "Courier Bold 10";
                case KindLinePrinter:
                    return FontPrefix + "Line Printer 16.66";
                default:
                    return FontPrefix + "soft font " + font.Soft!.Id.ToString(CultureInfo.InvariantCulture);
            }
        }

        // The factory default font characteristics (Table 3-1 p.3-2).
        private static FontRequest DefaultRequest()
        {
            FontRequest r = new FontRequest();
            r.SymbolSet = LaserJet2SymbolSets.Roman8;
            r.Spacing = 0;
            r.Pitch = 10;
            r.Height = 12;
            r.Style = 0;
            r.Weight = 0;
            r.Typeface = 3;
            return r;
        }

        // ── Soft fonts ──

        // *c#F: font control (p.9-5).
        private void FontControl(int what)
        {
            if (_macroDepth > 0)
            {
                throw NotModeled("font control inside a macro (p.12-6 note 4 forbids it)");
            }
            switch (what)
            {
                case 0:
                case 1:
                    {
                        List<int> ids = new List<int>(_softFonts.Keys);
                        for (int i = 0; i < ids.Count; i++)
                        {
                            if (what == 0 || !_softFonts[ids[i]].Permanent)
                            {
                                DeleteFont(ids[i]);
                            }
                        }
                        return;
                    }
                case 2:
                    DeleteFont(_s.FontId);
                    return;
                case 3:
                    throw NotModeled("*c3F (p.9-5 lists 0, 1, 2, 4 and 5)");
                case 4:
                case 5:
                    if (_softFonts.TryGetValue(_s.FontId, out SoftFont? soft))
                    {
                        soft.Permanent = what == 5;
                    }
                    return;
            }
        }

        // Deletes a soft font. If the page uses it, the page is printed; a deleted primary or
        // secondary font is chosen again from its characteristics (p.9-5).
        private void DeleteFont(int id)
        {
            if (!_softFonts.TryGetValue(id, out SoftFont? soft))
            {
                return;
            }
            FlushRun();
            if (_pageSoftFonts.Contains(id))
            {
                FinishPage();
            }
            soft.Deleted = true;
            _softFonts.Remove(id);
            bool primary = ReferenceEquals(_s.PrimaryFont, soft.Font);
            bool secondary = ReferenceEquals(_s.SecondaryFont, soft.Font);
            if (primary) Reselect(false, !_shiftOut);
            if (secondary) Reselect(true, _shiftOut);
        }

        // )s#W: the font descriptor for the font ID (Figure 10-2 p.10-4, p.10-5 to 10-12). A font
        // already on the ID is deleted; a descriptor with a value out of range is discarded.
        private void FontDescriptor(byte[] d)
        {
            if (d.Length < 64)
            {
                throw NotModeled("a font descriptor of " + d.Length.ToString(CultureInfo.InvariantCulture) + " bytes (Figure 10-2 p.10-4 has 64)");
            }
            int id = _s.FontId;
            DeleteFont(id);
            SoftFont f = new SoftFont();
            f.Id = id;
            f.Type = d[3];
            f.Baseline = Word(d, 6);
            f.CellWidth = Word(d, 8);
            f.CellHeight = Word(d, 10);
            f.Orientation = d[12];
            f.Spacing = d[13];
            f.SymbolSet = Word(d, 14);
            f.Pitch = Word(d, 16);
            f.HeightQuarterDots = Word(d, 18);
            f.Style = d[23];
            f.Weight = (sbyte)d[24];
            f.Typeface = d[25];
            bool valid = f.Type <= 2 && f.CellWidth >= 1 && f.CellWidth <= 4200 && f.CellHeight >= 1 && f.CellHeight <= 4200 &&
                         f.Baseline <= f.CellHeight - 1 && f.Orientation <= 1 && f.Spacing <= 1 &&
                         f.Pitch <= 16800 && f.HeightQuarterDots <= 10922;
            if (!valid)
            {
                return;
            }
            if (f.Pitch == 0)
            {
                throw NotModeled("a soft font with a pitch of 0");
            }
            if (_softFonts.Count >= MaxSoftFonts)
            {
                throw NotModeled("a 33rd soft font (p.9-2 allows up to 32)");
            }
            f.Font = Font.FromSoft(f);
            _softFonts[id] = f;
        }

        // (s#W: a character descriptor and its data, or a continuation, for the character code of
        // the font ID (Figure 10-4 p.10-16, p.10-17 to 10-25).
        private void CharacterDownload(byte[] d)
        {
            if (!_softFonts.TryGetValue(_s.FontId, out SoftFont? font))
            {
                throw NotModeled("a character download for font ID " + _s.FontId.ToString(CultureInfo.InvariantCulture) + ", which has no font descriptor");
            }
            if (d.Length < 2)
            {
                throw NotModeled("a character download of " + d.Length.ToString(CultureInfo.InvariantCulture) + " bytes");
            }
            if (d[0] != 4)
            {
                throw NotModeled("character format " + d[0].ToString(CultureInfo.InvariantCulture) + " (p.10-16 gives 4)");
            }
            int code = _s.CharCode;
            if (d[1] != 0)
            {
                // A continuation adds data to the character being downloaded (p.10-16).
                if (!font.Chars.TryGetValue(code, out SoftChar? last) || last.Complete)
                {
                    throw NotModeled("a continuation block with no character waiting for data");
                }
                AddData(last, d, 2);
                return;
            }
            if (d.Length < 16 || d[2] != 14 || d[3] != 1)
            {
                throw NotModeled("a character descriptor of size " + (d.Length > 2 ? d[2] : 0).ToString(CultureInfo.InvariantCulture) + ", class " + (d.Length > 3 ? d[3] : 0).ToString(CultureInfo.InvariantCulture) + " (p.10-17 gives size 14, class 1)");
            }
            SoftChar ch = new SoftChar();
            int orientation = d[4];
            ch.Left = (short)Word(d, 6);
            ch.Top = (short)Word(d, 8);
            ch.Width = Word(d, 10);
            ch.Height = Word(d, 12);
            int delta = (short)Word(d, 14);
            if (orientation != font.Orientation || ch.Left < -4200 || ch.Left > 4200 || ch.Top < -4200 || ch.Top > 4200 ||
                ch.Width < 1 || ch.Width > 4200 || ch.Height < 1 || ch.Height > 4200 || delta < 0 || delta > 16800)
            {
                // Discarded (p.10-15, p.10-17, p.10-18).
                return;
            }
            if ((delta & 3) == 2)
            {
                throw NotModeled("a delta X of " + delta.ToString(CultureInfo.InvariantCulture) + " quarter dots, half way between two dots (p.10-18 rounds to a whole dot without saying which way)");
            }
            ch.DeltaDots = (delta + 1) / 4;
            CheckInCell(font, ch);
            ch.Data = new byte[((ch.Width + 7) / 8) * ch.Height];
            font.Chars[code] = ch;
            AddData(ch, d, 16);
        }

        // A character pattern that reaches outside the cell invalidates the download (p.10-17);
        // where the cell sits around the reference point is our reading (the cell's left edge at
        // the reference point, its top the baseline distance above it).
        //
        // A pattern that starts LEFT of the reference point is not outside the cell in that sense.
        // p.10-17 gives the left offset a legal range of -4200 to 4200, and HP's "PCL
        // Implementor's Guide", version 6.0 (1995), section 8.1 "CAP for Text" and its figure
        // "Negative Left Offset (Side Bearing)", says the image data may start before the
        // reference point (the "side bearing") and draws it starting left of the character cell;
        // its LaserJet II device note on the character descriptor's left offset says only that a
        // value outside -4200 to 4200 makes the LaserJet II discard the character. So the left
        // side is not checked against the cell here; the right, top and bottom still are. The
        // landscape case is the same side of the cell along the line of print (Figure 10-7).
        private static void CheckInCell(SoftFont font, SoftChar ch)
        {
            int right;
            int top;
            int bottom;
            if (font.Orientation == 0)
            {
                right = ch.Left + ch.Width;
                top = -ch.Top;
                bottom = -ch.Top + ch.Height;
            }
            else
            {
                right = ch.Top + 1;
                top = ch.Left;
                bottom = ch.Left + ch.Width;
            }
            if (right > font.CellWidth || top < -font.Baseline || bottom > font.CellHeight - font.Baseline)
            {
                throw NotModeled("a soft font character that reaches outside the font's cell under our reading of where the cell sits (p.10-17 discards it; the manual does not place the cell)");
            }
        }

        // Copies character data in; more bytes than the character needs is not described.
        private static void AddData(SoftChar ch, byte[] d, int from)
        {
            int count = d.Length - from;
            if (ch.Filled + count > ch.Data.Length)
            {
                throw NotModeled("more character data than the character's width and height need");
            }
            Array.Copy(d, from, ch.Data, ch.Filled, count);
            ch.Filled += count;
        }

        // A big-endian unsigned 16-bit field.
        private static int Word(byte[] d, int at)
        {
            return (d[at] << 8) | d[at + 1];
        }

        // ── Macros ──

        // &f#X: macro control (p.12-6).
        private void MacroControl(int what)
        {
            if (_macroDepth > 0 && what != 2 && what != 3)
            {
                throw NotModeled("macro control " + what.ToString(CultureInfo.InvariantCulture) + " inside a macro (p.12-6 note 2 allows only call and execute)");
            }
            int id = _s.MacroId;
            _macros.TryGetValue(id, out Macro? macro);
            switch (what)
            {
                case 0:
                    // Start a definition; a macro on the ID is deleted (p.12-2).
                    _macros.Remove(id);
                    if (_macros.Count >= MaxMacros)
                    {
                        throw NotModeled("a 33rd macro (p.12-2 allows up to 32)");
                    }
                    _defining = new Macro();
                    _macros[id] = _defining;
                    return;
                case 1:
                    // Stop with no definition running: nothing to do.
                    return;
                case 2:
                    if (macro != null) RunMacro(macro);
                    return;
                case 3:
                    if (macro != null)
                    {
                        Settings saved = _s.Copy();
                        RunMacro(macro);
                        Restore(saved);
                    }
                    return;
                case 4:
                    if (macro != null) _overlayId = id;
                    return;
                case 5:
                    _overlayId = -1;
                    return;
                case 6:
                case 7:
                    {
                        List<int> ids = new List<int>(_macros.Keys);
                        for (int i = 0; i < ids.Count; i++)
                        {
                            if (what == 6 || !_macros[ids[i]].Permanent)
                            {
                                RemoveMacro(ids[i]);
                            }
                        }
                        return;
                    }
                case 8:
                    if (macro != null) RemoveMacro(id);
                    return;
                default:
                    if (macro != null) macro.Permanent = what == 10;
                    return;
            }
        }

        private void RemoveMacro(int id)
        {
            _macros.Remove(id);
            if (_overlayId == id)
            {
                _overlayId = -1;
            }
        }

        // Runs a macro body through the parser; two levels of nesting below the first (p.12-6
        // note 1).
        private void RunMacro(Macro macro)
        {
            if (_macroDepth >= MaxMacroDepth)
            {
                throw NotModeled("a macro nested more than two levels deep (p.12-6 note 1)");
            }
            byte[] body = macro.Body.ToArray();
            Parser saved = _p;
            _p = new Parser();
            _macroDepth++;
            try
            {
                for (int i = 0; i < body.Length; i++)
                {
                    ReceiveByte(body[i]);
                }
            }
            finally
            {
                _macroDepth--;
                _p = saved;
            }
        }

        // Puts back the modified print environment after a call or an overlay. A changed page
        // size or orientation closes the page and puts the cursor at the left edge at the top
        // margin of the next page; a deleted primary or secondary font is chosen again (p.13-7).
        private void Restore(Settings saved)
        {
            bool format = saved.Size != _s.Size || saved.Orientation != _s.Orientation;
            if (format)
            {
                FinishPage();
            }
            _s = saved;
            if (_s.PrimaryFont != null && _s.PrimaryFont.Soft != null && _s.PrimaryFont.Soft.Deleted)
            {
                Reselect(false, false);
            }
            if (_s.SecondaryFont != null && _s.SecondaryFont.Soft != null && _s.SecondaryFont.Soft.Deleted)
            {
                Reselect(true, false);
            }
            if (format)
            {
                _x = 0;
                _y = _s.TopMargin;
            }
        }

        // Runs the overlay macro on a page about to print, in the overlay environment: the user
        // defaults with the page length, size, orientation, paper source and copies of now
        // (p.12-3).
        private void RunOverlay()
        {
            if (_overlayId < 0 || !_macros.TryGetValue(_overlayId, out Macro? macro))
            {
                return;
            }
            Settings saved = _s.Copy();
            Settings overlay = DefaultSettings(saved.Size, saved.Orientation);
            overlay.Copies = saved.Copies;
            overlay.PaperSource = saved.PaperSource;
            _s = overlay;
            _inOverlay = true;
            try
            {
                RunMacro(macro);
                FlushPending();
            }
            finally
            {
                _inOverlay = false;
            }
            _s = saved;
        }

        // ── Pages ──

        // The page in progress, started when needed.
        private PrinterPage Page()
        {
            if (_page == null)
            {
                PaperSize size = s_sizes[_s.Size];
                int width = _s.Orientation == 0 ? size.Width : size.Length;
                int length = _s.Orientation == 0 ? size.Length : size.Width;
                _page = new PrinterPage(_pageNumber + 1, width * DotPoints, length * DotPoints, DotsPerInch, DotsPerInch);
            }
            return _page;
        }

        // Prints the page in progress when anything is on it: the overlay runs last, then the
        // page goes out as many times as the copies ask (p.4-3, p.12-3).
        private void FinishPage()
        {
            if (_inOverlay)
            {
                throw NotModeled("an overlay macro that ends the page (p.12-3 runs the overlay as the last thing on a page)");
            }
            FinishTextLine();
            FlushPending();
            if (!_pageUsed)
            {
                _page = null;
                ClearPageState();
                return;
            }
            RunOverlay();
            PrinterPage page = Page();
            _page = null;
            ClearPageState();
            _pageNumber = page.Number;
            _finishedPages.Add(page);
            PageDone?.Invoke(page);
            for (int c = 1; c < _s.Copies; c++)
            {
                PrinterPage copy = new PrinterPage(_pageNumber + 1, page.Width, page.Height, DotsPerInch, DotsPerInch);
                IReadOnlyList<PrinterPageItem> items = page.Items;
                for (int i = 0; i < items.Count; i++)
                {
                    copy.Add(items[i]);
                }
                _pageNumber = copy.Number;
                _finishedPages.Add(copy);
                PageDone?.Invoke(copy);
            }
        }

        private void ClearPageState()
        {
            _pageUsed = false;
            _pageFonts.Clear();
            _pageSoftFonts.Clear();
        }

        // The text view: one line per line feed or page.
        private void FinishTextLine()
        {
            if (_textLine.Length == 0)
            {
                return;
            }
            string line = _textLine.ToString();
            _textLine.Clear();
            _lines.Add(line);
            LinePrinted?.Invoke(line);
        }

        // ── Geometry ──

        // The logical page width C and length D in dots, E (left of the logical page) and the
        // printable top G and bottom B - H (Figures 2-2 and 2-3).
        private int LogicalWidth()
        {
            PaperSize s = s_sizes[_s.Size];
            return _s.Orientation == 0 ? s.Width - s.E - s.F : s.Length - s.G - s.H;
        }

        private int LogicalLength()
        {
            PaperSize s = s_sizes[_s.Size];
            return _s.Orientation == 0 ? s.Length : s.Width;
        }

        private int EdgeLeft()
        {
            PaperSize s = s_sizes[_s.Size];
            return _s.Orientation == 0 ? s.E : s.G;
        }

        private int PrintTop()
        {
            PaperSize s = s_sizes[_s.Size];
            return _s.Orientation == 0 ? s.G : s.E;
        }

        private int PrintBottom()
        {
            PaperSize s = s_sizes[_s.Size];
            return _s.Orientation == 0 ? s.Length - s.H : s.Width - s.F;
        }

        // Internal units truncated to a dot (p.2-4).
        private static int Dot(double units)
        {
            return (int)Math.Floor((units / UnitsPerDot) + 1e-9);
        }

        // The size table index of a &l#A value.
        private static int SizeIndex(double code)
        {
            for (int i = 0; i < s_sizes.Length; i++)
            {
                if (s_sizes[i].Code == code)
                {
                    return i;
                }
            }
            throw NotModeled("page size " + code.ToString(CultureInfo.InvariantCulture) + " (p.5-3 lists 1, 2, 3, 26, 80, 81, 90, 91)");
        }

        // The factory default environment for a paper size and orientation (Table 3-1 p.3-2).
        private Settings DefaultSettings(int sizeIndex, int orientation)
        {
            Settings s = new Settings();
            s.Size = sizeIndex;
            s.Orientation = orientation;
            s.Copies = 1;
            s.PaperSource = 1;
            s.Vmi = 8 * UnitsPer48;
            s.Hmi = 12 * UnitsPer120;
            s.PerfSkip = true;
            s.RasterResolution = 75;
            Settings keep = _s;
            _s = s;
            PageFormatDefaults();
            s.Primary = DefaultRequest();
            s.Secondary = DefaultRequest();
            s.Secondary.Secondary = true;
            s.PrimaryFont = SelectFont(s.Primary);
            s.SecondaryFont = SelectFont(s.Secondary);
            _s = keep;
            return s;
        }

        // A whole number in a range, else not modeled.
        private static int Choice(string command, double value, int low, int high)
        {
            if (value != Math.Floor(value) || value < low || value > high)
            {
                throw NotModeled(command + " with " + value.ToString(CultureInfo.InvariantCulture) + " (the manual gives " + low.ToString(CultureInfo.InvariantCulture) + " to " + high.ToString(CultureInfo.InvariantCulture) + ")");
            }
            return (int)value;
        }

        private static double NonNegative(string command, double value)
        {
            if (value < 0)
            {
                throw NotModeled(command + " with " + value.ToString(CultureInfo.InvariantCulture));
            }
            return value;
        }

        // The exception for what the manual leaves open.
        private static NotSupportedException NotModeled(string what)
        {
            return new NotSupportedException("HP LaserJet II: " + what + " is not modeled yet.");
        }

        // ── Nested types ──

        // Where the parser is.
        private enum ParseState
        {
            Normal,
            Escape,
            Group,
            Value,
            Data,
        }

        // The escape sequence being received.
        private sealed class Parser
        {
            public ParseState State;
            public char Parameter;
            public char Group;
            public char Letter;
            public bool Chained;
            public int Sign;
            public bool Digits;
            public double Whole;
            public double Fraction;
            public double Scale;
            public byte[] Data = Array.Empty<byte>();
            public int DataCount;

            // The value field; a missing value is 0 (p.1-6).
            public double Value => Sign < 0 ? -(Whole + Fraction) : Whole + Fraction;

            public void ResetValue()
            {
                Sign = 0;
                Digits = false;
                Whole = 0;
                Fraction = 0;
                Scale = 0;
            }
        }

        // A paper size of Figures 2-2 and 2-3, in portrait dots.
        private readonly struct PaperSize
        {
            public readonly int Code;
            public readonly string Name;
            public readonly int Width;
            public readonly int Length;
            public readonly int E;
            public readonly int F;
            public readonly int G;
            public readonly int H;

            public PaperSize(int code, string name, int width, int length, int e, int f, int g, int h)
            {
                Code = code;
                Name = name;
                Width = width;
                Length = length;
                E = e;
                F = f;
                G = g;
                H = h;
            }
        }

        // The characteristics asked for, for the primary or the secondary font (p.8-2).
        private struct FontRequest
        {
            public bool Secondary;
            public int SymbolSet;
            public int Spacing;
            public double Pitch;
            public double Height;
            public int Style;
            public int Weight;
            public int Typeface;
        }

        // The modified print environment (p.3-4).
        private sealed class Settings
        {
            public int Copies;
            public int PaperSource;
            public int Size;
            public int Orientation;
            public double TopMargin;
            public int TextLength;
            public double LeftMargin;
            public double RightMargin;
            public bool PerfSkip;
            public double Hmi;
            public double Vmi;
            public FontRequest Primary;
            public FontRequest Secondary;
            public Font? PrimaryFont;
            public Font? SecondaryFont;
            public bool Underline;
            public int FontId;
            public int CharCode;
            public int RasterResolution;
            public double RasterLeft;
            public int FillId;
            public double RectWidth;
            public double RectHeight;
            public int MacroId;
            public int LineTermination;
            public bool Wrap;

            public Settings Copy()
            {
                return (Settings)MemberwiseClone();
            }
        }

        // A font that can be chosen: one of the internal fonts in a symbol set and orientation,
        // or a soft font.
        private sealed class Font
        {
            public int Kind;
            public SoftFont? Soft;
            public int SymbolSet;
            public int Orientation;
            public int Spacing;
            public int Type;
            public double Pitch;
            public double Height;
            public int Style;
            public int Weight;
            public int Typeface;
            public double Hmi;
            public string Key = string.Empty;

            // The internal fonts of Table 8-5 (p.8-18).
            public static Font Internal(int kind, int set, int orientation)
            {
                Font f = new Font();
                f.Kind = kind;
                f.SymbolSet = set;
                f.Orientation = orientation;
                f.Type = LaserJet2SymbolSets.InternalFontType(set);
                f.Pitch = kind == KindLinePrinter ? LinePrinterPitch : 10;
                f.Height = kind == KindLinePrinter ? 8.5 : 12;
                f.Weight = kind == KindCourierBold ? 3 : 0;
                f.Typeface = kind == KindLinePrinter ? 0 : 3;
                f.Hmi = UnitsPerInch / f.Pitch;
                f.Key = "internal " + kind.ToString(CultureInfo.InvariantCulture) + " " + set.ToString(CultureInfo.InvariantCulture) + " " + orientation.ToString(CultureInfo.InvariantCulture);
                return f;
            }

            // A soft font's characteristics from its descriptor: pitch and height in quarter dots
            // (p.10-8, p.10-9).
            public static Font FromSoft(SoftFont s)
            {
                Font f = new Font();
                f.Kind = KindSoft;
                f.Soft = s;
                f.SymbolSet = s.SymbolSet;
                f.Orientation = s.Orientation;
                f.Spacing = s.Spacing;
                f.Type = s.Type;
                f.Pitch = DotsPerInch * 4.0 / s.Pitch;
                f.Height = s.HeightQuarterDots * PrinterPage.PointsPerInch / (DotsPerInch * 4.0);
                f.Style = s.Style;
                f.Weight = s.Weight;
                f.Typeface = s.Typeface;
                f.Hmi = s.Pitch * (UnitsPerInch / (DotsPerInch * 4.0));
                f.Key = "soft " + s.Id.ToString(CultureInfo.InvariantCulture);
                return f;
            }

            public FontRequest AsRequest()
            {
                FontRequest r = new FontRequest();
                r.SymbolSet = SymbolSet;
                r.Spacing = Spacing;
                r.Pitch = Pitch;
                r.Height = Height;
                r.Style = Style;
                r.Weight = Weight;
                r.Typeface = Typeface;
                return r;
            }
        }

        // A downloaded font (chapter 10).
        private sealed class SoftFont
        {
            public readonly Dictionary<int, SoftChar> Chars = new Dictionary<int, SoftChar>();
            public int Id;
            public bool Permanent;
            public bool Deleted;
            public int Type;
            public int Baseline;
            public int CellWidth;
            public int CellHeight;
            public int Orientation;
            public int Spacing;
            public int SymbolSet;
            public int Pitch;
            public int HeightQuarterDots;
            public int Style;
            public int Weight;
            public int Typeface;
            public Font Font = null!;
        }

        // A downloaded character (Figure 10-4 p.10-16).
        private sealed class SoftChar
        {
            public int Left;
            public int Top;
            public int Width;
            public int Height;
            public int DeltaDots;
            public byte[] Data = Array.Empty<byte>();
            public int Filled;

            public bool Complete => Filled >= Data.Length;
        }

        // A macro: the bytes between the start and stop of its definition (p.12-2).
        private sealed class Macro
        {
            public readonly List<byte> Body = new List<byte>();
            public bool Permanent;
        }
    }
}
