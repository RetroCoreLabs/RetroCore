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
    /// the scheme of the Tandberg layout files. Places, widths, print and colours are in
    /// <see cref="Tdv4580KeyTops"/>.
    /// <para><b>What a key sends</b></para>
    /// The codes come from <see cref="Tdv4580Keyboard.CodesFor(int, bool, bool, System.Span{byte})"/>, so a key sends what the ROM
    /// sends. A key whose control code goes out behind an FF prefix gets no control output here,
    /// because an on-screen key sends one code; Ctrl on the host keyboard sends both bytes.
    /// The five positions that send a code but are not on the photographed keyboard (column 50) show that
    /// code in hex.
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

        /// <summary>
        /// The start of the ids of the eight lamps above the keys, lamp 0 to 7.
        /// </summary>
        public const string LineLampPrefix = "lamp";

        // The lamps above the keys are dark red on the photographed keyboard, where none is lit. How
        // bright a lit one is, is not known.
        private const uint LampOn = 0xFFFF3030;
        private const uint LampOff = 0xFF5A0A10;

        // The lamps in CAPS and LOCK are dark grey when they are off.
        private const uint KeyLampOff = 0xFF45423E;

        // Room above the keys for the lamps, in key units.
        private const double LampRowHeight = 1.3;

        // Name, row and column of each lamp, lamp 0 first. CAR is below LINE and ERROR below WAIT.
        private static readonly (string Name, double Row, double Column)[] s_lamps =
        {
            ("EXP", 0.35, 9.4), ("APP", 0.35, 10.4), ("BUSY", 0.35, 11.4), ("MSG", 0.35, 12.4),
            ("LINE", 0.0, 13.3), ("CAR", 0.7, 13.3), ("WAIT", 0.0, 15.1), ("ERROR", 0.7, 15.1),
        };

        /// <summary>
        /// The layout id the host shows.
        /// </summary>
        public const string Id = "tdv2200-965313";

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
                if (name.Length == 0 || !Tdv4580KeyTops.TryPlace(name, out _, out _, out _, out _))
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
                keys.Add(Coded(normal, shift, ctrl, name,
                    keyboard.PcKeysFor(position)));
            }
            // The modifiers: both Shift keys and CTRL hold the host keys the keyboard model reads.
            keys.Add(Held("B99", KeyModifier.Shift, HostKey.LeftShift));
            keys.Add(Held("B11", KeyModifier.Shift, HostKey.RightShift));
            keys.Add(Held("D0", KeyModifier.Ctrl, HostKey.LeftCtrl));
            // CAPS and LOCK send nothing: the keyboard turns its own latch over and lights the lamp in the key.
            keys.Add(Held("E0", KeyModifier.None, HostKey.CapsLock, new KeyboardIndicator(CapsLampId, "CAPS",
                IndicatorPlacement.OnKey, 0, 0, LampOn, KeyLampOff, 0.14, 0.5)));
            keys.Add(Held("C0", KeyModifier.None, HostKey.Scroll, new KeyboardIndicator(LockLampId, "LOCK",
                IndicatorPlacement.OnKey, 0, 0, LampOn, KeyLampOff, 0.11, 0.5)));
            KeyboardSection[] sections = { new KeyboardSection("Main", LampRowHeight, 0, keys) };
            KeyboardIndicator[] lamps = new KeyboardIndicator[s_lamps.Length];
            for (int i = 0; i < lamps.Length; i++)
            {
                lamps[i] = new KeyboardIndicator(LineLampPrefix + i, s_lamps[i].Name, IndicatorPlacement.Standalone,
                    s_lamps[i].Row, s_lamps[i].Column, LampOn, LampOff);
            }
            return new KeyboardLayout(Id, "Tandberg 4580 (layout 965313)", sections, lamps,
                new KeyboardLook("#C9B898", KeyLettering.Engraved) { LampStripColor = "#7E564B" });
        }

        private static KeyDefinition Coded(int normal, int shift, int ctrl, string position, PcKey[] pcKeys)
        {
            // The ROM codes are codes by key position, which the firmware turns into characters by
            // its Nationality switch, so a key is labelled with its printed legend.
            int shown = normal >= 0 ? normal : (shift >= 0 ? shift : ctrl);
            return Key(position, KeyModifier.None, Outputs(normal, shift, ctrl), shown, null, pcKeys);
        }

        private static KeyDefinition Held(string position, KeyModifier modifier, HostKey hostKey, KeyboardIndicator? lamp = null)
        {
            KeyOutput[] outputs = { KeyOutput.Host(hostKey) };
            PcKey[] pcKeys = { new PcKey(hostKey) };
            return Key(position, modifier, outputs, -1, lamp, pcKeys);
        }

        private static KeyDefinition Key(string position, KeyModifier modifier, KeyOutput[] outputs, int code, KeyboardIndicator? lamp, PcKey[] pcKeys)
        {
            Tdv4580KeyTops.TryPlace(position, out double row, out double column, out double width, out double height);
            string? colour = Tdv4580KeyTops.ColourOf(position, out KeyShape? shape);
            string print = Tdv4580KeyTops.PrintOn(position) ?? (shape == null ? code.ToString("X2") : string.Empty);
            KeyLegend[] legends = { new KeyLegend(print, LegendPosition.Center) };
            return new KeyDefinition(row, column, width, height, modifier == KeyModifier.None ? KeyCategory.Alphanumeric : KeyCategory.Modifier,
                KeyRenderMode.Text, colour, modifier, legends, outputs, -1, -1, lamp, position, pcKeys, shape);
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
