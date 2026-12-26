//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using NUnit.Framework;

namespace RetroCore.Chips.Creative.Tests
{
    /// <summary>
    /// The card through the shared host port interfaces every machine uses: its MIDI port
    /// (<see cref="IMidiPort"/>) and its microphone input (<see cref="IAudioInputPort"/>), with a
    /// fake recording source in place of a host device.
    /// </summary>
    [TestFixture]
    public class SoundBlaster20HostPortTests
    {
        private const uint Base = 0x220;

        // MOV P1,#90h (the DAC at +0.125) / loop: MOV A,P2 / MOVX @R0,A / SJMP loop: the program
        // keeps sending P2, with the microphone comparator on bit 5, to the PC.
        private static readonly byte[] ComparatorLoop = { 0x75, 0x90, 0x90, 0xE5, 0xA0, 0xF2, 0x80, 0xFB };

        /// <summary>
        /// A recorded sample reaches the microphone comparator one sample period after the source
        /// is plugged in, not before: a 1000 Hz source's first sample (0.5, above the DAC's
        /// +0.125) turns P2.5 low after 1000 machine cycles.
        /// </summary>
        [Test]
        public void RecordedSample_ReachesTheComparator_AfterOneSamplePeriod()
        {
            (SoundBlaster20 card, TestSlot slot) = SoundBlaster20BoardTests.Fit(ComparatorLoop);
            IAudioInputPort input = card;
            FakeSource source = new FakeSource(1000, 0.5f);
            input.AudioInput = source;

            SoundBlaster20BoardTests.Run(card, 900);
            Assert.That(source.Taken, Is.EqualTo(0), "no sample is due before 1000 microseconds");
            Assert.That(slot.In(Base + 0xA) & 0x20, Is.EqualTo(0x20), "silence is below the DAC's +0.125");

            SoundBlaster20BoardTests.Run(card, 200);
            Assert.That(source.Taken, Is.EqualTo(1));
            Assert.That(card.MicrophoneLevel, Is.EqualTo(0.5f));
            SoundBlaster20BoardTests.Run(card, 20);
            Assert.That(slot.In(Base + 0xA) & 0x20, Is.EqualTo(0x00), "the recorded 0.5 is above the DAC's +0.125");
        }

        /// <summary>
        /// With no sample waiting the comparator's input keeps the last level, and the card takes
        /// one sample a sample period (44 100 Hz: 44 or 45 in a millisecond).
        /// </summary>
        [Test]
        public void EmptySource_KeepsTheLastLevel_AndTheCardTakesOneSampleAPeriod()
        {
            (SoundBlaster20 card, _) = SoundBlaster20BoardTests.Fit(ComparatorLoop);
            FakeSource source = new FakeSource(44100, 0.75f, 0.25f);
            card.AudioInput = source;
            SoundBlaster20BoardTests.Run(card, 1000);
            Assert.That(source.Asked, Is.EqualTo(44));
            Assert.That(source.Taken, Is.EqualTo(2));
            Assert.That(card.MicrophoneLevel, Is.EqualTo(0.25f), "the last sample stays on the input");
        }

        /// <summary>
        /// A byte the DSP sends on MIDI OUT comes out of the shared <see cref="IMidiPort"/> event,
        /// the one the host's MIDI device listens to.
        /// </summary>
        [Test]
        public void MidiOutByte_ComesOutOfTheSharedPort()
        {
            // MOV PCON,#80h / MOV SCON,#50h / MOV TH1,#FEh / MOV TL1,#FEh / MOV TMOD,#20h /
            // SETB TR1 / MOV SBUF,#C5h / SJMP $
            (SoundBlaster20 card, _) = SoundBlaster20BoardTests.Fit(0x75, 0x87, 0x80, 0x75, 0x98, 0x50, 0x75, 0x8D, 0xFE,
                0x75, 0x8B, 0xFE, 0x75, 0x89, 0x20, 0xD2, 0x8E, 0x75, 0x99, 0xC5, 0x80, 0xFE);
            IMidiPort port = card;
            List<byte> sent = new List<byte>();
            port.MidiByteSent += sent.Add;
            SoundBlaster20BoardTests.Run(card, 20 + 10 * 32 + 40);
            Assert.That(sent, Is.EqualTo(new byte[] { 0xC5 }));
            Assert.That(port.MidiPortName, Is.Not.Empty);
        }

        // A recording source that hands out its samples once each, then has none.
        private sealed class FakeSource : IAudioInputSource
        {
            private readonly float[] _samples;

            public FakeSource(int rate, params float[] samples)
            {
                SampleRate = rate;
                _samples = samples;
            }

            public int SampleRate { get; }

            public int Asked { get; private set; }

            public int Taken { get; private set; }

            public bool TryRead(out float sample)
            {
                Asked++;
                if (Taken < _samples.Length)
                {
                    sample = _samples[Taken++];
                    return true;
                }
                sample = 0f;
                return false;
            }
        }
    }
}
