//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.TdvFamily;

namespace RetroCore.Machines.TDV2215
{
    /// <summary>
    /// The on-screen picture of the TDV-2200 series keyboard with layout 129903 (item no. 4076):
    /// every key where it sits, with the codes the keyboard's own table sends for it.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources</b></para>
    /// The codes and the key positions are the manufacturer's table, "Keyboard Layout-Definitions
    /// 961299 -3-.txt" (layout code 129903) in the Tandberg ROM archive: each key is named by a row
    /// letter (G at the top, then E, D, C, B and A for the main block; G to A for the two clusters
    /// on the right) and a column number, 0 to 14 in the main block, 47 to 49 in the editing
    /// cluster, 50 to 54 in the keypad. The widths and the caps are from a photograph of a TDV-2200
    /// keyboard: the main block's function row, the four typing rows and the space bar; a 3 x 7
    /// editing cluster; a 5 x 7 keypad with a column of blank keys on its left.
    /// <para><b>What a key sends</b></para>
    /// Every key sends one key code, through <see cref="TdvKeyboardBase.SendKeyCode"/>: the table's
    /// normal code, its shift code when SHIFT or LOCK is latched, its control code when CTRL is.
    /// A key that has no code in the table (CLEAR, CAPS, the three blank keys at the left edge,
    /// two blank keys on the keypad) sends nothing. Blank caps that do have a code show the code in
    /// hex, so a key that does something is not a mystery. LINE is the local/line toggle inside the
    /// keyboard and sends nothing by itself; with SHIFT it sends MODE (0xF8), which is also what
    /// the MODE key on the keypad sends, and MODE twice opens the setup menu.
    /// <para><b>Modifiers</b></para>
    /// SHIFT (both), LOCK and CTRL latch on the on-screen keyboard and also hold the matching host
    /// key down on the machine, so the physical keyboard is shifted with them. CAPS is a letters-only
    /// shift inside the real keyboard; it is drawn and does nothing, rather than shifting the digits
    /// too.
    /// </remarks>
    public static class TdvKeyboardLayout
    {
        /// <summary>
        /// The layout id the host shows.
        /// </summary>
        public const string Id = "tdv2215-129903";

        /// <summary>
        /// Width of a key in the function row, which spans sixteen key units with fifteen keys.
        /// </summary>
        public const double FunctionKeyWidth = 16.0 / 15.0;

        /// <summary>
        /// Column of the editing cluster's origin, in key units.
        /// </summary>
        public const double EditingClusterColumn = 16.75;

        /// <summary>
        /// Column of the keypad's origin, in key units.
        /// </summary>
        public const double KeypadColumn = 20.5;

        /// <summary>
        /// Rows G, E, D, C, B and A of the main block. Row F (1) exists only in the two clusters.
        /// </summary>
        private const double RowG = 0, RowF = 1, RowE = 2, RowD = 3, RowC = 4, RowB = 5, RowA = 6;

        /// <summary>
        /// Builds the layout.
        /// </summary>
        /// <returns>
        /// Three sections: the main block, the editing cluster and the keypad.
        /// </returns>
        public static KeyboardLayout Build()
        {
            List<KeyDefinition> main = new List<KeyDefinition>(72);
            List<KeyDefinition> editing = new List<KeyDefinition>(21);
            List<KeyDefinition> keypad = new List<KeyDefinition>(33);

            // Row G: a blank key, P1..P8, three blank keys around DEL CHAR, then CLEAR and LINE.
            main.Add(Blank(RowG, 0 * FunctionKeyWidth, FunctionKeyWidth, 0x0F, ctrl: 0x80));
            for (int i = 0; i < 8; i++)
            {
                main.Add(Programmable(RowG, (1 + i) * FunctionKeyWidth, i));
            }
            main.Add(Blank(RowG, 9 * FunctionKeyWidth, FunctionKeyWidth, 0x0E, ctrl: 0xBD));
            main.Add(Blank(RowG, 10 * FunctionKeyWidth, FunctionKeyWidth, 0x02, ctrl: 0xBC));
            main.Add(Coded(RowG, 11 * FunctionKeyWidth, FunctionKeyWidth, "DEL CHAR", KeyCategory.Special, 0x01, ctrl: 0xC0));
            main.Add(Blank(RowG, 12 * FunctionKeyWidth, FunctionKeyWidth, 0x03, ctrl: 0xB0));
            main.Add(Dead(RowG, 13 * FunctionKeyWidth, FunctionKeyWidth, "CLEAR"));
            main.Add(Coded(RowG, 14 * FunctionKeyWidth, FunctionKeyWidth, "LINE", KeyCategory.System, -1, shift: TdvKeyboard.KeyCodeMode));

            // Row E: a blank key, CAPS, the digits with their shifted symbols, + ?, @ `, Backspace, DEL.
            main.Add(Dead(RowE, 0, 1, string.Empty));
            main.Add(Dead(RowE, 1, 1, "CAPS"));
            main.Add(Symbol(RowE, 2, '1', '!', 0x31, 0x21));
            main.Add(Symbol(RowE, 3, '2', '"', 0x32, 0x22));
            main.Add(Symbol(RowE, 4, '3', '#', 0x33, 0x23));
            main.Add(Symbol(RowE, 5, '4', '$', 0x34, 0x24));
            main.Add(Symbol(RowE, 6, '5', '%', 0x35, 0x25));
            main.Add(Symbol(RowE, 7, '6', '&', 0x36, 0x26));
            main.Add(Symbol(RowE, 8, '7', '/', 0x37, 0x2F));
            main.Add(Symbol(RowE, 9, '8', '(', 0x38, 0x28));
            main.Add(Symbol(RowE, 10, '9', ')', 0x39, 0x29));
            main.Add(Symbol(RowE, 11, '0', '=', 0x30, 0x3D));
            main.Add(Symbol(RowE, 12, '+', '?', 0x2B, 0x3F));
            main.Add(Symbol(RowE, 13, '@', '`', 0x40, 0x60, ctrl: 0x00));
            main.Add(Coded(RowE, 14, 1, "←", KeyCategory.Special, 0x08));
            main.Add(Coded(RowE, 15, 1, "DEL", KeyCategory.Special, 0x7F));

            // Row D: a blank key, CTRL, the top letter row with Å, ^ and LF.
            main.Add(Dead(RowD, 0, 1, string.Empty));
            main.Add(Modifier(RowD, 1, 1, "CTRL", KeyModifier.Ctrl, HostKey.LeftCtrl));
            main.Add(Letter(RowD, 2, 'q'));
            main.Add(Letter(RowD, 3, 'w'));
            main.Add(Letter(RowD, 4, 'e'));
            main.Add(Letter(RowD, 5, 'r'));
            main.Add(Letter(RowD, 6, 't'));
            main.Add(Letter(RowD, 7, 'y'));
            main.Add(Letter(RowD, 8, 'u'));
            main.Add(Letter(RowD, 9, 'i'));
            main.Add(Letter(RowD, 10, 'o'));
            main.Add(Letter(RowD, 11, 'p'));
            // Å: codes 0x7D / 0x5D, where a 7-bit Norwegian character set keeps å and Å.
            main.Add(Symbol(RowD, 12, 'å', 'Å', 0x7D, 0x5D, ctrl: 0x1D));
            main.Add(Symbol(RowD, 13, '^', '|', 0x5E, 0x7E, ctrl: 0x1E));
            main.Add(Coded(RowD, 14, 1, "LF", KeyCategory.Special, 0x9A));

            // Row C: a blank key, LOCK, the home row with Ø, Æ, ' * and the tall CR key.
            main.Add(Dead(RowC, 0, 1, string.Empty));
            main.Add(Modifier(RowC, 1, 1, "LOCK", KeyModifier.Shift, HostKey.LeftShift));
            main.Add(Letter(RowC, 2, 'a'));
            main.Add(Letter(RowC, 3, 's'));
            main.Add(Letter(RowC, 4, 'd'));
            main.Add(Letter(RowC, 5, 'f'));
            main.Add(Letter(RowC, 6, 'g'));
            main.Add(Letter(RowC, 7, 'h'));
            main.Add(Letter(RowC, 8, 'j'));
            main.Add(Letter(RowC, 9, 'k'));
            main.Add(Letter(RowC, 10, 'l'));
            main.Add(Symbol(RowC, 11, 'ø', 'Ø', 0x7C, 0x5C, ctrl: 0x1C));
            main.Add(Symbol(RowC, 12, 'æ', 'Æ', 0x7B, 0x5B, ctrl: 0x1B));
            main.Add(Symbol(RowC, 13, '\'', '*', 0x27, 0x2A));
            main.Add(Coded(RowC, 14, 1.5, "CR", KeyCategory.Special, TdvKeyboard.KeyCodeReturn, height: 2));

            // Row B: SHIFT, < >, the bottom letter row, the three punctuation keys, SHIFT.
            main.Add(Modifier(RowB, 0, 1.5, "SHIFT", KeyModifier.Shift, HostKey.LeftShift));
            main.Add(Symbol(RowB, 1.5, '<', '>', 0x3C, 0x3E));
            main.Add(Letter(RowB, 2.5, 'z'));
            main.Add(Letter(RowB, 3.5, 'x'));
            main.Add(Letter(RowB, 4.5, 'c'));
            main.Add(Letter(RowB, 5.5, 'v'));
            main.Add(Letter(RowB, 6.5, 'b'));
            main.Add(Letter(RowB, 7.5, 'n'));
            main.Add(Letter(RowB, 8.5, 'm'));
            main.Add(Symbol(RowB, 9.5, ',', ';', 0x2C, 0x3B));
            main.Add(Symbol(RowB, 10.5, '.', ':', 0x2E, 0x3A));
            main.Add(Symbol(RowB, 11.5, '-', '_', 0x2D, 0x5F, ctrl: 0x1F));
            main.Add(Modifier(RowB, 12.5, 1.5, "SHIFT", KeyModifier.Shift, HostKey.RightShift));

            // Row A: the space bar.
            main.Add(Coded(RowA, 3, 8, string.Empty, KeyCategory.Alphanumeric, 0x20));

            // The editing cluster, columns 47..49 of the table.
            editing.Add(Coded(RowG, 0, 1, "ER LINE", KeyCategory.Special, 0x04, ctrl: 0x89));
            editing.Add(Blank(RowG, 1, 1, 0x10, ctrl: 0x8A));
            editing.Add(Coded(RowG, 2, 1, "ER PAGE", KeyCategory.Special, 0x19, ctrl: 0x8B));
            editing.Add(Blank(RowF, 0, 1, 0x09, ctrl: 0x8D));
            editing.Add(Blank(RowF, 1, 1, 0x11, ctrl: 0x8E));
            editing.Add(Blank(RowF, 2, 1, 0x14, ctrl: 0x8F));
            editing.Add(Blank(RowE, 0, 1, 0x1A, ctrl: 0x96));
            editing.Add(Blank(RowE, 1, 1, 0x12, ctrl: 0x97));
            editing.Add(Blank(RowE, 2, 1, 0x13, ctrl: 0x9C));
            editing.Add(Blank(RowD, 0, 1, 0x06, ctrl: 0x9D));
            editing.Add(Coded(RowD, 1, 1, "SI SO", KeyCategory.Special, 0x15, ctrl: 0xD7));
            editing.Add(Blank(RowD, 2, 1, 0x05, ctrl: 0xF2));
            editing.Add(Coded(RowC, 0, 1, "ROLL ↑", KeyCategory.Special, 0x0C, ctrl: 0xC6));
            editing.Add(Coded(RowC, 1, 1, "↑", KeyCategory.Special, 0xB1));
            editing.Add(Coded(RowC, 2, 1, "ROLL ↓", KeyCategory.Special, 0x17, ctrl: 0xC5));
            editing.Add(Coded(RowB, 0, 1, "←", KeyCategory.Special, 0xB4));
            editing.Add(Coded(RowB, 1, 1, "⌂", KeyCategory.Special, 0xB8));
            editing.Add(Coded(RowB, 2, 1, "→", KeyCategory.Special, 0xB3));
            editing.Add(Coded(RowA, 0, 1, "⇤", KeyCategory.Special, 0xCA, ctrl: 0xCA));
            editing.Add(Coded(RowA, 1, 1, "↓", KeyCategory.Special, 0xB2));
            editing.Add(Coded(RowA, 2, 1, "⇥", KeyCategory.Special, 0x09, ctrl: 0x99));

            // The keypad, columns 50..54 of the table: a column of blank keys, then the digits.
            keypad.Add(Blank(RowG, 0, 1, 0x80));
            keypad.Add(Blank(RowG, 1, 1, 0x16, ctrl: 0x8C));
            keypad.Add(Dead(RowG, 2, 1, string.Empty));
            keypad.Add(Coded(RowG, 3, 1, "MODE", KeyCategory.System, TdvKeyboard.KeyCodeMode, shift: TdvKeyboard.KeyCodeMode));
            keypad.Add(Coded(RowG, 4, 1, "BREAK", KeyCategory.System, 0xFE, shift: 0xF9, ctrl: 0xF4, colorKey: "break"));
            keypad.Add(Blank(RowF, 0, 1, 0x81));
            keypad.Add(Blank(RowF, 1, 1, 0x1E, ctrl: 0x90));
            keypad.Add(Blank(RowF, 2, 1, 0x1F, ctrl: 0x91));
            keypad.Add(Coded(RowF, 3, 1, "ESC", KeyCategory.Special, 0xDB));
            keypad.Add(Coded(RowF, 4, 1, "CSI", KeyCategory.Special, 0x9B, ctrl: 0x93));
            keypad.Add(Blank(RowE, 0, 1, 0x82));
            keypad.Add(Blank(RowE, 1, 1, 0xBF));
            keypad.Add(Blank(RowE, 2, 1, 0xBE));
            keypad.Add(Coded(RowE, 3, 1, "=", KeyCategory.Alphanumeric, 0x3D));
            keypad.Add(Coded(RowE, 4, 1, "+", KeyCategory.Alphanumeric, 0x2B));
            keypad.Add(Blank(RowD, 0, 1, 0x83));
            keypad.Add(Coded(RowD, 1, 1, "7", KeyCategory.Alphanumeric, 0xE7));
            keypad.Add(Coded(RowD, 2, 1, "8", KeyCategory.Alphanumeric, 0xE8));
            keypad.Add(Coded(RowD, 3, 1, "9", KeyCategory.Alphanumeric, 0xE9));
            keypad.Add(Coded(RowD, 4, 1, "SP", KeyCategory.Alphanumeric, 0xEC));
            keypad.Add(Blank(RowC, 0, 1, 0x84));
            keypad.Add(Coded(RowC, 1, 1, "4", KeyCategory.Alphanumeric, 0xE4));
            keypad.Add(Coded(RowC, 2, 1, "5", KeyCategory.Alphanumeric, 0xE5));
            keypad.Add(Coded(RowC, 3, 1, "6", KeyCategory.Alphanumeric, 0xE6));
            keypad.Add(Coded(RowC, 4, 1, "-", KeyCategory.Alphanumeric, 0xEA));
            keypad.Add(Blank(RowB, 0, 1, 0x85));
            keypad.Add(Coded(RowB, 1, 1, "1", KeyCategory.Alphanumeric, 0xE1));
            keypad.Add(Coded(RowB, 2, 1, "2", KeyCategory.Alphanumeric, 0xE2));
            keypad.Add(Coded(RowB, 3, 1, "3", KeyCategory.Alphanumeric, 0xE3));
            keypad.Add(Coded(RowB, 4, 1, "ENTER", KeyCategory.Special, TdvKeyboard.KeyCodeKeypadEnter, height: 2));
            keypad.Add(Blank(RowA, 0, 1, 0x86));
            keypad.Add(Coded(RowA, 1, 2, "0", KeyCategory.Alphanumeric, 0xE0));
            keypad.Add(Coded(RowA, 3, 1, ".", KeyCategory.Alphanumeric, 0xEB));

            KeyboardSection[] sections =
            {
                new KeyboardSection("Main", 0, 0, main),
                new KeyboardSection("Editing", 0, EditingClusterColumn, editing),
                new KeyboardSection("Keypad", 0, KeypadColumn, keypad),
            };
            return new KeyboardLayout(Id, "Tandberg TDV 2200 keyboard, layout 129903", sections);
        }

        /// <summary>
        /// A key with a printed name that sends a code, and optionally other codes with SHIFT and
        /// CTRL. A code of -1 means "none".
        /// </summary>
        private static KeyDefinition Coded(double row, double column, double width, string label, KeyCategory category,
            int normal, int shift = -1, int ctrl = -1, double height = 1, string? colorKey = null)
        {
            KeyLegend[] legends = label.Length == 0
                ? System.Array.Empty<KeyLegend>()
                : new[] { new KeyLegend(label, LegendPosition.Center) };
            return new KeyDefinition(row, column, width, height, category, KeyRenderMode.Text, colorKey,
                KeyModifier.None, legends, Outputs(normal, shift, ctrl), -1, -1);
        }

        /// <summary>
        /// A blank cap that sends a code: the code is printed small so the key is not a mystery.
        /// </summary>
        private static KeyDefinition Blank(double row, double column, double width, int normal, int ctrl = -1)
        {
            KeyLegend[] legends = { new KeyLegend(normal.ToString("X2"), LegendPosition.Center, KeyModifier.None, LegendStyle.Small) };
            return new KeyDefinition(row, column, width, 1, KeyCategory.Special, KeyRenderMode.Text, null,
                KeyModifier.None, legends, Outputs(normal, -1, ctrl), -1, -1);
        }

        /// <summary>
        /// A key that sends nothing: no code in the table, or a function inside the keyboard.
        /// </summary>
        private static KeyDefinition Dead(double row, double column, double width, string label)
        {
            KeyLegend[] legends = label.Length == 0
                ? System.Array.Empty<KeyLegend>()
                : new[] { new KeyLegend(label, LegendPosition.Center) };
            return new KeyDefinition(row, column, width, 1, KeyCategory.Special, KeyRenderMode.Text, null,
                KeyModifier.None, legends, System.Array.Empty<KeyOutput>(), -1, -1);
        }

        /// <summary>
        /// P1..P8: normal 0xA0 + n, shifted 0xA8 + n, with CTRL 0x81 + n.
        /// </summary>
        private static KeyDefinition Programmable(double row, double column, int index)
        {
            return Coded(row, column, FunctionKeyWidth, "P" + (index + 1), KeyCategory.Function,
                0xA0 + index, 0xA8 + index, 0x81 + index);
        }

        /// <summary>
        /// A letter: the lowercase code, the uppercase code with SHIFT, the control code with CTRL.
        /// </summary>
        private static KeyDefinition Letter(double row, double column, char lower)
        {
            int normal = lower;
            int upper = char.ToUpperInvariant(lower);
            return Symbol(row, column, lower, (char)upper, normal, upper, ctrl: upper - 0x40);
        }

        /// <summary>
        /// A key with two printed characters: the shifted one small at the top, the plain one in
        /// the middle, as on the caps.
        /// </summary>
        private static KeyDefinition Symbol(double row, double column, char plain, char shifted, int normal, int shift, int ctrl = -1)
        {
            KeyLegend[] legends =
            {
                new KeyLegend(shifted.ToString(), LegendPosition.Top, KeyModifier.Shift, LegendStyle.Small),
                new KeyLegend(plain.ToString(), LegendPosition.Center),
            };
            return new KeyDefinition(row, column, 1, 1, KeyCategory.Alphanumeric, KeyRenderMode.Text, null,
                KeyModifier.None, legends, Outputs(normal, shift, ctrl), -1, -1);
        }

        /// <summary>
        /// SHIFT, LOCK or CTRL: latches on the on-screen keyboard and holds the host key on the machine.
        /// </summary>
        private static KeyDefinition Modifier(double row, double column, double width, string label, KeyModifier modifier, HostKey hostKey)
        {
            KeyLegend[] legends = { new KeyLegend(label, LegendPosition.Center) };
            KeyOutput[] outputs = { KeyOutput.Host(hostKey) };
            return new KeyDefinition(row, column, width, 1, KeyCategory.Modifier, KeyRenderMode.Text, null,
                modifier, legends, outputs, -1, -1);
        }

        /// <summary>
        /// The code outputs of a key: normal, with SHIFT and with CTRL, each only when the table
        /// has one (-1 means none; 0 is a real code, NUL).
        /// </summary>
        private static KeyOutput[] Outputs(int normal, int shift, int ctrl)
        {
            int count = (normal >= 0 ? 1 : 0) + (shift >= 0 ? 1 : 0) + (ctrl >= 0 ? 1 : 0);
            KeyOutput[] outputs = new KeyOutput[count];
            int i = 0;
            if (normal >= 0)
            {
                outputs[i++] = KeyOutput.Code((byte)normal);
            }
            if (shift >= 0)
            {
                outputs[i++] = KeyOutput.Code((byte)shift, KeyModifier.Shift);
            }
            if (ctrl >= 0)
            {
                outputs[i] = KeyOutput.Code((byte)ctrl, KeyModifier.Ctrl);
            }
            return outputs;
        }
    }
}
