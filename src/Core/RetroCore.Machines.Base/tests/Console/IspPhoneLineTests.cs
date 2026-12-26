//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;
using RetroCore.Machines.Base.Console;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests.Console
{
    /// <summary>
    /// The telephone line to the emulated ISP, driven through the real Hayes Smartmodem 2400
    /// model: any number reaches the ISP, its bytes flow both ways, and a hang-up reaches it.
    /// </summary>
    [TestFixture]
    public class IspPhoneLineTests
    {
        private const ulong TicksPerSecond = 115_200;

        private FakeIsp _isp = null!;
        private HayesSmartmodem2400 _modem = null!;
        private ulong _now;

        [SetUp]
        public void SetUp()
        {
            _isp = new FakeIsp();
            _modem = new HayesSmartmodem2400(new IspPhoneLine(_isp), TicksPerSecond);
            _now = 1;
            _modem.SetDtr(true, _now);
        }

        [TestCase("5551234")]
        [TestCase("0")]
        [TestCase("1-800-555-0199")]
        public void AnyNumber_ConnectsToTheIsp(string number)
        {
            Type("ATE0\r");
            Output();
            Type("ATDT" + number + "\r");
            Run(1000);
            Assert.That(Output(), Is.EqualTo("\r\nCONNECT 2400\r\n"));
            Assert.That(_modem.Online, Is.True);
            Assert.That(_isp.Answered, Is.EqualTo(new[] { number.Replace("-", string.Empty) }), "the ISP answered the number, without the hyphens the modem leaves out");
        }

        [Test]
        public void Online_BytesFlowBothWays()
        {
            Type("ATE0\r");
            Type("ATDT5551234\r");
            Run(1000);
            Output();
            _isp.Session!.ToCaller.Enqueue((byte)'l');
            _isp.Session.ToCaller.Enqueue((byte)'o');
            _isp.Session.ToCaller.Enqueue((byte)'g');
            Run(100);
            Assert.That(Output(), Is.EqualTo("log"), "the ISP's text reaches the computer");
            Type("root\r");
            Run(100);
            Assert.That(Encoding.ASCII.GetString(_isp.Session.FromCaller.ToArray()), Is.EqualTo("root\r"), "the computer's text reaches the ISP");
        }

        [Test]
        public void Hangup_ReachesTheIsp_AndTheIspEndingTheCall_IsNoCarrier()
        {
            Type("ATE0&D2\r");
            Type("ATDT1\r");
            Run(1000);
            Output();
            _modem.SetDtr(false, _now);
            Run(100);
            Assert.That(_isp.Session!.HungUp, Is.True, "dropping DTR hangs up under &D2");

            _modem.SetDtr(true, _now);
            Type("ATDT2\r");
            Run(1000);
            Output();
            _isp.Session!.EndCall = true;
            // The carrier must be gone S10 tenths of a second (1.4 s, factory) before the modem
            // gives up the call.
            Run(2000);
            Assert.That(Output(), Does.Contain("NO CARRIER"), "the ISP dropped its carrier");
        }

        private void Type(string text)
        {
            ulong charTicks = TicksPerSecond * 10 / 2400;
            for (int i = 0; i < text.Length; i++)
            {
                _now += charTicks;
                _modem.ReceiveFromComputer((byte)text[i], 2400, _now);
                _modem.Update(_now);
            }
        }

        private void Run(int milliseconds)
        {
            ulong end = _now + (ulong)milliseconds * TicksPerSecond / 1000;
            while (_now < end)
            {
                _now += 115;
                _modem.Update(_now);
            }
        }

        private string Output()
        {
            StringBuilder sb = new StringBuilder();
            while (_modem.TryTakeByteForComputer(out byte b))
            {
                sb.Append((char)b);
            }
            return sb.ToString();
        }

        private sealed class FakeIsp : IDialUpService
        {
            public readonly List<string> Answered = new List<string>();
            public FakeSession? Session;

            public void Poll()
            {
            }

            public IDialUpSession Answer(string number)
            {
                Answered.Add(number);
                Session = new FakeSession();
                return Session;
            }
        }

        private sealed class FakeSession : IDialUpSession
        {
            public readonly List<byte> FromCaller = new List<byte>();
            public readonly Queue<byte> ToCaller = new Queue<byte>();
            public bool HungUp;
            public bool EndCall;

            public bool Ended => EndCall;

            public bool TryTakeFromCaller(byte value)
            {
                FromCaller.Add(value);
                return true;
            }

            public bool TryGiveToCaller(out byte value)
            {
                if (ToCaller.Count == 0)
                {
                    value = 0;
                    return false;
                }
                value = ToCaller.Dequeue();
                return true;
            }

            public void CallerHungUp()
            {
                HungUp = true;
            }
        }
    }
}
