//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Chips.Intel.Keyboard.I8042;
using NUnit.Framework;

namespace RetroCore.Chips.Intel.Tests
{
    /// <summary>
    /// The AT keyboard behind the 8042, checked against the IBM 7531/7532 Industrial
    /// Computer Technical Reference, chapter 4 (pages 4-3 to 4-13).
    /// </summary>
    /// <remarks>
    /// Each test quotes the sentence of the manual it checks. The scan codes used are set 1
    /// (what the CPU reads at port 0x60).
    /// </remarks>
    [TestFixture]
    public class I8042KeyboardManualTests
    {
        private const uint Data = 0x60;
        private const uint Status = 0x64;
        private const byte StatusObf = 0x01;

        private const byte Ack = 0xFA;
        private const byte Resend = 0xFE;
        private const byte Overrun = 0xFF;

        /// <summary>
        /// Page 4-3: "A 16-byte first-in-first-out (FIFO) buffer"; "An overrun code replaces
        /// byte 17. If more keys are pressed before the system allows keyboard output, the
        /// additional data is lost." The first byte crosses the line into the 8042's own
        /// output register, so the keyboard buffer then holds the next 16.
        /// </summary>
        [Test]
        public void Buffer_holds_16_codes_then_the_overrun_code_then_loses_the_rest()
        {
            I8042Controller kbc = New();
            kbc.InjectScanCode(0x02);
            I8042Line.WaitForByte(kbc);   // the first byte crosses the line into the 8042
            for (int i = 1; i < 20; i++) kbc.InjectScanCode((byte)(0x02 + i));

            List<byte> got = Drain(kbc);
            Assert.That(got.Count, Is.EqualTo(18), "1 in the 8042 + 16 in the keyboard + the overrun code");
            for (int i = 0; i < 17; i++) Assert.That(got[i], Is.EqualTo((byte)(0x02 + i)), "byte " + i);
            Assert.That(got[17], Is.EqualTo(Overrun), "set 1 overrun code (page 4-13)");
        }

        /// <summary>
        /// After the system has read bytes out, new keys are accepted again: page 4-3 "When the
        /// keyboard is allowed to send data, the bytes in the buffer will be sent as in normal
        /// operation, and new data entered is detected and sent."
        /// </summary>
        [Test]
        public void After_an_overrun_new_keys_are_accepted_once_there_is_room()
        {
            I8042Controller kbc = New();
            for (int i = 0; i < 18; i++) kbc.InjectScanCode(0x10);
            Drain(kbc);

            kbc.InjectScanCode(0x1E);
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { 0x1E }));
        }

        /// <summary>
        /// Page 4-3: "If keystrokes generate a multiple-byte sequence, the entire sequence must
        /// fit into the available buffer space or the keystroke is discarded and a
        /// buffer-overrun condition occurs." Fill the buffer to 15, then send an E0 pair.
        /// </summary>
        [Test]
        public void A_two_byte_keystroke_that_does_not_fit_is_discarded_whole()
        {
            I8042Controller kbc = New();
            kbc.InjectScanCode(0x10);
            I8042Line.WaitForByte(kbc);   // 1 in the 8042 ...
            for (int i = 1; i < 16; i++) kbc.InjectScanCode(0x10);   // ... 15 in the buffer
            kbc.InjectScanCodes(new byte[] { 0xE0, 0x4B });

            List<byte> got = Drain(kbc);
            Assert.That(got.Count, Is.EqualTo(17));
            Assert.That(got.Contains(0xE0), Is.False, "no half keystroke may reach the CPU");
            Assert.That(got[16], Is.EqualTo(Overrun));
        }

        /// <summary>
        /// Page 4-6: Default Disable (F5) "responds with Acknowledge (ACK), clears its output
        /// buffer, sets the default conditions, stops scanning". The byte already in the 8042's
        /// own output register is not the keyboard's buffer and still arrives first.
        /// </summary>
        [Test]
        public void Default_disable_clears_the_buffer_and_stops_scanning()
        {
            I8042Controller kbc = New();
            kbc.InjectScanCode(0x1E);
            I8042Line.WaitForByte(kbc);   // 1E crosses the line into the 8042's register
            kbc.InjectScanCode(0x9E);
            kbc.InjectScanCode(0x30);
            kbc.WritePort(Data, 0xF5);
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { 0x1E, Ack }));

            kbc.InjectScanCode(0x1E);
            Assert.That(Drain(kbc), Is.Empty, "a key pressed while not scanning is not seen");
        }

        /// <summary>
        /// Page 4-7: Enable (F4) "responds with ACK, clears its output buffer, and starts
        /// scanning".
        /// </summary>
        [Test]
        public void Enable_clears_the_buffer_and_starts_scanning()
        {
            I8042Controller kbc = New();
            kbc.WritePort(Data, 0xF5);
            Drain(kbc);

            kbc.WritePort(Data, 0xF4);
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { Ack }));
            kbc.InjectScanCode(0x1E);
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { 0x1E }), "scanning again after F4");

            kbc.InjectScanCode(0x1E);
            I8042Line.WaitForByte(kbc);   // 1E crosses the line into the 8042's register
            kbc.InjectScanCode(0x9E);
            kbc.InjectScanCode(0x30);
            kbc.WritePort(Data, 0xF4);
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { 0x1E, Ack }), "F4 also empties the buffer");
        }

        /// <summary>
        /// Page 4-8: Set Default (F6) "responds with ACK, clears its output buffer, sets the
        /// default conditions, and continues scanning (if it was previously enabled)".
        /// </summary>
        [Test]
        public void Set_default_clears_the_buffer_and_keeps_the_scanning_state()
        {
            I8042Controller kbc = New();
            kbc.InjectScanCode(0x1E);
            I8042Line.WaitForByte(kbc);   // 1E crosses the line into the 8042's register
            kbc.InjectScanCode(0x9E);
            kbc.WritePort(Data, 0xF6);
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { 0x1E, Ack }));
            kbc.InjectScanCode(0x30);
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { 0x30 }), "still scanning after F6");

            kbc.WritePort(Data, 0xF5);
            kbc.WritePort(Data, 0xF6);
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { Ack, Ack }));
            kbc.InjectScanCode(0x30);
            Assert.That(Drain(kbc), Is.Empty, "F6 does not start scanning that F5 stopped");
        }

        /// <summary>
        /// Pages 4-10 and 4-11: Set/Reset Mode Indicators (ED) "responds to the command byte
        /// with ACK, discontinues scanning, and waits for the option byte"; on the option byte
        /// it ACKs "and, if the keyboard was previously enabled, continues scanning".
        /// </summary>
        [Test]
        public void Set_leds_stops_scanning_until_the_option_byte()
        {
            I8042Controller kbc = New();
            kbc.WritePort(Data, 0xED);
            kbc.InjectScanCode(0x1E);
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { Ack }), "the key is not seen while waiting");

            kbc.WritePort(Data, 0x02);
            kbc.InjectScanCode(0x30);
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { Ack, 0x30 }));
        }

        /// <summary>
        /// Page 4-11: "If another command is received in place of the option byte, execution
        /// of the Set/Reset Mode Indicators command is stopped, with no change to the indicator
        /// states, and the new command is processed."
        /// </summary>
        [Test]
        public void A_command_in_place_of_the_led_byte_is_processed_as_a_command()
        {
            I8042Controller kbc = New();
            kbc.WritePort(Data, 0xED);
            kbc.WritePort(Data, 0xF2);   // Read ID instead of the option byte
            // The ID is AB 83; through the controller's translation 83 becomes 41 (ROM
            // 1503033, 0187-018C and the table at $0300).
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { Ack, Ack, 0xAB, 0x41 }));
        }

        /// <summary>
        /// Page 4-9: Set Typematic Rate/Delay (F3) "stops without change to the existing rate
        /// if another command is received instead of the rate/delay value byte".
        /// </summary>
        [Test]
        public void A_command_in_place_of_the_typematic_byte_is_processed_as_a_command()
        {
            I8042Controller kbc = New();
            kbc.WritePort(Data, 0xF3);
            kbc.WritePort(Data, 0xFF);   // Reset instead of the rate byte
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { Ack, Ack, 0xAA }));
        }

        /// <summary>
        /// Page 4-11: "Hex EF, hex F1, and hex FD through F7 are invalid commands ... the
        /// keyboard does not acknowledge the command, but returns a Resend command and
        /// continues in its prior scanning state."
        /// </summary>
        [Test]
        public void Invalid_commands_answer_resend_not_ack()
        {
            byte[] invalid = { 0xEF, 0xF1, 0xF7, 0xF8, 0xF9, 0xFA, 0xFB, 0xFC, 0xFD };
            for (int i = 0; i < invalid.Length; i++)
            {
                I8042Controller kbc = New();
                kbc.WritePort(Data, invalid[i]);
                Assert.That(Drain(kbc), Is.EqualTo(new byte[] { Resend }), "command 0x" + invalid[i].ToString("X2"));
                kbc.InjectScanCode(0x1E);
                Assert.That(Drain(kbc), Is.EqualTo(new byte[] { 0x1E }), "still scanning after 0x" + invalid[i].ToString("X2"));
            }
        }

        /// <summary>
        /// Page 4-7: on Resend "the keyboard sends the previous output again (unless the
        /// previous output was Resend, in which case the keyboard resends the last byte before
        /// the Resend command)".
        /// </summary>
        [Test]
        public void Resend_after_a_resend_answer_sends_the_byte_before_it()
        {
            // Each answer is read before the next command is sent: "No transmission should
            // be sent to the keyboard until acknowledgment is received for the previous byte
            // sent" (PC AT Technical Reference 1502494, page 1-31).
            I8042Controller kbc = New();
            List<byte> got = new List<byte>();
            kbc.WritePort(Data, 0xEE);   // Echo -> EE
            got.AddRange(Drain(kbc));
            kbc.WritePort(Data, 0xEF);   // invalid -> FE
            got.AddRange(Drain(kbc));
            kbc.WritePort(Data, 0xFE);   // Resend -> EE again, not FE
            got.AddRange(Drain(kbc));
            Assert.That(got, Is.EqualTo(new byte[] { 0xEE, Resend, 0xEE }));
        }

        /// <summary>
        /// Page 4-7: Resend sends "the previous output" - a scan code is output as much as a
        /// response is.
        /// </summary>
        [Test]
        public void Resend_after_a_scan_code_sends_the_scan_code()
        {
            I8042Controller kbc = New();
            kbc.InjectScanCode(0x1E);
            Drain(kbc);
            kbc.WritePort(Data, 0xFE);
            Assert.That(Drain(kbc), Is.EqualTo(new byte[] { 0x1E }));
        }

        /// <summary>
        /// Page 1-38: "E0 Read Test Inputs-This command causes the controller to read its T0
        /// and T1 inputs. This data is placed in the output buffer. Data bit 0 represents T0,
        /// and data bit 1 represents T1." Page 1-37, command-byte bit 4: "disables the
        /// keyboard interface by driving the 'clock' line low". The DTK BIOS writes command
        /// byte 0x54 and then needs bit 0 = 0.
        /// </summary>
        [Test]
        public void Read_test_inputs_answers_and_shows_the_clock_low_while_the_keyboard_is_disabled()
        {
            I8042Controller kbc = New();
            kbc.WritePort(Status, 0x60);
            kbc.WritePort(Data, 0x54);   // command byte: keyboard disabled
            kbc.WritePort(Status, 0xE0);
            Assert.That(kbc.ReadPort(Status) & StatusObf, Is.EqualTo(StatusObf), "E0 must place an answer in the output buffer");
            Assert.That(kbc.ReadPort(Data) & 0x01, Is.EqualTo(0), "T0 (keyboard clock) is driven low");
        }

        /// <summary>
        /// With the keyboard interface enabled and nothing waiting, the clock line rests high
        /// (page 4-7: the system lets the keyboard send by "raising the 'clock' and 'data'
        /// lines").
        /// </summary>
        [Test]
        public void Read_test_inputs_shows_both_lines_high_when_the_keyboard_is_enabled_and_idle()
        {
            I8042Controller kbc = New();
            kbc.WritePort(Status, 0x60);
            kbc.WritePort(Data, 0x44);   // command byte: keyboard enabled
            kbc.WritePort(Status, 0xE0);
            Assert.That(kbc.ReadPort(Data) & 0x03, Is.EqualTo(0x03));
        }

        // A fresh controller with the power-on bytes (none here) drained, and the command
        // byte's translation bit (bit 6) set as every AT BIOS leaves it, so the keyboard's
        // set 2 codes reach the host as set 1 (ROM 1503033, 0185-01BA). These tests inject
        // and expect set 1 codes.
        private static I8042Controller New()
        {
            I8042Controller kbc = new I8042Controller(Data, "kbc");
            kbc.WritePort(Status, 0x60);
            kbc.WritePort(Data, 0x40);
            Drain(kbc);
            return kbc;
        }

        // Read port 0x60 for as long as bytes keep arriving: each byte from the keyboard
        // crosses the line in 11 clocks after the last one was read (I8042Line).
        private static List<byte> Drain(I8042Controller kbc)
        {
            List<byte> codes = new List<byte>();
            int guard = 0;
            while (I8042Line.WaitForByte(kbc) && guard++ < 64)
                codes.Add(kbc.ReadPort(Data));
            return codes;
        }
    }
}
