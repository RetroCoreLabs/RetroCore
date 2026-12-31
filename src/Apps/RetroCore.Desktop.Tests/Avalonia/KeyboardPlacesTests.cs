//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The keys of each on-screen keyboard are those of the real one, in the same order, and stand where
    /// they stand on its photograph.
    /// </summary>
    /// <remarks>
    /// The rows were read from the photographs named in each machine's table of key places.
    /// </remarks>
    [TestFixture]
    public class KeyboardPlacesTests
    {
        private static readonly object[] s_keyboards =
        {
            Keyboard(typeof(RetroCore.Machines.BBCMicro.BBCMicroMachine),
                "f0 f1 f2 f3 f4 f5 f6 f7 f8 f9 BREAK", "ESCAPE 1 2 3 4 5 6 7 8 9 0 - ^ \\ ← →",
                "TAB Q W E R T Y U I O P @ [ _ ↑ ↓", "CAPS_LOCK CTRL A S D F G H J K L ; : ] RETURN",
                "SHIFT_LOCK SHIFT Z X C V B N M , . / SHIFT DELETE COPY", "blank"),
            Keyboard(typeof(RetroCore.Machines.C64.C64Machine),
                "← 1 2 3 4 5 6 7 8 9 0 + - £ CLR_HOME INST_DEL f_1",
                "CTRL Q W E R T Y U I O P @ * ↑ RESTORE f_3",
                "RUN_STOP SHIFT_LOCK A S D F G H J K L : ; = RETURN f_5",
                "C= SHIFT Z X C V B N M , . / SHIFT ↑_CRSR_↓ ←_CRSR_→ f_7", "blank"),
            Keyboard(typeof(RetroCore.Machines.C128.C128Machine),
                "ESC TAB ALT CAPS_LOCK HELP LINE_FEED 40/80_DISPLAY NO_SCROLL ↑ ↓ ← → F1 F3 F5 F7",
                "← 1 2 3 4 5 6 7 8 9 0 + - £ CLR_HOME INST_DEL 7 8 9 +",
                "CONTROL Q W E R T Y U I O P @ * ↑ RESTORE 4 5 6 -",
                "RUN_STOP SHIFT_LOCK A S D F G H J K L : ; = RETURN 1 2 3 E_N_T_E_R",
                "C= SHIFT Z X C V B N M , . / SHIFT ↑_CRSR_↓ ←_CRSR_→ 0 .", "blank"),
            Keyboard(typeof(RetroCore.Machines.CommodoreLCD.CommodoreLcdMachine),
                "F1 F2 F3 F4 F5 F6 F7 F8",
                "ESC 1 2 3 4 5 6 7 8 9 0 + - = INST_DEL",
                "TAB Q W E R T Y U I O P @ * CLR_HOME",
                "CTRL A S D F G H J K L : ; RETURN",
                "C= SHIFT Z X C V B N M , . / SHIFT", "↑", "CAPS_LOCK blank STOP ← →", "↓"),
            Keyboard(typeof(RetroCore.Machines.Dragon.Dragon32Machine),
                "1 2 3 4 5 6 7 8 9 0 : - BREAK", "↑ Q W E R T Y U I O P @ ← →",
                "↓ A S D F G H J K L ; ENTER CLEAR", "SHIFT Z X C V B N M , . / SHIFT", "blank"),
            Keyboard(typeof(RetroCore.Machines.Coco.Coco2Machine),
                "1 2 3 4 5 6 7 8 9 0 : - BREAK", "↑ Q W E R T Y U I O P @ ← →",
                "↓ A S D F G H J K L ; ENTER CLEAR", "SHIFT Z X C V B N M , . / SHIFT", "blank"),
            Keyboard(typeof(RetroCore.Machines.Coco.Coco3Machine),
                "1 2 3 4 5 6 7 8 9 0 : - ESC_BREAK", "ALT Q W E R T Y U I O P @ CLEAR ↑",
                "CTRL A S D F G H J K L ; ENTER ← →", "SHIFT Z X C V B N M , . / SHIFT ↓", "blank F1 F2"),
            Keyboard(typeof(RetroCore.Machines.AppleII.AppleIIPlusMachine),
                "1 2 3 4 5 6 7 8 9 0 : - RESET", "ESC Q W E R T Y U I O P REPT RETURN",
                "CTRL A S D F BELL_G H J K L ; ← →", "SHIFT Z X C V B N M , . / SHIFT", "blank"),
            Keyboard(typeof(RetroCore.Machines.AppleII.AppleIIeMachine),
                "Reset", "Esc 1 2 3 4 5 6 7 8 9 0 - = Delete Esc = / *", "Tab Q W E R T Y U I O P [ ] Return 7 8 9 +",
                "Control A S D F G H J K L ; ' 4 5 6 -", "Shift Z X C V B N M , . / Shift 1 2 3 Enter",
                "Caps_Lock Option Apple \\ blank ` ← → ↓ ↑ 0 ."),
            Keyboard(typeof(RetroCore.Machines.ZXSpectrum.ZXSpectrumMachine),
                "1 2 3 4 5 6 7 8 9 0", "Q W E R T Y U I O P", "A S D F G H J K L ENTER",
                "CAPS_SHIFT Z X C V B N M SYM_SHIFT BREAK_SPACE"),
        };

        [TestCaseSource(nameof(s_keyboards))]
        public void Rows_AreThoseOfTheRealKeyboard(Type machine, string[] rows)
        {
            List<Place> keys = PlacesOf(machine);
            List<string> found = new List<string>();
            double row = double.NaN;
            string text = string.Empty;
            for (int i = 0; i < keys.Count; i++)
            {
                if (keys[i].Row != row)
                {
                    if (text.Length > 0) found.Add(text);
                    text = string.Empty;
                    row = keys[i].Row;
                }
                text += (text.Length > 0 ? " " : string.Empty) + keys[i].Print;
            }
            found.Add(text);
            Assert.That(found, Is.EqualTo(rows));
        }

        // The key left of A begins further right than the one left of Q, by the step of that keyboard; the
        // colour is that of the A key.
        [TestCase(typeof(RetroCore.Machines.C64.C64Machine), 1.75, 2.0, 2.5, "#352C1B")]
        [TestCase(typeof(RetroCore.Machines.C128.C128Machine), 1.75, 2.0, 2.5, "#D5D4D2")]
        [TestCase(typeof(RetroCore.Machines.CommodoreLCD.CommodoreLcdMachine), 1.5, 1.75, 2.25, "#E4DAC6")]
        [TestCase(typeof(RetroCore.Machines.Dragon.Dragon32Machine), 1.0, 1.25, 1.75, "#1A2845")]
        [TestCase(typeof(RetroCore.Machines.Dragon.Dragon64Machine), 1.0, 1.25, 1.75, "#373739")]
        [TestCase(typeof(RetroCore.Machines.Coco.Coco2Machine), 1.0, 1.25, 1.75, "#E4DBD0")]
        [TestCase(typeof(RetroCore.Machines.Coco.Coco3Machine), 1.0, 1.25, 1.75, "#E6DDD6")]
        [TestCase(typeof(RetroCore.Machines.AppleII.AppleIIPlusMachine), 1.0, 1.25, 1.75, "#372D23")]
        [TestCase(typeof(RetroCore.Machines.AppleII.AppleIIeMachine), 1.5, 1.75, 2.25, "#B0ADA9")]
        [TestCase(typeof(RetroCore.Machines.ZXSpectrum.ZXSpectrumMachine), 0.5, 0.75, 1.25, "#617F77")]
        [TestCase(typeof(RetroCore.Machines.Tiki100.Tiki100Machine), 2.0, 2.26, 2.73, "#C3BEB2")]
        [TestCase(typeof(RetroCore.Machines.BBCMicro.BBCMicroMachine), 1.75, 2.0, 2.5, "#2B2C2A")]
        public void LetterRows_AreStaggeredAndColouredAsOnThePhotograph(Type machine, double q, double a, double z, string colour)
        {
            List<Place> keys = PlacesOf(machine);
            Assert.That(Find(keys, "Q").Column, Is.EqualTo(q).Within(0.001), "Q");
            Assert.That(Find(keys, "A").Column, Is.EqualTo(a).Within(0.001), "A");
            Assert.That(Find(keys, "Z").Column, Is.EqualTo(z).Within(0.001), "Z");
            Assert.That(Find(keys, "A").Colour, Is.EqualTo(colour));
        }

        private static object[] Keyboard(Type machine, params string[] rows) => new object[] { machine, rows };

        private static Place Find(List<Place> keys, string print)
        {
            for (int i = 0; i < keys.Count; i++)
            {
                if (keys[i].Print == print) return keys[i];
            }
            throw new AssertionException("no key " + print);
        }

        // Every key with its place on the whole keyboard, from the top left.
        private static List<Place> PlacesOf(Type machine)
        {
            object made = Activator.CreateInstance(machine)!;
            try
            {
                KeyboardLayout layout = ((IVirtualKeyboardMachine)made).GetKeyboardLayout();
                List<Place> keys = new List<Place>();
                for (int s = 0; s < layout.Sections.Count; s++)
                {
                    KeyboardSection section = layout.Sections[s];
                    for (int k = 0; k < section.Keys.Count; k++)
                    {
                        KeyDefinition key = section.Keys[k];
                        keys.Add(new Place(Math.Round(section.OriginRow + key.Row, 3), Math.Round(section.OriginColumn + key.Column, 3), PrintOf(key), key.ColorKey));
                    }
                }
                keys.Sort((x, y) => x.Row != y.Row ? x.Row.CompareTo(y.Row) : x.Column.CompareTo(y.Column));
                return keys;
            }
            finally
            {
                (made as IDisposable)?.Dispose();
            }
        }

        // The middle text, or the first one for a key without; line breaks and spaces as underscores.
        private static string PrintOf(KeyDefinition key)
        {
            string print = string.Empty;
            for (int i = 0; i < key.Legends.Count; i++)
            {
                if (key.Legends[i].Position == LegendPosition.Center)
                {
                    print = key.Legends[i].Text;
                    break;
                }
                if (print.Length == 0) print = key.Legends[i].Text;
            }
            return print.Length == 0 ? "blank" : print.Replace('\n', '_').Replace(' ', '_');
        }

        private readonly record struct Place(double Row, double Column, string Print, string? Colour);
    }
}
