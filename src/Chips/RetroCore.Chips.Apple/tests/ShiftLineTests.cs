//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Apple.ADB;
using RetroCore.Chips.Apple.Keyboard;

namespace RetroCore.Chips.Apple.Tests
{
    /// <summary>
    /// The two wires between a Macintosh and its keyboard or ADB transceiver: every bit is clocked.
    /// </summary>
    [TestFixture]
    public class ShiftLineTests
    {
        private const double OneMegahertz = 1_000_000.0;
        private const byte ModelCommand = 0x16;

        private static readonly ShiftLineTimes Send = new ShiftLineTimes(160.0, 170.0, 40.0, 0.0);
        private static readonly ShiftLineTimes Take = new ShiftLineTimes(180.0, 220.0, 0.0, 80.0);

        /// <summary>
        /// A byte sent: the highest bit first, each one on the wire when the clock rises, eight bits of
        /// 330 microseconds (Inside Macintosh, Volume III, page III-30).
        /// </summary>
        [TestCase((byte)0x00)]
        [TestCase((byte)0xFF)]
        [TestCase((byte)0xA6)]
        [TestCase((byte)0x01)]
        public void Send_TheBitsStandWhenTheClockRises(byte data)
        {
            ShiftLineBytes line = new ShiftLineBytes(OneMegahertz, Send, Take);
            bool wire = true;
            int got = 0;
            int rises = 0;
            bool isSent = false;
            line.OnData += level => wire = level;
            line.OnClock += level =>
            {
                if (level)
                {
                    got = (got << 1) | (wire ? 1 : 0);
                    rises++;
                }
            };
            line.OnSent += () => isSent = true;
            line.Send(data);
            int clocks = RunToRest(line);
            Assert.That(rises, Is.EqualTo(8));
            Assert.That(got, Is.EqualTo(data));
            Assert.That(clocks, Is.EqualTo(8 * 330));
            Assert.That(isSent, Is.True);
            Assert.That(wire, Is.True, "at rest the wire is let go");
        }

        /// <summary>
        /// A byte taken: the far end puts the next bit on the wire when the clock falls, as the VIA does;
        /// eight bits of 400 microseconds (Inside Macintosh, Volume III, page III-31).
        /// </summary>
        [TestCase((byte)0x00)]
        [TestCase((byte)0xFF)]
        [TestCase((byte)0xA6)]
        [TestCase((byte)0x01)]
        public void Receive_TakesWhatTheClockBringsOut(byte data)
        {
            ShiftLineBytes line = new ShiftLineBytes(OneMegahertz, Send, Take);
            int next = data;
            int got = -1;
            line.OnClock += level =>
            {
                if (!level)
                {
                    line.SetHostData((next & 0x80) != 0);
                    next <<= 1;
                }
            };
            line.OnReceived += value => got = value;
            line.Receive();
            Assert.That(RunToRest(line), Is.EqualTo(8 * 400));
            Assert.That(got, Is.EqualTo(data));
        }

        /// <summary>
        /// Asleep between the edges, every edge comes in the same clock as when clocked always.
        /// </summary>
        [Test]
        public void Asleep_TheEdgesComeInTheSameClocks()
        {
            ShiftLineBytes awake = new ShiftLineBytes(OneMegahertz, Send, Take);
            ShiftLineBytes asleep = new ShiftLineBytes(OneMegahertz, Send, Take);
            long now = 0;
            long awakeEdges = 0;
            long asleepEdges = 0;
            awake.OnClock += level => awakeEdges = (awakeEdges * 31) + now;
            asleep.OnClock += level => asleepEdges = (asleepEdges * 31) + now;
            awake.Send(0x35);
            asleep.Send(0x35);
            for (now = 1; !awake.IsAtRest; now++)
            {
                awake.Clock(new SchedulerTick(0, now, 1));
            }

            now = 0;
            while (!asleep.IsAtRest)
            {
                long step = asleep.ClocksUntilWork() + 1;
                now += step;
                asleep.Clock(new SchedulerTick(0, now, step));
            }

            Assert.That(asleepEdges, Is.EqualTo(awakeEdges));
            Assert.That(asleep.ClocksUntilWork(), Is.EqualTo(IWakeableDevice.NoWorkUntilWoken));
        }

        /// <summary>
        /// The keyboard clocks a command out of the Macintosh when the wire goes low, and answers only
        /// after the Macintosh has let the wire go high again.
        /// </summary>
        [Test]
        public void Keyboard_AnswersWhenTheWireIsLetGo()
        {
            MacKeyboard keyboard = new MacKeyboard();
            MacKeyboardCable cable = new MacKeyboardCable(keyboard, OneMegahertz);
            int command = ModelCommand;
            int falls = 0;
            bool isCommand = true;
            cable.Line.OnClock += level =>
            {
                falls += level ? 0 : 1;
                if (!level && isCommand)
                {
                    cable.SetHostData((command & 0x80) != 0);
                    command <<= 1;
                }
            };
            Run(cable.Line, 5000);
            Assert.That(falls, Is.Zero, "nobody has asked");
            cable.SetHostData(false);
            Run(cable.Line, 5000);
            Assert.That(falls, Is.EqualTo(8));
            isCommand = false;

            for (int i = 0; i < 100_000 && keyboard.HasPendingCommand; i++)
            {
                keyboard.Tick();
            }

            Run(cable.Line, 5000);
            Assert.That(falls, Is.EqualTo(8), "the wire is still low: the Macintosh is not ready");
            cable.SetHostData(true);
            Run(cable.Line, 5000);
            Assert.That(falls, Is.EqualTo(16));
        }

        /// <summary>
        /// The ROM of the Macintosh 128K lets the wire go about 240 microseconds after the clock has
        /// fallen for the last bit. The keyboard must have read the bit by then, or the command is wrong
        /// and gets no answer.
        /// </summary>
        [Test]
        public void Keyboard_HasTheLastBitBeforeTheRomLetsGo()
        {
            MacKeyboard keyboard = new MacKeyboard();
            MacKeyboardCable cable = new MacKeyboardCable(keyboard, OneMegahertz);
            int command = ModelCommand;
            int falls = 0;
            int answer = -1;
            keyboard.OnByteSent += data => answer = data;
            cable.Line.OnClock += level =>
            {
                if (!level)
                {
                    falls++;
                    cable.SetHostData((command & 0x80) != 0);
                    command <<= 1;
                }
            };
            cable.SetHostData(false);
            for (int i = 0; i < 5000 && falls < 8; i++)
            {
                Run(cable.Line, 1);
            }

            Run(cable.Line, 230);
            cable.SetHostData(true);
            Run(cable.Line, 1000);
            for (int i = 0; i < 100_000 && keyboard.HasPendingCommand; i++)
            {
                keyboard.Tick();
            }

            Assert.That(answer, Is.GreaterThanOrEqualTo(0));
        }

        /// <summary>
        /// A wire that is only low for a moment asks for nothing.
        /// </summary>
        [Test]
        public void Keyboard_AShortLowPulseIsNoCommand()
        {
            MacKeyboardCable cable = new MacKeyboardCable(new MacKeyboard(), OneMegahertz);
            int falls = 0;
            cable.Line.OnClock += level => falls += level ? 0 : 1;
            cable.SetHostData(false);
            Run(cable.Line, 50);
            cable.SetHostData(true);
            Run(cable.Line, 5000);
            Assert.That(falls, Is.Zero);
        }

        /// <summary>
        /// The state lines are the sign to clock a byte out of the Macintosh, but only when its shift
        /// register sends.
        /// </summary>
        [TestCase(true, 8)]
        [TestCase(false, 0)]
        public void Adb_NewStateClocksAByteOut(bool hostSends, int pulses)
        {
            AdbModemCable cable = new AdbModemCable(() => hostSends, OneMegahertz);
            cable.Connect(new AppleADBModem(new ADBBus()));
            int falls = 0;
            cable.Line.OnClock += level => falls += level ? 0 : 1;
            cable.SetHostState(3);
            Run(cable.Line, 1000);
            falls = 0;
            cable.SetHostState(1);
            Run(cable.Line, 1000);
            Assert.That(falls, Is.EqualTo(pulses));
            cable.SetHostState(1);
            Run(cable.Line, 1000);
            Assert.That(falls, Is.EqualTo(pulses), "the same state again is no sign");
        }

        private static int RunToRest(ShiftLineBytes line)
        {
            int clocks = 0;
            while (!line.IsAtRest && clocks < 100_000)
            {
                line.Clock(new SchedulerTick(0, 0, 1));
                clocks++;
            }

            return clocks;
        }

        private static void Run(ShiftLineBytes line, int clocks)
        {
            for (int i = 0; i < clocks; i++)
            {
                line.Clock(new SchedulerTick(0, 0, 1));
            }
        }
    }
}
