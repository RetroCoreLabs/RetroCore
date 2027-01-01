//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using NUnit.Framework;
using RetroCore.Chips.Apple.Tests.Harness;

namespace RetroCore.Chips.Apple.Tests
{
    /// <summary>
    /// Phase-2 tests for the LLE reference (<see cref="Pic1654sAdbTransceiver"/>): confirm
    /// the REAL 342S0440-B firmware actually loads and executes on our PIC1654S core and
    /// drives its host pins. These establish the reference is trustworthy before any HLE is
    /// validated against it. They <c>Assert.Ignore</c> when the (gitignored) firmware ROM
    /// is absent.
    /// </summary>
    [TestFixture]
    public class Pic1654sAdbTransceiverTests
    {
        private static Pic1654sAdbTransceiver CreateOrIgnore()
        {
            byte[]? firmware = TestFirmware.LoadAdbModemOrNull();
            if (firmware == null)
            {
                Assert.Ignore("ADB-modem firmware " + TestFirmware.AdbModemFileName +
                    " not present in the test output (gitignored, Apple copyright) — skipping LLE cross-validation.");
            }

            return new Pic1654sAdbTransceiver(new RetroCore.SystemBus.SystemBus(), firmware!);
        }

        /// <summary>The firmware image is the expected size and loads into the 512-word PIC ROM.</summary>
        [Test]
        public void Firmware_Loads_Into_512WordProgram()
        {
            byte[]? firmware = TestFirmware.LoadAdbModemOrNull();
            if (firmware == null)
            {
                Assert.Ignore("firmware absent");
            }
            Assert.That(firmware!.Length, Is.EqualTo(TestFirmware.AdbModemSizeBytes));

            Pic1654sAdbTransceiver dut = new Pic1654sAdbTransceiver(new RetroCore.SystemBus.SystemBus(), firmware);
            Assert.That(dut.Cpu.ProgramWordCount, Is.EqualTo(512), "PIC1654S has 512 program words");
        }

        /// <summary>
        /// From reset, the firmware runs and DRIVES its host output pins (it writes PORTA/PORTB
        /// every main-loop pass) — proving the real code executes on our core, not a lockup.
        /// </summary>
        [Test]
        public void Firmware_RunsFromReset_AndDrivesOutputPins()
        {
            Pic1654sAdbTransceiver dut = CreateOrIgnore();
            AdbCrossValidationHarness harness = new AdbCrossValidationHarness(dut);

            // Start in a "newaction differs from the firmware's saved previous (0x03)" state
            // so the main loop dispatches; run enough instructions to leave reset/RAM-clear.
            harness.WriteNewAction(0x00);
            harness.TickFor(20000);

            Assert.That(harness.Trace.Count, Is.GreaterThan(0),
                "the firmware should have driven its output pins at least once");

            // What the program does here, exactly. The reset starts it at its last word, 1FFh, so the
            // instruction with number 2 is the one at 001h, MOVWF 5 with FBh (line released), and number
            // 4 the one at 003h, MOVWF 6 with FFh (clock and data high, no interrupt).
            IReadOnlyList<PinEvent> events = harness.Trace.Events;
            Assert.That(events[0].ToString(), Is.EqualTo("t2 AdbOut=1"));
            Assert.That(events[1].ToString(), Is.EqualTo("t4 Cb1=1"));
            Assert.That(events[2].ToString(), Is.EqualTo("t4 Cb2Out=1"));
            Assert.That(events[3].ToString(), Is.EqualTo("t4 Irq=0"));

            // The host's state is 0, "here is a command", and its data line is low, so the program clocks
            // in eight 0 bits: command 00h, a reset of the bus. Eight clock pulses, then the line is held
            // low for 1221 instructions (1826 cycles, 3.98 ms at 459 000 cycles a second; Apple's Table
            // 8-14 asks for 3 ms at least). The host still shows state 0, so the same follows again.
            const int FirstRound = 4;
            const int EventsInARound = 18;   // eight falls and eight rises of the clock, the line low and high
            const int ResetInstructions = 1221;
            Assert.That(harness.Trace.Count, Is.EqualTo(255), "four at the start, 13 whole rounds and 17 of the 14th");
            for (int round = 0; round < 13; round++)
            {
                int first = FirstRound + round * EventsInARound;
                for (int pulse = 0; pulse < 8; pulse++)
                {
                    PinEvent fall = events[first + 2 * pulse];
                    PinEvent rise = events[first + 2 * pulse + 1];
                    Assert.That(fall.Pin, Is.EqualTo(TransceiverPin.Cb1), "round " + round + ", pulse " + pulse);
                    Assert.That(fall.Level, Is.False, "round " + round + ", pulse " + pulse);
                    Assert.That(rise.Pin, Is.EqualTo(TransceiverPin.Cb1), "round " + round + ", pulse " + pulse);
                    Assert.That(rise.Level, Is.True, "round " + round + ", pulse " + pulse);
                }
                PinEvent low = events[first + 16];
                PinEvent high = events[first + 17];
                Assert.That(low.Pin, Is.EqualTo(TransceiverPin.AdbOut), "round " + round);
                Assert.That(low.Level, Is.False, "round " + round + ": the line is pulled low");
                Assert.That(high.Pin, Is.EqualTo(TransceiverPin.AdbOut), "round " + round);
                Assert.That(high.Level, Is.True, "round " + round + ": the line is let go");
                Assert.That(high.Tick - low.Tick, Is.EqualTo(ResetInstructions), "round " + round + ": the length of the reset pulse");
            }
        }

        /// <summary>
        /// A newaction change is observed by the firmware and produces a deterministic output
        /// response (the same run twice yields the same trace) — the determinism the
        /// cross-validation relies on.
        /// </summary>
        [Test]
        public void Firmware_IsDeterministic_ForSameInputSequence()
        {
            PinTrace first = RunNewActionSequence();
            PinTrace second = RunNewActionSequence();

            Assert.That(PinTrace.FirstLogicalDivergence(first, second), Is.EqualTo(-1),
                "the real firmware must be deterministic for identical inputs (first: " +
                first.Dump().Substring(0, System.Math.Min(120, first.Dump().Length)) + " ...)");

            // Two runs that are wrong in the same way are also equal, so the run is also compared with the
            // trace as it was read when this check was written, event by event with its instruction
            // number. State 3 is idle: nothing
            // but the four writes after the reset. At the change to state 1 the program pulls the
            // interrupt line (Irq=1) and clocks one byte of 0 bits to the host; at the change to state 2
            // it clocks one more. Each byte is eight clock pulses with the data line low.
            const string Wanted =
                "t2 AdbOut=1 t4 Cb1=1 t4 Cb2Out=1 t4 Irq=0 " +
                "t2037 Cb1=0 t2037 Irq=1 t2041 Cb2Out=0 t2044 Cb1=1 t2048 Cb1=0 t2055 Cb1=1 t2059 Cb1=0 t2066 Cb1=1 " +
                "t2070 Cb1=0 t2077 Cb1=1 t2081 Cb1=0 t2088 Cb1=1 t2092 Cb1=0 t2099 Cb1=1 t2103 Cb1=0 t2110 Cb1=1 " +
                "t2114 Cb1=0 t2121 Cb1=1 t2125 Cb2Out=1 " +
                "t4043 Cb1=0 t4047 Cb2Out=0 t4050 Cb1=1 t4054 Cb1=0 t4061 Cb1=1 t4065 Cb1=0 t4072 Cb1=1 " +
                "t4076 Cb1=0 t4083 Cb1=1 t4087 Cb1=0 t4094 Cb1=1 t4098 Cb1=0 t4105 Cb1=1 t4109 Cb1=0 t4116 Cb1=1 " +
                "t4120 Cb1=0 t4127 Cb1=1 t4131 Cb2Out=1";
            Assert.That(first.Dump(), Is.EqualTo(Wanted));
            Assert.That(second.Dump(), Is.EqualTo(Wanted));
        }

        /// <summary>
        /// The clock of the chip in the Macintosh and the cycles it gives.
        /// </summary>
        /// <remarks>
        /// 3.672 MHz: Apple, "Guide to the Macintosh Family Hardware", second edition, 1990, page 116 (the
        /// RBV chip of the Macintosh IIci), page 112 (the BBU chip of the Macintosh SE) and Figures 8-2 and
        /// 8-3, pages 293 and 294. Eight clocks for an instruction cycle: Microchip DS33013A, "1990 Data
        /// Book", page 4-47, note 1. The same page allows 4.0 MHz at most.
        /// </remarks>
        [Test]
        public void Clock_Is3672kHz_AndACycleIsEightClocks()
        {
            Assert.That(RetroCore.Chips.Apple.ADB.AppleADBModemPic.OscillatorHz, Is.EqualTo(3_672_000.0));
            Assert.That(RetroCore.Chips.Apple.ADB.AppleADBModemPic.InstructionCycleHz, Is.EqualTo(459_000.0));
            Assert.That(RetroCore.Chips.Apple.ADB.AppleADBModemPic.OscillatorHz, Is.LessThanOrEqualTo(4_000_000.0),
                "the data sheet's highest clock");
        }

        /// <summary>
        /// The chip is given instruction cycles, not instructions: an instruction that skips or jumps
        /// takes two of them (DS33013A, page 4-39), so after a time worth 1000 cycles the PIC has used 1000.
        /// </summary>
        [Test]
        public void Clock_GivesThePicCycles_NotInstructions()
        {
            byte[]? firmware = TestFirmware.LoadAdbModemOrNull();
            if (firmware == null)
            {
                Assert.Ignore("firmware absent");
            }
            RetroCore.Chips.Apple.ADB.ADBBus bus = new RetroCore.Chips.Apple.ADB.ADBBus();
            RetroCore.Chips.Apple.ADB.AppleADBModemPic chip = new RetroCore.Chips.Apple.ADB.AppleADBModemPic(
                new RetroCore.SystemBus.SystemBus(), bus, firmware!, picInstrPerHostTick: 0.25);

            for (int tick = 0; tick < 4000; tick++) chip.Clock(1);

            // One more when the last instruction took two cycles and only one was owed.
            Assert.That(chip.Pic.TotalCycles, Is.InRange(1000L, 1001L));
            // The program starts with a loop that clears its memory, full of jumps: fewer instructions
            // than cycles.
            Assert.That(chip.PicInstructionsExecuted, Is.LessThan(1000ul));

            // In one call: the same.
            RetroCore.Chips.Apple.ADB.AppleADBModemPic atOnce = new RetroCore.Chips.Apple.ADB.AppleADBModemPic(
                new RetroCore.SystemBus.SystemBus(), new RetroCore.Chips.Apple.ADB.ADBBus(), firmware!, picInstrPerHostTick: 0.25);
            atOnce.Clock(4000);
            Assert.That(atOnce.Pic.TotalCycles, Is.EqualTo(chip.Pic.TotalCycles));
            Assert.That(atOnce.PicInstructionsExecuted, Is.EqualTo(chip.PicInstructionsExecuted));
        }

        private static PinTrace RunNewActionSequence()
        {
            byte[]? firmware = TestFirmware.LoadAdbModemOrNull();
            if (firmware == null)
            {
                Assert.Ignore("firmware absent");
            }
            Pic1654sAdbTransceiver dut = new Pic1654sAdbTransceiver(new RetroCore.SystemBus.SystemBus(), firmware!);
            AdbCrossValidationHarness harness = new AdbCrossValidationHarness(dut);

            // A small scripted newaction sequence with run time between writes.
            harness.WriteNewAction(0x03);
            harness.TickFor(2000);
            harness.WriteNewAction(0x01);
            harness.TickFor(2000);
            harness.WriteNewAction(0x02);
            harness.TickFor(2000);
            return harness.Trace;
        }
    }
}
