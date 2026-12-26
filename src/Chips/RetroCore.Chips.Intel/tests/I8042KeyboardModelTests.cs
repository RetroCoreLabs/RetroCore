//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Chips.Intel.Keyboard.I8042;
using NUnit.Framework;

namespace RetroCore.Chips.Intel.Tests
{
    /// <summary>
    /// The keyboard commands that the 84-key AT keyboard and the 101/102-key Enhanced keyboard
    /// answer differently. Source: IBM PC AT Technical Reference 6183355 (March 1986), chapter
    /// 4: "84-Key Keyboard" pages 4-7 to 4-11, "101/102-Key Keyboard" pages 4-39 to 4-47.
    /// </summary>
    /// <remarks>
    /// Found 2026-11-22: the COHERENT 4.0.1 kernel built for the "U.S. 101-key AT keyboard"
    /// sends Set Key Type - Make (FD); the controller answered Resend, the kernel sent FD
    /// again, and the start from the hard disk never got past the kernel banner.
    /// </remarks>
    [TestFixture]
    public class I8042KeyboardModelTests
    {
        private const uint Data = 0x60;
        private const byte Ack = 0xFA;
        private const byte Resend = 0xFE;

        /// <summary>
        /// Page 4-43: Set Key Type (FB, FC, FD): "The keyboard responds with ACK, clears its
        /// output buffer, and prepares to receive key identification." Each key code is
        /// acknowledged and the next command ends the list.
        /// </summary>
        [Test]
        public void Enhanced_keyboard_acknowledges_set_key_type_make_and_its_key_list()
        {
            I8042Controller kbc = New(AtKeyboardModel.Enhanced101Key);
            kbc.WritePort(Data, 0xFD);
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { Ack }), "FD");
            kbc.WritePort(Data, 0x39);
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { Ack }), "a set 3 key code");
            kbc.WritePort(Data, 0xEE);
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { 0xEE }), "Echo ends the list and is carried out");
        }

        /// <summary>
        /// Page 4-43: Set All Keys (F7-FA): "The keyboard responds with ACK, clears its output
        /// buffer, sets all keys to the type indicated by the command, and continues scanning".
        /// </summary>
        [Test]
        public void Enhanced_keyboard_acknowledges_set_all_keys()
        {
            byte[] commands = { 0xF7, 0xF8, 0xF9, 0xFA, 0xFB, 0xFC };
            for (int i = 0; i < commands.Length; i++)
            {
                I8042Controller kbc = New(AtKeyboardModel.Enhanced101Key);
                kbc.WritePort(Data, commands[i]);
                Assert.That(Drain(kbc), Is.EqualTo(new byte[] { Ack }), "command 0x" + commands[i].ToString("X2"));
            }
        }

        /// <summary>
        /// Page 4-41: "Hex EF and hex F1 are invalid commands and are not supported. If one of
        /// these is sent, the keyboard does not acknowledge the command, but returns a Resend".
        /// </summary>
        [Test]
        public void Enhanced_keyboard_answers_resend_to_ef_and_f1()
        {
            I8042Controller kbc = New(AtKeyboardModel.Enhanced101Key);
            kbc.WritePort(Data, 0xEF);
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { Resend }), "EF");
            kbc.WritePort(Data, 0xF1);
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { Resend }), "F1");
        }

        /// <summary>
        /// Page 4-42: F0 with option 00 makes the keyboard "acknowledge with ACK and send a
        /// byte telling the system which scan code set is currently in use"; after a reset the
        /// keyboard "defaults to scan code set 2".
        /// </summary>
        [Test]
        public void Enhanced_keyboard_reports_the_selected_scan_code_set()
        {
            I8042Controller kbc = New(AtKeyboardModel.Enhanced101Key);
            kbc.WritePort(Data, 0xF0);
            kbc.WritePort(Data, 0x00);
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { Ack, Ack, 0x02 }), "set 2 after power-on");
            kbc.WritePort(Data, 0xF0);
            kbc.WritePort(Data, 0x03);
            kbc.WritePort(Data, 0xF0);
            kbc.WritePort(Data, 0x00);
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { Ack, Ack, Ack, Ack, 0x03 }), "set 3 selected");
        }

        /// <summary>Page 4-47: the Enhanced keyboard answers Read ID with ACK, AB, 83.</summary>
        [Test]
        public void Enhanced_keyboard_answers_read_id()
        {
            I8042Controller kbc = New(AtKeyboardModel.Enhanced101Key);
            kbc.WritePort(Data, 0xF2);
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { Ack, 0xAB, 0x83 }));
        }

        /// <summary>
        /// Page 4-8: on the 84-key keyboard "Hex FD through F7" and "Hex F2 through EF" are
        /// no-operation commands: "the keyboard will acknowledge the command and continue in its
        /// prior scanning state. No other operation will occur." So F2 gives no ID.
        /// </summary>
        [Test]
        public void At84Key_keyboard_acknowledges_the_no_operation_commands_and_gives_no_id()
        {
            byte[] commands = { 0xEF, 0xF0, 0xF1, 0xF2, 0xF7, 0xF8, 0xF9, 0xFA, 0xFB, 0xFC, 0xFD };
            for (int i = 0; i < commands.Length; i++)
            {
                I8042Controller kbc = New(AtKeyboardModel.IbmAt84Key);
                kbc.WritePort(Data, commands[i]);
                Assert.That(Drain(kbc), Is.EqualTo(new byte[] { Ack }), "command 0x" + commands[i].ToString("X2"));
                // No option byte is awaited: an Echo straight after is carried out.
                kbc.WritePort(Data, 0xEE);
                Assert.That(Drain(kbc), Is.EqualTo(new byte[] { 0xEE }), "Echo after 0x" + commands[i].ToString("X2"));
            }
        }

        /// <summary>
        /// Set 2 is the keyboard's power-on set (page 4-42). With the 8042's translation off
        /// (command byte bit 6 clear) the host gets the set 2 codes: A is 1C, its break F0 1C.
        /// </summary>
        [Test]
        public void Set2_codes_reach_the_host_when_translation_is_off()
        {
            I8042Controller kbc = New(AtKeyboardModel.Enhanced101Key);
            WriteCommandByte(kbc, 0x00);
            kbc.InjectScanCode(0x1E);
            kbc.InjectScanCode(0x9E);
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { 0x1C, 0xF0, 0x1C }));
        }

        /// <summary>
        /// With command byte bit 6 set the 8042 translates set 2 to set 1 (ROM 1503033,
        /// 0185-01BA, table at $0300): A arrives as 1E and 9E, and the F0 is not passed on.
        /// </summary>
        [Test]
        public void Translation_turns_set2_into_set1()
        {
            I8042Controller kbc = New(AtKeyboardModel.Enhanced101Key);
            WriteCommandByte(kbc, 0x40);
            kbc.InjectScanCode(0x1E);
            kbc.InjectScanCode(0x9E);
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { 0x1E, 0x9E }));
        }

        /// <summary>
        /// The ID passes the translation too: 83 becomes 02 (ROM 0187-018C) and the table
        /// gives 41, so a translating controller reports AB 41 (the AT BIOS accepts both).
        /// </summary>
        [Test]
        public void Read_id_through_the_translation_is_ab_41()
        {
            I8042Controller kbc = New(AtKeyboardModel.Enhanced101Key);
            WriteCommandByte(kbc, 0x40);
            kbc.WritePort(Data, 0xF2);
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { Ack, 0xAB, 0x41 }));
        }

        /// <summary>
        /// Set 3 (page 4-58): one code per key, break F0 + make, sent only for a key whose type
        /// has a break. A is typematic by default (no break); after FC (make/break) for A its
        /// break is sent. Left Shift is make/break by default.
        /// </summary>
        [Test]
        public void Set3_codes_follow_the_key_types()
        {
            I8042Controller kbc = New(AtKeyboardModel.Enhanced101Key);
            WriteCommandByte(kbc, 0x00);
            kbc.WritePort(Data, 0xF0);
            kbc.WritePort(Data, 0x03);
            Drain(kbc);
            kbc.InjectScanCode(0x1E);
            kbc.InjectScanCode(0x9E);
            kbc.InjectScanCode(0x2A);
            kbc.InjectScanCode(0xAA);
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { 0x1C, 0x12, 0xF0, 0x12 }), "A typematic, left Shift make/break");

            kbc.WritePort(Data, 0xFC);
            kbc.WritePort(Data, 0x1C);
            kbc.WritePort(Data, 0xF4);
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { Ack, Ack, Ack }));
            kbc.InjectScanCode(0x1E);
            kbc.InjectScanCode(0x9E);
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { 0x1C, 0xF0, 0x1C }), "A made make/break");

            // An E0 key: Up is E0 48 in set 1, 63 in set 3, typematic (no break).
            Span<byte> up = stackalloc byte[] { 0xE0, 0x48 };
            kbc.InjectScanCodes(up);
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { 0x63 }));
        }

        /// <summary>
        /// Set All Keys - Make/Break (F8): every key sends its break (page 4-43); Set Default
        /// (F6) puts the default types back.
        /// </summary>
        [Test]
        public void Set3_set_all_keys_and_set_default()
        {
            I8042Controller kbc = New(AtKeyboardModel.Enhanced101Key);
            WriteCommandByte(kbc, 0x00);
            kbc.WritePort(Data, 0xF0);
            kbc.WritePort(Data, 0x03);
            kbc.WritePort(Data, 0xF8);
            Drain(kbc);
            kbc.InjectScanCode(0x1E);
            kbc.InjectScanCode(0x9E);
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { 0x1C, 0xF0, 0x1C }), "F8");
            kbc.WritePort(Data, 0xF6);
            Drain(kbc);
            kbc.InjectScanCode(0x1E);
            kbc.InjectScanCode(0x9E);
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { 0x1C }), "F6 restores typematic");
        }

        // Command 60: write the 8042 command byte.
        private static void WriteCommandByte(I8042Controller kbc, byte value)
        {
            kbc.WritePort(0x64, 0x60);
            kbc.WritePort(Data, value);
        }

        // A fresh controller with the given keyboard, the power-on bytes (none) drained.
        private static I8042Controller New(AtKeyboardModel model)
        {
            I8042Controller kbc = new I8042Controller(Data, "kbc");
            kbc.KeyboardModel = model;
            Drain(kbc);
            return kbc;
        }

        // Read port 0x60 for as long as bytes keep arriving (I8042Line clocks each one over).
        // Two frames are allowed per byte: with translation on, an F0 crosses the line and
        // gives the host nothing, so the next byte comes one frame later.
        private static List<byte> Drain(I8042Controller kbc)
        {
            List<byte> codes = new List<byte>();
            int guard = 0;
            while ((I8042Line.WaitForByte(kbc) || I8042Line.WaitForByte(kbc)) && guard++ < 64)
                codes.Add(kbc.ReadPort(Data));
            return codes;
        }
    }
}
