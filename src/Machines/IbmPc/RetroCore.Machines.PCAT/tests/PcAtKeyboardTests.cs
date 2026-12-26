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

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Unit tests for the PC/AT host-keyboard path (now aligned with the Generic8086/XT
    /// model via the shared <see cref="PcScanCodeSet1"/>). Verifies the scan-code sequence
    /// the 8042 receives for text input: unshifted characters, Shift-synthesised
    /// uppercase / shifted symbols (using the RIGHT Shift to avoid the 0xAA BAT collision),
    /// and the text-input-mode physical-Shift drop.
    /// </summary>
    [TestFixture]
    public class PcAtKeyboardTests
    {
        private const uint DataPort = 0x60;
        private const uint StatusPort = 0x64;

        // Drain the 8042 output buffer into a list of scan codes (make/break bytes), letting
        // each byte cross the keyboard line first (PcAtKeyboardLine).
        private static List<byte> Drain(PcAt286Machine m)
        {
            var codes = new List<byte>();
            int guard = 0;
            while (PcAtKeyboardLine.WaitForByte(m) && guard++ < 64)
                codes.Add(m.KeyboardController.ReadPort(DataPort));
            return codes;
        }

        private static PcAt286Machine FreshMachine()
        {
            PcAt286Machine m = new PcAt286Machine();
            PcAtKeyboardLine.SetCommandByteAsTheAtBios(m);
            Drain(m);   // discard any power-on/self-test bytes so the test sees only its own input
            return m;
        }

        [Test]
        public void TextInput_lowercase_letter_injects_make_and_break_no_shift()
        {
            PcAt286Machine m = FreshMachine();
            ((IInputMachine)m).TextInput('a');
            // 'a' = scan 0x1E; make then break (0x1E | 0x80 = 0x9E). No Shift.
            Assert.That(Drain(m), Is.EqualTo(new byte[] { 0x1E, 0x9E }));
        }

        [Test]
        public void TextInput_uppercase_letter_is_wrapped_in_right_shift()
        {
            PcAt286Machine m = FreshMachine();
            ((IInputMachine)m).TextInput('A');
            // RIGHT Shift make 0x36, 'A' make 0x1E, 'A' break 0x9E, RIGHT Shift break 0xB6.
            Assert.That(Drain(m), Is.EqualTo(new byte[] { 0x36, 0x1E, 0x9E, 0xB6 }));
        }

        [Test]
        public void TextInput_control_character_is_typed_with_the_ctrl_key()
        {
            // A typist enters Ctrl-D (04h) by holding Ctrl and pressing D: left Ctrl make 0x1D,
            // 'D' make 0x20, 'D' break 0xA0, Ctrl break 0x9D. An OS that reads the keyboard
            // itself (SCO Xenix 286: "Type CONTROL-d to proceed") never sees the BIOS
            // Alt+keypad entry this used to fall back to.
            PcAt286Machine m = FreshMachine();
            ((IInputMachine)m).TextInput('\u0004');
            Assert.That(Drain(m), Is.EqualTo(new byte[] { 0x1D, 0x20, 0xA0, 0x9D }));
        }

        [Test]
        public void TextInput_shifted_symbol_is_wrapped_in_right_shift()
        {
            PcAt286Machine m = FreshMachine();
            ((IInputMachine)m).TextInput(':');   // ':' = Shift + ';' (scan 0x27)
            Assert.That(Drain(m), Is.EqualTo(new byte[] { 0x36, 0x27, 0xA7, 0xB6 }));
        }

        [Test]
        public void TextInput_digit_and_shifted_digit_map_correctly()
        {
            PcAt286Machine m = FreshMachine();
            ((IInputMachine)m).TextInput('1');
            Assert.That(Drain(m), Is.EqualTo(new byte[] { 0x02, 0x82 }), "'1' unshifted");

            ((IInputMachine)m).TextInput('!');   // Shift + '1'
            Assert.That(Drain(m), Is.EqualTo(new byte[] { 0x36, 0x02, 0x82, 0xB6 }), "'!' = Shift+1");
        }

        [Test]
        public void In_text_mode_physical_shift_is_dropped()
        {
            PcAt286Machine m = FreshMachine();
            ((IInputMachine)m).SetTextInputMode(true);

            ((IInputMachine)m).KeyDown(HostKey.LeftShift);
            ((IInputMachine)m).KeyUp(HostKey.LeftShift);
            Assert.That(Drain(m), Is.Empty, "physical Shift must be dropped in text-input mode");

            // A normal key still flows through.
            ((IInputMachine)m).KeyDown(HostKey.A);
            Assert.That(Drain(m), Is.EqualTo(new byte[] { 0x1E }));
        }

        [Test]
        public void Raw_mode_passes_physical_shift_through()
        {
            PcAt286Machine m = FreshMachine();
            // Default (raw) mode: physical Shift is delivered.
            ((IInputMachine)m).KeyDown(HostKey.LeftShift);
            Assert.That(Drain(m), Is.EqualTo(new byte[] { 0x2A }), "raw mode delivers the physical Shift make");
        }

        [Test]
        public void Arrow_key_emits_E0_prefixed_make_and_break()
        {
            PcAt286Machine m = FreshMachine();
            // Gray Left arrow = E0 4B (make), E0 CB (break) — the E0 prefix distinguishes it
            // from keypad-4 (bare 0x4B). Without the prefix DOS reads it as a keypad press.
            ((IInputMachine)m).KeyDown(HostKey.Left);
            Assert.That(Drain(m), Is.EqualTo(new byte[] { 0xE0, 0x4B }), "gray Left make");
            ((IInputMachine)m).KeyUp(HostKey.Left);
            Assert.That(Drain(m), Is.EqualTo(new byte[] { 0xE0, 0xCB }), "gray Left break");
        }

        [Test]
        public void F11_and_F12_emit_enhanced_keyboard_make_and_break()
        {
            PcAt286Machine m = FreshMachine();
            var im = (IInputMachine)m;
            // Enhanced (101-key) F11 = 0x57, F12 = 0x58, no E0 prefix. The Bochs rombios opens its
            // boot menu on F12 (scan 0x58 -> BIOS key 0x86); the key was silently dropped before
            // these rows existed in PcScanCodeSet1 (reported 2026-09-06).
            im.KeyDown(HostKey.F11); Assert.That(Drain(m), Is.EqualTo(new byte[] { 0x57 }), "F11 make");
            im.KeyUp(HostKey.F11); Assert.That(Drain(m), Is.EqualTo(new byte[] { 0xD7 }), "F11 break");
            im.KeyDown(HostKey.F12); Assert.That(Drain(m), Is.EqualTo(new byte[] { 0x58 }), "F12 make");
            im.KeyUp(HostKey.F12); Assert.That(Drain(m), Is.EqualTo(new byte[] { 0xD8 }), "F12 break");
        }

        [Test]
        public void Nav_cluster_keys_are_all_E0_prefixed()
        {
            PcAt286Machine m = FreshMachine();
            var im = (IInputMachine)m;
            im.KeyDown(HostKey.Home); Assert.That(Drain(m), Is.EqualTo(new byte[] { 0xE0, 0x47 }), "Home");
            im.KeyDown(HostKey.End); Assert.That(Drain(m), Is.EqualTo(new byte[] { 0xE0, 0x4F }), "End");
            im.KeyDown(HostKey.Insert); Assert.That(Drain(m), Is.EqualTo(new byte[] { 0xE0, 0x52 }), "Insert");
            im.KeyDown(HostKey.Delete); Assert.That(Drain(m), Is.EqualTo(new byte[] { 0xE0, 0x53 }), "Delete");
            im.KeyDown(HostKey.PageUp); Assert.That(Drain(m), Is.EqualTo(new byte[] { 0xE0, 0x49 }), "PageUp");
            im.KeyDown(HostKey.PageDown); Assert.That(Drain(m), Is.EqualTo(new byte[] { 0xE0, 0x51 }), "PageDown");
            im.KeyDown(HostKey.Up); Assert.That(Drain(m), Is.EqualTo(new byte[] { 0xE0, 0x48 }), "Up");
            im.KeyDown(HostKey.Down); Assert.That(Drain(m), Is.EqualTo(new byte[] { 0xE0, 0x50 }), "Down");
            im.KeyDown(HostKey.Right); Assert.That(Drain(m), Is.EqualTo(new byte[] { 0xE0, 0x4D }), "Right");
        }

        [Test]
        public void Right_ctrl_and_right_alt_are_E0_prefixed()
        {
            PcAt286Machine m = FreshMachine();
            var im = (IInputMachine)m;
            // Right Ctrl = E0 1D, Right Alt (AltGr) = E0 38.
            im.KeyDown(HostKey.RightCtrl); Assert.That(Drain(m), Is.EqualTo(new byte[] { 0xE0, 0x1D }), "Right Ctrl");
            im.KeyDown(HostKey.RightAlt); Assert.That(Drain(m), Is.EqualTo(new byte[] { 0xE0, 0x38 }), "Right Alt / AltGr");
        }

        [Test]
        public void Numeric_keypad_keys_emit_bare_codes_no_E0()
        {
            PcAt286Machine m = FreshMachine();
            var im = (IInputMachine)m;
            // Keypad keys share the base code with the gray nav cluster but WITHOUT the E0
            // prefix — that is how the BIOS tells keypad-7 from Home, etc.
            im.KeyDown(HostKey.NumPad7); Assert.That(Drain(m), Is.EqualTo(new byte[] { 0x47 }), "keypad 7");
            im.KeyDown(HostKey.NumPad0); Assert.That(Drain(m), Is.EqualTo(new byte[] { 0x52 }), "keypad 0");
            im.KeyDown(HostKey.Add); Assert.That(Drain(m), Is.EqualTo(new byte[] { 0x4E }), "keypad +");
            im.KeyDown(HostKey.Subtract); Assert.That(Drain(m), Is.EqualTo(new byte[] { 0x4A }), "keypad -");
            im.KeyDown(HostKey.Multiply); Assert.That(Drain(m), Is.EqualTo(new byte[] { 0x37 }), "keypad *");
            im.KeyDown(HostKey.Decimal); Assert.That(Drain(m), Is.EqualTo(new byte[] { 0x53 }), "keypad .");
            // Keypad '/' is the E0-prefixed twin of the main-row '/'.
            im.KeyDown(HostKey.Divide); Assert.That(Drain(m), Is.EqualTo(new byte[] { 0xE0, 0x35 }), "keypad /");
        }

        [Test]
        public void Ctrl_C_chord_flows_as_raw_scancodes()
        {
            PcAt286Machine m = FreshMachine();
            var im = (IInputMachine)m;
            // Raw Ctrl+C = Ctrl make (0x1D) + C make (0x2E), then C break (0xAE) + Ctrl break (0x9D).
            // The guest BIOS composes ^C from this — the sequence a real keyboard sends.
            im.KeyDown(HostKey.LeftCtrl);
            im.KeyDown(HostKey.C);
            im.KeyUp(HostKey.C);
            im.KeyUp(HostKey.LeftCtrl);
            Assert.That(Drain(m), Is.EqualTo(new byte[] { 0x1D, 0x2E, 0xAE, 0x9D }));
        }

        [Test]
        public void Shift_4_chord_flows_as_raw_scancodes()
        {
            PcAt286Machine m = FreshMachine();
            var im = (IInputMachine)m;
            // Raw Shift+4 = Shift make (0x2A) + '4' make (0x05); the guest BIOS yields '$' on a
            // US layout. This is the authentic path (no host character synthesis).
            im.KeyDown(HostKey.LeftShift);
            im.KeyDown(HostKey.D4);
            Assert.That(Drain(m), Is.EqualTo(new byte[] { 0x2A, 0x05 }));
        }
    }
}
