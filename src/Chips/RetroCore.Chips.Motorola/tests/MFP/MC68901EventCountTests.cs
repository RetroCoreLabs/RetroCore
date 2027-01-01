//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.Motorola.MFP.MC68901;

namespace RetroCore.Chips.Motorola.Tests.MFP
{
    /// <summary>
    /// Timers A and B of the MC68901 in event count mode: every active edge of the timer's input
    /// counts one down, the data register shows the count, and the count through 1 gives an output
    /// change, an interrupt and a reload.
    /// </summary>
    /// <remarks>
    /// Source: Motorola MC68HC901 User's Manual, sections 6.1.1 (the count of 256 for a data register
    /// of 0), 6.1.3 (event count mode) and 6.2.1 (data registers).
    /// </remarks>
    [TestFixture]
    public class MC68901EventCountTests
    {
        private const uint BaseAddress = 0xFFFA00;
        private const uint Aer = BaseAddress + 0x03;
        private const uint Iera = BaseAddress + 0x07;
        private const uint Ierb = BaseAddress + 0x09;
        private const uint Ipra = BaseAddress + 0x0B;
        private const uint Iprb = BaseAddress + 0x0D;
        private const uint Imra = BaseAddress + 0x13;
        private const uint Imrb = BaseAddress + 0x15;
        private const uint Tacr = BaseAddress + 0x19;
        private const uint Tbcr = BaseAddress + 0x1B;
        private const uint Tadr = BaseAddress + 0x1F;
        private const uint Tbdr = BaseAddress + 0x21;
        private const byte EventCount = 0x08;
        private const byte Stopped = 0x00;

        private MC68901MFP _mfp = null!;
        private int _outputChanges;
        private bool _output;
        private MfpTimerName _outputOf;

        [SetUp]
        public void SetUp()
        {
            _mfp = new MC68901MFP(BaseAddress, 0x40, "TestMFP");
            _outputChanges = 0;
            _mfp.OnTimerOutput += (MfpTimerName timer, bool level) =>
            {
                _outputOf = timer;
                _output = level;
                _outputChanges++;
            };
        }

        private static uint Data(bool isTimerB)
        {
            return isTimerB ? Tbdr : Tadr;
        }

        private static uint Control(bool isTimerB)
        {
            return isTimerB ? Tbcr : Tacr;
        }

        /// <summary>
        /// Pending bit of the timer in IPRA: bit 0 for B (channel 8), bit 5 for A (channel 13).
        /// </summary>
        private static byte Bit(bool isTimerB)
        {
            return isTimerB ? (byte)0x01 : (byte)0x20;
        }

        private void Input(bool isTimerB, bool level)
        {
            if (isTimerB)
            {
                _mfp.TimerInputB(level);
            }
            else
            {
                _mfp.TimerInputA(level);
            }
        }

        /// <summary>
        /// Sets the timer up, stopped first, then event count mode, with its input at rest.
        /// </summary>
        private void Start(bool isTimerB, bool isRising, byte count)
        {
            // AER bit 3 is the edge of timer B's input, bit 4 of timer A's (section 6.1.3).
            _mfp.WriteByte(Aer, (byte)(isRising ? (isTimerB ? 0x08 : 0x10) : 0x00));
            _mfp.WriteByte(Control(isTimerB), Stopped);
            _mfp.WriteByte(Data(isTimerB), count);
            Input(isTimerB, !isRising);
            _mfp.WriteByte(Control(isTimerB), EventCount);
            _mfp.WriteByte(Iera, Bit(isTimerB));
            _mfp.WriteByte(Imra, Bit(isTimerB));
        }

        private void ActiveEdge(bool isTimerB, bool isRising)
        {
            Input(isTimerB, isRising);
            Input(isTimerB, !isRising);
        }

        /// <summary>
        /// The data register shows the count after each edge, down to 1, then the start value again;
        /// at that moment, and only then, the output changes and the interrupt is pending. Three times
        /// round, for both timers, both edges and several start values.
        /// </summary>
        [Test]
        public void DataRegister_ShowsTheCount(
            [Values] bool isTimerB, [Values] bool isRising, [Values(1, 2, 3, 16, 199, 255)] int start)
        {
            Start(isTimerB, isRising, (byte)start);
            Assert.That(_mfp.ReadByte(Data(isTimerB)), Is.EqualTo((byte)start), "before the first edge");
            _outputChanges = 0;
            bool lastOutput = _output;

            for (int round = 0; round < 3; round++)
            {
                for (int count = start - 1; count >= 1; count--)
                {
                    ActiveEdge(isTimerB, isRising);
                    Assert.That(_mfp.ReadByte(Data(isTimerB)), Is.EqualTo((byte)count), "round " + round);
                    Assert.That(_mfp.PeekByte(Data(isTimerB)), Is.EqualTo((byte)count), "a debugger's look, round " + round);
                    Assert.That(_mfp.ReadByte(Ipra), Is.EqualTo((byte)0), "no interrupt at " + count);
                    Assert.That(_outputChanges, Is.EqualTo(round), "no output change at " + count);
                }

                ActiveEdge(isTimerB, isRising);
                Assert.That(_mfp.ReadByte(Data(isTimerB)), Is.EqualTo((byte)start), "loaded again, round " + round);
                Assert.That(_mfp.ReadByte(Ipra), Is.EqualTo(Bit(isTimerB)), "interrupt, round " + round);
                Assert.That(_outputChanges, Is.EqualTo(round + 1), "one output change, round " + round);
                Assert.That(_outputOf, Is.EqualTo(isTimerB ? MfpTimerName.B : MfpTimerName.A), "of this timer");
                if (round > 0)
                {
                    Assert.That(_output, Is.Not.EqualTo(lastOutput), "the output toggles");
                }

                lastOutput = _output;
                _mfp.WriteByte(Ipra, 0x00);
            }
        }

        /// <summary>
        /// A data register of 0 counts 256 edges (section 6.1.1 gives the number for the counter).
        /// </summary>
        [Test]
        public void DataRegisterZero_Is256Edges([Values] bool isTimerB)
        {
            Start(isTimerB, true, 0);
            for (int edge = 1; edge < 256; edge++)
            {
                ActiveEdge(isTimerB, true);
                Assert.That(_mfp.ReadByte(Data(isTimerB)), Is.EqualTo((byte)(256 - edge)), "after edge " + edge);
                Assert.That(_mfp.ReadByte(Ipra), Is.EqualTo((byte)0), "no interrupt after edge " + edge);
            }

            ActiveEdge(isTimerB, true);
            Assert.That(_mfp.ReadByte(Data(isTimerB)), Is.EqualTo((byte)0), "after edge 256");
            Assert.That(_mfp.ReadByte(Ipra), Is.EqualTo(Bit(isTimerB)), "interrupt after edge 256");
        }

        /// <summary>
        /// Only the active edge counts, and only a change of the input is an edge: the count moves when
        /// the input reaches the active level, not when it leaves it or stays.
        /// </summary>
        [Test]
        public void OnlyTheActiveEdgeCounts([Values] bool isTimerB, [Values] bool isRising)
        {
            Start(isTimerB, isRising, 100);
            Input(isTimerB, !isRising);
            Assert.That(_mfp.ReadByte(Data(isTimerB)), Is.EqualTo((byte)100), "at rest");
            Input(isTimerB, isRising);
            Assert.That(_mfp.ReadByte(Data(isTimerB)), Is.EqualTo((byte)99), "the active edge");
            Input(isTimerB, isRising);
            Assert.That(_mfp.ReadByte(Data(isTimerB)), Is.EqualTo((byte)99), "the level stays");
            Input(isTimerB, !isRising);
            Assert.That(_mfp.ReadByte(Data(isTimerB)), Is.EqualTo((byte)99), "the other edge");
        }

        /// <summary>
        /// The edge bits of the other seven pins do not matter to the timer, and the other timer's
        /// input does not count here.
        /// </summary>
        [Test]
        public void OtherEdgeBitsAndTheOtherInput_DoNotMatter([Values] bool isTimerB, [Range(0, 7)] int otherPin)
        {
            int own = isTimerB ? 3 : 4;
            if (otherPin == own)
            {
                otherPin = 7 - own; // the bit of the other timer's input once more
            }

            Start(isTimerB, true, 50);
            _mfp.WriteByte(Aer, (byte)((1 << own) | (1 << otherPin)));
            byte before = _mfp.ReadByte(Data(isTimerB));

            Input(!isTimerB, true);
            Input(!isTimerB, false);
            Input(!isTimerB, true);
            Assert.That(_mfp.ReadByte(Data(isTimerB)), Is.EqualTo(before), "the other timer's input");

            ActiveEdge(isTimerB, true);
            Assert.That(_mfp.ReadByte(Data(isTimerB)), Is.EqualTo((byte)(before - 1)), "its own input");
        }

        /// <summary>
        /// The clock does not count in this mode ("the prescaler is disabled"), and a stopped timer does
        /// not count edges.
        /// </summary>
        [Test]
        public void ClockDoesNotCount_AndAStoppedTimerDoesNotCountEdges([Values] bool isTimerB)
        {
            Start(isTimerB, true, 40);
            for (int i = 0; i < 5000; i++)
            {
                _mfp.Tick();
            }

            Assert.That(_mfp.ReadByte(Data(isTimerB)), Is.EqualTo((byte)40), "after 5000 clocks");

            ActiveEdge(isTimerB, true);
            _mfp.WriteByte(Control(isTimerB), Stopped);
            ActiveEdge(isTimerB, true);
            ActiveEdge(isTimerB, true);
            Assert.That(_mfp.ReadByte(Data(isTimerB)), Is.EqualTo((byte)39), "stopped after one edge");
        }

        /// <summary>
        /// A write to the data register of a stopped timer goes to the counter at once, and reads back
        /// (section 6.2.1). All 256 values.
        /// </summary>
        [Test]
        public void StoppedTimer_DataRegisterReadsBack([Values] bool isTimerB)
        {
            for (int value = 0; value < 256; value++)
            {
                _mfp.WriteByte(Data(isTimerB), (byte)value);
                Assert.That(_mfp.ReadByte(Data(isTimerB)), Is.EqualTo((byte)value));
            }
        }

        /// <summary>
        /// The count runs on when the interrupt channel is off: no pending bit, but output and reload
        /// as usual (section 6.1.3: "may optionally produce an interrupt").
        /// </summary>
        [Test]
        public void ChannelOff_CountsWithoutInterrupt([Values] bool isTimerB)
        {
            Start(isTimerB, true, 3);
            _mfp.WriteByte(Iera, 0x00);
            _outputChanges = 0;
            for (int i = 0; i < 6; i++)
            {
                ActiveEdge(isTimerB, true);
            }

            Assert.That(_mfp.ReadByte(Ipra), Is.EqualTo((byte)0), "pending");
            Assert.That(_outputChanges, Is.EqualTo(2), "output changes");
            Assert.That(_mfp.ReadByte(Data(isTimerB)), Is.EqualTo((byte)3), "count");
        }

        /// <summary>
        /// Pins 3 and 4 of the general purpose port can still be used as interrupt inputs while the
        /// timers count events (section 6.1.3): an edge there sets the pin's own pending bit and counts
        /// nothing.
        /// </summary>
        [Test]
        public void Pins3And4_StillInterrupt([Values] bool isTimerB)
        {
            int pin = isTimerB ? 3 : 4;
            byte channelBit = isTimerB ? (byte)0x08 : (byte)0x40;
            Start(isTimerB, true, 20);
            _mfp.SetPortLineInput(pin, false);
            _mfp.WriteByte(Ierb, channelBit);
            _mfp.WriteByte(Imrb, channelBit);
            _mfp.WriteByte(Iprb, 0x00);

            _mfp.SetPortLineInput(pin, true);

            Assert.That(_mfp.ReadByte(Iprb), Is.EqualTo(channelBit), "the pin's pending bit");
            Assert.That(_mfp.ReadByte(Data(isTimerB)), Is.EqualTo((byte)20), "the count");
        }
    }
}
