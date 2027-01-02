//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;

namespace RetroCore.Chips.Motorola.Video.MC6847
{
    /// <summary>
    /// What an <see cref="MC6847VDG"/> holds and draws: the levels on its mode pins, the eight colours, the
    /// address its display bytes come from, and the 256 by 192 dots of the picture, drawn one line at a time.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Sources. "MC6847" below is Motorola, "MC6847/MC6847Y MOS Video Display Generator", 1984. "MC6847T1" is
    /// Motorola, "MC6847T1 MOS Video Display Generator", ADI-1048, 1985. "MC6883" is Motorola,
    /// "SN74LS783/MC6883 Synchronous Address Multiplexer", Advance Information, whose own page numbers (1 to
    /// 25, bottom right) are used.
    /// </para>
    /// <para>
    /// The modes (MC6847, table 1 on page 14 and table 3 on page 19). With A/G low each display byte is a cell
    /// of 8 dots by 12 lines, 32 cells on a line: a character, or a block of semigraphics 4 or 6. With A/G high
    /// GM2 to GM0 pick one of eight graphics modes: 000 CG1, 001 RG1, 010 CG2, 011 RG2, 100 CG3, 101 RG3,
    /// 110 CG6, 111 RG6. A CG mode has two bits for an element and four colours, an RG mode one bit and one
    /// colour on black.
    /// </para>
    /// <para>
    /// The board. On the Dragons and the Color Computers the chip gives only DA0 to the MC6883, and the MC6883
    /// counts the address of each display byte (MC6883, page 8). This class therefore counts that address the
    /// way the MC6883 does, see <see cref="CountByte"/>: how many lines show the same bytes is the work of that
    /// counter, not of the GM pins. The same boards join A/S to bit 7 and INV to bit 6 of the display byte
    /// (MC6847, figure 20 on page 20: "MD7 = AS = D7", and the inverted characters are codes 40 to 7F), and
    /// the INT/EXT pin of an MC6847 to GM0 (<see cref="VdgPart"/>).
    /// </para>
    /// <para>
    /// The chip has no picture memory: the array of dots is how this program hands a picture to its window. The
    /// border is not in it, see <see cref="BorderColor"/>.
    /// </para>
    /// </remarks>
    internal sealed class State
    {
        /// <summary>
        /// The picture: 256 by 192 dots as 0xAARRGGBB, the top line first.
        /// </summary>
        public readonly uint[] rgba8_buffer = new uint[Width * Height];

        // The eight colours at the strength in use, as 0xAARRGGBB, in the order of the constants below.
        private readonly uint[] _colours = new uint[ColourCount];

        private VdgPart _part;
        private int _pins;                  // as UpdateFromPia hands them over, see the Pin constants
        private int _samMode;               // V2 to V0 of the MC6883
        private int _samOffset;             // F6 to F0 of the MC6883
        private int _address;               // B15 to B0 of the MC6883's display address counter
        private int _countX;                // how far the divide-by-X of that counter has come
        private int _countY;                // and its divide-by-Y
        private double _strength = 1.0;     // the strength the colours in _colours were worked out with
        private double _strengthAsked = 1.0;

        // MC6847, page 14: the display window is 256 half periods of the clock wide and 192 lines high.
        private const int Width = 256;
        private const int Height = 192;

        // The five pins a board sets, in the order MC6847VDG.UpdateFromPia documents.
        private const int PinCss = 0x01;
        private const int PinGm0 = 0x02;
        private const int PinGm1 = 0x04;
        private const int PinGm2 = 0x08;
        private const int PinGraphics = 0x10;   // A/G

        // The colours in the order of the three colour bits of semigraphics 4 (MC6847, figure 21 on page 21).
        // The first four are the colour set with CSS low, the last four the set with CSS high (figure 22 (c)
        // on page 21).
        private const int Green = 0;
        private const int Buff = 4;
        private const int Orange = 7;
        private const int ColourCount = 8;
        private const int ColoursInSet = 4;

        // Black is the black level of the Y pin with no colour signal: no light at any strength.
        private const uint Black = 0xFF000000;
        private const uint Opaque = 0xFF000000;

        // CHOICE: the dots before the first picture is drawn. The chip has no memory for a picture, so no data
        // sheet says what this is. It is a green that is none of the chip's colours, so that a dot that was
        // never drawn can be told from a drawn one. Pinned by
        // MC6847VDGTests.GetDisplayBuffer_ReturnsStableRgba8Surface.
        private const uint NeverDrawn = 0xFF08FF08;

        // CHOICE: the display address before the board has said one is 2 * 512 = 0400 hex, where the BASIC of
        // these machines keeps its text screen. This is not a fact of the chip (the address is the MC6883's),
        // it is what a chip without a board shows in the tests: all of MC6847CharacterTests and
        // MC6847VDGTests.OnReadMemory_FiresDuringRender_WithSamDirectedAddresses read from 0400.
        private const int OffsetWithoutBoard = 2;

        // The MC6883 puts F6 to F0 in B15 to B9 of its counter (MC6883, pages 8 and 15).
        private const int OffsetShift = 9;

        // The text screen: 32 characters on each of 16 rows (MC6847, table 3 on page 19).
        private const int CellsAcross = 32;
        private const int TextRows = 16;

        // The Y pin in millivolts, typical values (MC6847, "DC (static) characteristics", page 3). A lower
        // voltage is brighter.
        private const int YBlack = 720;
        private const int YWhiteLow = 650;
        private const int YWhiteMedium = 540;
        private const int YWhiteHigh = 420;

        // The two colour pins, phase A and phase B, in millivolts, typical values (same table): the low, the
        // middle (VR) and the high level, and the level of the burst on phase B.
        private const int ChromaLow = 1000;
        private const int ChromaMiddle = 1500;
        private const int ChromaHigh = 2000;
        private const int ChromaBurst = 1250;

        // One part is a 1 / ColourParts of the step from black to the brightest white. It is 300 (the millivolts
        // from black to white high) times 37 (the burst is 8 / 37 of black to white, see WorkOutColours) times
        // 59 (green is 0.59 of the brightness), so that every level below is a whole number of parts.
        private const long ColourParts = (YBlack - YWhiteHigh) * 37L * 59L;

        // The levels of the eight colours on the three pins (MC6847, figure 10 on page 9; MC6847T1, figure 13
        // on page 10, draws the same Y levels). Green, yellow, blue, red, buff, cyan, magenta, orange.
        private static readonly int[] s_y =
        {
            YWhiteMedium, YWhiteHigh, YWhiteLow, YWhiteLow, YWhiteHigh, YWhiteMedium, YWhiteMedium, YWhiteMedium,
        };

        private static readonly int[] s_phaseA =
        {
            ChromaLow, ChromaMiddle, ChromaMiddle, ChromaHigh, ChromaMiddle, ChromaLow, ChromaHigh, ChromaHigh,
        };

        private static readonly int[] s_phaseB =
        {
            ChromaLow, ChromaLow, ChromaHigh, ChromaMiddle, ChromaMiddle, ChromaMiddle, ChromaHigh, ChromaLow,
        };

        // MC6883, figure 5 on page 9, by V2 to V0: the two division variables of the address counter, and the
        // bits of the counter that stay when HS is low (it clears B1 to B4, or B1 to B3, or nothing).
        private static readonly int[] s_divideX = { 1, 3, 1, 2, 1, 1, 1, 1 };
        private static readonly int[] s_divideY = { 12, 1, 3, 1, 2, 1, 1, 1 };
        private static readonly int[] s_keptAtLineSync = { 0xFFE1, 0xFFF1, 0xFFE1, 0xFFF1, 0xFFE1, 0xFFF1, 0xFFE1, 0xFFFF };

        /// <summary>
        /// Raised for each display byte the chip takes in. The listener puts the byte at
        /// <c>address</c> in <c>value</c>.
        /// </summary>
        public event VdgMemoryReadHandler? OnReadMemory;

        /// <summary>
        /// Makes the state of a chip with all mode pins low and the colours at full strength.
        /// </summary>
        public State()
        {
            WorkOutColours(_strength);
            Reset();
        }

        /// <summary>
        /// Which chip this is. A new value counts from the next line drawn.
        /// </summary>
        public VdgPart Part
        {
            get => _part;
            set => _part = value;
        }

        /// <summary>
        /// The colour of the border for the mode pins as they are now, as 0xAARRGGBB.
        /// </summary>
        /// <remarks>
        /// In a graphics mode the border is green with CSS low and buff with CSS high (MC6847, figure 22 (c) on
        /// page 21 and table 3 on page 19). In the text modes of the MC6847 it is black (table 3). In those of
        /// the MC6847T1 it is black too, but with GM2 high and GM1 low it is green with CSS low and orange with
        /// CSS high (MC6847T1, table 3 on page 16).
        /// </remarks>
        public uint BorderColor
        {
            get
            {
                bool css = (_pins & PinCss) != 0;
                if ((_pins & PinGraphics) != 0) return _colours[css ? Buff : Green];
                if (_part == VdgPart.MC6847T1 && (_pins & (PinGm2 | PinGm1)) == PinGm2) return _colours[css ? Orange : Green];
                return Black;
            }
        }

        /// <summary>
        /// How strong the colours are: the two colour signals are multiplied by this number, see
        /// <see cref="MC6847VDG.ColourStrength"/>.
        /// </summary>
        /// <remarks>
        /// The value read is the one last set. The colours change to it at the next <see cref="BeginFrame"/>, so
        /// that no picture is drawn with two strengths.
        /// </remarks>
        /// <exception cref="ArgumentOutOfRangeException">
        /// The value is below 0 or is not a number.
        /// </exception>
        public double ColourStrength
        {
            get => _strengthAsked;
            set
            {
                if (!(value >= 0.0) || double.IsPositiveInfinity(value))
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "The colour strength is a number, 0 or more.");
                }

                _strengthAsked = value;
            }
        }

        /// <summary>
        /// Takes over the levels of the five mode pins a board sets.
        /// </summary>
        /// <param name="pins">
        /// CSS in bit 0, GM0 to GM2 in bits 1 to 3 and A/G in bit 4.
        /// </param>
        public void vdg_set_mode_pia(byte pins)
        {
            _pins = pins & (PinCss | PinGm0 | PinGm1 | PinGm2 | PinGraphics);
        }

        /// <summary>
        /// Takes over the addressing mode of the MC6883, which says how the display address is counted.
        /// </summary>
        /// <param name="mode">
        /// V2 to V0 in the low three bits.
        /// </param>
        public void vdg_set_mode_sam(byte mode)
        {
            _samMode = mode & 0x07;
        }

        /// <summary>
        /// Takes over the display offset of the MC6883: the picture starts at this number times 512.
        /// </summary>
        /// <remarks>
        /// It reaches the address counter at the next <see cref="BeginFrame"/>; the MC6883 loads it while FS is
        /// low (MC6883, page 15).
        /// </remarks>
        /// <param name="offset">
        /// F6 to F0 in the low seven bits.
        /// </param>
        public void vdg_set_video_offset(byte offset)
        {
            _samOffset = offset & 0x7F;
        }

        /// <summary>
        /// Puts the chip in the state it has before a board has set anything: all mode pins low, and the
        /// picture not drawn.
        /// </summary>
        /// <remarks>
        /// The chip has no reset pin. This is what a machine calls when it is reset or switched on. The colour
        /// strength and <see cref="Part"/> stay: the first is the television's and the second is which chip is
        /// in the socket.
        /// </remarks>
        public void Reset()
        {
            _pins = 0;
            _samMode = 0;
            _samOffset = OffsetWithoutBoard;
            _address = OffsetWithoutBoard << OffsetShift;
            _countX = 0;
            _countY = 0;
            Array.Fill(rgba8_buffer, NeverDrawn);
        }

        /// <summary>
        /// Starts a picture: the display address goes to the top left corner, and a colour strength set since
        /// the last picture comes into use.
        /// </summary>
        /// <remarks>
        /// <para>
        /// MC6883, page 8: the vertical pre-load puts F6 to F0 in B15 to B9 and clears B8 to B1. Page 15: the
        /// address so made is that of the data in the upper left corner of the screen.
        /// </para>
        /// <para>
        /// UNKNOWN: the data sheet does not say what the pre-load does to the two dividers of the counter. They
        /// are cleared here, so that the first row of a picture is as high as every other one.
        /// MC6847CharacterTests (every character, on all 16 rows) depends on it.
        /// </para>
        /// </remarks>
        public void BeginFrame()
        {
            if (_strengthAsked != _strength)
            {
                _strength = _strengthAsked;
                WorkOutColours(_strength);
            }

            _address = _samOffset << OffsetShift;
            _countX = 0;
            _countY = 0;
        }

        /// <summary>
        /// Draws one line of the picture from the display bytes, with the mode pins as they are now, and counts
        /// the display address on as the chip and the MC6883 do on that line.
        /// </summary>
        /// <remarks>
        /// The lines are drawn from the top down, each once, after <see cref="BeginFrame"/>: the address counter
        /// is left where the line before ended.
        /// </remarks>
        /// <param name="line">
        /// The line, 0 to 191; 0 is the top one.
        /// </param>
        public void RenderScanline(int line)
        {
            Span<uint> dots = rgba8_buffer.AsSpan(line * Width, Width);
            VdgMemoryReadHandler? read = OnReadMemory;

            if ((_pins & PinGraphics) != 0)
            {
                DrawGraphicsLine(dots, read);
            }
            else
            {
                // The chip counts the 12 lines of a cell itself, from the top of the picture (MC6847, page 13:
                // the row preset comes after every 12 lines).
                DrawTextLine(dots, read, line % Font.Height);
            }

            // HS goes low at the end of the line and clears the low bits of the address (MC6883, figure 5).
            // UNKNOWN: whether a bit that is cleared this way while it is 1 counts the next stage on. Here it
            // does not. It only matters when the chip takes fewer bytes on a line than the addressing mode of
            // the MC6883 is made for; no test depends on it.
            _address &= s_keptAtLineSync[_samMode];
        }

        /// <summary>
        /// Reads the text screen, 16 rows of 32 characters, through <see cref="OnReadMemory"/>. Nothing in the
        /// chip changes.
        /// </summary>
        /// <remarks>
        /// The bytes are the 512 from the display offset on. A block of semigraphics and the arrow to the left
        /// read as '?', the arrow upwards as '^'; whether a character is inverse is not shown. On an MC6847T1
        /// with GM0 high the codes 00 to 1F are its small letters (MC6847T1, figure 20 on page 17).
        /// </remarks>
        /// <returns>
        /// The 16 rows, or an empty array when A/G is high.
        /// </returns>
        public string[] ReadTextScreen()
        {
            if ((_pins & PinGraphics) != 0) return Array.Empty<string>();

            bool smallLetters = _part == VdgPart.MC6847T1 && (_pins & PinGm0) != 0;
            VdgMemoryReadHandler? read = OnReadMemory;
            int address = _samOffset << OffsetShift;
            string[] rows = new string[TextRows];
            Span<char> row = stackalloc char[CellsAcross];
            for (int y = 0; y < TextRows; y++)
            {
                for (int x = 0; x < CellsAcross; x++)
                {
                    byte data = 0;
                    read?.Invoke((ushort)address, ref data);
                    address++;
                    row[x] = AsText(data, smallLetters);
                }

                rows[y] = new string(row);
            }

            return rows;
        }

        /// <summary>
        /// Gives the character a display byte of a text mode stands for.
        /// </summary>
        /// <param name="data">
        /// The display byte.
        /// </param>
        /// <param name="smallLetters">
        /// <see langword="true"/> for an MC6847T1 with GM0 high.
        /// </param>
        /// <returns>
        /// The character, '?' for what has none.
        /// </returns>
        private static char AsText(byte data, bool smallLetters)
        {
            if ((data & 0x80) != 0) return '?';

            int code = data & 0x3F;
            if (code >= 0x20) return (char)code;

            if (smallLetters && (data & 0x40) == 0)
            {
                // MC6847T1, figure 20 on page 17: an arrow upwards, a to z, then { | } ~ and a low line.
                if (code == 0x00) return '^';
                if (code == 0x1F) return '_';
                return (char)(0x60 + code);
            }

            // @, A to Z, [ \ ], then an arrow upwards and an arrow to the left: their dots are in Font.
            if (code == 0x1E) return '^';
            if (code == 0x1F) return '?';
            return (char)(0x40 + code);
        }

        /// <summary>
        /// Draws a line with A/G low: 32 cells, each a character or a block of semigraphics.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Bit 7 of the byte is the A/S pin. Low: a character. Bits 5 to 0 pick it and bit 6, the INV pin,
        /// turns the whole cell round: a dark character on a bright cell. The bright colour is green with CSS
        /// low and orange with CSS high, the dark one black (MC6847, table 3 on page 19 and figure 19 on page
        /// 20). Page 18 of the same data sheet says "dark green" and "dark orange" for the background where
        /// the table and the figure say black; the table is followed, and MC6847CharacterTests has black.
        /// </para>
        /// <para>
        /// High: semigraphics. With INT/EXT low it is semigraphics 4: bits 3 to 0 light the four elements and
        /// bits 6 to 4 pick one of the eight colours. With INT/EXT high it is semigraphics 6: bits 5 to 0 light
        /// the six elements, and CSS with bits 7 and 6 picks the colour (MC6847, figure 21 on page 21). An
        /// element that is not lit is black.
        /// </para>
        /// <para>
        /// MC6847T1: GM0 high shows the small letters for codes 00 to 1F, and bit 6 no longer turns those cells
        /// round; GM1 high turns every character cell round (MC6847T1, page 15 and figure 20 on page 17: with
        /// GM0 high the small letters and the codes 40 to 7F are the dark ones on a bright cell). Its INT/EXT
        /// pin is low (<see cref="VdgPart"/>), so it has semigraphics 4 only.
        /// </para>
        /// <para>
        /// CHOICE: an MC6847 with INT/EXT high and A/S low shows "external
        /// alphanumerics": the 8 dots of each line come from the data pins, where a board has a character
        /// generator of its own (MC6847, figure 17a on page 15 and table 3 on page 19). The Dragons and the
        /// Color Computers have no such generator, and the data sheet does not describe that board. The
        /// characters inside the chip are drawn here, because MC6847CharacterTests.Mc6847_EveryCharacter and
        /// Coco2VideoChipTests.Mc6847_HasNoSmallLetters state that GM0 changes no letter on these machines.
        /// The other reading of figure 17a is that the display byte itself comes out as 8 dots on all 12 lines.
        /// </para>
        /// </remarks>
        /// <param name="dots">
        /// The 256 dots of the line.
        /// </param>
        /// <param name="read">
        /// Who gives the display bytes, or <see langword="null"/>.
        /// </param>
        /// <param name="cellLine">
        /// The line in the cell, 0 to 11.
        /// </param>
        private void DrawTextLine(Span<uint> dots, VdgMemoryReadHandler? read, int cellLine)
        {
            bool t1 = _part == VdgPart.MC6847T1;
            bool css = (_pins & PinCss) != 0;
            bool gm0 = (_pins & PinGm0) != 0;
            bool semigraphics6 = !t1 && gm0;                        // INT/EXT is joined to GM0 on an MC6847
            bool smallLetters = t1 && gm0;
            bool allInverse = t1 && (_pins & PinGm1) != 0;
            byte[] characters = t1 ? Font.Mc6847T1 : Font.Mc6847;
            uint text = _colours[css ? Orange : Green];
            int set = css ? ColoursInSet : 0;

            for (int cell = 0; cell < CellsAcross; cell++)
            {
                int data = ReadByte(read);
                int lit;
                uint bright;
                if ((data & 0x80) != 0)
                {
                    if (semigraphics6)
                    {
                        lit = Font.Semigraphics6(data & 0x3F, cellLine);
                        bright = _colours[set + ((data >> 6) & 0x03)];
                    }
                    else
                    {
                        lit = Font.Semigraphics4(data & 0x0F, cellLine);
                        bright = _colours[(data >> 4) & 0x07];
                    }
                }
                else
                {
                    int character = data & 0x3F;
                    bool inverse = (data & 0x40) != 0;
                    if (smallLetters && data < 0x20)
                    {
                        character = data + 0x40;    // the small letters are the last 32 of Font.Mc6847T1
                        inverse = true;
                    }

                    lit = characters[(character * Font.Height) + cellLine];
                    if (inverse != allInverse) lit ^= 0xFF;
                    bright = text;
                }

                int x = cell * 8;
                for (int dot = 0; dot < 8; dot++)
                {
                    dots[x + dot] = (lit & 0x80) != 0 ? bright : Black;
                    lit <<= 1;
                }
            }
        }

        /// <summary>
        /// Draws a line with A/G high.
        /// </summary>
        /// <remarks>
        /// <para>
        /// How many bytes the chip takes on a line (MC6847, pages 12 and 20): 16 in CG1, RG1, RG2 and RG3, and
        /// 32 in CG2, CG3, CG6 and RG6. How wide an element is, in dots of the 256 (figure 22 (b) on page 21):
        /// 4 in CG1, 1 in RG6 and 2 in the others.
        /// </para>
        /// <para>
        /// The colours (figure 22 (c) on page 21). CG: the two bits of an element pick green, yellow, blue or
        /// red with CSS low and buff, cyan, magenta or orange with CSS high. RG: a bit that is 1 is green with
        /// CSS low and buff with CSS high, a bit that is 0 is black. The highest bits of a byte are the element
        /// on the left (table 3 on page 19).
        /// </para>
        /// <para>
        /// How many lines an element is high does not show here: the same bytes come again for as long as the
        /// MC6883 holds the address.
        /// </para>
        /// </remarks>
        /// <param name="dots">
        /// The 256 dots of the line.
        /// </param>
        /// <param name="read">
        /// Who gives the display bytes, or <see langword="null"/>.
        /// </param>
        private void DrawGraphicsLine(Span<uint> dots, VdgMemoryReadHandler? read)
        {
            int mode = (_pins >> 1) & 0x07;                         // GM2 to GM0
            int set = (_pins & PinCss) != 0 ? ColoursInSet : 0;
            bool twoBits = (mode & 1) == 0;                         // GM0 low: a CG mode
            bool shortLine = mode == 0 || mode == 1 || mode == 3 || mode == 5;
            int bytes = shortLine ? Width / 16 : Width / 8;
            int x = 0;

            if (twoBits)
            {
                int across = shortLine ? 4 : 2;
                for (int i = 0; i < bytes; i++)
                {
                    int data = ReadByte(read);
                    for (int element = 0; element < 4; element++)
                    {
                        uint colour = _colours[set + ((data >> 6) & 0x03)];
                        data <<= 2;
                        for (int dot = 0; dot < across; dot++) dots[x++] = colour;
                    }
                }
            }
            else
            {
                int across = shortLine ? 2 : 1;
                uint bright = _colours[set];
                for (int i = 0; i < bytes; i++)
                {
                    int data = ReadByte(read);
                    for (int element = 0; element < 8; element++)
                    {
                        uint colour = (data & 0x80) != 0 ? bright : Black;
                        data <<= 1;
                        for (int dot = 0; dot < across; dot++) dots[x++] = colour;
                    }
                }
            }
        }

        /// <summary>
        /// Takes in the display byte at the address counter and counts the address on.
        /// </summary>
        /// <param name="read">
        /// Who gives the display bytes, or <see langword="null"/>: the byte is then 0.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int ReadByte(VdgMemoryReadHandler? read)
        {
            byte data = 0;
            read?.Invoke((ushort)_address, ref data);
            CountByte();
            return data;
        }

        /// <summary>
        /// Counts the display address one byte on, as the address counter of the MC6883 does.
        /// </summary>
        /// <remarks>
        /// <para>
        /// MC6883, figure 4 on page 7 and figure 5 on page 9. B0 is the chip's DA0, and B1 to B3 count on in
        /// twos. The carry out of B3 goes through a divide-by-X to B4, and the carry out of B4 through a
        /// divide-by-Y to B5, from where the counter is binary again up to B15. X and Y come from V2 to V0.
        /// With V = 0, X is 1 and Y is 12: the 32 bytes of a text line come 12 times before B5 counts.
        /// </para>
        /// <para>
        /// UNKNOWN: what a divider does when V changes in the middle of a picture. Here it keeps its count and
        /// gives its carry as soon as the count reaches the new number. No test depends on it.
        /// </para>
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void CountByte()
        {
            if ((_address & 0x000F) != 0x000F)
            {
                _address++;
                return;
            }

            _address &= 0xFFF0;
            CarryFromB3();
        }

        /// <summary>
        /// Takes the carry out of B3 of the address counter through the two dividers, see
        /// <see cref="CountByte"/>.
        /// </summary>
        private void CarryFromB3()
        {
            if (++_countX < s_divideX[_samMode]) return;
            _countX = 0;

            if ((_address & 0x0010) == 0)
            {
                _address |= 0x0010;
                return;
            }

            _address &= 0xFFEF;
            if (++_countY < s_divideY[_samMode]) return;
            _countY = 0;

            _address = (_address + 0x0020) & 0xFFFF;
        }

        /// <summary>
        /// Works the eight colours out from the voltages on the chip's three video pins, as a colour television
        /// turns them into red, green and blue.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Brightness: the black level of the Y pin is no light and white high is full light. The chip's signal
        /// is (R-Y) on phase A and (B-Y) on phase B (MC6847, figure 17a on page 15), measured from the middle
        /// level.
        /// </para>
        /// <para>
        /// How much colour a millivolt is, a television takes from the burst. The levels of the American
        /// standard are those the README of this package and MC6847ColourTests give, with their source
        /// (47 CFR 73.682 and 73.699, figures 6 and 8): the burst is 125 parts to each side where black to
        /// white is 625 * 0.925 parts, which is 8 / 37; the signal carries (R-Y) / 1.14 and (B-Y) / 2.03; and
        /// Y = 0.30 R + 0.59 G + 0.11 B, which gives G-Y from the other two. The chip's burst is the middle
        /// level less the burst level of phase B.
        /// </para>
        /// <para>
        /// All levels are whole numbers of <see cref="ColourParts"/>, so that a level exactly between two of
        /// the 256 steps is not moved by a rounding error; only the strength is a fraction.
        /// </para>
        /// </remarks>
        /// <param name="strength">
        /// What the two colour signals are multiplied by, 0 or more.
        /// </param>
        private void WorkOutColours(double strength)
        {
            // A millivolt of R-Y in parts: 1.14 * (8 / 37) / burst millivolts * ColourParts. The 37 goes out
            // against the one in ColourParts; the levels are multiples of 500 millivolts, so the division by
            // 100 * the burst leaves no rest.
            const long WithoutBurst = ColourParts / 37L * 8L;
            const long PerBurst = 100L * (ChromaMiddle - ChromaBurst);

            for (int colour = 0; colour < ColourCount; colour++)
            {
                long brightness = (YBlack - s_y[colour]) * (ColourParts / (YBlack - YWhiteHigh));
                long red = (s_phaseA[colour] - ChromaMiddle) * 114L * WithoutBurst / PerBurst;
                long blue = (s_phaseB[colour] - ChromaMiddle) * 203L * WithoutBurst / PerBurst;
                long green = -((30L * red) + (11L * blue)) / 59L;

                _colours[colour] = Opaque
                    | (Step(brightness + (strength * red)) << 16)
                    | (Step(brightness + (strength * green)) << 8)
                    | Step(brightness + (strength * blue));
            }
        }

        /// <summary>
        /// Turns a level into one of 256 steps, as a picture tube that gives no light below black and no more
        /// above full drive.
        /// </summary>
        /// <param name="parts">
        /// The level in <see cref="ColourParts"/>.
        /// </param>
        /// <returns>
        /// 0 to 255; a level exactly between two steps goes to the upper one.
        /// </returns>
        private static uint Step(double parts)
        {
            if (parts < 0.0) return 0;
            if (parts > ColourParts) return 255;
            return (uint)Math.Floor(((parts * 510.0) + ColourParts) / (2.0 * ColourParts));
        }
    }
}
