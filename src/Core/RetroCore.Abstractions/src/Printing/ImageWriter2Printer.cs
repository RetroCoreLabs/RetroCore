//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;

// Source for this printer: Apple Computer, "ImageWriter II Technical Reference Manual" (1986,
// Addison-Wesley), saved in the media folder Machines/Macintosh/Manuals (source and checksum in
// the printer plan, src/docs/architecture/printer-emulation-plan.md). Pages below are
// the manual's own printed page numbers. Appendix A (p.133-146, "Command Summary") is the list
// every command below is checked against; the chapter pages give the detail.
//
// Geometry:
//  - p.92 (chapter 7) and p.104 (chapter 8): nine wires 1/72 inch apart; a character is eight dot
//    columns wide with the eighth blank; capitals use wires 1-7, so the baseline is wire 7; 8 and
//    9 are for descenders and the underline.
//  - Table 4-5 p.47 and Table 8-2 p.106: the eight pitches and their dots per inch across: 9 cpi
//    72, 10 cpi 80, 12 cpi 96, 13.4 cpi 107, 15 cpi 120, 17 cpi 136, and the proportional 144 and
//    160. A line is 8 inches: 576 to 1280 dots (Table 8-2), 72 to 136 characters (Table 4-5).
//  - p.72: line spacing in 1/144 inch; the default is 6 lines per inch (Table A-1 p.134).
//  - p.25 and p.61: the form is 11 or 12 inches by switch 1-4, or nnnn/144 inch by ESC H; the top
//    of form is where the print line is at power-on (p.25, p.69).
//  - p.107-108: a graphics byte is one column of eight dots on the top eight wires, bit 0 at the
//    top (wire 1) and bit 7 at the bottom.

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// The Apple ImageWriter II serial dot-matrix printer: its command language turned into pages
    /// of text runs and dot images, at the positions its Technical Reference Manual gives. The
    /// Macintosh and the Apple II print to it; a Macintosh prints most pages as graphics lines.
    /// </summary>
    /// <remarks>
    /// <para>Built from the ImageWriter II Technical Reference Manual (Apple, 1986); every command
    /// cites its page. The command table is Appendix A (p.133-146).</para>
    /// <para><b>What it does</b></para>
    /// Commands:
    ///  - Fonts: ESC a 0 / 1 / 2, ESC m, ESC M (Table 4-1 p.39); draft changes to correspondence
    ///    for bold, double width, half height, scripts and proportional (p.39, p.51-55).
    ///  - Pitch: ESC n, N, E, e, q, Q, p, P (Table 4-5 p.47); double width SO / SI (p.50-51).
    ///  - Type: underline ESC X / Y (p.51), bold ESC ! / ESC " (p.52), half height ESC w / W
    ///    (p.52-53), superscript ESC x, subscript ESC y, both off ESC z (p.54), slashed zero
    ///    through software switch B-1 (p.56), the eight language groups (Figure 2-2 p.24, Table 4-3
    ///    p.43), proportional dot spacing ESC s n and ESC 1-6 (Table 4-6 p.49).
    ///  - Software switches ESC Z a b and ESC D a b (Tables 3-1 and 3-2, p.31-32).
    ///  - Page: left margin ESC L nnn (p.59-60), page length ESC H nnnn (p.61), top of form ESC v
    ///    (p.69), form feed (p.69), line feed and US n (Table 5-11 p.71), line spacing ESC A, ESC B,
    ///    ESC T nn (p.72), forward and reverse feeding ESC f / ESC r (p.73), perforation skip (p.25,
    ///    p.73), paper-out sensor ESC O / o (p.74), carriage return insertion ESC l 0 / 1 (p.75-76),
    ///    a line feed after each carriage return (p.77-78) and after a full line (p.79).
    ///  - Head: CR (p.62-63), uni- and bidirectional ESC &gt; / &lt; (p.64), backspace (p.64),
    ///    tabs ESC ( list, ESC u, ESC ) list, ESC 0 and HT (p.65-68), ESC F nnnn (p.121).
    ///  - Graphics: ESC G / ESC S nnnn and ESC g nnn (Table 8-1 p.105), ESC V nnnn c (p.119), in
    ///    every pitch and in double width (p.107).
    ///  - Custom characters: ESC - / ESC +, ESC I ... CTRL-D, ESC ' and ESC *, ESC $ (chapter 7,
    ///    p.91-99), drawn as their own dots.
    ///  - Print commands: CR only or CR, LF and FF (p.82); character repeat ESC R nnn c (p.83-84);
    ///    cancel the current line CTRL-X (p.85); eighth bit (p.85-86); software reset ESC c (p.87);
    ///    software select CTRL-Q / CTRL-S when switch A-5 lets it (p.87-88).
    /// <para><b>The print line.</b> The printer holds a line in its buffer and prints it on a
    /// print command or when the line is full (p.62, p.82). The model keeps the line's text and
    /// dots until then, and the modes as they were when the line began, so CTRL-X can drop the
    /// line with the commands in it (p.85).</para>
    /// <para><b>The handshake.</b> With the hardware handshake the printer's DTR is true while it
    /// is selected and has room (p.193). The model takes every byte at once, so its buffer never
    /// fills; <see cref="OnLine"/> is false only while it is deselected, and the port drives the
    /// computer's handshake input from it (a Macintosh's HSKi, received at the SCC's CTS).</para>
    /// <para><b>The pages</b></para>
    /// <para>Each form is one page, as long as the form length, starting at the top of form.
    /// Graphics, custom characters and the dot columns are placed as real dots, 1/72 inch apart
    /// down and 1/72 to 1/160 inch across. Text is drawn in the Courier stand-in font, sized so its
    /// advance is the ImageWriter pitch, with its baseline at wire 7 (7 points below the line's top
    /// wire). Appendix C (p.153-182) draws every character of the printer's fonts dot by dot, but
    /// those patterns are not built in yet, so the printer window says the text is a stand-in.
    /// Half-height, superscript and subscript characters are drawn at half the size, each at its
    /// own place.</para>
    /// <para><b>Our values</b></para>
    /// <para>The manual does not give these: the paper is 8.5 inches wide and column 0 (the left
    /// end of the print line, p.59) is a quarter inch from its left edge.</para>
    /// <para><b>Readings</b></para>
    /// <para>NUL outside a command is ignored: p.85 tells the program to send 1280 NULs to end a
    /// graphics line it broke off, so in text a NUL does nothing. A new left margin moves a head
    /// that stands at the old margin with nothing on the line; otherwise it is used from the next
    /// carriage return (p.59-60 do not say). The line feed after an automatic carriage return is
    /// software switch A-6 only (p.79); switch A-8 is for the carriage return received (p.77).
    /// With switch A-7 open (only CR prints), a line feed or form feed that does not follow a
    /// carriage return does nothing (p.35, p.82: they "function only when used immediately
    /// following a carriage return").</para>
    /// <para><b>Not modeled</b></para>
    /// <para>Whatever the manual leaves open throws <see cref="NotSupportedException"/> with "not
    /// modeled yet", the model's name first, and has a row in Nuget/BUGS.md ("Apple ImageWriter II
    /// printer"). The main ones: text in a proportional pitch (the widths are in the Appendix C
    /// drawings), MouseText, colour (ESC K 1-6), the self ID answer (ESC ?, the printer cannot send
    /// back yet), bold or underlined graphics and custom characters, a character or graphics line
    /// longer than the room left on the line, data received while deselected, XON/XOFF, and a
    /// control code Appendix A does not list.</para>
    /// </remarks>
    [PrinterModel(Id = ModelId, Name = "Apple ImageWriter II", Maker = "Apple", Connections = PrinterConnection.Serial,
        Description = "Serial 9-wire dot-matrix printer of the Macintosh and Apple II: draft, correspondence and NLQ text in eight pitches, 72 to 160 dpi graphics, custom characters.")]
    public sealed class ImageWriter2Printer : IPrinterEmulation, IPrinterOnLine
    {
        // ── Fields ──

        private readonly List<string> _lines = new List<string>();
        private readonly StringBuilder _textLine = new StringBuilder();
        private readonly List<PrinterPage> _finishedPages = new List<PrinterPage>();

        // The print line: what has been received since it was last printed (p.62).
        private readonly List<LineEntry> _line = new List<LineEntry>();

        // The arguments of the command being received.
        private readonly byte[] _args = new byte[8];

        // Tab stops in points from column 0, and their copy from when the line began (for CTRL-X).
        private readonly double[] _tabs = new double[MaxTabs];
        private readonly double[] _lineStartTabs = new double[MaxTabs];

        // A tab list being received (ESC ( and ESC )), up to the period.
        private readonly byte[] _tabList = new byte[MaxTabListBytes];

        // Custom characters (chapter 7): width in dots (0 = not loaded), bottom eight wires, the
        // column bytes.
        private readonly int[] _customWidth = new int[256];
        private readonly bool[] _customBottom = new bool[256];
        private readonly byte[][] _customData = new byte[256][];

        private readonly ImageWriter2Switches _switches;

        // The modes, and the modes as they were when the print line began (for CTRL-X, p.85).
        private Modes _modes;
        private Modes _lineStartModes;
        private int _tabCount;
        private int _lineStartTabCount;
        private double _lineStartX;

        // The parser.
        private ParseState _state;
        private byte _command;
        private int _argCount;
        private int _argNeed;
        private int _tabListCount;

        // Graphics data being received.
        private byte[] _gfxData = Array.Empty<byte>();
        private int _gfxIndex;

        // A custom character being loaded.
        private int _loadKey;
        private int _loadWidth;
        private bool _loadBottom;
        private byte[] _loadData = Array.Empty<byte>();
        private int _loadIndex;

        // Custom characters stored with 16 dots at most (ESC +) instead of 8 (ESC -, p.95-96).
        private bool _customWide;

        // The head across, in points from column 0; the last ESC F position on the line (they must
        // come left to right, p.121).
        private double _x;
        private double _lastPlacementX;

        // The paper: the head's distance below the top of form and the form length, in 1/144 inch.
        private int _y144;
        private int _formLength144;

        // The page being printed and its number in the job; whether the paper moved or anything
        // was printed on it.
        private PrinterPage? _page;
        private int _pageNumber;
        private bool _pageUsed;

        // Deselected by CTRL-S (p.88); the byte before was a backspace or a carriage return; the
        // print line holds a command CTRL-X cannot take back.
        private bool _deselected;
        private bool _afterBackspace;
        private bool _afterCarriageReturn;
        private bool _lineHasLastingCommand;

        // ── Constants ──

        /// <summary>
        /// The model's id in settings and the <c>.ini</c> command.
        /// </summary>
        public const string ModelId = "imagewriter2";

        /// <summary>
        /// The name prefix of the fonts the text runs ask for; the stand-in Courier draws them.
        /// </summary>
        public const string FontPrefix = "ImageWriter II ";

        /// <summary>
        /// The distance between two wires of the print head, in points: 1/72 inch (p.92, p.104).
        /// </summary>
        public const double WirePitch = 1.0;

        /// <summary>
        /// The text baseline below the line's top wire, in points: wire 7 (p.92).
        /// </summary>
        public const double BaselineBelowTop = 7.0;

        /// <summary>
        /// The superscript baseline below the line's top wire: the top five wires (p.54).
        /// </summary>
        public const double SuperscriptBaseline = 5.0;

        /// <summary>
        /// The subscript baseline below the line's top wire: the bottom five wires (p.54).
        /// </summary>
        public const double SubscriptBaseline = 9.0;

        /// <summary>
        /// The print line, 8 inches, in points (Table 8-2 p.106, Appendix D p.183).
        /// </summary>
        public const double LineLength = 576.0;

        /// <summary>
        /// Our value: column 0 is a quarter inch from the left edge of the paper.
        /// </summary>
        public const double ColumnZeroX = 18.0;

        /// <summary>
        /// Our value: the paper is US Letter, 8.5 inches wide.
        /// </summary>
        public const double PaperWidth = PrinterPage.LetterWidth;

        /// <summary>
        /// The default line spacing, 6 lines per inch, in 1/144 inch (Table A-1 p.134).
        /// </summary>
        public const int DefaultLineSpacing144 = 24;

        /// <summary>
        /// The perforation skip, in 1/144 inch: the last half inch of a page and the top half inch
        /// of the next, with the top of form half an inch below the top edge (p.25-26).
        /// </summary>
        public const int PerforationSkip144 = 144;

        /// <summary>
        /// The most tab stops (p.65).
        /// </summary>
        public const int MaxTabs = 32;

        // The longest tab list: 32 numbers of three digits with a comma or period after each.
        private const int MaxTabListBytes = MaxTabs * 4;

        private const double Epsilon = 1e-6;

        private const int Nul = 0x00;
        private const int Eot = 0x04;
        private const int Bs = 0x08;
        private const int Ht = 0x09;
        private const int Lf = 0x0A;
        private const int Ff = 0x0C;
        private const int Cr = 0x0D;
        private const int So = 0x0E;
        private const int Si = 0x0F;
        private const int Dc1 = 0x11;
        private const int Dc3 = 0x13;
        private const int Can = 0x18;
        private const int Esc = 0x1B;
        private const int Us = 0x1F;

        // ── Events ──

        /// <inheritdoc/>
        public event PrinterLineHandler? LinePrinted;

        /// <inheritdoc/>
        public event PrinterPageDoneHandler? PageDone;

        /// <inheritdoc/>
        public event PrinterJobDoneHandler? JobDone;

        // ── Constructors ──

        /// <summary>
        /// Builds the printer with the factory switch settings for the USA (p.22), for the model
        /// catalogue.
        /// </summary>
        public ImageWriter2Printer()
            : this(new ImageWriter2Switches())
        {
        }

        /// <summary>
        /// Builds the printer with its DIP switches set, and turns it on.
        /// </summary>
        /// <param name="switches">
        /// The switch settings; the model keeps a copy.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="switches"/> is null.
        /// </exception>
        public ImageWriter2Printer(ImageWriter2Switches switches)
        {
            if (switches == null) throw new ArgumentNullException(nameof(switches));
            _switches = switches.Copy();
            PowerUp();
        }

        // ── Properties ──

        /// <inheritdoc/>
        public string Name => "Apple ImageWriter II";

        /// <inheritdoc/>
        public IReadOnlyList<string> Lines => _lines;

        /// <inheritdoc/>
        public PrinterPage? PageInProgress => _page;

        /// <inheritdoc/>
        /// <remarks>
        /// False only while the printer is deselected by CTRL-S (p.88, p.193).
        /// </remarks>
        public bool OnLine => !_deselected;

        /// <summary>
        /// Gets a copy of the DIP switch settings.
        /// </summary>
        public ImageWriter2Switches Switches => _switches.Copy();

        /// <summary>
        /// Gets the print head's position across, in points from column 0.
        /// </summary>
        public double HeadX => _x;

        /// <summary>
        /// Gets the paper position: the print line's distance below the top of form, in 1/144 inch.
        /// </summary>
        public int PaperPosition144 => _y144;

        /// <summary>
        /// Gets the line spacing in 1/144 inch.
        /// </summary>
        public int LineSpacing144 => _modes.LineSpacing144;

        /// <summary>
        /// Gets the form length in 1/144 inch.
        /// </summary>
        public int FormLength144 => _formLength144;

        /// <summary>
        /// Gets the left margin in points from column 0.
        /// </summary>
        public double LeftMarginX => _modes.LeftMargin;

        /// <summary>
        /// Gets the active language character group.
        /// </summary>
        public ImageWriter2Language Language => _modes.Language;

        /// <summary>
        /// Gets the horizontal dot density of the active pitch, in dots per inch (Table 8-2 p.106).
        /// </summary>
        public int DotsPerInch => PitchDots(_modes.Pitch);

        // ── Public methods ──

        /// <inheritdoc/>
        public void Receive(byte value)
        {
            switch (_state)
            {
                case ParseState.Escape:
                    BeginCommand(Masked(value));
                    return;
                case ParseState.Arguments:
                    _args[_argCount++] = value;
                    if (_argCount >= _argNeed)
                    {
                        _state = ParseState.Normal;
                        ExecuteWithArguments();
                    }
                    return;
                case ParseState.TabList:
                    TabListByte(Masked(value));
                    return;
                case ParseState.Graphics:
                    // Graphics data is always eight bits (p.108).
                    _gfxData[_gfxIndex++] = value;
                    if (_gfxIndex >= _gfxData.Length)
                    {
                        _state = ParseState.Normal;
                        PlaceGraphics(_gfxData);
                    }
                    return;
                case ParseState.CustomKey:
                case ParseState.CustomWidth:
                case ParseState.CustomData:
                    CustomLoadByte(value);
                    return;
            }

            int b = Masked(value);
            if (_deselected)
            {
                // CTRL-Q selects it again (p.88); the manual expects nothing else to arrive while
                // DTR is false (p.88, p.193).
                if (b == Dc1)
                {
                    _deselected = false;
                    return;
                }
                throw NotModeled("data received while the printer is deselected (p.88 and p.193 say the computer stops sending while DTR is false)");
            }

            bool afterBackspace = _afterBackspace;
            bool afterCr = _afterCarriageReturn;
            _afterBackspace = false;
            _afterCarriageReturn = false;
            if (b < 0x20 || b == 0x7F || (b >= 0x80 && b < 0xA0))
            {
                if (afterBackspace && b != Bs)
                {
                    throw NotModeled("a control code right after a backspace (p.64: it must be followed by a printable character or another backspace)");
                }
                Control(b, afterCr);
                return;
            }
            PrintCode(b);
        }

        /// <inheritdoc/>
        public void EndJob()
        {
            PrintLine();
            FinishPage(false);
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
            _line.Clear();
            _page = null;
            _pageNumber = 0;
            _pageUsed = false;
        }

        // ── Private methods ──

        // Power-on (Table A-1 p.134-135): every mode at its default, the custom characters cleared,
        // the top of form at the print line, selected.
        private void PowerUp()
        {
            ResetModes();
            Array.Clear(_customWidth, 0, _customWidth.Length);
            _customWide = false;
            _y144 = 0;
            _x = 0;
            _formLength144 = (_switches.TwelveInchForm ? 12 : 11) * 144;
            _deselected = false;
            _state = ParseState.Normal;
            BeginLine();
        }

        // The modes ESC c sets and power-on sets (Tables A-1 and A-2, p.134-135).
        private void ResetModes()
        {
            Modes m = default;
            m.Quality = Quality.Draft;
            switch (_switches.Pitch)
            {
                case ImageWriter2PitchSwitch.Pica:
                    m.Pitch = Pitch.Pica;
                    break;
                case ImageWriter2PitchSwitch.Ultracondensed:
                    m.Pitch = Pitch.Ultracondensed;
                    break;
                case ImageWriter2PitchSwitch.EliteProportional:
                    m.Pitch = Pitch.EliteProportional;
                    break;
                default:
                    m.Pitch = Pitch.Elite;
                    break;
            }
            m.Language = _switches.Language;
            m.LineSpacing144 = DefaultLineSpacing144;
            m.CrInsertion = true;
            m.LfAfterCr = _switches.LineFeedAfterCarriageReturn;
            m.PerforationSkip = _switches.PerforationSkip;
            m.PaperOutSensor = true;
            _modes = m;
            _tabCount = 0;
        }

        // A print line begins: what CTRL-X goes back to (p.85).
        private void BeginLine()
        {
            _lineStartModes = _modes;
            _lineStartTabCount = _tabCount;
            Array.Copy(_tabs, _lineStartTabs, _tabCount);
            _lineStartX = _x;
            _lastPlacementX = double.NegativeInfinity;
            _lineHasLastingCommand = false;
        }

        // The byte as the printer reads it: the eighth bit is dropped unless it is included (p.85).
        private int Masked(byte value)
        {
            return _modes.EighthBit ? value : value & 0x7F;
        }

        // A control code (Appendix A, p.139-146).
        private void Control(int code, bool afterCr)
        {
            switch (code)
            {
                case Nul:
                    // Reading: does nothing (p.85).
                    return;
                case Bs:
                    Backspace();
                    return;
                case Ht:
                    HorizontalTab();
                    return;
                case Lf:
                    LineFeeds(1, afterCr);
                    return;
                case Ff:
                    FormFeed(afterCr);
                    return;
                case Cr:
                    CarriageReturn();
                    _afterCarriageReturn = true;
                    return;
                case So:
                    // Double width on (p.50-51).
                    _modes.DoubleWidth = true;
                    return;
                case Si:
                    _modes.DoubleWidth = false;
                    return;
                case Dc1:
                    // Select: it is already selected; without switch A-5 it does not respond (p.88).
                    return;
                case Dc3:
                    Deselect();
                    return;
                case Can:
                    CancelLine();
                    return;
                case Esc:
                    _state = ParseState.Escape;
                    return;
                case Us:
                    // US n: n line feeds, n from '1' to '?' (Table 5-11 p.71).
                    _command = (byte)Us;
                    NeedArguments(1);
                    return;
            }
            throw NotModeled("control code 0x" + code.ToString("X2") + ", which Appendix A does not list");
        }

        // The letter after ESC.
        private void BeginCommand(int value)
        {
            _state = ParseState.Normal;
            _command = (byte)value;
            switch (value)
            {
                // Fonts (Table 4-1 p.39).
                case 'a':
                    NeedArguments(1);
                    return;
                case 'm':
                    _modes.Quality = Quality.Correspondence;
                    return;
                case 'M':
                    _modes.Quality = Quality.Nlq;
                    return;

                // Character sets (Tables 4-2 and 4-4, p.41 and p.44).
                case '&':
                    _modes.CharSet = CharSet.MouseText;
                    return;
                case '$':
                    _modes.CharSet = CharSet.Standard;
                    return;
                case '\'':
                    _modes.CharSet = CharSet.Custom;
                    return;
                case '*':
                    _modes.CharSet = CharSet.CustomHigh;
                    return;

                // Custom character loading (Table 7-1 p.95).
                case '-':
                    ClearCustomCharacters(false);
                    return;
                case '+':
                    ClearCustomCharacters(true);
                    return;
                case 'I':
                    _lineHasLastingCommand = true;
                    _state = ParseState.CustomKey;
                    return;

                // Pitch (Table 4-5 p.47).
                case 'n':
                    _modes.Pitch = Pitch.Extended;
                    return;
                case 'N':
                    _modes.Pitch = Pitch.Pica;
                    return;
                case 'E':
                    _modes.Pitch = Pitch.Elite;
                    return;
                case 'e':
                    _modes.Pitch = Pitch.Semicondensed;
                    return;
                case 'q':
                    _modes.Pitch = Pitch.Condensed;
                    return;
                case 'Q':
                    _modes.Pitch = Pitch.Ultracondensed;
                    return;
                case 'p':
                    _modes.Pitch = Pitch.PicaProportional;
                    return;
                case 'P':
                    _modes.Pitch = Pitch.EliteProportional;
                    return;

                // Proportional spacing (Table 4-6 p.49).
                case 's':
                    NeedArguments(1);
                    return;
                case '1':
                case '2':
                case '3':
                case '4':
                case '5':
                case '6':
                    InsertDots(value - '0');
                    return;

                // Type (Tables 4-8 to 4-11, p.51-54).
                case 'X':
                    _modes.Underline = true;
                    return;
                case 'Y':
                    _modes.Underline = false;
                    return;
                case '!':
                    _modes.Bold = true;
                    return;
                case '"':
                    _modes.Bold = false;
                    return;
                case 'w':
                    _modes.HalfHeight = true;
                    return;
                case 'W':
                    _modes.HalfHeight = false;
                    return;
                case 'x':
                    _modes.Script = Script.Super;
                    return;
                case 'y':
                    _modes.Script = Script.Sub;
                    return;
                case 'z':
                    _modes.Script = Script.None;
                    return;

                // Software switches (Table 3-1 p.31): two bytes of eight bits.
                case 'D':
                case 'Z':
                    NeedArguments(2);
                    return;

                // Page and head (chapter 5).
                case 'L':
                    NeedArguments(3);
                    return;
                case 'H':
                    NeedArguments(4);
                    return;
                case '>':
                    _modes.Unidirectional = true;
                    return;
                case '<':
                    _modes.Unidirectional = false;
                    return;
                case '(':
                case ')':
                    _tabListCount = 0;
                    _state = ParseState.TabList;
                    return;
                case 'u':
                    NeedArguments(3);
                    return;
                case '0':
                    _tabCount = 0;
                    return;
                case 'F':
                    NeedArguments(4);
                    return;
                case 'v':
                    SetTopOfForm();
                    return;
                case 'A':
                    _modes.LineSpacing144 = 24;
                    return;
                case 'B':
                    _modes.LineSpacing144 = 18;
                    return;
                case 'T':
                    NeedArguments(2);
                    return;
                case 'f':
                    _modes.Reverse = false;
                    return;
                case 'r':
                    _modes.Reverse = true;
                    return;
                case 'O':
                    _modes.PaperOutSensor = false;
                    return;
                case 'o':
                    _modes.PaperOutSensor = true;
                    return;
                case 'l':
                    NeedArguments(1);
                    return;

                // Graphics (Table 8-1 p.105, Table 8-4 p.119).
                case 'G':
                case 'S':
                    NeedArguments(4);
                    return;
                case 'g':
                    NeedArguments(3);
                    return;
                case 'V':
                    NeedArguments(5);
                    return;

                // Colour (Table 8-6 p.123).
                case 'K':
                    NeedArguments(1);
                    return;

                // Miscellaneous (chapter 6).
                case 'R':
                    NeedArguments(4);
                    return;
                case 'c':
                    SoftwareReset();
                    return;
                case '?':
                    throw NotModeled("ESC ? (self ID, p.88-89): the printer cannot send its answer back to the computer");
            }
            throw NotModeled("ESC " + Letter(value) + " (0x" + value.ToString("X2") + "), which Appendix A does not list");
        }

        // Waits for the command's arguments.
        private void NeedArguments(int count)
        {
            _argCount = 0;
            _argNeed = count;
            _state = ParseState.Arguments;
        }

        // A command whose arguments are all in.
        private void ExecuteWithArguments()
        {
            switch (_command)
            {
                case Us:
                {
                    int n = (_args[0] & 0x7F) - '0';
                    if (n < 1 || n > 15)
                    {
                        throw NotModeled("US with 0x" + _args[0].ToString("X2") + " (Table 5-11 p.71 gives '1' to '?' for 1 to 15 lines)");
                    }
                    LineFeeds(n, false);
                    return;
                }
                case (byte)'a':
                    switch (_args[0] & 0x7F)
                    {
                        case '0':
                            _modes.Quality = Quality.Correspondence;
                            return;
                        case '1':
                            _modes.Quality = Quality.Draft;
                            return;
                        case '2':
                            _modes.Quality = Quality.Nlq;
                            return;
                    }
                    throw NotModeled("ESC a with 0x" + _args[0].ToString("X2") + " (Table 4-1 p.39 gives 0, 1 and 2)");
                case (byte)'s':
                {
                    int n = (_args[0] & 0x7F) - '0';
                    if (n < 0 || n > 9)
                    {
                        throw NotModeled("ESC s with 0x" + _args[0].ToString("X2") + " (Table 4-6 p.49 gives 0 to 9)");
                    }
                    _modes.ProportionalSpacing = n;
                    return;
                }
                case (byte)'D':
                    SetSoftwareSwitches(_args[0], _args[1], true);
                    return;
                case (byte)'Z':
                    SetSoftwareSwitches(_args[0], _args[1], false);
                    return;
                case (byte)'L':
                    SetLeftMargin(Number(0, 3, "ESC L"));
                    return;
                case (byte)'H':
                    SetPageLength(Number(0, 4, "ESC H"));
                    return;
                case (byte)'u':
                    AddTab(Number(0, 3, "ESC u"), "ESC u");
                    return;
                case (byte)'F':
                    PlaceHead(Number(0, 4, "ESC F"));
                    return;
                case (byte)'T':
                {
                    int n = Number(0, 2, "ESC T");
                    if (n < 1)
                    {
                        throw NotModeled("ESC T 00 (p.71 gives 01 to 99)");
                    }
                    _modes.LineSpacing144 = n;
                    return;
                }
                case (byte)'l':
                    switch (_args[0] & 0x7F)
                    {
                        case '0':
                            _modes.CrInsertion = true;
                            return;
                        case '1':
                            _modes.CrInsertion = false;
                            return;
                    }
                    throw NotModeled("ESC l with 0x" + _args[0].ToString("X2") + " (Table 5-14 p.75 gives 0 and 1)");
                case (byte)'G':
                case (byte)'S':
                    BeginGraphics(Number(0, 4, "ESC " + (char)_command));
                    return;
                case (byte)'g':
                    BeginGraphics(Number(0, 3, "ESC g") * 8);
                    return;
                case (byte)'V':
                {
                    // ESC V nnnn c: the column c repeated nnnn times (p.119); c has eight bits.
                    int count = Number(0, 4, "ESC V");
                    byte[] data = new byte[count];
                    for (int i = 0; i < count; i++)
                    {
                        data[i] = _args[4];
                    }
                    PlaceGraphics(data);
                    return;
                }
                case (byte)'K':
                    if ((_args[0] & 0x7F) == '0')
                    {
                        // Black, the ribbon colour at power-on (Table 8-6 p.123).
                        return;
                    }
                    throw NotModeled("ESC K with 0x" + _args[0].ToString("X2") + " (colour, Table 8-6 p.123)");
                case (byte)'R':
                {
                    // ESC R nnn c: c printed nnn times, 001 to 999 (p.83-84).
                    int count = Number(0, 3, "ESC R");
                    if (count < 1)
                    {
                        throw NotModeled("ESC R 000 (p.83 gives 001 to 999)");
                    }
                    int c = Masked(_args[3]);
                    if (c < 0x20 || c == 0x7F)
                    {
                        throw NotModeled("ESC R with the control code 0x" + c.ToString("X2") + " to repeat (p.83: a printable character)");
                    }
                    for (int i = 0; i < count; i++)
                    {
                        PrintCode(c);
                    }
                    return;
                }
            }
            throw new InvalidOperationException("ImageWriter II: no handler for the command " + Letter(_command) + ".");
        }

        // A number of ASCII digits in the arguments; leading zeros may be spaces (p.59, p.61).
        private int Number(int start, int digits, string command)
        {
            int n = 0;
            bool leading = true;
            for (int i = 0; i < digits; i++)
            {
                int c = _args[start + i] & 0x7F;
                if (c == ' ' && leading)
                {
                    continue;
                }
                if (c < '0' || c > '9')
                {
                    throw NotModeled(command + " with the argument byte 0x" + _args[start + i].ToString("X2") + " (digits, leading zeros may be spaces)");
                }
                leading = false;
                n = n * 10 + (c - '0');
            }
            return n;
        }

        // ESC Z a b opens and ESC D a b closes the switches whose bits are set (Tables 3-1 and 3-2,
        // p.31-32). Register A bit 0 is A-1; register B bit 0 is B-1.
        private void SetSoftwareSwitches(byte a, byte b, bool closed)
        {
            if ((a & 0x07) != 0)
            {
                int language = (int)_modes.Language;
                language = closed ? language | (a & 0x07) : language & ~(a & 0x07);
                _modes.Language = (ImageWriter2Language)language;
            }
            // A-5 software select response: Z (open) enables it, D disables it (Table 3-2).
            if ((a & 0x10) != 0) _modes.SelectResponse = !closed;
            // A-6 line feed when the line is full: D adds it.
            if ((a & 0x20) != 0) _modes.LfWhenFull = closed;
            // A-7 print commands: Z is CR only, D is CR, LF and FF.
            if ((a & 0x40) != 0) _modes.CrOnlyPrints = !closed;
            // A-8 line feed after CR: D adds it.
            if ((a & 0x80) != 0) _modes.LfAfterCr = closed;
            // B-1 slashed zero: D slashes.
            if ((b & 0x01) != 0) _modes.SlashedZero = closed;
            // B-3 perforation skip: Z skips, D does not (Table 3-2, Table 5-12 p.73).
            if ((b & 0x04) != 0) _modes.PerforationSkip = !closed;
            // B-6 eighth data bit: Z includes it, D ignores it.
            if ((b & 0x20) != 0) _modes.EighthBit = !closed;
            // A-4, B-2, B-4, B-5, B-7 and B-8 are not used (Table 3-2).
        }

        // A printable code: a character of the active set.
        private void PrintCode(int code)
        {
            if (_modes.CharSet == CharSet.Custom)
            {
                if ((code >= 0x20 && code <= 0x7E) || (code >= 160 && code <= 239))
                {
                    PlaceCustom(code);
                    return;
                }
                throw NotModeled("code 0x" + code.ToString("X2") + " in the custom font (p.98-99 give 32-126 and 160-239)");
            }
            if (_modes.CharSet == CharSet.CustomHigh)
            {
                if (code >= 0x20 && code <= 111)
                {
                    PlaceCustom(code + 128);
                    return;
                }
                throw NotModeled("code 0x" + code.ToString("X2") + " after ESC * (p.99 gives 32-111)");
            }
            if (code >= 0xC0 && code <= 0xDF)
            {
                throw NotModeled("MouseText character 0x" + code.ToString("X2") + " (Appendix C p.157: its dot pattern is not built in)");
            }
            if (code >= 0x80)
            {
                throw NotModeled("code 0x" + code.ToString("X2") + " in the standard font (Appendix B p.147 gives high codes to MouseText and custom characters only)");
            }
            if (_modes.CharSet == CharSet.MouseText && code >= 0x40 && code <= 0x5F)
            {
                throw NotModeled("MouseText character 0x" + code.ToString("X2") + " after ESC & (Appendix C p.157: its dot pattern is not built in)");
            }
            PlaceText(Character(code));
        }

        // The character a standard code prints: the language group's ten replacements (Figure 2-2
        // p.24) and the slashed zero (p.56).
        private char Character(int code)
        {
            if (code == '0' && _modes.SlashedZero)
            {
                // Drawn in the stand-in as the letter O with a stroke, the nearest Courier has.
                return 'Ø';
            }
            string? replacements = LanguageReplacements(_modes.Language);
            if (replacements != null)
            {
                int index = LanguageIndex(code);
                if (index >= 0)
                {
                    return replacements[index];
                }
            }
            return (char)code;
        }

        // Where a code is in the language table's twelve columns (Figure 2-2 p.24), or -1.
        private static int LanguageIndex(int code)
        {
            switch (code)
            {
                case 35: return 0;
                case 36: return 1;
                case 64: return 2;
                case 91: return 3;
                case 92: return 4;
                case 93: return 5;
                case 94: return 6;
                case 96: return 7;
                case 123: return 8;
                case 124: return 9;
                case 125: return 10;
                case 126: return 11;
                default: return -1;
            }
        }

        // The twelve characters of a language group for the codes 35, 36, 64, 91, 92, 93, 94, 96,
        // 123, 124, 125 and 126, read from Figure 2-2 (p.24); null for American.
        private static string? LanguageReplacements(ImageWriter2Language language)
        {
            switch (language)
            {
                case ImageWriter2Language.British:
                    return "£$@[\\]^`{|}~";
                case ImageWriter2Language.German:
                    return "#$§ÄÖÜ^`äöüß";
                case ImageWriter2Language.French:
                    return "£$à°ç§^`éùè¨";
                case ImageWriter2Language.Swedish:
                    return "#$@ÄÖÅ^`äöå~";
                case ImageWriter2Language.Italian:
                    return "£$§°çé^ùàòèì";
                case ImageWriter2Language.Spanish:
                    return "£$§¡Ñ¿^`°ñç~";
                case ImageWriter2Language.Danish:
                    return "#$@ÆØÅ^`æøå~";
                default:
                    return null;
            }
        }

        // A character of the built-in fonts at the head, in the stand-in.
        private void PlaceText(char character)
        {
            if (IsProportional(_modes.Pitch))
            {
                throw NotModeled("text in a proportional pitch (the character widths are the Appendix C drawings, p.166-182, not built in yet)");
            }
            double width = CellWidth();
            EnsureRoom(width, "a character");
            LineEntry entry = new LineEntry();
            entry.Kind = EntryKind.Text;
            entry.X = _x;
            entry.Width = width;
            entry.Character = character;
            entry.Font = FontName();
            entry.Style = TextStyle();
            entry.Small = _modes.HalfHeight || _modes.Script != Script.None;
            entry.Baseline = _modes.Script == Script.Super ? SuperscriptBaseline : _modes.Script == Script.Sub ? SubscriptBaseline : BaselineBelowTop;
            _line.Add(entry);
            Advance(width);
        }

        // A custom character at the head, drawn as its own dots (p.92-99): one column per data
        // byte at the pitch's dot spacing, bit 0 the top wire of the eight it uses; double width
        // prints each column twice (p.92: they "expand to double-width").
        private void PlaceCustom(int key)
        {
            int width = _customWidth[key];
            if (width == 0)
            {
                throw NotModeled("custom character " + key + ", which was never loaded (chapter 7 does not say what prints)");
            }
            if (_modes.Bold || _modes.Underline || _modes.HalfHeight || _modes.Script != Script.None)
            {
                throw NotModeled("bold, underline, half height or a script on a custom character (p.92 names bold and underline, without the dots)");
            }
            int repeat = _modes.DoubleWidth ? 2 : 1;
            int columns = width * repeat;
            double dot = DotWidth();
            EnsureRoom(columns * dot, "a custom character");
            int rows = 9;
            int rowBytes = (columns + 7) / 8;
            byte[] dots = new byte[rowBytes * rows];
            byte[] data = _customData[key];
            int firstRow = _customBottom[key] ? 1 : 0;
            for (int c = 0; c < width; c++)
            {
                int column = data[c];
                for (int bit = 0; bit < 8; bit++)
                {
                    if ((column & (1 << bit)) == 0) continue;
                    for (int r = 0; r < repeat; r++)
                    {
                        SetDot(dots, rowBytes, c * repeat + r, firstRow + bit);
                    }
                }
            }
            LineEntry entry = new LineEntry();
            entry.Kind = EntryKind.Dots;
            entry.X = _x;
            entry.Columns = columns;
            entry.Rows = rows;
            entry.DotWidth = dot;
            entry.Dots = dots;
            _line.Add(entry);
            Advance(columns * dot);
        }

        // ESC G, ESC S, ESC g: graphics bytes follow (p.105-106).
        private void BeginGraphics(int count)
        {
            if (count == 0)
            {
                return;
            }
            _gfxData = new byte[count];
            _gfxIndex = 0;
            _state = ParseState.Graphics;
        }

        // A graphics line at the head: each byte one column of the top eight wires, bit 0 at the
        // top (p.107-108); double width prints each column twice (p.107).
        private void PlaceGraphics(byte[] data)
        {
            if (data.Length == 0)
            {
                return;
            }
            if (_modes.Bold)
            {
                throw NotModeled("bold graphics (p.107: each dot printed twice \"with a small shift of position\", the shift is not given)");
            }
            if (_modes.Underline)
            {
                throw NotModeled("graphics with underline on (chapter 8 does not say whether wire 9 prints)");
            }
            int repeat = _modes.DoubleWidth ? 2 : 1;
            int columns = data.Length * repeat;
            double dot = DotWidth();
            EnsureRoom(columns * dot, "a graphics line of " + data.Length + " bytes");
            int rows = 8;
            int rowBytes = (columns + 7) / 8;
            byte[] dots = new byte[rowBytes * rows];
            for (int c = 0; c < data.Length; c++)
            {
                int column = data[c];
                if (column == 0) continue;
                for (int bit = 0; bit < 8; bit++)
                {
                    if ((column & (1 << bit)) == 0) continue;
                    for (int r = 0; r < repeat; r++)
                    {
                        SetDot(dots, rowBytes, c * repeat + r, bit);
                    }
                }
            }
            LineEntry entry = new LineEntry();
            entry.Kind = EntryKind.Dots;
            entry.X = _x;
            entry.Columns = columns;
            entry.Rows = rows;
            entry.DotWidth = dot;
            entry.Dots = dots;
            _line.Add(entry);
            Advance(columns * dot);
        }

        // Fails loudly when what comes next runs past the end of the line: the manual says only
        // that a full line ends with a carriage return (p.62) and that graphics may be one line at
        // most (p.106).
        private void EnsureRoom(double width, string what)
        {
            if (_x + width > LineLength + Epsilon)
            {
                throw NotModeled(what + " that runs past the end of the 8-inch line (p.62, p.106)");
            }
        }

        // The head moves on; a full line prints and ends with a carriage return, and a line feed
        // when switch A-6 says so (p.63, p.79).
        private void Advance(double width)
        {
            _x += width;
            if (_x >= LineLength - Epsilon)
            {
                PrintLine();
                _x = _modes.LeftMargin;
                if (_modes.LfWhenFull)
                {
                    Feed(1);
                }
                BeginLine();
            }
        }

        // CR: prints the line; the next starts at the left margin; a line feed follows when switch
        // A-8 says so (p.62-63, p.77-78).
        private void CarriageReturn()
        {
            PrintLine();
            _x = _modes.LeftMargin;
            if (_modes.LfAfterCr)
            {
                Feed(1);
            }
            BeginLine();
        }

        // LF and US n: print the line and feed; with CR insertion the next line starts at the left
        // margin (p.70-71, p.75-76). With only CR printing (switch A-7 open) they work only right
        // after a carriage return (p.35, p.82).
        private void LineFeeds(int count, bool afterCr)
        {
            if (_modes.CrOnlyPrints)
            {
                if (!afterCr)
                {
                    return;
                }
                Feed(count);
                BeginLine();
                return;
            }
            PrintLine();
            Feed(count);
            if (_modes.CrInsertion)
            {
                _x = _modes.LeftMargin;
            }
            BeginLine();
        }

        // FF: prints the line and feeds to the next top of form (p.69-70), under the same rules as
        // a line feed.
        private void FormFeed(bool afterCr)
        {
            if (_modes.CrOnlyPrints && !afterCr)
            {
                return;
            }
            PrintLine();
            FinishTextLine();
            _y144 = 0;
            FinishPage(true);
            if (!_modes.CrOnlyPrints && _modes.CrInsertion)
            {
                _x = _modes.LeftMargin;
            }
            BeginLine();
        }

        // Feeds the paper by lines, forward or back (p.72-73).
        private void Feed(int lines)
        {
            FinishTextLine();
            int amount = lines * _modes.LineSpacing144;
            if (_modes.Reverse)
            {
                if (_y144 - amount < 0)
                {
                    throw NotModeled("a reverse line feed above the top of form (p.73 says only that it is not guaranteed past the tractor)");
                }
                _y144 -= amount;
                _pageUsed = true;
                return;
            }
            MovePaper(amount);
        }

        // Moves the paper forward; past the end of a form the page is done and the next one starts.
        // With perforation skip a line that lands in the last inch before the next top of form
        // (the half inch above the perforation and the half inch below it) goes on to that top of
        // form (p.25-26).
        private void MovePaper(int amount144)
        {
            _y144 += amount144;
            _pageUsed = true;
            while (_y144 >= _formLength144)
            {
                _y144 -= _formLength144;
                FinishPage(true);
                _pageUsed = _y144 > 0;
            }
            if (_modes.PerforationSkip && _y144 > 0 && _y144 >= _formLength144 - PerforationSkip144)
            {
                _y144 = 0;
                FinishPage(true);
            }
        }

        // BS: the head goes back one character (p.64).
        private void Backspace()
        {
            if (IsProportional(_modes.Pitch))
            {
                throw NotModeled("a backspace in a proportional pitch (p.64 does not say how far)");
            }
            double width = CellWidth();
            if (_x - width < _modes.LeftMargin - Epsilon)
            {
                throw NotModeled("a backspace past the left margin (p.64 does not cover it)");
            }
            _x -= width;
            _afterBackspace = true;
        }

        // HT: the head goes to the next tab stop; with none to the right it is ignored (p.65).
        private void HorizontalTab()
        {
            double next = double.PositiveInfinity;
            for (int i = 0; i < _tabCount; i++)
            {
                if (_tabs[i] > _x + Epsilon && _tabs[i] < next)
                {
                    next = _tabs[i];
                }
            }
            if (double.IsPositiveInfinity(next))
            {
                return;
            }
            _x = next;
        }

        // CTRL-X: the line and the commands in it are dropped; the head is where the line began
        // (p.85).
        private void CancelLine()
        {
            if (_lineHasLastingCommand)
            {
                throw NotModeled("CTRL-X on a line that loaded custom characters or changed the page (p.85 does not say whether they are taken back)");
            }
            _line.Clear();
            _modes = _lineStartModes;
            _tabCount = _lineStartTabCount;
            Array.Copy(_lineStartTabs, _tabs, _tabCount);
            _x = _lineStartX;
            _lastPlacementX = double.NegativeInfinity;
        }

        // CTRL-S: deselects when software switch A-5 lets it (p.87-88); DTR goes false (p.193).
        private void Deselect()
        {
            if (!_modes.SelectResponse)
            {
                return;
            }
            if (_switches.XonXoff)
            {
                throw NotModeled("deselecting with the XON/XOFF protocol (p.193: the printer sends XOFF, and it cannot send back yet)");
            }
            _deselected = true;
        }

        // ESC c: prints what came before, then the modes go back to Table A-2 (p.87, p.135): the
        // top of form stays, the custom characters stay, the head goes to the left end.
        private void SoftwareReset()
        {
            PrintLine();
            int formLength = (_switches.TwelveInchForm ? 12 : 11) * 144;
            if (formLength != _formLength144)
            {
                CheckPageLengthChange("ESC c");
                _formLength144 = formLength;
            }
            ResetModes();
            _x = 0;
            BeginLine();
        }

        // ESC 1 to 6: n dot spaces in a proportional pitch (Table 4-6 p.49); in the other pitches
        // they do nothing ("These control codes work only in the two proportional character
        // pitches", p.49).
        private void InsertDots(int n)
        {
            if (!IsProportional(_modes.Pitch))
            {
                return;
            }
            double width = n * DotWidth();
            EnsureRoom(width, "ESC " + n);
            _x += width;
        }

        // ESC L nnn: the left margin at column nnn of the current pitch; nine columns to the inch
        // in pica proportional and ten in elite proportional (p.59-60, Table 5-2).
        private void SetLeftMargin(int column)
        {
            if (column >= ColumnsPerLine(_modes.Pitch))
            {
                throw NotModeled("ESC L " + column + ", past the last column of the pitch (Table 5-2 p.60)");
            }
            double margin = column * MarginColumnWidth(_modes.Pitch);
            bool headAtMargin = _line.Count == 0 && Math.Abs(_x - _modes.LeftMargin) < Epsilon;
            _modes.LeftMargin = margin;
            if (headAtMargin)
            {
                _x = margin;
            }
        }

        // ESC H nnnn: the page length in 1/144 inch, 0001 to 9999 (p.61).
        private void SetPageLength(int length)
        {
            if (length < 1)
            {
                throw NotModeled("ESC H 0000 (p.61 gives 0001 to 9999)");
            }
            if (length == _formLength144)
            {
                return;
            }
            CheckPageLengthChange("ESC H");
            if (_y144 >= length)
            {
                throw NotModeled("ESC H shorter than where the paper already is on the form (p.61 does not cover it)");
            }
            _formLength144 = length;
            _lineHasLastingCommand = true;
        }

        // A new page length on a page that already has something on it would change a sheet that
        // is half printed; the manual does not say what that sheet is.
        private void CheckPageLengthChange(string command)
        {
            if (_page != null && !_page.IsEmpty)
            {
                throw NotModeled(command + " changing the page length on a page that has print on it (p.61 does not say where the sheet ends)");
            }
            _page = null;
        }

        // ESC v: the top of form is the current print line (p.69).
        private void SetTopOfForm()
        {
            if ((_page != null && !_page.IsEmpty) || _line.Count > 0)
            {
                throw NotModeled("ESC v with print on the page (p.69 does not say where that sheet ends)");
            }
            _page = null;
            _pageUsed = false;
            _y144 = 0;
            _lineHasLastingCommand = true;
        }

        // ESC u nnn: one more tab stop at column nnn, counted from the left margin as column 1
        // (p.66-67).
        private void AddTab(int column, string command)
        {
            double at = TabPosition(column, command);
            for (int i = 0; i < _tabCount; i++)
            {
                if (Math.Abs(_tabs[i] - at) < Epsilon)
                {
                    return;
                }
            }
            if (_tabCount >= MaxTabs)
            {
                throw NotModeled(command + " beyond the 32 tab stops (p.65)");
            }
            _tabs[_tabCount++] = at;
        }

        // Where tab column n is, in points from column 0 (p.66: the left margin is column 1).
        private double TabPosition(int column, string command)
        {
            if (column < 1 || column > ColumnsPerLine(_modes.Pitch))
            {
                throw NotModeled(command + " with column " + column + " (Table 5-8 p.66 gives 001 to " + ColumnsPerLine(_modes.Pitch) + ")");
            }
            return _modes.LeftMargin + (column - 1) * MarginColumnWidth(_modes.Pitch);
        }

        // A byte of an ESC ( or ESC ) list; the period ends it (p.65-68).
        private void TabListByte(int value)
        {
            if (value != '.')
            {
                if (_tabListCount >= MaxTabListBytes)
                {
                    throw NotModeled("ESC " + (char)_command + " with a list longer than 32 tab stops (p.65)");
                }
                _tabList[_tabListCount++] = (byte)value;
                return;
            }
            _state = ParseState.Normal;

            // Three characters then a comma, for each number (p.66, p.67).
            int count = (_tabListCount + 1) / 4;
            bool good = _tabListCount > 0 && (_tabListCount + 1) % 4 == 0;
            Span<int> columns = stackalloc int[MaxTabs];
            for (int i = 0; good && i < count; i++)
            {
                if (i < count - 1 && _tabList[i * 4 + 3] != ',')
                {
                    good = false;
                    break;
                }
                int n = 0;
                bool leading = true;
                for (int d = 0; d < 3; d++)
                {
                    int c = _tabList[i * 4 + d];
                    if (c == ' ' && leading) continue;
                    if (c < '0' || c > '9')
                    {
                        good = false;
                        break;
                    }
                    leading = false;
                    n = n * 10 + (c - '0');
                }
                columns[i] = n;
            }

            if (_command == ')')
            {
                // Bad syntax ignores the whole command; clearing a stop that is not set changes
                // nothing (p.68).
                if (!good) return;
                for (int i = 0; i < count; i++)
                {
                    double at = TabPosition(columns[i], "ESC )");
                    for (int t = 0; t < _tabCount; t++)
                    {
                        if (Math.Abs(_tabs[t] - at) < Epsilon)
                        {
                            _tabs[t] = _tabs[_tabCount - 1];
                            _tabCount--;
                            break;
                        }
                    }
                }
                return;
            }

            if (!good)
            {
                throw NotModeled("ESC ( with a list that is not three-digit numbers between commas (p.66 does not say what happens)");
            }
            // ESC ( clears the stops it does not set (p.66).
            _tabCount = 0;
            for (int i = 0; i < count; i++)
            {
                AddTab(columns[i], "ESC (");
            }
        }

        // ESC F nnnn: the head nnnn dot columns from the left margin, at the pitch's dot spacing;
        // on one line they must come left to right (p.121).
        private void PlaceHead(int dots)
        {
            double at = _modes.LeftMargin + dots * DotWidth();
            if (at > LineLength + Epsilon)
            {
                throw NotModeled("ESC F " + dots + ", past the end of the line (Table 8-2 p.106)");
            }
            if (at < _lastPlacementX - Epsilon)
            {
                throw NotModeled("ESC F to the left of an earlier ESC F on the same line (p.121: send them in ascending order)");
            }
            _lastPlacementX = at;
            _x = at;
        }

        // ESC - and ESC +: every custom character is erased and the most width is 8 or 16 dots
        // (p.95-96).
        private void ClearCustomCharacters(bool wide)
        {
            Array.Clear(_customWidth, 0, _customWidth.Length);
            _customWide = wide;
            _lineHasLastingCommand = true;
        }

        // A byte of an ESC I loading sequence: key, width code, data, ... CTRL-D (p.95-97). All
        // eight bits are read (p.96).
        private void CustomLoadByte(byte value)
        {
            switch (_state)
            {
                case ParseState.CustomKey:
                    if (value == Eot)
                    {
                        _state = ParseState.Normal;
                        return;
                    }
                    bool low = value >= 32 && value <= 126;
                    bool high = value >= 160 && value <= 239 && !_customWide;
                    if (!low && !high)
                    {
                        throw NotModeled("custom character key 0x" + value.ToString("X2") + " (p.96 gives 32-126, and 160-239 with the 8-dot width)");
                    }
                    _loadKey = value;
                    _state = ParseState.CustomWidth;
                    return;
                case ParseState.CustomWidth:
                    if (value >= 'A' && value <= 'P')
                    {
                        _loadWidth = value - 'A' + 1;
                        _loadBottom = false;
                    }
                    else if (value >= 'a' && value <= 'p')
                    {
                        _loadWidth = value - 'a' + 1;
                        _loadBottom = true;
                    }
                    else
                    {
                        throw NotModeled("custom character width code 0x" + value.ToString("X2") + " (Table 7-2 p.97 gives A-P and a-p)");
                    }
                    if (_loadWidth > 8 && !_customWide)
                    {
                        throw NotModeled("a custom character " + _loadWidth + " dots wide after ESC - (p.95: 8 dots at most)");
                    }
                    _loadData = new byte[_loadWidth];
                    _loadIndex = 0;
                    _state = ParseState.CustomData;
                    return;
                default:
                    _loadData[_loadIndex++] = value;
                    if (_loadIndex >= _loadData.Length)
                    {
                        _customWidth[_loadKey] = _loadWidth;
                        _customBottom[_loadKey] = _loadBottom;
                        _customData[_loadKey] = _loadData;
                        _state = ParseState.CustomKey;
                    }
                    return;
            }
        }

        // Puts the print line on the page (p.62): text runs, custom characters and graphics.
        private void PrintLine()
        {
            int count = _line.Count;
            if (count == 0)
            {
                return;
            }
            double top = _y144 / 2.0;
            PrinterPage page = Page();
            int runStart = -1;
            StringBuilder run = new StringBuilder();
            for (int i = 0; i < count; i++)
            {
                LineEntry entry = _line[i];
                if (entry.Kind == EntryKind.Dots)
                {
                    PlaceRun(page, runStart, top, run);
                    runStart = -1;
                    page.Add(PrinterPageItem.BitImage(ColumnZeroX + entry.X, top, entry.Columns, entry.Rows, entry.DotWidth, WirePitch, entry.Dots!));
                    continue;
                }
                _textLine.Append(entry.Character);
                if (runStart >= 0 && !Continues(_line[i - 1], entry))
                {
                    PlaceRun(page, runStart, top, run);
                    runStart = -1;
                }
                if (runStart < 0)
                {
                    runStart = i;
                }
                run.Append(entry.Character);
            }
            PlaceRun(page, runStart, top, run);
            _line.Clear();
            _pageUsed = true;
        }

        // Whether a character joins the run of the one before it: the same look, right after it,
        // and not a half-size character (each of those is placed on its own).
        private static bool Continues(LineEntry before, LineEntry next)
        {
            return before.Kind == EntryKind.Text && !before.Small && !next.Small &&
                   before.Style == next.Style &&
                   string.Equals(before.Font, next.Font, StringComparison.Ordinal) &&
                   Math.Abs(before.Width - next.Width) < Epsilon &&
                   Math.Abs(before.X + before.Width - next.X) < Epsilon;
        }

        // Places the text run that begins at line entry start, and empties run. The stand-in
        // Courier advances 0.6 of its size, so the size that gives the cell is the cell over 0.6;
        // a half-size character is half that.
        private void PlaceRun(PrinterPage page, int start, double top, StringBuilder run)
        {
            if (start < 0 || run.Length == 0)
            {
                run.Clear();
                return;
            }
            LineEntry first = _line[start];
            double size = first.Width / PrinterPageDrawing.CourierAdvance;
            if (first.Small)
            {
                size /= 2.0;
            }
            page.Add(PrinterPageItem.TextRun(ColumnZeroX + first.X, top + first.Baseline, run.ToString(), first.Font, size, first.Style));
            run.Clear();
        }

        // The font a character asks for: quality, pitch and size, which the stand-in note shows.
        // Draft has no bold, double width, half height or scripts; those print in correspondence
        // (p.39, p.51-55). Half height and scripts are correspondence only (p.53-55).
        private string FontName()
        {
            Quality quality = _modes.Quality;
            bool small = _modes.HalfHeight || _modes.Script != Script.None;
            if (quality == Quality.Draft && (_modes.Bold || _modes.DoubleWidth || small))
            {
                quality = Quality.Correspondence;
            }
            if (quality == Quality.Nlq && small)
            {
                quality = Quality.Correspondence;
            }
            StringBuilder name = new StringBuilder(FontPrefix);
            name.Append(quality == Quality.Draft ? "Draft " : quality == Quality.Nlq ? "NLQ " : "Correspondence ");
            name.Append(PitchName(_modes.Pitch));
            if (_modes.DoubleWidth) name.Append(" Double Width");
            if (_modes.HalfHeight) name.Append(" Half Height");
            if (_modes.Script == Script.Super) name.Append(" Superscript");
            if (_modes.Script == Script.Sub) name.Append(" Subscript");
            return name.ToString();
        }

        private PrinterTextStyle TextStyle()
        {
            PrinterTextStyle style = PrinterTextStyle.None;
            if (_modes.Bold) style |= PrinterTextStyle.Bold;
            if (_modes.Underline) style |= PrinterTextStyle.Underline;
            return style;
        }

        // A fixed-pitch character's cell: eight dot columns (p.92), twice as many in double width
        // (p.51).
        private double CellWidth()
        {
            return 8 * DotWidth() * (_modes.DoubleWidth ? 2 : 1);
        }

        // One dot column at the active pitch, in points.
        private double DotWidth()
        {
            return PrinterPage.PointsPerInch / PitchDots(_modes.Pitch);
        }

        // Dots per inch across (Table 8-2 p.106).
        private static int PitchDots(Pitch pitch)
        {
            switch (pitch)
            {
                case Pitch.Extended: return 72;
                case Pitch.Pica: return 80;
                case Pitch.Elite: return 96;
                case Pitch.Semicondensed: return 107;
                case Pitch.Condensed: return 120;
                case Pitch.Ultracondensed: return 136;
                case Pitch.PicaProportional: return 144;
                default: return 160;
            }
        }

        // Characters on an 8-inch line, for margins and tabs (Table 5-2 p.60, Table 5-8 p.66).
        private static int ColumnsPerLine(Pitch pitch)
        {
            switch (pitch)
            {
                case Pitch.Extended: return 72;
                case Pitch.Pica: return 80;
                case Pitch.Elite: return 96;
                case Pitch.Semicondensed: return 107;
                case Pitch.Condensed: return 120;
                case Pitch.Ultracondensed: return 136;
                case Pitch.PicaProportional: return 72;
                default: return 80;
            }
        }

        // One margin or tab column: a character cell, and in the proportional pitches nine or ten
        // to the inch (p.60), which is sixteen of their dots.
        private static double MarginColumnWidth(Pitch pitch)
        {
            int dots = IsProportional(pitch) ? 16 : 8;
            return dots * PrinterPage.PointsPerInch / PitchDots(pitch);
        }

        private static bool IsProportional(Pitch pitch)
        {
            return pitch == Pitch.PicaProportional || pitch == Pitch.EliteProportional;
        }

        private static string PitchName(Pitch pitch)
        {
            switch (pitch)
            {
                case Pitch.Extended: return "Extended";
                case Pitch.Pica: return "Pica";
                case Pitch.Elite: return "Elite";
                case Pitch.Semicondensed: return "Semicondensed";
                case Pitch.Condensed: return "Condensed";
                case Pitch.Ultracondensed: return "Ultracondensed";
                case Pitch.PicaProportional: return "Pica Proportional";
                default: return "Elite Proportional";
            }
        }

        // Sets one dot of a packed bit image.
        private static void SetDot(byte[] dots, int rowBytes, int column, int row)
        {
            dots[row * rowBytes + (column >> 3)] |= (byte)(0x80 >> (column & 7));
        }

        // The page in progress, started when needed.
        private PrinterPage Page()
        {
            if (_page == null)
            {
                _pageNumber++;
                _page = new PrinterPage(_pageNumber, PaperWidth, _formLength144 / 2.0, 160, 144);
            }
            return _page;
        }

        // The page in progress is done; with force it goes out even when nothing is on it (the
        // paper reached the next form).
        private void FinishPage(bool force)
        {
            PrinterPage? page = _page;
            bool used = _pageUsed || force;
            _page = null;
            _pageUsed = false;
            if (!used)
            {
                return;
            }
            PrinterPage done = page ?? Page();
            _page = null;
            _finishedPages.Add(done);
            PageDone?.Invoke(done);
        }

        // The text view: one line per paper movement.
        private void FinishTextLine()
        {
            string line = _textLine.ToString();
            _textLine.Clear();
            _lines.Add(line);
            LinePrinted?.Invoke(line);
        }

        // The error for what the manual leaves open.
        private NotSupportedException NotModeled(string what)
        {
            return new NotSupportedException(Name + ": " + what + " is not modeled yet.");
        }

        // A letter for an error message.
        private static string Letter(int command)
        {
            return command >= 0x20 && command < 0x7F ? ((char)command).ToString() : "?";
        }

        // ── Nested types ──

        // What the parser waits for.
        private enum ParseState
        {
            Normal,
            Escape,
            Arguments,
            TabList,
            Graphics,
            CustomKey,
            CustomWidth,
            CustomData,
        }

        // The print quality fonts (Table 4-1 p.39).
        private enum Quality
        {
            Draft,
            Correspondence,
            Nlq,
        }

        // The eight pitches (Table 4-5 p.47).
        private enum Pitch
        {
            Extended,
            Pica,
            Elite,
            Semicondensed,
            Condensed,
            Ultracondensed,
            PicaProportional,
            EliteProportional,
        }

        // Which characters the printable codes fetch (p.40-45).
        private enum CharSet
        {
            Standard,
            MouseText,
            Custom,
            CustomHigh,
        }

        private enum Script
        {
            None,
            Super,
            Sub,
        }

        private enum EntryKind
        {
            Text,
            Dots,
        }

        // The modes a print line can change and CTRL-X takes back (p.85); copied as a value.
        private struct Modes
        {
            public Quality Quality;
            public Pitch Pitch;
            public int ProportionalSpacing;
            public bool SlashedZero;
            public CharSet CharSet;
            public ImageWriter2Language Language;
            public bool Underline;
            public bool Bold;
            public bool DoubleWidth;
            public bool HalfHeight;
            public Script Script;
            public double LeftMargin;
            public int LineSpacing144;
            public bool Reverse;
            public bool CrInsertion;
            public bool LfAfterCr;
            public bool LfWhenFull;
            public bool SelectResponse;
            public bool CrOnlyPrints;
            public bool PerforationSkip;
            public bool EighthBit;
            public bool Unidirectional;
            public bool PaperOutSensor;
        }

        // One thing on the print line: a character of the built-in fonts, or dots (graphics or a
        // custom character).
        private sealed class LineEntry
        {
            public EntryKind Kind;
            public double X;
            public double Width;
            public char Character;
            public string Font = string.Empty;
            public PrinterTextStyle Style;
            public bool Small;
            public double Baseline;
            public int Columns;
            public int Rows;
            public double DotWidth;
            public byte[]? Dots;
        }
    }
}
