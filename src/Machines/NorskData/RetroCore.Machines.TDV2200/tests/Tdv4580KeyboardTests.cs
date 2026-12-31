//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.Abstractions.Input;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>
    /// The 4580 keyboard: codes read from ROM 965313, checked against the manufacturer's layout file
    /// ("Keyboard Layout-Definitions 965313 -0-.txt").
    /// </summary>
    [TestFixture]
    public class Tdv4580KeyboardTests
    {
        private readonly List<byte> _sent = new List<byte>();

        [Test]
        public void LayoutIdQuery_Sends531300_FromTheRom()
        {
            Tdv4580Keyboard keyboard = NewKeyboard();
            keyboard.ProcessCommand(0x2F); // operation 16
            DrainLine(keyboard);
            Assert.That(Text(), Is.EqualTo("531300"));
        }

        [Test]
        public void LetterA_SendsLowerUpperAndControl()
        {
            Tdv4580Keyboard keyboard = NewKeyboard();
            Press(keyboard, HostKey.A);
            keyboard.KeyDown(HostKey.LeftShift);
            Press(keyboard, HostKey.A);
            keyboard.KeyUp(HostKey.LeftShift);
            keyboard.KeyDown(HostKey.LeftCtrl);
            Press(keyboard, HostKey.A);
            keyboard.KeyUp(HostKey.LeftCtrl);
            DrainLine(keyboard);
            // C1: A, flags 0F, 61 41 01.
            Assert.That(_sent, Is.EqualTo(new byte[] { 0x61, 0x41, 0x01 }));
        }

        [Test]
        public void ControlOne_SendsTheFfPrefix_ThenItsCode()
        {
            Tdv4580Keyboard keyboard = NewKeyboard();
            keyboard.KeyDown(HostKey.LeftCtrl);
            Press(keyboard, HostKey.D1);
            keyboard.KeyUp(HostKey.LeftCtrl);
            DrainLine(keyboard);
            // E1: 1 !, flags 1F, control "FF 86".
            Assert.That(_sent, Is.EqualTo(new byte[] { 0xFF, 0x86 }));
        }

        [Test]
        public void ControlZero_SendsOneByte_WithoutThePrefix()
        {
            Tdv4580Keyboard keyboard = NewKeyboard();
            keyboard.KeyDown(HostKey.LeftCtrl);
            Press(keyboard, HostKey.D0);
            keyboard.KeyUp(HostKey.LeftCtrl);
            DrainLine(keyboard);
            // E10: 0 =, flags 0F, control 1F.
            Assert.That(_sent, Is.EqualTo(new byte[] { 0x1F }));
        }

        /// <summary>
        /// The PC Tab key presses tab right (A49), the same key as Alt + T (Ronny 2026-12-11: NOTIS-BG
        /// moves to the next form field only on A49), and not the TAB key left of Q (F47, codes 87 / D3).
        /// </summary>
        [Test]
        public void PcTab_PressesTabRightA49_SameAsAltT()
        {
            Tdv4580Keyboard keyboard = NewKeyboard();
            Press(keyboard, HostKey.Tab);
            keyboard.KeyDown(HostKey.LeftShift);
            Press(keyboard, HostKey.Tab);
            keyboard.KeyUp(HostKey.LeftShift);
            DrainLine(keyboard);
            byte[] tab = _sent.ToArray();
            _sent.Clear();

            Tdv4580Keyboard second = NewKeyboard();
            second.KeyDown(HostKey.LeftAlt);
            Press(second, HostKey.T);
            second.KeyDown(HostKey.LeftShift);
            Press(second, HostKey.T);
            second.KeyUp(HostKey.LeftShift);
            second.KeyUp(HostKey.LeftAlt);
            DrainLine(second);

            Assert.That(tab.Length, Is.EqualTo(2), "one code plain, one shifted");
            Assert.That(tab, Is.EqualTo(_sent.ToArray()), "PC Tab sends what Alt + T sends");
            Assert.That(tab, Is.Not.EqualTo(new byte[] { 0x87, 0xD3 }), "not the F47 codes");
        }

        /// <summary>
        /// Ctrl + Tab presses the TAB key left of Q (F47, codes 87 / D3 plain and shifted): NOTIS-WP
        /// sets and removes tab stops with it (Ronny 2026-12-11).
        /// </summary>
        [Test]
        public void CtrlTab_PressesTheTabKeyF47()
        {
            Tdv4580Keyboard keyboard = NewKeyboard();
            keyboard.KeyDown(HostKey.LeftCtrl);
            Press(keyboard, HostKey.Tab);
            keyboard.KeyDown(HostKey.LeftShift);
            Press(keyboard, HostKey.Tab);
            keyboard.KeyUp(HostKey.LeftShift);
            keyboard.KeyUp(HostKey.LeftCtrl);
            DrainLine(keyboard);
            Assert.That(_sent, Is.EqualTo(new byte[] { 0x87, 0xD3 }));
        }

        /// <summary>
        /// PC Backspace is E14, the 4580 key in the same place (DEL, 7F, which SINTRAN erases on),
        /// not cursor left B47 (08): Ronny 2026-12-11.
        /// </summary>
        [Test]
        public void PcBackspace_PressesE14_Sends7F()
        {
            Tdv4580Keyboard keyboard = NewKeyboard();
            Assert.That(Tdv4580Keyboard.PositionName(keyboard.PositionForHostKey(HostKey.Back)), Is.EqualTo("E14"));
            Assert.That(Tdv4580Keyboard.PositionName(keyboard.PositionForHostKey(HostKey.Left)), Is.EqualTo("B47"));
        }

        /// <summary>
        /// PC End is SLUTT (EXIT, G54) and PC Home is HOME (B48), as in the other TDV emulators.
        /// NOTIS-BG leaves on SLUTT; F12, the other SLUTT key, is often taken by the host window.
        /// </summary>
        [Test]
        public void EndIsSlutt_AndHomeIsHome()
        {
            Tdv4580Keyboard keyboard = NewKeyboard();
            Assert.That(keyboard.PositionForHostKey(HostKey.End), Is.EqualTo(Tdv4580Keyboard.PositionOf("G54")));
            Assert.That(keyboard.PositionForHostKey(HostKey.Home), Is.EqualTo(Tdv4580Keyboard.PositionOf("B48")));
        }

        /// <summary>
        /// Alt + U is FUNK (G51), a key the PC lacks: it sends G51's own ROM codes, plain and with
        /// Shift. Ctrl + Alt (AltGr on Windows) is not taken, so Ctrl + Alt + U is Ctrl + U.
        /// </summary>
        [Test]
        public void AltU_PressesFunkG51_AndAltGrIsNotTaken()
        {
            Tdv4580Keyboard keyboard = NewKeyboard();
            int g51 = Tdv4580Keyboard.PositionOf("G51");
            Assert.That(keyboard.PositionForAltHostKey(HostKey.U), Is.EqualTo(g51));
            Span<byte> codes = stackalloc byte[2];
            List<byte> expected = new List<byte>();
            int n = keyboard.CodesFor(g51, false, false, false, codes);
            for (int i = 0; i < n; i++)
            {
                expected.Add(codes[i]);
            }
            n = keyboard.CodesFor(g51, true, false, false, codes);
            for (int i = 0; i < n; i++)
            {
                expected.Add(codes[i]);
            }
            n = keyboard.CodesFor(Tdv4580Keyboard.PositionOf("D7"), false, false, true, codes);
            for (int i = 0; i < n; i++)
            {
                expected.Add(codes[i]);
            }
            Assert.That(expected.Count, Is.GreaterThan(2), "G51 sends codes plain and shifted");

            keyboard.KeyDown(HostKey.LeftAlt);
            Press(keyboard, HostKey.U);
            keyboard.KeyDown(HostKey.LeftShift);
            Press(keyboard, HostKey.U);
            keyboard.KeyUp(HostKey.LeftShift);
            keyboard.KeyDown(HostKey.LeftCtrl);
            Press(keyboard, HostKey.U);
            keyboard.KeyUp(HostKey.LeftCtrl);
            keyboard.KeyUp(HostKey.LeftAlt);
            DrainLine(keyboard);
            Assert.That(_sent, Is.EqualTo(expected));
        }

        /// <summary>
        /// The keyboard line runs at the rate the 9 S firmware programs: U93 0936 (MVI A,92h at 0936, OUT 10h at 0938) writes 92h to the
        /// keyboard MC6850 (divide by 64), and 153.6 kHz / 64 is 2400 bit/s, ten bits per character.
        /// </summary>
        [Test]
        public void KeyboardLine_IsTheRateTheFirmwareSetsUp()
        {
            byte[] u93 = Tdv2200TestRoms.U93;
            Assert.That(u93[0x936], Is.EqualTo(0x3E));
            Assert.That(u93[0x937], Is.EqualTo(0x92), "control value");
            Assert.That(u93[0x938], Is.EqualTo(0xD3));
            Assert.That(u93[0x939], Is.EqualTo(0x10), "keyboard MC6850 control port");
            Assert.That(u93[0x937] & 0x03, Is.EqualTo(0x02), "divide by 64");
            Assert.That(RetroCore.Machines.TdvFamily.TdvKeyboardBase.LineBaud, Is.EqualTo(153_600.0 / 64.0));
            Assert.That(RetroCore.Machines.TdvFamily.TdvKeyboardBase.BytesPerSecond, Is.EqualTo(RetroCore.Machines.TdvFamily.TdvKeyboardBase.LineBaud / 10.0));
        }

        /// <summary>
        /// CAPS flips on each press and tells the terminal: FF C1 on, FF C0 off (ROM L01CD).
        /// </summary>
        [Test]
        public void Caps_TogglesAndSendsFfC1ThenFfC0()
        {
            Tdv4580Keyboard keyboard = NewKeyboard();
            Press(keyboard, HostKey.CapsLock);
            Assert.That(keyboard.CapsOn, Is.True);
            Press(keyboard, HostKey.CapsLock);
            Assert.That(keyboard.CapsOn, Is.False);
            DrainLine(keyboard);
            Assert.That(_sent, Is.EqualTo(new byte[] { 0xFF, 0xC1, 0xFF, 0xC0 }));
        }

        /// <summary>
        /// LOCK sends nothing and gives letters their shifted code; Shift releases it (ROM L0197,
        /// L018D). A key that is Shift-only (flag bit 2, G9 MERK) sends nothing under LOCK.
        /// </summary>
        [Test]
        public void Lock_ShiftsLetters_DisablesShiftOnlyKeys_AndShiftReleasesIt()
        {
            Tdv4580Keyboard keyboard = NewKeyboard();
            Press(keyboard, HostKey.Scroll);
            Assert.That(keyboard.ShiftLock, Is.True);
            Press(keyboard, HostKey.A);
            Span<byte> codes = stackalloc byte[2];
            Assert.That(keyboard.CodesFor(Tdv4580Keyboard.PositionOf("G9"), false, true, false, codes), Is.EqualTo(0));
            Assert.That(keyboard.CodesFor(Tdv4580Keyboard.PositionOf("G9"), true, false, false, codes), Is.EqualTo(1));
            keyboard.KeyDown(HostKey.LeftShift);
            keyboard.KeyUp(HostKey.LeftShift);
            Assert.That(keyboard.ShiftLock, Is.False);
            Press(keyboard, HostKey.A);
            DrainLine(keyboard);
            Assert.That(_sent, Is.EqualTo(new byte[] { 0x41, 0x61 }));
        }

        [Test]
        public void ModeIsControlHjelp()
        {
            Tdv4580Keyboard keyboard = NewKeyboard();
            Press(keyboard, HostKey.F11);
            keyboard.KeyDown(HostKey.LeftCtrl);
            Press(keyboard, HostKey.F11);
            keyboard.KeyUp(HostKey.LeftCtrl);
            DrainLine(keyboard);
            // G53: HJELP [MODE], flags 0D, CB B7 F8.
            Assert.That(_sent, Is.EqualTo(new byte[] { 0xCB, 0xF8 }));
        }

        [Test]
        public void TextInput_FindsTheKeyThatCarriesTheCharacter()
        {
            Tdv4580Keyboard keyboard = NewKeyboard();
            keyboard.TextInput('q');
            keyboard.TextInput('"');
            keyboard.TextInput('\r');
            DrainLine(keyboard);
            // D1 q = 71; E2 shifted = 22; C13 carriage return = CD.
            Assert.That(_sent, Is.EqualTo(new byte[] { 0x71, 0x22, 0xCD }));
        }

        /// <summary>
        /// Text input presses the key whose legend shows the character and sends that key's ROM
        /// codes, which are codes by key position, not the character (layout file 965313).
        /// </summary>
        [Test]
        public void TextInput_PressesTheKeyWithTheLegend_AndSendsItsRomCode()
        {
            Tdv4580Keyboard keyboard = NewKeyboard();
            keyboard.TextInput('-');
            keyboard.TextInput(':');
            keyboard.TextInput('+');
            keyboard.TextInput('{');
            DrainLine(keyboard);
            // B10 "- _" normal 2F; B9 ". :" shifted 3E; E11 "+ ?" normal 2D; C11 (AE) normal 3A.
            Assert.That(_sent, Is.EqualTo(new byte[] { 0x2F, 0x3E, 0x2D, 0x3A }));
        }

        /// <summary>
        /// The on-screen keys show their printed legends, not the ROM's position codes read as
        /// characters (B10's codes are 2F and 3F, its keycap says "- _").
        /// </summary>
        [Test]
        public void OnScreenLayout_ShowsTheKeycapLegends()
        {
            Tdv4580Keyboard keyboard = NewKeyboard();
            KeyboardLayout layout = Tdv4580KeyboardLayout.Build(keyboard);
            StringBuilder labels = new StringBuilder();
            for (int s = 0; s < layout.Sections.Count; s++)
            {
                for (int k = 0; k < layout.Sections[s].Keys.Count; k++)
                {
                    labels.Append('[').Append(layout.Sections[s].Keys[k].Legends[0].Text).Append(']');
                }
            }
            string all = labels.ToString();
            Assert.That(all, Does.Contain("[_\n-]"));
            Assert.That(all, Does.Contain("[?\n+]"));
            Assert.That(all, Does.Contain("[Æ]"));
            Assert.That(all, Does.Not.Contain("[/]"), "B10 labelled by its ROM code");
        }

        [Test]
        public void OnScreenLayout_HasTheKeysOfTheRom()
        {
            Tdv4580Keyboard keyboard = NewKeyboard();
            KeyboardLayout layout = Tdv4580KeyboardLayout.Build(keyboard);
            int keys = 0;
            for (int s = 0; s < layout.Sections.Count; s++)
            {
                keys += layout.Sections[s].Keys.Count;
            }
            // 112 keys of the layout file send something; plus the two SHIFT keys and CTRL.
            Assert.That(keys, Is.GreaterThan(100));
        }

        /// <summary>
        /// The keys have the sizes and colours of the photographed ND 246 keyboard: Return and ENTER
        /// are two rows high, the numeric 0 is two keys wide, the space bar eight, and every row of the
        /// main block ends at the same right edge.
        /// </summary>
        [Test]
        public void OnScreenLayout_HasTheSizesAndColoursOfTheRealKeyboard()
        {
            KeyboardLayout layout = Tdv4580KeyboardLayout.Build(NewKeyboard());
            const string White = "#EBEBE1";
            const string Orange = "#D2A046";
            const string Brown = "#8C5F37";
            AssertKey(layout, "C13", 1, 2, Orange, "\u21B5");
            AssertKey(layout, "B54", 1, 2, White, "E\nN\nT\nE\nR");
            AssertKey(layout, "A51", 2, 1, White, "0");
            AssertKey(layout, "A5", 8, 1, White, "");
            AssertKey(layout, "G1", 1, 1, Brown, "P1");
            AssertKey(layout, "G9", 1, 1, Orange, "MERK");
            AssertKey(layout, "E1", 1, 1, White, "!\n1");
            string[] lastInRow = { "G14", "E14", "D13", "C13" };
            for (int i = 0; i < lastInRow.Length; i++)
            {
                KeyDefinition key = KeyAt(layout, lastInRow[i]);
                Assert.That(key.Column + key.Width, Is.EqualTo(15.46).Within(0.001), lastInRow[i]);
            }
        }

        private static void AssertKey(KeyboardLayout layout, string position, double width, double height, string colour, string print)
        {
            KeyDefinition key = KeyAt(layout, position);
            Assert.That(key.Width, Is.EqualTo(width), position + " width");
            Assert.That(key.Height, Is.EqualTo(height), position + " height");
            Assert.That(key.ColorKey, Is.EqualTo(colour), position + " colour");
            Assert.That(key.Legends[0].Text, Is.EqualTo(print), position + " print");
        }

        private static KeyDefinition KeyAt(KeyboardLayout layout, string position)
        {
            for (int k = 0; k < layout.Sections[0].Keys.Count; k++)
            {
                if (layout.Sections[0].Keys[k].Id == position) return layout.Sections[0].Keys[k];
            }
            throw new AssertionException("no key " + position);
        }

        /// <summary>
        /// A held key repeats by the 4580's own count (965313): the first repeat 113 scans of 17 bit
        /// times after the press (1921 bit times, the 193rd ten-bit tick), then every 7 scans (119
        /// bit times). The host's own auto-repeat key-downs are not new presses. Letting go stops it.
        /// </summary>
        [Test]
        public void HeldKey_RepeatsByTheKeyboardsOwnCount_AndStopsWhenReleased()
        {
            Tdv4580Keyboard keyboard = NewKeyboard();
            keyboard.KeyDown(HostKey.A);
            Tick(keyboard, 192);
            keyboard.KeyDown(HostKey.A);
            keyboard.KeyDown(HostKey.A);
            Assert.That(_sent, Is.EqualTo(new byte[] { 0x61 }), "nothing more before scan 113, host repeats ignored");
            Tick(keyboard, 1);
            Assert.That(_sent.Count, Is.EqualTo(2), "first repeat on the 193rd tick");
            Tick(keyboard, 10);
            Assert.That(_sent.Count, Is.EqualTo(2));
            Tick(keyboard, 1);
            Assert.That(_sent, Is.EqualTo(new byte[] { 0x61, 0x61, 0x61 }), "second repeat 119 bit times later");
            keyboard.KeyUp(HostKey.A);
            Tick(keyboard, 400);
            Assert.That(_sent.Count, Is.EqualTo(3), "released: no more");
        }

        /// <summary>
        /// Ctrl keys never repeat (965313 ActuateCtrlKey sets the no-repeat bit), and the terminal's
        /// command 29h (operation 10, DisableKeyRepeat) stops repeat until 28h switches it back on.
        /// </summary>
        [Test]
        public void CtrlKeys_DoNotRepeat_AndTheTerminalCanSwitchRepeatOff()
        {
            Tdv4580Keyboard keyboard = NewKeyboard();
            keyboard.KeyDown(HostKey.LeftCtrl);
            keyboard.KeyDown(HostKey.D0);
            Tick(keyboard, 400);
            Assert.That(_sent, Is.EqualTo(new byte[] { 0x1F }), "Ctrl+0 once");
            keyboard.KeyUp(HostKey.D0);
            keyboard.KeyUp(HostKey.LeftCtrl);
            _sent.Clear();
            keyboard.ProcessCommand(0x29);
            keyboard.KeyDown(HostKey.A);
            Tick(keyboard, 400);
            Assert.That(_sent, Is.EqualTo(new byte[] { 0x61 }), "repeat off");
            keyboard.ProcessCommand(0x28);
            Tick(keyboard, 400);
            Assert.That(_sent.Count, Is.GreaterThan(1), "repeat on again");
        }

        private Tdv4580Keyboard NewKeyboard()
        {
            _sent.Clear();
            Tdv4580Keyboard keyboard = new Tdv4580Keyboard(Tdv2200TestRoms.Keyboard965313);
            keyboard.OnTransmit += OnTransmit;
            return keyboard;
        }

        private void OnTransmit(byte value)
        {
            _sent.Add(value);
        }

        private static void Press(Tdv4580Keyboard keyboard, HostKey key)
        {
            keyboard.KeyDown(key);
            keyboard.KeyUp(key);
        }

        private static void Tick(Tdv4580Keyboard keyboard, int count)
        {
            for (int i = 0; i < count; i++)
            {
                keyboard.Tick();
            }
        }

        private static void DrainLine(Tdv4580Keyboard keyboard)
        {
            for (int i = 0; i < 80; i++)
            {
                keyboard.Tick();
            }
        }

        private string Text()
        {
            char[] chars = new char[_sent.Count];
            for (int i = 0; i < chars.Length; i++)
            {
                chars[i] = (char)_sent[i];
            }
            return new string(chars);
        }
    }
}
