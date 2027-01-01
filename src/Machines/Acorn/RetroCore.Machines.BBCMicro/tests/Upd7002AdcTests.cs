//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// The uPD7002 analogue-to-digital converter by itself: its registers, the start of a conversion,
    /// the times, the four channels, the result in both resolutions and the end-of-conversion line.
    /// </summary>
    /// <remarks>
    /// Sources: NEC, uPD7002 data sheet (1982 catalogue, "Control terminal functions" and the
    /// conversion speed table), and The Advanced User Guide for the BBC Microcomputer, chapter 26
    /// (AUG): 26.1.2 the start register, 26.1.3 the status register, 26.1.4 and 26.1.5 the data bytes.
    /// The converter is given one tick for each microsecond.
    /// </remarks>
    [TestFixture]
    public class Upd7002AdcTests
    {
        private const uint Base = 0xFEC0;
        private const uint StatusAddress = Base;
        private const uint HighAddress = Base + 1;
        private const uint LowAddress = Base + 2;
        private const int NotCompleted = 0x80;
        private const int NotBusy = 0x40;
        private const int TenBits = 0x08;
        private const int EightBitTicks = 4_000;
        private const int TenBitTicks = 10_000;

        private Upd7002Adc _adc = null!;

        [SetUp]
        public void SetUp()
        {
            _adc = Upd7002Adc.ForModelB();
        }

        private static void Run(Upd7002Adc adc, int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                adc.Tick();
            }
        }

        private void Convert(int latch)
        {
            _adc.WriteByte(StatusAddress, (byte)latch);
            Run(_adc, (latch & TenBits) != 0 ? TenBitTicks : EightBitTicks);
        }

        private int Result()
        {
            return (_adc.ReadByte(HighAddress) << 8) | _adc.ReadByte(LowAddress);
        }

        /// <summary>
        /// A voltage in the middle of the given step out of so many.
        /// </summary>
        private static long MiddleOfStep(int step, int steps)
        {
            return ((2L * step) + 1) * Upd7002Adc.ReferenceMicrovolts / (2L * steps);
        }

        // ---- Status register ---------------------------------------------------------------

        /// <summary>
        /// All 256 values of the start register. While converting: bit 6 = 0 busy, bit 7 = 1 not completed,
        /// and in bits 1-0 and 3 still the channel and resolution of the conversion before (data sheet page
        /// 6-66, note 1). Afterwards bit 6 = 1 and bit 7 = 0, with the new channel and resolution. Bits 7 to
        /// 4 of the value do nothing (AUG 26.1.2, 26.1.3).
        /// </summary>
        /// <remarks>
        /// Bit 2, "not used" when read, is left out.
        /// </remarks>
        [Test]
        public void Status_ForEveryStartValue()
        {
            for (int value = 0; value < 256; value++)
            {
                int before = value == 0 ? 0 : value - 1;
                _adc.WriteByte(StatusAddress, (byte)value);
                Assert.That(_adc.ReadByte(StatusAddress) & 0xCB, Is.EqualTo(NotCompleted | (before & 0x0B)), "converting, value $" + value.ToString("X2"));
                Run(_adc, TenBitTicks);
                Assert.That(_adc.ReadByte(StatusAddress) & 0xCB, Is.EqualTo(NotBusy | (value & 0x0B)), "done, value $" + value.ToString("X2"));
            }
        }

        /// <summary>
        /// Status bit 5 is the highest bit of the result and bit 4 the second highest, in both
        /// resolutions.
        /// </summary>
        [Test]
        public void Status_ShowsTheTwoHighestBits([Values(0, 1, 2, 3)] int quarter, [Values(0, TenBits)] int mode)
        {
            _adc.SetChannelMicrovolts(0, MiddleOfStep(quarter, 4));
            Convert(mode);
            Assert.That((_adc.ReadByte(StatusAddress) >> 4) & 3, Is.EqualTo(quarter));
        }

        /// <summary>
        /// Bit 2 of the start value reads back in status bit 2.
        /// </summary>
        /// <remarks>
        /// Both documents call the bit "not used" when read; that it shows the flag is what RetroCore
        /// does.
        /// </remarks>
        [Test]
        public void Status_Bit2ShowsTheFlag([Values(0, 4)] int flag)
        {
            _adc.WriteByte(StatusAddress, (byte)flag);
            Assert.That(_adc.ReadByte(StatusAddress) & 4, Is.EqualTo(0), "converting: still the one before");
            Run(_adc, EightBitTicks);
            Assert.That(_adc.ReadByte(StatusAddress) & 4, Is.EqualTo(flag), "done");
        }

        /// <summary>
        /// After a reset the converter rests: not busy, completed, channel 0, result 0, and a conversion
        /// that ran is given up.
        /// </summary>
        /// <remarks>
        /// The chip has no reset pin; that a reset of the computer does this is what RetroCore does,
        /// and no document was found.
        /// </remarks>
        [Test]
        public void Reset_GivesUpTheConversion()
        {
            _adc.SetChannelMicrovolts(3, Upd7002Adc.ReferenceMicrovolts);
            Convert(TenBits | 3);
            _adc.WriteByte(StatusAddress, TenBits | 3);
            _adc.Reset();
            Assert.That(_adc.Converting, Is.False, "converting");
            Assert.That(_adc.ReadByte(StatusAddress), Is.EqualTo((byte)NotBusy), "status");
            Assert.That(Result(), Is.EqualTo(0), "result");
            int calls = 0;
            _adc.OnEndOfConversion += delegate { calls++; };
            Run(_adc, TenBitTicks + 1);
            Assert.That(calls, Is.EqualTo(0), "nothing ends later");
            Assert.That(_adc.ChannelMicrovolts(3), Is.EqualTo(Upd7002Adc.ReferenceMicrovolts), "the voltages stay");
        }

        // ---- Results -----------------------------------------------------------------------

        /// <summary>
        /// Every one of the 256 steps in 8 bits: the high byte is the 8 most significant bits (AUG
        /// 26.1.4).
        /// </summary>
        /// <remarks>
        /// AUG 26.1.5 calls the low byte inaccurate in this mode; that it is 0 is what RetroCore does.
        /// </remarks>
        [Test]
        public void EightBits_EveryStep()
        {
            for (int step = 0; step < 256; step++)
            {
                _adc.SetChannelMicrovolts(0, MiddleOfStep(step, 256));
                Convert(0);
                Assert.That(Result(), Is.EqualTo(step << 8), "step " + step);
            }
        }

        /// <summary>
        /// Every one of the 1024 steps in 10 bits: the high byte has the upper eight, bits 7 and 6 of
        /// the low byte the other two, and bits 3 to 0 are always low (AUG 26.1.4, 26.1.5).
        /// </summary>
        /// <remarks>
        /// AUG calls bits 5 and 4 inaccurate; that they are 0 is what RetroCore does.
        /// </remarks>
        [Test]
        public void TenBits_EveryStep()
        {
            for (int step = 0; step < 1024; step++)
            {
                _adc.SetChannelMicrovolts(0, MiddleOfStep(step, 1024));
                Convert(TenBits);
                Assert.That(Result(), Is.EqualTo(step << 6), "step " + step);
            }
        }

        /// <summary>
        /// The ends: 0 V gives 0, and the reference voltage the highest number.
        /// </summary>
        [TestCase(0, 0x0000, 0xFF00)]
        [TestCase(TenBits, 0x0000, 0xFFC0)]
        public void EndsOfTheRange(int mode, int lowest, int highest)
        {
            _adc.SetChannelMicrovolts(0, 0);
            Convert(mode);
            Assert.That(Result(), Is.EqualTo(lowest), "0 V");
            _adc.SetChannelMicrovolts(0, Upd7002Adc.ReferenceMicrovolts);
            Convert(mode);
            Assert.That(Result(), Is.EqualTo(highest), "reference voltage");
        }

        /// <summary>
        /// Bits 1 and 0 of the start value pick the input: each of the four has its own voltage.
        /// </summary>
        [Test]
        public void EachChannelHasItsOwnInput([Values(0, TenBits)] int mode)
        {
            int[] steps = { 0x12, 0x5A, 0xA7, 0xEC };
            for (int channel = 0; channel < 4; channel++)
            {
                _adc.SetChannelMicrovolts(channel, MiddleOfStep(steps[channel], 256));
            }

            int[] order = { 2, 0, 3, 1, 1, 0 };
            for (int i = 0; i < order.Length; i++)
            {
                Convert(mode | order[i]);
                Assert.That(_adc.ReadByte(HighAddress), Is.EqualTo((byte)steps[order[i]]), "channel " + order[i]);
                Assert.That(_adc.ReadByte(StatusAddress) & 3, Is.EqualTo(order[i]), "channel in the status");
            }
        }

        // ---- Time --------------------------------------------------------------------------

        /// <summary>
        /// A conversion takes 4 ms in 8 bits and 10 ms in 10 bits (AUG 26.1), to the tick, for every
        /// channel and voltage.
        /// </summary>
        [Test]
        public void ConversionTime([Values(0, 1, 2, 3)] int channel, [Values(0, TenBits)] int mode, [Values(0L, 777_777L, Upd7002Adc.ReferenceMicrovolts)] long microvolts)
        {
            _adc.SetChannelMicrovolts(channel, microvolts);
            _adc.WriteByte(StatusAddress, (byte)(mode | channel));
            Run(_adc, (mode == 0 ? EightBitTicks : TenBitTicks) - 1);
            Assert.That(_adc.Converting, Is.True, "one tick before the end");
            Assert.That(_adc.ReadByte(StatusAddress) & 0xC0, Is.EqualTo(NotCompleted), "status before");
            Run(_adc, 1);
            Assert.That(_adc.Converting, Is.False, "at the end");
            Assert.That(_adc.ReadByte(StatusAddress) & 0xC0, Is.EqualTo(NotBusy), "status after");
        }

        /// <summary>
        /// The converter of the Master takes 8 ms in 8 bits and 10 ms in 10 bits, at address $FE18.
        /// </summary>
        /// <remarks>
        /// Source: BBC Microcomputer System Master Series Reference Manual, F.4-3 and F.6.
        /// </remarks>
        [TestCase(0, 8_000)]
        [TestCase(TenBits, 10_000)]
        public void ConversionTime_OfTheMaster(int mode, int ticks)
        {
            Upd7002Adc adc = Upd7002Adc.ForMaster();
            adc.SetChannelMicrovolts(1, Upd7002Adc.ReferenceMicrovolts);
            adc.WriteByte(0xFE18, (byte)(mode | 1));
            Run(adc, ticks - 1);
            Assert.That(adc.ReadByte(0xFE18) & 0xC0, Is.EqualTo(NotCompleted), "one tick before the end");
            Run(adc, 1);
            Assert.That(adc.ReadByte(0xFE18) & 0xC0, Is.EqualTo(NotBusy), "at the end");
            Assert.That(adc.ReadByte(0xFE19), Is.EqualTo((byte)0xFF), "result");
        }

        /// <summary>
        /// The result of the last conversion stays in the data bytes until the next one is done.
        /// </summary>
        /// <remarks>
        /// The data sheet says that the status can be read at any time and that the data is there when
        /// the conversion is done. That the old data can be read meanwhile is what RetroCore does; no
        /// document was found.
        /// </remarks>
        [Test]
        public void OldResult_StaysUntilTheNextIsDone()
        {
            _adc.SetChannelMicrovolts(0, MiddleOfStep(0x35, 256));
            _adc.SetChannelMicrovolts(1, MiddleOfStep(0xCA, 256));
            Convert(0);
            _adc.WriteByte(StatusAddress, 1);
            for (int tick = 1; tick < EightBitTicks; tick++)
            {
                _adc.Tick();
                Assert.That(_adc.ReadByte(HighAddress), Is.EqualTo((byte)0x35), "tick " + tick);
            }

            _adc.Tick();
            Assert.That(_adc.ReadByte(HighAddress), Is.EqualTo((byte)0xCA), "at the end");
        }

        /// <summary>
        /// The voltage is taken when the conversion starts; a change while it runs is seen by the next
        /// one.
        /// </summary>
        /// <remarks>
        /// This is what RetroCore does; no document was found that says when.
        /// </remarks>
        [Test]
        public void Voltage_IsTakenAtTheStart()
        {
            _adc.SetChannelMicrovolts(0, MiddleOfStep(0x40, 256));
            _adc.WriteByte(StatusAddress, 0);
            _adc.SetChannelMicrovolts(0, MiddleOfStep(0xB0, 256));
            Run(_adc, EightBitTicks);
            Assert.That(_adc.ReadByte(HighAddress), Is.EqualTo((byte)0x40), "the running conversion");
            Convert(0);
            Assert.That(_adc.ReadByte(HighAddress), Is.EqualTo((byte)0xB0), "the next one");
        }

        /// <summary>
        /// A write to the start register while a conversion runs starts anew: the whole time of the new
        /// conversion, the new channel and resolution, and one end.
        /// </summary>
        /// <remarks>
        /// Both documents say that the write starts a conversion; neither says what happens to one that
        /// runs. That it is dropped is what RetroCore does.
        /// </remarks>
        [TestCase(0, TenBits, 3_999, TenBitTicks)]
        [TestCase(TenBits, 0, 9_999, EightBitTicks)]
        [TestCase(0, 0, 1, EightBitTicks)]
        [TestCase(TenBits, TenBits, 5_000, TenBitTicks)]
        public void WriteWhileConverting_StartsAnew(int firstMode, int secondMode, int ticksBetween, int secondTicks)
        {
            _adc.SetChannelMicrovolts(2, MiddleOfStep(0x11, 256));
            _adc.SetChannelMicrovolts(3, MiddleOfStep(0xEE, 256));
            int ends = 0;
            _adc.OnEndOfConversion += delegate(bool converting)
            {
                if (!converting)
                {
                    ends++;
                }
            };

            _adc.WriteByte(StatusAddress, (byte)(firstMode | 2));
            Run(_adc, ticksBetween);
            _adc.WriteByte(StatusAddress, (byte)(secondMode | 3));
            Assert.That(_adc.ReadByte(StatusAddress) & 0xCB, Is.EqualTo(NotCompleted), "status after the second start: none has ended yet");
            Run(_adc, secondTicks - 1);
            Assert.That(ends, Is.EqualTo(0), "ends one tick before");
            Run(_adc, 1);
            Assert.That(ends, Is.EqualTo(1), "ends");
            Assert.That(_adc.ReadByte(HighAddress), Is.EqualTo((byte)0xEE), "the second channel");
            Run(_adc, TenBitTicks);
            Assert.That(ends, Is.EqualTo(1), "no second end");
        }

        // ---- End-of-conversion line --------------------------------------------------------

        /// <summary>
        /// The end-of-conversion line is high from the start and goes low at the end, once each. At that
        /// moment the status and the data are already those of the finished conversion.
        /// </summary>
        /// <remarks>
        /// Data sheet: "At the end of conversion EOC signal goes low"; status bit 7 is the same signal.
        /// AUG 26.1: the interrupt "indicates that valid data can be read".
        /// </remarks>
        [Test]
        public void EndOfConversionLine_FallsOnceWithTheDataReady([Values(0, TenBits)] int mode)
        {
            _adc.SetChannelMicrovolts(0, Upd7002Adc.ReferenceMicrovolts);
            bool line = false;
            int rises = 0;
            int falls = 0;
            int statusAtFall = -1;
            int dataAtFall = -1;
            _adc.OnEndOfConversion += delegate(bool converting)
            {
                line = converting;
                if (converting)
                {
                    rises++;
                }
                else
                {
                    falls++;
                    statusAtFall = _adc.ReadByte(StatusAddress);
                    dataAtFall = _adc.PeekByte(HighAddress);   // a read would take the line high again
                }
            };

            _adc.WriteByte(StatusAddress, (byte)mode);
            int ticks = mode == 0 ? EightBitTicks : TenBitTicks;
            for (int tick = 0; tick < ticks; tick++)
            {
                Assert.That(line, Is.True, "line after " + tick + " ticks");
                Assert.That((_adc.ReadByte(StatusAddress) & NotCompleted) != 0, Is.EqualTo(line), "status bit 7 is the line");
                _adc.Tick();
            }

            Assert.That(line, Is.False, "line at the end");
            Run(_adc, TenBitTicks);
            Assert.That(rises, Is.EqualTo(1), "rises");
            Assert.That(falls, Is.EqualTo(1), "falls");
            Assert.That(statusAtFall, Is.EqualTo(NotBusy | mode | 0x30), "status when the line falls");
            Assert.That(dataAtFall, Is.EqualTo(0xFF), "data when the line falls");
        }

        // ---- Bus ---------------------------------------------------------------------------

        /// <summary>
        /// The chip has two address lines: every four bytes of its window are the same four registers,
        /// for reading and for starting a conversion.
        /// </summary>
        [Test]
        public void RegistersRepeatThroughTheWindow()
        {
            _adc.SetChannelMicrovolts(1, MiddleOfStep(0x2B5, 1024));
            for (uint address = Base; address <= _adc.EndAddress; address += 4)
            {
                _adc.Reset();
                _adc.WriteByte(address, TenBits | 1);
                Assert.That(_adc.Converting, Is.True, "started at " + address.ToString("X4"));
                Run(_adc, TenBitTicks);
                Assert.That(_adc.ReadByte(address), Is.EqualTo((byte)(NotBusy | TenBits | 1 | 0x20)), "status at " + address.ToString("X4"));
                Assert.That(_adc.ReadByte(address + 1), Is.EqualTo((byte)0xAD), "high byte at " + (address + 1).ToString("X4"));
                Assert.That(_adc.ReadByte(address + 2), Is.EqualTo((byte)0x40), "low byte at " + (address + 2).ToString("X4"));
            }
        }

        /// <summary>
        /// Only the first register can be written (AUG 26.1.1): a write to another starts nothing and
        /// changes nothing, at rest and while converting.
        /// </summary>
        [Test]
        public void WritesToTheOtherRegisters_DoNothing([Values(1, 2, 3)] int register)
        {
            _adc.SetChannelMicrovolts(2, MiddleOfStep(0x9C, 256));
            Convert(2);
            byte status = _adc.ReadByte(StatusAddress);
            _adc.WriteByte(Base + (uint)register, 0x0B);
            Assert.That(_adc.Converting, Is.False, "nothing starts");
            Assert.That(_adc.ReadByte(StatusAddress), Is.EqualTo(status), "status");
            Assert.That(Result(), Is.EqualTo(0x9C00), "result");

            _adc.WriteByte(StatusAddress, 2);
            Run(_adc, EightBitTicks / 2);
            _adc.WriteByte(Base + (uint)register, 0x0B);
            Run(_adc, (EightBitTicks / 2) - 1);
            Assert.That(_adc.Converting, Is.True, "the running conversion goes on");
            Run(_adc, 1);
            Assert.That(_adc.ReadByte(StatusAddress), Is.EqualTo(status), "and ends in time");
        }

        /// <summary>
        /// Reading changes nothing, and a debugger's look gives what a read gives: before, during and
        /// after a conversion, on all four registers.
        /// </summary>
        [Test]
        public void ReadsAndPeeks_ChangeNothing()
        {
            _adc.SetChannelMicrovolts(0, MiddleOfStep(0x1E7, 1024));
            for (int step = 0; step < 3; step++)
            {
                for (uint register = 0; register < 4; register++)
                {
                    byte peeked = _adc.PeekByte(Base + register);
                    Assert.That(_adc.ReadByte(Base + register), Is.EqualTo(peeked), "step " + step + " register " + register);
                    Assert.That(_adc.ReadByte(Base + register), Is.EqualTo(peeked), "read again, step " + step + " register " + register);
                }

                if (step == 0)
                {
                    _adc.WriteByte(StatusAddress, TenBits);
                    Run(_adc, 100);
                }
                else if (step == 1)
                {
                    Run(_adc, TenBitTicks - 101);
                    Assert.That(_adc.Converting, Is.True, "the reads did not end it");
                    Run(_adc, 1);
                    Assert.That(Result(), Is.EqualTo(0x1E7 << 6), "result");
                }
            }
        }

        /// <summary>
        /// A channel or a voltage that does not exist is refused.
        /// </summary>
        [Test]
        public void SetChannel_RefusesWhatDoesNotExist()
        {
            Assert.That(delegate { _adc.SetChannelMicrovolts(4, 0); }, Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(delegate { _adc.SetChannelMicrovolts(-1, 0); }, Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(delegate { _adc.SetChannelMicrovolts(0, -1); }, Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(delegate { _adc.SetChannelMicrovolts(0, Upd7002Adc.ReferenceMicrovolts + 1); }, Throws.TypeOf<ArgumentOutOfRangeException>());
        }
    }
}
