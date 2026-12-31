//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;

namespace RetroCore.Hosting.Machines.Wasm
{
    /// <summary>
    /// Translates a browser <c>KeyboardEvent.code</c> (the layout-independent physical-key identifier)
    /// into the UI-neutral <see cref="HostKey"/>.
    /// </summary>
    /// <remarks>
    /// The WASM sibling of <c>Sdl3KeyTranslation</c> / <c>AvaloniaKeyMap</c>: it maps the physical key
    /// position only. We key off <c>event.code</c> (e.g. <c>"KeyA"</c>, <c>"Digit1"</c>, <c>"ArrowUp"</c>)
    /// rather than <c>event.key</c> because <c>code</c> is stable regardless of the user's OS keyboard
    /// layout — matching how the desktop hosts map physical keys into a machine's matrix keyboard. Codes
    /// with no meaningful machine key return <see cref="HostKey.None"/>.
    /// </remarks>
    public static class BrowserKeyMap
    {
        /// <summary>
        /// Maps a browser <c>KeyboardEvent.code</c> to its host-neutral equivalent.
        /// </summary>
        /// <param name="code">The DOM <c>KeyboardEvent.code</c> string.</param>
        /// <returns>The matching <see cref="HostKey"/>, or <see cref="HostKey.None"/> when unmapped.</returns>
        public static HostKey Translate(string code)
        {
            switch (code)
            {
                // Letters — "KeyA".."KeyZ".
                case "KeyA": return HostKey.A;
                case "KeyB": return HostKey.B;
                case "KeyC": return HostKey.C;
                case "KeyD": return HostKey.D;
                case "KeyE": return HostKey.E;
                case "KeyF": return HostKey.F;
                case "KeyG": return HostKey.G;
                case "KeyH": return HostKey.H;
                case "KeyI": return HostKey.I;
                case "KeyJ": return HostKey.J;
                case "KeyK": return HostKey.K;
                case "KeyL": return HostKey.L;
                case "KeyM": return HostKey.M;
                case "KeyN": return HostKey.N;
                case "KeyO": return HostKey.O;
                case "KeyP": return HostKey.P;
                case "KeyQ": return HostKey.Q;
                case "KeyR": return HostKey.R;
                case "KeyS": return HostKey.S;
                case "KeyT": return HostKey.T;
                case "KeyU": return HostKey.U;
                case "KeyV": return HostKey.V;
                case "KeyW": return HostKey.W;
                case "KeyX": return HostKey.X;
                case "KeyY": return HostKey.Y;
                case "KeyZ": return HostKey.Z;

                // Number row — "Digit0".."Digit9".
                case "Digit0": return HostKey.D0;
                case "Digit1": return HostKey.D1;
                case "Digit2": return HostKey.D2;
                case "Digit3": return HostKey.D3;
                case "Digit4": return HostKey.D4;
                case "Digit5": return HostKey.D5;
                case "Digit6": return HostKey.D6;
                case "Digit7": return HostKey.D7;
                case "Digit8": return HostKey.D8;
                case "Digit9": return HostKey.D9;

                // Whitespace / editing.
                case "Enter": return HostKey.Return;
                case "Space": return HostKey.Space;
                case "Backspace": return HostKey.Back;
                case "Tab": return HostKey.Tab;
                case "Escape": return HostKey.Escape;
                case "Delete": return HostKey.Delete;
                case "Insert": return HostKey.Insert;

                // Navigation cluster.
                case "ArrowLeft": return HostKey.Left;
                case "ArrowUp": return HostKey.Up;
                case "ArrowRight": return HostKey.Right;
                case "ArrowDown": return HostKey.Down;
                case "Home": return HostKey.Home;
                case "End": return HostKey.End;
                case "PageUp": return HostKey.PageUp;
                case "PageDown": return HostKey.PageDown;

                // Modifiers.
                case "ShiftLeft": return HostKey.LeftShift;
                case "ShiftRight": return HostKey.RightShift;
                case "ControlLeft": return HostKey.LeftCtrl;
                case "ControlRight": return HostKey.RightCtrl;
                case "AltLeft": return HostKey.LeftAlt;
                case "AltRight": return HostKey.RightAlt;
                case "CapsLock": return HostKey.CapsLock;

                // Punctuation (ANSI physical positions; the machine's matrix decides the produced glyph).
                case "Minus": return HostKey.OemMinus;
                case "Equal": return HostKey.OemPlus;
                case "BracketLeft": return HostKey.Oem4;
                case "BracketRight": return HostKey.Oem6;
                case "Backslash": return HostKey.Oem5;
                case "Semicolon": return HostKey.Oem1;
                case "Quote": return HostKey.Oem7;
                case "Backquote": return HostKey.Oem3;
                case "Comma": return HostKey.OemComma;
                case "Period": return HostKey.OemPeriod;
                case "Slash": return HostKey.Oem2;
                case "IntlBackslash": return HostKey.Oem102;

                // Function row.
                case "F1": return HostKey.F1;
                case "F2": return HostKey.F2;
                case "F3": return HostKey.F3;
                case "F4": return HostKey.F4;
                case "F5": return HostKey.F5;
                case "F6": return HostKey.F6;
                case "F7": return HostKey.F7;
                case "F8": return HostKey.F8;
                case "F9": return HostKey.F9;
                case "F10": return HostKey.F10;
                case "F11": return HostKey.F11;
                case "F12": return HostKey.F12;

                // Numeric keypad.
                case "Numpad0": return HostKey.NumPad0;
                case "Numpad1": return HostKey.NumPad1;
                case "Numpad2": return HostKey.NumPad2;
                case "Numpad3": return HostKey.NumPad3;
                case "Numpad4": return HostKey.NumPad4;
                case "Numpad5": return HostKey.NumPad5;
                case "Numpad6": return HostKey.NumPad6;
                case "Numpad7": return HostKey.NumPad7;
                case "Numpad8": return HostKey.NumPad8;
                case "Numpad9": return HostKey.NumPad9;
                case "NumpadEnter": return HostKey.NumPadEnter;
                case "NumpadAdd": return HostKey.Add;
                case "NumpadSubtract": return HostKey.Subtract;
                case "NumpadMultiply": return HostKey.Multiply;
                case "NumpadDivide": return HostKey.Divide;
                case "NumpadDecimal": return HostKey.Decimal;

                default: return HostKey.None;
            }
        }
    }
}
