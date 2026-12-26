//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// The on-screen keyboard: the 129903 layout, every key with the codes the manufacturer's
    /// table gives it, and the codes reaching the terminal when the keys are pressed.
    /// </summary>
    [TestFixture]
    public class Tdv2215VirtualKeyboardTests
    {
        private static KeyboardLayout Layout() => TdvKeyboardLayout.Build();

        private static List<KeyDefinition> AllKeys(KeyboardLayout layout)
        {
            List<KeyDefinition> keys = new List<KeyDefinition>();
            for (int s = 0; s < layout.Sections.Count; s++)
            {
                for (int k = 0; k < layout.Sections[s].Keys.Count; k++)
                {
                    keys.Add(layout.Sections[s].Keys[k]);
                }
            }
            return keys;
        }

        private static KeyboardSection Section(KeyboardLayout layout, string name)
        {
            for (int s = 0; s < layout.Sections.Count; s++)
            {
                if (layout.Sections[s].Name == name) return layout.Sections[s];
            }
            Assert.Fail("no section " + name);
            return null!;
        }

        /// <summary>
        /// The key whose centre legend is <paramref name="label"/>; the first one when two share
        /// it (the two SHIFT keys).
        /// </summary>
        private static KeyDefinition Key(KeyboardLayout layout, string label)
        {
            List<KeyDefinition> keys = AllKeys(layout);
            for (int i = 0; i < keys.Count; i++)
            {
                for (int l = 0; l < keys[i].Legends.Count; l++)
                {
                    if (keys[i].Legends[l].Position == LegendPosition.Center && keys[i].Legends[l].Text == label) return keys[i];
                }
            }
            Assert.Fail("no key labelled " + label);
            return null!;
        }

        private static int CodeFor(KeyDefinition key, KeyModifier modifier)
        {
            for (int i = 0; i < key.Outputs.Count; i++)
            {
                if (key.Outputs[i].Modifier == modifier && key.Outputs[i].Kind == KeyOutputKind.KeyCode) return key.Outputs[i].KeyCode;
            }
            return -1;
        }

        private static void AssertCodes(KeyboardLayout layout, string label, int normal, int shift, int ctrl)
        {
            KeyDefinition key = Key(layout, label);
            Assert.That(CodeFor(key, KeyModifier.None), Is.EqualTo(normal), label + " normal");
            Assert.That(CodeFor(key, KeyModifier.Shift), Is.EqualTo(shift), label + " shift");
            Assert.That(CodeFor(key, KeyModifier.Ctrl), Is.EqualTo(ctrl), label + " ctrl");
        }

        [Test]
        public void TheMachineOffersTheKeyboard_AndTakesKeyCodes()
        {
            TDV2215Machine machine = TestMachine.New();
            Assert.That(machine, Is.InstanceOf<IVirtualKeyboardMachine>());
            Assert.That(machine, Is.InstanceOf<IKeyCodeMachine>());
            KeyboardLayout layout = ((IVirtualKeyboardMachine)machine).GetKeyboardLayout();
            Assert.That(layout.Id, Is.EqualTo(TdvKeyboardLayout.Id));
        }

        [Test]
        public void ThreeSections_MainEditingKeypad_WithTheKeyCountsOfTheRealKeyboard()
        {
            KeyboardLayout layout = Layout();
            Assert.That(layout.Sections.Count, Is.EqualTo(3));
            Assert.That(Section(layout, "Main").Keys.Count, Is.EqualTo(15 + 16 + 15 + 15 + 13 + 1), "function row, four typing rows, space");
            Assert.That(Section(layout, "Editing").Keys.Count, Is.EqualTo(3 * 7));
            Assert.That(Section(layout, "Keypad").Keys.Count, Is.EqualTo(5 * 6 + 3), "five keys in six rows, three in the last (0 is two wide, ENTER two tall)");
            Assert.That(Section(layout, "Editing").OriginColumn, Is.GreaterThan(16), "the editing cluster is right of the main block");
            Assert.That(Section(layout, "Keypad").OriginColumn, Is.GreaterThan(Section(layout, "Editing").OriginColumn + 3), "the keypad is right of the editing cluster");
        }

        [Test]
        public void Letters_SendLowercase_UppercaseWithShift_ControlCodesWithCtrl()
        {
            KeyboardLayout layout = Layout();
            for (char c = 'a'; c <= 'z'; c++)
            {
                AssertCodes(layout, c.ToString(), c, c - 0x20, c - 0x60);
            }
        }

        [Test]
        public void Digits_SendTheirAscii_AndTheNorwegianShiftedSymbols()
        {
            KeyboardLayout layout = Layout();
            AssertCodes(layout, "1", 0x31, 0x21, -1);
            AssertCodes(layout, "2", 0x32, 0x22, -1);
            AssertCodes(layout, "3", 0x33, 0x23, -1);
            AssertCodes(layout, "7", 0x37, 0x2F, -1);
            AssertCodes(layout, "0", 0x30, 0x3D, -1);
            AssertCodes(layout, "+", 0x2B, 0x3F, -1);
            AssertCodes(layout, "@", 0x40, 0x60, 0x00);
            AssertCodes(layout, "<", 0x3C, 0x3E, -1);
            AssertCodes(layout, ",", 0x2C, 0x3B, -1);
            AssertCodes(layout, ".", 0x2E, 0x3A, -1);
            AssertCodes(layout, "-", 0x2D, 0x5F, 0x1F);
            AssertCodes(layout, "'", 0x27, 0x2A, -1);
            AssertCodes(layout, "^", 0x5E, 0x7E, 0x1E);
        }

        [Test]
        public void TheNordicLetters_SendTheCodesOfTheirCharacterSetPositions()
        {
            KeyboardLayout layout = Layout();
            AssertCodes(layout, "æ", 0x7B, 0x5B, 0x1B);
            AssertCodes(layout, "ø", 0x7C, 0x5C, 0x1C);
            AssertCodes(layout, "å", 0x7D, 0x5D, 0x1D);
        }

        [Test]
        public void TheProgrammableKeys_P1ToP8()
        {
            KeyboardLayout layout = Layout();
            for (int i = 0; i < 8; i++)
            {
                AssertCodes(layout, "P" + (i + 1), 0xA0 + i, 0xA8 + i, 0x81 + i);
                Assert.That(Key(layout, "P" + (i + 1)).Category, Is.EqualTo(KeyCategory.Function));
            }
        }

        /// <summary>
        /// The keys a PC keyboard has no name for: the reason the on-screen keyboard exists.
        /// </summary>
        [Test]
        public void TheEditingKeys_ThatAPcKeyboardDoesNotHave()
        {
            KeyboardLayout layout = Layout();
            AssertCodes(layout, "DEL CHAR", 0x01, -1, 0xC0);
            AssertCodes(layout, "ER LINE", 0x04, -1, 0x89);
            AssertCodes(layout, "ER PAGE", 0x19, -1, 0x8B);
            AssertCodes(layout, "ROLL ↑", 0x0C, -1, 0xC6);
            AssertCodes(layout, "ROLL ↓", 0x17, -1, 0xC5);
            AssertCodes(layout, "SI SO", 0x15, -1, 0xD7);
            AssertCodes(layout, "⇤", 0xCA, -1, 0xCA);
            AssertCodes(layout, "⇥", 0x09, -1, 0x99);
            AssertCodes(layout, "↑", 0xB1, -1, -1);
            AssertCodes(layout, "↓", 0xB2, -1, -1);
            AssertCodes(layout, "→", 0xB3, -1, -1);
            AssertCodes(layout, "←", 0x08, -1, -1);
            AssertCodes(layout, "⌂", 0xB8, -1, -1);
            AssertCodes(layout, "CSI", 0x9B, -1, 0x93);
            AssertCodes(layout, "ESC", 0xDB, -1, -1);
            AssertCodes(layout, "LF", 0x9A, -1, -1);
            AssertCodes(layout, "CR", TdvKeyboard.KeyCodeReturn, -1, -1);
            AssertCodes(layout, "DEL", 0x7F, -1, -1);
            AssertCodes(layout, "BREAK", 0xFE, 0xF9, 0xF4);
            AssertCodes(layout, "MODE", TdvKeyboard.KeyCodeMode, TdvKeyboard.KeyCodeMode, -1);
        }

        [Test]
        public void TheLeftArrowInTheEditingCluster_SendsItsOwnCode_NotBackspace()
        {
            // Two keys are labelled with a left arrow: Backspace in the main block (0x08) and the
            // cursor key in the editing cluster (0xB4). The terminal sends 0x08 to the host for both.
            KeyboardLayout layout = Layout();
            KeyboardSection editing = Section(layout, "Editing");
            int found = 0;
            for (int i = 0; i < editing.Keys.Count; i++)
            {
                KeyDefinition key = editing.Keys[i];
                if (key.Legends.Count == 1 && key.Legends[0].Text == "←")
                {
                    Assert.That(CodeFor(key, KeyModifier.None), Is.EqualTo(0xB4));
                    found++;
                }
            }
            Assert.That(found, Is.EqualTo(1));
        }

        [Test]
        public void TheKeypad_SendsItsOwnCodes()
        {
            KeyboardLayout layout = Layout();
            KeyboardSection keypad = Section(layout, "Keypad");
            Dictionary<string, int> expected = new Dictionary<string, int>
            {
                ["0"] = 0xE0,
                ["1"] = 0xE1,
                ["2"] = 0xE2,
                ["3"] = 0xE3,
                ["4"] = 0xE4,
                ["5"] = 0xE5,
                ["6"] = 0xE6,
                ["7"] = 0xE7,
                ["8"] = 0xE8,
                ["9"] = 0xE9,
                ["-"] = 0xEA,
                ["."] = 0xEB,
                ["SP"] = 0xEC,
                ["ENTER"] = TdvKeyboard.KeyCodeKeypadEnter,
                ["="] = 0x3D,
                ["+"] = 0x2B,
            };
            int checkedKeys = 0;
            for (int i = 0; i < keypad.Keys.Count; i++)
            {
                KeyDefinition key = keypad.Keys[i];
                if (key.Legends.Count == 1 && expected.TryGetValue(key.Legends[0].Text, out int code))
                {
                    Assert.That(CodeFor(key, KeyModifier.None), Is.EqualTo(code), "keypad " + key.Legends[0].Text);
                    checkedKeys++;
                }
            }
            Assert.That(checkedKeys, Is.EqualTo(expected.Count));
        }

        [Test]
        public void BlankCapsWithACode_ShowTheCodeSmall_SoTheyAreNotAMystery()
        {
            KeyboardLayout layout = Layout();
            List<KeyDefinition> keys = AllKeys(layout);
            int blanks = 0;
            for (int i = 0; i < keys.Count; i++)
            {
                KeyDefinition key = keys[i];
                if (key.Legends.Count == 1 && key.Legends[0].Style == LegendStyle.Small && key.Legends[0].Position == LegendPosition.Center)
                {
                    blanks++;
                    int code = CodeFor(key, KeyModifier.None);
                    Assert.That(code, Is.GreaterThanOrEqualTo(0), "a blank cap with a small legend has a code");
                    Assert.That(key.Legends[0].Text, Is.EqualTo(code.ToString("X2")), "and the legend is that code");
                }
            }
            // Row G: 0F, 0E, 02, 03. Editing: 10, 09, 11, 14, 1A, 12, 13, 06, 05. Keypad: 80..86, 16, 1E, 1F, BF, BE.
            Assert.That(blanks, Is.EqualTo(4 + 9 + 12));
        }

        [Test]
        public void KeysWithNoCodeInTheTable_SendNothing()
        {
            KeyboardLayout layout = Layout();
            Assert.That(Key(layout, "CLEAR").Outputs.Count, Is.EqualTo(0));
            Assert.That(Key(layout, "CAPS").Outputs.Count, Is.EqualTo(0));
            KeyDefinition line = Key(layout, "LINE");
            Assert.That(CodeFor(line, KeyModifier.None), Is.EqualTo(-1), "LINE alone is a toggle inside the keyboard");
            Assert.That(CodeFor(line, KeyModifier.Shift), Is.EqualTo(TdvKeyboard.KeyCodeMode), "SHIFT+LINE is MODE");
        }

        [Test]
        public void Modifiers_LatchAndHoldTheHostKey()
        {
            KeyboardLayout layout = Layout();
            KeyboardSection main = Section(layout, "Main");
            int shifts = 0;
            for (int i = 0; i < main.Keys.Count; i++)
            {
                KeyDefinition key = main.Keys[i];
                if (key.Legends.Count == 1 && key.Legends[0].Text == "SHIFT")
                {
                    shifts++;
                    Assert.That(key.IsModifier, Is.True);
                    Assert.That(key.LatchModifier, Is.EqualTo(KeyModifier.Shift));
                    Assert.That(key.Outputs[0].Kind, Is.EqualTo(KeyOutputKind.HostKey));
                    Assert.That(key.Width, Is.EqualTo(1.5));
                }
            }
            Assert.That(shifts, Is.EqualTo(2));
            Assert.That(Key(layout, "LOCK").LatchModifier, Is.EqualTo(KeyModifier.Shift));
            Assert.That(Key(layout, "LOCK").Outputs[0].Key, Is.EqualTo(HostKey.LeftShift));
            Assert.That(Key(layout, "CTRL").LatchModifier, Is.EqualTo(KeyModifier.Ctrl));
            Assert.That(Key(layout, "CTRL").Outputs[0].Key, Is.EqualTo(HostKey.LeftCtrl));
        }

        [Test]
        public void TheBigKeys_HaveTheirSizes()
        {
            KeyboardLayout layout = Layout();
            Assert.That(Key(layout, "CR").Height, Is.EqualTo(2));
            Assert.That(Key(layout, "CR").Width, Is.EqualTo(1.5));
            Assert.That(Key(layout, "ENTER").Height, Is.EqualTo(2));
            Assert.That(Key(layout, "P1").Width, Is.EqualTo(TdvKeyboardLayout.FunctionKeyWidth));
            // The space bar is the one key with no legend and a width of eight.
            KeyboardSection main = Section(layout, "Main");
            KeyDefinition? space = null;
            for (int i = 0; i < main.Keys.Count; i++)
            {
                if (main.Keys[i].Width == 8) space = main.Keys[i];
            }
            Assert.That(space, Is.Not.Null);
            Assert.That(CodeFor(space!, KeyModifier.None), Is.EqualTo(0x20));
            // The keypad 0 is two wide.
            KeyboardSection keypad = Section(layout, "Keypad");
            for (int i = 0; i < keypad.Keys.Count; i++)
            {
                if (CodeFor(keypad.Keys[i], KeyModifier.None) == 0xE0) Assert.That(keypad.Keys[i].Width, Is.EqualTo(2));
            }
        }

        [Test]
        public void NoTwoKeysOverlap_InAnySection()
        {
            KeyboardLayout layout = Layout();
            for (int s = 0; s < layout.Sections.Count; s++)
            {
                IReadOnlyList<KeyDefinition> keys = layout.Sections[s].Keys;
                for (int a = 0; a < keys.Count; a++)
                {
                    for (int b = a + 1; b < keys.Count; b++)
                    {
                        bool apart = keys[a].Column + keys[a].Width <= keys[b].Column + 1e-9
                            || keys[b].Column + keys[b].Width <= keys[a].Column + 1e-9
                            || keys[a].Row + keys[a].Height <= keys[b].Row + 1e-9
                            || keys[b].Row + keys[b].Height <= keys[a].Row + 1e-9;
                        Assert.That(apart, Is.True, $"{layout.Sections[s].Name}: keys {a} and {b} overlap");
                    }
                }
            }
        }

        /// <summary>
        /// Pressing the on-screen keys the way the host's controller does: the codes reach the
        /// terminal's keyboard line, shifted and controlled by the latched modifiers.
        /// </summary>
        [Test]
        public void PressingTheKeys_PutsTheirCodesOnTheKeyboardLine()
        {
            TDV2215Machine machine = TestMachine.New();
            List<byte> sent = new List<byte>();
            machine.Keyboard.OnTransmit += sent.Add;
            KeyboardLayout layout = ((IVirtualKeyboardMachine)machine).GetKeyboardLayout();
            Driver driver = new Driver(machine);

            driver.Click(Key(layout, "a"));
            driver.Click(Key(layout, "SHIFT"));
            driver.Click(Key(layout, "a"));
            driver.Click(Key(layout, "SHIFT"));
            driver.Click(Key(layout, "CTRL"));
            driver.Click(Key(layout, "a"));
            driver.Click(Key(layout, "CTRL"));
            driver.Click(Key(layout, "ROLL ↑"));
            driver.Click(Key(layout, "DEL CHAR"));
            driver.Click(Key(layout, "ER PAGE"));
            driver.Click(Key(layout, "CLEAR"));
            driver.Click(Key(layout, "ENTER"));

            // The keyboard line carries one byte per character time; let the queue drain. The
            // firmware's own power-on commands to the keyboard are answered on the same line, so
            // only the first seven bytes are the keys.
            machine.Run(40_000);
            Assert.That(sent.Count, Is.GreaterThanOrEqualTo(7));
            Assert.That(sent.GetRange(0, 7), Is.EqualTo(new byte[] { 0x61, 0x41, 0x01, 0x0C, 0x01, 0x19, TdvKeyboard.KeyCodeKeypadEnter }));
        }

        [Test]
        public void ALatchedShift_AlsoShiftsThePhysicalKeyboard()
        {
            TDV2215Machine machine = TestMachine.New();
            List<byte> sent = new List<byte>();
            machine.Keyboard.OnTransmit += sent.Add;
            KeyboardLayout layout = ((IVirtualKeyboardMachine)machine).GetKeyboardLayout();
            Driver driver = new Driver(machine);

            driver.Click(Key(layout, "LOCK"));
            machine.KeyDown(HostKey.B);
            machine.KeyUp(HostKey.B);
            driver.Click(Key(layout, "LOCK"));
            machine.Run(50_000);
            machine.KeyDown(HostKey.B);
            machine.KeyUp(HostKey.B);
            machine.Run(50_000);
            Assert.That(sent, Is.EqualTo(new byte[] { 0x42, 0x62 }));
        }

        /// <summary>
        /// The on-screen keyboard end to end: a key clicked on it is echoed by the firmware on a
        /// terminal booted local.
        /// </summary>
        [Test]
        public void ALocalTerminal_EchoesAKeyClickedOnTheOnScreenKeyboard()
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            machine.Reset();
            machine.Run(6_000_000);
            KeyboardLayout layout = ((IVirtualKeyboardMachine)machine).GetKeyboardLayout();
            Driver driver = new Driver(machine);

            driver.Click(Key(layout, "x"));
            machine.Run(300_000);
            driver.Click(Key(layout, "SHIFT"));
            driver.Click(Key(layout, "y"));
            machine.Run(300_000);
            driver.Click(Key(layout, "SHIFT"));
            machine.Run(1_000_000);

            Assert.That(machine.Display.GetRowText(0), Does.StartWith("xY"));
        }

        /// <summary>
        /// Plays a key's outputs the way the host's VirtualKeyboardController does, without the
        /// hosting package: characters to TextInput, host keys as a press and release, key codes
        /// to <see cref="IKeyCodeMachine.SendKeyCode"/>, modifiers latched and their host key held.
        /// </summary>
        private sealed class Driver
        {
            private readonly TDV2215Machine _machine;
            private readonly HashSet<KeyModifier> _latched = new HashSet<KeyModifier>();
            private KeyModifier _active = KeyModifier.None;

            public Driver(TDV2215Machine machine)
            {
                _machine = machine;
            }

            public void Click(KeyDefinition key)
            {
                if (key.IsModifier)
                {
                    HostKey held = HostOutput(key);
                    if (_latched.Contains(key.LatchModifier))
                    {
                        _latched.Remove(key.LatchModifier);
                        _active = KeyModifier.None;
                        if (held != HostKey.None) _machine.KeyUp(held);
                    }
                    else
                    {
                        _latched.Add(key.LatchModifier);
                        _active = key.LatchModifier;
                        if (held != HostKey.None) _machine.KeyDown(held);
                    }
                    return;
                }

                KeyOutput? output = key.ResolveOutput(_active);
                if (output == null) return;
                switch (output.Kind)
                {
                    case KeyOutputKind.Character:
                        _machine.TextInput(output.Character);
                        break;
                    case KeyOutputKind.HostKey:
                        _machine.KeyDown(output.Key);
                        _machine.KeyUp(output.Key);
                        break;
                    case KeyOutputKind.KeyCode:
                        ((IKeyCodeMachine)_machine).SendKeyCode(output.KeyCode);
                        break;
                    default:
                        break;
                }
            }

            private static HostKey HostOutput(KeyDefinition key)
            {
                for (int i = 0; i < key.Outputs.Count; i++)
                {
                    if (key.Outputs[i].Kind == KeyOutputKind.HostKey) return key.Outputs[i].Key;
                }
                return HostKey.None;
            }
        }
    }
}
