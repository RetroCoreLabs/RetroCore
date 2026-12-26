//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Chips.Terminal.Terminals
{
    /// <summary>
    /// Minimal ANSI-aware terminal. Translates the standard control characters
    /// (CR, LF, BS, TAB, BEL) and routes printable text through the parent
    /// <see cref="TerminalBase"/> character grid. CSI escape sequences other
    /// than SGR (colour / attributes) are accepted by the parser but ignored —
    /// enough to let Tiny BASIC, CP/M, and similar plain-ASCII guests render
    /// correctly without surprising the host with raw escape chars.
    ///
    /// Replaces the legacy <c>TerminalAnsi</c> which wrote control chars
    /// straight to <c>Console.Out</c>; that path is irrelevant for a NuGet
    /// chip — the host pulls the framebuffer through <c>TerminalDisplay</c>.
    /// </summary>
    public class TerminalAnsi : TerminalBase
    {
        // Standard 16-colour ANSI palette (ARGB). Indices 0-7 = normal,
        // 8-15 = bright. Values are the conventional xterm-ish RGB picks.
        private static readonly int[] AnsiPalette = new int[]
        {
            unchecked((int)0xFF000000), // 0  black
            unchecked((int)0xFFAA0000), // 1  red
            unchecked((int)0xFF00AA00), // 2  green
            unchecked((int)0xFFAA5500), // 3  yellow / brown
            unchecked((int)0xFF0000AA), // 4  blue
            unchecked((int)0xFFAA00AA), // 5  magenta
            unchecked((int)0xFF00AAAA), // 6  cyan
            unchecked((int)0xFFAAAAAA), // 7  white
            unchecked((int)0xFF555555), // 8  bright black
            unchecked((int)0xFFFF5555), // 9  bright red
            unchecked((int)0xFF55FF55), // 10 bright green
            unchecked((int)0xFFFFFF55), // 11 bright yellow
            unchecked((int)0xFF5555FF), // 12 bright blue
            unchecked((int)0xFFFF55FF), // 13 bright magenta
            unchecked((int)0xFF55FFFF), // 14 bright cyan
            unchecked((int)0xFFFFFFFF)  // 15 bright white
        };

        // Defaults captured at construction so SGR 0 / 39 / 49 can reset to
        // whatever ColorStyle preset the host picked.
        private int _defaultFg;
        private int _defaultBg;
        private bool _defaultsCaptured;

        /// <inheritdoc/>
        protected override bool ProcessControlCharacter(char c)
        {
            // Implement control character processing for the console.
            switch (c)
            {
                case '\r':
                    CarriageReturn();
                    return true;
                case '\n':
                    LineFeed();
                    return true;
                case '\b':
                    Backspace();
                    return true;
                case '\t':
                    Tab(1);
                    return true;
                case (char)0x07: // BEL
                    Bell();
                    return true;
                default:
                    // Handle other control characters.
                    return false;
            }
        }

        /// <inheritdoc/>
        protected override void ProcessCSISequence(List<int> parameters, string intermediateChars, char finalChar)
        {
            // Minimal CSI dispatcher — handle the common cursor / erase / position
            // sequences and silently swallow the rest so unknown escapes don't end
            // up as visible characters.
            switch (finalChar)
            {
                case 'A': // CUU — cursor up
                    CursorUp(parameters.Count > 0 ? parameters[0] : 1);
                    break;
                case 'B': // CUD — cursor down
                    CursorDown(parameters.Count > 0 ? parameters[0] : 1);
                    break;
                case 'C': // CUF — cursor forward
                    CursorForward(parameters.Count > 0 ? parameters[0] : 1);
                    break;
                case 'D': // CUB — cursor back
                    CursorBackward(parameters.Count > 0 ? parameters[0] : 1);
                    break;
                case 'H': // CUP — cursor position (1-based row;col)
                case 'f':
                {
                    int row = parameters.Count > 0 ? parameters[0] : 1;
                    int col = parameters.Count > 1 ? parameters[1] : 1;
                    SetCursorPosition(row, col);
                }
                break;
                case 'J': // ED — erase display
                    EraseScreen(parameters.Count > 0 ? parameters[0] : 0);
                    break;
                case 'K': // EL — erase line
                    EraseText(parameters.Count > 0 ? parameters[0] : 0);
                    break;
                case 'n': // DSR — device status report
                    SendDeviceStatusReport(parameters.Count > 0 ? parameters[0] : 0);
                    break;
                default:
                    // Unknown CSI — swallow silently.
                    break;
            }
        }

        /// <inheritdoc/>
        protected override void TextToScreen(string output)
        {
            // Push each character into the character grid via the base class.
            for (int i = 0; i < output.Length; i++)
            {
                AddCharacterToInternalBuf(output[i]);
            }
        }

        /// <inheritdoc/>
        protected override void ProcessSGR(List<int> parameters)
        {
            // Capture host-selected defaults on first SGR so SGR 0 / 39 / 49
            // can revert to the ColorStyle preset rather than hard-coded white.
            if (!_defaultsCaptured)
            {
                _defaultFg = foregroundColor;
                _defaultBg = backgroundColor;
                _defaultsCaptured = true;
            }

            if (parameters.Count == 0)
            {
                SetAttribute(ConsoleAttribute.CLEAR);
                foregroundColor = _defaultFg;
                backgroundColor = _defaultBg;
                return;
            }

            for (int i = 0; i < parameters.Count; i++)
            {
                int code = parameters[i];
                switch (code)
                {
                    case 0:
                        SetAttribute(ConsoleAttribute.CLEAR);
                        foregroundColor = _defaultFg;
                        backgroundColor = _defaultBg;
                        break;
                    case 1:
                        SetAttribute(ConsoleAttribute.Bright);
                        break;
                    case 2:
                        SetAttribute(ConsoleAttribute.Dim);
                        break;
                    case 4:
                        SetAttribute(ConsoleAttribute.Underscore);
                        break;
                    case 5:
                        SetAttribute(ConsoleAttribute.Blink);
                        break;
                    case 7:
                        SetAttribute(ConsoleAttribute.Reverse);
                        break;
                    case 8:
                        SetAttribute(ConsoleAttribute.Hidden);
                        break;
                    case 39:
                        foregroundColor = _defaultFg;
                        break;
                    case 49:
                        backgroundColor = _defaultBg;
                        break;
                    default:
                        // 30-37 normal fg, 40-47 normal bg, 90-97 bright fg, 100-107 bright bg.
                        if (code >= 30 && code <= 37)
                            foregroundColor = AnsiPalette[code - 30];
                        else if (code >= 40 && code <= 47)
                            backgroundColor = AnsiPalette[code - 40];
                        else if (code >= 90 && code <= 97)
                            foregroundColor = AnsiPalette[code - 90 + 8];
                        else if (code >= 100 && code <= 107)
                            backgroundColor = AnsiPalette[code - 100 + 8];
                        break;
                }
            }
        }

        /// <inheritdoc/>
        protected override void ProcessCharacterInEscapeMode(char c)
        {
            // VT52-style ESC<char> sequences — none currently implemented.
        }

        /// <inheritdoc/>
        internal override void HandleCSISequenceError(List<int> parameters, string intermediateChars, char c)
        {
            // Swallow malformed escape sequences silently.
        }
    }
}
