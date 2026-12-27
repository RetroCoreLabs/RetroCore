//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Tests
{
    /// <summary>
    /// Paula's four sound channels with Agnus' sound slots, heard with one sample for each colour clock.
    /// The state numbers are those of the Hardware Reference Manual, chapter 5, figure 5-8.
    /// </summary>
    [TestFixture]
    public class PaulaSoundTests
    {
        // The PAL colour clock (chapter 5, "Specifying the Period Value").
        private const int ColourClockHz = 3_546_895;

        private const uint Wave = 0x1000;
        private const int Length = 4;
        private const int Period = 6;
        private const int Volume = 8;
        private const int Data = 0xA;
        private const int DmaMaster = 0x8200;

        // ── Pitch and order ────────────────────────────────────────────────

        [Test]
        public void Period_IsTheColourClocksOfOneSample_AndTheHighByteComesFirst()
        {
            (ChipSet set, Recorder heard) = Start();
            set.Poke(Wave, 0x1020, 0x3040);
            Play(set, 0, Wave, words: 2, period: 200);
            set.Clock(20_000);

            List<(int Level, int Clocks)> runs = Runs(heard.Left, from: 4000);
            Assert.That(runs.Count, Is.GreaterThan(60));
            for (int i = 1; i < runs.Count - 1; i++)
            {
                Assert.That(runs[i].Clocks, Is.EqualTo(200), $"sample {i}");
                Assert.That(runs[i + 1].Level, Is.EqualTo(runs[i].Level == 0x40 ? 0x10 : runs[i].Level + 0x10), $"sample {i}");
            }
        }

        [Test]
        public void EightSamplesAtPeriod443_GiveAThousandWavesASecond()
        {
            // Period = clock / (samples a wave x frequency) = 3546895 / (8 x 1000) = 443.4 (chapter 5).
            (ChipSet set, Recorder heard) = Start();
            set.Poke(Wave, 0x7F7F, 0x7F7F, 0x8080, 0x8080);
            Play(set, 0, Wave, words: 4, period: 443);
            set.Clock(ColourClockHz);

            int waves = 0;
            for (int i = 1; i < heard.Left.Count; i++)
                if (heard.Left[i - 1] < 0 && heard.Left[i] > 0) waves++;
            Assert.That(waves, Is.EqualTo(3546895.0 / (8 * 443)).Within(1.0));
        }

        [Test]
        public void LengthOfOneWord_PlaysThatWordAgainAndAgain()
        {
            (ChipSet set, Recorder heard) = Start();
            set.Poke(Wave, 0x1020, 0x3040);
            Play(set, 0, Wave, words: 1, period: 200);
            set.Clock(10_000);

            List<(int Level, int Clocks)> runs = Runs(heard.Left, from: 2000);
            for (int i = 1; i < runs.Count - 1; i++) Assert.That(runs[i + 1].Level, Is.EqualTo(0x30 - runs[i].Level));
        }

        [TestCase(124, true)]
        [TestCase(100, false)]
        public void OneWordALine_KeepsUpAtTheManualsLowestPeriod(int period, bool keepsUp)
        {
            // The manual allows 124 (NTSC) and 123 (PAL); below that a word is played twice (chapter 5,
            // "Producing High-quality Sound").
            (ChipSet set, Recorder heard) = Start();
            for (int i = 0; i < 32; i++) set.Poke(Wave + (uint)(i * 2), ((2 * i) + 1) * 0x100 + (2 * i) + 2);
            Play(set, 0, Wave, words: 32, period: period);
            set.Clock(100_000);

            List<(int Level, int Clocks)> runs = Runs(heard.Left, from: 4000);
            int wrong = 0;
            for (int i = 1; i < runs.Count - 1; i++)
                if (runs[i + 1].Level != (runs[i].Level % 64) + 1) wrong++;
            Assert.That(wrong == 0, Is.EqualTo(keepsUp), $"{wrong} of {runs.Count} out of order");
        }

        // ── Volume and sides ───────────────────────────────────────────────

        [TestCase(64, 1.0)]
        [TestCase(32, 0.5)]
        [TestCase(1, 1.0 / 64)]
        [TestCase(0, 0.0)]
        [TestCase(65, 1.0)]
        [TestCase(127, 1.0)]
        [TestCase(128, 0.0)]
        public void Volume_HasStepsOfOne64th_AndBit6AloneIsFull(int volume, double part)
        {
            (ChipSet set, Recorder heard) = Start();
            set.Poke(Wave, 0x8080);
            Play(set, 0, Wave, words: 1, period: 200, volume: volume);
            set.Clock(4000);
            // One of the two channels of a side at its lowest sample is half of the lowest output.
            Assert.That(heard.Left[2500], Is.EqualTo(-0.5 * part).Within(1e-6));
        }

        [TestCase(0, true)]
        [TestCase(1, false)]
        [TestCase(2, false)]
        [TestCase(3, true)]
        public void Channels0And3AreLeft_1And2AreRight(int channel, bool left)
        {
            (ChipSet set, Recorder heard) = Start();
            set.Poke(Wave, 0x4040);
            Play(set, channel, Wave, words: 1, period: 200);
            set.Clock(4000);
            Assert.That(heard.Left[2500], Is.EqualTo(left ? 0.25f : 0f));
            Assert.That(heard.Right[2500], Is.EqualTo(left ? 0f : 0.25f));
        }

        // ── Interrupts and restart, with DMA ───────────────────────────────

        [Test]
        public void DmaSound_InterruptsAfterTheFirstWord_ThenOnceForEachPass()
        {
            (ChipSet set, _) = Start();
            set.Poke(Wave, 0x1020, 0x3040, 0x5060, 0x7001);
            set.RunTo(50, 0);
            Play(set, 0, Wave, words: 4, period: 200);
            List<int> at = InterruptTimes(set, 0, 20_000);

            // Asked for at count 4 of line 50, fetched at $11, seen by Paula one clock later, and in
            // INTREQ one clock after that.
            Assert.That(at[0], Is.EqualTo(0x11 + 2));
            // A pass is 4 words of 2 samples of 200 clocks.
            Assert.That(at.Count, Is.GreaterThan(10));
            for (int i = 2; i < at.Count; i++) Assert.That(at[i] - at[i - 1], Is.EqualTo(4 * 2 * 200), $"interrupt {i}");
        }

        [Test]
        public void PassInterrupt_ComesWhenTheLastWordStartsToPlay()
        {
            (ChipSet set, Recorder heard) = Start();
            set.Poke(Wave, 0x1010, 0x2020, 0x3030, 0x4040);
            Play(set, 0, Wave, words: 4, period: 200);
            List<int> at = InterruptTimes(set, 0, 10_000);
            set.Clock(2000);
            // The request bit is set one clock after the sample changed.
            Assert.That(LevelAt(heard.Left, at[3] - 1), Is.EqualTo(0x40));
            Assert.That(LevelAt(heard.Left, at[3] - 3), Is.EqualTo(0x30));
        }

        [Test]
        public void NewLocation_IsPlayedAfterThePassThatIsRunning()
        {
            (ChipSet set, Recorder heard) = Start();
            set.Poke(Wave, 0x0102, 0x0304);
            set.Poke(0x2000, 0x1112, 0x1314);
            Play(set, 0, Wave, words: 2, period: 200);
            _ = InterruptTimes(set, 0, 3000);
            set.SetPointer(AmigaRegister.AUD0LCH, 0x2000);
            set.Clock(4000);

            List<(int Level, int Clocks)> runs = Runs(heard.Left, from: 1000);
            int first = 0;
            while (runs[first].Level != 0x11) first++;
            Assert.That(runs[first - 1].Level, Is.EqualTo(4), "the old pass is played to its end");
            Assert.That(runs[first + 1].Level, Is.EqualTo(0x12));
        }

        [Test]
        public void DmaOff_WithTheInterruptPending_PlaysTheWordOut_AndKeepsTheLastLevel()
        {
            (ChipSet set, Recorder heard) = Start();
            set.Poke(Wave, 0x1020, 0x1020);
            Play(set, 0, Wave, words: 2, period: 300);
            set.Clock(5000);
            set.Set(AmigaRegister.DMACON, 0x0001);
            int off = heard.Clocks(set);
            set.Clock(5000);

            List<(int Level, int Clocks)> runs = Runs(heard.Left, from: off);
            Assert.That(runs[runs.Count - 1].Level, Is.EqualTo(0x20));
            Assert.That(runs[runs.Count - 1].Clocks, Is.GreaterThan(4000));
            Assert.That(runs.Count, Is.LessThanOrEqualTo(2), "no further word");
        }

        // ── Sound by the processor ─────────────────────────────────────────

        [Test]
        public void ProcessorSound_AsksForAWordEveryTwoPeriods()
        {
            (ChipSet set, Recorder heard) = Start();
            set.Set(Register(1, Period), 150);
            set.Set(Register(1, Volume), 64);
            set.Clock(10);
            int written = heard.Clocks(set);
            set.Set(Register(1, Data), 0x1020);
            List<int> at = InterruptTimes(set, 1, 3000, 0x3040);

            Assert.That(at[0], Is.EqualTo(2), "one clock to see the word, one to the request");
            for (int i = 1; i < at.Count; i++) Assert.That(at[i] - at[i - 1], Is.EqualTo(300), $"interrupt {i}");
            Assert.That(LevelAt(heard.Right, written + 10), Is.EqualTo(0x10));
            Assert.That(LevelAt(heard.Right, written + 160), Is.EqualTo(0x20));
            Assert.That(LevelAt(heard.Right, written + 310), Is.EqualTo(0x30));
        }

        [Test]
        public void ProcessorSound_StopsWhenTheInterruptIsNotCleared()
        {
            (ChipSet set, Recorder heard) = Start();
            set.Set(Register(1, Period), 150);
            set.Set(Register(1, Volume), 64);
            set.Set(Register(1, Data), 0x1020);
            set.Clock(100);
            set.Set(Register(1, Data), 0x3040);
            set.Clock(3000);
            List<(int Level, int Clocks)> runs = Runs(heard.Right, from: 10);
            Assert.That(runs.Count, Is.EqualTo(2));
            Assert.That(runs[1].Level, Is.EqualTo(0x20));
        }

        // The word that decides: 150 clocks of the high byte and 150 of the low byte after the word was seen,
        // which is one clock after the write. The look is one clock before that end (not in the Commodore
        // manuals).
        [TestCase(299, true)]
        [TestCase(300, false)]
        public void ProcessorSound_GoesOn_WhenTheInterruptIsClearedInTime(int clocks, bool goesOn)
        {
            (ChipSet set, Recorder heard) = Start();
            set.Set(Register(1, Period), 150);
            set.Set(Register(1, Volume), 64);
            set.Set(Register(1, Data), 0x1020);
            set.Clock(10);
            set.Set(Register(1, Data), 0x3040);
            set.Clock(clocks - 10);
            set.Set(AmigaRegister.INTREQ, 0x0100);
            set.Clock(2000);
            Assert.That(Runs(heard.Right, from: 10).Count, Is.EqualTo(goesOn ? 4 : 2));
        }

        // ── One channel works on the next ──────────────────────────────────

        [Test]
        public void AttachVolume_GivesTheWordsToTheNextChannel_AndIsSilent()
        {
            (ChipSet set, Recorder heard) = Start();
            set.Poke(Wave, 64, 16);
            set.Poke(0x2000, 0x4040);
            set.Set(AmigaRegister.ADKCON, 0x8001);
            Play(set, 1, 0x2000, words: 1, period: 150);
            Play(set, 0, Wave, words: 2, period: 500);
            set.Clock(20_000);

            Assert.That(heard.Left, Is.All.Zero, "channel 0 makes no sound");
            List<(int Level, int Clocks)> runs = Runs(heard.Right, from: 5000);
            for (int i = 1; i < runs.Count - 1; i++)
            {
                Assert.That(runs[i].Level, Is.EqualTo(runs[i - 1].Level == 0x40 ? 0x10 : 0x40));
                Assert.That(runs[i].Clocks, Is.EqualTo(1000), "a new volume every word");
            }
        }

        [Test]
        public void AttachPeriod_GivesTheWordsToTheNextChannel()
        {
            (ChipSet set, Recorder heard) = Start();
            set.Poke(Wave, 200, 300);
            set.Poke(0x2000, 0x1020);
            set.Set(AmigaRegister.ADKCON, 0x8010);
            Play(set, 1, 0x2000, words: 1, period: 150);
            Play(set, 0, Wave, words: 2, period: 3000);
            set.Clock(100_000);

            Assert.That(heard.Left, Is.All.Zero, "channel 0 makes no sound");
            List<(int Level, int Clocks)> runs = Runs(heard.Right, from: 20_000);
            int slow = 0;
            int fast = 0;
            for (int i = 1; i < runs.Count - 1; i++)
            {
                if (runs[i].Clocks == 200) fast++;
                else if (runs[i].Clocks == 300) slow++;
                else Assert.Fail($"a sample of {runs[i].Clocks} clocks");
            }
            // Each period holds for one word of 6000 clocks: 30 samples and 20 samples.
            Assert.That((double)fast / slow, Is.EqualTo(1.5).Within(0.25));
        }

        [Test]
        public void AttachBoth_TakesVolumeAndPeriodInTurn()
        {
            // Table 5-5: word 1 is volume, word 2 is period, and so on.
            (ChipSet set, Recorder heard) = Start();
            set.Poke(Wave, 32, 250);
            set.Poke(0x2000, 0x1020);
            set.Set(AmigaRegister.ADKCON, 0x8011);
            Play(set, 1, 0x2000, words: 1, period: 150);
            Play(set, 0, Wave, words: 2, period: 1000);
            set.Clock(40_000);

            List<(int Level, int Clocks)> runs = Runs(heard.Right, from: 20_000);
            for (int i = 1; i < runs.Count - 1; i++)
            {
                Assert.That(runs[i].Clocks, Is.EqualTo(250));
                Assert.That(runs[i].Level, Is.EqualTo(0x08).Or.EqualTo(0x10));
            }
        }

        [TestCase(0x8008)]
        [TestCase(0x8080)]
        public void Channel3_WithAnAttachBit_IsSilent(int attach)
        {
            (ChipSet set, Recorder heard) = Start();
            set.Poke(Wave, 0x4040);
            set.Set(AmigaRegister.ADKCON, attach);
            Play(set, 3, Wave, words: 1, period: 200);
            set.Clock(4000);
            Assert.That(heard.Left, Is.All.Zero);
        }

        // ── The slots ──────────────────────────────────────────────────────

        [Test]
        public void SoundWords_AreFetchedAt11_13_15_And17_OnlyWhenPaulaAsks()
        {
            ChipSet set = new ChipSet();
            for (int channel = 0; channel < 4; channel++)
            {
                set.Poke(Wave + (uint)(channel * 0x100), 0x1000 + channel);
                set.SetPointer(Register(channel, 0), Wave + (uint)(channel * 0x100));
                set.Set(Register(channel, Period), 60_000);
            }
            Assert.That(CountFetches(set, 0xF), Is.EqualTo(new[] { 0x11, 0x13, 0x15, 0x17 }));
            ChipSet other = new ChipSet();
            Assert.That(CountFetches(other, 0x5), Is.EqualTo(new[] { 0x11, 0x15 }));
        }

        [TestCase(0, 0)]
        [TestCase(0xF, 4)]
        public void TheProcessorLosesTheSlots_ThatSoundUses(int channels, int lost)
        {
            ChipSet set = new ChipSet();
            for (int channel = 0; channel < 4; channel++) set.Set(Register(channel, Period), 60_000);
            set.RunTo(50, 0);
            int before = SlotsLost(set);
            set.Set(AmigaRegister.DMACON, DmaMaster | channels);
            Assert.That(SlotsLost(set) - before, Is.EqualTo(lost));
        }

        // The slots the processor does not get in one line.
        private static int SlotsLost(ChipSet set)
        {
            int lost = 0;
            for (int i = 0; i < 227; i++)
            {
                set.Clock();
                if (!set.Agnus.TryTakeSlot()) lost++;
            }
            return lost;
        }

        // ── Helpers ────────────────────────────────────────────────────────

        // The beam counts at which the first interrupt of each channel shows that its word had come.
        private static int[] CountFetches(ChipSet set, int channels)
        {
            set.RunTo(50, 0);
            set.Set(AmigaRegister.DMACON, DmaMaster | channels);
            List<int> counts = new List<int>();
            int before = 0;
            for (int i = 0; i < 100; i++)
            {
                set.Clock();
                int now = (set.Get(AmigaRegister.INTREQR) >> 7) & 0xF;
                // Two clocks from the fetch to INTREQ.
                if (now != before) counts.Add(set.Agnus.Beam.Horizontal - 2);
                before = now;
            }
            return counts.ToArray();
        }

        private static (ChipSet Set, Recorder Heard) Start()
        {
            ChipSet set = new ChipSet();
            Recorder heard = new Recorder(set);
            return (set, heard);
        }

        private static int Register(int channel, int register) => AmigaRegister.AUD0LCH + (channel * 0x10) + register;

        private static void Play(ChipSet set, int channel, uint address, int words, int period, int volume = 64)
        {
            set.SetPointer(Register(channel, 0), address);
            set.Set(Register(channel, Length), words);
            set.Set(Register(channel, Period), period);
            set.Set(Register(channel, Volume), volume);
            set.Set(AmigaRegister.DMACON, DmaMaster | (1 << channel));
        }

        // The clocks from now at which the channel's request bit is seen set. Each is cleared at once, and
        // the next word written if there is one.
        private static List<int> InterruptTimes(ChipSet set, int channel, int clocks, int word = -1)
        {
            List<int> times = new List<int>();
            for (int i = 1; i <= clocks; i++)
            {
                set.Clock();
                if ((set.Get(AmigaRegister.INTREQR) & (0x80 << channel)) == 0) continue;
                times.Add(i);
                set.Set(AmigaRegister.INTREQ, 0x80 << channel);
                if (word >= 0) set.Set(Register(channel, Data), word);
            }
            return times;
        }

        // The sample that gives this output at volume 64.
        private static int LevelAt(List<float> side, int clock) => (int)Math.Round(side[clock] * 256);

        private static List<(int Level, int Clocks)> Runs(List<float> side, int from)
        {
            List<(int Level, int Clocks)> runs = new List<(int Level, int Clocks)>();
            int start = from;
            for (int i = from + 1; i <= side.Count; i++)
            {
                if (i < side.Count && side[i] == side[start]) continue;
                runs.Add((LevelAt(side, start), i - start));
                start = i;
            }
            return runs;
        }

        // A mixer that asks for one sample a colour clock, so that sample n is colour clock n.
        private sealed class Recorder : ISoundMixer
        {
            public readonly List<float> Left = new List<float>();
            public readonly List<float> Right = new List<float>();

            public Recorder(ChipSet set)
            {
                set.Paula.SetSampleRate(ColourClockHz);
                set.Paula.RegisterWithSoundMixer(this);
            }

            public int SampleRate => ColourClockHz;

            // Samples handed over so far, after letting the chip hand over the rest.
            public int Clocks(ChipSet set)
            {
                set.Set(Register(3, Volume), 0);
                return Right.Count;
            }

            public void PushSample(ISoundChip chip, float sample) => throw new InvalidOperationException("Paula has two outputs.");

            public void PushSample(ISoundChip chip, float left, float right)
            {
                Left.Add(left);
                Right.Add(right);
            }

            public void Render(float[] outputBuffer, int offset, int frameCount)
            {
            }
        }
    }
}
