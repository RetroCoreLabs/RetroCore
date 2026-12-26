//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Input;

namespace RetroCore.Machines.TDV2200
{
    /// <summary>
    /// The on-screen 4580 keyboard (layout 965313): every key at its position, sending the codes the
    /// keyboard ROM's tables give it.
    /// </summary>
    /// <remarks>
    /// <para><b>Where the keys go</b></para>
    /// A key position is a row letter and a column number (G at the top, then F, E, D, C, B, A;
    /// columns 0-14 and 99 in the main block, 47-49 in the editing cluster, 50-54 in the keypad),
    /// the scheme of the Tandberg layout files. Keys are drawn on that grid, one unit each; the real
    /// widths need a photograph of a 4580 and are not drawn.
    /// <para><b>What a key sends</b></para>
    /// The codes come from <see cref="Tdv4580Keyboard.CodesFor(int, bool, bool, System.Span{byte})"/>, so a key sends what the ROM
    /// sends. A key whose control code goes out behind an FF prefix gets no control output here,
    /// because an on-screen key sends one code; Ctrl on the host keyboard sends both bytes.
    /// The legend is the character of the key's normal code, or the code in hex when it is not a
    /// printable character.
    /// </remarks>
    public static class Tdv4580KeyboardLayout
    {
        /// <summary>
        /// The id of the LOCK lamp, reported by the machine's lamp state.
        /// </summary>
        public const string LockLampId = "lock";

        /// <summary>
        /// The id of the CAPS lamp, reported by the machine's lamp state.
        /// </summary>
        public const string CapsLampId = "caps";

        private const uint LampOn = 0xFFFF3030;
        private const uint LampOff = 0xFF3A1414;

        /// <summary>
        /// The layout id the host shows.
        /// </summary>
        public const string Id = "tdv2200-965313";

        private const double KeypadColumn = 20.5;
        private const double EditingColumn = 16.5;

        /// <summary>
        /// Builds the layout from the keyboard's ROM tables.
        /// </summary>
        /// <param name="keyboard">
        /// The keyboard whose ROM holds the codes.
        /// </param>
        /// <returns>
        /// One section with every key.
        /// </returns>
        public static KeyboardLayout Build(Tdv4580Keyboard keyboard)
        {
            if (keyboard == null)
            {
                throw new ArgumentNullException(nameof(keyboard));
            }
            List<KeyDefinition> keys = new List<KeyDefinition>(Tdv4580Keyboard.KeyCount + 4);
            Span<byte> codes = stackalloc byte[2];
            for (int position = 0; position < Tdv4580Keyboard.KeyCount; position++)
            {
                string name = Tdv4580Keyboard.PositionName(position);
                if (name.Length == 0 || !TryPlace(name, out double row, out double column))
                {
                    continue;
                }
                int normal = keyboard.CodesFor(position, false, false, codes) == 1 ? codes[0] : -1;
                int shift = keyboard.CodesFor(position, true, false, codes) == 1 ? codes[0] : -1;
                int ctrl = keyboard.CodesFor(position, false, true, codes) == 1 ? codes[0] : -1;
                if (normal < 0 && shift < 0 && ctrl < 0)
                {
                    continue;
                }
                keys.Add(Coded(row, column, normal, shift, ctrl, Tdv4580Keyboard.LegendLabel(name), name,
                    keyboard.PcKeysFor(position)));
            }
            // The modifiers: both Shift keys and CTRL hold the host keys the keyboard model reads.
            keys.Add(Modifier("B99", "SHIFT", KeyModifier.Shift, HostKey.LeftShift));
            keys.Add(Modifier("B11", "SHIFT", KeyModifier.Shift, HostKey.RightShift));
            keys.Add(Modifier("D0", "CTRL", KeyModifier.Ctrl, HostKey.LeftCtrl));
            KeyboardSection[] sections = { new KeyboardSection("Main", 0, 0, keys) };
            // The LOCK and CAPS lamps, lit from the keyboard model's own latches (ShiftLock, CapsOn).
            // They stand below the keys here; where they sit on the real 4580 and their colour are
            // not verified (no photo read yet), so red lamps are drawn - see TODO.md.
            KeyboardIndicator[] lamps =
            {
                new KeyboardIndicator(LockLampId, "LOCK", IndicatorPlacement.Standalone, 7.2, 0.0, LampOn, LampOff),
                new KeyboardIndicator(CapsLampId, "CAPS", IndicatorPlacement.Standalone, 7.2, 3.0, LampOn, LampOff),
            };
            return new KeyboardLayout(Id, "Tandberg 4580 (layout 965313)", sections, lamps);
        }

        /// <summary>
        /// Where a key position goes on the grid.
        /// </summary>
        /// <param name="name">
        /// The position, such as C1 or A53.
        /// </param>
        /// <param name="row">
        /// The row, 0 for G down to 6 for A.
        /// </param>
        /// <param name="column">
        /// The column in key units.
        /// </param>
        /// <returns>
        /// False for a name that is not a key position.
        /// </returns>
        private static bool TryPlace(string name, out double row, out double column)
        {
            row = 0;
            column = 0;
            if (name.Length < 2)
            {
                return false;
            }
            row = name[0] switch
            {
                'G' => 0,
                'F' => 1,
                'E' => 2,
                'D' => 3,
                'C' => 4,
                'B' => 5,
                'A' => 6,
                _ => -1,
            };
            if (row < 0 || !int.TryParse(name.AsSpan(1), out int number))
            {
                return false;
            }
            if (number == 99)
            {
                column = 0;
            }
            else if (number <= 14)
            {
                // Rows below the top are set in by half a key per row, as typewriter rows are.
                column = number + 1 + (row >= 2 ? (row - 2) * 0.25 : 0);
            }
            else if (number >= 47 && number <= 49)
            {
                column = EditingColumn + (number - 47);
            }
            else if (number >= 50 && number <= 54)
            {
                column = KeypadColumn + (number - 50);
            }
            else
            {
                return false;
            }
            return true;
        }

        private static KeyDefinition Coded(double row, double column, int normal, int shift, int ctrl, string legend,
            string position, PcKey[] pcKeys)
        {
            // The ROM codes are codes by key position, which the firmware turns into characters by
            // its Nationality switch, so a typewriter key is labelled with its printed legend.
            int shown = normal >= 0 ? normal : (shift >= 0 ? shift : ctrl);
            string label = legend.Length > 0 ? legend
                : (shown >= 0x21 && shown < 0x7F ? ((char)shown).ToString() : shown.ToString("X2"));
            KeyLegend[] legends = { new KeyLegend(label, LegendPosition.Center) };
            return new KeyDefinition(row, column, 1, 1, KeyCategory.Alphanumeric, KeyRenderMode.Text, null,
                KeyModifier.None, legends, Outputs(normal, shift, ctrl), -1, -1, null, position, pcKeys);
        }

        private static KeyDefinition Modifier(string position, string label, KeyModifier modifier, HostKey hostKey)
        {
            TryPlace(position, out double row, out double column);
            KeyLegend[] legends = { new KeyLegend(label, LegendPosition.Center) };
            KeyOutput[] outputs = { KeyOutput.Host(hostKey) };
            return new KeyDefinition(row, column, 1, 1, KeyCategory.Modifier, KeyRenderMode.Text, null,
                modifier, legends, outputs, -1, -1);
        }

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
