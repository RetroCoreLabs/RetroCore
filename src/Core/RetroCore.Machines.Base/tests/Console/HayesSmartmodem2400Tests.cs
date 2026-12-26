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
    /// The Hayes V-series Smartmodem 2400 model against its user's guide (Hayes, 1987; Internet
    /// Archive item hayes-smartmodem-2400-v-series). Page numbers are the guide's (chapter-page).
    /// </summary>
    /// <remarks>
    /// The modem keeps time in ticks of the serial line's clock; these tests use the PC/AT line's
    /// 115 200 ticks a second and move time with <see cref="Run"/>.
    /// </remarks>
    [TestFixture]
    public class HayesSmartmodem2400Tests
    {
        private const ulong TicksPerSecond = 115_200;

        private FakePhoneLine _line = null!;
        private HayesSmartmodem2400 _modem = null!;
        private ulong _now;

        [SetUp]
        public void SetUp()
        {
            _line = new FakePhoneLine();
            _modem = new HayesSmartmodem2400(_line, TicksPerSecond);
            _now = 1;
            _modem.SetDtr(true, _now);
        }

        // ---- Command line (1-3 to 1-5) ----------------------------------------------------

        /// <summary>
        /// AT and carriage return: the line is echoed (E1, factory) and OK comes back in words
        /// (V1), framed by carriage return and line feed (5-8).
        /// </summary>
        [Test]
        public void At_EchoesAndAnswersOk()
        {
            Assert.That(Type("AT\r"), Is.EqualTo("AT\r\r\nOK\r\n"));
        }

        /// <summary>
        /// Several commands on one line, executed left to right: after E0 the next line is not
        /// echoed, and after V0 the result is the number 0 and a carriage return.
        /// </summary>
        [Test]
        public void SeveralCommandsOnOneLine_AllTakeEffect()
        {
            Type("ATE0V0\r");
            Assert.That(Type("AT\r"), Is.EqualTo("0\r"));
        }

        /// <summary>
        /// SCO Xenix 386's getty sends <c>+++ATQ0H</c> to the modem on COM1 before its login
        /// prompt. In command state the plus signs are not part of a command (the prefix starts
        /// the line, 1-3), and Q0 then H0 run on one line.
        /// </summary>
        [Test]
        public void XenixGettyString_AnswersOk()
        {
            Type("ATE0\r");
            Assert.That(Type("+++ATQ0H\r"), Is.EqualTo("\r\nOK\r\n"));
        }

        /// <summary>
        /// The trace events see both directions in order: what the computer typed, then what
        /// the modem handed back (the echo and the result code).
        /// </summary>
        [Test]
        public void TraceEvents_SeeBothDirections()
        {
            StringBuilder fromComputer = new StringBuilder();
            StringBuilder toComputer = new StringBuilder();
            _modem.OnCharacterFromComputer += b => fromComputer.Append((char)b);
            _modem.OnCharacterToComputer += b => toComputer.Append((char)b);

            string seen = Type("AT\r");

            Assert.That(fromComputer.ToString(), Is.EqualTo("AT\r"));
            Assert.That(toComputer.ToString(), Is.EqualTo(seen));
            Assert.That(toComputer.ToString(), Is.EqualTo("AT\r\r\nOK\r\n"));
        }

        /// <summary>
        /// "at" works; "At" and "aT" are not a prefix (1-2).
        /// </summary>
        [Test]
        public void Prefix_BothLettersInTheSameCase()
        {
            Type("ATE0\r");
            Assert.That(Type("at\r"), Is.EqualTo("\r\nOK\r\n"));
            Assert.That(Type("At\r"), Is.EqualTo(string.Empty));
            Assert.That(Type("aT\r"), Is.EqualTo(string.Empty));
        }

        /// <summary>
        /// A command letter the modem does not have ends the line with ERROR.
        /// </summary>
        [Test]
        public void UnknownCommand_IsError()
        {
            Type("ATE0\r");
            Assert.That(Type("ATK\r"), Is.EqualTo("\r\nERROR\r\n"));
        }

        /// <summary>
        /// Backspace removes the last character and is echoed as backspace, space, backspace
        /// (S5, A-9); the prefix cannot be removed.
        /// </summary>
        [Test]
        public void Backspace_RemovesTheLastCharacter()
        {
            Assert.That(Type("ATK\b\r"), Is.EqualTo("ATK\b \b\r\r\nOK\r\n"));
        }

        /// <summary>
        /// A/ runs the last line again, without AT or carriage return (1-5).
        /// </summary>
        [Test]
        public void ASlash_RepeatsTheLastLine()
        {
            Type("ATE0\r");
            Type("ATS0=7\r");
            Type("ATS0=0\r");
            Assert.That(Type("A/"), Is.EqualTo("\r\nOK\r\n"));
            Assert.That(_modem.Register(0), Is.EqualTo(0));
        }

        /// <summary>
        /// A line over 255 characters answers ERROR (1-4).
        /// </summary>
        [Test]
        public void LineOver255Characters_IsError()
        {
            Type("ATE0\r");
            Assert.That(Type("AT" + new string('L', 256) + "\r"), Is.EqualTo("\r\nERROR\r\n"));
        }

        // ---- S-registers (4-3, Appendix B) ------------------------------------------------

        /// <summary>
        /// Sr=n writes, Sr? reads as three digits; ATS2?S4?S7? gives 043, 010, 030 on a factory
        /// modem (4-3).
        /// </summary>
        [Test]
        public void Registers_ReadAndWrite()
        {
            Type("ATE0\r");
            Assert.That(Type("ATS2?S4?S7?\r"), Is.EqualTo("\r\n043\r\n\r\n010\r\n\r\n030\r\n\r\nOK\r\n"));
            Type("ATS0=3\r");
            Assert.That(_modem.Register(0), Is.EqualTo(3));
        }

        /// <summary>
        /// Sr sets the pointer that ? and =n use (4-3).
        /// </summary>
        [Test]
        public void RegisterPointer_ReadAndWriteThroughIt()
        {
            Type("ATE0\r");
            Type("ATS7\r");
            Assert.That(Type("AT?\r"), Is.EqualTo("\r\n030\r\n\r\nOK\r\n"));
            Type("AT=45\r");
            Assert.That(_modem.Register(7), Is.EqualTo(45));
        }

        /// <summary>
        /// Z recalls the stored profile and ignores the rest of its line (4-2); ampersand-W stores the
        /// storable registers.
        /// </summary>
        [Test]
        public void Z_RecallsTheProfile_AndIgnoresTheRestOfTheLine()
        {
            Type("ATE0\r");
            Type("ATS0=4&W\r");
            Type("ATS0=0\r");
            Assert.That(Type("ATZ S0=9\r"), Is.EqualTo("\r\nOK\r\n"));
            Assert.That(_modem.Register(0), Is.EqualTo(4), "S0 is stored with &W");
        }

        /// <summary>
        /// S2 to S5 are not stored by ampersand-W: a recall gives them their factory values (4-3).
        /// </summary>
        [Test]
        public void Z_GivesNonStoredRegistersTheirFactoryValues()
        {
            Type("ATE0\r");
            Type("ATS2=33&W\r");
            Type("ATZ\r");
            Assert.That(_modem.Register(2), Is.EqualTo(43));
        }

        // ---- Calls (chapter 2) ------------------------------------------------------------

        /// <summary>
        /// ATDT2323 places the call at once under X4 (dial tone detection, A-9); the carrier must
        /// stay S9 tenths of a second (0.6 s, A-10) before CONNECT, which names the speed of the
        /// last AT command under X1 to X4 (5-8).
        /// </summary>
        [Test]
        public void Dial_ConnectsAfterS9_WithTheComputerSpeed()
        {
            Type("ATE0\r");
            Type("ATDT2323\r");
            Run(1);
            Assert.That(_line.Dialled, Is.EqualTo("2323"));
            _line.Last!.Connect();
            Run(500);
            Assert.That(Output(), Is.EqualTo(string.Empty), "the carrier is not yet recognised after 0.5 s");
            Run(200);
            Assert.That(Output(), Is.EqualTo("\r\nCONNECT 2400\r\n"));
            Assert.That(_modem.Online, Is.True);
        }

        /// <summary>
        /// Under X0 CONNECT has no speed, and the modem dials blind after S6 seconds (2, A-9).
        /// </summary>
        [Test]
        public void Dial_X0_BlindDialAfterS6_PlainConnect()
        {
            Type("ATE0X0\r");
            Type("ATD2323\r");
            Run(1900);
            Assert.That(_line.Dialled, Is.Null, "the blind dial waits 2 seconds");
            Run(200);
            Assert.That(_line.Dialled, Is.EqualTo("2323"));
            _line.Last!.Connect();
            Run(700);
            Assert.That(Output(), Is.EqualTo("\r\nCONNECT\r\n"));
        }

        /// <summary>
        /// No carrier within S7 seconds: NO CARRIER and command state (A-10).
        /// </summary>
        [Test]
        public void Dial_NoCarrierWithinS7_IsNoCarrier()
        {
            Type("ATE0S7=2\r");
            Type("ATD2323\r");
            Run(2100);
            Assert.That(Output(), Is.EqualTo("\r\nNO CARRIER\r\n"));
            Assert.That(_modem.InCommandState, Is.True);
            Assert.That(_line.Last!.HungUp, Is.True);
        }

        /// <summary>
        /// Data flows both ways once on line.
        /// </summary>
        [Test]
        public void Online_DataFlowsBothWays()
        {
            Connected();
            Type("hello");
            Assert.That(Encoding.ASCII.GetString(_line.Last!.Sent.ToArray()), Is.EqualTo("hello"));
            _line.Last.Incoming.Enqueue((byte)'X');
            Assert.That(Output(), Is.EqualTo("X"));
        }

        /// <summary>
        /// The escape: one second of silence, +++, one second of silence, then OK in command
        /// state with the call kept (1-8). The plus signs are sent to the far end too.
        /// </summary>
        [Test]
        public void Escape_WithGuardTimes_GoesToCommandState()
        {
            Connected();
            Run(1100);
            Type("+++");
            Run(900);
            Assert.That(_modem.Online, Is.True, "the guard time after the third + has not passed");
            Run(200);
            Assert.That(Output(), Is.EqualTo("\r\nOK\r\n"));
            Assert.That(_modem.InCommandState, Is.True);
            Assert.That(_line.Last!.HungUp, Is.False);
            Assert.That(Type("ATO\r"), Is.EqualTo("\r\nCONNECT 2400\r\n"), "E0 from the set-up: no echo");
        }

        /// <summary>
        /// +++ right after other data is data, not the escape.
        /// </summary>
        [Test]
        public void Escape_WithoutTheGuardTimeBefore_IsData()
        {
            Connected();
            Type("x+++");
            Run(1500);
            Assert.That(_modem.Online, Is.True);
        }

        /// <summary>
        /// Data within the guard time after the third + cancels the escape.
        /// </summary>
        [Test]
        public void Escape_DataAfterTheThirdPlus_CancelsIt()
        {
            Connected();
            Run(1100);
            Type("+++");
            Run(500);
            Type("y");
            Run(1500);
            Assert.That(_modem.Online, Is.True);
        }

        /// <summary>
        /// ATH hangs up (2-10).
        /// </summary>
        [Test]
        public void H_HangsUp()
        {
            Connected();
            Run(1100);
            Type("+++");
            Run(1100);
            Output();
            Assert.That(Type("ATH\r"), Is.EqualTo("\r\nOK\r\n"), "E0 from the set-up: no echo");
            Assert.That(_line.Last!.HungUp, Is.True);
        }

        /// <summary>
        /// The far end hangs up: after S10 tenths of a second (1.4 s) NO CARRIER (A-10).
        /// </summary>
        [Test]
        public void LostCarrier_NoCarrierAfterS10()
        {
            Connected();
            _line.Last!.End();
            Run(1300);
            Assert.That(Output(), Is.EqualTo(string.Empty));
            Run(200);
            Assert.That(Output(), Is.EqualTo("\r\nNO CARRIER\r\n"));
            Assert.That(_modem.InCommandState, Is.True);
        }

        // ---- RS-232 lines (5-12 to 5-15) --------------------------------------------------

        /// <summary>
        /// ampersand-C0 (factory): DCD always on; ampersand-C1: DCD only while the far end's carrier is up.
        /// </summary>
        [Test]
        public void Dcd_FollowsAmpersandC()
        {
            Assert.That(_modem.Dcd, Is.True, "&C0");
            Type("AT&C1\r");
            Assert.That(_modem.Dcd, Is.False, "&C1, no call");
            Connected();
            Assert.That(_modem.Dcd, Is.True, "&C1, on line");
        }

        /// <summary>
        /// ampersand-S0 (factory): DSR always on; ampersand-S1: on during a call.
        /// </summary>
        [Test]
        public void Dsr_FollowsAmpersandS()
        {
            Assert.That(_modem.Dsr, Is.True);
            Type("AT&S1\r");
            Assert.That(_modem.Dsr, Is.False);
        }

        /// <summary>
        /// ampersand-R0 (factory): CTS follows RTS; ampersand-R1: CTS always on.
        /// </summary>
        [Test]
        public void Cts_FollowsAmpersandR()
        {
            _modem.SetRts(false);
            Assert.That(_modem.Cts, Is.False);
            _modem.SetRts(true);
            Assert.That(_modem.Cts, Is.True);
            _modem.SetRts(false);
            Type("AT&R1\r");
            Assert.That(_modem.Cts, Is.True);
        }

        /// <summary>
        /// ampersand-D2: DTR going off for longer than S25 (0.05 s) hangs up (5-13).
        /// </summary>
        [Test]
        public void DtrDrop_AmpersandD2_HangsUp()
        {
            Type("AT&D2\r");
            Connected();
            _modem.SetDtr(false, _now);
            Run(100);
            Assert.That(_line.Last!.HungUp, Is.True);
            Assert.That(_modem.InCommandState, Is.True);
        }

        /// <summary>
        /// A DTR drop shorter than S25 is ignored on line (5-13).
        /// </summary>
        [Test]
        public void DtrBlip_ShorterThanS25_IsIgnored()
        {
            Type("AT&D2\r");
            Connected();
            _modem.SetDtr(false, _now);
            Run(20);
            _modem.SetDtr(true, _now);
            Run(200);
            Assert.That(_modem.Online, Is.True);
        }

        /// <summary>
        /// ampersand-D0 (factory): the modem ignores DTR.
        /// </summary>
        [Test]
        public void DtrDrop_AmpersandD0_IsIgnored()
        {
            Connected();
            _modem.SetDtr(false, _now);
            Run(200);
            Assert.That(_modem.Online, Is.True);
        }

        // ---- Answering (2-7) --------------------------------------------------------------

        /// <summary>
        /// An incoming call rings: RING each ring, RI on while it rings, S1 counts; with S0=2 the
        /// modem answers on the second ring and connects after S9.
        /// </summary>
        [Test]
        public void IncomingCall_RingsAndAutoAnswersOnS0()
        {
            Type("ATE0S0=2\r");
            FakeCall call = _line.Ring();
            Run(10);
            Assert.That(Output(), Is.EqualTo("\r\nRING\r\n"));
            Assert.That(_modem.Ri, Is.True);
            Assert.That(_modem.Register(1), Is.EqualTo(1));
            Run(2100);
            Assert.That(_modem.Ri, Is.False, "the ring is 2 s on");
            Run(4000);
            Assert.That(Output(), Is.EqualTo("\r\nRING\r\n"));
            Assert.That(call.Answered, Is.True);
            call.Connect();
            Run(700);
            Assert.That(Output(), Is.EqualTo("\r\nCONNECT 2400\r\n"));
            Assert.That(_modem.Online, Is.True);
        }

        /// <summary>
        /// With S0=0 (factory) the modem rings but does not answer; ATA answers (2-7).
        /// </summary>
        [Test]
        public void IncomingCall_AnsweredByA()
        {
            Type("ATE0\r");
            FakeCall call = _line.Ring();
            Run(2500);
            Output();
            Assert.That(call.Answered, Is.False);
            Type("ATA\r");
            Run(1);
            Assert.That(call.Answered, Is.True);
        }

        /// <summary>
        /// Commands are not taken while the phone rings (1-5).
        /// </summary>
        [Test]
        public void CommandsWhileRinging_AreNotTaken()
        {
            Type("ATE0\r");
            _line.Ring();
            Run(10);
            Output();
            Assert.That(Type("ATS0=5\r"), Is.EqualTo(string.Empty));
            Assert.That(_modem.Register(0), Is.EqualTo(0));
        }

        // ---- Not modelled -----------------------------------------------------------------

        /// <summary>
        /// A test loop is a real command the model does not have: it stops the machine instead of
        /// answering OK.
        /// </summary>
        [Test]
        public void TestLoop_IsNotModelled()
        {
            Assert.Throws<ModemNotModelledException>(() => Type("AT&T1\r"));
        }

        /// <summary>
        /// An asynchronous call with the computer above the 2400 bit/s line is not modelled.
        /// </summary>
        [Test]
        public void ConnectWithTheComputerAt9600_IsNotModelled()
        {
            Type("ATE0\r", 9600);
            Type("ATD2323\r", 9600);
            Run(1);
            _line.Last!.Connect();
            Assert.Throws<ModemNotModelledException>(() => Run(700));
        }

        // ---- Helpers ----------------------------------------------------------------------

        // Puts the modem on line with a call to 2323, the output read away.
        private void Connected()
        {
            Type("ATE0\r");
            Type("ATD2323\r");
            Run(1);
            _line.Last!.Connect();
            Run(700);
            Output();
            Assert.That(_modem.Online, Is.True);
        }

        // Types text at the computer's speed (one character each 1/240 s at 2400 bit/s) and
        // returns what the modem sent back meanwhile.
        private string Type(string text, int bitsPerSecond = 2400)
        {
            ulong charTicks = TicksPerSecond * 10 / (ulong)bitsPerSecond;
            for (int i = 0; i < text.Length; i++)
            {
                _now += charTicks;
                _modem.ReceiveFromComputer((byte)text[i], bitsPerSecond, _now);
                _modem.Update(_now);
            }
            return Output();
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

        private sealed class FakePhoneLine : IModemPhoneLine
        {
            public string? Dialled;
            public FakeCall? Last;
            public bool OffHook;
            private FakeCall? _ringing;

            public IModemCall? RingingCall => _ringing != null && _ringing.State == ModemCallState.Ringing ? _ringing : null;

            public IModemCall Dial(string number)
            {
                Dialled = number;
                Last = new FakeCall();
                return Last;
            }

            public void SetOffHook(bool offHook)
            {
                OffHook = offHook;
            }

            public FakeCall Ring()
            {
                _ringing = new FakeCall();
                Last = _ringing;
                return _ringing;
            }
        }

        private sealed class FakeCall : IModemCall
        {
            public readonly List<byte> Sent = new List<byte>();
            public readonly Queue<byte> Incoming = new Queue<byte>();
            public bool Answered;
            public bool HungUp;

            public ModemCallState State { get; private set; } = ModemCallState.Ringing;

            public void Answer()
            {
                Answered = true;
            }

            public void Connect()
            {
                State = ModemCallState.Connected;
            }

            public void End()
            {
                State = ModemCallState.Ended;
            }

            public bool TrySend(byte value)
            {
                Sent.Add(value);
                return true;
            }

            public bool TryReceive(out byte value)
            {
                if (Incoming.Count == 0)
                {
                    value = 0;
                    return false;
                }
                value = Incoming.Dequeue();
                return true;
            }

            public void HangUp()
            {
                HungUp = true;
                State = ModemCallState.Ended;
            }
        }
    }
}
