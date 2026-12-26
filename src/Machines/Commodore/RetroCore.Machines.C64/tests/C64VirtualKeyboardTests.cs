//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;
using RetroCore.Machines.C64;
using NUnit.Framework;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// Exercises the C64 virtual keyboard: every key carries the correct output,
    /// the modifier keys (Shift, Ctrl, Commodore, Shift-Lock) are wired to hold
    /// their matrix cell, and clicking keys through a controller-equivalent driver
    /// types the correct PETSCII into the booted KERNAL — including the graphics
    /// that Shift and the Commodore key produce.
    /// </summary>
    [TestFixture]
    public class C64VirtualKeyboardTests
    {
        // ── Layout-level: outputs and modifiers ──────────────────────────────

        private static KeyboardLayout Layout(C64Machine c64) => ((IVirtualKeyboardMachine)c64).GetKeyboardLayout();

        // First key whose centre legend equals label.
        private static KeyDefinition? KeyByLabel(KeyboardLayout layout, string label)
        {
            for (int s = 0; s < layout.Sections.Count; s++)
            {
                var keys = layout.Sections[s].Keys;
                for (int k = 0; k < keys.Count; k++)
                {
                    var legends = keys[k].Legends;
                    for (int l = 0; l < legends.Count; l++)
                    {
                        if (legends[l].Position == LegendPosition.Center && legends[l].Text == label)
                        {
                            return keys[k];
                        }
                    }
                }
            }
            return null;
        }

        private static KeyOutput? UnshiftedOutput(KeyDefinition key) => key.ResolveOutput(KeyModifier.None);

        /// <summary>Every letter key emits its unshifted character.</summary>
        [Test]
        public void Letters_EmitTheirCharacter()
        {
            KeyboardLayout layout = Layout(new C64Machine());
            for (char c = 'A'; c <= 'Z'; c++)
            {
                KeyDefinition? key = KeyByLabel(layout, c.ToString());
                Assert.That(key, Is.Not.Null, $"letter {c} present");
                KeyOutput? o = UnshiftedOutput(key!);
                Assert.That(o, Is.Not.Null, $"letter {c} has an output");
                Assert.That(o!.Kind, Is.EqualTo(KeyOutputKind.Character));
                Assert.That(o.Character, Is.EqualTo(c), $"letter {c} emits '{c}'");
            }
        }

        // Returns the glyph legend at a position, or null.
        private static KeyLegend? GlyphAt(KeyDefinition key, LegendPosition pos)
        {
            for (int i = 0; i < key.Legends.Count; i++)
            {
                if (key.Legends[i].Position == pos && key.Legends[i].Glyph != null)
                {
                    return key.Legends[i];
                }
            }
            return null;
        }

        /// <summary>
        /// The symbol keys right of P (@ * ↑) show their PETSCII front graphics: the
        /// Shift graphic on the bottom-left, the C= graphic on the bottom-right. ↑
        /// produces π for both, so it shows a single graphic.
        /// </summary>
        [Test]
        public void SymbolKeys_ShowFrontGraphics()
        {
            KeyboardLayout layout = Layout(new C64Machine());

            // @ and * have two distinct front graphics.
            string[] twoGlyph = { "@", "*" };
            for (int i = 0; i < twoGlyph.Length; i++)
            {
                KeyDefinition? key = KeyByLabel(layout, twoGlyph[i]);
                Assert.That(key, Is.Not.Null, $"key {twoGlyph[i]} present");
                Assert.That(GlyphAt(key!, LegendPosition.BottomLeft), Is.Not.Null, $"{twoGlyph[i]} Shift graphic");
                Assert.That(GlyphAt(key!, LegendPosition.BottomRight), Is.Not.Null, $"{twoGlyph[i]} C= graphic");
            }

            // ↑ (label "↑") shows the single π graphic.
            KeyDefinition? up = KeyByLabel(layout, "↑");
            Assert.That(up, Is.Not.Null, "↑ key present");
            Assert.That(GlyphAt(up!, LegendPosition.BottomLeft), Is.Not.Null, "↑ shows π graphic");
        }

        /// <summary>
        /// The right SHIFT key is wide (a real C64's big right shift), clearly wider
        /// than a 1.0-unit letter key.
        /// </summary>
        [Test]
        public void RightShift_IsWide()
        {
            KeyboardLayout layout = Layout(new C64Machine());
            double widestShift = 0.0;
            for (int s = 0; s < layout.Sections.Count; s++)
            {
                var keys = layout.Sections[s].Keys;
                for (int k = 0; k < keys.Count; k++)
                {
                    for (int l = 0; l < keys[k].Legends.Count; l++)
                    {
                        if (keys[k].Legends[l].Position == LegendPosition.Center
                            && keys[k].Legends[l].Text == "SHIFT"
                            && keys[k].Width > widestShift)
                        {
                            widestShift = keys[k].Width;
                        }
                    }
                }
            }
            Assert.That(widestShift, Is.GreaterThanOrEqualTo(2.3), "right SHIFT is a wide key");
        }

        /// <summary>Every digit key emits its unshifted character.</summary>
        [Test]
        public void Digits_EmitTheirCharacter()
        {
            KeyboardLayout layout = Layout(new C64Machine());
            for (char c = '0'; c <= '9'; c++)
            {
                KeyDefinition? key = KeyByLabel(layout, c.ToString());
                Assert.That(key, Is.Not.Null, $"digit {c} present");
                Assert.That(UnshiftedOutput(key!)!.Character, Is.EqualTo(c));
            }
        }

        /// <summary>
        /// Shift, Ctrl, Commodore and Shift-Lock are modifiers that hold the right
        /// matrix cell (so the guest's keyboard decode produces the combination).
        /// </summary>
        [Test]
        public void Modifiers_LatchAndHoldTheirCell()
        {
            KeyboardLayout layout = Layout(new C64Machine());

            AssertModifier(KeyByLabel(layout, "SHIFT"), KeyModifier.Shift, HostKey.LeftShift, HostKey.RightShift);
            AssertModifier(KeyByLabel(layout, "CTRL"), KeyModifier.Ctrl, HostKey.LeftCtrl, HostKey.LeftCtrl);
            AssertModifier(KeyByLabel(layout, "C="), KeyModifier.Commodore, HostKey.Tab, HostKey.Tab);
            AssertModifier(KeyByLabel(layout, "SHIFT\nLOCK"), KeyModifier.Shift, HostKey.LeftShift, HostKey.LeftShift);

            // RUN/STOP is a sticky latch so RUN/STOP + RESTORE can be done with a mouse.
            AssertModifier(KeyByLabel(layout, "RUN\nSTOP"), KeyModifier.Sticky, HostKey.Escape, HostKey.Escape);
        }

        private static void AssertModifier(KeyDefinition? key, KeyModifier modifier, HostKey held1, HostKey held2)
        {
            Assert.That(key, Is.Not.Null, "modifier key present");
            Assert.That(key!.IsModifier, Is.True, "is a modifier");
            Assert.That(key.LatchModifier, Is.EqualTo(modifier));

            // It must carry a host-key output naming the matrix cell it holds.
            HostKey held = HostKey.None;
            for (int i = 0; i < key.Outputs.Count; i++)
            {
                if (key.Outputs[i].Kind == KeyOutputKind.HostKey) held = key.Outputs[i].Key;
            }
            Assert.That(held == held1 || held == held2, Is.True,
                $"modifier holds {held1}/{held2} (got {held})");
        }

        /// <summary>RETURN, SPACE, RESTORE and the cursor keys carry their expected output.</summary>
        [Test]
        public void SpecialKeys_HaveExpectedOutputs()
        {
            KeyboardLayout layout = Layout(new C64Machine());

            Assert.That(UnshiftedOutput(KeyByLabel(layout, "SPACE")!)!.Character, Is.EqualTo(' '));

            KeyOutput? ret = UnshiftedOutput(KeyByLabel(layout, "RETURN")!);
            Assert.That(ret!.Kind == KeyOutputKind.HostKey ? ret.Key == HostKey.Return : ret.Character == '\r', Is.True);

            KeyOutput? restore = UnshiftedOutput(KeyByLabel(layout, "RESTORE")!);
            Assert.That(restore!.Kind, Is.EqualTo(KeyOutputKind.HostKey));
            Assert.That(restore.Key, Is.EqualTo(HostKey.PageUp));

            // Cursor keys emit the PETSCII cursor codes.
            Assert.That((int)UnshiftedOutput(KeyByLabel(layout, "↑↓")!)!.Character, Is.EqualTo(0x11));
            Assert.That((int)UnshiftedOutput(KeyByLabel(layout, "←→")!)!.Character, Is.EqualTo(0x1D));
        }

        // ── End-to-end: type through a controller-equivalent driver into the KERNAL ──

        private static string? FindRomDir()
        {
            string dir = TestContext.CurrentContext.TestDirectory;
            for (int i = 0; i < 12 && dir != null; i++)
            {
                string candidate = Path.Combine(dir, "Emulated.Machines", "ROMS", "C64");
                if (File.Exists(Path.Combine(candidate, "c64-kernal.rom"))) return candidate;
                dir = Path.GetDirectoryName(dir)!;
            }
            return null;
        }

        private static C64Machine? BootedC64()
        {
            string? romDir = FindRomDir();
            if (romDir == null) return null;
            C64Machine c64 = new C64Machine(
                File.ReadAllBytes(Path.Combine(romDir, "c64-basic.rom")),
                File.ReadAllBytes(Path.Combine(romDir, "c64-kernal.rom")),
                File.ReadAllBytes(Path.Combine(romDir, "c64-chargen.rom")));
            for (int i = 0; i < 30; i++) c64.Run(100_000);
            return c64;
        }

        // Mirrors VirtualKeyboardController: latched modifiers hold their host key,
        // ordinary keys resolve their output for the active modifier and play it.
        private sealed class Driver
        {
            private readonly C64Machine _m;
            private readonly HashSet<KeyModifier> _latched = new HashSet<KeyModifier>();
            private KeyModifier _active = KeyModifier.None;

            public Driver(C64Machine m) { _m = m; }

            public void Click(KeyDefinition key)
            {
                if (key.IsModifier)
                {
                    HostKey held = HostOutput(key);
                    if (_latched.Contains(key.LatchModifier))
                    {
                        _latched.Remove(key.LatchModifier);
                        _active = KeyModifier.None;
                        if (held != HostKey.None) ((IInputMachine)_m).KeyUp(held);
                    }
                    else
                    {
                        _latched.Add(key.LatchModifier);
                        _active = key.LatchModifier;
                        if (held != HostKey.None) ((IInputMachine)_m).KeyDown(held);
                    }
                    return;
                }

                KeyOutput? o = key.ResolveOutput(_active);
                if (o == null) return;
                if (o.Kind == KeyOutputKind.Character)
                {
                    ((IMatrixKeyboardMachine)_m).QueueChar(o.Character);
                }
                else if (o.Kind == KeyOutputKind.HostKey)
                {
                    ((IInputMachine)_m).KeyDown(o.Key);
                    ((IInputMachine)_m).KeyUp(o.Key);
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

        private static int CountScreenCode(C64Machine c64, byte code)
        {
            int n = 0;
            for (uint a = 0x0400; a < 0x0400 + 1000; a++)
            {
                if (c64.Peek(a) == code) n++;
            }
            return n;
        }

        // Click a key (optionally with a modifier first), let the matrix play it.
        private static void Type(C64Machine c64, Driver d, KeyDefinition? modifier, KeyDefinition key)
        {
            if (modifier != null) d.Click(modifier);
            d.Click(key);
            for (int i = 0; i < 120 && c64.Keyboard.QueuedCount > 0; i++) c64.Run(8_000);
            for (int i = 0; i < 25; i++) c64.Run(20_000);
            if (modifier != null) d.Click(modifier);   // un-latch
        }

        // Type N copies of a character through the matrix text path and settle.
        private static void TypeChars(C64Machine c64, char ch, int count)
        {
            for (int i = 0; i < count; i++) ((IMatrixKeyboardMachine)c64).QueueChar(ch);
            for (int i = 0; i < 200 && c64.Keyboard.QueuedCount > 0; i++) c64.Run(8_000);
            for (int i = 0; i < 15; i++) c64.Run(20_000);
        }

        /// <summary>
        /// Clicking INST/DEL on the on-screen keyboard deletes the character to the
        /// left of the cursor (the unshifted DEL function). Typing "ZZZ" then one DEL
        /// must leave "ZZ".
        /// </summary>
        [Test]
        public void OnScreen_InstDel_DeletesACharacter()
        {
            C64Machine? c64 = BootedC64();
            if (c64 == null) { Assert.Ignore("C64 ROMs not found."); return; }

            KeyboardLayout layout = Layout(c64);
            Driver d = new Driver(c64);

            // 'Z' = screen code $1A and does not appear in the boot banner.
            TypeChars(c64, 'Z', 3);
            Assert.That(CountScreenCode(c64, 0x1A), Is.EqualTo(3), "typed ZZZ");

            d.Click(KeyByLabel(layout, "INST\nDEL")!);   // unshifted = DEL
            for (int i = 0; i < 25; i++) c64.Run(20_000);

            Assert.That(CountScreenCode(c64, 0x1A), Is.EqualTo(2),
                "INST/DEL must delete one character (ZZZ -> ZZ)");
        }

        /// <summary>
        /// Clicking CLR/HOME on the on-screen keyboard homes the cursor to the top-left
        /// (zero-page cursor row $D6 and column $D3 both become 0).
        /// </summary>
        [Test]
        public void OnScreen_ClrHome_HomesCursor()
        {
            C64Machine? c64 = BootedC64();
            if (c64 == null) { Assert.Ignore("C64 ROMs not found."); return; }

            KeyboardLayout layout = Layout(c64);
            Driver d = new Driver(c64);

            TypeChars(c64, 'Z', 5);          // move the cursor away from home
            Assert.That(c64.Peek(0x00D6) != 0 || c64.Peek(0x00D3) != 0, Is.True, "cursor moved off home");

            d.Click(KeyByLabel(layout, "CLR\nHOME")!);   // unshifted = HOME
            for (int i = 0; i < 20; i++) c64.Run(20_000);

            Assert.That(c64.Peek(0x00D6), Is.EqualTo(0), "CLR/HOME homes the cursor row");
            Assert.That(c64.Peek(0x00D3), Is.EqualTo(0), "CLR/HOME homes the cursor column");
        }

        /// <summary>
        /// Shift + CLR/HOME on the on-screen keyboard clears the whole screen (the CLR
        /// function), leaving it blank.
        /// </summary>
        [Test]
        public void OnScreen_ShiftClrHome_ClearsScreen()
        {
            C64Machine? c64 = BootedC64();
            if (c64 == null) { Assert.Ignore("C64 ROMs not found."); return; }

            KeyboardLayout layout = Layout(c64);
            Driver d = new Driver(c64);

            TypeChars(c64, 'Z', 10);
            Assert.That(NonBlankScreenCount(c64), Is.GreaterThan(0), "screen has text");

            d.Click(KeyByLabel(layout, "SHIFT")!);        // latch Shift (holds its cell)
            d.Click(KeyByLabel(layout, "CLR\nHOME")!);    // Shift+HOME = CLR
            for (int i = 0; i < 30; i++) c64.Run(20_000);
            d.Click(KeyByLabel(layout, "SHIFT")!);        // un-latch

            // The blinking cursor sits on the home cell after the clear and shows as a
            // reversed space ($A0) during the "on" half of its blink. The KERNAL keeps that
            // phase in zero page $CF (1 = the cursor cell is reversed right now). Run the
            // machine until the blink is in its "off" half, so every one of the 1000 cells
            // can be checked, the cursor cell included. One blink half is 20 jiffies (about
            // a third of a second); the deadline here allows several.
            for (int i = 0; i < 200 && c64.Peek(0x00CF) != 0; i++) c64.Run(5_000);
            Assert.That(c64.Peek(0x00CF), Is.EqualTo(0), "the cursor blink must reach its off half");

            Assert.That(NonBlankScreenCount(c64), Is.EqualTo(0),
                "Shift + CLR/HOME must clear the entire screen");
        }

        /// <summary>
        /// Reproduces the PHYSICAL keyboard path: a held Shift key (dispatched as a
        /// KeyDown) plus the character that arrives a frame later via TextInput must
        /// still produce the C64 graphic (Shift+A = spade), exactly like the on-screen
        /// keyboard — not a plain 'A'.
        /// </summary>
        [Test]
        public void PhysicalShiftPlusLetter_ProducesGraphic()
        {
            C64Machine? c64 = BootedC64();
            if (c64 == null)
            {
                Assert.Ignore("C64 ROMs not found — physical-shift test skipped.");
                return;
            }

            int before = CountScreenCode(c64, 0x41);   // spade screen code

            // Physical Shift down (engine dispatch), a frame passes, then the 'A'
            // character arrives (engine dispatches TextInput -> QueueChar), Shift up.
            ((IInputMachine)c64).KeyDown(HostKey.LeftShift);
            for (int i = 0; i < 4; i++) c64.Run(20_000);
            ((IMatrixKeyboardMachine)c64).QueueChar('A');
            for (int i = 0; i < 120 && c64.Keyboard.QueuedCount > 0; i++) c64.Run(8_000);
            for (int i = 0; i < 15; i++) c64.Run(20_000);
            ((IInputMachine)c64).KeyUp(HostKey.LeftShift);

            Assert.That(CountScreenCode(c64, 0x41), Is.GreaterThan(before),
                "physical Shift + A must type the spade graphic, not 'A'");
        }

        /// <summary>
        /// RUN/STOP + RESTORE performs the warm reset: with RUN/STOP held, the
        /// RESTORE NMI re-inits the screen editor (clears the screen back to a
        /// near-empty READY state).
        /// </summary>
        [Test]
        public void RunStopPlusRestore_WarmResets()
        {
            C64Machine? c64 = BootedC64();
            if (c64 == null)
            {
                Assert.Ignore("C64 ROMs not found — RUN/STOP+RESTORE test skipped.");
                return;
            }

            // Fill the screen with some text first.
            ((IMatrixKeyboardMachine)c64).QueueChar('Q');
            ((IMatrixKeyboardMachine)c64).QueueChar('Q');
            ((IMatrixKeyboardMachine)c64).QueueChar('Q');
            for (int i = 0; i < 120 && c64.Keyboard.QueuedCount > 0; i++) c64.Run(8_000);
            for (int i = 0; i < 10; i++) c64.Run(20_000);
            int filled = NonBlankScreenCount(c64);

            // RUN/STOP held + RESTORE (NMI).
            ((IInputMachine)c64).KeyDown(HostKey.Escape);    // RUN/STOP
            for (int i = 0; i < 3; i++) c64.Run(20_000);
            ((IInputMachine)c64).KeyDown(HostKey.PageUp);    // RESTORE → NMI
            ((IInputMachine)c64).KeyUp(HostKey.PageUp);
            for (int i = 0; i < 40; i++) c64.Run(20_000);
            ((IInputMachine)c64).KeyUp(HostKey.Escape);

            int after = NonBlankScreenCount(c64);
            Assert.That(after, Is.LessThan(filled),
                $"RUN/STOP+RESTORE should clear the screen (was {filled} non-blank, now {after})");
        }

        /// <summary>
        /// On-screen path: click RUN/STOP (it latches, holding its cell), then click
        /// RESTORE — the warm reset fires (screen clears).
        /// </summary>
        [Test]
        public void OnScreen_RunStopThenRestore_WarmResets()
        {
            C64Machine? c64 = BootedC64();
            if (c64 == null)
            {
                Assert.Ignore("C64 ROMs not found — on-screen RUN/STOP+RESTORE test skipped.");
                return;
            }

            KeyboardLayout layout = Layout(c64);
            Driver d = new Driver(c64);

            ((IMatrixKeyboardMachine)c64).QueueChar('Q');
            ((IMatrixKeyboardMachine)c64).QueueChar('Q');
            for (int i = 0; i < 120 && c64.Keyboard.QueuedCount > 0; i++) c64.Run(8_000);
            for (int i = 0; i < 8; i++) c64.Run(20_000);
            int filled = NonBlankScreenCount(c64);

            d.Click(KeyByLabel(layout, "RUN\nSTOP")!);   // sticky latch — holds RUN/STOP cell
            for (int i = 0; i < 3; i++) c64.Run(20_000);
            d.Click(KeyByLabel(layout, "RESTORE")!);     // NMI while RUN/STOP held
            for (int i = 0; i < 40; i++) c64.Run(20_000);

            Assert.That(NonBlankScreenCount(c64), Is.LessThan(filled),
                "clicking RUN/STOP then RESTORE on the on-screen keyboard warm-resets");
        }

        private static int NonBlankScreenCount(C64Machine c64)
        {
            int n = 0;
            for (uint a = 0x0400; a < 0x0400 + 1000; a++)
            {
                byte sc = c64.Peek(a);
                if (sc != 0x20 && sc != 0x00) n++;
            }
            return n;
        }

        /// <summary>
        /// C= held while a letter arrives via the TEXT path (QueueChar, as the host
        /// delivers a suppressed key) produces the Commodore graphic, not the Shift
        /// graphic — covering the reported C= + Q case (C=+Q = $6B, Shift+Q = $51).
        /// </summary>
        [Test]
        public void CommodoreHeld_TextPathLetter_ProducesCommodoreGraphic_NotShift()
        {
            C64Machine? c64 = BootedC64();
            if (c64 == null)
            {
                Assert.Ignore("C64 ROMs not found — C= text-path test skipped.");
                return;
            }

            int beforeCmdr = CountScreenCode(c64, 0x6B);   // C=+Q
            int beforeShift = CountScreenCode(c64, 0x51);   // Shift+Q

            ((IInputMachine)c64).KeyDown(HostKey.Tab);          // C= held (Tab = C=)
            ((IMatrixKeyboardMachine)c64).QueueChar('Q');          // Q via the text path
            for (int i = 0; i < 120 && c64.Keyboard.QueuedCount > 0; i++) c64.Run(8_000);
            for (int i = 0; i < 15; i++) c64.Run(20_000);
            ((IInputMachine)c64).KeyUp(HostKey.Tab);

            Assert.That(CountScreenCode(c64, 0x6B), Is.GreaterThan(beforeCmdr), "C= + Q must type the Commodore graphic ($6B)");
            Assert.That(CountScreenCode(c64, 0x51), Is.EqualTo(beforeShift), "C= + Q must NOT type the Shift graphic ($51)");
        }

        /// <summary>
        /// Commodore + Shift together toggles the character set (uppercase/graphics ↔
        /// lowercase/uppercase) — the KERNAL flips the VIC character base in $D018
        /// when it sees both cells held.
        /// </summary>
        [Test]
        public void CommodorePlusShift_TogglesCharacterSet()
        {
            C64Machine? c64 = BootedC64();
            if (c64 == null)
            {
                Assert.Ignore("C64 ROMs not found — C= + Shift charset test skipped.");
                return;
            }

            byte before = c64.Peek(0xD018);

            ((IInputMachine)c64).KeyDown(HostKey.LeftShift);
            ((IInputMachine)c64).KeyDown(HostKey.Tab);   // C= (Tab)
            for (int i = 0; i < 10; i++) c64.Run(20_000);
            ((IInputMachine)c64).KeyUp(HostKey.Tab);
            ((IInputMachine)c64).KeyUp(HostKey.LeftShift);
            for (int i = 0; i < 10; i++) c64.Run(20_000);

            Assert.That(c64.Peek(0xD018), Is.Not.EqualTo(before),
                "C= + Shift should flip the VIC character base ($D018)");
        }

        /// <summary>
        /// Physical Commodore key (Tab = C=) behaves like Shift: held while a letter
        /// key is pressed, it produces the C= graphic (C=+A = $70), not a plain 'A'.
        /// With Alt held the host forwards the letter as a physical key (no TextInput),
        /// so both cells are held together for the ROM to decode.
        /// </summary>
        [Test]
        public void PhysicalCommodorePlusLetter_ProducesGraphic()
        {
            C64Machine? c64 = BootedC64();
            if (c64 == null)
            {
                Assert.Ignore("C64 ROMs not found — physical-C= test skipped.");
                return;
            }

            int before = CountScreenCode(c64, 0x70);   // C=+A graphic screen code

            ((IInputMachine)c64).KeyDown(HostKey.Tab);   // C= (Tab) down
            ((IInputMachine)c64).KeyDown(HostKey.A);         // A down (Alt held → forwarded as a key)
            for (int i = 0; i < 8; i++) c64.Run(20_000);
            ((IInputMachine)c64).KeyUp(HostKey.A);
            ((IInputMachine)c64).KeyUp(HostKey.Tab);
            for (int i = 0; i < 10; i++) c64.Run(20_000);

            Assert.That(CountScreenCode(c64, 0x70), Is.GreaterThan(before),
                "physical C= + A must type the Commodore graphic ($70), not 'A'");
        }

        /// <summary>
        /// Typing through the virtual keyboard produces the correct PETSCII screen
        /// codes — including Shift+A = spade, C=+A = Commodore graphic, Shift+1 = '!'.
        /// </summary>
        [Test]
        public void TypingThroughVirtualKeyboard_ProducesCorrectPetscii()
        {
            C64Machine? c64 = BootedC64();
            if (c64 == null)
            {
                Assert.Ignore("C64 ROMs not found — virtual-keyboard typing test skipped.");
                return;
            }

            KeyboardLayout layout = Layout(c64);
            Driver d = new Driver(c64);
            KeyDefinition shift = KeyByLabel(layout, "SHIFT")!;
            KeyDefinition commodore = KeyByLabel(layout, "C=")!;
            KeyDefinition keyA = KeyByLabel(layout, "A")!;
            KeyDefinition key1 = KeyByLabel(layout, "1")!;

            // Plain Q (screen code $11) — not present in the boot banner.
            int before = CountScreenCode(c64, 0x11);
            Type(c64, d, null, KeyByLabel(layout, "Q")!);
            Assert.That(CountScreenCode(c64, 0x11), Is.GreaterThan(before), "plain Q types the Q glyph");

            // Shift+A → spade (PETSCII $C1 → screen code $41).
            before = CountScreenCode(c64, 0x41);
            Type(c64, d, shift, keyA);
            Assert.That(CountScreenCode(c64, 0x41), Is.GreaterThan(before), "Shift+A types the spade graphic");

            // C=+A → Commodore graphic (PETSCII $B0 → screen code $70).
            before = CountScreenCode(c64, 0x70);
            Type(c64, d, commodore, keyA);
            Assert.That(CountScreenCode(c64, 0x70), Is.GreaterThan(before), "C=+A types the Commodore graphic ($70)");

            // Shift+1 → '!' (PETSCII $21 → screen code $21).
            before = CountScreenCode(c64, 0x21);
            Type(c64, d, shift, key1);
            Assert.That(CountScreenCode(c64, 0x21), Is.GreaterThan(before), "Shift+1 types '!'");
        }
    }
}
