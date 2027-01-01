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
    /// The answers of the intelligent keyboard to the status inquiries about the joysticks (0x94,
    /// 0x95, 0x99 and 0x9A), in every joystick mode.
    /// </summary>
    /// <remarks>
    /// Source: Atari, "Intelligent Keyboard (ikbd) Protocol", 26 February 1985, section 9.27. An
    /// answer is eight bytes: 0xF6, the command that sets the mode, its parameters, and zeros.
    /// </remarks>
    [TestFixture]
    public class IKBDStatusInquiryTests
    {
        private static readonly byte[] EventReporting = { 0x14 };
        private static readonly byte[] Interrogation = { 0x15 };
        private static readonly byte[] Keycode = { 0x19, 1, 2, 3, 4, 5, 6 };

        private IKBDController _keyboard = null!;
        private readonly List<byte> _answer = new List<byte>();

        [SetUp]
        public void SetUp()
        {
            _keyboard = new IKBDController("TestIKBD");
            _keyboard.Reset();
            _answer.Clear();
            _keyboard.OnSendByte += _answer.Add;
        }

        private void Send(params byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                _keyboard.ReceiveFromHost(bytes[i]);
            }
        }

        private void RunForBytes(int count)
        {
            for (int i = 0; i <= count * IKBDController.TicksPerByte; i++)
            {
                _keyboard.Tick();
            }
        }

        private static byte[] ModeCommand(int mode)
        {
            return mode == 0 ? EventReporting : mode == 1 ? Interrogation : Keycode;
        }

        private static byte[] Padded(byte[] command)
        {
            byte[] answer = new byte[8];
            answer[0] = 0xF6;
            for (int i = 0; i < command.Length; i++)
            {
                answer[i + 1] = command[i];
            }

            return answer;
        }

        /// <summary>
        /// All three inquiries give the same answer: the command that set the mode with its
        /// parameters, whichever mode it is.
        /// </summary>
        [Test]
        public void JoystickMode_IsGivenAsItsCommand([Values(0x94, 0x95, 0x99)] int inquiry, [Values(0, 1, 2)] int mode)
        {
            Send(ModeCommand(mode));
            Send((byte)inquiry);
            RunForBytes(12);
            Assert.That(_answer, Is.EqualTo(Padded(ModeCommand(mode))));
        }

        /// <summary>
        /// After a reset the joystick mode is event reporting (section 9.1 with section 5: the default
        /// mode).
        /// </summary>
        [Test]
        public void JoystickMode_AfterReset_IsEventReporting([Values(0x94, 0x95, 0x99)] int inquiry)
        {
            Send(0x15);
            _keyboard.Reset();
            Send((byte)inquiry);
            RunForBytes(12);
            Assert.That(_answer, Is.EqualTo(Padded(EventReporting)));
        }

        /// <summary>
        /// The answer without its first byte can be sent back as a command to set the mode again; the
        /// zeros at its end do nothing.
        /// </summary>
        [Test]
        public void JoystickMode_TheAnswerSentBackSetsTheModeAgain([Values(0, 1, 2)] int mode, [Values(0, 1, 2)] int modeBetween)
        {
            Send(ModeCommand(mode));
            Send(0x94);
            RunForBytes(12);
            byte[] stored = _answer.ToArray();
            Assert.That(stored.Length, Is.EqualTo(8), "length of the answer");

            Send(ModeCommand(modeBetween));
            for (int i = 1; i < stored.Length; i++)
            {
                Send(stored[i]);
            }

            _answer.Clear();
            Send(0x94);
            RunForBytes(12);
            Assert.That(_answer, Is.EqualTo(stored));
        }

        /// <summary>
        /// 0x9A gives 0x00 while the joysticks are on and 0x1A after they were switched off; each
        /// joystick mode command switches them on again (section 9.21).
        /// </summary>
        [Test]
        public void JoystickEnable([Values(0, 1, 2)] int mode)
        {
            byte[] on = { 0xF6, 0, 0, 0, 0, 0, 0, 0 };
            byte[] off = { 0xF6, 0x1A, 0, 0, 0, 0, 0, 0 };
            Send(0x9A);
            RunForBytes(12);
            Assert.That(_answer, Is.EqualTo(on), "after reset");

            _answer.Clear();
            Send(0x1A);
            Send(0x9A);
            RunForBytes(12);
            Assert.That(_answer, Is.EqualTo(off), "switched off");

            _answer.Clear();
            Send(ModeCommand(mode));
            Send(0x9A);
            RunForBytes(12);
            Assert.That(_answer, Is.EqualTo(on), "after a mode command");
        }

        /// <summary>
        /// No inquiry is answered in joystick monitoring and in fire button monitoring: no answer
        /// header comes among the samples.
        /// </summary>
        [Test]
        public void Monitoring_NoInquiryIsAnswered([Range(0x87, 0x9A)] int inquiry, [Values] bool isFireButton)
        {
            if (isFireButton)
            {
                Send(0x18);
            }
            else
            {
                Send(0x17, 0x01);
            }

            Send((byte)inquiry);
            RunForBytes(40);
            Assert.That(_answer, Is.Not.Empty, "samples come");
            Assert.That(_answer.Contains(0xF6), Is.False, "no answer among them");
        }

        /// <summary>
        /// Several inquiries one after the other give one whole answer each, in order.
        /// </summary>
        [Test]
        public void SeveralInquiries_OneAnswerEach()
        {
            Send(0x15, 0x94, 0x9A, 0x99);
            RunForBytes(30);
            List<byte> expected = new List<byte>();
            expected.AddRange(Padded(Interrogation));
            expected.AddRange(Padded(new byte[] { 0x00 }));
            expected.AddRange(Padded(Interrogation));
            Assert.That(_answer, Is.EqualTo(expected));
        }
    }
}
