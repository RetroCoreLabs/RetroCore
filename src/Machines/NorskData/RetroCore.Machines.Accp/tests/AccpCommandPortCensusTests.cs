//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;
using RetroCore.Machines.Accp.Devices;
using NUnit.Framework;

namespace RetroCore.Machines.Accp.Tests
{
    /// <summary>
    /// Runtime census of everything the firmware writes to the command port at
    /// <c>0x220000</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A static sweep of the ROM finds 52 immediate-write sites
    /// (<c>33fc &lt;imm&gt; 00220000</c>) and tells you what EXISTS. This tells you what
    /// RUNS: which command words actually execute during a boot, in what order, and how
    /// often. The two together are what is needed to name the codes.
    /// </para>
    /// <para>
    /// <b>Why draining in slices.</b> The stub's log is a ring of
    /// <see cref="AccpLoggingStub.DefaultLogDepth"/> entries, and a boot puts millions of
    /// accesses through this window — the port is polled like a bit-banged serial line,
    /// so reads vastly outnumber writes. A single end-of-run snapshot would show only the
    /// last few thousand accesses and silently look like a complete census. So the run is
    /// sliced and the log drained after each slice.
    /// </para>
    /// <para>
    /// <b>And why the loss check is not optional.</b> <see cref="AccpStubAccess.Sequence"/>
    /// is monotonic across the whole run, so comparing the stub's
    /// <see cref="AccpLoggingStub.AccessCount"/> against the highest sequence already
    /// drained says exactly how many accesses fell out of the ring between drains. A
    /// census that quietly dropped entries would be worse than none, because it would be
    /// used to argue that a code never executes.
    /// </para>
    /// <para>
    /// Writes arrive byte-at-a-time: the firmware uses <c>move.w #imm,(0x220000).l</c>,
    /// which on a big-endian 68000 is a write of the high byte to <c>0x220000</c> then the
    /// low byte to <c>0x220001</c>. They are paired back into words here.
    /// </para>
    /// </remarks>
    [TestFixture]
    public sealed class AccpCommandPortCensusTests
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

        /// <summary>Instructions per slice between log drains.</summary>
        /// <remarks>
        /// <para>
        /// Sized from a measured rate, not guessed. A first attempt used 100,000 and lost
        /// 6,128,148 of 6,965,052 accesses: the firmware polls this port at roughly
        /// <b>0.65 accesses per instruction</b>, so a 100k slice produces ~65,000
        /// accesses against a ring of
        /// <see cref="AccpLoggingStub.DefaultLogDepth"/> = 8192 and overruns it eightfold.
        /// </para>
        /// <para>
        /// 4,000 instructions gives ~2,600 accesses per slice at that rate, comfortably
        /// inside the ring even where a tight poll loop runs hotter than average. The
        /// loss counter below is what proves it, run by run.
        /// </para>
        /// </remarks>
        private const int SliceInstructions = 4_000;

        /// <summary>Total instruction budget for the boot being censused.</summary>
        private const long Budget = 260_000_000L;

        /// <summary>
        /// Produces the census. Diagnostic: passes unconditionally, exists for its output.
        /// </summary>
        /// <param name="cpuClass">
        /// 0 = no signature matrix at all (the historical baseline: the command port is
        /// unmodelled, reads return a constant, the firmware derives class 3). 1/2/3 load
        /// a matrix via <see cref="AccpSignatureMatrix.ReadsForCpuClass"/> so the builder
        /// path at 0x7D26 actually runs.
        /// </param>
        /// <remarks>
        /// The class-parameterised runs exist to answer a specific question: three words —
        /// <c>0x300F</c>, <c>0x4016</c> and <c>0x8013</c> — execute exactly ONCE per boot in
        /// the baseline. If they belong to the signature-matrix builder, loading a matrix
        /// should change their count or their position in the order. If they do not move,
        /// they are not the builder.
        /// </remarks>
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void Diag_CommandPortWriteCensus(int cpuClass)
        {
            AccpMachineConfig config = new AccpMachineConfig();
            if (cpuClass != 0)
            {
                config.SignatureMatrixReads = AccpSignatureMatrix.ReadsForCpuClass(cpuClass);
            }

            AccpMachine machine = new AccpMachine(config);

            TestContext.Out.WriteLine(cpuClass == 0
                ? "signature matrix     : NONE (baseline, unmodelled command port)"
                : $"signature matrix     : ReadsForCpuClass({cpuClass})");

            AccpLoggingStub? port = machine.FindStub("CMD-22");
            Assert.That(port, Is.Not.Null,
                        "the 0x220000 stub must exist or there is nothing to census");

            // Ordered list of every word written, and a first-appearance-ordered tally.
            List<ushort> ordered = new List<ushort>();
            List<ushort> distinct = new List<ushort>();
            Dictionary<ushort, int> counts = new Dictionary<ushort, int>();

            // Half-written word carried across a drain boundary: the high byte can land
            // in one slice and the low byte in the next.
            bool havePendingHigh = false;
            byte pendingHigh = 0;

            long drainedThrough = 0;   // highest sequence already consumed
            long lost = 0;             // accesses that fell out of the ring
            long totalWriteBytes = 0;

            long executed = 0;
            while (executed < Budget)
            {
                long ran = machine.Run(SliceInstructions);
                if (ran == 0) break;
                executed += ran;

                AccpStubAccess[] batch = port!.Snapshot();

                // Anything between what we last drained and the oldest entry still in
                // the ring is gone. Count it instead of pretending it never happened.
                long oldestHeld = batch.Length > 0 ? batch[0].Sequence : port.AccessCount;
                if (oldestHeld > drainedThrough + 1)
                {
                    lost += oldestHeld - (drainedThrough + 1);
                }

                for (int i = 0; i < batch.Length; i++)
                {
                    if (batch[i].Sequence <= drainedThrough) continue;      // already seen
                    if (batch[i].Direction != AccpStubDirection.Write) continue;

                    totalWriteBytes++;

                    if ((batch[i].Address & 1) == 0)
                    {
                        // High byte of a word write.
                        pendingHigh = batch[i].Value;
                        havePendingHigh = true;
                    }
                    else if (havePendingHigh)
                    {
                        ushort word = (ushort)((pendingHigh << 8) | batch[i].Value);
                        havePendingHigh = false;

                        ordered.Add(word);
                        if (!counts.ContainsKey(word))
                        {
                            counts[word] = 1;
                            distinct.Add(word);
                        }
                        else
                        {
                            counts[word] = counts[word] + 1;
                        }
                    }
                }

                if (batch.Length > 0) drainedThrough = batch[batch.Length - 1].Sequence;
                if (machine.ConsoleText.Contains("ACCP:")) break;           // reached the prompt
            }

            TestContext.Out.WriteLine("=== 0x220000 command-port write census ===");
            TestContext.Out.WriteLine($"instructions run        : {executed:N0}");
            TestContext.Out.WriteLine($"total port accesses     : {port!.AccessCount:N0}");
            TestContext.Out.WriteLine($"write bytes captured    : {totalWriteBytes:N0}");
            TestContext.Out.WriteLine($"words reconstructed     : {ordered.Count:N0}");
            TestContext.Out.WriteLine($"distinct words          : {distinct.Count}");
            TestContext.Out.WriteLine($"accesses LOST from ring : {lost:N0}"
                                      + (lost == 0 ? "   (census is complete)"
                                                   : "   *** CENSUS INCOMPLETE ***"));
            TestContext.Out.WriteLine($"reached prompt          : {machine.ConsoleText.Contains("ACCP:")}");
            TestContext.Out.WriteLine("");

            TestContext.Out.WriteLine("--- distinct words, in order of first appearance ---");
            for (int i = 0; i < distinct.Count; i++)
            {
                ushort w = distinct[i];
                TestContext.Out.WriteLine($"  0x{w:X4}   x{counts[w],-8}");
            }

            // The three once-per-boot words, called out explicitly with their position in
            // the word stream so a change of ORDER shows up as well as a change of COUNT.
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("--- once-per-boot candidates (count and first index) ---");
            ushort[] watched = { 0x300F, 0x4016, 0x8013 };
            for (int w = 0; w < watched.Length; w++)
            {
                int firstIndex = -1;
                for (int i = 0; i < ordered.Count; i++)
                {
                    if (ordered[i] == watched[w]) { firstIndex = i; break; }
                }
                int count = counts.ContainsKey(watched[w]) ? counts[watched[w]] : 0;
                TestContext.Out.WriteLine($"  0x{watched[w]:X4}   count={count,-6} firstWordIndex={firstIndex}");
            }

            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("--- execution order, run-length encoded ---");
            StringBuilder sb = new StringBuilder();
            int shown = 0;
            for (int i = 0; i < ordered.Count && shown < 400;)
            {
                int run = 1;
                while (i + run < ordered.Count && ordered[i + run] == ordered[i]) run++;
                sb.Append(run > 1 ? $"{ordered[i]:X4}x{run} " : $"{ordered[i]:X4} ");
                i += run;
                shown++;
                if (shown % 12 == 0) sb.Append('\n');
            }
            TestContext.Out.WriteLine(sb.ToString());
            if (shown >= 400) TestContext.Out.WriteLine("(truncated at 400 runs)");

            // ---- transaction structure -------------------------------------------
            // The order above shows a clear frame: something opens, then a long run of
            // the 0x0010/0x000F clock pair, then something closes. Counting the clock
            // pairs per transaction says how many bits each transaction shifts, which
            // is the number that would tie this port to a specific register width.
            const ushort ClockHigh = 0x0010;
            const ushort ClockLow = 0x000F;

            Dictionary<int, int> pairHistogram = new Dictionary<int, int>();
            List<string> firstFrames = new List<string>();

            int idx = 0;
            while (idx < ordered.Count)
            {
                // Skip to the start of a clock run.
                if (!(ordered[idx] == ClockHigh && idx + 1 < ordered.Count && ordered[idx + 1] == ClockLow))
                {
                    idx++;
                    continue;
                }

                ushort opener = idx > 0 ? ordered[idx - 1] : (ushort)0xFFFF;

                int pairs = 0;
                while (idx + 1 < ordered.Count && ordered[idx] == ClockHigh && ordered[idx + 1] == ClockLow)
                {
                    pairs++;
                    idx += 2;
                }

                ushort closer = idx < ordered.Count ? ordered[idx] : (ushort)0xFFFF;

                if (!pairHistogram.ContainsKey(pairs)) pairHistogram[pairs] = 1;
                else pairHistogram[pairs] = pairHistogram[pairs] + 1;

                if (firstFrames.Count < 8)
                {
                    firstFrames.Add($"opener=0x{opener:X4}  clockPairs={pairs}  closer=0x{closer:X4}");
                }
            }

            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("--- transaction structure ---");
            for (int i = 0; i < firstFrames.Count; i++) TestContext.Out.WriteLine("  " + firstFrames[i]);

            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("--- clock-pairs-per-transaction histogram ---");
            List<int> widths = new List<int>(pairHistogram.Keys);
            widths.Sort();
            for (int i = 0; i < widths.Count; i++)
            {
                TestContext.Out.WriteLine($"  {widths[i],6} pairs  x{pairHistogram[widths[i]]}");
            }

            Assert.Pass();
        }
    }
}
