//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;
using RetroCore.Machines.ZXSpectrum.Joystick;
using RetroCore.Abstractions.Controllers;
using RetroCore.Machines.ZXSpectrum.Keyboard;
using NUnit.Framework;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    [TestFixture]
    public class ZXSpectrumKeyboardTests
    {
        // Read the column bits (0-4) for a single half-row, active-low → pressed = 0.
        private static byte RowSelectFor(int row) => (byte)(~(1 << row) & 0xFF);

        [Test]
        public void KeyDown_A_ShowsOnRow1Col0()
        {
            ZXSpectrumKeyboard kb = new ZXSpectrumKeyboard();
            kb.KeyDown(HostKey.A);   // A = electrical row 1, col 0
            byte cols = kb.ReadRows(RowSelectFor(1));
            Assert.That(cols & 0x01, Is.EqualTo(0), "A pressed → col0 bit low on row 1");
            Assert.That(kb.ReadRows(RowSelectFor(2)) & 0x1F, Is.EqualTo(0x1F), "other rows unaffected");
        }

        [Test]
        public void KeyDown_Space_ShowsOnRow7Col0()
        {
            ZXSpectrumKeyboard kb = new ZXSpectrumKeyboard();
            kb.KeyDown(HostKey.Space);   // SPACE = row 7, col 0
            Assert.That(kb.ReadRows(RowSelectFor(7)) & 0x01, Is.EqualTo(0));
        }

        [Test]
        public void KeyDown_Digit1_ShowsOnRow3Col0()
        {
            ZXSpectrumKeyboard kb = new ZXSpectrumKeyboard();
            kb.KeyDown(HostKey.D1);   // '1' = row 3, col 0
            Assert.That(kb.ReadRows(RowSelectFor(3)) & 0x01, Is.EqualTo(0));
        }

        [Test]
        public void LeftShift_PressesCapsShift_Row0Col0()
        {
            ZXSpectrumKeyboard kb = new ZXSpectrumKeyboard();
            kb.KeyDown(HostKey.LeftShift);    // CAPS SHIFT cell (row 0, col 0)
            Assert.That(kb.ReadRows(RowSelectFor(0)) & 0x01, Is.EqualTo(0));
        }

        [Test]
        public void RightShift_PressesSymbolShift_Row7Col1()
        {
            ZXSpectrumKeyboard kb = new ZXSpectrumKeyboard();
            kb.KeyDown(HostKey.RightShift);   // SYMBOL SHIFT cell (row 7, col 1)
            Assert.That(kb.ReadRows(RowSelectFor(7)) & 0x02, Is.EqualTo(0), "Right Shift -> SYMBOL SHIFT col1");
            Assert.That(kb.ReadRows(RowSelectFor(0)) & 0x01, Is.EqualTo(0x01), "Right Shift must NOT press CAPS SHIFT");
        }

        [Test]
        public void Enter_PressesEnterCell_Row6Col0()
        {
            ZXSpectrumKeyboard kb = new ZXSpectrumKeyboard();
            kb.KeyDown(HostKey.Return);       // ENTER cell (row 6, col 0)
            Assert.That(kb.ReadRows(RowSelectFor(6)) & 0x01, Is.EqualTo(0));
        }

        [TestCase('!', 0, 3)]   // SYMBOL SHIFT + 1
        [TestCase('@', 1, 3)]   // SYMBOL SHIFT + 2
        [TestCase('#', 2, 3)]   // SYMBOL SHIFT + 3
        [TestCase(';', 1, 5)]   // SYMBOL SHIFT + O
        [TestCase('.', 2, 7)]   // SYMBOL SHIFT + M
        [TestCase('<', 3, 2)]   // SYMBOL SHIFT + R
        [TestCase('>', 4, 2)]   // SYMBOL SHIFT + T
        [TestCase('^', 4, 6)]   // SYMBOL SHIFT + H (up arrow)
        [TestCase('-', 3, 6)]   // SYMBOL SHIFT + J
        [TestCase('+', 2, 6)]   // SYMBOL SHIFT + K
        [TestCase('=', 1, 6)]   // SYMBOL SHIFT + L
        public void SymbolChar_PressesBaseCellPlusSymbolShift(char symbol, int baseCol, int baseRow)
        {
            ZXSpectrumKeyboard kb = new ZXSpectrumKeyboard();
            kb.QueueChar(symbol);
            kb.ReadRows(0xFF);    // one scan: the queue presses the base + SYMBOL SHIFT cells

            // Base key cell (col, row) — its column bit goes low on its row.
            Assert.That(kb.ReadRows(RowSelectFor(baseRow)) & (1 << baseCol), Is.EqualTo(0),
                $"'{symbol}' presses base cell (col {baseCol}, row {baseRow})");
            // SYMBOL SHIFT cell = col 1, row 7.
            Assert.That(kb.ReadRows(RowSelectFor(7)) & 0x02, Is.EqualTo(0),
                $"'{symbol}' also holds SYMBOL SHIFT (col 1, row 7)");
        }

        [Test]
        public void Backspace_MapsToDeleteChord_CapsShiftPlusZero()
        {
            // PC Backspace -> the ZX DELETE chord (CAPS SHIFT + 0), via the machine's input path.
            ZXSpectrumMachine m = new ZXSpectrumMachine();
            ((IInputMachine)m).KeyDown(HostKey.Back);
            ZXSpectrumKeyboard kb = m.Keyboard;
            Assert.That(kb.ReadRows(RowSelectFor(0)) & 0x01, Is.EqualTo(0), "CAPS SHIFT pressed (row 0, col 0)");
            Assert.That(kb.ReadRows(RowSelectFor(4)) & 0x01, Is.EqualTo(0), "0 key pressed (row 4, col 0)");
        }

        [Test]
        public void CapsShiftPlusSpace_FormsBreakChord()
        {
            // BREAK is the CAPS SHIFT + SPACE chord — emergent from the matrix when
            // both cells are held. Left Shift presses CAPS, Space presses the space cell.
            ZXSpectrumKeyboard kb = new ZXSpectrumKeyboard();
            kb.KeyDown(HostKey.LeftShift);    // CAPS SHIFT (row 0, col 0)
            kb.KeyDown(HostKey.Space);        // SPACE (row 7, col 0)
            Assert.That(kb.ReadRows(RowSelectFor(0)) & 0x01, Is.EqualTo(0), "CAPS SHIFT down");
            Assert.That(kb.ReadRows(RowSelectFor(7)) & 0x01, Is.EqualTo(0), "SPACE down → CAPS+SPACE = BREAK");
        }

        [Test]
        public void EndToEnd_KeyReadThroughBusPort_UsesFull16BitDecode()
        {
            // This locks the 16-bit I/O decode: the keyboard row is selected by the
            // HIGH address byte, so reading port $FE must see A8-A15. With an 8-bit
            // mask the high byte would be lost and key reads would break.
            ZXSpectrumMachine m = new ZXSpectrumMachine();
            ((IInputMachine)m).KeyDown(HostKey.Return);   // ENTER = row 6, col 0

            // Select row 6 by clearing A14: high byte $BF → port $BFFE.
            byte v = m.Bus.ReadIO(0xBFFE);
            Assert.That(v & 0x01, Is.EqualTo(0), "ENTER pressed → col0 low when row 6 selected via the bus");

            // A different row read does not show the key.
            byte other = m.Bus.ReadIO(0xFEFE);   // row 0
            Assert.That(other & 0x01, Is.EqualTo(0x01), "ENTER not on row 0");
        }

        [Test]
        public void KeyUp_ReleasesTheCell()
        {
            ZXSpectrumKeyboard kb = new ZXSpectrumKeyboard();
            kb.KeyDown(HostKey.B);   // B = row 7, col 4
            byte rowSel = RowSelectFor(7);
            // observe the press (the deferred-release machinery needs one scan)
            kb.ReadRows(rowSel);
            kb.KeyUp(HostKey.B);
            kb.ReadRows(rowSel);   // lets the deferred release complete
            Assert.That(kb.ReadRows(rowSel) & 0x10, Is.EqualTo(0x10), "B released → col4 bit high again");
        }
    }

    [TestFixture]
    public class ZXSpectrumVirtualKeyboardTests
    {
        [Test]
        public void GetKeyboardLayout_ProducesAllPhysicalKeys()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine();
            KeyboardLayout layout = ((IVirtualKeyboardMachine)m).GetKeyboardLayout();
            Assert.That(layout, Is.Not.Null);
            Assert.That(layout.Sections.Count, Is.GreaterThan(0));

            int keyCount = 0;
            for (int s = 0; s < layout.Sections.Count; s++)
                keyCount += layout.Sections[s].Keys.Count;
            // 40 physical keys: 10 digits + 26 letters + ENTER + SPACE + CAPS + SYM.
            Assert.That(keyCount, Is.EqualTo(40));
        }

        [Test]
        public void GetKeyboardLayout_QKey_CarriesAllFiveZxLegends()
        {
            KeyDefinition q = FindByLetter("Q");
            Assert.That(LegendText(q, LegendPosition.AboveKey), Is.EqualTo("SIN"), "extended-mode token above");
            Assert.That(LegendText(q, LegendPosition.BottomRight), Is.EqualTo("PLOT"), "BASIC keyword on the cap");
            Assert.That(LegendText(q, LegendPosition.TopRight), Is.EqualTo("<="), "symbol-shift symbol");
            Assert.That(LegendText(q, LegendPosition.BelowKey), Is.EqualTo("ASN"), "extended+symbol-shift token below");
            Assert.That(LegendModifier(q, LegendPosition.TopRight), Is.EqualTo(KeyModifier.SymbolShift), "symbol-shift legend is red via its modifier");
        }

        [Test]
        public void GetKeyboardLayout_NumberKey_HasColourEditSymbolAndExtended()
        {
            KeyDefinition one = FindByLetter("1");
            // Two AboveKey legends: the editing function and the colour name (coloured).
            bool hasEdit = false, hasColour = false;
            for (int i = 0; i < one.Legends.Count; i++)
            {
                KeyLegend l = one.Legends[i];
                if (l.Position == LegendPosition.AboveKey && l.Text == "EDIT") hasEdit = true;
                if (l.Position == LegendPosition.AboveKey && l.Text == "BLUE" && l.ColorArgb != 0) hasColour = true;
            }
            Assert.That(hasEdit, Is.True, "CAPS-SHIFT editing function above the key");
            Assert.That(hasColour, Is.True, "ink-colour name above, drawn in its own colour");
            Assert.That(LegendText(one, LegendPosition.BottomRight), Is.EqualTo("!"), "symbol-shift");
            Assert.That(LegendText(one, LegendPosition.BelowKey), Is.EqualTo("DEF FN"), "extended token below");
        }

        [Test]
        public void TryGetKeyCell_ResolvesCellsForHighlight()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine();
            IVirtualKeyboardMachine vk = (IVirtualKeyboardMachine)m;

            Assert.That(vk.TryGetKeyCell(HostKey.A, out int ac, out int ar), Is.True);
            Assert.That((ac, ar), Is.EqualTo((0, 1)), "A -> col 0, row 1");

            Assert.That(vk.TryGetKeyCell(HostKey.D1, out int c1, out int r1), Is.True);
            Assert.That((c1, r1), Is.EqualTo((0, 3)), "1 -> col 0, row 3");

            Assert.That(vk.TryGetKeyCell(HostKey.LeftShift, out int lc, out int lr), Is.True);
            Assert.That((lc, lr), Is.EqualTo((0, 0)), "Left Shift -> CAPS cell (0,0)");

            Assert.That(vk.TryGetKeyCell(HostKey.RightShift, out int rc, out int rr), Is.True);
            Assert.That((rc, rr), Is.EqualTo((1, 7)), "Right Shift -> SYMBOL SHIFT cell (1,7)");
        }

        private static KeyDefinition FindByLetter(string letter)
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine();
            KeyboardLayout layout = ((IVirtualKeyboardMachine)m).GetKeyboardLayout();
            for (int s = 0; s < layout.Sections.Count; s++)
            {
                KeyboardSection section = layout.Sections[s];
                for (int k = 0; k < section.Keys.Count; k++)
                {
                    KeyDefinition key = section.Keys[k];
                    for (int l = 0; l < key.Legends.Count; l++)
                    {
                        if (key.Legends[l].Position == LegendPosition.TopLeft && key.Legends[l].Text == letter)
                            return key;
                    }
                }
            }
            Assert.Fail($"key with the letter '{letter}' not found");
            return null!;
        }

        private static string LegendText(KeyDefinition key, LegendPosition pos)
        {
            for (int i = 0; i < key.Legends.Count; i++)
                if (key.Legends[i].Position == pos) return key.Legends[i].Text;
            return string.Empty;
        }

        private static KeyModifier LegendModifier(KeyDefinition key, LegendPosition pos)
        {
            for (int i = 0; i < key.Legends.Count; i++)
                if (key.Legends[i].Position == pos) return key.Legends[i].Modifier;
            return KeyModifier.None;
        }
    }

    [TestFixture]
    public class ZXSpectrumJoystickTests
    {
        [Test]
        public void Kempston_DirectionsAreActiveHigh()
        {
            ZXSpectrumKeyboard kb = new ZXSpectrumKeyboard();
            ZXSpectrumJoystick joy = new ZXSpectrumJoystick(useSinclair: false, kb);

            joy.Set(new ControllerPortState(ControllerDirections.Up, 0, 0, short.MinValue));
            Assert.That(joy.ReadPort(0x1F) & 0x08, Is.EqualTo(0x08), "Up = bit3 active high");
            joy.Set(new ControllerPortState(ControllerDirections.Up, 1, 0, short.MinValue));
            Assert.That(joy.ReadPort(0x1F) & 0x10, Is.EqualTo(0x10), "Fire = bit4");

            joy.Set(new ControllerPortState(ControllerDirections.None, 1, 0, 0));
            Assert.That(joy.ReadPort(0x1F) & 0x08, Is.EqualTo(0x00), "Up released");
            Assert.That(joy.IsMappedPort(0x1F), Is.True);
            Assert.That(joy.IsMappedPort(0x00FE), Is.False, "never claims the even ULA ports");
        }

        [Test]
        public void Sinclair_MapsToKeyboardRows()
        {
            ZXSpectrumKeyboard kb = new ZXSpectrumKeyboard();
            ZXSpectrumJoystick joy = new ZXSpectrumJoystick(useSinclair: true, kb);

            // Sinclair joystick 1: Up = key '9' (row 4, col 1).
            joy.Set(new ControllerPortState(ControllerDirections.Up, 0, 0, short.MinValue));
            byte rowSel = (byte)(~(1 << 4) & 0xFF);
            Assert.That(kb.ReadRows(rowSel) & 0x02, Is.EqualTo(0), "Up → '9' col1 low on row 4");
            Assert.That(joy.IsMappedPort(0x1F), Is.False, "Sinclair mode does not claim port $1F");
        }
    }

    [TestFixture]
    public class ZXSpectrumSoundTests
    {
        [Test]
        public void Machine_ExposesMixerWithBeeper()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine();
            ISoundMixer mixer = ((IAudioMachine)m).Mixer;
            Assert.That(mixer, Is.Not.Null);
            Assert.That(m.Mixer.ChipCount, Is.GreaterThanOrEqualTo(1), "beeper registered with mixer");
        }

        [Test]
        public void Machine_Run_GeneratesAudioSamplesWhenSpeakerToggles()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine();
            m.Reset();
            long before = m.Mixer.SamplesGenerated;
            // The ROM's own activity drives the beeper bit; running the machine
            // exercises the Run-loop beeper tick path end-to-end.
            m.Run(200_000);
            Assert.That(m.Mixer.SamplesGenerated, Is.GreaterThan(before),
                "Run() ticks the beeper, which pushes samples into the mixer");
            Assert.That(m.Mixer.SampleRate, Is.EqualTo(44100));
        }
    }
}
