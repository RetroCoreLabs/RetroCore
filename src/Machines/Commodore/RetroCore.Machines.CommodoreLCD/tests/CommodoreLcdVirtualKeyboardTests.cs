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

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// Layout validation of the on-screen virtual keyboard: the function rail, character/digit
    /// outputs, shifted-symbol legends (the Commodore LCD mapping, not the PC one), modifier latching,
    /// wide keys, and host-key → matrix-cell resolution for highlighting.
    /// </summary>
    [TestFixture]
    public class CommodoreLcdVirtualKeyboardTests
    {
        /// <summary>
        /// The machine holds no ROM bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when a required ROM file is not
        /// installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(CommodoreLcdMachine));
        }

        private static KeyboardLayout Layout()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            return ((IVirtualKeyboardMachine)machine).GetKeyboardLayout();
        }

        // Collect every key definition across all sections.
        private static List<KeyDefinition> AllKeys(KeyboardLayout layout)
        {
            List<KeyDefinition> keys = new List<KeyDefinition>();
            for (int s = 0; s < layout.Sections.Count; s++)
            {
                IReadOnlyList<KeyDefinition> sk = layout.Sections[s].Keys;
                for (int i = 0; i < sk.Count; i++) keys.Add(sk[i]);
            }
            return keys;
        }

        // Find a key by its centre legend text.
        private static KeyDefinition? ByLabel(KeyboardLayout layout, string centerText)
        {
            List<KeyDefinition> keys = AllKeys(layout);
            for (int i = 0; i < keys.Count; i++)
            {
                IReadOnlyList<KeyLegend> legends = keys[i].Legends;
                for (int j = 0; j < legends.Count; j++)
                    if (legends[j].Position == LegendPosition.Center && legends[j].Text == centerText)
                        return keys[i];
            }
            return null;
        }

        [Test]
        public void Layout_HasFunctionRail_F1ToF8()
        {
            KeyboardLayout layout = Layout();
            for (int n = 1; n <= 8; n++)
            {
                KeyDefinition? f = ByLabel(layout, $"F{n}");
                Assert.That(f, Is.Not.Null, $"F{n} must be present.");
                Assert.That(f!.Category, Is.EqualTo(KeyCategory.Function), $"F{n} must be a Function key.");
            }
        }

        [Test]
        public void Layout_HasAllLetters_AndDigits()
        {
            KeyboardLayout layout = Layout();
            for (char c = 'A'; c <= 'Z'; c++)
                Assert.That(ByLabel(layout, c.ToString()), Is.Not.Null, $"Letter {c} must be present.");
            for (char d = '0'; d <= '9'; d++)
                Assert.That(ByLabel(layout, d.ToString()), Is.Not.Null, $"Digit {d} must be present.");
        }

        [Test]
        public void DigitKey_CarriesShiftedSymbolLegend()
        {
            KeyboardLayout layout = Layout();
            KeyDefinition? one = ByLabel(layout, "1");
            Assert.That(one, Is.Not.Null);

            // '1' must carry its shifted '!' as a small top legend (CLCD mapping).
            bool hasBang = false;
            IReadOnlyList<KeyLegend> legends = one!.Legends;
            for (int i = 0; i < legends.Count; i++)
                if (legends[i].Text == "!" && legends[i].Position == LegendPosition.Top) hasBang = true;
            Assert.That(hasBang, Is.True, "'1' must show '!' as its shifted legend.");
        }

        [Test]
        public void ShiftedSymbol_UsesCommodoreLcdMapping_NotPc()
        {
            KeyboardLayout layout = Layout();
            // CLCD: Shift+':' = '[' (PC would be nothing / different). Verify the ':' key's shifted output.
            KeyDefinition? colon = ByLabel(layout, ":");
            Assert.That(colon, Is.Not.Null);
            bool shiftIsBracket = false;
            IReadOnlyList<KeyOutput> outs = colon!.Outputs;
            for (int i = 0; i < outs.Count; i++)
                if (outs[i].Modifier == KeyModifier.Shift && outs[i].Character == '[') shiftIsBracket = true;
            Assert.That(shiftIsBracket, Is.True, "Shift+':' must produce '[' on the Commodore LCD.");
        }

        [Test]
        public void ShiftKey_LatchesShiftModifier()
        {
            KeyboardLayout layout = Layout();
            KeyDefinition? shift = ByLabel(layout, "SHIFT");
            Assert.That(shift, Is.Not.Null);
            Assert.That(shift!.Category, Is.EqualTo(KeyCategory.Modifier));
            Assert.That(shift.LatchModifier, Is.EqualTo(KeyModifier.Shift));
        }

        [Test]
        public void SpaceBar_IsWide()
        {
            KeyboardLayout layout = Layout();
            KeyDefinition? space = ByLabel(layout, string.Empty);
            Assert.That(space, Is.Not.Null);
            Assert.That(space!.Width, Is.GreaterThanOrEqualTo(5.0), "Space bar must be wide.");
        }

        [Test]
        public void TryGetKeyCell_ResolvesLetterToElectricalCell()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            // 'A' is electrical column 1, row 2.
            bool ok = ((IVirtualKeyboardMachine)machine).TryGetKeyCell(HostKey.A, out int col, out int row);
            Assert.That(ok, Is.True);
            Assert.That(col, Is.EqualTo(1));
            Assert.That(row, Is.EqualTo(2));
        }

        [Test]
        public void BothShiftKeys_ResolveToTheSameElectricalCell()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            IVirtualKeyboardMachine vk = machine;
            vk.TryGetKeyCell(HostKey.LeftShift, out int lc, out int lr);
            vk.TryGetKeyCell(HostKey.RightShift, out int rc, out int rr);
            Assert.That(lc, Is.EqualTo(rc), "Both SHIFT keys share the electrical column.");
            Assert.That(lr, Is.EqualTo(rr), "Both SHIFT keys share the electrical row.");
        }
    }
}
