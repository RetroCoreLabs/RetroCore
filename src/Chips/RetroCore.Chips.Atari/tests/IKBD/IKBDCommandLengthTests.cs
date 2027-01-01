//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Chips.Atari.IKBD;

namespace RetroCore.Chips.Atari.Tests.IKBD
{
    /// <summary>
    /// How many bytes each of the 256 command bytes of the intelligent keyboard takes, seen from the
    /// computer: a command is sent, then the byte of a status inquiry again and again, and the first
    /// one that is answered was the next command.
    /// </summary>
    /// <remarks>
    /// Source: Atari, "Intelligent Keyboard (ikbd) Protocol", 26 February 1985, section 9: 9.1 to 9.26
    /// give the parameters of each command, and the start of the section says that "codes not
    /// specified should perform no operation (NOPs)", so they are one byte long. MEMORY LOAD (0x20)
    /// is not in this table: its length depends on its third parameter.
    /// </remarks>
    [TestFixture]
    public class IKBDCommandLengthTests
    {
        private const byte MemoryLoad = 0x20;

        /// <summary>
        /// The inquiry used to find the next command: joystick mode (section 9.27). Its answer is
        /// always eight bytes and starts with 0xF6 and the mode command.
        /// </summary>
        private const byte Inquiry = 0x94;

        private const byte EventReporting = 0x14;
        private const int AnswerLength = 8;

        /// <summary>
        /// The parameters of a command as the document lists them.
        /// </summary>
        private static int ParametersOf(int command)
        {
            switch (command)
            {
                case 0x80: // 9.1 reset: 0x80 0x01
                case 0x07: // 9.2 set mouse button action: %00000mss
                case 0x17: // 9.18 set joystick monitoring: rate
                    return 1;
                case 0x0A: // 9.5 set mouse keycode mode: DELTAX DELTAY
                case 0x0B: // 9.6 set mouse threshold: X Y
                case 0x0C: // 9.7 set mouse scale: X Y
                case 0x21: // 9.25 memory read: ADRMSB ADRLSB
                case 0x22: // 9.26 controller execute: ADRMSB ADRLSB
                    return 2;
                case 0x09: // 9.4 set absolute mouse positioning: XMSB XLSB YMSB YLSB
                    return 4;
                case 0x0E: // 9.9 load mouse position: 0x00 XMSB XLSB YMSB YLSB
                    return 5;
                case 0x19: // 9.20 set joystick keycode mode: RX RY TX TY VX VY
                case 0x1B: // 9.22 time-of-day clock set: YY MM DD hh mm ss
                    return 6;
                default:
                    return 0;
            }
        }

        /// <summary>
        /// Sends the bytes to a keyboard that was just reset and gives everything it sends back.
        /// </summary>
        private static List<byte> AnswerTo(List<byte> bytes)
        {
            IKBDController keyboard = new IKBDController("TestIKBD");
            keyboard.Reset();
            List<byte> answer = new List<byte>();
            keyboard.OnSendByte += answer.Add;
            for (int i = 0; i < bytes.Count; i++)
            {
                keyboard.ReceiveFromHost(bytes[i]);
            }

            int ticks = (bytes.Count + 1) * (AnswerLength + 1) * IKBDController.TicksPerByte;
            for (int i = 0; i < ticks; i++)
            {
                keyboard.Tick();
            }

            return answer;
        }

        /// <summary>
        /// True when the second answer is the first one followed by one answer to the inquiry.
        /// </summary>
        private static bool HasOneAnswerMore(List<byte> before, List<byte> after)
        {
            if (after.Count != before.Count + AnswerLength)
            {
                return false;
            }

            for (int i = 0; i < before.Count; i++)
            {
                if (before[i] != after[i])
                {
                    return false;
                }
            }

            byte mode = after[before.Count + 1];
            return after[before.Count] == 0xF6 && (mode == EventReporting || mode == 0x15 || mode == 0x19);
        }

        /// <summary>
        /// Every command byte but MEMORY LOAD and the two monitoring commands (during which no inquiry
        /// is answered): as many inquiries are swallowed as the command has parameters, and all after
        /// that are answered.
        /// </summary>
        [Test]
        public void EveryCommand_TakesItsParametersAndNoMore([Range(0, 15)] int highHalf)
        {
            for (int low = 0; low < 16; low++)
            {
                int command = (highHalf << 4) | low;
                if (command == MemoryLoad || command == 0x17 || command == 0x18)
                {
                    continue;
                }

                int parameters = ParametersOf(command);
                List<byte> sent = new List<byte>();
                sent.Add((byte)command);
                List<byte> before = AnswerTo(sent);
                for (int inquiry = 1; inquiry <= parameters + 2; inquiry++)
                {
                    sent.Add(Inquiry);
                    List<byte> after = AnswerTo(sent);
                    Assert.That(HasOneAnswerMore(before, after), Is.EqualTo(inquiry > parameters),
                        "command $" + command.ToString("X2") + ": byte " + inquiry + " after it is taken as a new command");
                    before = after;
                }
            }
        }

        /// <summary>
        /// The length does not depend on the values of the parameters: bytes that are commands
        /// themselves, and 0x00 and 0xFF, are taken as parameters all the same.
        /// </summary>
        /// <remarks>
        /// For 0x80 a parameter of 0x01 is left out, because that is the reset, and for joystick
        /// monitoring the length is tested on its own.
        /// </remarks>
        [TestCase(0x80)]
        [TestCase(0x07)]
        [TestCase(0x09)]
        [TestCase(0x0A)]
        [TestCase(0x0B)]
        [TestCase(0x0C)]
        [TestCase(0x0E)]
        [TestCase(0x19)]
        [TestCase(0x1B)]
        [TestCase(0x22)]
        public void Length_DoesNotDependOnTheParameters(int command)
        {
            byte[] values = { 0x00, 0x08, 0x0F, 0x12, 0x13, 0x14, 0x15, 0x16, 0x1A, 0x20, 0x7F, 0x80, 0x87, 0x9A, 0xFF };
            for (int i = 0; i < values.Length; i++)
            {
                List<byte> sent = new List<byte>();
                sent.Add((byte)command);
                for (int p = 0; p < ParametersOf(command); p++)
                {
                    sent.Add(values[i]);
                }

                List<byte> silent = AnswerTo(sent);
                Assert.That(silent, Is.Empty, "command $" + command.ToString("X2") + " with parameters $" + values[i].ToString("X2") + " answers nothing");

                sent.Add(Inquiry);
                Assert.That(HasOneAnswerMore(silent, AnswerTo(sent)), Is.True,
                    "the byte after command $" + command.ToString("X2") + " with parameters $" + values[i].ToString("X2"));
            }
        }

        /// <summary>
        /// Joystick monitoring takes one parameter, fire button monitoring none. No inquiry is answered
        /// while they run (section 9.27), so the byte used here is the event reporting command, which
        /// ends them: after it an inquiry is answered again.
        /// </summary>
        [TestCase(0x17, 1)]
        [TestCase(0x18, 0)]
        public void MonitoringCommands_TakeTheirParametersAndNoMore(int command, int parameters)
        {
            List<byte> sent = new List<byte>();
            sent.Add((byte)command);
            for (int i = 0; i < parameters; i++)
            {
                sent.Add(EventReporting); // as a parameter: a rate of 20
            }

            sent.Add(Inquiry);
            Assert.That(EndsWithEventModeAnswer(AnswerTo(sent)), Is.False, "monitoring runs, so the inquiry is not answered");

            sent[sent.Count - 1] = EventReporting;
            sent.Add(Inquiry);
            Assert.That(EndsWithEventModeAnswer(AnswerTo(sent)), Is.True, "the byte after the parameters ended the monitoring");
        }

        private static bool EndsWithEventModeAnswer(List<byte> answer)
        {
            int start = answer.Count - AnswerLength;
            if (start < 0 || answer[start] != 0xF6 || answer[start + 1] != EventReporting)
            {
                return false;
            }

            for (int i = start + 2; i < answer.Count; i++)
            {
                if (answer[i] != 0x00)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Section 9: the codes that are not specified do nothing. None of them answers, and the
        /// joysticks and the mouse report as before. The inquiry codes are left out.
        /// </summary>
        [Test]
        public void CodesNotSpecified_DoNothing()
        {
            int tested = 0;
            for (int command = 0; command < 256; command++)
            {
                bool isCommand = (command >= 0x07 && command <= 0x1C) || (command >= 0x20 && command <= 0x22) || command == 0x80;
                bool isInquiry = command >= 0x87 && command <= 0x9A;
                if (isCommand || isInquiry)
                {
                    continue;
                }

                tested++;
                List<byte> sent = new List<byte>();
                sent.Add((byte)command);
                Assert.That(AnswerTo(sent), Is.Empty, "code $" + command.ToString("X2"));

                IKBDController keyboard = new IKBDController("TestIKBD");
                keyboard.Reset();
                keyboard.ReceiveFromHost((byte)command);
                List<byte> reports = new List<byte>();
                keyboard.OnSendByte += reports.Add;
                keyboard.SendKeyDown(0x1E);
                keyboard.SendMousePacket(3, 4, true, false);
                for (int i = 0; i < 5 * IKBDController.TicksPerByte; i++)
                {
                    keyboard.Tick();
                }

                Assert.That(reports, Is.EqualTo(new byte[] { 0x1E, 0xFA, 0x03, 0x04 }), "a key and the mouse after code $" + command.ToString("X2"));
            }

            Assert.That(tested, Is.EqualTo(256 - 22 - 3 - 1 - 20), "number of codes tested");
        }
    }
}
