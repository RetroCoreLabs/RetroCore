//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using RetroCore.Abstractions.Input;
using RetroCore.Chips.Terminal.Decoder;
using RetroCore.Chips.Terminal.FontBitmaps;

namespace RetroCore.Chips.Terminal.Terminals
{

    // Reference
    //		CRT Typography:		https://blog.adafruit.com/2019/03/29/raster-crt-typography-the-glyphs-drawn-by-dec-vt100-and-vt220-terminals-typeography-dec-vintagecomputing-fonts/
    //		DEC:				http://bitsavers.org/pdf/dec/terminal/
    //      ND-VDU:				https://github.com/sebras/norsk-data-vdu-301-s

    /// <summary>Which built-in terminal emulation a machine is using (informational).</summary>
    internal enum TerminalType
    {
        /// <summary>Machine uses its own graphics chip, not a software terminal.</summary>
        NONE,
        /// <summary>Plain ANSI console.</summary>
        ANSI,
        /// <summary>DEC VT100.</summary>
        VT100,
        /// <summary>DEC VT220.</summary>
        VT220,
        /// <summary>Tandberg TDV-2200.</summary>
        TDV2200,
        /// <summary>Tandberg TDV-1200.</summary>
        TDV1200
    }

    /// <summary>Canned foreground / background colour pairs for the terminal.</summary>
    public enum ColorStyle
    {
        /// <summary>Dark-sea-green foreground on black — classic green CRT.</summary>
        GreenOnBlack,
        /// <summary>Black on dark-sea-green (inverted).</summary>
        GreenOnBlackReverse,
        /// <summary>Vivid green on black.</summary>
        GreenOnBlack2,
        /// <summary>Black on vivid green (inverted).</summary>
        GreenOnBlack2Reverse,
        /// <summary>Cool amber-on-black look.</summary>
        BlueOnBlack,
        /// <summary>Inverted amber.</summary>
        BlueOnBlackReverse,
        /// <summary>Cyan-orange (VT320 family).</summary>
        OrangeOnBlack,
        /// <summary>Inverted orange.</summary>
        OrangeOnBlackReverse,
        /// <summary>White-on-black (Tandberg-style).</summary>
        WhiteOnBlack,
        /// <summary>Black-on-white (inverted Tandberg).</summary>
        WhiteOnBlackReverse
    }

    /// <summary>Per-cell character attribute bits.</summary>
    internal enum ConsoleAttribute
    {
        /// <summary>Reset all attribute bits.</summary>
        CLEAR,
        /// <summary>Bright / bold.</summary>
        Bright,
        /// <summary>Dim / faint.</summary>
        Dim,
        /// <summary>Underline.</summary>
        Underscore,
        /// <summary>Blinking.</summary>
        Blink,
        /// <summary>Reverse video.</summary>
        Reverse,
        /// <summary>Hidden / concealed.</summary>
        Hidden,
        /// <summary>Double-width glyph.</summary>
        DoubleWidth
    }


    /// <summary>
    /// Software terminal — character grid + cursor + ANSI CSI parser. Concrete
    /// terminals (e.g. <see cref="TerminalAnsi"/>) override the
    /// CSI / SGR / control-character dispatchers; this base owns the grid,
    /// rasterisation, and key-mapping plumbing.
    /// </summary>
    public abstract class TerminalBase
    {
        /// <summary>Named delegate for <see cref="OnSerialDataOutput"/> — one byte typed by the user.</summary>
        public delegate void SerialDataOutput(char out_char);

        /// <summary>Raised when the terminal needs to send a byte back to the host (typed key, paste, DSR response).</summary>
        public event SerialDataOutput? OnSerialDataOutput;

        internal int consoleHeight;
        private char backspaceChar;
        internal int consoleWidth;
        internal int consoleX;
        internal int consoleY;
        internal int consoleAttribute; // current console attribute (blink, reverse,++)

        internal int backgroundColor;
        internal int foregroundColor;

        internal bool _echoOn = false; // echo keyboard characters
        TerminalFont font = null!;

        // ------------------------------------------------------------------
        // SCROLLBACK RING
        //
        // The five cell planes below are NOT plain screen-sized arrays. Their
        // second dimension is _totalRows = consoleHeight + ScrollbackLines, and
        // they are used as a RING of rows: the physical row holding logical
        // screen row 0 is _topRow, and logical row y lives at PhysRow(y).
        //
        // This is what gives us scrollback at all — the old implementation
        // memmoved every plane up one row on each newline and the top line was
        // simply destroyed. Now ScrollBufferUp() only bumps _topRow and clears
        // the row that rotated in at the bottom, so the scrolled-off line stays
        // resident in the ring (until it is overwritten ScrollbackLines later)
        // AND the per-newline cost drops from O(rows*cols*5) to O(cols*5).
        //
        // IMPORTANT for anyone touching this file: any y that came from the ANSI
        // layer, the cursor, or a caller is a LOGICAL screen row and MUST be
        // mapped through PhysRow(y) before indexing a plane. Never index a plane
        // with a raw logical y.
        // ------------------------------------------------------------------

        /// <summary>
        /// Buffer keeping all the characters to be displayed.
        /// Indexed <c>[x, PhysRow(y)]</c> — see the scrollback-ring note above.
        /// </summary>
        internal byte[,] consoleBuffer = new byte[0, 0];



        /// <summary>
        /// Buffer keeping track of the foreground.
        /// Indexed <c>[x, PhysRow(y)]</c>.
        /// </summary>
        internal uint[,] consoleForegroundColour = new uint[0, 0];

        /// <summary>
        /// Buffer keeping track of the background colours.
        /// Indexed <c>[x, PhysRow(y)]</c>.
        /// </summary>
        internal uint[,] consoleBackgroundColour = new uint[0, 0];



        /// <summary>
        /// SGR parametres
        /// https://en.wikipedia.org/wiki/ANSI_escape_code
        /// Indexed <c>[x, PhysRow(y)]</c>.
        /// </summary>
        internal int[,] consoleAttributes = new int[0, 0];

        /// <summary>Per-cell glyph bank (G0/G1). Indexed <c>[x, PhysRow(y)]</c>.</summary>
        internal int[,] consoleFont = new int[0, 0];

        /// <summary>Default number of scrolled-off lines retained for scrollback.</summary>
        public const int DefaultScrollbackLines = 500;

        /// <summary>
        /// How many scrolled-off lines are retained above the live screen.
        /// Must be set BEFORE <see cref="InitiateTerminal"/> — it decides the ring size.
        /// </summary>
        public int ScrollbackLines { get; set; } = DefaultScrollbackLines;

        /// <summary>Total rows in the ring: <c>consoleHeight + ScrollbackLines</c>.</summary>
        private int _totalRows;

        /// <summary>Physical ring row currently holding logical screen row 0.</summary>
        private int _topRow;

        /// <summary>
        /// How many scrolled-off lines are actually populated (0.._scrollbackLines).
        /// Bounds how far <see cref="ScrollViewUp"/> may go — we must never scroll
        /// into ring rows that were never written, or the user sees stale garbage.
        /// </summary>
        private int _historyCount;

        /// <summary>
        /// Current view offset in lines above the live screen. 0 = live (bottom).
        /// Only affects rendering — the ANSI layer and the cursor always operate
        /// on the live screen regardless of where the user has scrolled to.
        /// </summary>
        private int _scrollOffset;

        /// <summary>Number of scrolled-off lines currently available to scroll back through.</summary>
        public int ScrollbackAvailable => _historyCount;

        /// <summary>Current scrollback view offset in lines. 0 = live view (pinned to the bottom).</summary>
        public int ScrollbackOffset => _scrollOffset;

        /// <summary>True when the view is pinned to the live bottom of the buffer.</summary>
        public bool IsScrolledToLive => _scrollOffset == 0;

        /// <summary>
        /// Map a logical screen row (0..consoleHeight-1) to its physical row in the ring.
        /// </summary>
        /// <param name="y">Logical screen row.</param>
        /// <returns>Physical ring row index.</returns>
        private int PhysRow(int y)
        {
            // _topRow is always < _totalRows and y < consoleHeight <= _totalRows,
            // so a single conditional subtract is enough — no modulo needed.
            int r = _topRow + y;
            if (r >= _totalRows) r -= _totalRows;
            return r;
        }

        /// <summary>
        /// Map a row of the *rendered view* to its physical row, honouring the
        /// current scrollback offset. Identical to <see cref="PhysRow"/> when live.
        /// </summary>
        /// <param name="y">Row within the rendered view (0..consoleHeight-1).</param>
        /// <returns>Physical ring row index.</returns>
        private int PhysViewRow(int y)
        {
            int r = _topRow - _scrollOffset + y;
            if (r < 0) r += _totalRows;
            if (r >= _totalRows) r -= _totalRows;
            return r;
        }

        /// <summary>
        /// Scroll the view up (back into history) by <paramref name="lines"/>.
        /// Clamped to the number of lines actually retained.
        /// </summary>
        /// <param name="lines">Lines to move back; values &lt;= 0 default to 1.</param>
        public void ScrollViewUp(int lines = 1)
        {
            if (lines <= 0) lines = 1;
            _scrollOffset += lines;
            if (_scrollOffset > _historyCount) _scrollOffset = _historyCount;
        }

        /// <summary>
        /// Scroll the view down (towards live) by <paramref name="lines"/>.
        /// </summary>
        /// <param name="lines">Lines to move forward; values &lt;= 0 default to 1.</param>
        public void ScrollViewDown(int lines = 1)
        {
            if (lines <= 0) lines = 1;
            _scrollOffset -= lines;
            if (_scrollOffset < 0) _scrollOffset = 0;
        }

        /// <summary>Scroll the view by a whole page (consoleHeight lines minus one line of overlap).</summary>
        public void ScrollViewPageUp() => ScrollViewUp(consoleHeight > 1 ? consoleHeight - 1 : 1);

        /// <summary>Scroll the view forward by a whole page (consoleHeight lines minus one line of overlap).</summary>
        public void ScrollViewPageDown() => ScrollViewDown(consoleHeight > 1 ? consoleHeight - 1 : 1);

        /// <summary>Pin the view back to the live bottom of the buffer.</summary>
        public void ScrollViewToLive() => _scrollOffset = 0;

        /// <summary>
        /// Read one row of the CURRENTLY RENDERED VIEW as text, with trailing
        /// blanks trimmed. NUL cells become spaces. Intended for tests and for
        /// text dumps of the terminal — not used by the rasteriser.
        /// </summary>
        /// <param name="y">Row within the rendered view (0..consoleHeight-1).</param>
        /// <returns>The row's text, or an empty string when <paramref name="y"/> is out of range.</returns>
        public string GetViewLine(int y)
        {
            if (y < 0 || y >= consoleHeight) return string.Empty;

            int py = PhysViewRow(y);

            // Find the last non-blank cell so we don't return 80 chars of padding.
            int end = -1;
            for (int x = consoleWidth - 1; x >= 0; x--)
            {
                byte b = consoleBuffer[x, py];
                if (b != 0 && b != (byte)' ') { end = x; break; }
            }
            if (end < 0) return string.Empty;

            char[] chars = new char[end + 1];
            for (int x = 0; x <= end; x++)
            {
                byte b = consoleBuffer[x, py];
                chars[x] = b == 0 ? ' ' : (char)b;
            }
            return new string(chars);
        }

        /// <summary>Rendered pixel height of the framebuffer (consoleHeight × FontHeight).</summary>
        public int ScreenHeight { get; set; }

        /// <summary>Rendered pixel width of the framebuffer (consoleWidth × FontWidth).</summary>
        public int ScreenWidth { get; set; }

        /// <summary>1-based top scrolling-region margin. Default 1.</summary>
        internal int TopMargin { get; private set; }

        /// <summary>1-based bottom scrolling-region margin. Default = consoleHeight - 1.</summary>
        internal int BottomMargin { get; private set; }



        // Hard-coded ARGB constants — replaces legacy System.Drawing.Color references.
        // Format is 0xAARRGGBB, alpha forced to 0xFF.
        private const int ArgbBlack = unchecked((int)0xFF000000);
        private const int ArgbWhite = unchecked((int)0xFFFFFFFF);
        private const int ArgbDarkSeaGreen = unchecked((int)0xFF8FBC8F);
        private const int ArgbVividGreen = unchecked((int)0xFF41FF00);
        private const int ArgbAmber = unchecked((int)0xFFD3A40A);
        private const int ArgbCyan = unchecked((int)0xFF0AA4D3);

        private ColorStyle GetNextColor(ColorStyle currentColor)
        {
            // Cycle through ColorStyle values in declaration order.
            Array colors = Enum.GetValues(typeof(ColorStyle));
            int currentIndex = Array.IndexOf(colors, currentColor);
            int nextIndex = (currentIndex + 1) % colors.Length;
            return (ColorStyle)colors.GetValue(nextIndex)!;
        }

        ColorStyle currentColorStyle = ColorStyle.GreenOnBlack;

        /// <summary>Switch the active foreground / background pair to one of the canned <see cref="ColorStyle"/> presets.</summary>
        public void SetColor(ColorStyle colorStyle)
        {
            currentColorStyle = colorStyle;
            switch (colorStyle)
            {
                case ColorStyle.GreenOnBlack:
                    backgroundColor = ArgbBlack;
                    foregroundColor = ArgbDarkSeaGreen;
                    break;
                case ColorStyle.GreenOnBlackReverse:
                    backgroundColor = ArgbDarkSeaGreen;
                    foregroundColor = ArgbBlack;
                    break;


                case ColorStyle.GreenOnBlack2:
                    backgroundColor = ArgbBlack;
                    foregroundColor = ArgbVividGreen;
                    break;

                case ColorStyle.GreenOnBlack2Reverse:
                    backgroundColor = ArgbVividGreen;
                    foregroundColor = ArgbBlack;
                    break;

                case ColorStyle.BlueOnBlack:
                    backgroundColor = ArgbBlack;
                    foregroundColor = ArgbAmber;
                    break;

                case ColorStyle.BlueOnBlackReverse:
                    backgroundColor = ArgbAmber;
                    foregroundColor = ArgbBlack;
                    break;

                case ColorStyle.OrangeOnBlack:
                    backgroundColor = ArgbBlack;
                    foregroundColor = ArgbCyan;
                    break;

                case ColorStyle.OrangeOnBlackReverse:
                    backgroundColor = ArgbCyan;
                    foregroundColor = ArgbBlack;
                    break;

                case ColorStyle.WhiteOnBlack:
                    backgroundColor = ArgbWhite;
                    foregroundColor = ArgbBlack;
                    break;

                case ColorStyle.WhiteOnBlackReverse:
                    backgroundColor = ArgbBlack;
                    foregroundColor = ArgbWhite;
                    break;
                default:
                    break;
            }
        }


        /// <summary>
        /// Set an arbitrary foreground / background pair, outside the canned
        /// <see cref="ColorStyle"/> presets.
        /// </summary>
        /// <param name="foregroundArgb">Text colour, packed 0xAARRGGBB.</param>
        /// <param name="backgroundArgb">Screen colour, packed 0xAARRGGBB.</param>
        /// <remarks>
        /// <para>Added for the host's "Custom" terminal colour setting. The presets model real
        /// phosphors and stay the right default; this exists so a user who wants a specific pair
        /// can have one without a new enum member per taste.</para>
        /// <para>Both values are forced fully opaque. A terminal screen is the bottom layer — a
        /// translucent background would composite against whatever the host happens to clear to,
        /// which is not something a caller can reason about.</para>
        /// </remarks>
        public void SetCustomColor(int foregroundArgb, int backgroundArgb)
        {
            foregroundColor = unchecked((int)((uint)foregroundArgb | 0xFF000000u));
            backgroundColor = unchecked((int)((uint)backgroundArgb | 0xFF000000u));
        }

        /// <summary>The foreground colour currently in use, packed 0xAARRGGBB.</summary>
        public int ForegroundArgb => foregroundColor;

        /// <summary>The background colour currently in use, packed 0xAARRGGBB.</summary>
        public int BackgroundArgb => backgroundColor;

        /// <summary>Step through the <see cref="ColorStyle"/> presets — useful for an F11-style debug shortcut.</summary>
        public void CycleNextColour()
        {
            SetColor(GetNextColor(currentColorStyle));

            // Recolour the ENTIRE ring, scrollback included — otherwise scrolling
            // back after an F11 colour cycle shows the old palette.
            for (int x = 0; x < consoleWidth; x++)
            {
                for (int r = 0; r < _totalRows; r++)
                {
                    consoleBackgroundColour[x, r] = (uint)backgroundColor;
                    consoleForegroundColour[x, r] = (uint)foregroundColor;
                }
            }
        }

        /// <summary>
        /// Build the character grid and load the chosen font + colour preset. Must
        /// be called by the owning chip after setting <c>consoleWidth</c> /
        /// <c>consoleHeight</c>.
        /// </summary>
        internal void InitiateTerminal(FontStyle style = FontStyle.TandbergTDV2200, ColorStyle colorStyle = ColorStyle.OrangeOnBlack, char backspace = '\b')
        {


            // Set default size ONLY when the caller has not already chosen one.
            // TerminalDisplay assigns consoleWidth/consoleHeight before calling us
            // (e.g. Vt100Renderer asks for 80x24); the old unconditional reset to
            // 80x25 silently discarded that, so the requested geometry never took
            // effect. Termcap co/li still wins when a termcap is loaded.
            if (consoleWidth <= 0) consoleWidth = 80;
            if (consoleHeight <= 0) consoleHeight = 25;

            readParamatersFromTermcap();

            TopMargin = 1;
            BottomMargin = consoleHeight - 1;

            // Save the backspace character
            this.backspaceChar = backspace;

            font = new TerminalFont(style);

            SetColor(colorStyle);


            ScreenHeight = consoleHeight * font.FontHeight;
            ScreenWidth = consoleWidth * font.FontWidth;

            // Ring = live screen + retained scrollback. See the scrollback-ring
            // note on the plane declarations for the indexing contract.
            if (ScrollbackLines < 0) ScrollbackLines = 0;
            _totalRows = consoleHeight + ScrollbackLines;
            _topRow = 0;
            _historyCount = 0;
            _scrollOffset = 0;

            consoleBuffer = new byte[consoleWidth, _totalRows];
            consoleForegroundColour = new uint[consoleWidth, _totalRows];
            consoleBackgroundColour = new uint[consoleWidth, _totalRows];
            consoleAttributes = new int[consoleWidth, _totalRows];
            consoleFont = new int[consoleWidth, _totalRows];

            consoleX = 0;
            consoleY = 0;
            consoleAttribute = 0;

            // Clear the WHOLE ring, not just the live screen — the scrollback rows
            // must start with the correct background colour or they render as
            // transparent black the first time the user scrolls back into them.
            for (int x = 0; x < consoleWidth; x++)
            {
                for (int r = 0; r < _totalRows; r++)
                {
                    clearPhysXY(x, r);
                }
            }
            //// Debug
            //for (int px=  0; px< width;  px++)
            //{
            //	for (int py = 0; py< height; py++) 
            //	{
            //		consoleBuffer[px, py] = ch++;
            //	}
            //}	
        }


        /// <summary>Enable / disable local echo — when on, typed characters are also pushed through the terminal's own input pipeline.</summary>
        public void SetEcho(bool echo)
        {
            _echoOn = echo;
        }

        private void readParamatersFromTermcap()
        {
            // co: "80"
            //li: "25"
            //am: "true"
            //pt: "true"

            string? tstr = termcap.GetCapability("li"); // li=height
            if (!string.IsNullOrEmpty(tstr))
            {
                consoleHeight = string2int(tstr);
            }

            tstr = termcap.GetCapability("co"); // co = width
            if (!string.IsNullOrEmpty(tstr))
            {
                consoleWidth = string2int(tstr);
            }

        }

        internal void SetAttribute(ConsoleAttribute a)
        {
            if (a == ConsoleAttribute.CLEAR)
            {
                consoleAttribute = 0;
                return;
            }

            consoleAttribute |= 1 << (int)a;
        }


        /// <summary>Set an attribute bit on one cell. <paramref name="y"/> is a LOGICAL screen row.</summary>
        internal void SetAttribute(ConsoleAttribute a, int x, int y)
        {
            int py = PhysRow(y);
            int attr = consoleAttributes[x, py];

            if (a == ConsoleAttribute.CLEAR)
            {
                consoleAttributes[x, py] = 0;
                return;
            }

            attr |= 1 << (int)a;

            consoleAttributes[x, py] = attr;
        }

        /// <summary>Clear an attribute bit on one cell. <paramref name="y"/> is a LOGICAL screen row.</summary>
        internal void ClearAttribute(ConsoleAttribute a, int x, int y)
        {
            int py = PhysRow(y);
            int attr = consoleAttributes[x, py];
            attr = attr & ~(1 << (int)a);
            consoleAttributes[x, py] = attr;
        }


        /// <summary>
        /// Clear the screen, and make sure the background colour is set
        /// (if not we may have some transparency)
        /// </summary>
        void ClearScreen()
        {
            for (int x = 0; x < consoleWidth; x++)
            {
                for (int y = 0; y < consoleHeight; y++)
                {
                    clearXY(x, y);
                }
            }
        }

        /// <summary>
        /// Used when clearing the display. Clear attributes and use current foreground and background colour.
        /// </summary>
        /// <param name="x">Column.</param>
        /// <param name="y">LOGICAL screen row — mapped into the ring here.</param>
        void clearXY(int x, int y)
        {
            clearPhysXY(x, PhysRow(y));
        }

        /// <summary>
        /// Clear one cell addressed by its PHYSICAL ring row. Used by the ring
        /// rotation in <see cref="ScrollBufferUp"/> and by the initial ring wipe,
        /// which both work in physical rows and must not go through PhysRow().
        /// </summary>
        /// <param name="x">Column.</param>
        /// <param name="py">Physical ring row.</param>
        void clearPhysXY(int x, int py)
        {
            consoleBuffer[x, py] = 0;
            consoleForegroundColour[x, py] = (uint)foregroundColor;
            consoleBackgroundColour[x, py] = (uint)backgroundColor;
            consoleAttributes[x, py] = 0;
            consoleFont[x, py] = 0;
        }


        bool isBlinkOn = false;
        int blinkChange = 0;
        const int BLINK_FREQUENCY = 50; // Change blink status after n draws (50 = 1 pr sec, if fps =50)

        /// <summary>
        /// Calculate a new DisplayBuffer
        /// </summary>
        /// <returns></returns>
        private uint[]? _cachedFramebuffer;

        internal virtual uint[]? GetDisplayBuffer()
        {
            if (font == null) return null;

            blinkChange++;
            if (blinkChange > BLINK_FREQUENCY)
            {
                blinkChange = 0;
                isBlinkOn = !isBlinkOn;
            }

            int len = ScreenHeight * ScreenWidth;
            if (_cachedFramebuffer == null || _cachedFramebuffer.Length != len)
            {
                _cachedFramebuffer = new uint[len];
            }

            // Render through the VIEW mapping so the user sees history when
            // scrolled back. When live (_scrollOffset == 0) PhysViewRow == PhysRow.
            bool live = _scrollOffset == 0;

            for (int y = 0; y < consoleHeight; y++)
            {
                int py = PhysViewRow(y);
                for (int x = 0; x < consoleWidth; x++)
                {
                    byte b = consoleBuffer[x, py];
                    // Only draw the blinking cursor when the view is live — a cursor
                    // painted over historical text would be a lie about where we are.
                    DrawChar(_cachedFramebuffer, x, y, py, b, isBlinkOn && live);
                }
            }

            return _cachedFramebuffer;
        }


        #region LED's
        bool[] ledOn = new bool[4];
        /// <summary>
        /// Therer are 4 leds that can be turned on
        /// 
        /// </summary>
        /// <param name="cnt">Led to turn on. 0 turns off all leds</param>
        /// <exception cref="NotImplementedException"></exception>
        internal void TurnLedON(int cnt)
        {
            if (cnt == 0)
            {
                ledOn[0] = ledOn[1] = ledOn[2] = ledOn[3] = false;
                // turn off all leds
            }
            else if (cnt >= 1 && cnt <= 4)
            {
                ledOn[cnt - 1] = true;
            }
        }
        #endregion

        /// <summary>
        /// Send a character back to the host via <see cref="OnSerialDataOutput"/>.
        /// When local echo is on (and <paramref name="ForceNoEcho"/> is false) the
        /// character is also fed back through the terminal's own input pipeline.
        /// </summary>
        public void SendCharToHost(char c, bool ForceNoEcho = false)
        {
            if (OnSerialDataOutput != null)
                OnSerialDataOutput(c);

            if (_echoOn)
            {
                ProcessCharacter(c);
            }
        }

        /// <summary>
        /// Keyboard key mapped to character. Makes it easy for sending normal keys
        /// </summary>
        /// <param name="c"></param>
        /// <param name="KeyDown"></param>
        public void TerminalKeyPressed(char c, bool KeyDown)
        {
            if (KeyDown == false) return;
            SendCharToHost(c);
        }
        /// <summary>
        /// UI-toolkit-agnostic keyboard handler. Translates a <see cref="HostKey"/>
        /// (with optional <paramref name="ctrl"/> / <paramref name="shift"/> modifiers)
        /// into the corresponding ASCII / control-character / CSI sequence and routes
        /// it to the host via <see cref="SendCharToHost"/>.
        ///
        /// Replaces the legacy SDL_Keysym overload — the new package stays free of any
        /// UI-toolkit dependency, and the host (SDL3 runner, Avalonia front-end, ...)
        /// hands us a <see cref="HostKey"/> instead.
        /// </summary>
        public virtual void TerminalKeyPressed(HostKey key, bool keyDown, bool ctrl = false, bool shift = false)
        {
            if (keyDown == false) return;

            if (ctrl)
            {
                // Control + a..z → 0x01..0x1A
                if (key >= HostKey.A && key <= HostKey.Z)
                {
                    int letterIndex = key - HostKey.A;
                    SendCharToHost((char)(letterIndex + 1));
                    return;
                }
            }

            // Handle special keyboard events only
            switch (key)
            {
                case HostKey.F11:
                    CycleNextColour();
                    break;

                case HostKey.Back:
                    SendCharToHost(backspaceChar);
                    break;
                case HostKey.Tab:
                    if (shift)
                    {
                        SendCharToHost((char)0x1B); // TAB LEFT
                        SendCharToHost((char)0x5B); // TAB LEFT
                        SendCharToHost((char)0x5A); // TAB LEFT
                    }
                    else
                        SendCharToHost((char)0x09); // TAB Right
                    break;

                case HostKey.Escape:
                    SendCharToHost((char)0x1B);
                    break;
                case HostKey.Return:
                    SendCharToHost((char)0x0D);
                    break;
                case HostKey.Up:
                    SendCharToHost((char)0x1C);
                    break;
                case HostKey.Down:
                    SendCharToHost((char)0x0B);
                    break;
                case HostKey.Left:
                    SendCharToHost((char)0x08);
                    break;
                case HostKey.Right:
                    SendCharToHost((char)0x18);
                    break;
                case HostKey.PageUp:
                    SendCharToHost((char)0x0C); // ROLL UP
                    break;
                case HostKey.PageDown: // ROLL DOWN
                    SendCharToHost((char)0x17);
                    break;
                case HostKey.Home:
                    SendCharToHost((char)0x18); // CURSOR HOME
                    break;

                case HostKey.Delete:
                    if (shift)
                    {
                        // SHIFT + DELETE
                        SendCharToHost((char)0x1B);
                        SendCharToHost((char)0x5B);
                        SendCharToHost((char)0x4D); // DELETE LINE
                    }
                    else
                    {
                        SendCharToHost((char)0x1B);
                        SendCharToHost((char)0x5B);
                        SendCharToHost((char)0x50); // DELETE CHAR
                    }
                    break;
                case HostKey.Insert:
                    if (shift)
                    {
                        // SHIFT + INSERT
                        SendCharToHost((char)0x1B);
                        SendCharToHost((char)0x5B);
                        SendCharToHost((char)0x4C); // INSERT LINE
                    }
                    else
                    {
                        SendCharToHost((char)0x1B);
                        SendCharToHost((char)0x5B);
                        SendCharToHost((char)0x40); // INSERT CHAR
                    }
                    break;
            }
        }




        /// <summary>
        /// Add a text to be processed by terminal. Typically from a cut'n paste operation
        /// </summary>
        /// <param name="text"></param>
        /// <exception cref="NotImplementedException"></exception>
        /// <summary>Inject a string as if the user had typed it (used for clipboard paste).</summary>
        public void TerminalKeyInput(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                SendCharToHost(text[i]);
            }
        }

        /// <summary>Inject a single character as if typed.</summary>
        public void TerminalKeyInput(char c)
        {
            SendCharToHost(c);
        }

        /// <summary>
        /// Add a char to the console buffer
        /// </summary>
        /// <param name="c"></param>
        /// <returns></returns>
        public void CharacterReceived(char c)
        {
            try
            {
                ProcessCharacter(c);
            }
            catch (Exception e)
            {
                Debug.WriteLine($"X={consoleX} Y={consoleY} c={c}");
                Debug.WriteLine("Unexpected exception " + e.ToString());
                throw;
            }


        }

        /// <summary>
        /// Add a string to the console buffer
        /// </summary>
        /// <param name="text"></param>
        /// <summary>Feed a string of received characters through the CSI parser.</summary>
        public void StringReceived(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                ProcessCharacter(text[i]);
            }
        }


        /// <summary>Add the character to the internal character buf.</summary>
        protected virtual void AddCharacterToInternalBuf(char c, int charset = 0)
        {

            // Make sure we are inside valid values
            ValidateXY();

            // New output always yanks the view back to live — otherwise the guest
            // would be writing to a screen the user cannot see.
            _scrollOffset = 0;

            // Do something with the normal character
            int py = PhysRow(consoleY);
            consoleBuffer[consoleX, py] = (byte)c;
            consoleAttributes[consoleX, py] = consoleAttribute;
            consoleBackgroundColour[consoleX, py] = (uint)backgroundColor;
            consoleForegroundColour[consoleX, py] = (uint)foregroundColor;
            consoleFont[consoleX, py] = charset;

            consoleX++;

            // Reposition ?
            if (consoleX >= consoleWidth)
            {
                consoleX = 0;
                consoleY++;
            }
            if (consoleY >= consoleHeight)
            {
                ScrollBufferUp();
            }
        }


        /// <summary>
        /// Make sure we have valid X and y values for the internal buffer
        /// </summary>
        private void ValidateXY()
        {
            if (consoleX < 0)
                consoleX = 0;
            if (consoleY < 0)
                consoleY = 0;

            if (consoleX >= consoleWidth)
                consoleX = consoleWidth - 1;

            if (consoleY >= consoleHeight)
                consoleY = consoleHeight - 1;

        }

        /// <summary>
        /// Scroll text buffer up one line.
        ///
        /// Ring rotation — the line that leaves the top of the screen is NOT
        /// destroyed, it simply stops being part of the live window and becomes
        /// the most recent scrollback line. Cost is O(consoleWidth), not the
        /// O(consoleHeight * consoleWidth * 5) memmove this used to be.
        /// </summary>
        internal void ScrollBufferUp()
        {
            if (consoleY == 0) return; // sorry, cant

            // Rotate: logical row 0 moves one physical row forward.
            _topRow++;
            if (_topRow >= _totalRows) _topRow = 0;

            // The physical row that just rotated in at the bottom of the live
            // window still holds the OLDEST scrollback line (or the initial blank
            // fill on the first lap). It must be wiped before the guest writes to it.
            int bottomPhys = PhysRow(consoleHeight - 1);
            for (int x = 0; x < consoleWidth; x++)
            {
                clearPhysXY(x, bottomPhys);
            }

            // One more line of history is now available, capped at the ring size.
            if (_historyCount < ScrollbackLines) _historyCount++;

            // New output snaps the view back to live (same rule as
            // AddCharacterToInternalBuf) — a bare LineFeed also counts as output.
            _scrollOffset = 0;

            consoleY--;
        }



        /// <summary>
        /// Blit one cell into the framebuffer.
        /// </summary>
        /// <param name="sc">Destination ARGB framebuffer.</param>
        /// <param name="x">Column.</param>
        /// <param name="y">Row within the RENDERED VIEW — decides the pixel position.</param>
        /// <param name="py">PHYSICAL ring row holding this cell's attributes/colours.</param>
        /// <param name="b">Character code to draw.</param>
        /// <param name="isBlinkOn">Blink phase; already forced false when scrolled back.</param>
        internal void DrawChar(uint[] sc, int x, int y, int py, byte b, bool isBlinkOn)
        {
            uint fg = consoleForegroundColour[x, py];
            uint bg = consoleBackgroundColour[x, py];
            int attr = consoleAttributes[x, py];
            int fontNum = consoleFont[x, py];

            // Stack-allocated glyph buffer — zero per-frame heap pressure.
            // Max FontHeight in any shipped font is 36 (VT320 with stretch=3).
            System.Span<ushort> fontBits = stackalloc ushort[64];

            // Show blinking cursor at current X,Y
            byte glyph = b;
            if (x == consoleX && y == consoleY && isBlinkOn)
            {
                glyph = (byte)'_';
            }
            int written = font.GetFontBitsInto(glyph, fontNum, fontBits);
            if (written == 0) return;

            int w = font.FontWidth;
            int h = font.FontHeight;
            if (written < h) h = written;


            #region REVERSE ?
            // Check if we need to reverse
            int revFlag = 1 << (int)ConsoleAttribute.Reverse;
            if ((attr & revFlag) != 0)
            {
                uint tmp = fg;
                fg = bg;
                bg = tmp;

            }
            #endregion REVERSE ?

            #region BLINK ?
            // Check if we need to reverse			
            int blinkFlag = 1 << (int)ConsoleAttribute.Blink;
            if ((attr & blinkFlag) != 0)
            {
                if (!isBlinkOn)
                {
                    fg = bg; // dont show
                }
            }
            #endregion REVERSE ?


            // Bold: strokes one dot wider. A brighter colour, which a real tube also gives, would not be seen
            // with white text or with dark text on a light screen.
            bool bold = (attr & (1 << (int)ConsoleAttribute.Bright)) != 0;

            // Underline: a line right across the cell, on the dot rows where this font has its own underscore,
            // so the lines of neighbouring characters join and a stretched font gets a stretched line.
            System.Span<ushort> underscoreBits = stackalloc ushort[64];
            int underscoreRows = (attr & (1 << (int)ConsoleAttribute.Underscore)) != 0
                ? font.GetFontBitsInto((byte)'_', fontNum, underscoreBits)
                : 0;

            for (int ybits = 0; ybits < h; ybits++)
            {
                ushort row = fontBits[ybits];
                if (bold) row |= (ushort)(row >> 1);
                if (ybits < underscoreRows && underscoreBits[ybits] != 0) row = ushort.MaxValue;

                for (int xbits = 0; xbits < w; xbits++)
                {
                    int pixel = ((y * font.FontHeight) + ybits) * (consoleWidth * font.FontWidth); // Calculate Y position
                    pixel += x * font.FontWidth + xbits; // position pixel on the X axix

                    if ((row & 1 << (w - xbits - 1)) != 0)
                    {
                        sc[pixel] = fg;
                    }
                    else
                    {
                        sc[pixel] = bg;
                    }
                }
            }
        }


        /// <summary>
        /// Make the terminal say "beep"
        /// </summary>
        internal void Bell()
        {
            //TODO!
            Console.Write(0x07);
        }


        /// <summary>
        /// Execute CR. Stay on same line, move to left x=0
        /// </summary>
        internal void CarriageReturn()
        {
            consoleX = 0;
        }
        /// <summary>
        /// Execute LineFeed. Move to next line, scroll if neccesary
        /// </summary>
        internal void LineFeed()
        {
            consoleX = 0;
            consoleY++;

            if (consoleY >= consoleHeight)
            {
                ScrollBufferUp();
            }
        }

        /// <summary>
        /// Execute backspace, clear the previous character on screen
        /// </summary>
        internal void Backspace()
        {
            if (consoleX > 0)
                consoleX--;
            else
            {
                if (consoleY > 0)
                {
                    consoleY--;
                    consoleX = consoleWidth - 1;
                }
            }
            consoleBuffer[consoleX, PhysRow(consoleY)] = 0;
        }

        /// <summary>
        /// Moves the cursor right to next multiple of 8.
        /// Can move to "cnt" column 
        /// </summary>
        /// <param name="cnt"></param>
        internal void Tab(int cnt)
        {
            if (cnt == 0) return;

            for (int i = 0; i < cnt; i++)
            {
                // move to the next tabstop
                for (int x = consoleX; x < consoleX; x++)
                {
                    if (x % 7 == 0) // use 7 instead of 8 since consoleX is 0 based.
                    {
                        consoleX = x;
                        break;
                    }
                }
            }

        }

        #region Cursor control
        /// <summary>Moves the cursor up by <paramref name="cnt"/> rows; default 1.</summary>
        internal void CursorUp(int cnt)
        {
            if (cnt == 0) cnt = 1;

            consoleY -= cnt;
            if (consoleY <= 0)
                consoleY = 0;
        }

        /// <summary>
        /// Moves the cursor down by COUNT rows; the default count is 1.
        /// </summary>
        /// <param name="cnt"></param>
        internal void CursorDown(int cnt)
        {
            if (cnt == 0) cnt = 1;

            consoleY += cnt;
            if (consoleY >= consoleHeight)
            {
                consoleY = consoleHeight - 1;
            }
        }



        /// <summary>
        /// Moves the cursor forward by COUNT columns; the default count is 1.
        /// </summary>
        /// <param name="cnt"></param>
        internal void CursorForward(int cnt)
        {
            if (cnt == 0) cnt = 1;

            consoleX += cnt;
            if (consoleX >= consoleWidth)
            {
                consoleX = consoleWidth;
            }
        }
        internal void CursorHome()
        {
            consoleX = 0;
            consoleY = 0;
        }


        /// <summary>
        /// Moves the cursor backward by COUNT columns; the default count is 1.
        /// </summary>
        /// <param name="cnt"></param>		
        internal void CursorBackward(int cnt)
        {

            if (cnt == 0) cnt = 1;
            consoleX -= cnt;
            if (consoleX < 0)
            {
                consoleX = 0;
            }
        }

        /// <summary>
        /// Delete charcater by COUNT columns; the default count is 1.
        /// </summary>
        /// <param name="cnt"></param>		
        internal void DeleteCharacter(int cnt)
        {
            if (cnt == 0) cnt = 1;

            while (cnt > 0)
            {
                Backspace();

                // TODO: The contents of an adjacent string of characters positions are shiftet towards the active position. "cnt" character position at the end of the line is erased
                if (consoleX == 0) return;
                cnt--;
            }

        }

        /// <summary>
        /// Delete line(s) at the current cursor position, moving subsequent lines up to fill the gap
        /// </summary>
        /// <param name="count">Number of lines to delete (default is 1, maximum is 25)</param>
        internal void DeleteLine(int count)
        {
            if (count == 0) count = 1;
            if (count > consoleHeight) count = consoleHeight;

            // Move lines up, starting from the cursor line up to the bottom margin
            for (int y = consoleY; y < BottomMargin - count; y++)
            {
                int sourceY = Math.Min(y + count, BottomMargin - 1);

                // Both rows are logical — map each into the ring.
                int py = PhysRow(y);
                int psrc = PhysRow(sourceY);

                // Copy entire line up
                for (int x = 0; x < consoleWidth; x++)
                {
                    consoleBuffer[x, py] = consoleBuffer[x, psrc];
                    consoleForegroundColour[x, py] = consoleForegroundColour[x, psrc];
                    consoleBackgroundColour[x, py] = consoleBackgroundColour[x, psrc];
                    consoleAttributes[x, py] = consoleAttributes[x, psrc];
                    consoleFont[x, py] = consoleFont[x, psrc];
                }
            }

            // Clear the newly exposed lines at the bottom
            for (int y = BottomMargin - count; y < BottomMargin; y++)
            {
                clearLine(y);
            }
        }

        /// <summary>
        /// Moves cursor to beginning of the line n (default 1) lines down. 
        /// </summary>
        /// <param name="cnt"></param>
        internal void CursorNextLine(int cnt)
        {
            if (cnt == 0) cnt = 1;

            consoleY += cnt;
            if (consoleY >= consoleHeight)
            {
                consoleY = consoleHeight - 1;
            }
            consoleX = 0;
        }

        /// <summary>
        /// Moves cursor to beginning of the line n (default 1) lines up. 
        /// </summary>
        /// <param name="cnt"></param>
        internal void CursorPreviousLine(int cnt)
        {
            if (cnt == 0) cnt = 1;

            consoleY -= cnt;
            if (consoleY < 0)
            {
                consoleY = 0;
            }
            consoleX = 0;
        }


        void clearLine(int y)
        {
            for (int x = 0; x < consoleWidth; x++)
            {
                clearXY(x, y);
            }
        }


        /// <summary>
        /// Erasing Text on the current line
        /// </summary>
        /// <param name="cnt"></param>
        internal void EraseText(int cnt)
        {
            switch (cnt)
            {
                case 0: // DEFAULT: Erases from the current cursor position to the end of the current line.
                    for (int i = consoleX; i < consoleWidth; i++)
                    {
                        clearXY(i, consoleY);
                    }
                    break;
                case 1: // Erases from the current cursor position to the start of the current line.
                    for (int i = 0; i <= consoleX; i++)
                    {
                        clearXY(i, consoleY);

                    }

                    break;
                case 2: // Erases the entire current line.
                    clearLine(consoleY);

                    break;
                default:
                    // unknown ??
                    break;

            }
        }


        /// <summary>
        /// cleareos ED0          Clear screen from cursor down          ^[[J
        /// cleareos ED0          Clear screen from cursor down          ^[[0J
        /// clearbos ED1          Clear screen from cursor up            ^[[1J
        /// clearscreen ED2       Clear entire screen                    ^[[2J
        /// </summary>
        /// <param name="cnt"></param>		
        internal void EraseScreen(int cnt)
        {
            switch (cnt)
            {
                case 0:  // Clear screen from cursor down 
                    for (int y = consoleY + 1; y < consoleHeight; y++)
                    {
                        clearLine(y);
                    }
                    break;
                case 1: // Clear screen from cursor up 
                    for (int y = 0; y < consoleY; y++)
                    {
                        clearLine(y);
                    }
                    break;
                case 2: // Clear entire screen 
                    for (int y = 0; y < consoleHeight; y++)
                    {
                        clearLine(y);
                    }
                    break;
            }
        }


        /// <summary>
        /// Remove DoubleWidth attribute for all chars on this line
        /// </summary>
        internal void SetCurrentLineSingleWidth()
        {
            for (int x = 0; x < consoleWidth; x++)
            {
                ClearAttribute(ConsoleAttribute.DoubleWidth, x, consoleY);
            }
        }

        /// <summary>
        /// Set DoubleWidth attribute for all chars on this line
        /// </summary>
        internal void SetCurrentLineDoubleWidth()
        {
            for (int x = 0; x < consoleWidth; x++)
            {
                SetAttribute(ConsoleAttribute.DoubleWidth, x, consoleY);
            }

        }



        /// <summary>
        /// Erase to end of screen
        /// </summary>
        internal void EraseEndOfScreen()
        {


        }


        /// <summary>
        /// Moves the cursor to column n (default 1)
        /// Values are 1 based
        /// </summary>
        /// <param name="cnt"></param>
        internal void CursorHorizontalAbsolute(int cnt)
        {
            if (cnt == 0) cnt = 1;

            consoleX = cnt - 1; // 0 based X
            ValidateXY();
        }

        /// <summary>Move the cursor to row <paramref name="n"/>, column <paramref name="m"/> (1-based).</summary>
        internal void SetCursorPosition(int n, int m)
        {

            if (n == 0) n = 1;
            if (m == 0) m = 1;

            consoleY = n - 1; // 0 based Y
            consoleX = m - 1; // 0 based X

            ValidateXY();
        }

        /// <summary>
        /// Set Top and Bottom Margins
        ///
        /// This control function sets the top and bottom margins for the current page.
        /// You cannot perform scrolling outside the margins.
        /// 
        /// Values are 1 based
        /// 
        /// Default: Margins are at the page limits.
        /// </summary>
        /// <param name="Pt">Pt is the line number for the top margin.</param>
        /// <param name="Pb">Pb is the line number for the bottom margin.</param>
        internal void SetTopBottomMargins(int Pt, int Pb)
        {

            // The maximum size of the scrolling region is the page size.
            if (Pt < 1) Pt = 1;
            if (Pt >= BottomMargin) Pt = BottomMargin - 1;

            if (Pb < 1) Pb = 1;
            if (Pb >= BottomMargin) Pb = BottomMargin - 1;


            //The value of the top margin (Pt) must be less than the bottom margin (Pb).
            if (Pt >= Pb) return;

            // We should now have valid values
            TopMargin = Pt;
            BottomMargin = Pb;
        }


        internal void ClearTopBottomMargin()
        {
            TopMargin = 1;
            BottomMargin = ScreenHeight - 1;
        }

        #endregion Cursor Control

        #region Cursor Position State
        // Saved cursor state.
        private int savedCursorX = 0;
        private int savedCursorY = 0;
        private int savedAttribute = 0;
        private int savedForegroundColor;
        private int savedBackgroundColor;
        private int savedCharacterSet = 0;

        /// <summary>
        /// Save current cursor position, character attribute, and colors
        /// </summary>
        internal void SaveCursorPosition()
        {
            savedCursorX = consoleX;
            savedCursorY = consoleY;
            savedAttribute = consoleAttribute;
            savedForegroundColor = foregroundColor;
            savedBackgroundColor = backgroundColor;
            savedCharacterSet = currentCharacterSet;
        }

        /// <summary>
        /// Restore saved cursor position, character attribute, and colors
        /// </summary>
        internal void UnsaveCursorPosition()
        {
            consoleX = savedCursorX;
            consoleY = savedCursorY;
            consoleAttribute = savedAttribute;
            foregroundColor = savedForegroundColor;
            backgroundColor = savedBackgroundColor;
            currentCharacterSet = savedCharacterSet;
        }
        #endregion Cursor Position State

        #region Device Status Reports and Attributes
        /// <summary>
        /// Send a response from the terminal back to the host computer
        /// </summary>
        /// <param name="response">The string to send as a response</param>
        protected void SendResponse(string response)
        {
            for (int i = 0; i < response.Length; i++)
            {
                OnSerialDataOutput?.Invoke(response[i]);
            }
        }

        /// <summary>
        /// Send device status report based on the requested report type
        /// Commonly used report types:
        /// - 5: Status Report (terminal OK)
        /// - 6: Report Cursor Position
        /// </summary>
        /// <param name="reportType">Type of status report to send</param>
        protected virtual void SendDeviceStatusReport(int reportType)
        {
            switch (reportType)
            {
                case 5: // Status Report - Terminal OK (generic response)
                    SendResponse("\x1b[0n");
                    break;

                case 6: // Report Cursor Position (generic format)
                        // Note: cursor position is reported as (row;column) with 1-based coordinates
                    SendResponse($"\x1b[{consoleY + 1};{consoleX + 1}R");
                    break;

                default:
                    // Unknown report type - no response sent by default
                    break;
            }
        }

        /// <summary>
        /// Send device attributes response - should be overridden by specific terminal classes
        /// </summary>
        protected virtual void SendDeviceAttributes()
        {
            // Base implementation sends a generic response
            // Terminal-specific implementations should override this
            SendResponse("\x1b[?0c"); // Generic terminal response
        }
        #endregion Device Status Reports and Attributes

        private enum State
        {
            Normal,
            Escape,
            Bracket,
            Params,
            Intermediate,
            // Inside a control string (OSC, DCS, APC, PM or SOS): its text is read and dropped.
            ControlString,
            // An ESC inside a control string: a backslash after it is ST, the string's end.
            ControlStringEscape
        }

        private State currentState = State.Normal;

        // True while the control string being dropped is an operating system command (ESC ]),
        // the one kind that BEL also ends.
        private bool controlStringIsOsc;
        private StringBuilder currentSequence = new StringBuilder();

        /// <summary>Parsed numeric parameters of the current CSI sequence (e.g. SGR codes).</summary>
        protected List<int> parameters = new List<int>();
        private StringBuilder intermediateChars = new StringBuilder();

        private Termcap termcap = new Termcap();

        /// <summary>Load a termcap definition string (e.g. <c>"vt100|...:co#80:li#25:..."</c>) so <see cref="MapKeyToAnsi"/> resolves correctly.</summary>
        public void LoadTermcapDefinition(string termcapDefinition)
        {
            termcap.LoadTermcapDefinition(termcapDefinition);
        }

        /// <summary>Map a <see cref="ConsoleKeyInfo"/> to its termcap-defined ANSI sequence, or empty string when no mapping exists.</summary>
        public string MapKeyToAnsi(ConsoleKeyInfo keyInfo)
        {
            return termcap.MapKeyToAnsi(keyInfo);
        }

        // This method processes a single character.
        internal void ProcessCharacter(char c)
        {
            switch (currentState)
            {
                case State.Normal:
                    if (c == '\x1b') // ESC character
                    {
                        currentState = State.Escape;
                    }
                    else if (char.IsControl(c))
                    {
                        if (!ProcessControlCharacter(c))
                            TextToScreen(c.ToString()); // Output normal characters immediately.
                    }
                    else
                    {
                        TextToScreen(c.ToString()); // Output normal characters immediately.
                    }
                    break;

                case State.Escape:
                    if (c == '[')
                    {
                        currentState = State.Bracket;
                        currentSequence.Clear();
                        parameters.Clear();
                        intermediateChars.Clear();
                    }
                    else if (c == ']' || c == 'P' || c == '_' || c == '^' || c == 'X')
                    {
                        // ECMA-48 (5th edition) 5.6: ESC ] is OSC (8.3.89), ESC P is DCS (8.3.27),
                        // ESC _ is APC (8.3.2), ESC ^ is PM (8.3.94) and ESC X is SOS (8.3.128).
                        // Each opens a control string that runs to ST (ESC \, 8.3.143), and its
                        // text is never shown. This terminal acts on none of them, so it drops the
                        // whole string. Without this, ESC ] was taken as a two-byte escape and the
                        // string's text was printed: Debian's systemd sends ESC ] 104 BEL (reset the
                        // colour palette) before its login banner, and "104" appeared on the screen.
                        currentState = State.ControlString;
                        controlStringIsOsc = c == ']';
                    }
                    else
                    {
                        ProcessCharacterInEscapeMode(c);
                        currentState = State.Normal;
                    }
                    break;

                case State.Bracket:
                case State.Params:
                    if (char.IsDigit(c) || c == ';')
                    {
                        currentState = State.Params;
                        currentSequence.Append(c);
                    }
                    else if (c >= ' ' && c <= '?') // Intermediate bytes 0x20 - 0x3F
                    {
                        //currentState = State.Intermediate;
                        intermediateChars.Append(c);
                    }
                    else if (c >= '@' && c <= '~') // Final byte 0x40-0x7E
                    {
                        if (currentState == State.Params)
                        {
                            parameters.AddRange(Array.ConvertAll(currentSequence.ToString().Split(';'), s => int.TryParse(s, out int n) ? n : 0));
                        }
                        currentSequence.Clear();

                        // Process the CSI sequence with parameters, intermediate characters, and final byte
                        if (c == 'm')
                            ProcessSGR(parameters);
                        else
                            ProcessCSISequence(parameters, intermediateChars.ToString(), c);

                        // Reset the state and clear the buffers
                        currentState = State.Normal;
                        parameters.Clear();
                        intermediateChars.Clear();
                    }
                    break;

                case State.ControlString:
                    if (c == '\x1b')
                    {
                        currentState = State.ControlStringEscape;
                    }
                    else if (c == '\x07' && controlStringIsOsc)
                    {
                        // BEL ends an operating system command as well as ST does: the form
                        // xterm-style terminals accept, and the one systemd sends.
                        currentState = State.Normal;
                    }
                    else if (c == '\x18' || c == '\x1a')
                    {
                        // CAN and SUB cancel the string; what follows is shown again.
                        currentState = State.Normal;
                    }
                    break;

                case State.ControlStringEscape:
                    if (c == '\\')
                    {
                        // ST: the string is over.
                        currentState = State.Normal;
                    }
                    else
                    {
                        // An ESC that is not part of ST ends the string and starts a new escape
                        // sequence, which this character belongs to.
                        currentState = State.Escape;
                        ProcessCharacter(c);
                    }
                    break;

                case State.Intermediate:
                    if (c >= ' ' && c <= '/')
                    {
                        intermediateChars.Append(c);
                    }
                    else if (c >= '@' && c <= '~') // Final byte
                    {
                        ProcessCSISequence(parameters, intermediateChars.ToString(), c);

                        currentState = State.Normal;
                        parameters.Clear();
                        intermediateChars.Clear();
                    }
                    else
                    {
                        // Handle unexpected character in intermediate state
                        HandleCSISequenceError(parameters, intermediateChars.ToString(), c);
                        currentState = State.Normal;
                    }
                    break;
            }
        }

        /// <summary>
        /// When there is an errror in the csi sequence
        /// </summary>
        /// <param name="parameters"></param>
        /// <param name="intermediateChars"></param>
        /// <param name="c"></param>
        internal virtual void HandleCSISequenceError(List<int> parameters, string intermediateChars, char c)
        {

        }



        /// <summary>		
        /// Process special characteres after ESC, which is NOT '['
        /// This is seen in VT52 emulation
        /// </summary>
        /// <param name="c"></param>
        protected virtual void ProcessCharacterInEscapeMode(char c)
        {

        }

        /// <summary>
        /// When the "last character" in the CSI sequence is "m" we automatically trigger a ProcessSGR
        /// Reference: https://en.wikipedia.org/wiki/ANSI_escape_code#SGR
        /// </summary>
        /// <param name="parameters"></param>
        protected virtual void ProcessSGR(List<int> parameters)
        {

        }

        /// <summary>
        /// Processes all characters with ASCII value in CONTROL (ie between 0 and 31?)
        /// Returns true if the character was processed, and should not be output to the display
        /// </summary>
        /// <param name="c"></param>
        /// <returns></returns>
        protected virtual bool ProcessControlCharacter(char c)
        {
            // Base implementation for processing control characters.
            // This should be overridden in derived classes if needed.
            return false; // Default handler is "not processed, should be printed"
        }

        /// <summary>Override hook for CSI sequence dispatch — base is a no-op.</summary>
        protected virtual void ProcessCSISequence(List<int> parameters, string intermediateChars, char finalChar)
        {
        }

        /// <summary>Override hook that writes <paramref name="output"/> to the character grid.</summary>
        protected virtual void TextToScreen(string output)
        {
        }

        /// <summary>
        /// Send Device Status Reports (DSRs)
        /// </summary>
        protected virtual void SendDeviceStatusReports()
        {

        }



        private static int string2int(string num)
        {
            int i = 0;

            if (int.TryParse(num, out i)) return i;

            return 0;
        }

        #region Insert/Delete Character and Line Operations
        /// <summary>
        /// Insert blank characters at the current cursor position, shifting existing content to the right
        /// </summary>
        /// <param name="count">Number of characters to insert (default is 1)</param>
        internal void InsertCharacter(int count)
        {
            if (count == 0) count = 1;

            // All work happens on the cursor's row — map it once.
            int py = PhysRow(consoleY);

            // Get current row length to determine how many characters need to be moved
            int rowLength = 0;
            for (int x = consoleWidth - 1; x >= 0; x--)
            {
                if (consoleBuffer[x, py] != 0)
                {
                    rowLength = x + 1;
                    break;
                }
            }

            // Don't do anything if we're past the end of content
            if (consoleX >= rowLength) return;

            // Shift characters to the right, starting from the end of the row
            for (int x = Math.Min(consoleWidth - 1 - count, rowLength - 1); x >= consoleX; x--)
            {
                int destX = Math.Min(x + count, consoleWidth - 1);

                consoleBuffer[destX, py] = consoleBuffer[x, py];
                consoleForegroundColour[destX, py] = consoleForegroundColour[x, py];
                consoleBackgroundColour[destX, py] = consoleBackgroundColour[x, py];
                consoleAttributes[destX, py] = consoleAttributes[x, py];
                consoleFont[destX, py] = consoleFont[x, py];
            }

            // Clear the newly inserted character positions.
            // NOTE: deliberately NOT clearXY() — ICH keeps the CURRENT SGR attribute
            // and character set on the inserted blanks, which clearXY() would zero.
            for (int x = consoleX; x < Math.Min(consoleX + count, consoleWidth); x++)
            {
                consoleBuffer[x, py] = 0;
                consoleForegroundColour[x, py] = (uint)foregroundColor;
                consoleBackgroundColour[x, py] = (uint)backgroundColor;
                consoleAttributes[x, py] = consoleAttribute;
                consoleFont[x, py] = currentCharacterSet;
            }
        }

        /// <summary>
        /// Insert blank line(s) at the current cursor position, shifting subsequent lines downward
        /// </summary>
        /// <param name="count">Number of lines to insert (default is 1)</param>
        internal void InsertLine(int count)
        {
            if (count == 0) count = 1;
            if (count > consoleHeight) count = consoleHeight;

            // Move lines down, starting from the cursor line up to the bottom margin
            for (int y = BottomMargin - 1; y >= consoleY; y--)
            {
                int destY = Math.Min(y + count, BottomMargin - 1);

                // Skip if source and destination are the same
                if (destY == y) continue;

                // Both rows are logical — map each into the ring.
                int py = PhysRow(y);
                int pdest = PhysRow(destY);

                // Copy entire line
                for (int x = 0; x < consoleWidth; x++)
                {
                    consoleBuffer[x, pdest] = consoleBuffer[x, py];
                    consoleForegroundColour[x, pdest] = consoleForegroundColour[x, py];
                    consoleBackgroundColour[x, pdest] = consoleBackgroundColour[x, py];
                    consoleAttributes[x, pdest] = consoleAttributes[x, py];
                    consoleFont[x, pdest] = consoleFont[x, py];
                }
            }

            // Clear the newly inserted lines
            for (int y = consoleY; y < Math.Min(consoleY + count, BottomMargin); y++)
            {
                clearLine(y);
            }
        }
        #endregion Insert/Delete Character and Line Operations

        #region Character Set Support
        /// <summary>Active glyph bank — 0 = G0 standard, 1 = G1 graphics.</summary>
        protected int currentCharacterSet = 0;

        /// <summary>
        /// Sets the active character set (G0 or G1)
        /// </summary>
        /// <param name="set">0 for G0 (standard), 1 for G1 (special graphics)</param>
        protected void SetCharacterSet(int set)
        {
            if (set >= 0 && set <= 1)
            {
                currentCharacterSet = set;
            }
        }

        /// <summary>Override hook to remap a character through the active glyph bank.</summary>
        protected virtual char MapCharacterFromSet(char c, int charset)
        {
            return c;
        }

        internal void CursorForwardTabulation(int cnt) => throw new NotImplementedException();



        #endregion Character Set Support

    }
}
