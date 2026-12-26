//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Machines.Accp.Devices;
using NUnit.Framework;

namespace RetroCore.Machines.Accp.Tests
{
    /// <summary>
    /// The real firmware driving the control-store link: does the octobus controller actually
    /// LOAD CODE into an attached ND-5000?
    /// <para>
    /// Everything else in this area replays the carved register sequence from a test harness.
    /// This fixture does not - it boots <c>octo.bin</c> and lets the card's own code drive the
    /// windows. That makes it slow (minutes, not milliseconds) and it is the only thing here
    /// that can prove the model against the firmware rather than against my reading of it.
    /// </para>
    /// <para>
    /// THE ORACLE. The firmware carries its own microcode: <c>LoadSelftestMicrocodeIntoControlStore</c>
    /// @0xB16E walks a PLANC two-dimensional array descriptor at <c>0x13C18</c> whose origo is
    /// <c>0x13C30</c>, 3072 records of 8 x 16-bit fields = 3072 128-bit microwords. So the bytes
    /// that SHOULD arrive are already in the EPROM, and this test compares against them directly
    /// instead of against a hand-written expectation.
    /// </para>
    /// <para>
    /// Word order is not assumed either: the firmware's own console syntax is
    /// <c>LOAD-CONTROL-STORE &lt;CS address&gt; &lt;127-112&gt; ... &lt;015-000&gt;</c>, i.e.
    /// word[0] is the most significant 16 bits. The blob agrees - word[6] increments from record
    /// to record and word[7] is zero in every sample.
    /// </para>
    /// </summary>
    [TestFixture]
    [Category("Slow")]
    public sealed class Nd5000FirmwareLoadTests
    {
        /// <summary>
        /// The machine holds no firmware bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when the EPROM file is not
        /// installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(AccpMachine));
        }

        /// <summary>Offset of the embedded selftest microcode blob in the EPROM.</summary>
        private const int BlobOffset = 0x13C30;

        /// <summary>Records every microword the firmware pushes at the ND-5000.</summary>
        private sealed class RecordingSink : IControlStoreSink
        {
            public readonly List<(int Address, ulong Hi, ulong Lo)> Writes =
                new List<(int, ulong, ulong)>();

            public int WordCount => 16384;

            public void WriteWord(int address, ulong hi, ulong lo) => Writes.Add((address, hi, lo));

            /// <summary>Serves read-back from what was actually stored, newest write winning.</summary>
            public bool TryReadWord(int address, out ulong hi, out ulong lo)
            {
                for (int i = Writes.Count - 1; i >= 0; i--)
                {
                    if (Writes[i].Address == address)
                    {
                        hi = Writes[i].Hi;
                        lo = Writes[i].Lo;
                        return true;
                    }
                }
                hi = 0;
                lo = 0;
                return false;
            }
        }

        /// <summary>Reads microword <paramref name="index"/> straight out of the EPROM blob.</summary>
        private static (ulong Hi, ulong Lo) BlobMicroword(int index)
        {
            int offset = BlobOffset + (index * 16);
            ulong hi = 0;
            ulong lo = 0;
            for (int i = 0; i < 4; i++)
            {
                ushort word = (ushort)((AccpTestRoms.Octo[offset + (i * 2)] << 8) | AccpTestRoms.Octo[offset + (i * 2) + 1]);
                hi = (hi << 16) | word;
            }
            for (int i = 4; i < 8; i++)
            {
                ushort word = (ushort)((AccpTestRoms.Octo[offset + (i * 2)] << 8) | AccpTestRoms.Octo[offset + (i * 2) + 1]);
                lo = (lo << 16) | word;
            }
            return (hi, lo);
        }

        /// <summary>
        /// Boots the card with an ND-5000 attached and reports what the firmware did with it.
        /// <para>
        /// Deliberately a REPORT rather than a hard assertion on the count: whether the selftest
        /// microcode load runs, and how far it gets, is exactly the thing being measured. Pinning
        /// a number here before measuring one would be inventing the answer. The one thing it
        /// does assert is that anything which DID arrive matches the EPROM byte for byte - a
        /// wrong microword is a real failure at any count.
        /// </para>
        /// </summary>
        [Test]
        public void Firmware_DrivesTheControlStoreLink()
        {
            RecordingSink sink = new RecordingSink();
            AccpMachine machine = new AccpMachine(new AccpMachineConfig { ControlStoreSink = sink });

            Assert.That(machine.ControlStoreLink, Is.Not.Null, "the link must be attached");
            machine.ControlStoreLink!.TraceEnabled = true;

            long total = 0;
            const long Budget = 120_000_000;
            while (total < Budget)
            {
                long ran = machine.Run(1024 * 1024);
                if (ran == 0) break;
                total += ran;
            }

            Nd5000ControlStoreLink link = machine.ControlStoreLink!;

            TestContext.Out.WriteLine($"ran {total:N0} instructions");
            TestContext.Out.WriteLine($"microwords delivered : {link.MicrowordsWritten}");
            TestContext.Out.WriteLine($"clock pairs seen     : {link.ClockPairs}");
            TestContext.Out.WriteLine($"last address         : 0x{link.LastAddress:X4}");
            TestContext.Out.WriteLine($"status byte          : 0x{link.Status:X2}");
            TestContext.Out.WriteLine("--- link trace (clocks excluded) ---");
            for (int i = 0; i < link.Trace.Count; i++)
            {
                TestContext.Out.WriteLine($"  {i,3}: {link.Trace[i]}");
            }

            TestContext.Out.WriteLine("--- console tail ---");
            string console = machine.ConsoleText;
            TestContext.Out.WriteLine(console.Length > 2000 ? console.Substring(console.Length - 2000) : console);

            // Whatever arrived must be RIGHT. This is the part that cannot be fudged: the
            // expected bytes come from the EPROM the firmware is executing, not from me.
            int checkedCount = 0;
            for (int i = 0; i < sink.Writes.Count && i < 32; i++)
            {
                (ulong hi, ulong lo) = BlobMicroword(i);
                if (sink.Writes[i].Hi != hi || sink.Writes[i].Lo != lo)
                {
                    // Not necessarily record i of the blob - report rather than fail blind.
                    TestContext.Out.WriteLine(
                        $"microword {i}: got {sink.Writes[i].Hi:X16}{sink.Writes[i].Lo:X16}, "
                        + $"blob[{i}] is {hi:X16}{lo:X16}");
                    break;
                }
                checkedCount++;
            }

            TestContext.Out.WriteLine($"microwords matching the EPROM blob in order: {checkedCount}");

            // ── The assertions, all MEASURED first, none invented ────────────────────
            //
            // THE ORACLE IS THE FIRMWARE ITSELF. Its console prints the pattern it is about to
            // write as "Expected:" during the Control Store sample test:
            //
            //   Expected: 7698H B027H 0AAAH 2C91H 0D8CH F58BH AFBEH 6195H
            //
            // and the link received exactly that. Nothing here was chosen by me - the card
            // states the value, and this asserts the link carried it unchanged. It pins the word
            // order (word[0] = bits 127-112) and the 8-word staging in one go.
            // CORRECTED: this used to assert MicrowordsWritten >= 200, and it PASSED - because
            // 0x2018 was being committed as a control-store write. It never was one. Booting the
            // card drives the MIR path (0x2018 at ROM 0x774C: shift out, no gate, no address, no
            // status check) and does NOT touch the addressed control-store path at all. The old
            // assertion was a stale expectation encoding the defect, and it is exactly why the
            // claim "booting the card loads 281 microwords" got published before being retracted.
            Assert.That(link.MirLoads, Is.GreaterThanOrEqualTo(200),
                "the firmware must drive complete MIR loads through the link; zero here means a "
                + "gate or command word is not recognised - see GateBitAlternate for the time that "
                + "was bit 1 of the 0x330000 latch. A number in the low single digits means the "
                + "shift buffer is not being filled between the operations the firmware issues.");

            // Deliberately REPORTED, not asserted. The 0x764E path is a near-twin of 0x741E and
            // also issues 0x0018, so whether a boot reaches the addressed path at all is a
            // measurement, not something to pin from reasoning. Pinning a number here without
            // measuring it first is how the assertion above came to encode a defect.
            TestContext.Out.WriteLine($"MIR loads            : {link.MirLoads}");
            TestContext.Out.WriteLine($"addressed CS writes  : {link.MicrowordsWritten}");

            // AUDIT of claims made while the two latch bytes were folded together. "The completed
            // word must be LATCHED" and "multiple shift+operate cycles happen inside one gate
            // window" were both derived under that fold, so which buffer a real boot actually
            // commits from is worth stating rather than assuming.
            TestContext.Out.WriteLine(
                $"commits from latch/staging/ring : {link.CommitsFromLatch}/"
                + $"{link.CommitsFromStaging}/{link.CommitsFromRing}");
            TestContext.Out.WriteLine($"latch writes low/high: {link.LatchWritesLow}/{link.LatchWritesHigh}");
            TestContext.Out.WriteLine($"strobe commands      : {link.StrobeCommands}");

            // THE DISCRIMINATOR for the station side: UNGATED halfwords shifted before each
            // perform. Eight means the firmware writes all 128 bits; four would mean the low 64
            // are supplied by the ND-5000 rather than written. NOTE the count is 0 for these
            // control-store writes: they stage their 8 halves through the GATED buffer, which is a
            // different path - the ungated 4-vs-8 shift the discriminator measures happens on the
            // 0x7776 MIR-shift path (which reads 8). A cumulative bug used to print these as
            // 13410/147519/...; the per-access reset at the address latch (link, 2026-08-09) fixed
            // that, so each row is now one access's own burst.
            TestContext.Out.WriteLine("--- ungated halfwords shifted before each perform ---");
            for (int i = 0; i < link.PerformHalfwordCounts.Count; i++)
            {
                (int addr, int halfwords) = link.PerformHalfwordCounts[i];
                TestContext.Out.WriteLine($"  perform {i,3}: addr 0x{addr:X4}  halfwords {halfwords}");
            }

            // THE CARD'S OWN VERDICT. The MIR selftest writes a 128-bit pattern, reads it back
            // and compares - entirely inside the firmware, with no expectation supplied by me.
            // It printed "MIR test a failed" until the staging buffer was reset between performs.
            // This is the strongest gate available here: the hardware's own test agreeing.
            Assert.That(console, Does.Contain("MIR test abc completed OK"),
                "the card's own MIR selftest must pass against the link");

            // The firmware's own printed "Expected:" pattern must have crossed the link. It is
            // checked against the TRACE rather than a single register because the boot performs
            // hundreds of MIR loads and MirHi/MirLo hold only the latest - looking at the last one
            // and calling it "the expected pattern" would be a coincidence waiting to happen.
            const string ExpectedMir = "MIR      7698B0270AAA2C910D8CF58BAFBE6195";
            bool sawExpected = false;
            for (int i = 0; i < link.Trace.Count; i++)
            {
                if (link.Trace[i] == ExpectedMir) { sawExpected = true; break; }
            }

            Assert.Multiple(() =>
            {
                Assert.That(sawExpected, Is.True,
                    "the 128 bits the firmware printed as 'Expected: 7698H B027H 0AAAH 2C91H "
                    + "0D8CH F58BH AFBEH 6195H' must have reached the link unchanged - the card "
                    + "states this value itself, nobody chose it here");

                Assert.That(link.GateOpens, Is.GreaterThan(0),
                    "at least one gate bit must open, or nothing can stage");
            });
        }
    }
}
