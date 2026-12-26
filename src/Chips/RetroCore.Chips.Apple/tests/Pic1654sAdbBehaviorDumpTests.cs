//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using NUnit.Framework;
using RetroCore.Chips.Apple.Tests.Harness;

namespace RetroCore.Chips.Apple.Tests
{
    /// <summary>
    /// [Explicit] diagnostics that dump the REAL firmware's host-pin behaviour (via the
    /// LLE reference) for scripted newaction sequences. Used to learn the transceiver's
    /// actual handshake EMPIRICALLY — the ground truth the pin-level HLE must reproduce —
    /// instead of guessing it from the disassembly.
    /// </summary>
    [TestFixture]
    [Explicit]
    public class Pic1654sAdbBehaviorDumpTests
    {
        /// <summary>
        /// Dump the firmware's reaction to each step of a newaction sequence: the CB1
        /// edge count, the bytes it shifts OUT, the IRQ transitions, and the raw trace.
        /// </summary>
        [Test]
        public void Dump_FirmwareResponse_ToNewActionSequence()
        {
            byte[]? firmware = TestFirmware.LoadAdbModemOrNull();
            if (firmware == null)
            {
                Assert.Ignore("firmware absent");
            }

            // newaction values to walk through. Reset saves previous=0x03, so start at 3
            // (idle, no change) then step through the other phases.
            byte[] sequence = { 0x03, 0x01, 0x02, 0x00, 0x01, 0x03 };

            Pic1654sAdbTransceiver dut = new Pic1654sAdbTransceiver(new RetroCore.SystemBus.SystemBus(), firmware!);
            AdbCrossValidationHarness harness = new AdbCrossValidationHarness(dut);

            int prevCount = 0;
            for (int i = 0; i < sequence.Length; i++)
            {
                harness.WriteNewAction(sequence[i]);
                harness.TickFor(4000);

                int newCount = harness.Trace.Count;
                int stepEvents = newCount - prevCount;
                int risingEdges = harness.Trace.CountClockRisingEdges();
                byte[] bytesOut = harness.Trace.DecodeShiftedOutBytes();
                TestContext.Out.WriteLine($"--- newaction=0x{sequence[i]:X1}: +{stepEvents} events (total {newCount}), CB1 rising total={risingEdges}, bytesOut so far=[{Hex(bytesOut)}]");
                prevCount = newCount;
            }

            TestContext.Out.WriteLine("=== full trace ===");
            TestContext.Out.WriteLine(harness.Trace.Dump());
            Assert.Pass("firmware behaviour dumped");
        }

        private static string Hex(byte[] bytes)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < bytes.Length; i++)
            {
                if (i != 0)
                {
                    sb.Append(' ');
                }
                sb.Append(bytes[i].ToString("X2"));
            }
            return sb.ToString();
        }
    }
}
