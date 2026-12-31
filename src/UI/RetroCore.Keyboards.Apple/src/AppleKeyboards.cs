//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;

namespace RetroCore.Keyboards.Apple
{
    /// <summary>
    /// Authored virtual-keyboard layouts for the Apple family.
    /// </summary>
    /// <remarks>
    /// Apple machines latch a single ASCII byte (no scanned matrix), so the on-screen keyboard is
    /// authored here from the real hardware. The Apple II layout below follows the Apple II / II+
    /// keyboard: upper-case only, the <c>1!</c> … <c>-=</c> number row, the <c>P</c>=@ / <c>N</c>=^
    /// / <c>M</c>=] shifted letters, CTRL forming control codes, and the two cursor arrows. CTRL
    /// holds the host Ctrl key while latched so CTRL-C breaks BASIC; letter keys carry a Ctrl output
    /// so the machine forms the control character.
    /// </remarks>
    public static class AppleKeyboards
    {
        /// <summary>
        /// Builds the Apple II / II+ keyboard layout.
        /// </summary>
        /// <returns>
        /// The Apple II keyboard as a <see cref="KeyboardLayout"/>.
        /// </returns>
        public static KeyboardLayout AppleII()
        {
            KeyboardLayoutBuilder b = new KeyboardLayoutBuilder("appleii", "Apple II");
            b.Section("main");

            // Number row: digit unshifted, symbol shifted. RESET sits at the top-right.
            b.Row();
            b.CharShift('1', '!');
            b.CharShift('2', '"');
            b.CharShift('3', '#');
            b.CharShift('4', '$');
            b.CharShift('5', '%');
            b.CharShift('6', '&');
            b.CharShift('7', '\'');
            b.CharShift('8', '(');
            b.CharShift('9', ')');
            b.Char('0');
            b.CharShift(':', '*');
            b.CharShift('-', '=');
            // RESET is a hardware line, not an ASCII key — present for fidelity, not yet wired.
            b.Rich(1.5, KeyCategory.Special, KeyRenderMode.Text, KeyModifier.None, null,
                new[] { new KeyLegend("RESET", LegendPosition.Center) }, System.Array.Empty<KeyOutput>());

            // Top letter row.
            b.Row();
            b.Special("ESC", HostKey.Escape, 1.5, KeyCategory.System);
            Letter(b, 'Q', HostKey.Q);
            Letter(b, 'W', HostKey.W);
            Letter(b, 'E', HostKey.E);
            Letter(b, 'R', HostKey.R);
            Letter(b, 'T', HostKey.T);
            Letter(b, 'Y', HostKey.Y);
            Letter(b, 'U', HostKey.U);
            Letter(b, 'I', HostKey.I);
            Letter(b, 'O', HostKey.O);
            LetterShift(b, 'P', '@', HostKey.P);
            // REPT auto-repeats on the real machine — no character of its own.
            b.Rich(1.0, KeyCategory.System, KeyRenderMode.Text, KeyModifier.None, null,
                new[] { new KeyLegend("REPT", LegendPosition.Center) }, System.Array.Empty<KeyOutput>());
            b.Special("RETURN", HostKey.Return, 1.5);

            // Home letter row.
            b.Row(0.25);
            b.Mod("CTRL", KeyModifier.Ctrl, HostKey.LeftCtrl, 1.75);
            Letter(b, 'A', HostKey.A);
            Letter(b, 'S', HostKey.S);
            Letter(b, 'D', HostKey.D);
            Letter(b, 'F', HostKey.F);
            Letter(b, 'G', HostKey.G);
            Letter(b, 'H', HostKey.H);
            Letter(b, 'J', HostKey.J);
            Letter(b, 'K', HostKey.K);
            Letter(b, 'L', HostKey.L);
            b.CharShift(';', '+');
            b.Special("←", HostKey.Left);
            b.Special("→", HostKey.Right);

            // Bottom letter row.
            b.Row(0.5);
            b.Mod("SHIFT", KeyModifier.Shift, 2.25);
            Letter(b, 'Z', HostKey.Z);
            Letter(b, 'X', HostKey.X);
            Letter(b, 'C', HostKey.C);
            Letter(b, 'V', HostKey.V);
            Letter(b, 'B', HostKey.B);
            LetterShift(b, 'N', '^', HostKey.N);
            LetterShift(b, 'M', ']', HostKey.M);
            b.CharShift(',', '<');
            b.CharShift('.', '>');
            b.CharShift('/', '?');
            b.Mod("SHIFT", KeyModifier.Shift, 2.25);

            // Space bar.
            b.Row(2.5);
            b.Rich(8.0, KeyCategory.System, KeyRenderMode.Text, KeyModifier.None, null,
                new[] { new KeyLegend("SPACE", LegendPosition.Center) }, new[] { KeyOutput.Char(' ') });

            // Places, widths, print and the brown of the keys are measured on the photograph
            // "Apple II Plus.jpg" of Wikimedia Commons. It has no sign above the M.
            return new KeyTops(b.Build(), "#372D23")
                .Row(0, 0.5, "1 2 3 4 5 6 7 8 9 0 : - RESET")
                .Row(1, 0, "ESC Q W E R T Y U I O P REPT").Key("RETURN", 1, 12, 1.5)
                .Row(2, 0.25, "CTRL A S D F").Key("G", 2, 5.25, print: "BELL\nG").Row(2, 6.25, "H J K L ; ← →")
                .Key("SHIFT", 3, 0.25, 1.5).Row(3, 1.75, "Z X C V B N").Key("M", 3, 7.75, print: "M").Row(3, 8.75, ", . /")
                    .Key("SHIFT", 3, 11.75, 1.5)
                .Key("SPACE", 4, 2.75, 8, print: string.Empty)
                .Look(new KeyboardLook("#ADA68E", KeyLettering.Engraved))
                .Build();
        }

        /// <summary>
        /// Builds the Apple //e keyboard layout — the "more advanced" keyboard:
        /// full ASCII with lowercase, Caps Lock, Tab, Delete, all four arrows, the
        /// Open-Apple / Solid-Apple keys (game push-buttons 0 / 1), and the
        /// numeric keypad of the //e Platinum.
        /// </summary>
        /// <returns>The Apple //e keyboard as a <see cref="KeyboardLayout"/>.</returns>
        public static KeyboardLayout AppleIIe()
        {
            KeyboardLayoutBuilder b = new KeyboardLayoutBuilder("appleiie", "Apple //e");
            b.Section("main");

            // Number row — //e uses the standard ASCII symbol row (2=@, 6=^, 7=&, 8=*).
            b.Row();
            b.Special("ESC", HostKey.Escape, 1.0, KeyCategory.System);
            b.CharShift('1', '!');
            b.CharShift('2', '@');
            b.CharShift('3', '#');
            b.CharShift('4', '$');
            b.CharShift('5', '%');
            b.CharShift('6', '^');
            b.CharShift('7', '&');
            b.CharShift('8', '*');
            b.CharShift('9', '(');
            b.CharShift('0', ')');
            b.CharShift('-', '_');
            b.CharShift('=', '+');
            b.Special("DELETE", HostKey.Delete, 1.5, KeyCategory.System);

            // Top letter row + brackets / backslash.
            b.Row();
            b.Special("TAB", HostKey.Tab, 1.5, KeyCategory.System);
            LetterIIe(b, 'Q', HostKey.Q);
            LetterIIe(b, 'W', HostKey.W);
            LetterIIe(b, 'E', HostKey.E);
            LetterIIe(b, 'R', HostKey.R);
            LetterIIe(b, 'T', HostKey.T);
            LetterIIe(b, 'Y', HostKey.Y);
            LetterIIe(b, 'U', HostKey.U);
            LetterIIe(b, 'I', HostKey.I);
            LetterIIe(b, 'O', HostKey.O);
            LetterIIe(b, 'P', HostKey.P);
            b.CharShift('[', '{');
            b.CharShift(']', '}');
            b.CharShift('\\', '|');

            // Home row — Caps Lock latches uppercase on the //e.
            b.Row(0.25);
            b.Special("CAPS", HostKey.CapsLock, 1.75, KeyCategory.System);
            LetterIIe(b, 'A', HostKey.A);
            LetterIIe(b, 'S', HostKey.S);
            LetterIIe(b, 'D', HostKey.D);
            LetterIIe(b, 'F', HostKey.F);
            LetterIIe(b, 'G', HostKey.G);
            LetterIIe(b, 'H', HostKey.H);
            LetterIIe(b, 'J', HostKey.J);
            LetterIIe(b, 'K', HostKey.K);
            LetterIIe(b, 'L', HostKey.L);
            b.CharShift(';', ':');
            b.CharShift('\'', '"');
            b.Special("RETURN", HostKey.Return, 1.75);

            // Bottom letter row.
            b.Row(0.5);
            b.Mod("SHIFT", KeyModifier.Shift, 2.25);
            LetterIIe(b, 'Z', HostKey.Z);
            LetterIIe(b, 'X', HostKey.X);
            LetterIIe(b, 'C', HostKey.C);
            LetterIIe(b, 'V', HostKey.V);
            LetterIIe(b, 'B', HostKey.B);
            LetterIIe(b, 'N', HostKey.N);
            LetterIIe(b, 'M', HostKey.M);
            b.CharShift(',', '<');
            b.CharShift('.', '>');
            b.CharShift('/', '?');
            b.Mod("SHIFT", KeyModifier.Shift, 2.25);

            // Bottom row — Open-Apple, Space, Solid-Apple, and the four arrows.
            b.Row(2.5);
            b.Mod("CTRL", KeyModifier.Ctrl, HostKey.LeftCtrl, 1.5);
            b.Special("OA", HostKey.LeftAlt, 1.25, KeyCategory.System);    // Open-Apple = PB0
            b.Rich(5.0, KeyCategory.System, KeyRenderMode.Text, KeyModifier.None, null,
                new[] { new KeyLegend("SPACE", LegendPosition.Center) }, new[] { KeyOutput.Char(' ') });
            b.Special("SA", HostKey.RightAlt, 1.25, KeyCategory.System);   // Solid-Apple = PB1
            b.CharShift('`', '~');
            b.Special("←", HostKey.Left);
            b.Special("↓", HostKey.Down);
            b.Special("↑", HostKey.Up);
            b.Special("→", HostKey.Right);
            // RESET is a hardware line, not an ASCII key — present for fidelity, not yet wired.
            b.Rich(1.0, KeyCategory.Special, KeyRenderMode.Text, KeyModifier.None, null,
                new[] { new KeyLegend("RESET", LegendPosition.Center) }, System.Array.Empty<KeyOutput>());

            // Numeric keypad (//e Platinum) — a separate section placed to the RIGHT of the main
            // keyboard via its origin column (sections are positioned independently on the canvas).
            // The keypad keys emit the same ASCII as the main row (there is no distinct keypad code
            // on the //e), so each is a plain Char; ENTER maps to RETURN.
            b.Section("keypad", 0, 15.5);
            b.Row();
            b.Char('7');
            b.Char('8');
            b.Char('9');
            b.Char('/');
            b.Row();
            b.Char('4');
            b.Char('5');
            b.Char('6');
            b.Char('*');
            b.Row();
            b.Char('1');
            b.Char('2');
            b.Char('3');
            b.Char('-');
            b.Row();
            b.Char('0');
            b.Char('.');
            b.Special("⏎", HostKey.Return);
            b.Char('+');
            b.Special("ESC", HostKey.Escape, 1.0, KeyCategory.System);
            b.Char('=');

            return PlaceIIe(b.Build());
        }

        // Places and widths of the Apple //e Platinum, measured on the photograph "Apple Platinum IIe.jpg"
        // of the English Wikipedia: grey keys with dark print. That machine is a British one with the pound
        // sign on the 3; the keyboard here is the American one with the number sign.
        private static KeyboardLayout PlaceIIe(KeyboardLayout layout)
        {
            const double Main = 0.9;     // below the small RESET key
            const double Keypad = 15.25;
            return new KeyTops(layout, "#B0ADA9")
                .Key("RESET", 0, 0.5, 1, 0.7, print: "Reset")
                .Key("ESC", Main, 0, print: "Esc").Row(Main, 1, "1 2 3 4 5 6 7 8 9 0 - =").Key("DELETE", Main, 13, 1.5, print: "Delete")
                .Key("TAB", Main + 1, 0, 1.5, print: "Tab").Row(Main + 1, 1.5, "Q W E R T Y U I O P [ ]")
                    .Key("RETURN", Main + 1, 12.75, 1.75, 2, print: "Return", shape: new KeyShape(KeyCorner.TopLeft, 0.75, 1))
                .Key("CTRL", Main + 2, 0, 1.75, print: "Control").Row(Main + 2, 1.75, "A S D F G H J K L ; '")
                .Key("SHIFT", Main + 3, 0, 2.25, print: "Shift").Row(Main + 3, 2.25, "Z X C V B N M , . /")
                    .Key("SHIFT", Main + 3, 12.25, 2.25, print: "Shift")
                .Key("CAPS", Main + 4, 0, print: "Caps\nLock").Key("SA", Main + 4, 1, print: "Option")
                    .Key("OA", Main + 4, 2, 1.75, print: "Apple").Key("\\", Main + 4, 3.75).Key("SPACE", Main + 4, 4.75, 4.75, print: string.Empty)
                    .Row(Main + 4, 9.5, "` ← → ↓ ↑")
                .Key("ESC", Main, Keypad, print: "Esc").Row(Main, Keypad + 1, "= / *")
                .Row(Main + 1, Keypad, "7 8 9 +").Row(Main + 2, Keypad, "4 5 6 -").Row(Main + 3, Keypad, "1 2 3")
                    .Key("⏎", Main + 3, Keypad + 3, 1, 2, print: "Enter")
                .Key("0", Main + 4, Keypad, 2).Key(".", Main + 4, Keypad + 2)
                .Look(new KeyboardLook("#BDB7AB", KeyLettering.Plain) { PrintAtTopLeft = true })
                .Build();
        }

        /// <summary>Adds a //e letter key: lowercase unshifted, uppercase shifted, and a control code under Ctrl.</summary>
        private static void LetterIIe(KeyboardLayoutBuilder b, char upper, HostKey key)
        {
            char lower = (char)(upper + 0x20);
            KeyLegend[] legends = { new KeyLegend(upper.ToString(), LegendPosition.Center) };
            KeyOutput[] outputs =
            {
                KeyOutput.Char(lower),
                KeyOutput.Char(upper, KeyModifier.Shift),
                KeyOutput.Host(key, KeyModifier.Ctrl),
            };
            b.Rich(1.0, KeyCategory.Alphanumeric, KeyRenderMode.Text, KeyModifier.None, null, legends, outputs);
        }

        /// <summary>
        /// Adds an upper-case letter key that also forms a control character when Ctrl is held.
        /// </summary>
        /// <param name="b">
        /// The layout builder.
        /// </param>
        /// <param name="upper">
        /// The upper-case letter on the key cap and sent unshifted.
        /// </param>
        /// <param name="key">
        /// The host key used to form the control character under Ctrl.
        /// </param>
        private static void Letter(KeyboardLayoutBuilder b, char upper, HostKey key)
        {
            KeyLegend[] legends = { new KeyLegend(upper.ToString(), LegendPosition.Center) };
            KeyOutput[] outputs =
            {
                KeyOutput.Char(upper),
                KeyOutput.Host(key, KeyModifier.Ctrl),
            };
            b.Rich(1.0, KeyCategory.Alphanumeric, KeyRenderMode.Text, KeyModifier.None, null, legends, outputs);
        }

        /// <summary>
        /// Adds an upper-case letter key with a shifted symbol (Apple II P=@, N=^, M=]).
        /// </summary>
        /// <param name="b">
        /// The layout builder.
        /// </param>
        /// <param name="upper">
        /// The upper-case letter on the key cap and sent unshifted.
        /// </param>
        /// <param name="shifted">
        /// The symbol sent when Shift is held.
        /// </param>
        /// <param name="key">
        /// The host key used to form the control character under Ctrl.
        /// </param>
        private static void LetterShift(KeyboardLayoutBuilder b, char upper, char shifted, HostKey key)
        {
            KeyLegend[] legends =
            {
                new KeyLegend(shifted.ToString(), LegendPosition.Top, KeyModifier.Shift, LegendStyle.Small),
                new KeyLegend(upper.ToString(), LegendPosition.Center),
            };
            KeyOutput[] outputs =
            {
                KeyOutput.Char(upper),
                KeyOutput.Char(shifted, KeyModifier.Shift),
                KeyOutput.Host(key, KeyModifier.Ctrl),
            };
            b.Rich(1.0, KeyCategory.Alphanumeric, KeyRenderMode.Text, KeyModifier.None, null, legends, outputs);
        }
    }
}
