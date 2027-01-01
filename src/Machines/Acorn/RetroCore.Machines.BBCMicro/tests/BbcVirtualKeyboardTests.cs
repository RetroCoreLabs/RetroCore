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

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// Tests for the BBC Micro virtual keyboard: the on-screen layout it builds, the
    /// indicator-lamp model + the reusable chip-signal → lamp push path, and the
    /// IVirtualKeyboardMachine surface on the machine.
    /// </summary>
    [TestFixture]
    public class BbcVirtualKeyboardTests
    {
        // 6522 register offsets relative to the system VIA base ($FE40).
        private const uint Orb = 0xFE40;   // reg 0 (Port B output = addressable latch)
        private const uint Ddrb = 0xFE42;  // reg 2 (Port B direction)

        // ── Layout structure ─────────────────────────────────────────────────────

        [Test]
        public void Layout_HasMainSectionWithKeys()
        {
            KeyboardLayout layout = new BbcKeyboardMatrix().BuildKeyboardLayout("BBC Micro");
            Assert.That(layout.Sections.Count, Is.GreaterThanOrEqualTo(1));
            Assert.That(CollectKeys(layout).Count, Is.GreaterThan(40), "expected the full BBC key set");
        }

        [Test]
        public void Layout_FunctionKeys_AreFunctionCategory()
        {
            // f0..f9 map to HostKey.F1..F10; the base marks F-keys as Function so a theme
            // can colour them red without the BBC overriding the layout builder.
            List<KeyDefinition> keys = CollectKeys(new BbcKeyboardMatrix().BuildKeyboardLayout(null));
            string[] labels = { "f0", "f1", "f2", "f3", "f4", "f5", "f6", "f7", "f8", "f9" };
            for (int i = 0; i < labels.Length; i++)
            {
                KeyDefinition? fk = FindByCenterLegend(keys, labels[i]);
                Assert.That(fk, Is.Not.Null, labels[i] + " missing");
                Assert.That(fk!.Category, Is.EqualTo(KeyCategory.Function), labels[i] + " not Function");
            }
        }

        [Test]
        public void Layout_FunctionKeys_CarryFunctionColourToken()
        {
            // The f-keys are orange-red: the colour measured on a photograph of the Model B.
            List<KeyDefinition> keys = CollectKeys(new BbcKeyboardMatrix().BuildKeyboardLayout(null));
            KeyDefinition? f0 = FindByCenterLegend(keys, "f0");
            Assert.That(f0, Is.Not.Null);
            Assert.That(f0!.ColorKey, Is.EqualTo("#B94F39"));
        }

        [Test]
        public void Layout_LetterKeys_ShowSingleUppercase()
        {
            // A letter keycap shows ONE uppercase legend (like QWERTY) — not both cases,
            // and no small shifted letter on top.
            List<KeyDefinition> keys = CollectKeys(new BbcKeyboardMatrix().BuildKeyboardLayout(null));
            string[] letters = { "Q", "A", "Z", "M", "P" };
            for (int i = 0; i < letters.Length; i++)
            {
                KeyDefinition? key = FindByCenterLegend(keys, letters[i]);
                Assert.That(key, Is.Not.Null, letters[i] + " missing");
                // No Shift-modifier (top) legend — only the single uppercase centre legend.
                for (int j = 0; j < key!.Legends.Count; j++)
                {
                    Assert.That(key.Legends[j].Modifier, Is.Not.EqualTo(KeyModifier.Shift),
                        letters[i] + " should not show a second (shifted) legend");
                }
            }
        }

        [Test]
        public void Layout_CursorKeys_UseArrowGlyphs()
        {
            List<KeyDefinition> keys = CollectKeys(new BbcKeyboardMatrix().BuildKeyboardLayout(null));
            Assert.That(FindByCenterLegend(keys, "←"), Is.Not.Null, "LEFT glyph missing");
            Assert.That(FindByCenterLegend(keys, "→"), Is.Not.Null, "RIGHT glyph missing");
            Assert.That(FindByCenterLegend(keys, "↑"), Is.Not.Null, "UP glyph missing");
            Assert.That(FindByCenterLegend(keys, "↓"), Is.Not.Null, "DOWN glyph missing");
        }

        [Test]
        public void Layout_HasTwoShiftKeys_BothAtCell00()
        {
            // Two SHIFT keycaps (left + right), both wired to the SAME electrical cell ($00).
            List<KeyDefinition> keys = CollectKeys(new BbcKeyboardMatrix().BuildKeyboardLayout(null));
            List<KeyDefinition> shifts = new List<KeyDefinition>();
            for (int i = 0; i < keys.Count; i++)
            {
                KeyDefinition k = keys[i];
                if (k.LatchModifier == KeyModifier.Shift && IsCenter(k, "SHIFT")) shifts.Add(k);
            }

            Assert.That(shifts.Count, Is.EqualTo(2), "expected a left and a right SHIFT keycap");
            for (int i = 0; i < shifts.Count; i++)
            {
                Assert.That(shifts[i].MatrixRow, Is.EqualTo(0));
                Assert.That(shifts[i].MatrixColumn, Is.EqualTo(0));
            }
        }

        [Test]
        public void Layout_SpaceBar_SpansFromXToPeriod()
        {
            // The space bar starts at the X key's left edge and ends at the '.' key's right edge.
            List<KeyDefinition> keys = CollectKeys(new BbcKeyboardMatrix().BuildKeyboardLayout(null));
            KeyDefinition? space = FindByCenterLegend(keys, string.Empty);
            KeyDefinition? x = FindByCenterLegend(keys, "X");
            KeyDefinition? period = FindByCenterLegend(keys, ".");
            Assert.That(space, Is.Not.Null);
            Assert.That(x, Is.Not.Null);
            Assert.That(period, Is.Not.Null);
            Assert.That(space!.Column, Is.EqualTo(x!.Column).Within(0.01), "space starts at X");
            Assert.That(space.Column + space.Width, Is.EqualTo(period!.Column + period.Width).Within(0.01),
                "space ends at '.'");
        }

        [Test]
        public void Layout_FunctionStrip_IsIndentedOverTheTwoKey()
        {
            // f0's left edge sits a quarter of a key right of the "2" key's (real-machine function-strip
            // offset, measured on a photograph of the Model B).
            List<KeyDefinition> keys = CollectKeys(new BbcKeyboardMatrix().BuildKeyboardLayout(null));
            KeyDefinition? f0 = FindByCenterLegend(keys, "f0");
            KeyDefinition? two = FindByCenterLegend(keys, "2");
            Assert.That(f0, Is.Not.Null);
            Assert.That(two, Is.Not.Null);
            Assert.That(f0!.Column, Is.EqualTo(two!.Column + 0.25).Within(0.01), "f0 should sit over the 2 key");
        }

        [Test]
        public void Layout_ShiftLock_IsMomentaryCell05()
        {
            List<KeyDefinition> keys = CollectKeys(new BbcKeyboardMatrix().BuildKeyboardLayout(null));
            KeyDefinition? sl = FindByCenterLegend(keys, "SHIFT\nLOCK");
            Assert.That(sl, Is.Not.Null, "SHIFT LOCK key missing");
            // SHIFT LOCK is matrix cell $50 = col 0, row 5.
            Assert.That(sl!.MatrixRow, Is.EqualTo(5));
            Assert.That(sl.MatrixColumn, Is.EqualTo(0));
            // It is momentary to the OS: a host-key press (Left-Alt), not a latched modifier.
            Assert.That(sl.IsModifier, Is.False);
            Assert.That(HasHostOutput(sl, HostKey.LeftAlt), Is.True);
        }

        [Test]
        public void Layout_ShiftedSymbols_UseBbcMapping_NotPc()
        {
            // The BBC shifted symbols differ from a PC: ; → +, : → *, [ → @.
            List<KeyDefinition> keys = CollectKeys(new BbcKeyboardMatrix().BuildKeyboardLayout(null));
            AssertShiftLegend(keys, ";", "+");
            AssertShiftLegend(keys, ":", "*");
            AssertShiftLegend(keys, "[", "@");
            AssertShiftLegend(keys, "_", "£");
        }

        [Test]
        public void Layout_BreakKey_IsNonMatrix_AndSendsPause()
        {
            List<KeyDefinition> keys = CollectKeys(new BbcKeyboardMatrix().BuildKeyboardLayout(null));
            KeyDefinition? brk = FindByCenterLegend(keys, "BREAK");
            Assert.That(brk, Is.Not.Null, "BREAK key missing");
            Assert.That(brk!.MatrixRow, Is.EqualTo(-1), "BREAK is not a matrix key");
            Assert.That(brk.MatrixColumn, Is.EqualTo(-1));
            Assert.That(HasHostOutput(brk, HostKey.Pause), Is.True);
        }

        [Test]
        public void Layout_HasThreeStandaloneIndicators()
        {
            KeyboardLayout layout = new BbcKeyboardMatrix().BuildKeyboardLayout(null);
            Assert.That(layout.Indicators.Count, Is.EqualTo(3));
            Assert.That(FindIndicator(layout, BbcKeyboardMatrix.CapsLockIndicatorId), Is.Not.Null);
            Assert.That(FindIndicator(layout, BbcKeyboardMatrix.ShiftLockIndicatorId), Is.Not.Null);
            Assert.That(FindIndicator(layout, BbcKeyboardMatrix.CassetteIndicatorId), Is.Not.Null);
            KeyboardIndicator caps = FindIndicator(layout, BbcKeyboardMatrix.CapsLockIndicatorId)!;
            Assert.That(caps.Placement, Is.EqualTo(IndicatorPlacement.Standalone));
        }

        // ── IVirtualKeyboardMachine surface ───────────────────────────────────────

        [Test]
        public void Machine_GetKeyboardLayout_ReturnsLayout()
        {
            IVirtualKeyboardMachine vk = new BBCMicroMachine();
            KeyboardLayout layout = vk.GetKeyboardLayout();
            Assert.That(layout, Is.Not.Null);
            Assert.That(layout.Indicators.Count, Is.EqualTo(3));
        }

        [Test]
        public void Machine_TryGetKeyCell_ResolvesDocumentedCells()
        {
            IVirtualKeyboardMachine vk = new BBCMicroMachine();
            Assert.That(vk.TryGetKeyCell(HostKey.A, out int ac, out int ar), Is.True);
            Assert.That(ac, Is.EqualTo(1));
            Assert.That(ar, Is.EqualTo(4));

            Assert.That(vk.TryGetKeyCell(HostKey.Return, out int rc, out int rr), Is.True);
            Assert.That(rc, Is.EqualTo(9));
            Assert.That(rr, Is.EqualTo(4));
        }

        // ── Indicator lamps: the reusable chip-signal → lamp push path ────────────

        [Test]
        public void Indicator_AddressableLatch6_DrivesCapsLockLamp()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            IVirtualKeyboardMachine vk = m;
            m.SystemVia.WriteByte(Ddrb, 0xFF);   // Port B output = addressable latch

            // Latch output 6 = 0 → CAPS LOCK lamp lit (Advanced Reference Manual for the Master, page 32).
            m.SystemVia.WriteByte(Orb, 0x06);    // addr 6, data 0
            Assert.That(vk.TryGetIndicatorState(BbcKeyboardMatrix.CapsLockIndicatorId, out bool on), Is.True);
            Assert.That(on, Is.True, "caps lamp should be lit");

            m.SystemVia.WriteByte(Orb, 0x0E);    // addr 6 (0x06), data 1 (0x08) → off
            vk.TryGetIndicatorState(BbcKeyboardMatrix.CapsLockIndicatorId, out bool off);
            Assert.That(off, Is.False, "caps lamp should be unlit");
        }

        [Test]
        public void Indicator_AddressableLatch7_DrivesShiftLockLamp()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            IVirtualKeyboardMachine vk = m;
            m.SystemVia.WriteByte(Ddrb, 0xFF);

            m.SystemVia.WriteByte(Orb, 0x07);    // addr 7 (0x07), data 0
            vk.TryGetIndicatorState(BbcKeyboardMatrix.ShiftLockIndicatorId, out bool on);
            Assert.That(on, Is.True, "shift-lock lamp should be lit");

            m.SystemVia.WriteByte(Orb, 0x0F);    // addr 7, data 1 (0x08)
            vk.TryGetIndicatorState(BbcKeyboardMatrix.ShiftLockIndicatorId, out bool off);
            Assert.That(off, Is.False);
        }

        [Test]
        public void Indicator_LatchChange_FiresOnIndicatorChanged()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            m.SystemVia.WriteByte(Ddrb, 0xFF);

            int fired = 0;
            bool lastOn = false;
            string? lastId = null;
            m.Keyboard.OnIndicatorChanged += (id, on) => { fired++; lastId = id; lastOn = on; };

            m.SystemVia.WriteByte(Orb, 0x06);    // caps on → one event
            Assert.That(fired, Is.EqualTo(1));
            Assert.That(lastId, Is.EqualTo(BbcKeyboardMatrix.CapsLockIndicatorId));
            Assert.That(lastOn, Is.True);

            // Re-asserting the same level must NOT fire again (change-only event).
            m.SystemVia.WriteByte(Orb, 0x06);
            Assert.That(fired, Is.EqualTo(1), "no event on an unchanged level");
        }

        [Test]
        public void Indicator_CassetteMotorRelay_DrivesCassetteLamp()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            IVirtualKeyboardMachine vk = m;

            m.Cassette.MotorRunning = true;
            vk.TryGetIndicatorState(BbcKeyboardMatrix.CassetteIndicatorId, out bool on);
            Assert.That(on, Is.True, "cassette lamp follows the motor relay");

            m.Cassette.MotorRunning = false;
            vk.TryGetIndicatorState(BbcKeyboardMatrix.CassetteIndicatorId, out bool off);
            Assert.That(off, Is.False);
        }

        [Test]
        public void Break_ResetsTheMachine()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            IInputMachine input = m;
            IVirtualKeyboardMachine vk = m;
            m.SystemVia.WriteByte(Ddrb, 0xFF);

            // Light the caps lamp, then press BREAK — a reset re-seeds it unlit.
            m.SystemVia.WriteByte(Orb, 0x06);
            vk.TryGetIndicatorState(BbcKeyboardMatrix.CapsLockIndicatorId, out bool before);
            Assert.That(before, Is.True);

            input.KeyDown(HostKey.Pause);   // BREAK → Reset()
            vk.TryGetIndicatorState(BbcKeyboardMatrix.CapsLockIndicatorId, out bool after);
            Assert.That(after, Is.False, "BREAK should reset the machine (caps lamp cleared)");
        }

        // ── Reusable base behaviour (MatrixKeyboardBase indicator store) ──────────

        [Test]
        public void Base_TryGetIndicatorState_UnknownId_ReturnsFalse()
        {
            BbcKeyboardMatrix kb = new BbcKeyboardMatrix();
            Assert.That(kb.TryGetIndicatorState("does-not-exist", out bool on), Is.False);
            Assert.That(on, Is.False);
        }

        [Test]
        public void Base_SetIndicatorState_FiresOnlyOnChange()
        {
            BbcKeyboardMatrix kb = new BbcKeyboardMatrix();
            int fired = 0;
            kb.OnIndicatorChanged += (id, on) => fired++;

            kb.SetIndicatorState(BbcKeyboardMatrix.CapsLockIndicatorId, true);
            kb.SetIndicatorState(BbcKeyboardMatrix.CapsLockIndicatorId, true);   // no change
            kb.SetIndicatorState(BbcKeyboardMatrix.CapsLockIndicatorId, false);
            Assert.That(fired, Is.EqualTo(2));
        }

        // ── Model: on-key indicator + standalone list (capability the BBC reuses) ──

        [Test]
        public void Model_KeyDefinition_CanCarryOnKeyIndicator()
        {
            KeyboardIndicator led = new KeyboardIndicator("caps", "CAPS", IndicatorPlacement.OnKey,
                0, 0, 0xFFFF0000, 0xFF400000);
            KeyDefinition key = new KeyDefinition(0, 0, 1.0, 1.0, KeyCategory.Modifier,
                KeyRenderMode.Text, null, KeyModifier.None,
                new[] { new KeyLegend("CAPS", LegendPosition.Center) },
                new[] { KeyOutput.Host(HostKey.CapsLock) }, -1, -1, led);

            Assert.That(key.Indicator, Is.Not.Null);
            Assert.That(key.Indicator!.Placement, Is.EqualTo(IndicatorPlacement.OnKey));
        }

        [Test]
        public void Model_KeyDefinition_DefaultsToNoIndicator()
        {
            KeyDefinition key = new KeyDefinition(0, 0, 1.0, 1.0, KeyCategory.Alphanumeric,
                KeyRenderMode.Text, null, KeyModifier.None,
                new[] { new KeyLegend("A", LegendPosition.Center) },
                new[] { KeyOutput.Char('A') }, 4, 1);
            Assert.That(key.Indicator, Is.Null);
        }

        [Test]
        public void Model_KeyboardLayout_DefaultsToEmptyIndicators_NotNull()
        {
            KeyboardLayout layout = new KeyboardLayout("x", "X",
                new[] { new KeyboardSection("main", 0, 0, System.Array.Empty<KeyDefinition>()) });
            Assert.That(layout.Indicators, Is.Not.Null);
            Assert.That(layout.Indicators.Count, Is.EqualTo(0));
        }

        // ── Helpers ────────────────────────────────────────────────────────────────

        private static List<KeyDefinition> CollectKeys(KeyboardLayout layout)
        {
            List<KeyDefinition> keys = new List<KeyDefinition>();
            for (int s = 0; s < layout.Sections.Count; s++)
            {
                IReadOnlyList<KeyDefinition> sectionKeys = layout.Sections[s].Keys;
                for (int i = 0; i < sectionKeys.Count; i++)
                {
                    keys.Add(sectionKeys[i]);
                }
            }
            return keys;
        }

        private static bool IsCenter(KeyDefinition key, string text)
        {
            for (int i = 0; i < key.Legends.Count; i++)
            {
                KeyLegend lg = key.Legends[i];
                if (lg.Position == LegendPosition.Center && lg.Text == text) return true;
            }
            return false;
        }

        private static KeyDefinition? FindByCenterLegend(List<KeyDefinition> keys, string text)
        {
            for (int i = 0; i < keys.Count; i++)
            {
                if (IsCenter(keys[i], text)) return keys[i];
            }
            return null;
        }

        private static bool HasHostOutput(KeyDefinition key, HostKey host)
        {
            for (int i = 0; i < key.Outputs.Count; i++)
            {
                KeyOutput o = key.Outputs[i];
                if (o.Kind == KeyOutputKind.HostKey && o.Key == host) return true;
            }
            return false;
        }

        private static void AssertShiftLegend(List<KeyDefinition> keys, string centerText, string shiftedText)
        {
            KeyDefinition? key = FindByCenterLegend(keys, centerText);
            Assert.That(key, Is.Not.Null, "key '" + centerText + "' missing");
            bool found = false;
            for (int i = 0; i < key!.Legends.Count; i++)
            {
                KeyLegend lg = key.Legends[i];
                if (lg.Modifier == KeyModifier.Shift && lg.Text == shiftedText) found = true;
            }
            Assert.That(found, Is.True, "'" + centerText + "' should show shifted '" + shiftedText + "'");
        }

        private static KeyboardIndicator? FindIndicator(KeyboardLayout layout, string id)
        {
            for (int i = 0; i < layout.Indicators.Count; i++)
            {
                if (layout.Indicators[i].Id == id) return layout.Indicators[i];
            }
            return null;
        }
    }
}
