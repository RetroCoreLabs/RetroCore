//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.Terminal.FontBitmaps;
using RetroCore.Chips.Terminal.Terminals;

namespace RetroCore.Chips.Terminal
{
    /// <summary>
    /// Software terminal surfaced as an <see cref="IDisplayChip"/>. Bytes go in via
    /// <see cref="WriteByte"/> (typically from a UART's transmit event); an ARGB
    /// framebuffer comes out via <see cref="GetDisplayBuffer"/>. No memory mapping,
    /// no UI-toolkit coupling — the host decides how to draw the buffer.
    /// </summary>
    /// <remarks>
    /// Wraps a <see cref="TerminalAnsi"/> on top of <see cref="FontVT100"/>.
    /// Default geometry is 80×25 cells × 16×20 glyph = 1280×500 pixels.
    /// </remarks>
    // Made in software, not a hardware part: no maker, part number or year is stated. The text rests on the code.
    [Chip(0,
        Name = "Terminal screen",
        Description = "A terminal made in software: it shows the bytes it is given as text, 80 by 25 characters unless set otherwise.")]
    public sealed class TerminalDisplay : ChipBase, IDisplayChip
    {
        private readonly TerminalAnsi _terminal;
        private readonly int _columns;
        private readonly int _rows;
        private readonly FontStyle _fontStyle;
        private readonly ColorStyle _colorStyle;
        private DisplayCapabilities _capabilities;
        private DisplayStatistics _statistics;
        private bool _hasNewFrame;
        private long _frameCount;

        /// <summary>
        /// Live frames-per-second of the frames this terminal hands out, the same shared tracker
        /// every other display chip uses (<c>DisplayChipBase</c>). Without it
        /// <see cref="DisplayStatistics.CurrentFPS"/> stayed 0 for ever and a host showing a
        /// terminal as its screen (a serial-only machine's console, or a terminal tab) said
        /// "0.0 fps" while the screen was being drawn.
        /// </summary>
        private readonly FrameRateTracker _frameTracker = new FrameRateTracker();

        /// <summary>Raised when the terminal has consumed a byte (informational; one fire per <see cref="WriteByte"/>).</summary>
        public event TerminalByteWritten? OnByteWritten;

        /// <summary>
        /// Build a terminal display with the given character-grid geometry.
        /// </summary>
        /// <param name="columns">Number of character cells per row (default 80).</param>
        /// <param name="rows">Number of character cell rows (default 25).</param>
        /// <param name="colorStyle">Foreground / background colour preset.</param>
        /// <param name="fontStyle">Bitmap font to load.</param>
        public TerminalDisplay(int columns = 80, int rows = 25, ColorStyle colorStyle = ColorStyle.OrangeOnBlack, FontStyle fontStyle = FontStyle.TandbergTDV2200)
        {
            if (columns <= 0) throw new ArgumentOutOfRangeException(nameof(columns));
            if (rows <= 0) throw new ArgumentOutOfRangeException(nameof(rows));

            Name = "TerminalDisplay";
            _columns = columns;
            _rows = rows;
            _fontStyle = fontStyle;
            _colorStyle = colorStyle;

            _terminal = new TerminalAnsi();
            _terminal.consoleWidth = columns;
            _terminal.consoleHeight = rows;
            _terminal.InitiateTerminal(fontStyle, colorStyle);

            // Cache pixel geometry so Capabilities is correct at construction time.
            int pixelWidth = _terminal.ScreenWidth;
            int pixelHeight = _terminal.ScreenHeight;

            _capabilities = new DisplayCapabilities
            {
                Width = pixelWidth,
                Height = pixelHeight,
                ScaleFactor = 1,
                RefreshRate = 50.0,
                ColorDepth = 32,
                DisplayName = "ANSI/VT100 Terminal",
                Type = DisplayType.Text,
                IsActive = true,
                Priority = 100,
                VideoMode = $"{columns}x{rows} Text",
                FrameCount = 0,
                RenderingMode = DisplayRenderingMode.Frame
            };

            _statistics = new DisplayStatistics
            {
                FrameCount = 0,
                CurrentFPS = 0.0,
                DroppedFrames = 0,
                LastFrameTime = 0.0,
                VideoMode = _capabilities.VideoMode
            };
        }

        /// <inheritdoc/>
        public DisplayCapabilities Capabilities => _capabilities;

        /// <summary>
        /// True if at least one byte has been written since the last time THIS PROPERTY was read.
        /// Reading it clears it, so the UI loop can skip redundant draws.
        /// </summary>
        /// <remarks>
        /// The reset is driven by reading this property, NOT by pulling
        /// <see cref="GetDisplayBuffer"/> — which the previous wording claimed, wrongly. It matters:
        /// this getter has a side effect, so anything that reads it out of curiosity (a status
        /// command, a diagnostic dump, a test) consumes the frame signal and the next publish is
        /// skipped. Read it only where a skipped frame is the intended outcome.
        /// </remarks>
        public bool HasNewFrame
        {
            get
            {
                bool result = _hasNewFrame;
                _hasNewFrame = false;
                return result;
            }
        }

        /// <summary>Underlying terminal — exposed for tests and host wiring (paste, key events, colour cycle).</summary>
        public TerminalAnsi Terminal => _terminal;

        /// <summary>Switch to one of the canned colour presets.</summary>
        /// <param name="colorStyle">The preset to apply.</param>
        /// <remarks>
        /// Beware the preset names: <c>WhiteOnBlack</c> paints BLACK on WHITE and
        /// <c>WhiteOnBlackReverse</c> is the white-on-black one; <c>BlueOnBlack</c> paints amber and
        /// <c>OrangeOnBlack</c> paints cyan. See <see cref="Terminals.TerminalBase.SetColor"/>. A host
        /// building a colour picker should label the entries by what they actually render.
        /// </remarks>
        public void SetColorStyle(ColorStyle colorStyle)
        {
            _terminal.SetColor(colorStyle);
            _hasNewFrame = true;
        }

        /// <summary>Set an arbitrary foreground / background pair.</summary>
        /// <param name="foregroundArgb">Text colour, packed 0xAARRGGBB.</param>
        /// <param name="backgroundArgb">Screen colour, packed 0xAARRGGBB.</param>
        public void SetCustomColor(int foregroundArgb, int backgroundArgb)
        {
            _terminal.SetCustomColor(foregroundArgb, backgroundArgb);
            _hasNewFrame = true;
        }

        /// <summary>The foreground colour currently in use, packed 0xAARRGGBB.</summary>
        public int ForegroundArgb => _terminal.ForegroundArgb;

        /// <summary>The background colour currently in use, packed 0xAARRGGBB.</summary>
        public int BackgroundArgb => _terminal.BackgroundArgb;

        #region Scrollback

        /// <summary>Number of scrolled-off lines currently available to scroll back through.</summary>
        public int ScrollbackAvailable => _terminal.ScrollbackAvailable;

        /// <summary>Current scrollback view offset in lines. 0 = live view.</summary>
        public int ScrollbackOffset => _terminal.ScrollbackOffset;

        /// <summary>True when the view is pinned to the live bottom of the buffer.</summary>
        public bool IsScrolledToLive => _terminal.IsScrolledToLive;

        /// <summary>
        /// Scroll the view back into history. Marks a new frame so the host redraws
        /// even though no byte arrived from the guest.
        /// </summary>
        /// <param name="lines">Lines to move back.</param>
        public void ScrollUp(int lines = 1)
        {
            _terminal.ScrollViewUp(lines);
            _hasNewFrame = true;
        }

        /// <summary>Scroll the view forward towards live.</summary>
        /// <param name="lines">Lines to move forward.</param>
        public void ScrollDown(int lines = 1)
        {
            _terminal.ScrollViewDown(lines);
            _hasNewFrame = true;
        }

        /// <summary>Scroll back one page (screen height minus one line of overlap).</summary>
        public void ScrollPageUp()
        {
            _terminal.ScrollViewPageUp();
            _hasNewFrame = true;
        }

        /// <summary>Scroll forward one page (screen height minus one line of overlap).</summary>
        public void ScrollPageDown()
        {
            _terminal.ScrollViewPageDown();
            _hasNewFrame = true;
        }

        /// <summary>Pin the view back to the live bottom of the buffer.</summary>
        public void ScrollToLive()
        {
            _terminal.ScrollViewToLive();
            _hasNewFrame = true;
        }

        #endregion Scrollback

        /// <inheritdoc/>
        public override void Reset()
        {
            // Rebuild grid by re-initialising; cheaper than tearing down the chip.
            _terminal.consoleWidth = _columns;
            _terminal.consoleHeight = _rows;
            _terminal.InitiateTerminal(_fontStyle, _colorStyle);
            _hasNewFrame = true;
            _frameCount = 0;
            _frameTracker.Reset();
            _statistics.FrameCount = 0;
            _statistics.CurrentFPS = 0.0;
            _statistics.LastFrameTime = 0.0;
            _capabilities.FrameCount = 0;
        }

        /// <inheritdoc/>
        public uint[]? GetDisplayBuffer()
        {
            uint[]? frame = _terminal.GetDisplayBuffer();
            if (frame != null)
            {
                _frameCount++;
                _frameTracker.RecordFrame();
                _statistics.FrameCount = _frameCount;
                _statistics.CurrentFPS = _frameTracker.CurrentFPS;
                _statistics.LastFrameTime = _frameTracker.LastFrameTimeMs;
                _capabilities.FrameCount = (int)_frameCount;
            }
            return frame;
        }

        /// <inheritdoc/>
        public DisplayStatistics GetDisplayStatistics() => _statistics;

        /// <inheritdoc/>
        public void SetActive(bool active) => _capabilities.IsActive = active;

        /// <summary>
        /// Feed one byte from the guest's UART into the terminal. Runs through the
        /// ANSI CSI parser so control characters, cursor movement, and SGR commands
        /// are honoured; printable bytes land in the character grid.
        /// </summary>
        public void WriteByte(byte b)
        {
            _terminal.CharacterReceived((char)b);
            _hasNewFrame = true;
            OnByteWritten?.Invoke(b);
        }

        /// <summary>Named delegate for <see cref="OnByteWritten"/>.</summary>
        public delegate void TerminalByteWritten(byte data);
    }
}
