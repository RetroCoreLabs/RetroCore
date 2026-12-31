//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using Avalonia.Input;

using RetroCore.Abstractions.Input;

namespace RetroCore.Desktop.Input
{
    /// <summary>
    /// Translates Avalonia <see cref="Key"/> values into the UI-neutral <see cref="HostKey"/>.
    /// </summary>
    /// <remarks>
    /// Parallels the SDL3 host's <c>Sdl3KeyTranslation</c>: it maps the physical key only. The
    /// layout-correct character for printable keys arrives separately through Avalonia's
    /// <c>TextInput</c> event, so printable keys here exist mainly so the host can classify and
    /// suppress them (and so matrix machines in raw mode still get the physical key). Keys with no
    /// meaningful mapping return <see cref="HostKey.None"/>.
    /// </remarks>
    public static class AvaloniaKeyMap
    {
        /// <summary>
        /// Maps an Avalonia key to its host-neutral equivalent.
        /// </summary>
        /// <param name="key">
        /// The Avalonia physical key.
        /// </param>
        /// <param name="physical">
        /// The physical key, which tells the keypad Enter from the big Enter; None when unknown.
        /// </param>
        /// <returns>
        /// The matching <see cref="HostKey"/>, or <see cref="HostKey.None"/> when unmapped.
        /// </returns>
        public static HostKey Translate(Key key, PhysicalKey physical)
        {
            // Avalonia gives both Enter keys as Key.Enter; only the physical key tells the keypad
            // Enter apart. It goes on as its own key, and MachineInputHelper.MachineKeyFor gives a
            // machine whose key list does not claim it the big Enter (Ronny, 2026-12-09).
            if (key == Key.Enter && physical == PhysicalKey.NumPadEnter)
            {
                return HostKey.NumPadEnter;
            }
            return Translate(key);
        }

        /// <summary>
        /// Translates an Avalonia key to a <see cref="HostKey"/> without the physical key, so both
        /// Enter keys give <see cref="HostKey.Return"/>.
        /// </summary>
        /// <param name="key">
        /// The Avalonia key.
        /// </param>
        /// <returns>
        /// The matching <see cref="HostKey"/>, or <see cref="HostKey.None"/> when unmapped.
        /// </returns>
        public static HostKey Translate(Key key)
        {
            switch (key)
            {
                // Letters — Avalonia Key.A..Z line up with HostKey.A..Z.
                case Key.A: return HostKey.A;
                case Key.B: return HostKey.B;
                case Key.C: return HostKey.C;
                case Key.D: return HostKey.D;
                case Key.E: return HostKey.E;
                case Key.F: return HostKey.F;
                case Key.G: return HostKey.G;
                case Key.H: return HostKey.H;
                case Key.I: return HostKey.I;
                case Key.J: return HostKey.J;
                case Key.K: return HostKey.K;
                case Key.L: return HostKey.L;
                case Key.M: return HostKey.M;
                case Key.N: return HostKey.N;
                case Key.O: return HostKey.O;
                case Key.P: return HostKey.P;
                case Key.Q: return HostKey.Q;
                case Key.R: return HostKey.R;
                case Key.S: return HostKey.S;
                case Key.T: return HostKey.T;
                case Key.U: return HostKey.U;
                case Key.V: return HostKey.V;
                case Key.W: return HostKey.W;
                case Key.X: return HostKey.X;
                case Key.Y: return HostKey.Y;
                case Key.Z: return HostKey.Z;

                // Top-row digits.
                case Key.D0: return HostKey.D0;
                case Key.D1: return HostKey.D1;
                case Key.D2: return HostKey.D2;
                case Key.D3: return HostKey.D3;
                case Key.D4: return HostKey.D4;
                case Key.D5: return HostKey.D5;
                case Key.D6: return HostKey.D6;
                case Key.D7: return HostKey.D7;
                case Key.D8: return HostKey.D8;
                case Key.D9: return HostKey.D9;

                // Numeric keypad.
                case Key.NumPad0: return HostKey.NumPad0;
                case Key.NumPad1: return HostKey.NumPad1;
                case Key.NumPad2: return HostKey.NumPad2;
                case Key.NumPad3: return HostKey.NumPad3;
                case Key.NumPad4: return HostKey.NumPad4;
                case Key.NumPad5: return HostKey.NumPad5;
                case Key.NumPad6: return HostKey.NumPad6;
                case Key.NumPad7: return HostKey.NumPad7;
                case Key.NumPad8: return HostKey.NumPad8;
                case Key.NumPad9: return HostKey.NumPad9;
                case Key.Add: return HostKey.Add;
                case Key.Subtract: return HostKey.Subtract;
                case Key.Multiply: return HostKey.Multiply;
                case Key.Divide: return HostKey.Divide;
                case Key.Decimal: return HostKey.Decimal;

                // Editing / navigation.
                case Key.Escape: return HostKey.Escape;
                case Key.Tab: return HostKey.Tab;
                case Key.Back: return HostKey.Back;
                case Key.Enter: return HostKey.Return;
                case Key.Space: return HostKey.Space;
                case Key.Left: return HostKey.Left;
                case Key.Right: return HostKey.Right;
                case Key.Up: return HostKey.Up;
                case Key.Down: return HostKey.Down;
                case Key.Home: return HostKey.Home;
                case Key.End: return HostKey.End;
                case Key.PageUp: return HostKey.PageUp;
                case Key.PageDown: return HostKey.PageDown;
                case Key.Insert: return HostKey.Insert;
                case Key.Delete: return HostKey.Delete;

                // Locks.
                case Key.CapsLock: return HostKey.CapsLock;
                case Key.NumLock: return HostKey.NumLock;
                case Key.Scroll: return HostKey.Scroll;

                // Pause/Break is one key; with Ctrl it reports itself as Cancel. The machines take it as
                // their BREAK or RESET key.
                case Key.Pause: return HostKey.Pause;
                case Key.Cancel: return HostKey.Pause;

                // Modifiers.
                case Key.LeftShift: return HostKey.LeftShift;
                case Key.RightShift: return HostKey.RightShift;
                case Key.LeftCtrl: return HostKey.LeftCtrl;
                case Key.RightCtrl: return HostKey.RightCtrl;
                case Key.LeftAlt: return HostKey.LeftAlt;
                case Key.RightAlt: return HostKey.RightAlt;
                case Key.LWin: return HostKey.LWin;
                case Key.RWin: return HostKey.RWin;
                case Key.Apps: return HostKey.Apps;

                // Function keys.
                case Key.F1: return HostKey.F1;
                case Key.F2: return HostKey.F2;
                case Key.F3: return HostKey.F3;
                case Key.F4: return HostKey.F4;
                case Key.F5: return HostKey.F5;
                case Key.F6: return HostKey.F6;
                case Key.F7: return HostKey.F7;
                case Key.F8: return HostKey.F8;
                case Key.F9: return HostKey.F9;
                case Key.F10: return HostKey.F10;
                case Key.F11: return HostKey.F11;
                case Key.F12: return HostKey.F12;

                // OEM punctuation — mapped to the standard Windows OEM slots so the host can
                // classify them as char-producing (suppressed in text mode; the layout-correct
                // character arrives via TextInput).
                case Key.OemPlus: return HostKey.OemPlus;
                case Key.OemMinus: return HostKey.OemMinus;
                case Key.OemComma: return HostKey.OemComma;
                case Key.OemPeriod: return HostKey.OemPeriod;
                case Key.OemSemicolon: return HostKey.Oem1;
                case Key.OemQuestion: return HostKey.Oem2;
                case Key.OemTilde: return HostKey.Oem3;
                case Key.OemOpenBrackets: return HostKey.Oem4;
                case Key.OemPipe: return HostKey.Oem5;
                case Key.OemCloseBrackets: return HostKey.Oem6;
                case Key.OemQuotes: return HostKey.Oem7;
                case Key.OemBackslash: return HostKey.Oem102;

                default:
                    return HostKey.None;
            }
        }
    }
}
