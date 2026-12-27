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
using RetroCore.Machines.Amiga.Keyboard;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// The on-screen keyboard: every key once, with the code, place, size and print of the real one, and
    /// the codes reaching the machine. Expected values are written out here from the manuals and
    /// photographs that AmigaKeyboardModel and AmigaKeyPrint name, not taken from it.
    /// </summary>
    [TestFixture]
    public class AmigaVirtualKeyboardTests
    {
        // Hardware Reference Manual, chapter 8, raw key codes: what the American keyboard has.
        private static readonly (int First, int Last)[] s_americanCodes =
        {
            (0x00, 0x0D), (0x0F, 0x1B), (0x1D, 0x2A), (0x2D, 0x2F), (0x31, 0x3A), (0x3C, 0x46), (0x4A, 0x4A), (0x4C, 0x67),
        };

        // What each key gives alone, with Shift, with Alt and with both: the key maps usa1, gb, n, dk and s
        // of Workbench 1.3, read from its disks. A key is its code and these characters; ` and the accents
        // of the Nordic key $0C and $1B wait for a letter there.
        private const string AmericanKeyMap =
            "00`~`~ 011!\u00B9! 022@\u00B2@ 033#\u00B3# 044$\u00A2$ 055%\u00BC% 066^\u00BD^ 077&\u00BE& 088*\u00B7* "
            + "099(\u00AB( 0A0)\u00BB) 0B-_-_ 0C=+ 0D\\|\\| 1A[{[{ 1B]}]} 29;: 2A'\" "
            + "30<>\u00AB\u00BB 38,< 39.> 3A/? 5A(((( 5B))))";

        private const string BritishKeyMap =
            "00'~`~ 011!\u00B9! 022\"\u00B2@ 033\u00A3\u00B3# 044$\u00A2$ 055%\u00BC% 066^\u00BD^ 077&\u00BE& 088*\u00B7* "
            + "099(\u00AB( 0A0)\u00BB) 0B-_-_ 0C=+=+ 0D\\|\\| 1A[{[{ 1B]}]} 29;:;: 2A#@'\" "
            + "38,<,< 39.>.> 3A/?/? 5A(((( 5B))))";

        private const string NorwegianKeyMap =
            "00`~`~ 011!\u00B9! 022\"\u00B2@ 033\u00A3\u00B3# 044$\u00A2$ 055%\u00BC% 066&\u00BD^ 077/\u00BE& 088(\u00B7* "
            + "099)\u00AB( 0A0=\u00BB) 0B+?-_ 0C\u00B4`=+ 0D\\|\\| 1A\u00E5\u00C5[{ 1B\u00A8^]} 29\u00F8\u00D8;: 2A\u00E6\u00C6'\" "
            + "2B'* 30<>\\| 38,;,< 39.:.> 3A-_/? 5A[{ 5B]}";

        private const string DanishKeyMap =
            "00`~`~ 011!\u00B9! 022\"\u00B2@ 033#\u00B3# 044\u00A4\u00A2$ 055%\u00BC% 066&\u00BD^ 077/\u00BE& 088(\u00B7* "
            + "099)\u00AB( 0A0=\u00BB) 0B+?-_ 0C\u00B4`=+ 0D\\|\\| 1A\u00E5\u00C5[{ 1B\u00A8^]} 29\u00E6\u00C6;: 2A\u00F8\u00D8'\" "
            + "2B'*\u00B7\u00B7 30<>\u00AB\u00BB 38,;,< 39.:.> 3A-_/? 5A[{ 5B]}";

        private const string SwedishKeyMap =
            "00`~`~ 011!\u00B9! 022\"\u00B2@ 033\u00A3\u00B3# 044$\u00A2$ 055%\u00BC% 066&\u00BD^ 077/\u00BE& 088(\u00B7* "
            + "099)\u00AB( 0A0=\u00BB) 0B+?-_ 0C\u00B4`=+ 0D\\|\\| 1A\u00E5\u00C5[{ 1B\u00A8^]} 29\u00F6\u00D6;: 2A\u00E4\u00C4\u00B4\" "
            + "2B'*\u00FC\u00DC 30<>\\| 38,;,< 39.:.> 3A-_/? 5A[{ 5B]}";

        // The keys with a wire of their own: code, the PC key that is held.
        private static readonly (byte Code, HostKey Key)[] s_heldKeys =
        {
            (0x60, HostKey.LeftShift), (0x61, HostKey.RightShift), (0x63, HostKey.LeftCtrl), (0x64, HostKey.LeftAlt),
            (0x65, HostKey.RightAlt), (0x66, HostKey.LWin), (0x67, HostKey.RWin),
        };

        private static Amiga500Machine Machine(string country)
        {
            Amiga500Machine machine = new Amiga500Machine(0, TestRom.With(0x60FE));
            machine.ConfigureFromArgs(new[] { "--keyboard=" + country });
            return machine;
        }

        // "no" is what the machine shows with --keyboard=no; "a1000 us" is a model no machine uses yet.
        private static KeyboardLayout Layout(string keyboard)
        {
            int space = keyboard.IndexOf(' ');
            if (space < 0) return Machine(keyboard).GetKeyboardLayout();
            AmigaKeyboardModel model = keyboard.Substring(0, space) switch
            {
                "a1000" => AmigaKeyboardModel.A1000,
                "a2000" => AmigaKeyboardModel.A2000,
                "a3000" => AmigaKeyboardModel.A3000,
                "a4000" => AmigaKeyboardModel.A4000,
                _ => throw new ArgumentException(keyboard),
            };
            Assert.That(AmigaKeyboardLayout.TryGetCountry(keyboard.Substring(space + 1), out KeyboardCountry country), Is.True);
            return AmigaKeyboardLayout.Build(model, country);
        }

        private static List<(KeyDefinition Key, double Row, double Column)> Keys(string keyboard)
        {
            KeyboardLayout layout = Layout(keyboard);
            List<(KeyDefinition, double, double)> keys = new List<(KeyDefinition, double, double)>();
            for (int s = 0; s < layout.Sections.Count; s++)
            {
                KeyboardSection section = layout.Sections[s];
                for (int k = 0; k < section.Keys.Count; k++)
                {
                    keys.Add((section.Keys[k], section.OriginRow + section.Keys[k].Row, section.OriginColumn + section.Keys[k].Column));
                }
            }
            return keys;
        }

        private static int CodeOf(KeyDefinition key)
        {
            Assert.That(key.Outputs.Count, Is.EqualTo(1), "a key sends one code, whatever is held");
            if (key.Outputs[0].Kind == KeyOutputKind.KeyCode) return key.Outputs[0].KeyCode;
            for (int i = 0; i < s_heldKeys.Length; i++)
            {
                if (s_heldKeys[i].Key == key.Outputs[0].Key) return s_heldKeys[i].Code;
            }
            Assert.Fail("the key sends no Amiga code");
            return -1;
        }

        private static (KeyDefinition Key, double Row, double Column) KeyWithCode(string country, int code)
        {
            List<(KeyDefinition Key, double Row, double Column)> keys = Keys(country);
            for (int i = 0; i < keys.Count; i++)
            {
                if (CodeOf(keys[i].Key) == code) return keys[i];
            }
            Assert.Fail("no key sends $" + code.ToString("X2"));
            return default;
        }

        private static string Print(KeyDefinition key, LegendPosition position)
        {
            for (int i = 0; i < key.Legends.Count; i++)
            {
                if (key.Legends[i].Position == position) return key.Legends[i].Text;
            }
            return "";
        }

        [TestCase("us", 94)]
        [TestCase("gb", 94)]
        [TestCase("no", 96)]
        [TestCase("dk", 96)]
        [TestCase("se", 96)]
        [TestCase("a2000 us", 94)]
        [TestCase("a2000 gb", 94)]
        [TestCase("a2000 no", 96)]
        [TestCase("a2000 dk", 96)]
        [TestCase("a2000 se", 96)]
        [TestCase("a3000 us", 94)]
        [TestCase("a3000 gb", 94)]
        [TestCase("a3000 no", 96)]
        [TestCase("a3000 dk", 96)]
        [TestCase("a3000 se", 96)]
        [TestCase("a4000 us", 94)]
        [TestCase("a4000 gb", 94)]
        [TestCase("a4000 no", 96)]
        [TestCase("a4000 dk", 96)]
        [TestCase("a4000 se", 96)]
        [TestCase("a1000 us", 89)]
        public void EveryKeyIsThereOnce(string country, int count)
        {
            // 94 keys, 96 on the European versions (A500/A2000 Technical Reference Manual, chapter 1).
            // The A1000's pad has no ( ) / * + : the key maps of its Workbench 1.2 leave those codes out.
            int[] seen = new int[0x80];
            List<(KeyDefinition Key, double Row, double Column)> keys = Keys(country);
            for (int i = 0; i < keys.Count; i++) seen[CodeOf(keys[i].Key)]++;
            int[] expected = new int[0x80];
            for (int r = 0; r < s_americanCodes.Length; r++)
            {
                for (int code = s_americanCodes[r].First; code <= s_americanCodes[r].Last; code++) expected[code] = 1;
            }
            if (count == 96) expected[0x2B] = expected[0x30] = 1;
            if (count == 89) Array.Clear(expected, 0x5A, 5);
            Assert.That(seen, Is.EqualTo(expected));
            Assert.That(keys.Count, Is.EqualTo(count));
        }

        // Places in key units from the left edge and the top of the function keys.
        [TestCase(0x45, 0, 0, 1)]
        [TestCase(0x50, 0, 1.5, 1.25)]
        [TestCase(0x55, 0, 8.25, 1.25)]
        [TestCase(0x59, 0, 13.25, 1.25)]
        [TestCase(0x00, 1.4, 0, 1.5)]
        [TestCase(0x01, 1.4, 1.5, 1)]
        [TestCase(0x41, 1.4, 14.5, 1)]
        [TestCase(0x42, 2.4, 0, 2)]
        [TestCase(0x10, 2.4, 2, 1)]
        [TestCase(0x44, 2.4, 13.25, 2.25)]
        [TestCase(0x63, 3.4, 0, 1.25)]
        [TestCase(0x62, 3.4, 1.25, 1)]
        [TestCase(0x20, 3.4, 2.25, 1)]
        [TestCase(0x60, 4.4, 0, 2.75)]
        [TestCase(0x31, 4.4, 2.75, 1)]
        [TestCase(0x61, 4.4, 12.75, 2.75)]
        [TestCase(0x64, 5.4, 0.75, 1.25)]
        [TestCase(0x66, 5.4, 2, 1.25)]
        [TestCase(0x40, 5.4, 3.25, 9)]
        [TestCase(0x67, 5.4, 12.25, 1.25)]
        [TestCase(0x65, 5.4, 13.5, 1.25)]
        [TestCase(0x46, 1.4, 16, 1.5)]
        [TestCase(0x5F, 1.4, 17.5, 1.5)]
        [TestCase(0x4C, 3.4, 17, 1)]
        [TestCase(0x4F, 4.4, 16, 1)]
        [TestCase(0x5A, 1.4, 19.5, 1)]
        [TestCase(0x43, 4.4, 22.5, 1)]
        [TestCase(0x0F, 5.4, 19.5, 2)]
        public void AmericanKeys_AreWhereThePhotographsShowThem(int code, double row, double column, double width)
        {
            (KeyDefinition Key, double Row, double Column) key = KeyWithCode("us", code);
            Assert.That((key.Row, key.Column, key.Key.Width), Is.EqualTo((row, column, width)));
            Assert.That(key.Key.Height, Is.EqualTo(code == 0x43 || code == 0x44 ? 2 : 1));
        }

        [TestCase(0x45, 0, 0, 1)]
        [TestCase(0x59, 0, 13.25, 1.25)]
        [TestCase(0x46, 0, 15, 1)]
        [TestCase(0x01, 1, 1.25, 1)]
        [TestCase(0x41, 1, 14.25, 1.75)]
        [TestCase(0x10, 2, 1.75, 1)]
        [TestCase(0x44, 2, 13, 2)]
        [TestCase(0x5F, 2, 15, 1)]
        [TestCase(0x20, 3, 2, 1)]
        [TestCase(0x4C, 3, 15, 1)]
        [TestCase(0x31, 4, 2.5, 1)]
        [TestCase(0x61, 4, 12.5, 2)]
        [TestCase(0x4F, 4, 14.5, 1)]
        [TestCase(0x4E, 4, 15.5, 1)]
        [TestCase(0x4D, 5, 15, 1)]
        [TestCase(0x64, 5, 1.25, 1.25)]
        [TestCase(0x40, 5, 3.75, 7.5)]
        [TestCase(0x65, 5, 12.5, 1.25)]
        [TestCase(0x3D, 1, 17, 1)]
        [TestCase(0x3C, 4, 19, 1)]
        [TestCase(0x43, 5, 18, 2)]
        public void Amiga1000Keys_AreWhereThePhotographShowsThem(int code, double row, double column, double width)
        {
            (KeyDefinition Key, double Row, double Column) key = KeyWithCode("a1000 us", code);
            Assert.That((key.Row, key.Column, key.Key.Width), Is.EqualTo((row, column, width)));
            Assert.That(key.Key.Height, Is.EqualTo(code == 0x44 ? 2 : 1));
        }

        [TestCase(0x44, 2.4, 14, 1.5)]
        [TestCase(0x2B, 3.4, 13.25, 1)]
        [TestCase(0x60, 4.4, 0, 1.75)]
        [TestCase(0x30, 4.4, 1.75, 1)]
        [TestCase(0x31, 4.4, 2.75, 1)]
        public void NorwegianKeys_MakeRoomForTheTwoExtraKeys(int code, double row, double column, double width)
        {
            (KeyDefinition Key, double Row, double Column) key = KeyWithCode("no", code);
            Assert.That((key.Row, key.Column, key.Key.Width), Is.EqualTo((row, column, width)));
        }

        [TestCase("us", 0x1B)]
        [TestCase("gb", 0x1B)]
        [TestCase("no", 0x2B)]
        [TestCase("dk", 0x2B)]
        [TestCase("se", 0x2B)]
        [TestCase("a2000 us", 0x1B)]
        [TestCase("a2000 gb", 0x1B)]
        [TestCase("a2000 no", 0x2B)]
        [TestCase("a2000 dk", 0x2B)]
        [TestCase("a2000 se", 0x2B)]
        [TestCase("a3000 us", 0x1B)]
        [TestCase("a3000 gb", 0x1B)]
        [TestCase("a3000 no", 0x2B)]
        [TestCase("a3000 dk", 0x2B)]
        [TestCase("a3000 se", 0x2B)]
        [TestCase("a4000 us", 0x1B)]
        [TestCase("a4000 gb", 0x1B)]
        [TestCase("a4000 no", 0x2B)]
        [TestCase("a4000 dk", 0x2B)]
        [TestCase("a4000 se", 0x2B)]
        [TestCase("a1000 us", 0x1B)]
        public void OnlyTheKeyInTheCornerOfReturn_LiesOverAnother(string country, int corner)
        {
            List<(KeyDefinition Key, double Row, double Column)> keys = Keys(country);
            int overlaps = 0;
            for (int a = 0; a < keys.Count; a++)
            {
                for (int b = a + 1; b < keys.Count; b++)
                {
                    if (keys[a].Column + keys[a].Key.Width <= keys[b].Column + 0.001 || keys[b].Column + keys[b].Key.Width <= keys[a].Column + 0.001) continue;
                    if (keys[a].Row + keys[a].Key.Height <= keys[b].Row + 0.001 || keys[b].Row + keys[b].Key.Height <= keys[a].Row + 0.001) continue;
                    overlaps++;
                    // The later one is on top and takes the clicks.
                    Assert.That((CodeOf(keys[a].Key), CodeOf(keys[b].Key)), Is.EqualTo((0x44, corner)));
                }
            }
            Assert.That(overlaps, Is.EqualTo(1));
        }

        [Test]
        public void Letters_AreOnTheirKeys()
        {
            // Hardware Reference Manual, chapter 8, raw key codes 00-3F.
            const string Letters = "QWERTYUIOPASDFGHJKLZXCVBNM";
            for (int i = 0; i < Letters.Length; i++)
            {
                int code = i < 10 ? 0x10 + i : i < 19 ? 0x20 + i - 10 : 0x31 + i - 19;
                Assert.That(Print(KeyWithCode("us", code).Key, LegendPosition.Center), Is.EqualTo(Letters[i].ToString()));
                Assert.That(Print(KeyWithCode("no", code).Key, LegendPosition.Center), Is.EqualTo(Letters[i].ToString()));
            }
        }

        [TestCase("us", AmericanKeyMap)]
        [TestCase("gb", BritishKeyMap)]
        [TestCase("no", NorwegianKeyMap)]
        [TestCase("dk", DanishKeyMap)]
        [TestCase("se", SwedishKeyMap)]
        [TestCase("a1000 us", AmericanKeyMap)]
        [TestCase("a2000 dk", DanishKeyMap)]
        [TestCase("a3000 no", NorwegianKeyMap)]
        [TestCase("a4000 se", SwedishKeyMap)]
        public void Print_IsWhatTheKeyGivesWithTheCountrysKeyMap(string keyboard, string keyMap)
        {
            bool nordic = keyMap.Contains('\u00E5');
            string[] keys = keyMap.Split(' ');
            for (int i = 0; i < keys.Length; i++)
            {
                int code = Convert.ToInt32(keys[i].Substring(0, 2), 16);
                if ((code == 0x30 && !nordic) || (code >= 0x5A && keyboard.StartsWith("a1000", StringComparison.Ordinal))) continue;
                KeyDefinition key = KeyWithCode(keyboard, code).Key;
                string gives = keys[i].Substring(2);
                string middle = Print(key, LegendPosition.Center);
                if (middle.Length > 0 && middle != "(" && middle != ")")
                {
                    Assert.That(middle, Is.EqualTo(gives[1].ToString()), key.Id);
                }
                else if (middle.Length == 0)
                {
                    // On the key the bar is broken in two, except on the A1000's.
                    Assert.That(Print(key, LegendPosition.TopLeft).Replace('\u00A6', '|'), Is.EqualTo(gives[1].ToString()), key.Id);
                    // The British $00 has a grave accent on the photographed key, an apostrophe in the key map.
                    char alone = keyMap == BritishKeyMap && code == 0x00 ? '`' : gives[0];
                    Assert.That(Print(key, LegendPosition.BottomLeft), Is.EqualTo(alone.ToString()), key.Id);
                }
                if (!nordic || code >= 0x5A) continue;
                // At the right: what Alt gives, for the characters that the key's left side does not have.
                string aboveRight = Print(key, LegendPosition.TopRight).Replace('\u00A6', '|');
                string belowRight = Print(key, LegendPosition.BottomRight);
                if (aboveRight.Length > 0) Assert.That(aboveRight, Is.EqualTo(gives[3].ToString()), key.Id);
                // The Swedish map gives an acute accent where the keys show an apostrophe.
                if (belowRight.Length > 0) Assert.That(belowRight, Is.EqualTo(gives[2].ToString().Replace('\u00B4', '\'')), key.Id);
            }
        }

        // Amiga 500 User's Manual, pages C-9, C-21 and C-22: the right-hand print.
        [TestCase("no", 0x30, "\\", "\u00A6")]
        [TestCase("dk", 0x30, "", "")]
        [TestCase("se", 0x30, "", "")]
        [TestCase("no", 0x02, "", "@")]
        [TestCase("no", 0x03, "", "#")]
        [TestCase("se", 0x03, "", "#")]
        [TestCase("dk", 0x03, "", "")]
        [TestCase("dk", 0x04, "", "$")]
        [TestCase("no", 0x04, "", "")]
        [TestCase("no", 0x0B, "-", "_")]
        [TestCase("no", 0x3A, "/", "?")]
        [TestCase("no", 0x29, ";", ":")]
        [TestCase("dk", 0x2A, "'", "\"")]
        public void NordicRightHandPrint(string country, int code, string belowRight, string aboveRight)
        {
            KeyDefinition key = KeyWithCode(country, code).Key;
            Assert.That(Print(key, LegendPosition.BottomRight), Is.EqualTo(belowRight));
            Assert.That(Print(key, LegendPosition.TopRight), Is.EqualTo(aboveRight));
        }

        [TestCase("us")]
        [TestCase("no")]
        [TestCase("a4000 us")]
        [TestCase("a1000 us")]
        public void EveryKeyButSpace_HasPrint(string keyboard)
        {
            List<(KeyDefinition Key, double Row, double Column)> keys = Keys(keyboard);
            for (int i = 0; i < keys.Count; i++)
            {
                Assert.That(keys[i].Key.Legends.Count > 0, Is.EqualTo(CodeOf(keys[i].Key) != 0x40), keys[i].Key.Id);
            }
        }

        [Test]
        public void Amiga1000_HasItsOwnWords_AndRedAmigaKeys()
        {
            string[] words = { "ESC", "DEL", "HELP", "TAB", "BACK\nSPACE", "CTRL", "CAPS\nLOCK", "RETURN", "SHIFT", "ALT", "ENTER" };
            int[] codes = { 0x45, 0x46, 0x5F, 0x42, 0x41, 0x63, 0x62, 0x44, 0x60, 0x65, 0x43 };
            for (int i = 0; i < codes.Length; i++) Assert.That(Print(KeyWithCode("a1000 us", codes[i]).Key, LegendPosition.Center), Is.EqualTo(words[i]));
            uint amiga = KeyWithCode("a1000 us", 0x66).Key.Legends[0].ColorArgb;
            Assert.That((amiga >> 16) & 0xFF, Is.GreaterThan(3 * ((amiga >> 8) & 0xFF)));
            Assert.That(Print(KeyWithCode("a1000 us", 0x3D).Key, LegendPosition.Front), Is.Empty);
            Assert.That(Print(KeyWithCode("us", 0x3D).Key, LegendPosition.Front), Is.EqualTo("Home"));
        }

        [Test]
        public void Amiga1000_IsKnownWithAmericanPrintOnly()
        {
            Assert.Throws<ArgumentException>(() => AmigaKeyboardLayout.Build(AmigaKeyboardModel.A1000, KeyboardCountry.Norwegian));
            Assert.Throws<ArgumentException>(() => AmigaKeyboardLayout.Build(AmigaKeyboardModel.A1000, KeyboardCountry.British));
        }

        [Test]
        public void TwoColours_AsOnTheMachine()
        {
            int[] light = { 0x01, 0x0D, 0x0F, 0x10, 0x2A, 0x3A, 0x3C, 0x3F, 0x40, 0x4C, 0x4F };
            int[] dark = { 0x00, 0x41, 0x42, 0x43, 0x44, 0x45, 0x46, 0x4A, 0x50, 0x59, 0x5A, 0x5E, 0x5F, 0x60, 0x63, 0x66, 0x67 };
            for (int i = 0; i < light.Length; i++) Assert.That(KeyWithCode("us", light[i]).Key.ColorKey, Is.EqualTo("#ECE9E3"), light[i].ToString("X2"));
            for (int i = 0; i < dark.Length; i++) Assert.That(KeyWithCode("us", dark[i]).Key.ColorKey, Is.EqualTo("#BEB8A2"), dark[i].ToString("X2"));
            Assert.That(KeyWithCode("us", 0x62).Key.ColorKey, Is.EqualTo("#BEB8A2"), "American Caps Lock");
            Assert.That(KeyWithCode("gb", 0x62).Key.ColorKey, Is.EqualTo("#BEB8A2"), "British Caps Lock");
            Assert.That(KeyWithCode("no", 0x62).Key.ColorKey, Is.EqualTo("#ECE9E3"), "Norwegian Caps Lock");
            Assert.That(KeyWithCode("dk", 0x62).Key.ColorKey, Is.EqualTo("#ECE9E3"), "Danish Caps Lock");
        }

        [Test]
        public void Amiga1000_OnlyTheTopRowIsDark()
        {
            List<(KeyDefinition Key, double Row, double Column)> keys = Keys("a1000 us");
            for (int i = 0; i < keys.Count; i++)
            {
                Assert.That(keys[i].Key.ColorKey, Is.EqualTo(keys[i].Row == 0 ? "#9B9286" : "#CAC1B6"), keys[i].Key.Id);
            }
        }

        [Test]
        public void SevenKeysStayDown_EachWithALatchOfItsOwn()
        {
            HashSet<KeyModifier> latches = new HashSet<KeyModifier>();
            for (int i = 0; i < s_heldKeys.Length; i++)
            {
                KeyDefinition key = KeyWithCode("us", s_heldKeys[i].Code).Key;
                Assert.That(key.IsModifier, Is.True);
                Assert.That(key.Outputs[0].Key, Is.EqualTo(s_heldKeys[i].Key));
                Assert.That(latches.Add(key.LatchModifier), Is.True, "two keys on one latch let each other go");
            }
            List<(KeyDefinition Key, double Row, double Column)> keys = Keys("us");
            int held = 0;
            for (int i = 0; i < keys.Count; i++) held += keys[i].Key.IsModifier ? 1 : 0;
            Assert.That(held, Is.EqualTo(7));
        }

        // Hardware Reference Manual, appendix G, Matrix Table: column, row.
        [TestCase(HostKey.Escape, 14, 0)]
        [TestCase(HostKey.CapsLock, 14, 3)]
        [TestCase(HostKey.A, 13, 3)]
        [TestCase(HostKey.B, 9, 4)]
        [TestCase(HostKey.Return, 1, 2)]
        [TestCase(HostKey.NumPadEnter, 5, 5)]
        [TestCase(HostKey.Up, 0, 1)]
        [TestCase(HostKey.F10, 1, 0)]
        [TestCase(HostKey.Oem102, 14, 4)]
        public void PcKey_LightsTheAmigaKeyInItsPlaceInTheGrid(HostKey pcKey, int column, int row)
        {
            Assert.That(Machine("us").TryGetKeyCell(pcKey, out int foundColumn, out int foundRow), Is.True);
            Assert.That((foundColumn, foundRow), Is.EqualTo((column, row)));
        }

        [Test]
        public void EveryGridKey_HasACellOfItsOwn_AndHeldKeysHaveNone()
        {
            HashSet<(int, int)> cells = new HashSet<(int, int)>();
            List<(KeyDefinition Key, double Row, double Column)> keys = Keys("no");
            for (int i = 0; i < keys.Count; i++)
            {
                KeyDefinition key = keys[i].Key;
                if (key.IsModifier) Assert.That((key.MatrixColumn, key.MatrixRow), Is.EqualTo((-1, -1)));
                else Assert.That(cells.Add((key.MatrixColumn, key.MatrixRow)), Is.True, key.Id);
            }
            Assert.That(cells.Count, Is.EqualTo(89));
            Assert.That(cells, Does.Not.Contain((-1, -1)));
            Assert.That(Machine("us").TryGetKeyCell(HostKey.LWin, out _, out _), Is.False);
        }

        [Test]
        public void PadEnter_IsNotTurnedIntoReturn()
        {
            Assert.That(Machine("us").GetKeyboardLayout().ClaimsPcKey(HostKey.NumPadEnter), Is.True);
            Assert.That(MachineInputHelper.MachineKeyFor(HostKey.NumPadEnter, Machine("us")), Is.EqualTo(HostKey.NumPadEnter));
        }

        [TestCase("us")]
        [TestCase("no")]
        public void EveryKey_ReachesTheComputerWithItsCode_DownAndUp(string country)
        {
            Amiga500Machine machine = Machine(country);
            KeyboardReader reader = new KeyboardReader(machine);
            reader.PassPowerUp();
            List<(KeyDefinition Key, double Row, double Column)> keys = Keys(country);
            for (int i = 0; i < keys.Count; i++)
            {
                KeyDefinition key = keys[i].Key;
                int code = CodeOf(key);
                if (code == 0x62) continue;     // sends no up code; it has a test of its own
                if (key.IsModifier) machine.KeyDown(key.Outputs[0].Key);
                else machine.SendKeyCode(key.Outputs[0].KeyCode);
                Assert.That(reader.Next(), Is.EqualTo(code), key.Id);
                if (key.IsModifier) machine.KeyUp(key.Outputs[0].Key);
                Assert.That(reader.Next(), Is.EqualTo(code | 0x80), key.Id);
            }
        }

        [Test]
        public void HeldKey_StaysDown_WhileAnotherIsClicked()
        {
            Amiga500Machine machine = Machine("us");
            KeyboardReader reader = new KeyboardReader(machine);
            reader.PassPowerUp();
            HostKey rightAmiga = KeyWithCode("us", 0x67).Key.Outputs[0].Key;
            machine.KeyDown(rightAmiga);
            machine.SendKeyCode(0x37);
            int[] arrived = { reader.Next(), reader.Next(), reader.Next(), reader.Next() };
            Assert.That(arrived, Is.EqualTo(new[] { 0x67, 0x37, 0xB7, KeyboardReader.NoCode }));
            machine.KeyUp(rightAmiga);
            Assert.That(reader.Next(), Is.EqualTo(0xE7));
        }

        [Test]
        public void CapsLock_SwitchesTheLightInItsKey()
        {
            Amiga500Machine machine = Machine("us");
            KeyboardReader reader = new KeyboardReader(machine);
            reader.PassPowerUp();
            KeyDefinition caps = KeyWithCode("us", 0x62).Key;
            Assert.That(caps.IsModifier, Is.False, "the keyboard keeps the lock itself");
            Assert.That(caps.Indicator!.Placement, Is.EqualTo(IndicatorPlacement.OnKey));
            Assert.That(machine.TryGetIndicatorState(caps.Indicator.Id, out bool on), Is.True);
            Assert.That(on, Is.False);
            for (int press = 1; press <= 2; press++)
            {
                machine.SendKeyCode(caps.Outputs[0].KeyCode);
                Assert.That(reader.Next(), Is.EqualTo(press == 1 ? 0x62 : 0xE2));
                machine.TryGetIndicatorState(caps.Indicator.Id, out on);
                Assert.That(on, Is.EqualTo(press == 1), "press " + press);
            }
            Assert.That(machine.TryGetIndicatorState("power", out _), Is.False);
        }

        [Test]
        public void KeyboardOption_ChoosesTheCountry_WithoutARestart()
        {
            Amiga500Machine machine = Machine("us");
            Assert.That(machine.GetKeyboardLayout().Id, Is.EqualTo("amiga500-us"));
            TestRom.RunClocks(machine, 1000);
            long clocks = machine.Cpu.TotalCycles;
            machine.ConfigureFromArgs(new[] { "--keyboard=no" });
            Assert.That(machine.GetKeyboardLayout().Id, Is.EqualTo("amiga500-no"));
            Assert.That(machine.Cpu.TotalCycles, Is.EqualTo(clocks));
            string[] countries = { "us", "gb", "no", "dk", "se" };
            for (int i = 0; i < countries.Length; i++)
            {
                machine.ConfigureFromArgs(new[] { "--keyboard=" + countries[i] });
                Assert.That(machine.GetKeyboardLayout().Id, Is.EqualTo("amiga500-" + countries[i]));
            }
            Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--keyboard=xx" }));
        }
    }
}
