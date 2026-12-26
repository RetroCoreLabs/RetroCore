//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;

// Source for this printer: Epson, "FX-80 Printer User's Manual" by David A. Kater, 1983, part
// P8294014-0 (bitsavers: pdf/epson/printer/P8294014-0_FX80_Users_Manual_1983.pdf). Pages below
// are the manual's own printed page numbers; the PDF page is the manual page plus 31. Appendix D
// (p.255-263, "Control Codes in Numeric Order") is the summary every command below is checked
// against; the chapter pages give the detail.
//
// Geometry:
//  - p.35-37: a character is 9 dots high and 6 main columns wide, with 5 intermediate columns
//    between them (11 positions, 12 columns with the gap).
//  - p.38-46, Table 3-1 p.46: Pica 10 cpi, Elite 12 cpi, Compressed 17.16 cpi; Expanded doubles
//    each (5, 6, 8.58 cpi).
//  - p.83: pins are 1/72 inch apart; p.135: graphics dots 60 per inch across, 72 down.
//  - p.115: the full print line is 8 inches; p.127-130: 480 normal graphics dots per 8-inch line.
//  - p.79: the standard line feed is 1/6 inch (12 dots).
//  - p.91-94: the default form is 11 inches (66 lines); Figure 8-1 sets the Top Of Form with the
//    perforation at the top of the ribbon, so the first line's top pin is at the top of the form.

// The later 9-pin printers (EpsonFx850Printer) run this same code: every command they share with
// the FX-80 is this one, and a model changes only what its own manual says is different, through
// the protected members below. Page numbers without a manual name in this file are the FX-80
// User's Manual's.

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// The Epson 9-pin dot-matrix printers: the FX-80's ESC code language turned into pages of
    /// text runs and dot images, at the positions the FX-80 manual gives. The models are
    /// <see cref="EpsonFx80Printer"/> and the later <see cref="EpsonFx850Printer"/>, which adds the
    /// commands of its own level.
    /// </summary>
    /// <remarks>
    /// <para>Built from the FX-80 User's Manual (1983); every command cites its page. The command
    /// table is Appendix D (p.255-263).</para>
    /// <para><b>What it does</b></para>
    /// Commands:
    ///  - Pitch: Pica (default), Elite (ESC M / ESC P, p.38-39), Compressed (SI, ESC SI / DC2,
    ///    p.40), Expanded for one line (SO, ESC SO / DC4, p.42-45) or until turned off (ESC W,
    ///    p.43), and the Master Select (ESC !, p.58-64).
    ///  - Weight and dress: Emphasized (ESC E / F, p.49), Double-Strike (ESC G / H, p.47-48),
    ///    Proportional (ESC p, p.50-51, widths of Appendix C p.249-253), Underline (ESC -, p.55),
    ///    Superscript and Subscript (ESC S / T, p.56-57), Italic (ESC 4 / 5 and codes 160-254,
    ///    p.26, p.57). Conflicting modes follow the priorities of Table 4-2 (p.53).
    ///  - Line spacing: ESC 0 (1/8 inch), ESC 1 (7/72), ESC 2 (1/6), ESC A n (n/72), ESC 3 n
    ///    (n/216) (p.79-84); one-time feeds ESC J n and reverse ESC j n (p.84-86).
    ///  - Forms: FF (p.91-92), ESC C n lines or ESC C 0 n inches (p.93-95), skip over
    ///    perforation ESC N / ESC O (p.96-97).
    ///  - Formatting: vertical tabs ESC B and VT (p.101-106), channels ESC b and ESC / (p.119),
    ///    horizontal tabs ESC D and HT, with the default stops every 8 columns (p.106-112), left
    ///    margin ESC l (p.113-114), right margin ESC Q (p.114-115).
    ///  - Characters: international sets ESC R (p.72-74, Table 17-1 p.208), ESC I and ESC 6 / 7
    ///    to print the codes 0-31 and 128-159 (p.205-207), the 8th bit ESC # / = / >
    ///    (p.76-77), user-defined characters ESC ampersand, ESC % and ESC : (p.195-209).
    ///  - Graphics: ESC K, L, Y, Z and ESC * m in its seven densities (Table 13-1 p.148), nine-pin
    ///    graphics ESC ^ (p.149-150); bit 7 is the top pin (p.137).
    ///  - The print buffer: CR, LF, BS, CAN, DEL (p.29-31, p.69, p.255-256); Master Reset ESC @
    ///    (p.28-29, p.258); DC1 / DC3 with switch 2-1 off (p.256, p.297).
    /// <para><b>The pages</b></para>
    /// <para>Each form is one page, as long as the form length (11 inches by
    /// default), and the first line's top pin is at the top of the page. Dots are 1/72 inch apart
    /// down and, in graphics, 1/60 to 1/240 inch across, placed as real dots. Text is drawn in the
    /// Courier stand-in font, sized so its advance is the FX-80 pitch, with its baseline 7 dots
    /// below the line's top pin (capitals use the top 7 pins, p.35); no dump of the FX-80 dot font
    /// ROM has been found, and the printer window says the text is a stand-in. User-defined
    /// characters are drawn as real dots, since the guest sends their dot patterns.</para>
    /// <para><b>Our values</b></para>
    /// <para>The manual does not give these: the paper is 8.5 inches wide and column 0 is a
    /// quarter inch from its left edge.</para>
    /// <para><b>Not modeled</b></para>
    /// <para>Whatever the manual leaves open throws
    /// <see cref="NotSupportedException"/> with "not modeled yet", the model's name first, and has
    /// a row in Nuget/BUGS.md ("Epson FX-80 printer"). The main ones: text past the right margin (the manual says only
    /// that a full buffer is printed, p.29), graphics past the end of the line (p.130 and p.276
    /// say the extra dots are dropped and printing "continues on the next line", without saying
    /// how far the paper moves), an ESC letter the FX-80 does not have, HT and BS cases the manual
    /// does not cover, and super- or subscript, underline or italic on user-defined characters.
    /// A single control code the manual gives no meaning (NUL outside a tab list, codes 1-6, 16,
    /// 21-23, 25, 26, 28-31 and their mirrors 128-159) is ignored, as the FX-80 Operation Manual,
    /// P8294010-3, p.3-72 (ESC I) says.</para>
    /// </remarks>
    public abstract class EpsonNinePinPrinter : IPrinterEmulation
    {
        // ── Fields ──

        private readonly List<string> _lines = new List<string>();
        private readonly StringBuilder _textLine = new StringBuilder();
        private readonly List<PrinterPage> _finishedPages = new List<PrinterPage>();

        // The print buffer: the text characters received since it was last printed (p.29).
        private readonly List<Glyph> _buffer = new List<Glyph>();

        // The arguments of the ESC command being received.
        private readonly byte[] _args = new byte[4];

        // Horizontal tab stops of ESC D, in points from column 0 (up to 32, p.259).
        private readonly double[] _hTabs = new double[MaxHorizontalTabs];

        // Vertical tab stops of the 8 channels, in 1/216 inch from the top of form (16 each, p.274).
        private readonly int[,] _vTabs = new int[VerticalChannels, MaxVerticalTabs];
        private readonly int[] _vTabCount = new int[VerticalChannels];

        // User-defined character RAM (p.195-209): a state per location and the attribute byte plus
        // 11 column bytes of each defined character.
        private readonly byte[] _ramState = new byte[256];
        private readonly byte[] _ramData = new byte[256 * RamBytesPerCharacter];

        private EpsonFx80Switches _switches;

        // The parser.
        private ParseState _state;
        private byte _command;
        private int _argCount;
        private int _argNeed;

        // A tab list being received (ESC B, ESC b n, ESC D).
        private bool _tabListHorizontal;
        private int _tabListChannel;
        private int _tabListCount;
        private int _tabListLast;

        // Graphics data being received.
        private byte[] _gfxData = Array.Empty<byte>();
        private int _gfxIndex;
        private int _gfxColumns;
        private int _gfxBytesPerColumn;
        private double _gfxDotWidth;
        private bool _gfxNoAdjacentDots;

        // User-defined character data being received (ESC &).
        private byte[] _downloadData = Array.Empty<byte>();
        private int _downloadIndex;
        private int _downloadFirst;

        // The print modes (each stays on until turned off, p.32).
        private bool _elite;
        private bool _compressed;
        private bool _emphasized;
        private bool _doubleStrike;
        private bool _expandedContinuous;
        private bool _expandedLine;
        private bool _proportional;
        private bool _italic;
        private bool _underline;
        private int _script;
        private EpsonFx80Country _country;
        private bool _ramActive;
        private bool _printLowCodes;
        private bool _printHighCodes;
        private int _eighthBit;
        private bool _deselected;

        // The print head across, in points from column 0; where the print buffer began; the
        // margins in points from column 0 (a left margin set by ESC l waits for the next CR, p.114;
        // a right margin of NaN means the default for the pitch, p.115).
        private double _x;
        private double _bufferStartX;
        private double _leftMargin;
        private double _pendingLeftMargin = double.NaN;
        private double _rightMargin = double.NaN;

        // The paper: the head's distance below the top of form, the line spacing, the form length
        // and the skip-over-perforation length, all in 1/216 inch.
        private int _y216;
        private int _lineSpacing216;
        private int _formLength216;
        private int _skip216;

        // Horizontal tabs: whether the default stops are in use, how many ESC D stops there are,
        // and whether a margin command cancelled them (p.115).
        private bool _hTabsDefault;
        private int _hTabCount;
        private bool _hTabsCancelled;
        private int _vChannel;

        // The page being printed and its number in the job; whether the paper moved or anything
        // was printed on it.
        private PrinterPage? _page;
        private int _pageNumber;
        private bool _pageUsed;

        // The ESC * density each of ESC K, L, Y and Z prints in (Table 13-1 p.148: modes 0-3; a
        // later model can change them with ESC ?).
        private readonly int[] _shorthandGraphicsModes = new int[4];

        // ── Constants ──

        /// <summary>
        /// The width of a Pica character in points: 10 characters per inch (p.38).
        /// </summary>
        public const double PicaWidth = 7.2;

        /// <summary>
        /// The width of an Elite character in points: 12 characters per inch (p.38).
        /// </summary>
        public const double EliteWidth = 6.0;

        /// <summary>
        /// The width of a Compressed character in points: 17.16 characters per inch (p.40, p.46).
        /// </summary>
        public const double CompressedWidth = PrinterPage.PointsPerInch / 17.16;

        /// <summary>
        /// One Proportional width unit in points: a twelfth of a Pica character, 1/120 inch
        /// (Appendix C p.249).
        /// </summary>
        public const double ProportionalUnit = 0.6;

        /// <summary>
        /// The distance between two pins in points: 1/72 inch (p.83).
        /// </summary>
        public const double PinPitch = 1.0;

        /// <summary>
        /// The distance from the top pin to the text baseline in points: capitals fill the top 7
        /// pins (p.35).
        /// </summary>
        public const double BaselineBelowTop = 7.0;

        /// <summary>
        /// The height of a Superscript or Subscript character in points: 1.6 mm (Appendix N p.303).
        /// </summary>
        public const double ScriptHeight = 1.6 / 25.4 * PrinterPage.PointsPerInch;

        /// <summary>
        /// The Double-Strike second pass in points below the first: 1/216 inch (p.48).
        /// </summary>
        public const double DoubleStrikeOffset = PrinterPage.PointsPerInch / 216.0;

        /// <summary>
        /// The full print line in points: 8 inches (p.115, p.127).
        /// </summary>
        public const double LineLength = 576.0;

        /// <summary>
        /// The left edge of column 0 in points from the left edge of the paper: a quarter inch,
        /// our value (the manual does not give it).
        /// </summary>
        public const double ColumnZeroX = 18.0;

        /// <summary>
        /// The paper width in points: 8.5 inches, our value (Appendix N p.304 allows 4 to 10
        /// inches).
        /// </summary>
        public const double PaperWidth = PrinterPage.LetterWidth;

        /// <summary>
        /// The default form length in 1/216 inch: 11 inches (p.92).
        /// </summary>
        public const int DefaultFormLength216 = 11 * 216;

        /// <summary>
        /// The default line spacing in 1/216 inch: 1/6 inch (p.79).
        /// </summary>
        public const int DefaultLineSpacing216 = 36;

        // The resolution a page reports: the finest steps the FX-80 makes, 1/240 inch across
        // (quadruple density, p.146) and 1/216 inch down (p.83).
        private const int DotsPerInchAcross = 240;
        private const int DotsPerInchDown = 216;

        private const int MaxHorizontalTabs = 32;
        private const int MaxVerticalTabs = 16;
        private const int VerticalChannels = 8;
        private const int RamBytesPerCharacter = 12;
        private const double Epsilon = 1e-6;

        private const byte RamUndefined = 0;
        private const byte RamCopiedFromRom = 1;
        private const byte RamDefined = 2;

        private const int ScriptNone = 0;
        private const int ScriptSuper = 1;
        private const int ScriptSub = 2;

        private const int EighthBitAsIs = 0;
        private const int EighthBitOn = 1;
        private const int EighthBitOff = 2;

        private const byte Nul = 0x00;
        private const byte Bel = 0x07;
        private const byte Bs = 0x08;
        private const byte Ht = 0x09;
        private const byte Lf = 0x0A;
        private const byte Vt = 0x0B;
        private const byte Ff = 0x0C;
        private const byte Cr = 0x0D;
        private const byte So = 0x0E;
        private const byte Si = 0x0F;
        private const byte Dc1 = 0x11;
        private const byte Dc2 = 0x12;
        private const byte Dc3 = 0x13;
        private const byte Dc4 = 0x14;
        private const byte Can = 0x18;
        private const byte Esc = 0x1B;
        private const byte Del = 0x7F;

        // ── Events ──

        /// <inheritdoc/>
        public event PrinterLineHandler? LinePrinted;

        /// <inheritdoc/>
        public event PrinterPageDoneHandler? PageDone;

        /// <inheritdoc/>
        public event PrinterJobDoneHandler? JobDone;

        // ── Constructors ──

        /// <summary>
        /// Builds the shared part of a 9-pin printer. The model's own constructor calls
        /// <see cref="PowerUp"/> once its own fields are set.
        /// </summary>
        /// <param name="powerUpSettings">
        /// The settings the shared code reads at power-up and at every ESC @: the FX-80's switch
        /// set, which a later model fills from its own switches; the printer keeps a copy.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="powerUpSettings"/> is null.
        /// </exception>
        protected EpsonNinePinPrinter(EpsonFx80Switches powerUpSettings)
        {
            if (powerUpSettings == null) throw new ArgumentNullException(nameof(powerUpSettings));
            _switches = powerUpSettings.Copy();
        }

        // ── Properties ──

        /// <inheritdoc/>
        public abstract string Name { get; }

        /// <inheritdoc/>
        public IReadOnlyList<string> Lines => _lines;

        /// <inheritdoc/>
        public PrinterPage? PageInProgress => _page;

        /// <summary>
        /// Gets the print head's position across, in points from column 0.
        /// </summary>
        public double HeadX => _x;

        /// <summary>
        /// Gets the paper's position: the distance of the top pin below the top of the form, in
        /// 1/216 inch.
        /// </summary>
        public int PaperPosition216 => _y216;

        /// <summary>
        /// Gets the line spacing in 1/216 inch.
        /// </summary>
        public int LineSpacing216 => _lineSpacing216;

        /// <summary>
        /// Gets the form length in 1/216 inch.
        /// </summary>
        public int FormLength216 => _formLength216;

        /// <summary>
        /// Gets the FX-80 international character set ESC R or the switches picked.
        /// </summary>
        protected EpsonFx80Country Fx80Country => _country;

        /// <summary>
        /// Gets the power-up settings the shared code reads (a copy).
        /// </summary>
        protected EpsonFx80Switches PowerUpSettings => _switches.Copy();

        /// <summary>
        /// Gets the name of the fonts the text runs ask for, before the pitch name: the model's
        /// name and a space. The stand-in Courier draws them and the printer window shows it.
        /// </summary>
        protected abstract string FontNamePrefix { get; }

        /// <summary>
        /// Gets the highest ESC * density mode the model has (Table 13-1 p.148: 0-6 on the
        /// FX-80).
        /// </summary>
        protected virtual int HighestGraphicsMode => 6;

        /// <summary>
        /// Gets the form length at power-up and after ESC @, in 1/216 inch: 11 inches (p.92).
        /// </summary>
        protected virtual int DefaultFormLength => DefaultFormLength216;

        /// <summary>
        /// Gets whether ESC @ clears the user-defined characters (the FX-80 does, p.29, p.204).
        /// </summary>
        protected virtual bool ResetClearsUserCharacters => true;

        /// <summary>
        /// Gets whether Double-Strike can print now (on the FX-80 always; a later model's
        /// letter-quality mode turns it off).
        /// </summary>
        protected virtual bool DoubleStrikeAllowed => true;

        /// <summary>
        /// Gets or sets whether Italic Mode (ESC 4 / ESC 5) is on.
        /// </summary>
        protected bool ItalicOn
        {
            get => _italic;
            set => _italic = value;
        }

        /// <summary>
        /// Gets or sets whether Underline (ESC -) is on.
        /// </summary>
        protected bool UnderlineOn
        {
            get => _underline;
            set => _underline = value;
        }

        /// <summary>
        /// Gets or sets whether Proportional Mode (ESC p) is on.
        /// </summary>
        protected bool ProportionalOn
        {
            get => _proportional;
            set => _proportional = value;
        }

        /// <summary>
        /// Gets whether Superscript or Subscript (ESC S) is on.
        /// </summary>
        protected bool ScriptOn => _script != ScriptNone;

        /// <summary>
        /// Gets whether Expanded Mode (SO, ESC W) is on.
        /// </summary>
        protected bool ExpandedOn => _expandedContinuous || _expandedLine;

        /// <summary>
        /// Gets whether Compressed Mode (SI) is on.
        /// </summary>
        protected bool CompressedOn => _compressed;

        /// <summary>
        /// Gets whether ESC 6 asked for the codes 128-159 to print.
        /// </summary>
        protected bool PrintHighCodes => _printHighCodes;

        /// <summary>
        /// Gets whether ESC I 1 asked for the codes 0-31 to print.
        /// </summary>
        protected bool PrintLowCodes => _printLowCodes;

        /// <summary>
        /// Gets whether the user-defined (RAM) characters are selected (ESC %).
        /// </summary>
        protected bool RamCharactersOn => _ramActive;

        /// <summary>
        /// Gets the left margin, in points from column 0.
        /// </summary>
        protected double LeftMarginX => _leftMargin;

        /// <summary>
        /// Gets how far right text may go in the current pitch, in points from column 0.
        /// </summary>
        protected double RightMarginX => RightLimit(EffectivePitch(), false);

        /// <summary>
        /// Gets the number of argument bytes received for the command being run.
        /// </summary>
        protected int ArgumentsReceived => _argCount;

        // ── Public methods ──

        /// <inheritdoc/>
        public void Receive(byte value)
        {
            int b = value;
            if (_eighthBit == EighthBitOn)
            {
                b |= 0x80;
            }
            else if (_eighthBit == EighthBitOff)
            {
                b &= 0x7F;
            }

            switch (_state)
            {
                case ParseState.Command:
                    BeginCommand((byte)b);
                    return;
                case ParseState.Arguments:
                    _args[_argCount++] = (byte)b;
                    if (_argCount >= _argNeed)
                    {
                        ArgumentsComplete();
                    }
                    return;
                case ParseState.TabStops:
                    TabStop(b);
                    return;
                case ParseState.Graphics:
                    _gfxData[_gfxIndex++] = (byte)b;
                    if (_gfxIndex >= _gfxData.Length)
                    {
                        _state = ParseState.Normal;
                        PlaceGraphics();
                    }
                    return;
                case ParseState.Download:
                    _downloadData[_downloadIndex++] = (byte)b;
                    if (_downloadIndex >= _downloadData.Length)
                    {
                        _state = ParseState.Normal;
                        StoreDownload();
                    }
                    return;
            }

            // DC3 with switch 2-1 off: every byte is ignored until DC1 (p.256, p.297).
            if (_deselected)
            {
                if ((b & 0x7F) == Dc1)
                {
                    _deselected = false;
                }
                return;
            }

            if (IsDelete(b))
            {
                DeleteLast();
                return;
            }
            int low = b & 0x7F;
            if (low < 0x20)
            {
                if (PrintsControlCode(b))
                {
                    PrintCharacter(b, b);
                    return;
                }
                // Codes 128-159 mirror 0-31 (p.263).
                Control((byte)low);
                return;
            }
            PrintCharacter(b, -1);
        }

        /// <inheritdoc/>
        public void EndJob()
        {
            PrintBuffer();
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
            _buffer.Clear();
            _page = null;
            _pageNumber = 0;
            _pageUsed = false;
        }

        // ── Protected methods ──

        /// <summary>
        /// Sets the power-up state: every mode off or at its switch setting (p.28-29, Appendix K
        /// p.295-297). The model's constructor calls it once its own fields are set.
        /// </summary>
        protected void PowerUp()
        {
            _state = ParseState.Normal;
            ResetModes();
            _formLength216 = DefaultFormLength;
            _y216 = 0;
            _x = 0;
            _bufferStartX = 0;
        }

        /// <summary>
        /// Returns the model's own modes to their power-up state; called at power-up and at
        /// every ESC @. The FX-80 has none beyond the shared ones.
        /// </summary>
        protected virtual void ResetModelModes()
        {
        }

        /// <summary>
        /// Gets whether a byte is the delete code: 127 and 255 on the FX-80 (p.256, p.263).
        /// </summary>
        /// <param name="code">
        /// The byte after the 8th bit handling.
        /// </param>
        /// <returns>
        /// True when the byte deletes the last character in the print buffer.
        /// </returns>
        protected virtual bool IsDelete(int code)
        {
            return (code & 0x7F) == Del;
        }

        /// <summary>
        /// Gets whether a code 0-31 or 128-159 prints as a character rather than acting as a
        /// control code. FX-80: ESC 6 prints the codes 128-159 (p.258, p.206); ESC I 1 prints the
        /// codes 0-31 that are not control codes (p.260, p.207).
        /// </summary>
        /// <param name="code">
        /// The byte after the 8th bit handling.
        /// </param>
        /// <returns>
        /// True when it prints.
        /// </returns>
        protected virtual bool PrintsControlCode(int code)
        {
            if (code >= 0x80)
            {
                return _printHighCodes;
            }
            return _printLowCodes && IsPrintableLowCode(code);
        }

        /// <summary>
        /// Works out what a text code prints: its character location, the character the stand-in
        /// font draws and whether it is italic. FX-80: the ROM location of the code (p.26, p.72,
        /// Table 17-1 p.208), the character at that location (Appendix A) and the italic half of
        /// the ROM (128-255).
        /// </summary>
        /// <param name="code">
        /// The byte after the 8th bit handling.
        /// </param>
        /// <param name="controlCode">
        /// True for a code 0-31 or 128-159 printed through ESC I or ESC 6; its location is the
        /// code itself.
        /// </param>
        /// <param name="location">
        /// The location: the index of the user-defined character RAM and of the Proportional
        /// width table.
        /// </param>
        /// <param name="character">
        /// The character the stand-in font draws.
        /// </param>
        /// <param name="italic">
        /// Whether it prints italic.
        /// </param>
        protected virtual void LookUpCharacter(int code, bool controlCode, out int location, out char character, out bool italic)
        {
            if (controlCode)
            {
                if (_italic)
                {
                    throw NotModeled("Italic on a code printed through ESC I or ESC 6 (p.205-207 do not say which half of the ROM it takes)");
                }
                location = code;
            }
            else
            {
                location = TextLocation(code);
            }
            character = EpsonFx80CharacterSet.Glyph(location);
            italic = EpsonFx80CharacterSet.IsItalic(location);
        }

        /// <summary>
        /// Gets the Proportional Mode width of a character location, in 1/120 inch (FX-80:
        /// Appendix C p.249-253).
        /// </summary>
        /// <param name="location">
        /// The location <see cref="LookUpCharacter"/> gave.
        /// </param>
        /// <returns>
        /// The width in twelfths of a Pica character.
        /// </returns>
        protected virtual int ProportionalWidth(int location)
        {
            return EpsonFx80CharacterSet.ProportionalWidth(location);
        }

        /// <summary>
        /// Gets the space added after every character, in points (none on the FX-80; a later
        /// model's ESC SP sets it).
        /// </summary>
        /// <param name="expanded">
        /// Whether the character is Expanded.
        /// </param>
        /// <returns>
        /// The extra space in points.
        /// </returns>
        protected virtual double ExtraSpace(bool expanded)
        {
            return 0;
        }

        /// <summary>
        /// Gets the typeface part of the font name the text runs ask for, such as "NLQ Roman ",
        /// or an empty string for the draft face (the only face of the FX-80).
        /// </summary>
        /// <returns>
        /// The face name with a space after it, or empty.
        /// </returns>
        protected virtual string FaceName()
        {
            return string.Empty;
        }

        /// <summary>
        /// Checks that a command counting columns of the current pitch (tabs, margins, BS) can run;
        /// a later model refuses what its manual leaves open.
        /// </summary>
        /// <param name="command">
        /// The command, for the error message.
        /// </param>
        protected virtual void CheckColumnCommand(string command)
        {
        }

        /// <summary>
        /// One control code (p.255-256).
        /// </summary>
        /// <param name="code">
        /// The code, 0 to 31.
        /// </param>
        protected virtual void Control(byte code)
        {
            ControlFx80(code);
        }

        /// <summary>
        /// The number of argument bytes an ESC command takes first (Appendix D p.256-263).
        /// </summary>
        /// <param name="command">
        /// The letter after ESC, 8th bit removed.
        /// </param>
        /// <returns>
        /// The number of argument bytes; 0 for a command without arguments or one the parser
        /// handles itself (the tab lists).
        /// </returns>
        protected virtual int ArgumentCount(byte command)
        {
            return Fx80ArgumentCount(command);
        }

        /// <summary>
        /// Runs an ESC command without arguments.
        /// </summary>
        /// <param name="command">
        /// The letter after ESC.
        /// </param>
        protected virtual void ExecuteSimple(byte command)
        {
            ExecuteSimpleFx80(command);
        }

        /// <summary>
        /// Runs an ESC command whose argument bytes are all in (<see cref="Argument"/>).
        /// </summary>
        /// <param name="command">
        /// The letter after ESC.
        /// </param>
        protected virtual void ExecuteWithArguments(byte command)
        {
            ExecuteWithArgumentsFx80(command);
        }

        /// <summary>
        /// Gets an argument byte of the command being run.
        /// </summary>
        /// <param name="index">
        /// 0 for the first.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        protected byte Argument(int index)
        {
            return _args[index];
        }

        /// <summary>
        /// Asks for more argument bytes before the command runs again (a command whose length
        /// depends on its first bytes).
        /// </summary>
        /// <param name="count">
        /// The total number of argument bytes, at most 4.
        /// </param>
        protected void NeedArguments(int count)
        {
            _argNeed = count;
            _state = ParseState.Arguments;
        }

        /// <summary>
        /// Prints the buffer and moves the print head to a new position on the line, as HT does.
        /// </summary>
        /// <param name="x">
        /// The new position in points from column 0.
        /// </param>
        protected void MoveHead(double x)
        {
            PrintBuffer();
            _x = x;
            _bufferStartX = _x;
        }

        /// <summary>
        /// Sets the print modes ESC ! sets on the FX-80: Elite (1), Compressed (4), Emphasized
        /// (8), Double-Strike (16), Expanded (32); 2, 64 and 128 change nothing (Table 5-1 p.61,
        /// Figure 5-2 p.59, p.62). The combination is completely reset by a new one (p.65), and
        /// the Expanded of SO ends.
        /// </summary>
        /// <param name="n">
        /// The ESC ! argument.
        /// </param>
        protected void MasterSelect(byte n)
        {
            _elite = (n & 1) != 0;
            _compressed = (n & 4) != 0;
            _emphasized = (n & 8) != 0;
            _doubleStrike = (n & 16) != 0;
            _expandedContinuous = (n & 32) != 0;
            _expandedLine = false;
        }

        /// <summary>
        /// Selects the ROM or the user-defined (RAM) characters (ESC %, p.202, p.257); refused
        /// while switch 1-4 gives the RAM to the communications buffer (p.196, p.296).
        /// </summary>
        /// <param name="on">
        /// True for the RAM characters.
        /// </param>
        /// <param name="command">
        /// The command, for the error message.
        /// </param>
        protected void UseRamCharacters(bool on, string command)
        {
            RequireRam(command);
            _ramActive = on;
        }

        /// <summary>
        /// Gives ESC K, L, Y or Z another ESC * density (a later model's ESC ?).
        /// </summary>
        /// <param name="index">
        /// 0 for K, 1 for L, 2 for Y, 3 for Z.
        /// </param>
        /// <param name="mode">
        /// The ESC * density mode.
        /// </param>
        protected void AssignShorthandGraphics(int index, int mode)
        {
            _shorthandGraphicsModes[index] = mode;
        }

        /// <summary>
        /// The ON/OFF argument: 0 or "0" off, 1 or "1" on (p.43, p.275-276).
        /// </summary>
        /// <param name="n">
        /// The argument.
        /// </param>
        /// <param name="command">
        /// The command, for the error message.
        /// </param>
        /// <returns>
        /// True for on.
        /// </returns>
        protected bool OnOff(byte n, string command)
        {
            if (n == 0 || n == (byte)'0') return false;
            if (n == 1 || n == (byte)'1') return true;
            throw NotModeled(command + " with argument " + n + " (the manual gives 0, 1, \"0\" and \"1\" only)");
        }

        /// <summary>
        /// The exception for what the manual leaves open, with the model's name first.
        /// </summary>
        /// <param name="what">
        /// What is not modeled, with the manual page.
        /// </param>
        /// <returns>
        /// The exception to throw.
        /// </returns>
        protected NotSupportedException NotModeled(string what)
        {
            return new NotSupportedException(Name + ": " + what + " is not modeled yet.");
        }

        // ── Private methods ──

        // What the Master Reset returns to its power-up state (p.28-29, p.258): the print modes,
        // line spacing, tabs, margins, the user-defined characters (p.29, p.204), the character
        // set and the 8th bit handling.
        private void ResetModes()
        {
            _elite = false;
            _compressed = _switches.CompressedDefault;
            _emphasized = _switches.EmphasizedDefault;
            _doubleStrike = false;
            _expandedContinuous = false;
            _expandedLine = false;
            _proportional = false;
            _italic = false;
            _underline = false;
            _script = ScriptNone;
            _country = _switches.Country;
            _ramActive = false;
            _printLowCodes = false;
            _printHighCodes = false;
            _eighthBit = EighthBitAsIs;
            _deselected = false;
            _lineSpacing216 = DefaultLineSpacing216;
            // Switch 2-3 ON: a 1 inch skip over the perforation (p.97, p.297).
            _skip216 = _switches.SkipOverPerforation ? 216 : 0;
            _leftMargin = 0;
            _pendingLeftMargin = double.NaN;
            _rightMargin = double.NaN;
            _hTabsDefault = true;
            _hTabCount = 0;
            _hTabsCancelled = false;
            for (int c = 0; c < VerticalChannels; c++)
            {
                _vTabCount[c] = 0;
            }
            _vChannel = 0;
            if (ResetClearsUserCharacters)
            {
                Array.Clear(_ramState, 0, _ramState.Length);
                Array.Clear(_ramData, 0, _ramData.Length);
            }
            for (int i = 0; i < _shorthandGraphicsModes.Length; i++)
            {
                _shorthandGraphicsModes[i] = i;
            }
            ResetModelModes();
        }

        // One control code as the FX-80 takes it (p.255-256).
        private void ControlFx80(byte code)
        {
            switch (code)
            {
                case Bel:
                    // Buzzes for 0.1 second (p.255); nothing on the page.
                    return;
                case Bs:
                    Backspace();
                    return;
                case Ht:
                    HorizontalTab();
                    return;
                case Lf:
                    LineFeed();
                    return;
                case Vt:
                    VerticalTab();
                    return;
                case Ff:
                    FormFeed();
                    return;
                case Cr:
                    CarriageReturn();
                    return;
                case So:
                    // Expanded for the length of the line (p.256, p.43).
                    _expandedLine = true;
                    return;
                case Si:
                    // Compressed on (p.256, p.40).
                    _compressed = true;
                    return;
                case Dc1:
                    // Selects the printer (p.256); it is already selected here.
                    return;
                case Dc2:
                    _compressed = false;
                    return;
                case Dc3:
                    // Deselects the printer, only with switch 2-1 off (p.256, p.297).
                    if (!_switches.AlwaysSelected)
                    {
                        _deselected = true;
                    }
                    return;
                case Dc4:
                    // Turns off the Expanded of SO only (p.256, p.44).
                    _expandedLine = false;
                    return;
                case Can:
                    CancelBuffer();
                    return;
                case Esc:
                    _state = ParseState.Command;
                    return;
                case Nul:
                default:
                    // An undefined code: NUL outside a tab list (the User's Manual p.255 gives NUL
                    // only as the tab list terminator) and 1-6, 16, 21-23, 25, 26, 28-31, which
                    // Appendix D p.255-256 gives no meaning; codes 128-159 come here as their
                    // mirror in 0-31 (p.263). The FX-80 Operation Manual, P8294010-3, p.3-72 (ESC I):
                    // with ESC I 0, the power-up state, "Undefined codes are ignored" in 0-31 and
                    // 128-159; its Example 1 sends a NUL under ESC I 0 and nothing prints. With
                    // ESC I 1 the printable ones never reach here (Receive prints them).
                    return;
            }
        }

        // The letter after ESC: commands without arguments run at once, the rest collect them.
        private void BeginCommand(byte value)
        {
            // The 8th bit of an ESC command letter is ignored (p.77).
            byte command = (byte)(value & 0x7F);
            _command = command;
            _state = ParseState.Normal;
            int need = ArgumentCount(command);
            if (need > 0)
            {
                _argCount = 0;
                _argNeed = need;
                _state = ParseState.Arguments;
                return;
            }
            if (command == (byte)'B')
            {
                BeginTabList(false, 0);
                return;
            }
            if (command == (byte)'D')
            {
                BeginTabList(true, 0);
                return;
            }
            ExecuteSimple(command);
        }

        // The number of argument bytes an FX-80 ESC command takes first (Appendix D p.256-263).
        private static int Fx80ArgumentCount(byte command)
        {
            switch ((char)command)
            {
                case '!':
                case '-':
                case '/':
                case '3':
                case 'A':
                case 'C':
                case 'I':
                case 'J':
                case 'N':
                case 'Q':
                case 'R':
                case 'S':
                case 'U':
                case 'W':
                case 'b':
                case 'i':
                case 'j':
                case 'l':
                case 'p':
                case 's':
                    return 1;
                case '%':
                case 'K':
                case 'L':
                case 'Y':
                case 'Z':
                    return 2;
                case '&':
                case '*':
                case ':':
                case '^':
                    return 3;
                default:
                    return 0;
            }
        }

        // An FX-80 ESC command without arguments.
        private void ExecuteSimpleFx80(byte command)
        {
            switch ((char)command)
            {
                case (char)So:
                    // ESC SO: same as SO (p.256).
                    _expandedLine = true;
                    return;
                case (char)Si:
                    // ESC SI: same as SI (p.256).
                    _compressed = true;
                    return;
                case '#':
                    // Takes the 8th bit as it comes (p.257, p.76).
                    _eighthBit = EighthBitAsIs;
                    return;
                case '=':
                    // Sets the 8th bit to 0 (p.258).
                    _eighthBit = EighthBitOff;
                    return;
                case '>':
                    // Sets the 8th bit to 1 (p.258).
                    _eighthBit = EighthBitOn;
                    return;
                case '0':
                    // 1/8 inch, 9 dots (p.257, p.81).
                    _lineSpacing216 = 27;
                    return;
                case '1':
                    // 7/72 inch (p.257, p.81).
                    _lineSpacing216 = 21;
                    return;
                case '2':
                    // 1/6 inch, 12 dots (p.258, p.81).
                    _lineSpacing216 = 36;
                    return;
                case '4':
                    _italic = true;
                    return;
                case '5':
                    _italic = false;
                    return;
                case '6':
                    // Codes 128-159 print (p.258, p.206).
                    _printHighCodes = true;
                    return;
                case '7':
                    _printHighCodes = false;
                    return;
                case '8':
                case '9':
                    // The paper-out sensor off / on (p.258): nothing on the page.
                    return;
                case '<':
                    // Unidirectional for one line (p.258): the dots land in the same places.
                    return;
                case '@':
                    MasterReset();
                    return;
                case 'B':
                case 'D':
                    // Handled by BeginCommand.
                    return;
                case 'E':
                    _emphasized = true;
                    return;
                case 'F':
                    _emphasized = false;
                    return;
                case 'G':
                    _doubleStrike = true;
                    return;
                case 'H':
                    _doubleStrike = false;
                    return;
                case 'M':
                    _elite = true;
                    return;
                case 'P':
                    _elite = false;
                    return;
                case 'O':
                    // Skip over perforation off (p.260, p.97).
                    _skip216 = 0;
                    return;
                case 'T':
                    _script = ScriptNone;
                    return;
                default:
                    throw NotModeled("ESC 0x" + command.ToString("X2") + " ('" + PrintableLetter(command) + "'), which the FX-80 command list (Appendix D p.255-263) does not have");
            }
        }

        // All argument bytes of an ESC command are in.
        private void ArgumentsComplete()
        {
            _state = ParseState.Normal;
            ExecuteWithArguments(_command);
        }

        // An FX-80 ESC command whose argument bytes are in.
        private void ExecuteWithArgumentsFx80(byte command)
        {
            byte n = _args[0];
            switch ((char)command)
            {
                case '!':
                    MasterSelect(n);
                    return;
                case '-':
                    _underline = OnOff(n, "ESC - (underline, p.257)");
                    return;
                case '/':
                    // Selects the vertical tab channel (p.257, p.119).
                    if (n > 7) throw NotModeled("ESC / " + n + " (channels are 0-7, p.257)");
                    _vChannel = n;
                    return;
                case '3':
                    // n/216 inch (p.258, p.83).
                    _lineSpacing216 = n;
                    return;
                case 'A':
                    // n/72 inch, 0 to 85 (p.258, p.81).
                    if (n > 85) throw NotModeled("ESC A " + n + " (the manual allows 0-85, p.258)");
                    _lineSpacing216 = n * 3;
                    return;
                case 'C':
                    if (n == 0 && _argNeed == 1)
                    {
                        // ESC C 0 n: the form length in inches follows (p.259).
                        _argNeed = 2;
                        _state = ParseState.Arguments;
                        return;
                    }
                    SetFormLength(_argNeed == 2, _argNeed == 2 ? _args[1] : n);
                    return;
                case 'I':
                    // ESC I 1 prints the codes 0-31 that are not control codes (p.260, p.207).
                    _printLowCodes = OnOff(n, "ESC I (p.260)");
                    return;
                case 'J':
                    // An immediate n/216 inch feed, no carriage return (p.260, p.84-85).
                    PrintBuffer();
                    MovePaper(n, false);
                    return;
                case 'j':
                    ReverseFeed(n);
                    return;
                case 'K':
                    BeginGraphics(_shorthandGraphicsModes[0], Count(), 1);
                    return;
                case 'L':
                    BeginGraphics(_shorthandGraphicsModes[1], Count(), 1);
                    return;
                case 'Y':
                    BeginGraphics(_shorthandGraphicsModes[2], Count(), 1);
                    return;
                case 'Z':
                    BeginGraphics(_shorthandGraphicsModes[3], Count(), 1);
                    return;
                case '*':
                    if (n > HighestGraphicsMode) throw NotModeled("ESC * " + n + " (the model has modes 0-" + HighestGraphicsMode + "; FX-80 Table 13-1 p.148)");
                    BeginGraphics(n, _args[1] + 256 * _args[2], 1);
                    return;
                case '^':
                    // Nine-pin graphics: d 0 single, 1 double density, two bytes per column (p.262, p.150).
                    if (n > 1) throw NotModeled("ESC ^ " + n + " (the density is 0 or 1, p.262)");
                    BeginGraphics(n == 0 ? 0 : 1, _args[1] + 256 * _args[2], 2);
                    return;
                case 'N':
                    SetSkipOverPerforation(n);
                    return;
                case 'Q':
                    SetRightMargin(n);
                    return;
                case 'l':
                    SetLeftMargin(n);
                    return;
                case 'R':
                    // International set 0-8 (p.261, p.72).
                    if (n > 8) throw NotModeled("ESC R " + n + " (the sets are 0-8, p.261)");
                    _country = (EpsonFx80Country)n;
                    return;
                case 'S':
                    // 0 superscript, 1 subscript (p.261, p.56).
                    _script = OnOff(n, "ESC S (p.261)") ? ScriptSub : ScriptSuper;
                    return;
                case 'U':
                case 'i':
                case 's':
                    // Unidirectional (p.261), immediate print (p.262), half speed (p.263): the
                    // dots land in the same places, so only the argument is checked.
                    OnOff(n, "ESC " + (char)_command);
                    return;
                case 'W':
                    // Expanded until turned off; ESC W 0 also ends the Expanded of SO (p.261, p.44, p.46).
                    _expandedContinuous = OnOff(n, "ESC W (p.261)");
                    if (!_expandedContinuous)
                    {
                        _expandedLine = false;
                    }
                    return;
                case 'p':
                    _proportional = OnOff(n, "ESC p (p.263)");
                    return;
                case 'b':
                    // ESC b n sets the vertical tabs of channel n (p.262, p.119).
                    if (n > 7) throw NotModeled("ESC b " + n + " (channels are 0-7, p.262)");
                    BeginTabList(false, n);
                    return;
                case '%':
                    SelectCharacterSet(_args[0], _args[1]);
                    return;
                case '&':
                    BeginDownload(_args[0], _args[1], _args[2]);
                    return;
                case ':':
                    CopyRomToRam(_args[0], _args[1], _args[2]);
                    return;
            }
        }

        // n1 + 256 * n2 (p.260).
        private int Count()
        {
            return _args[0] + 256 * _args[1];
        }

        // ESC @: everything to its power-up state, the Top Of Form at the current position and the
        // form 11 inches long; the print buffer is emptied (p.28-29, p.96, p.258).
        private void MasterReset()
        {
            CancelBuffer();
            ResetModes();
            SetTopOfForm(DefaultFormLength);
        }

        // ── The print buffer ──

        // A text character into the print buffer. location is the ROM location for the codes
        // 0-31 and 128-159 printed through ESC I / ESC 6, or -1 to work it out from the code.
        private void PrintCharacter(int code, int location)
        {
            LookUpCharacter(code, location >= 0, out location, out char character, out bool italic);

            Pitch pitch = EffectivePitch();
            bool expanded = _expandedContinuous || _expandedLine;
            if (pitch == Pitch.Proportional && expanded)
            {
                throw NotModeled("Proportional and Expanded together (p.50-54 and Table F-1 p.269 do not combine them)");
            }

            Glyph glyph = new Glyph();
            glyph.X = _x;
            glyph.Location = location;
            glyph.Pitch = pitch;
            glyph.Expanded = expanded;
            glyph.Emphasized = pitch == Pitch.Proportional || (pitch != Pitch.Elite && _emphasized);
            bool proportional = pitch == Pitch.Proportional;
            glyph.Script = proportional ? ScriptNone : _script;
            glyph.DoubleStrike = !proportional && (_doubleStrike || _script != ScriptNone) && DoubleStrikeAllowed;
            glyph.Underline = _underline;
            glyph.Italic = italic;
            glyph.Ram = _ramActive ? _ramState[location] : RamCopiedFromRom;
            glyph.Character = glyph.Ram == RamUndefined ? ' ' : character;
            glyph.Face = FaceName();

            if (glyph.Ram == RamDefined)
            {
                if (glyph.Script != ScriptNone) throw NotModeled("Super- or Subscript on a user-defined character (p.195-209 do not say how it is shrunk)");
                if (glyph.Underline) throw NotModeled("Underline on a user-defined character (p.55 and p.195-209 do not say which row it uses)");
                if (_italic) throw NotModeled("Italic on a user-defined character (p.195-209 do not say which RAM location it takes)");
            }

            glyph.Width = CharacterWidth(glyph);
            // The advance adds the model's extra space between characters (none on the FX-80).
            glyph.Advance = glyph.Width + ExtraSpace(expanded);
            if (glyph.X + glyph.Width > RightLimit(pitch, expanded) + Epsilon)
            {
                throw NotModeled("text past the right margin: the manual says a full buffer is printed (p.29) but not where the head and paper go then");
            }
            _buffer.Add(glyph);
            _x += glyph.Advance;
        }

        // The ROM location a text code prints (p.26, p.72, Table 17-1 p.208, switch 1-2 p.296).
        private int TextLocation(int code)
        {
            bool italic = code >= 0x80 || _italic;
            int roman = code & 0x7F;
            int location;
            if (roman == '0' && _switches.SlashedZero)
            {
                location = EpsonFx80CharacterSet.SlashedZeroLocation;
            }
            else
            {
                location = EpsonFx80CharacterSet.RomanLocation(roman, _country);
            }
            return italic ? location | 0x80 : location;
        }

        // The width a character takes on the line in points.
        private double CharacterWidth(Glyph glyph)
        {
            if (glyph.Pitch == Pitch.Proportional)
            {
                if (glyph.Ram == RamDefined)
                {
                    // The attribute byte gives the first and last column printed (p.200-201); the
                    // character takes those columns, a unit each. Reading: the manual gives no
                    // width rule for user-defined characters beyond the columns.
                    int attribute = _ramData[glyph.Location * RamBytesPerCharacter];
                    int first = (attribute >> 4) & 7;
                    int last = attribute & 15;
                    if (last < first || last > 11)
                    {
                        throw NotModeled("a user-defined character whose attribute byte gives columns " + first + " to " + last + " (p.200 allows 0 to 11)");
                    }
                    return (last - first + 1) * ProportionalUnit;
                }
                if (glyph.Ram == RamUndefined)
                {
                    throw NotModeled("an undefined user-defined character in Proportional Mode (p.204 says it prints blank but gives no width)");
                }
                return ProportionalWidth(glyph.Location) * ProportionalUnit;
            }
            double width = PitchWidth(glyph.Pitch);
            return glyph.Expanded ? width * 2 : width;
        }

        // The width of one character of a fixed pitch, not Expanded.
        private static double PitchWidth(Pitch pitch)
        {
            switch (pitch)
            {
                case Pitch.Elite:
                    return EliteWidth;
                case Pitch.Compressed:
                    return CompressedWidth;
                default:
                    return PicaWidth;
            }
        }

        // The pitch that prints after the priorities of Table 4-2 (p.53): Elite over Proportional
        // over Emphasized over Compressed; Emphasized is a Pica mode (p.50).
        private Pitch EffectivePitch()
        {
            if (_elite) return Pitch.Elite;
            if (_proportional) return Pitch.Proportional;
            if (_emphasized) return Pitch.Pica;
            if (_compressed) return Pitch.Compressed;
            return Pitch.Pica;
        }

        // The width of one character in the current pitch, for tabs, margins and backspace.
        private double CurrentCharacterWidth(string command)
        {
            CheckColumnCommand(command);
            Pitch pitch = EffectivePitch();
            if (pitch == Pitch.Proportional)
            {
                throw NotModeled(command + " in Proportional Mode (the manual counts columns in Pica, Elite and Compressed only)");
            }
            double width = PitchWidth(pitch);
            return _expandedContinuous || _expandedLine ? width * 2 : width;
        }

        // How far right text may go, in points from column 0: the ESC Q margin, or by default 80
        // Pica, 96 Elite or 132 Compressed columns (p.38, p.40, p.115); Expanded halves the
        // number of columns, not the distance (Appendix N p.303).
        private double RightLimit(Pitch pitch, bool expanded)
        {
            if (!double.IsNaN(_rightMargin)) return _rightMargin;
            if (pitch == Pitch.Compressed) return 132 * CompressedWidth;
            return LineLength;
        }

        // Prints what is in the buffer: the characters go on the page where they were typed.
        private void PrintBuffer()
        {
            int count = _buffer.Count;
            if (count == 0)
            {
                _bufferStartX = _x;
                return;
            }
            double top = _y216 * PrinterPage.PointsPerInch / 216.0;
            StringBuilder run = new StringBuilder();
            int start = 0;
            for (int i = 0; i < count; i++)
            {
                Glyph glyph = _buffer[i];
                _textLine.Append(glyph.Character);
                if (glyph.Ram == RamDefined)
                {
                    PlaceRun(start, top, run);
                    PlaceUserCharacter(glyph, top);
                    start = i + 1;
                    continue;
                }
                if (i > start && !Continues(_buffer[i - 1], glyph))
                {
                    PlaceRun(start, top, run);
                    start = i;
                }
                run.Append(glyph.Character);
            }
            PlaceRun(start, top, run);
            _buffer.Clear();
            _bufferStartX = _x;
        }

        // Whether a character joins the text run of the one before it: same look, right after it,
        // and not Proportional (the stand-in's fixed advance cannot follow proportional widths).
        private static bool Continues(Glyph before, Glyph next)
        {
            return next.Pitch != Pitch.Proportional && before.Pitch == next.Pitch && before.Expanded == next.Expanded &&
                   before.Emphasized == next.Emphasized && before.Italic == next.Italic && before.Underline == next.Underline &&
                   before.Script == next.Script && before.DoubleStrike == next.DoubleStrike &&
                   string.Equals(before.Face, next.Face, StringComparison.Ordinal) &&
                   Math.Abs(before.Advance - before.Width) < Epsilon &&
                   Math.Abs(before.X + before.Width - next.X) < Epsilon;
        }

        // Places the text run that begins at buffer entry start, and empties run.
        private void PlaceRun(int start, double top, StringBuilder run)
        {
            if (run.Length == 0)
            {
                return;
            }
            Glyph first = _buffer[start];
            string text = run.ToString();
            run.Clear();
            PrinterTextStyle style = PrinterTextStyle.None;
            if (first.Emphasized) style |= PrinterTextStyle.Bold;
            if (first.Italic) style |= PrinterTextStyle.Italic;
            if (first.Underline) style |= PrinterTextStyle.Underline;
            // The stand-in Courier advances 0.6 of its size, so the size that gives the pitch is the
            // width over 0.6; a Proportional character is drawn at the Pica size.
            double size = first.Pitch == Pitch.Proportional ? PicaWidth / PrinterPageDrawing.CourierAdvance : first.Width / PrinterPageDrawing.CourierAdvance;
            // Superscript sits at the top of the line, Subscript ends on the baseline (p.57).
            double baseline = top + (first.Script == ScriptSuper ? ScriptHeight : BaselineBelowTop);
            string font = FontNamePrefix + first.Face + FontName(first);
            PrinterPage page = Page();
            page.Add(PrinterPageItem.TextRun(ColumnZeroX + first.X, baseline, text, font, size, style));
            if (first.DoubleStrike)
            {
                // The second pass, 1/216 inch lower (p.48).
                page.Add(PrinterPageItem.TextRun(ColumnZeroX + first.X, baseline + DoubleStrikeOffset, text, font, size, style));
            }
            _pageUsed = true;
        }

        // The font name a run asks for, which the stand-in note shows.
        private static string FontName(Glyph glyph)
        {
            string name;
            switch (glyph.Pitch)
            {
                case Pitch.Elite:
                    name = "Elite";
                    break;
                case Pitch.Compressed:
                    name = "Compressed";
                    break;
                case Pitch.Proportional:
                    name = "Proportional";
                    break;
                default:
                    name = "Pica";
                    break;
            }
            if (glyph.Expanded) name += " Expanded";
            if (glyph.Script == ScriptSuper) name += " Superscript";
            if (glyph.Script == ScriptSub) name += " Subscript";
            return name;
        }

        // Draws a user-defined character as dots (p.197-201): 11 columns half a dot apart; the
        // attribute byte's bit 7 puts the 8 data bits on the top 8 pins, else the bottom 8; in
        // Proportional Mode only its columns first to last print. Emphasized adds each dot half a
        // dot to the right (p.49); Expanded spreads the columns twice as far apart and adds a copy
        // of each dot one full dot to the right (p.42-43, Figure 3-6).
        private void PlaceUserCharacter(Glyph glyph, double top)
        {
            int at = glyph.Location * RamBytesPerCharacter;
            int attribute = _ramData[at];
            bool proportional = glyph.Pitch == Pitch.Proportional;
            int first = proportional ? (attribute >> 4) & 7 : 0;
            int last = proportional ? attribute & 15 : 11;
            double unit = proportional ? ProportionalUnit : PitchWidth(glyph.Pitch) / 12.0;
            int columns = glyph.Expanded ? 24 : last - first + 1;
            int rows = 9;
            int rowBytes = (columns + 7) / 8;
            byte[] dots = new byte[rowBytes * rows];
            int pinOffset = (attribute & 0x80) != 0 ? 0 : 1;
            for (int c = first; c <= last && c < 11; c++)
            {
                int data = _ramData[at + 1 + c];
                if (data == 0) continue;
                int column = glyph.Expanded ? c * 2 : c - first;
                for (int bit = 0; bit < 8; bit++)
                {
                    if ((data & (0x80 >> bit)) == 0) continue;
                    int row = bit + pinOffset;
                    SetDot(dots, rowBytes, columns, column, row);
                    if (glyph.Expanded) SetDot(dots, rowBytes, columns, column + 2, row);
                    if (glyph.Emphasized)
                    {
                        SetDot(dots, rowBytes, columns, column + 1, row);
                        if (glyph.Expanded) SetDot(dots, rowBytes, columns, column + 3, row);
                    }
                }
            }
            PrinterPage page = Page();
            page.Add(PrinterPageItem.BitImage(ColumnZeroX + glyph.X, top, columns, rows, unit, PinPitch, dots));
            if (glyph.DoubleStrike)
            {
                page.Add(PrinterPageItem.BitImage(ColumnZeroX + glyph.X, top + DoubleStrikeOffset, columns, rows, unit, PinPitch, dots));
            }
            _pageUsed = true;
        }

        // Sets one dot of a packed bit image; a dot outside it is dropped.
        private static void SetDot(byte[] dots, int rowBytes, int columns, int column, int row)
        {
            if (column < 0 || column >= columns) return;
            dots[row * rowBytes + (column >> 3)] |= (byte)(0x80 >> (column & 7));
        }

        // CAN: the text in the buffer is cancelled, modes stay (p.30, p.256); the head never
        // printed it, so it is where the buffer began.
        private void CancelBuffer()
        {
            _buffer.Clear();
            _x = _bufferStartX;
        }

        // DEL: deletes the last text character in the buffer (p.31, p.256); with none, nothing.
        private void DeleteLast()
        {
            int count = _buffer.Count;
            if (count == 0)
            {
                return;
            }
            _x = _buffer[count - 1].X;
            _buffer.RemoveAt(count - 1);
        }

        // ── Head and paper movement ──

        // CR: prints the buffer, the head goes to the left margin; a left margin set by ESC l takes
        // effect here (p.114); Expanded of SO ends with the line (p.43); switch 2-4 adds a line feed
        // (p.256, p.297).
        private void CarriageReturn()
        {
            PrintBuffer();
            if (!double.IsNaN(_pendingLeftMargin))
            {
                _leftMargin = _pendingLeftMargin;
                _pendingLeftMargin = double.NaN;
            }
            _x = _leftMargin;
            _bufferStartX = _x;
            _expandedLine = false;
            if (_switches.AutoLineFeed)
            {
                LineFeed();
            }
        }

        // LF: prints the buffer, feeds one line at the current spacing and resets the buffer's
        // character count (p.255). Reading: a zero count means the next line starts at the left
        // margin, so the head returns there.
        private void LineFeed()
        {
            PrintBuffer();
            FinishTextLine();
            _expandedLine = false;
            _x = _leftMargin;
            _bufferStartX = _x;
            MovePaper(_lineSpacing216, true);
        }

        // ESC j n: an immediate reverse feed of n/216 inch (p.86, p.262).
        private void ReverseFeed(int n)
        {
            PrintBuffer();
            if (_y216 - n < 0)
            {
                throw NotModeled("a reverse feed above the top of the form (p.86-87 only warn about it)");
            }
            _y216 -= n;
            _pageUsed = true;
        }

        // Moves the paper forward; past the end of a form the page is done and the next one starts
        // (the form length, p.91-95). A line feed into the skip-over-perforation lines goes on to
        // the next top of form (p.96-97).
        private void MovePaper(int amount216, bool lineFeed)
        {
            _y216 += amount216;
            _pageUsed = true;
            while (_y216 >= _formLength216)
            {
                _y216 -= _formLength216;
                FinishPage(true);
                _pageUsed = _y216 > 0;
            }
            if (lineFeed && _skip216 > 0 && _y216 > 0 && _y216 >= _formLength216 - _skip216)
            {
                _y216 = 0;
                FinishPage(true);
            }
        }

        // FF: prints the buffer and advances to the next top of form (p.91-92, p.255).
        private void FormFeed()
        {
            PrintBuffer();
            FinishTextLine();
            _expandedLine = false;
            _y216 = 0;
            FinishPage(true);
        }

        // VT: prints the buffer and feeds to the next vertical tab stop of the active channel;
        // past the last one, to the top of the next form, line 0 (p.102-103, p.255).
        private void VerticalTab()
        {
            PrintBuffer();
            FinishTextLine();
            _expandedLine = false;
            int count = _vTabCount[_vChannel];
            if (count == 0)
            {
                throw NotModeled("VT with no vertical tabs set in channel " + _vChannel + " (p.101-106 do not say what it does)");
            }
            for (int i = 0; i < count; i++)
            {
                int stop = _vTabs[_vChannel, i];
                if (stop > _y216)
                {
                    MovePaper(stop - _y216, false);
                    return;
                }
            }
            _y216 = 0;
            FinishPage(true);
        }

        // HT: prints the buffer and moves the head to the next tab stop (p.255): the ESC D stops,
        // or by default every 8 columns of the current pitch (p.112).
        private void HorizontalTab()
        {
            PrintBuffer();
            if (_leftMargin > Epsilon || !double.IsNaN(_pendingLeftMargin))
            {
                throw NotModeled("HT with a left margin set (p.106-115 do not say whether tabs count from column 0 or the margin)");
            }
            if (_hTabsCancelled)
            {
                throw NotModeled("HT after a margin command cancelled the ESC D tabs (p.115 does not say what is left)");
            }
            double next = double.NaN;
            if (_hTabsDefault)
            {
                if (_expandedContinuous || _expandedLine)
                {
                    throw NotModeled("HT on the default tabs in Expanded Mode (p.113 lists the stops 8, 24, 40, 56 without the rule behind them)");
                }
                double step = 8 * CurrentCharacterWidth("HT on the default tabs");
                double stop = (Math.Floor((_x + Epsilon) / step) + 1) * step;
                if (stop <= RightLimit(EffectivePitch(), false) + Epsilon)
                {
                    next = stop;
                }
            }
            else
            {
                for (int i = 0; i < _hTabCount; i++)
                {
                    if (_hTabs[i] > _x + Epsilon)
                    {
                        next = _hTabs[i];
                        break;
                    }
                }
            }
            if (double.IsNaN(next))
            {
                throw NotModeled("HT with no tab stop to the right of the head (p.106-113 do not say what happens)");
            }
            _x = next;
            _bufferStartX = _x;
        }

        // BS: prints the buffer and moves the head back one space in the current pitch (p.69, p.255),
        // in all six pitches (p.276).
        private void Backspace()
        {
            PrintBuffer();
            double width = CurrentCharacterWidth("BS");
            if (_x - width < _leftMargin - Epsilon)
            {
                throw NotModeled("BS at the left margin (p.69-70 do not say what happens)");
            }
            _x -= width;
            _bufferStartX = _x;
        }

        // ── Forms and tabs ──

        // ESC C n (n lines in the current spacing, 1-127) or ESC C 0 n (n inches, 1-22); also sets
        // the Top Of Form at the current position and ends skip over perforation (p.93-97, p.259).
        private void SetFormLength(bool inches, int n)
        {
            int length;
            if (inches)
            {
                if (n < 1 || n > 22) throw NotModeled("ESC C 0 " + n + " (the manual allows 1-22 inches, p.259)");
                length = n * 216;
            }
            else
            {
                if (n < 1 || n > 127) throw NotModeled("ESC C " + n + " (the manual allows 1-127 lines, p.259)");
                length = n * _lineSpacing216;
                if (length == 0) throw NotModeled("ESC C with a line spacing of 0 (a form 0 long)");
            }
            PrintBuffer();
            _skip216 = 0;
            SetTopOfForm(length);
        }

        // The Top Of Form moves to where the paper is now (p.93, p.96): the page in progress ends
        // here (cut at the head) and the next form, of the new length, starts at this line.
        private void SetTopOfForm(int formLength216)
        {
            if (_y216 > 0)
            {
                double height = _y216 * PrinterPage.PointsPerInch / 216.0;
                PrinterPage? page = _page;
                bool used = _pageUsed;
                _page = null;
                _pageUsed = false;
                if (used)
                {
                    // A page that was only fed through has no number yet.
                    int number = page != null ? page.Number : ++_pageNumber;
                    PrinterPage cut = new PrinterPage(number, PaperWidth, height, DotsPerInchAcross, DotsPerInchDown);
                    if (page != null)
                    {
                        IReadOnlyList<PrinterPageItem> items = page.Items;
                        for (int i = 0; i < items.Count; i++)
                        {
                            cut.Add(items[i]);
                        }
                    }
                    _finishedPages.Add(cut);
                    PageDone?.Invoke(cut);
                }
                _y216 = 0;
            }
            else if (_page != null && _formLength216 != formLength216)
            {
                // At the top of form already: the page in progress just gets the new length.
                PrinterPage old = _page;
                PrinterPage resized = new PrinterPage(old.Number, PaperWidth, formLength216 * PrinterPage.PointsPerInch / 216.0, old.DotsPerInchX, old.DotsPerInchY);
                IReadOnlyList<PrinterPageItem> items = old.Items;
                for (int i = 0; i < items.Count; i++)
                {
                    resized.Add(items[i]);
                }
                _page = resized;
            }
            _formLength216 = formLength216;
        }

        // ESC N n: skip n lines (in the current spacing) at the bottom of every form, 1-127 and less
        // than the form length (p.96, p.260).
        private void SetSkipOverPerforation(int n)
        {
            int length = n * _lineSpacing216;
            if (n < 1 || n > 127 || length >= _formLength216)
            {
                throw NotModeled("ESC N " + n + " (the manual allows 1-127 lines, less than the form length, p.96)");
            }
            _skip216 = length;
        }

        // ESC B / ESC b n / ESC D start a list of tab stops ended by 0 or a number below the last
        // one (p.102, p.108, p.259).
        private void BeginTabList(bool horizontal, int channel)
        {
            _tabListHorizontal = horizontal;
            _tabListChannel = channel;
            _tabListCount = 0;
            _tabListLast = 0;
            if (horizontal)
            {
                // ESC D resets the current tabs (p.259).
                _hTabsDefault = false;
                _hTabsCancelled = false;
                _hTabCount = 0;
            }
            else
            {
                _vTabCount[channel] = 0;
            }
            _state = ParseState.TabStops;
        }

        // One byte of a tab list.
        private void TabStop(int n)
        {
            if (n == 0 || n < _tabListLast)
            {
                _state = ParseState.Normal;
                return;
            }
            if (n == _tabListLast)
            {
                // Appendix D (p.259) ends the list on a number below the last; Appendix G (p.276)
                // also on one equal to it.
                _state = ParseState.Normal;
                throw NotModeled("a tab list repeating its last stop (p.259 and p.276 disagree whether it ends the list)");
            }
            _tabListLast = n;
            if (_tabListHorizontal)
            {
                if (_tabListCount >= MaxHorizontalTabs)
                {
                    _state = ParseState.Normal;
                    throw NotModeled("more than 32 horizontal tabs (p.259)");
                }
                // Set in the current pitch; later pitch changes do not move them (p.110, p.259).
                _hTabs[_tabListCount++] = n * CurrentCharacterWidth("ESC D");
                _hTabCount = _tabListCount;
                return;
            }
            if (_tabListCount >= MaxVerticalTabs)
            {
                _state = ParseState.Normal;
                throw NotModeled("more than 16 vertical tabs (p.259)");
            }
            if (n > 254)
            {
                _state = ParseState.Normal;
                throw NotModeled("a vertical tab at line " + n + " (the manual allows 1-254, p.106)");
            }
            // Lines in the current spacing, fixed on the paper once set (p.106, p.259).
            _vTabs[_tabListChannel, _tabListCount++] = n * _lineSpacing216;
            _vTabCount[_tabListChannel] = _tabListCount;
        }

        // ESC l n: the left margin at column n of the current pitch, 0-78 Pica, 0-93 Elite, 0-133
        // Compressed; a wrong one is ignored; it takes effect at the next CR, cancels the buffer's
        // text and the ESC D tabs (p.113-115, p.263).
        private void SetLeftMargin(int n)
        {
            if (_expandedContinuous || _expandedLine)
            {
                throw NotModeled("ESC l in Expanded Mode (p.114 gives the ranges for Pica, Elite and Compressed only)");
            }
            Pitch pitch = EffectivePitch();
            double width = CurrentCharacterWidth("ESC l");
            int max = pitch == Pitch.Elite ? 93 : pitch == Pitch.Compressed ? 133 : 78;
            if (n > max)
            {
                return;
            }
            CancelBuffer();
            CancelTabs();
            _pendingLeftMargin = n * width;
        }

        // ESC Q n: the right margin after column n of the current pitch, 2-80 Pica, 3-96 Elite,
        // 4-137 Compressed, at least that many columns right of the left margin; a wrong one is
        // ignored; it cancels the buffer's text and the ESC D tabs (p.114-115, p.261).
        private void SetRightMargin(int n)
        {
            if (_expandedContinuous || _expandedLine)
            {
                throw NotModeled("ESC Q in Expanded Mode (p.115 gives the ranges for Pica, Elite and Compressed only)");
            }
            Pitch pitch = EffectivePitch();
            double width = CurrentCharacterWidth("ESC Q");
            int min = pitch == Pitch.Elite ? 3 : pitch == Pitch.Compressed ? 4 : 2;
            int max = pitch == Pitch.Elite ? 96 : pitch == Pitch.Compressed ? 137 : 80;
            double left = double.IsNaN(_pendingLeftMargin) ? _leftMargin : _pendingLeftMargin;
            double right = n * width;
            if (n < min || n > max || right - left < min * width - Epsilon)
            {
                return;
            }
            CancelBuffer();
            CancelTabs();
            _rightMargin = right;
        }

        // The margin commands cancel the tabs set by ESC D (p.115).
        private void CancelTabs()
        {
            if (!_hTabsDefault)
            {
                _hTabsCancelled = true;
                _hTabCount = 0;
            }
        }

        // ── User-defined characters ──

        // ESC % n1 n2: ROM (0) or RAM (1) characters; n2 is the RAM area, only 0 exists (p.202, p.257).
        private void SelectCharacterSet(int n1, int n2)
        {
            RequireRam("ESC %");
            if (n1 > 1 || n2 != 0) throw NotModeled("ESC % " + n1 + " " + n2 + " (the manual gives 0 or 1, then 0, p.257)");
            _ramActive = n1 == 1;
        }

        // ESC & 0 c1 c2: defines the characters c1 to c2, 12 bytes each: the attribute byte and 11
        // columns (p.196-201, p.257).
        private void BeginDownload(int area, int first, int last)
        {
            RequireRam("ESC &");
            if (area != 0) throw NotModeled("ESC & with RAM area " + area + " (only area 0 exists, p.196)");
            if (last < first) throw NotModeled("ESC & from " + first + " to " + last + " (the manual gives a range c1 to c2, p.196)");
            PrintBuffer();
            _downloadFirst = first;
            _downloadData = new byte[(last - first + 1) * RamBytesPerCharacter];
            _downloadIndex = 0;
            _state = ParseState.Download;
        }

        // The data of ESC & is in.
        private void StoreDownload()
        {
            int count = _downloadData.Length / RamBytesPerCharacter;
            for (int i = 0; i < count; i++)
            {
                int location = _downloadFirst + i;
                Array.Copy(_downloadData, i * RamBytesPerCharacter, _ramData, location * RamBytesPerCharacter, RamBytesPerCharacter);
                _ramState[location] = RamDefined;
            }
        }

        // ESC : 0 0 0: copies the ROM characters into RAM (p.204, p.258).
        private void CopyRomToRam(int n1, int n2, int n3)
        {
            RequireRam("ESC :");
            if (n1 != 0 || n2 != 0 || n3 != 0) throw NotModeled("ESC : with arguments other than 0 0 0 (p.258)");
            for (int i = 0; i < _ramState.Length; i++)
            {
                _ramState[i] = RamCopiedFromRom;
            }
        }

        // The RAM holds characters only with switch 1-4 off (p.196, p.296).
        private void RequireRam(string command)
        {
            if (_switches.CommunicationsBuffer)
            {
                throw NotModeled(command + " with switch 1-4 on (the RAM is the communications buffer; p.196 does not say what the command does then)");
            }
        }

        // ── Graphics ──

        // Starts a graphics command of mode 0-6 (Table 13-1 p.148) with count columns, one byte
        // each, or two for nine-pin graphics (p.150). The buffer is printed first (p.142).
        private void BeginGraphics(int mode, int count, int bytesPerColumn)
        {
            PrintBuffer();
            double dotsPerInch;
            bool noAdjacent = false;
            switch (mode)
            {
                case 0:
                    dotsPerInch = 60;
                    break;
                case 1:
                    dotsPerInch = 120;
                    break;
                case 2:
                    // High-speed double density does not print two dots side by side in a row (p.143-144).
                    dotsPerInch = 120;
                    noAdjacent = true;
                    break;
                case 3:
                    // Quadruple density has the same limit (p.146).
                    dotsPerInch = 240;
                    noAdjacent = true;
                    break;
                case 4:
                    dotsPerInch = 80;
                    break;
                case 5:
                    dotsPerInch = 72;
                    break;
                case 6:
                    dotsPerInch = 90;
                    break;
                default:
                    // Mode 7, only on later models: 144 dots per inch, adjacent dots allowed (Epson
                    // ESC/P Reference Manual, 1997, ESC * 9-pin, p.C-177 to C-179).
                    dotsPerInch = 144;
                    break;
            }
            double dotWidth = PrinterPage.PointsPerInch / dotsPerInch;
            if (_x + count * dotWidth > LineLength + Epsilon)
            {
                throw NotModeled("graphics past the end of the 8-inch line (p.130 and p.276 say the extra dots are dropped and printing continues on the next line, not how far the paper moves)");
            }
            if (count == 0)
            {
                return;
            }
            _gfxColumns = count;
            _gfxBytesPerColumn = bytesPerColumn;
            _gfxDotWidth = dotWidth;
            _gfxNoAdjacentDots = noAdjacent;
            _gfxData = new byte[count * bytesPerColumn];
            _gfxIndex = 0;
            _state = ParseState.Graphics;
        }

        // Places the graphics just received at the head as dots: bit 7 fires the top pin, bit 0 the
        // eighth (p.132, p.137); in nine-pin graphics bit 7 of the second byte fires the ninth (p.150).
        private void PlaceGraphics()
        {
            int columns = _gfxColumns;
            int rows = _gfxBytesPerColumn == 2 ? 9 : 8;
            int rowBytes = (columns + 7) / 8;
            byte[] dots = new byte[rowBytes * rows];
            Span<bool> printedBefore = stackalloc bool[9];
            for (int c = 0; c < columns; c++)
            {
                int first = _gfxData[c * _gfxBytesPerColumn];
                for (int row = 0; row < rows; row++)
                {
                    bool set = row < 8
                        ? (first & (0x80 >> row)) != 0
                        : (_gfxData[c * _gfxBytesPerColumn + 1] & 0x80) != 0;
                    if (set && _gfxNoAdjacentDots && printedBefore[row])
                    {
                        // The second of two side-by-side dots is not printed (Figure 13-1 p.144).
                        set = false;
                    }
                    printedBefore[row] = set;
                    if (set)
                    {
                        dots[row * rowBytes + (c >> 3)] |= (byte)(0x80 >> (c & 7));
                    }
                }
            }
            double top = _y216 * PrinterPage.PointsPerInch / 216.0;
            Page().Add(PrinterPageItem.BitImage(ColumnZeroX + _x, top, columns, rows, _gfxDotWidth, PinPitch, dots));
            _pageUsed = true;
            _x += columns * _gfxDotWidth;
            _bufferStartX = _x;
        }

        // ── Pages ──

        // The page in progress, started when needed.
        private PrinterPage Page()
        {
            if (_page == null)
            {
                _pageNumber++;
                _page = new PrinterPage(_pageNumber, PaperWidth, _formLength216 * PrinterPage.PointsPerInch / 216.0, DotsPerInchAcross, DotsPerInchDown);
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

        // The text view: one line per line feed, form feed or vertical tab.
        private void FinishTextLine()
        {
            string line = _textLine.ToString();
            _textLine.Clear();
            _lines.Add(line);
            LinePrinted?.Invoke(line);
        }

        // Whether a code 0-31 can print as a character after ESC I 1: not 7-15, 17-20, 24 or 27,
        // which stay control codes (p.207).
        private static bool IsPrintableLowCode(int code)
        {
            if (code >= 7 && code <= 15) return false;
            if (code >= 17 && code <= 20) return false;
            return code != 24 && code != 27;
        }

        // A letter for an error message.
        private static string PrintableLetter(byte command)
        {
            return command >= 0x20 && command < 0x7F ? ((char)command).ToString() : "?";
        }

        // ── Nested types ──

        // Where the parser is.
        private enum ParseState
        {
            Normal,
            Command,
            Arguments,
            TabStops,
            Graphics,
            Download,
        }

        // The pitch a character prints in.
        private enum Pitch
        {
            Pica,
            Elite,
            Compressed,
            Proportional,
        }

        // One character in the print buffer, with the look it had when it arrived.
        private struct Glyph
        {
            public double X;
            public double Width;
            public double Advance;
            public string Face;
            public int Location;
            public char Character;
            public Pitch Pitch;
            public bool Expanded;
            public bool Emphasized;
            public bool DoubleStrike;
            public bool Underline;
            public bool Italic;
            public int Script;
            public byte Ram;
        }
    }
}
