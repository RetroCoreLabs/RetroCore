//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

// Source for this printer: Epson, "ESC/P Reference Manual" (December 1997), the command
// descriptions marked "9-Pin ESC/P" (pages C-nn), the 9-pin Command Table (p.T-22 to T-37,
// column "FX-850", 1987), the FX-850 Feature Summary (p.F-99) and the character tables (p.A-2).
//
// Which commands the FX-850 has was read from the Command Table's FX-850 column, cell by cell,
// from the PDF's text positions (not from the layout text, where empty cells collapse):
//  - it has every FX-80 command except ESC i and ESC j (p.T-34/T-35: blank for the FX-850);
//  - it adds ESC SP, ESC $, ESC \, ESC ?, ESC a, ESC k, ESC t, ESC w, ESC x, ESC EM, the
//    ESC R sets 9-12 and ESC * density 7 (p.T-22 to T-35);
//  - ESC % takes one argument byte, not the FX-80's two (p.C-92), and ESC ! sets three more
//    modes (p.C-120);
//  - it has no ESC ( command, no ESC g, ESC m, ESC e, ESC f nor ESC r (p.T-22, T-30, T-34).
//
// What the FX-850 shares with the FX-80 runs the FX-80 code in EpsonNinePinPrinter; where the
// ESC/P manual says the FX-850 does it differently, this class does it the FX-850 way. The
// character tables, ESC 6 / ESC I and ESC @ are the main differences.

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// The Epson FX-850 9-pin dot-matrix printer (1987): the FX-80's ESC codes plus the commands
    /// of the later 9-pin printers, among them ESC t, the character table choice that every job
    /// of Windows 3.x's EPSON9.DRV starts with.
    /// </summary>
    /// <remarks>
    /// <para>Built from the Epson ESC/P Reference Manual (1997); every command cites its page.
    /// What it shares with the FX-80 is <see cref="EpsonNinePinPrinter"/>.</para>
    /// <para><b>What it adds to the FX-80</b></para>
    /// Commands:
    ///  - ESC t: the italic or the graphic character table (p.C-79). The graphic table is drawn
    ///    as the PC437 table of p.A-2 (the default table 1, p.C-79).
    ///  - ESC R 0-12: four more international sets, Norway, Denmark II, Spain II and Latin
    ///    America (p.C-82).
    ///  - ESC 6 / ESC 7 / ESC I: with the graphic table, the codes 128-159 and the codes 0-6, 16,
    ///    17, 21-23, 25, 26, 28-31 can print; with the italic table the commands have no effect
    ///    (p.C-152, C-154, C-155).
    ///  - ESC x: draft or NLQ (p.C-94); NLQ turns Double-Strike off until draft returns (p.R-51).
    ///    ESC k: the NLQ typeface, Roman or Sans Serif (p.C-96).
    ///  - ESC SP: extra space after every character, n/120 inch, doubled in Expanded (p.C-109).
    ///  - ESC $: the head to n/60 inch from the left margin (p.C-32); ESC \: the head n/120 inch
    ///    to the right (p.C-35).
    ///  - ESC ?: another ESC * density for ESC K, L, Y or Z (p.C-182); ESC * density 7, 144 dots
    ///    per inch (p.C-179).
    ///  - ESC !: also Proportional (2), Italic (64) and Underline (128) (p.C-120).
    ///  - ESC % takes one argument (p.C-92); ESC : is ESC : NUL n m with the Roman (0) typeface
    ///    (p.C-90); ESC @ keeps the user-defined characters (p.C-199).
    ///  - ESC a 0 (flush left, the default), ESC w 0 and ESC EM "0" (continuous paper) are
    ///    accepted.
    /// <para><b>The pages</b></para>
    /// <para>As the FX-80: 8-inch print line (p.F-99), 1/72 inch pins, text in the Courier
    /// stand-in. The fonts asked for are named "FX-850 ..." and say "NLQ Roman" or "NLQ Sans
    /// Serif" in NLQ.</para>
    /// <para><b>Our values</b></para>
    /// <para>The switch factory positions (see <see cref="EpsonFx850Switches"/>), and the FX-80's
    /// paper width and column-0 position.</para>
    /// <para><b>Not modeled</b></para>
    /// <para>These throw <see cref="NotSupportedException"/> and have a row in Nuget/BUGS.md
    /// ("Epson FX-850 printer"): text in Proportional Mode (the 9-pin widths of p.A-26 to A-29 are
    /// not built in yet), ESC a 1-3 (justification), ESC w 1 (double height), ESC EM other than
    /// "0" (single sheets), DC3 (it depends on the SLCT IN line, p.C-207), ESC \ to the left (its
    /// parameter range, p.C-35, has no negative values), ESC SP extra space with the commands that
    /// count columns (p.C-109 does not say whether a column includes it), NLQ with Compressed,
    /// Super- or Subscript or user-defined characters, NLQ user-defined characters (ESC &amp; in
    /// NLQ, p.C-86), the Sans Serif ESC :, the RAM characters 128-255, international characters
    /// in the italic upper half, code 0 and code 255 where the tables show no character, and the
    /// switches the manual does not explain (1-1, 1-4, 2-2).</para>
    /// </remarks>
    [PrinterModel(Id = ModelId, Name = "Epson FX-850", Maker = "Epson", Connections = PrinterConnection.Parallel | PrinterConnection.Serial,
        Description = "9-pin dot-matrix printer, 9-pin ESC/P at FX-850 level: the FX-80 codes plus character tables (ESC t), NLQ, more international sets, print position commands; prints Windows 3.x Epson 9-pin jobs.")]
    public sealed class EpsonFx850Printer : EpsonNinePinPrinter
    {
        // ── Fields ──

        private readonly EpsonFx850Switches _fx850Switches;

        // The modes of the FX-850 that the FX-80 does not have.
        private bool _graphicTable;
        private int _country;
        private bool _nlq;
        private bool _sansSerif;
        private int _extraSpace120;

        // ── Constants ──

        /// <summary>
        /// The model's id in settings and the <c>.ini</c> command.
        /// </summary>
        public const string ModelId = "fx850";

        /// <summary>
        /// The name prefix of the fonts the text runs ask for; the stand-in Courier draws them.
        /// </summary>
        public const string FontPrefix = "FX-850 ";

        // The highest international set ESC R takes (p.C-82).
        private const int HighestCountry = 12;

        // ESC EM "0": exit cut-sheet feeder mode (p.C-158).
        private const byte ExitCutSheet = (byte)'0';

        // The DC3 control code (p.C-207).
        private const byte Dc3 = 0x13;

        // The 12 codes an international set changes (p.C-82).
        private static readonly byte[] s_internationalCodes = { 35, 36, 64, 91, 92, 93, 94, 96, 123, 124, 125, 126 };

        // The characters of the 13 international sets, p.C-82, in the order of the codes above.
        // Set 7 code 35 is the peseta sign, printed "Pt" in the table.
        private static readonly string[] s_internationalCharacters =
        {
            "#$@[\\]^`{|}~", //  0 USA
            "#$à°ç§^`éùè¨", //  1 France
            "#$§ÄÖÜ^`äöüß", //  2 Germany
            "£$@[\\]^`{|}~", //  3 United Kingdom
            "#$@ÆØÅ^`æøå~", //  4 Denmark I
            "#¤ÉÄÖÅÜéäöåü", //  5 Sweden
            "#$@°\\é^ùàòèì", //  6 Italy
            "₧$@¡Ñ¿^`¨ñ}~", //  7 Spain I
            "#$@[¥]^`{|}~", //  8 Japan (English)
            "#¤ÉÆØÅÜéæøåü", //  9 Norway
            "#$ÉÆØÅÜéæøåü", // 10 Denmark II
            "#$á¡Ñ¿é`íñóú", // 11 Spain II
            "#$á¡Ñ¿éüíñóú", // 12 Latin America
        };

        // The graphic character table, codes 128-255, as p.A-2 draws PC437 (US). Code 225 is
        // named ß in the width table (p.A-27); code 255 is an empty cell there and a space in the
        // width table (p.A-27, "SP 255").
        private const string GraphicUpperHalf =
            "ÇüéâäàåçêëèïîìÄÅ" + // 128-143
            "ÉæÆôöòûùÿÖÜ¢£¥₧ƒ" + // 144-159
            "áíóúñÑªº¿⌐¬½¼¡«»" + // 160-175
            "░▒▓│┤╡╢╖╕╣║╗╝╜╛┐" + // 176-191
            "└┴┬├─┼╞╟╚╔╩╦╠═╬╧" + // 192-207
            "╨╤╥╙╘╒╓╫╪┘┌█▄▌▐▀" + // 208-223
            "αßΓπΣσµτΦΘΩδ∞φε∩" + // 224-239
            "≡±≥≤⌠⌡÷≈°∙·√ⁿ²■ ";   // 240-255

        // The graphic table's symbols at codes 0-31, as p.A-2 draws them; code 0 is an empty
        // cell (the model refuses to print it).
        private const string GraphicLowCodes =
            " ☺☻♥♦♣♠•◘○◙♂♀♪♫☼" + //  0-15
            "►◄↕‼¶§▬↨↑↓→←∟↔▲▼";   // 16-31

        // ── Constructors ──

        /// <summary>
        /// Builds the printer with our switch values (see <see cref="EpsonFx850Switches"/>), for
        /// the model catalogue.
        /// </summary>
        public EpsonFx850Printer()
            : this(new EpsonFx850Switches())
        {
        }

        /// <summary>
        /// Builds the printer with its DIP switches set.
        /// </summary>
        /// <param name="switches">
        /// The switch settings; the model keeps a copy.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="switches"/> is null.
        /// </exception>
        /// <exception cref="NotSupportedException">
        /// Thrown for a switch the model refuses: 1-1, 1-4 or 2-2 ON, or Japan.
        /// </exception>
        public EpsonFx850Printer(EpsonFx850Switches switches)
            : base(SharedSettings(switches))
        {
            _fx850Switches = switches.Copy();
            PowerUp();
        }

        // ── Properties ──

        /// <inheritdoc/>
        public override string Name => "Epson FX-850";

        /// <summary>
        /// Gets a copy of the DIP switch settings.
        /// </summary>
        public EpsonFx850Switches Switches => _fx850Switches.Copy();

        /// <summary>
        /// Gets whether the graphic character table is selected (ESC t 1, p.C-79); false for the
        /// italic table.
        /// </summary>
        public bool GraphicTable => _graphicTable;

        /// <summary>
        /// Gets the international set ESC R or the switches picked, 0-12 (p.C-82).
        /// </summary>
        public int InternationalSet => _country;

        /// <summary>
        /// Gets whether NLQ printing is selected (ESC x 1, p.C-94).
        /// </summary>
        public bool Nlq => _nlq;

        /// <inheritdoc/>
        protected override string FontNamePrefix => FontPrefix;

        /// <inheritdoc/>
        protected override int HighestGraphicsMode => 7;

        /// <inheritdoc/>
        protected override int DefaultFormLength => _fx850Switches.TwelveInchPage ? 12 * 216 : DefaultFormLength216;

        /// <inheritdoc/>
        /// <remarks>
        /// ESC @ "does not affect user-defined characters" (p.C-199).
        /// </remarks>
        protected override bool ResetClearsUserCharacters => false;

        /// <inheritdoc/>
        /// <remarks>
        /// NLQ overrides Double-Strike; it resumes with draft printing (p.R-51; p.C-94).
        /// </remarks>
        protected override bool DoubleStrikeAllowed => !_nlq;

        // ── Protected methods ──

        /// <inheritdoc/>
        protected override void ResetModelModes()
        {
            // At power-up and ESC @ (p.C-199: the default settings): the table of switch 1-3
            // (p.F-99), the country of switches 1-6 to 1-8, draft (p.C-94), Roman (p.C-96), no
            // extra space (p.C-109).
            _graphicTable = _fx850Switches.GraphicCharacterTable;
            _country = (int)_fx850Switches.Country;
            _nlq = false;
            _sansSerif = false;
            _extraSpace120 = 0;
        }

        /// <inheritdoc/>
        protected override bool IsDelete(int code)
        {
            // DEL is code 127 (p.C-203). Code 255 is a printable space in the graphic table
            // (p.A-2, p.A-27); the italic table shows nothing there (p.A-2).
            if (code == 0xFF)
            {
                if (!_graphicTable)
                {
                    throw NotModeled("code 255 with the italic character table (p.A-2 shows no character there and p.C-203 gives DEL as 127 only)");
                }
                return false;
            }
            return code == 0x7F;
        }

        /// <inheritdoc/>
        protected override bool PrintsControlCode(int code)
        {
            // ESC 6 and ESC I have no effect with the italic table: no characters are defined
            // for these codes there (p.C-152, p.C-155).
            if (!_graphicTable)
            {
                return false;
            }
            if (code >= 0x80)
            {
                // ESC 6 prints 128-159 (p.C-152); ESC I 1 prints them too (p.C-155).
                return PrintHighCodes || PrintLowCodes;
            }
            // ESC I 1: the codes 0-6, 16, 17, 21-23, 25, 26 and 28-31 (p.C-155).
            if (!PrintLowCodes) return false;
            if (code <= 6) return true;
            if (code == 16 || code == 17) return true;
            if (code >= 21 && code <= 23) return true;
            if (code == 25 || code == 26) return true;
            return code >= 28;
        }

        /// <inheritdoc/>
        protected override void LookUpCharacter(int code, bool controlCode, out int location, out char character, out bool italic)
        {
            if (ProportionalOn)
            {
                throw NotModeled("text in Proportional Mode (the 9-pin character widths, p.A-26 to A-29, are not built in yet)");
            }
            if (_nlq && CompressedOn)
            {
                throw NotModeled("NLQ with Compressed (p.C-94 and p.C-135 do not say whether NLQ prints condensed)");
            }
            if (_nlq && ScriptOn)
            {
                throw NotModeled("NLQ with Super- or Subscript (p.C-94 and p.C-130 do not say how the NLQ characters shrink)");
            }
            if (RamCharactersOn && code >= 0x80)
            {
                throw NotModeled("user-defined (RAM) characters 128-255 (ESC : copies them from the italic table, p.C-90, but the manual does not say which table they print with)");
            }
            if (RamCharactersOn && _nlq)
            {
                throw NotModeled("user-defined characters in NLQ (p.C-86: the FX printers enhance them, without saying how)");
            }

            // The location is the code itself: the user-defined character RAM is addressed by
            // code (p.C-86).
            location = code;
            if (_graphicTable && code >= 0x80)
            {
                character = GraphicUpperHalf[code - 0x80];
                // ESC 4 prints italic with any table (p.C-115).
                italic = ItalicOn;
                return;
            }
            if (code < 0x20)
            {
                // Only through ESC I 1, with the graphic table.
                if (code == 0)
                {
                    throw NotModeled("code 0 through ESC I 1 (p.C-155 makes it printable but p.A-2 shows no character for it)");
                }
                character = GraphicLowCodes[code];
                italic = ItalicOn;
                return;
            }

            // 32-126, or 160-254 of the italic table: the italic version of 32-126 (p.A-2).
            bool upperHalf = code >= 0x80;
            int roman = code & 0x7F;
            int index = InternationalIndex(roman);
            if (upperHalf && index >= 0 && _country != 0)
            {
                throw NotModeled("code " + code + " with international set " + _country + " (p.C-82 lists the codes 35-126 only, not their italic versions)");
            }
            if (roman == '0' && _fx850Switches.SlashedZero)
            {
                // Switch 1-2: the slashed zero (p.F-99).
                character = 'Ø';
            }
            else if (index >= 0)
            {
                character = s_internationalCharacters[_country][index];
            }
            else
            {
                character = (char)roman;
            }
            italic = upperHalf || ItalicOn;
        }

        /// <inheritdoc/>
        protected override double ExtraSpace(bool expanded)
        {
            // n/120 inch, doubled in double-width (p.C-109).
            double space = _extraSpace120 * PrinterPage.PointsPerInch / 120.0;
            return expanded ? space * 2 : space;
        }

        /// <inheritdoc/>
        protected override string FaceName()
        {
            if (!_nlq)
            {
                return string.Empty;
            }
            return _sansSerif ? "NLQ Sans Serif " : "NLQ Roman ";
        }

        /// <inheritdoc/>
        protected override void CheckColumnCommand(string command)
        {
            if (_extraSpace120 != 0)
            {
                throw NotModeled(command + " with ESC SP extra space set (p.C-109 lists the tab and margin commands as related but does not say whether a column includes the extra space)");
            }
        }

        /// <inheritdoc/>
        protected override void Control(byte code)
        {
            if (code == Dc3)
            {
                throw NotModeled("DC3 (p.C-207: it deselects the printer only while the interface's SLCT IN line is high, which the printer ports do not pass on)");
            }
            base.Control(code);
        }

        /// <inheritdoc/>
        protected override int ArgumentCount(byte command)
        {
            switch ((char)command)
            {
                case ' ':
                case '%':
                case 'a':
                case 'k':
                case 't':
                case 'w':
                case 'x':
                case (char)0x19:
                    return 1;
                case '$':
                case '\\':
                case '?':
                    return 2;
                case 'i':
                case 'j':
                    // Not on the FX-850 (p.T-34/T-35): handled as an unknown letter.
                    return 0;
                default:
                    return base.ArgumentCount(command);
            }
        }

        /// <inheritdoc/>
        protected override void ExecuteSimple(byte command)
        {
            switch ((char)command)
            {
                case (char)0x0E:
                case (char)0x0F:
                case '#':
                case '=':
                case '>':
                case '0':
                case '1':
                case '2':
                case '4':
                case '5':
                case '6':
                case '7':
                case '8':
                case '9':
                case '<':
                case '@':
                case 'E':
                case 'F':
                case 'G':
                case 'H':
                case 'M':
                case 'O':
                case 'P':
                case 'T':
                    // The commands without arguments both printers have (p.T-22 to T-35).
                    base.ExecuteSimple(command);
                    return;
                default:
                    throw NotModeled("ESC 0x" + command.ToString("X2") + ", which the FX-850 column of the 9-pin Command Table (p.T-22 to T-35) does not have");
            }
        }

        /// <inheritdoc/>
        protected override void ExecuteWithArguments(byte command)
        {
            byte n = Argument(0);
            switch ((char)command)
            {
                case ' ':
                    // ESC SP n: n/120 inch more after every character, 0-127 (p.C-109).
                    if (n > 127) throw NotModeled("ESC SP " + n + " (the range is 0-127, p.C-109)");
                    _extraSpace120 = n;
                    return;
                case '$':
                    SetAbsolutePosition(n + 256 * Argument(1), Argument(1));
                    return;
                case '\\':
                    SetRelativePosition(n + 256 * Argument(1), Argument(1));
                    return;
                case '%':
                    // ESC % n: ROM (0, 48) or RAM (1, 49) characters (p.C-92).
                    UseRamCharacters(OnOff(n, "ESC % (p.C-92)"), "ESC %");
                    return;
                case '&':
                    if (_nlq)
                    {
                        throw NotModeled("ESC & in NLQ (its NLQ format, p.C-86, defines only the codes 58-63 with another attribute byte)");
                    }
                    // The draft format, ESC & NUL n m [a d1 ... d11], is the FX-80's (p.C-86).
                    base.ExecuteWithArguments(command);
                    return;
                case ':':
                    // ESC : NUL n m: copy the Roman (0) or Sans Serif (1) characters, m = 0 (p.C-90).
                    if (n != 0 || Argument(2) != 0 || Argument(1) > 1) throw NotModeled("ESC : " + n + " " + Argument(1) + " " + Argument(2) + " (the format is ESC : NUL n m, n 0 or 1, m 0, p.C-90)");
                    if (Argument(1) == 1) throw NotModeled("ESC : with the Sans Serif characters (p.C-90 copies them, but the draft face has no Sans Serif to print them with)");
                    base.ExecuteWithArguments(command);
                    return;
                case '!':
                    // As the FX-80, plus Proportional (2), Italic (64) and Underline (128) (p.C-120).
                    MasterSelect(n);
                    ProportionalOn = (n & 2) != 0;
                    ItalicOn = (n & 64) != 0;
                    UnderlineOn = (n & 128) != 0;
                    return;
                case '*':
                    // nH is 0-31 (p.C-179).
                    if (Argument(2) > 31) throw NotModeled("ESC * with nH " + Argument(2) + " (the range is 0-31, p.C-179)");
                    base.ExecuteWithArguments(command);
                    return;
                case '?':
                    ReassignGraphics(n, Argument(1));
                    return;
                case 'I':
                    // n = 0 or 1 only (p.C-155).
                    if (n > 1) throw NotModeled("ESC I " + n + " (the range is 0 and 1, p.C-155)");
                    base.ExecuteWithArguments(command);
                    return;
                case 'R':
                    // ESC R n, 0-12 (p.C-82).
                    if (n > HighestCountry) throw NotModeled("ESC R " + n + " (the sets are 0-12, p.C-82)");
                    _country = n;
                    return;
                case 'a':
                    // ESC a n: 0 flush left, the default; 1-3 centre, right and full (p.C-72).
                    if (n == 0 || n == (byte)'0') return;
                    throw NotModeled("ESC a " + n + " (justification, p.C-72, needs the whole line before it prints)");
                case 'k':
                    // ESC k n: Roman (0) or Sans Serif (1) for NLQ; ignored while the user-defined
                    // characters are selected (p.C-96).
                    if (n > 1) throw NotModeled("ESC k " + n + " (the typefaces are 0 and 1, p.C-96)");
                    if (!RamCharactersOn)
                    {
                        _sansSerif = n == 1;
                    }
                    return;
                case 't':
                    // ESC t n: the italic (0, 48) or graphic (1, 49) character table (p.C-79).
                    _graphicTable = OnOff(n, "ESC t (p.C-79)");
                    return;
                case 'w':
                    if (OnOff(n, "ESC w (p.C-149)"))
                    {
                        throw NotModeled("ESC w 1 (double height, p.C-149: measured from the baseline, not on the first line of a page; the dot rows are not given)");
                    }
                    return;
                case 'x':
                    // ESC x n: draft (0, 48) or NLQ (1, 49) (p.C-94).
                    _nlq = OnOff(n, "ESC x (p.C-94)");
                    return;
                case (char)0x19:
                    // ESC EM n: "0" leaves cut-sheet feeder mode, which continuous paper is
                    // already in (p.C-158).
                    if (n == ExitCutSheet) return;
                    throw NotModeled("ESC EM " + n + " (single sheets and bins, p.C-158)");
                default:
                    base.ExecuteWithArguments(command);
                    return;
            }
        }

        // ── Private methods ──

        // The settings the shared FX-80 code reads, from the FX-850 switches (p.F-99). The
        // FX-850 has no switch for Compressed or Emphasized at power-up, and its RAM holds the
        // user-defined characters (no switch gives it to the input buffer, which is a separate
        // 8KB, p.F-99).
        private static EpsonFx80Switches SharedSettings(EpsonFx850Switches switches)
        {
            if (switches == null) throw new ArgumentNullException(nameof(switches));
            if (switches.UserDefinedCharacters)
            {
                throw new NotSupportedException("Epson FX-850: switch 1-1 ON (\"user-defined characters\", p.F-99) is not modeled yet: the manual does not say what it does at power-up.");
            }
            if (switches.IbmMode)
            {
                throw new NotSupportedException("Epson FX-850: switch 1-4 ON (IBM mode, p.F-99) is not modeled yet.");
            }
            if (switches.CutSheetFeeder)
            {
                throw new NotSupportedException("Epson FX-850: switch 2-2 ON (cut-sheet feeder mode, p.F-99) is not modeled yet.");
            }
            if (switches.Country == EpsonFx80Country.Japan)
            {
                throw new NotSupportedException("Epson FX-850: Japan has no switch setting (p.F-99 lists eight countries); use ESC R 8.");
            }
            EpsonFx80Switches shared = new EpsonFx80Switches();
            shared.Country = switches.Country;
            shared.SlashedZero = switches.SlashedZero;
            shared.SkipOverPerforation = switches.SkipOverPerforation;
            shared.AutoLineFeed = switches.AutoLineFeed;
            shared.CompressedDefault = false;
            shared.EmphasizedDefault = false;
            shared.CommunicationsBuffer = false;
            return shared;
        }

        // The index of a code in the international table, or -1.
        private static int InternationalIndex(int code)
        {
            for (int i = 0; i < s_internationalCodes.Length; i++)
            {
                if (s_internationalCodes[i] == code)
                {
                    return i;
                }
            }
            return -1;
        }

        // ESC $ nL nH: the head to (nH * 256 + nL) / 60 inch from the left margin, nH 0-127; a
        // position right of the right margin is ignored (p.C-32).
        private void SetAbsolutePosition(int n, int high)
        {
            if (high > 127) throw NotModeled("ESC $ with nH " + high + " (the range is 0-127, p.C-32)");
            double x = LeftMarginX + n * PrinterPage.PointsPerInch / 60.0;
            if (x > RightMarginX + 1e-6)
            {
                return;
            }
            MoveHead(x);
        }

        // ESC \ nL nH: the head (nH * 256 + nL) / 120 inch to the right; a move outside the
        // printable area, the 8-inch line (p.F-99), is ignored (p.C-35). The parameter range
        // stops at nH 127, so it has no leftward moves.
        private void SetRelativePosition(int n, int high)
        {
            if (high > 127) throw NotModeled("ESC \\ with nH " + high + " (a move to the left: the range on p.C-35 is nH 0-127 and its formula for negative moves does not fit it)");
            double x = HeadX + n * PrinterPage.PointsPerInch / 120.0;
            if (x > LineLength + 1e-6)
            {
                return;
            }
            MoveHead(x);
        }

        // ESC ? n m: ESC K (75), L (76), Y (89) or Z (90) prints in ESC * density m (p.C-182);
        // the FX-850 takes m 0-6 (p.T-30/T-31: no 7).
        private void ReassignGraphics(int n, int m)
        {
            int index;
            switch (n)
            {
                case 75:
                    index = 0;
                    break;
                case 76:
                    index = 1;
                    break;
                case 89:
                    index = 2;
                    break;
                case 90:
                    index = 3;
                    break;
                default:
                    throw NotModeled("ESC ? " + n + " (the commands are K, L, Y and Z, p.C-182)");
            }
            if (m > 6) throw NotModeled("ESC ? with density " + m + " (the FX-850 column of p.T-30 has 0-6)");
            AssignShorthandGraphics(index, m);
        }
    }
}
