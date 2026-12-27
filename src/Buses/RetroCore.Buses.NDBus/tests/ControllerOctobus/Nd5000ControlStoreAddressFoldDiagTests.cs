//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.NDBus;

namespace RetroCore.Machines.ND100.Tests.ControllerOctobus
{
    /// <summary>
    /// Diagnostic: dumps the control-store link's own operation trace for the real firmware CS
    /// load, to find where a microword ADDRESS is being taken as microword DATA.
    /// </summary>
    /// <remarks>
    /// <para><b>The defect this is chasing</b></para>
    /// <c>Nd5000StartMicroprogramMeasurementTests.StartMicroprogram_ResultWord_MeasuredWithALiveCpu</c>
    /// fails on its staleness guard with the low half of microword <c>0x3FF0</c> reading
    /// <c>0x000000003FF10000</c>. That is the ADDRESS <c>0x3FF1</c> - the neighbouring
    /// microword's own address - sitting in halfword slot 6 of <c>0x3FF0</c>'s data. So an address
    /// word is being consumed as a data word somewhere in the staging or commit path.
    ///
    /// <para><b>Why a trace and not a counter</b></para>
    /// The link already exposes commit counters (<c>CommitsFromLatch</c>, <c>CommitsFromStaging</c>,
    /// <c>CommitsFromRing</c>), and they cannot answer this: they say how many commits happened and
    /// from which buffer, never WHICH WORD was taken for what. The ordered
    /// <c>STAGE0</c> / <c>ADDRESS</c> / <c>SHIFT</c> / <c>EXTRA</c> / <c>GATE-OFF</c> /
    /// <c>MIR-SHORT</c> record is the thing that names it. This follows the project rule that when
    /// the question is "what happened at X", the bytes get decoded in order rather than searched.
    ///
    /// <para><b>This fixture asserts almost nothing on purpose</b></para>
    /// It is an instrument, not a gate. It asserts only that the trace is non-empty - if it were
    /// empty the dump below would be silence, and silence reads exactly like "nothing went wrong".
    /// The measurement guard that must stay red until the defect is fixed lives in the other
    /// fixture; do not move it here and do not relax it.
    /// </remarks>
    [TestFixture]
    [Category("Slow")]
    public sealed class Nd5000ControlStoreAddressFoldDiagTests
    {
        /// <summary>
        /// Runs the firmware with the control-store link's trace on and writes the ordered record
        /// of every staged word, address word and commit to the test output.
        /// </summary>
        [Test]
        public void ControlStoreLoad_TraceInOrder_ShowsWhichWordBecomesTheAddress()
        {
            OctobusND5000Station station = new OctobusND5000Station();
            Nd5000AccpAttachment accp = Nd5000AccpAttachment.Create(station);

            var link = accp.Machine.ControlStoreLink;
            Assert.That(link, Is.Not.Null,
                "no control-store link on this machine - the config did not attach a sink, so this "
                + "run cannot say anything about the load path");

            // ON BEFORE THE FIRST CLOCK. The load happens early in the boot, so enabling the trace
            // after Run() would miss precisely the words in question.
            link!.TraceEnabled = true;

            // The default cap of 400 keeps the FIRST 400 entries and then stops recording, so a cap
            // that is too low does not truncate the tail - it silently ends the trace before the
            // interesting part and looks like "the firmware stopped doing anything".
            // 20000 was NOT enough and the run proved it: the cap was reached, so the trace held
            // only the selftest and the first sample-pattern commits, and the sequential load that
            // decides the FINAL stored contents was missing entirely. A load of 16384 microwords is
            // roughly ten trace lines each.
            link.TraceLimit = 400000;

            // Same budget and shape as the measurement fixture, so the two are comparable.
            long total = 0;
            const long Budget = 120_000_000;
            while (total < Budget)
            {
                long ran = accp.Machine.Run(1024 * 1024);
                if (ran == 0)
                {
                    break;
                }
                total += ran;
            }

            TestContext.Out.WriteLine($"cycles run       : {total}");
            TestContext.Out.WriteLine($"microwords loaded: {accp.Sink.WordsWritten}");
            TestContext.Out.WriteLine($"trace entries    : {link.Trace.Count} (cap {link.TraceLimit})");
            TestContext.Out.WriteLine($"commits          : latch={link.CommitsFromLatch} "
                + $"staging={link.CommitsFromStaging} ring={link.CommitsFromRing}");

            // The stored words, so the trace can be read against what actually landed.
            for (int a = 0; a < RetroCore.CPU.Microcode.ND5000UC.ControlStore.WordCount; a++)
            {
                if (accp.Sink.TryReadWord(a, out ulong hi, out ulong lo))
                {
                    TestContext.Out.WriteLine($"microword 0x{a:X4} = {hi:X16} {lo:X16}");
                }
            }

            TestContext.Out.WriteLine("--- link trace, in order ---");
            for (int i = 0; i < link.Trace.Count; i++)
            {
                TestContext.Out.WriteLine($"{i,5}: {link.Trace[i]}");
            }

            Assert.That(link.Trace, Is.Not.Empty,
                "the trace is empty - either TraceEnabled did not take effect or the firmware never "
                + "touched the link, and an empty dump must not be read as a clean load");
        }
    }
}
