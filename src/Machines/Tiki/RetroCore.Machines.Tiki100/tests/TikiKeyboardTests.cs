//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.Tiki100.Tests
{
    /// <summary>
    /// The on-screen keyboard of the TIKI-100: places, sizes and print of the photographs on the
    /// Deskthority wiki page "Tiki 100", and the lamps in GRAFIKK and LOCK as the operating system TIKO
    /// lights them.
    /// </summary>
    [TestFixture]
    [Category("Keyboard")]
    public sealed class TikiKeyboardTests
    {
        // Rows as printed, main block first, then the middle block, then the keypad.
        private static readonly string[] s_rows =
        {
            "GRA FIKK|1|2|3|4|5|6|7|8|9|0|+|@|UTVID|SLETT|F1|F2|F3|+|-|*|/",
            "BRYT|CTRL|Q|W|E|R|T|Y|U|I|O|P|Å|^|HJELP|F4|F5|F6|7|8|9|%",
            "ANGRE|LOCK|A|S|D|F|G|H|J|K|L|Ø|Æ|'|↵|⇑|↑|⇓|4|5|6|=",
            "SHIFT|<|Z|X|C|V|B|N|M|,|.|-|SHIFT|←|↖|→|1|2|3|↵",
            "|⇤|↓|⇥|0|.",
        };

        /// <summary>
        /// Every row has the keys of the photograph in the same order, and no other key.
        /// </summary>
        [Test]
        public void Rows_HaveTheKeysOfTheRealKeyboard()
        {
            KeyDefinition[] keys = Sorted();
            for (int row = 0; row < s_rows.Length; row++)
            {
                string printed = string.Empty;
                bool first = true;
                for (int i = 0; i < keys.Length; i++)
                {
                    if (keys[i].Row != row) continue;
                    printed += (first ? string.Empty : "|") + PrintOf(keys[i]);
                    first = false;
                }
                Assert.That(printed, Is.EqualTo(s_rows[row]), "row " + row);
            }
        }

        /// <summary>
        /// The keys with two signs are those of the main block; on the keypad every key has one.
        /// </summary>
        [Test]
        public void SecondSigns_StandOnTheMainBlockOnly()
        {
            KeyDefinition[] keys = Sorted();
            string upper = string.Empty;
            for (int row = 0; row < 4; row++)
            {
                for (int i = 0; i < keys.Length; i++)
                {
                    if (keys[i].Row != row) continue;
                    for (int n = 0; n < keys[i].Legends.Count; n++)
                    {
                        if (keys[i].Legends[n].Position == LegendPosition.Center) continue;
                        Assert.That(keys[i].Column, Is.LessThan(15), keys[i].Legends[n].Text);
                        upper += keys[i].Legends[n].Text;
                    }
                }
            }
            Assert.That(upper, Is.EqualTo("!\"#$%&/()=?`|*>;:_"));
        }

        /// <summary>
        /// The two tall orange keys send Return, and the wide keys have the measured widths.
        /// </summary>
        [Test]
        public void LargeKeys_HaveTheirSizes()
        {
            KeyDefinition[] keys = Sorted();
            int tall = 0;
            for (int i = 0; i < keys.Length; i++)
            {
                KeyDefinition key = keys[i];
                if (key.Height == 2)
                {
                    tall++;
                    Assert.That(PrintOf(key), Is.EqualTo("↵"));
                }
                if (PrintOf(key) == "SHIFT") Assert.That(key.Width, Is.EqualTo(1.73));
                if (PrintOf(key).Length == 0) Assert.That((key.Column, key.Width), Is.EqualTo((3.73, 8.0)), "space bar");
                Assert.That(key.Shape?.TopColor, Is.Not.Null, PrintOf(key) + " has a round top");
            }
            Assert.That(tall, Is.EqualTo(2));
        }

        /// <summary>
        /// TIKO lights the lamp of LOCK and of GRAFIKK when the key is pressed and puts it out at the next
        /// press, and never the other lamp.
        /// </summary>
        [Test]
        public void Lamps_FollowLockAndGraphics()
        {
            Tiki100Machine machine = new Tiki100Machine();
            string disk = Path.Combine(RetroCorePaths.ResolveUserDataRoot(), "Machines", "Tiki100", "Media", "Disks", "tiko_kjerne_v4.01.dsk");
            Assert.That(machine.MountFloppy(0, disk, copyToMemory: true, writeProtected: true), Is.True, disk);
            Assert.That(RunUntil(machine, graphics: false, shift: false, 40_000_000), Is.True, "TIKO puts both lamps out when it is ready");

            Press(machine, HostKey.CapsLock);
            Assert.That(RunUntil(machine, graphics: false, shift: true, 4_000_000), Is.True, "LOCK on");
            Press(machine, HostKey.CapsLock);
            Assert.That(RunUntil(machine, graphics: false, shift: false, 4_000_000), Is.True, "LOCK off");
            Press(machine, HostKey.Oem3);
            Assert.That(RunUntil(machine, graphics: true, shift: false, 4_000_000), Is.True, "GRAFIKK on");
            Press(machine, HostKey.Oem3);
            Assert.That(RunUntil(machine, graphics: false, shift: false, 4_000_000), Is.True, "GRAFIKK off");
        }

        private static void Press(Tiki100Machine machine, HostKey key)
        {
            IInputMachine input = machine;
            input.KeyDown(key);
            machine.Run(200_000);
            input.KeyUp(key);
            machine.Run(200_000);
        }

        private static bool RunUntil(IVirtualKeyboardMachine keyboard, bool graphics, bool shift, int limit)
        {
            for (int done = 0; done <= limit; done += 100_000)
            {
                Assert.That(keyboard.TryGetIndicatorState("grafikk", out bool isGraphics), Is.True);
                Assert.That(keyboard.TryGetIndicatorState("lock", out bool isShift), Is.True);
                if (isGraphics == graphics && isShift == shift) return true;
                ((MachineBase)keyboard).Run(100_000);
            }
            return false;
        }

        private static KeyDefinition[] Sorted()
        {
            IVirtualKeyboardMachine machine = new Tiki100Machine();
            KeyboardLayout layout = machine.GetKeyboardLayout();
            Assert.That(layout.Sections.Count, Is.EqualTo(1));
            KeyDefinition[] keys = new KeyDefinition[layout.Sections[0].Keys.Count];
            double[] columns = new double[keys.Length];
            for (int i = 0; i < keys.Length; i++)
            {
                keys[i] = layout.Sections[0].Keys[i];
                columns[i] = keys[i].Column;
            }
            Array.Sort(columns, keys);
            return keys;
        }

        private static string PrintOf(KeyDefinition key)
        {
            for (int i = 0; i < key.Legends.Count; i++)
            {
                if (key.Legends[i].Position == LegendPosition.Center) return key.Legends[i].Text.Replace('\n', ' ');
            }
            return string.Empty;
        }
    }
}
