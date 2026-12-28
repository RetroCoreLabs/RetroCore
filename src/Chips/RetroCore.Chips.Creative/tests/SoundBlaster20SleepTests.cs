//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Buses.Isa;
using RetroCore.Testing;

namespace RetroCore.Chips.Creative.Tests
{
    /// <summary>
    /// The card is not clocked while its 8051 waits out an instruction, and gives the same samples,
    /// interrupts and DMA requests at the same ticks as one clocked every machine cycle.
    /// </summary>
    [TestFixture]
    public sealed class SoundBlaster20SleepTests
    {
        private const uint Base = 0x220;
        private const double CpuHz = 25_000_000;

        // Takes each byte from the PC, puts it on the DAC, answers with its square (MUL is the longest
        // instruction, 4 cycles) and pulses the interrupt:
        // 0: CLR P3.3 / 2: JNB P2.7,2 / 5: MOVX A,@R0 / 6: MOV P1,A / 8: MOV B,A / A: MUL AB /
        // B: MOVX @R0,A / C: CLR P3.2 / E: SETB P3.2 / 10: SJMP 2
        private static readonly byte[] s_echo =
        {
            0xC2, 0xB3, 0x30, 0xA7, 0xFD, 0xE2, 0xF5, 0x90, 0xF5, 0xF0, 0xA4, 0xF2, 0xC2, 0xB2, 0xD2, 0xB2, 0x80, 0xF0,
        };

        // One card with all it shows to the machine, written down with the test's time.
        private sealed class Rig : ISoundMixer
        {
            internal readonly SoundBlaster20 Card = new SoundBlaster20();
            internal readonly TestSlot Slot = new TestSlot();
            internal readonly List<string> Log = new List<string>();
            internal long Now;
            private bool _irq;

            internal Rig(IsaCardRoms roms)
            {
                Card.Install(Slot, IsaJumperSettings.Defaults(typeof(SoundBlaster20)), roms);
                Card.Dac.RegisterWithSoundMixer(this);
                Card.MidiByteSent += value => Log.Add(Now + " MIDI " + value);
            }

            public int SampleRate => 44_100;

            public void PushSample(ISoundChip chip, float sample) => Log.Add(Now + " sample " + BitConverter.SingleToInt32Bits(sample));

            public void Render(float[] outputBuffer, int offset, int frameCount)
            {
            }

            // After each tick: the lines, and a byte for the DMA channel when it asks.
            internal void Look(byte dmaByte)
            {
                Now++;
                if (Slot.Irq(7) != _irq)
                {
                    _irq = !_irq;
                    Log.Add(Now + " IRQ " + _irq);
                }
                if (Card.DmaRequested)
                {
                    Log.Add(Now + " DMA");
                    Card.DmaWrite(dmaByte);
                }
            }
        }

        private readonly List<byte> _toDsp = new List<byte>();
        private Rig _sleeper = null!;
        private Rig _awake = null!;
        private SleepCheck _check = null!;

        private void Start(IsaCardRoms roms)
        {
            _sleeper = new Rig(roms);
            _awake = new Rig(roms);
            _check = new SleepCheck(CpuHz, SoundBlaster20.DspMachineCycleHz, _sleeper.Card, _awake.Card);
            _toDsp.Clear();
        }

        private void Tick()
        {
            _check.Tick();
            byte dma = (byte)(_awake.Now * 7);
            _sleeper.Look(dma);
            _awake.Look(dma);
        }

        private void Out(uint port, byte value)
        {
            _sleeper.Slot.Out(port, value);
            _awake.Slot.Out(port, value);
        }

        private byte In(uint port)
        {
            byte value = _awake.Slot.In(port);
            Assert.That(_sleeper.Slot.In(port), Is.EqualTo(value), "port " + port.ToString("X3") + "h at tick " + _awake.Now);
            return value;
        }

        // Writes the waiting bytes as the DSP takes them, reads its answers, for a number of ticks.
        private void Run(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                Tick();
                if (i % 37 != 0) continue;
                if (_toDsp.Count > 0 && (In(Base + 0xC) & 0x80) == 0)
                {
                    Out(Base + 0xC, _toDsp[0]);
                    _toDsp.RemoveAt(0);
                }
                if ((In(Base + 0xE) & 0x80) != 0) In(Base + 0xA);
            }
        }

        private void AssertSame(int atLeast)
        {
            Assert.That(_awake.Log.Count, Is.GreaterThan(atLeast));
            Assert.That(_sleeper.Log, Is.EqualTo(_awake.Log));
            Assert.That(_check.SleeperCalls, Is.LessThan(_check.Clocks * 7 / 10), "calls of the sleeping card");
        }

        /// <summary>
        /// Bytes at uneven times, a DSP reset in the middle and a bus reset later.
        /// </summary>
        [Test]
        public void SleepingCard_MatchesOneClockedEveryCycle()
        {
            Start(SoundBlaster20BoardTests.Rom(s_echo));
            uint seed = 31;
            for (int round = 0; round < 60; round++)
            {
                seed = seed * 1103515245 + 12345;
                _toDsp.Add((byte)(seed >> 20));
                Run(1 + (int)((seed >> 16) % 9_000));
                if (round == 20)
                {
                    Out(Base + 0x6, 1);
                    Run(3_001);
                    Out(Base + 0x6, 0);
                }
                if (round == 45)
                {
                    _sleeper.Card.Reset();
                    _awake.Card.Reset();
                }
            }

            AssertSame(500);
        }

        /// <summary>
        /// Creative's own program: a reset, the speaker on, a 2,000-byte DMA block at 10 kHz, and a MIDI byte
        /// out.
        /// </summary>
        [Test]
        [Explicit("Needs Creative's DSP program sbv202.bin, built by src/eng/scripts/build-sb-dsp-rom.ps1.")]
        public void SleepingCard_WithCreativesProgram_MatchesOneClockedEveryCycle()
        {
            Start(SoundBlaster20DspProgramTests.RealDspProgram());
            Run(20_000);
            Out(Base + 0x6, 1);
            Run(100);
            Out(Base + 0x6, 0);
            Run(20_000);
            _toDsp.AddRange(new byte[] { 0xE1, 0xD1, 0x40, 0x9C, 0x14, 0xCF, 0x07 });
            Run(5_500_000);
            _toDsp.AddRange(new byte[] { 0x38, 0x90 });
            Run(100_000);

            Assert.That(_awake.Slot.DmaRequestEdges[SoundBlaster20.DmaChannel], Is.EqualTo(2_000), "the block was played");
            AssertSame(10_000);
        }
    }
}
