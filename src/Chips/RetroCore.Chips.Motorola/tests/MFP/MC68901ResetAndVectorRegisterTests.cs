//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Chips.Motorola.MFP.MC68901;

namespace RetroCore.Chips.Motorola.Tests.MFP
{
    /// <summary>
    /// Three points of the MC68901 checked against the data sheet: the unused bits of the vector register, what a
    /// write to a timer control register does to the timer's counter, and what the RESET pin keeps and does to the
    /// timer outputs.
    /// </summary>
    /// <remarks>
    /// Source: Motorola, MC68901 Multi-Function Peripheral, data sheet of January 1984: section 2.1.6.3 (page 2-4),
    /// section 2.2.3 (page 2-8), Table 3-1 (page 3-1), Figures 3-1 and 3-2 (page 3-2), section 5.2.1 and Figure 5-3
    /// (pages 5-5 and 5-6) and Figure 6-4 (page 6-7).
    /// </remarks>
    [TestFixture]
    public class MC68901ResetAndVectorRegisterTests
    {
        private const uint BaseAddress = 0xFFFA00;
        private const uint Iera = BaseAddress + 0x07;
        private const uint Ierb = BaseAddress + 0x09;
        private const uint Isrb = BaseAddress + 0x11;
        private const uint Imra = BaseAddress + 0x13;
        private const uint Imrb = BaseAddress + 0x15;
        private const uint Vr = BaseAddress + 0x17;
        private const uint Tacr = BaseAddress + 0x19;
        private const uint Tbcr = BaseAddress + 0x1B;
        private const uint Tcdcr = BaseAddress + 0x1D;
        private const uint Tadr = BaseAddress + 0x1F;
        private const uint Tbdr = BaseAddress + 0x21;
        private const uint Tcdr = BaseAddress + 0x23;
        private const uint Tddr = BaseAddress + 0x25;
        private const uint Ucr = BaseAddress + 0x29;
        private const uint Rsr = BaseAddress + 0x2B;
        private const uint Tsr = BaseAddress + 0x2D;
        private const uint Udr = BaseAddress + 0x2F;

        /// <summary>
        /// Delay mode with the prescaler that divides by 4: one count for every four clocks.
        /// </summary>
        private const byte DelayBy4 = 0x01;

        /// <summary>
        /// The bit of TACR and TBCR that forces the output line low.
        /// </summary>
        private const byte ResetOutput = 0x10;

        private MC68901MFP _mfp = null!;
        private int _outputLowEvents;
        private MfpTimerName _outputOf;

        [SetUp]
        public void SetUp()
        {
            _mfp = new MC68901MFP(BaseAddress, 0x40, "TestMFP");
            _outputLowEvents = 0;
            _mfp.OnTimerOutput += (MfpTimerName timer, bool level) =>
            {
                if (!level)
                {
                    _outputOf = timer;
                    _outputLowEvents++;
                }
            };
        }

        private void Ticks(int clocks)
        {
            for (int i = 0; i < clocks; i++)
            {
                _mfp.Tick();
            }
        }

        // ── Point 1: the vector register ───────────────────────────────────

        /// <summary>
        /// Bits 2 to 0 of the vector register do not exist: "Unused bits are read as zero" (Figure 3-2, page 3-2).
        /// V7-V4 and S are kept as written.
        /// </summary>
        [TestCase(0xFF, 0xF8)]
        [TestCase(0x07, 0x00)]
        [TestCase(0x47, 0x40)]
        [TestCase(0x4F, 0x48)]
        [TestCase(0xA5, 0xA0)]
        [TestCase(0x08, 0x08)]
        [TestCase(0x00, 0x00)]
        public void VectorRegister_UnusedBitsReadAsZero(int written, int read)
        {
            _mfp.WriteByte(Vr, (byte)written);

            Assert.That(_mfp.ReadByte(Vr), Is.EqualTo((byte)read), "read by the processor");
            Assert.That(_mfp.PeekByte(Vr), Is.EqualTo((byte)read), "look of the debugger");
        }

        /// <summary>
        /// The vector number: its upper four bits "are copied from the vector register", its lower four bits are "the
        /// binary channel number of the highest priority channel that is requesting interrupt service" (Figure 3-1,
        /// page 3-2). The channel numbers of the port lines are those of Table 3-1 (page 3-1). Neither the S bit nor
        /// a one written to the unused bits of the register reaches the vector.
        /// </summary>
        [Test]
        public void VectorNumber_IsUpperFourBitsOfRegisterAndChannel(
            [Values(0x00, 0x47, 0x4F, 0xF7, 0xA8)] int written)
        {
            // Port line I0..I7 -> channel number, Table 3-1.
            int[] channelOfLine = { 0, 1, 2, 3, 6, 7, 14, 15 };

            for (int line = 0; line < channelOfLine.Length; line++)
            {
                MC68901MFP mfp = new MC68901MFP(BaseAddress, 0x40, "TestMFP");
                mfp.WriteByte(Vr, (byte)written);
                mfp.WriteByte(Iera, 0xFF);
                mfp.WriteByte(Ierb, 0xFF);
                mfp.WriteByte(Imra, 0xFF);
                mfp.WriteByte(Imrb, 0xFF);
                mfp.TriggerInterrupt(line);

                byte expected = (byte)((written & 0xF0) | channelOfLine[line]);
                Assert.That(mfp.PeekInterruptVector(), Is.EqualTo(expected), "look, line I" + line);
                Assert.That(mfp.GetInterruptVector(), Is.EqualTo(expected), "acknowledge, line I" + line);
            }
        }

        /// <summary>
        /// Timer C is channel 0101 (Table 3-1, page 3-1): its vector is the upper four bits and 5.
        /// </summary>
        [Test]
        public void VectorNumber_OfTimerC_IsUpperFourBitsAnd5()
        {
            _mfp.WriteByte(Vr, 0x67);
            _mfp.WriteByte(Ierb, 0x20);
            _mfp.WriteByte(Imrb, 0x20);
            _mfp.TriggerTimerCInterrupt();

            Assert.That(_mfp.GetInterruptVector(), Is.EqualTo((byte)0x65));
        }

        /// <summary>
        /// The S bit still works when ones are written to the unused bits beside it: with S = 1 the in-service bit
        /// of the acknowledged channel is set, and clearing S forces it low (Figure 3-2, page 3-2).
        /// </summary>
        [Test]
        public void VectorRegister_SBitWorksBesideTheUnusedBits()
        {
            _mfp.WriteByte(Vr, 0x4F);
            _mfp.WriteByte(Ierb, 0x20);
            _mfp.WriteByte(Imrb, 0x20);
            _mfp.TriggerTimerCInterrupt();
            _mfp.GetInterruptVector();
            Assert.That(_mfp.ReadByte(Isrb), Is.EqualTo((byte)0x20), "in service with S = 1");

            _mfp.WriteByte(Vr, 0x47);
            Assert.That(_mfp.ReadByte(Isrb), Is.EqualTo((byte)0x00), "forced low with S = 0");
            Assert.That(_mfp.ReadByte(Vr), Is.EqualTo((byte)0x40));
        }

        // ── Point 2: the timer control registers and the counter ───────────

        /// <summary>
        /// The reset bit of TACR and TBCR forces the output line low and does nothing to the main counter: the
        /// counter is loaded only by a write to the data register of a stopped timer and when it counts through 01
        /// (section 5.2.1, page 5-5; Figure 5-3, page 5-5).
        /// </summary>
        [Test]
        public void ResetOutputBit_LeavesTheCounter([Values] bool isTimerB)
        {
            uint control = isTimerB ? Tbcr : Tacr;
            uint data = isTimerB ? Tbdr : Tadr;

            _mfp.WriteByte(data, 0x50);                 // stopped: data register and counter
            _mfp.WriteByte(control, DelayBy4);
            Ticks(8);
            Assert.That(_mfp.ReadByte(data), Is.EqualTo((byte)0x4E), "two counts");
            _mfp.WriteByte(data, 0x20);                 // running: data register only
            Assert.That(_mfp.ReadByte(data), Is.EqualTo((byte)0x4E));

            _mfp.WriteByte(control, DelayBy4 | ResetOutput);

            Assert.That(_mfp.ReadByte(data), Is.EqualTo((byte)0x4E), "the counter is as it was");
            Assert.That(_mfp.ReadByte(control), Is.EqualTo(DelayBy4), "the mode is as it was");
            Assert.That(_outputLowEvents, Is.EqualTo(1), "the output line was forced low");
            Assert.That(_outputOf, Is.EqualTo(isTimerB ? MfpTimerName.B : MfpTimerName.A));
        }

        /// <summary>
        /// The same with the timer stopped: only the output line is forced low.
        /// </summary>
        [Test]
        public void ResetOutputBit_LeavesTheCounterOfAStoppedTimer([Values] bool isTimerB)
        {
            uint control = isTimerB ? Tbcr : Tacr;
            uint data = isTimerB ? Tbdr : Tadr;

            _mfp.WriteByte(data, 0x50);
            _mfp.WriteByte(control, DelayBy4);
            Ticks(8);
            _mfp.WriteByte(data, 0x20);                 // running: data register only
            _mfp.WriteByte(control, 0x00);

            _mfp.WriteByte(control, ResetOutput);

            Assert.That(_mfp.ReadByte(data), Is.EqualTo((byte)0x4E));
            Assert.That(_mfp.ReadByte(control), Is.EqualTo((byte)0x00));
            Assert.That(_outputLowEvents, Is.EqualTo(1));
        }

        /// <summary>
        /// Stopping and starting a timer by its control register leaves the main counter: "counting is inhibited
        /// when the timer is stopped. The contents of the timer's main counter is not affected" (Figure 5-3,
        /// page 5-6). The timer goes on from where it was.
        /// </summary>
        [Test]
        public void StopAndStart_LeaveTheCounter_TimersAAndB([Values] bool isTimerB)
        {
            uint control = isTimerB ? Tbcr : Tacr;
            uint data = isTimerB ? Tbdr : Tadr;

            _mfp.WriteByte(data, 0x50);
            _mfp.WriteByte(control, DelayBy4);
            Ticks(8);
            _mfp.WriteByte(data, 0x20);                 // running: data register only

            _mfp.WriteByte(control, 0x00);
            Assert.That(_mfp.ReadByte(data), Is.EqualTo((byte)0x4E), "stopped");
            Ticks(100);
            Assert.That(_mfp.ReadByte(data), Is.EqualTo((byte)0x4E), "a stopped timer does not count");

            _mfp.WriteByte(control, DelayBy4);
            Assert.That(_mfp.ReadByte(data), Is.EqualTo((byte)0x4E), "started again");
            Ticks(4);
            Assert.That(_mfp.ReadByte(data), Is.EqualTo((byte)0x4D), "goes on from where it was");
        }

        /// <summary>
        /// The same for timers C and D, which share the control register TCDCR (Figure 5-3, page 5-6).
        /// </summary>
        [Test]
        public void StopAndStart_LeaveTheCounter_TimersCAndD()
        {
            _mfp.WriteByte(Tcdr, 0x30);
            _mfp.WriteByte(Tddr, 0x40);
            _mfp.WriteByte(Tcdcr, 0x11);
            Ticks(8);
            _mfp.WriteByte(Tcdr, 0x21);                 // running: data registers only
            _mfp.WriteByte(Tddr, 0x22);

            _mfp.WriteByte(Tcdcr, 0x00);
            Ticks(100);
            Assert.That(_mfp.ReadByte(Tcdr), Is.EqualTo((byte)0x2E), "timer C stopped");
            Assert.That(_mfp.ReadByte(Tddr), Is.EqualTo((byte)0x3E), "timer D stopped");

            _mfp.WriteByte(Tcdcr, 0x11);
            Assert.That(_mfp.ReadByte(Tcdr), Is.EqualTo((byte)0x2E), "timer C started again");
            Assert.That(_mfp.ReadByte(Tddr), Is.EqualTo((byte)0x3E), "timer D started again");
            Ticks(4);
            Assert.That(_mfp.ReadByte(Tcdr), Is.EqualTo((byte)0x2D));
            Assert.That(_mfp.ReadByte(Tddr), Is.EqualTo((byte)0x3D));
        }

        // ── Point 3: the RESET pin ──────────────────────────────────────────

        /// <summary>
        /// A reset stops all timers and clears their control registers, and does not clear the timer data registers
        /// (section 2.2.3, page 2-8). A read of a data register gives the main counter (section 5.2.1, page 5-5),
        /// which a stopped timer keeps (page 5-6).
        /// </summary>
        [Test]
        public void Reset_StopsTheTimersAndKeepsTheirCounters()
        {
            _mfp.WriteByte(Tadr, 0x12);
            _mfp.WriteByte(Tbdr, 0x34);
            _mfp.WriteByte(Tcdr, 0x56);
            _mfp.WriteByte(Tddr, 0x78);
            _mfp.WriteByte(Tacr, DelayBy4);
            _mfp.WriteByte(Tbcr, DelayBy4);
            _mfp.WriteByte(Tcdcr, 0x11);
            Ticks(4);

            _mfp.Reset();

            Assert.That(_mfp.ReadByte(Tacr), Is.EqualTo((byte)0), "TACR");
            Assert.That(_mfp.ReadByte(Tbcr), Is.EqualTo((byte)0), "TBCR");
            Assert.That(_mfp.ReadByte(Tcdcr), Is.EqualTo((byte)0), "TCDCR");
            Ticks(100);
            Assert.That(_mfp.ReadByte(Tadr), Is.EqualTo((byte)0x11), "TADR");
            Assert.That(_mfp.ReadByte(Tbdr), Is.EqualTo((byte)0x33), "TBDR");
            Assert.That(_mfp.ReadByte(Tcdr), Is.EqualTo((byte)0x55), "TCDR");
            Assert.That(_mfp.ReadByte(Tddr), Is.EqualTo((byte)0x77), "TDDR");
        }

        /// <summary>
        /// Starts one timer in the delay mode with the smallest count, so that its output toggles on every fourth
        /// clock (section 2.1.6.3, page 2-4: the output "toggles when its main counter counts through 01").
        /// </summary>
        /// <param name="timer">
        /// The timer to start.
        /// </param>
        private void StartWithCountOfOne(MfpTimerName timer)
        {
            switch (timer)
            {
                case MfpTimerName.A:
                    _mfp.WriteByte(Tadr, 0x01);
                    _mfp.WriteByte(Tacr, DelayBy4);
                    break;
                case MfpTimerName.B:
                    _mfp.WriteByte(Tbdr, 0x01);
                    _mfp.WriteByte(Tbcr, DelayBy4);
                    break;
                case MfpTimerName.C:
                    _mfp.WriteByte(Tcdr, 0x01);
                    _mfp.WriteByte(Tcdcr, DelayBy4 << 4);
                    break;
                default:
                    _mfp.WriteByte(Tddr, 0x01);
                    _mfp.WriteByte(Tcdcr, DelayBy4);
                    break;
            }
        }

        /// <summary>
        /// "The timer outputs are driven low" by a reset (section 2.2.3, page 2-8); each of the four timers has an
        /// output pin, TAO, TBO, TCO and TDO (section 2.1.6.3, page 2-4). A timer whose output is high at the reset
        /// tells its listeners once that the output went low, and no other timer tells anything.
        /// </summary>
        /// <param name="timer">
        /// The timer whose output is high before the reset.
        /// </param>
        [Test]
        public void Reset_TellsOnceThatAHighTimerOutputWentLow([Values] MfpTimerName timer)
        {
            StartWithCountOfOne(timer);
            List<(MfpTimerName Timer, bool Level)> events = new List<(MfpTimerName Timer, bool Level)>();
            _mfp.OnTimerOutput += (MfpTimerName name, bool level) => events.Add((name, level));
            Ticks(4);
            Assert.That(events, Is.EqualTo(new[] { (timer, true) }), "the output is high before the reset");
            events.Clear();

            _mfp.Reset();

            Assert.That(events, Is.EqualTo(new[] { (timer, false) }), "one event, level low, for this timer");

            Ticks(100);
            _mfp.Reset();
            Assert.That(events, Has.Count.EqualTo(1), "stopped and low: nothing more, also at a second reset");
        }

        /// <summary>
        /// A timer whose output is low at the reset tells nothing: the pin does not change (section 2.2.3,
        /// page 2-8). The output is low here after two toggles, so the timer has run and is running.
        /// </summary>
        /// <param name="timer">
        /// The timer that runs before the reset.
        /// </param>
        [Test]
        public void Reset_TellsNothingForATimerOutputThatIsLow([Values] MfpTimerName timer)
        {
            StartWithCountOfOne(timer);
            List<(MfpTimerName Timer, bool Level)> events = new List<(MfpTimerName Timer, bool Level)>();
            _mfp.OnTimerOutput += (MfpTimerName name, bool level) => events.Add((name, level));
            Ticks(8);
            Assert.That(events, Is.EqualTo(new[] { (timer, true), (timer, false) }), "low again before the reset");
            events.Clear();

            _mfp.Reset();

            Assert.That(events, Is.Empty);
        }

        /// <summary>
        /// A chip that was never started has all four outputs low: a reset tells nothing.
        /// </summary>
        [Test]
        public void Reset_TellsNothingWhenNoTimerHasRun()
        {
            int events = 0;
            _mfp.OnTimerOutput += (MfpTimerName name, bool level) => events++;

            _mfp.Reset();

            Assert.That(events, Is.EqualTo(0));
        }

        /// <summary>
        /// All four outputs high at the reset: four events, one for each timer, each with the level low.
        /// </summary>
        [Test]
        public void Reset_TellsEachOfFourHighTimerOutputsOnce()
        {
            _mfp.WriteByte(Tadr, 0x01);
            _mfp.WriteByte(Tbdr, 0x01);
            _mfp.WriteByte(Tcdr, 0x01);
            _mfp.WriteByte(Tddr, 0x01);
            _mfp.WriteByte(Tacr, DelayBy4);
            _mfp.WriteByte(Tbcr, DelayBy4);
            _mfp.WriteByte(Tcdcr, (DelayBy4 << 4) | DelayBy4);
            Ticks(4);
            List<(MfpTimerName Timer, bool Level)> events = new List<(MfpTimerName Timer, bool Level)>();
            _mfp.OnTimerOutput += (MfpTimerName name, bool level) => events.Add((name, level));

            _mfp.Reset();

            Assert.That(events, Is.EquivalentTo(new[]
            {
                (MfpTimerName.A, false),
                (MfpTimerName.B, false),
                (MfpTimerName.C, false),
                (MfpTimerName.D, false),
            }));
        }

        /// <summary>
        /// The listener is told when the whole chip has its reset values: the control registers read 0 from inside
        /// the event (section 2.2.3, page 2-8: the registers are cleared and the timers stopped by the same reset).
        /// </summary>
        [Test]
        public void Reset_TellsTheListenerWhenTheRegistersAreAlreadyCleared()
        {
            StartWithCountOfOne(MfpTimerName.A);
            StartWithCountOfOne(MfpTimerName.D);
            _mfp.WriteByte(Iera, 0x20);
            Ticks(4);
            List<int> seen = new List<int>();
            _mfp.OnTimerOutput += (MfpTimerName name, bool level) =>
            {
                seen.Add(_mfp.PeekByte(Tacr));
                seen.Add(_mfp.PeekByte(Tcdcr));
                seen.Add(_mfp.PeekByte(Iera));
            };

            _mfp.Reset();

            Assert.That(seen, Is.EqualTo(new[] { 0, 0, 0, 0, 0, 0 }), "two events, three registers each");
        }

        /// <summary>
        /// The data register itself, the value the counter is loaded with when it counts through 01, is also kept by
        /// a reset (section 2.2.3, page 2-8).
        /// </summary>
        [Test]
        public void Reset_KeepsTheTimerDataRegister()
        {
            _mfp.WriteByte(Tadr, 0x02);
            _mfp.WriteByte(Tacr, DelayBy4);
            _mfp.WriteByte(Tadr, 0xA1);                 // running: data register only

            _mfp.Reset();
            Assert.That(_mfp.ReadByte(Tadr), Is.EqualTo((byte)0x02), "the counter");

            _mfp.WriteByte(Tacr, DelayBy4);
            Ticks(4);
            Assert.That(_mfp.ReadByte(Tadr), Is.EqualTo((byte)0x01));
            Ticks(4);
            Assert.That(_mfp.ReadByte(Tadr), Is.EqualTo((byte)0xA1), "loaded from the data register");
        }

        /// <summary>
        /// A reset does not clear the data register of the serial port; the receiver is disabled and its status is
        /// cleared (section 2.2.3, page 2-8).
        /// </summary>
        [Test]
        public void Reset_KeepsTheSerialDataRegister()
        {
            // The asynchronous format (ST1, ST0 = 01, Figure 6-2, page 6-3); the synchronous one, which the chip
            // starts in, takes nothing before its sync character (Figure 6-3, page 6-5).
            _mfp.WriteByte(Ucr, 0x08);
            _mfp.WriteByte(Rsr, 0x01);
            _mfp.ReceiveSerialByte(0x5A);

            _mfp.Reset();

            Assert.That(_mfp.ReadByte(Rsr), Is.EqualTo((byte)0x00), "RSR");
            Assert.That(_mfp.ReadByte(Udr), Is.EqualTo((byte)0x5A), "UDR");
        }

        /// <summary>
        /// A reset does not clear the transmitter status register, but it disables the transmitter (section 2.2.3,
        /// page 2-8): TE is cleared, and the disabling clears UE and AT and sets END (Figure 6-4, page 6-7). BE, B,
        /// H and L stay. A transmitter that was already disabled keeps the whole register.
        /// </summary>
        /// <param name="written">
        /// The value written to TSR before the reset.
        /// </param>
        /// <param name="before">
        /// The value read before the reset: BE (bit 7) is set since power-on.
        /// </param>
        /// <param name="after">
        /// The value read after the reset.
        /// </param>
        [TestCase(0x05, 0x85, 0x94)]    // H, TE               -> BE, END, H
        [TestCase(0x27, 0xA7, 0x96)]    // AT, H, L, TE        -> BE, END, H, L
        [TestCase(0x0B, 0x8B, 0x9A)]    // B, L, TE            -> BE, END, B, L
        [TestCase(0x06, 0x86, 0x86)]    // H, L, disabled      -> as it was
        [TestCase(0x0C, 0x8C, 0x8C)]    // B, H, disabled      -> as it was
        public void Reset_DisablesTheTransmitterAndKeepsTheRestOfItsStatus(int written, int before, int after)
        {
            _mfp.WriteByte(Tsr, (byte)written);
            Assert.That(_mfp.ReadByte(Tsr), Is.EqualTo((byte)before), "before the reset");

            _mfp.Reset();

            Assert.That(_mfp.ReadByte(Tsr), Is.EqualTo((byte)after), "after the reset");
        }

        /// <summary>
        /// After a reset the upper four bits of the vector register are 0 and the unused bits read as zero (Figure
        /// 3-2, page 3-2), so a channel gives its bare channel number as vector. For the S bit the data sheet gives
        /// two values (cleared in Figure 3-2, set by the "$0F" of section 2.2.3, page 2-8); the chip uses the
        /// figure's, and this test holds that choice.
        /// </summary>
        [Test]
        public void Reset_ClearsTheVectorRegister()
        {
            _mfp.WriteByte(Vr, 0xF8);

            _mfp.Reset();

            Assert.That(_mfp.ReadByte(Vr), Is.EqualTo((byte)0x00));
            _mfp.WriteByte(Ierb, 0x20);
            _mfp.WriteByte(Imrb, 0x20);
            _mfp.TriggerTimerCInterrupt();
            Assert.That(_mfp.GetInterruptVector(), Is.EqualTo((byte)0x05));
        }
    }
}
