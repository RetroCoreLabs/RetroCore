//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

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
