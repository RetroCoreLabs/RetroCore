//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Storage;
using RetroCore.Machines.Base.Cassette;

namespace RetroCore.Machines.Base.Tests.Cassette
{
    /// <summary>
    /// The keys, the state and the time of the Apple recorder, through the shared cassette contract.
    /// </summary>
    /// <remarks>
    /// The clock is 1 MHz here, so a second is 1 000 000 cycles. The tape of one byte $A5 is, by the numbers in
    /// <see cref="AppleCassette"/>: 4000 half-cycles of 665 for the leader, 205 and 256 for the sync bit, and for each
    /// of the two bytes (the data and the checksum $5A) four 1 bits of 2 x 512 and four 0 bits of 2 x 256. That is
    /// 2 660 000 + 461 + 6144 + 6144 = 2 672 749 cycles.
    /// </remarks>
    [TestFixture]
    public class AppleCassetteTransportTests
    {
        private const long Second = 1_000_000;
        private const long OneByteTape = 2_672_749;

        private long _now;

        [SetUp]
        public void SetUp()
        {
            _now = 0;
        }

        [Test]
        public void NoTape_SaysSo()
        {
            AppleCassette tape = NewTape();
            ITapeTransport deck = tape;

            Assert.That(deck.State, Is.EqualTo(TapeDeckState.NoTape));
            Assert.That(deck.LengthSeconds, Is.EqualTo(0.0));
            Assert.That(deck.MotorControlled, Is.False);
            deck.Play();
            deck.Stop();
            deck.SeekSeconds(2);
            deck.WindToEnd();
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.NoTape));
            Assert.That(deck.PositionSeconds, Is.EqualTo(0.0));
        }

        [Test]
        public void ATapeThatIsPutIn_Plays_AndItsTimeIsTheComputersTime()
        {
            AppleCassette tape = NewTape();
            ITapeTransport deck = tape;
            _now = 5 * Second;
            tape.MountPayload(new byte[] { 0xA5 });

            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Playing));
            Assert.That(deck.LengthSeconds, Is.EqualTo(OneByteTape / (double)Second));
            Assert.That(deck.PositionSeconds, Is.EqualTo(0.0));
            Assert.That(deck.RecordMode, Is.EqualTo(TapeRecordMode.None));
            Assert.That(deck.Note, Does.Contain("only played"));

            _now += Second;
            Assert.That(deck.PositionSeconds, Is.EqualTo(1.0), "the tape runs whether or not the computer listens");

            _now += 2 * Second;
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.AtEnd));
            Assert.That(deck.PositionSeconds, Is.EqualTo(deck.LengthSeconds));
            tape.ReadInput();
            Assert.That(tape.IsPlaying, Is.False);
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.AtEnd));
        }

        [Test]
        public void Stop_HoldsTheTape_AndPlayGoesOnFromThere()
        {
            AppleCassette tape = NewTape();
            ITapeTransport deck = tape;
            tape.MountPayload(new byte[] { 0xA5 });

            _now = Second + 300;
            deck.Stop();
            byte level = tape.ReadInput();
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Stopped));
            Assert.That(deck.PositionSeconds, Is.EqualTo((Second + 300) / (double)Second));

            _now += 7 * Second;
            Assert.That(deck.PositionSeconds, Is.EqualTo((Second + 300) / (double)Second), "a stopped tape stands still");
            Assert.That(tape.ReadInput(), Is.EqualTo(level));

            deck.Play();
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Playing));
            _now += Second / 2;
            Assert.That(deck.PositionSeconds, Is.EqualTo((Second + 300 + (Second / 2)) / (double)Second));
        }

        [Test]
        public void Seek_GivesTheLevelTheTapeHasThere()
        {
            // A tape played straight to 2.1 seconds, and a second one moved there: both give the same input from then on.
            AppleCassette played = NewTape();
            played.MountPayload(new byte[] { 0xA5 });
            AppleCassette moved = NewTape();
            moved.MountPayload(new byte[] { 0xA5 });

            _now = 300 * Second;
            ((ITapeTransport)moved).SeekSeconds(2.1);
            long movedAt = _now;
            Assert.That(((ITapeTransport)moved).PositionSeconds, Is.EqualTo(2.1).Within(1e-6));

            for (long step = 0; step < 600_000; step += 37)
            {
                _now = 2_100_000 + step;
                byte expected = played.ReadInput();
                _now = movedAt + step;
                Assert.That(moved.ReadInput(), Is.EqualTo(expected), "at " + (2_100_000 + step) + " cycles of tape");
            }
        }

        [Test]
        public void RewindAndWindToEnd_LeaveTheKeysAsTheyAre()
        {
            AppleCassette tape = NewTape();
            ITapeTransport deck = tape;
            tape.MountPayload(new byte[] { 0xA5 });

            deck.WindToEnd();
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.AtEnd));
            deck.Rewind();
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Playing));
            Assert.That(deck.PositionSeconds, Is.EqualTo(0.0));

            deck.Stop();
            deck.SeekSeconds(1.5);
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Stopped));
            Assert.That(deck.PositionSeconds, Is.EqualTo(1.5).Within(1e-6));
            deck.Rewind();
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Stopped));
            _now += Second;
            Assert.That(deck.PositionSeconds, Is.EqualTo(0.0));

            // A new tape plays at once, also after the stop key.
            tape.MountPayload(new byte[] { 0x01 });
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Playing));
        }

        [Test]
        public void ABlankTape_Records_AndStopHoldsTheRecording()
        {
            string path = Path.Combine(Path.GetTempPath(), "apple-transport-" + Guid.NewGuid().ToString("N") + ".wav");
            try
            {
                AppleCassette tape = NewTape();
                ITapeTransport deck = tape;
                Assert.That(tape.RecordTo(path), Is.True);

                Assert.That(deck.State, Is.EqualTo(TapeDeckState.Recording));
                Assert.That(deck.RecordMode, Is.EqualTo(TapeRecordMode.Key));
                Assert.That(deck.Note, Does.Contain(Path.GetFileName(path)));
                Assert.That(deck.LengthSeconds, Is.EqualTo(0.0));

                // 2001 turns of the output, 500 cycles apart: 2000 half-cycles, one second.
                for (int i = 0; i <= 2000; i++)
                {
                    _now = 1000 + (i * 500L);
                    tape.ToggleOutput();
                }
                Assert.That(deck.LengthSeconds, Is.EqualTo(1.0));
                Assert.That(deck.PositionSeconds, Is.EqualTo(1.0));

                deck.Stop();
                Assert.That(deck.State, Is.EqualTo(TapeDeckState.Stopped));
                Assert.That(new FileInfo(path).Length, Is.GreaterThan(44), "the stop key writes what was recorded");
                for (int i = 0; i < 100; i++)
                {
                    _now += 500;
                    tape.ToggleOutput();
                }
                Assert.That(deck.LengthSeconds, Is.EqualTo(1.0), "a held recording takes nothing");

                deck.Play();
                Assert.That(deck.State, Is.EqualTo(TapeDeckState.Stopped), "a blank tape has nothing to play");
                deck.Record();
                Assert.That(deck.State, Is.EqualTo(TapeDeckState.Recording));
                _now += 5 * Second;
                tape.ToggleOutput();
                _now += 500;
                tape.ToggleOutput();
                Assert.That(deck.LengthSeconds, Is.EqualTo(1.0005), "the time the recording was held is not on the tape");

                deck.Rewind();
                deck.WindToEnd();
                deck.SeekSeconds(0.2);
                Assert.That(deck.PositionSeconds, Is.EqualTo(1.0005), "a tape that is recorded on is not wound");

                Assert.That(tape.Eject(), Is.True);
                Assert.That(deck.State, Is.EqualTo(TapeDeckState.NoTape));
            }
            finally
            {
                File.Delete(path);
            }
        }

        private AppleCassette NewTape()
        {
            AppleCassette tape = new AppleCassette(Second);
            tape.SetCpuCycleSource(() => _now);
            return tape;
        }
    }
}
