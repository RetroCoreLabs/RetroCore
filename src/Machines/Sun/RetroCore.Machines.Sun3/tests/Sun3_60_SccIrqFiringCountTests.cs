//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Counts every chip-side <see cref="RetroCore.Chips.Zilog.SCC.Z8530.Z8530SCC.OnInterruptChanged"/>
    /// firing on both Sun-3/60 SCCs during a SunOS 4.1.1 boot, partitioned by
    /// boot phase (early boot up to instr 240 M; "dark window" 240 M -> 1.45 B;
    /// post-injection 1.45 B -> 1.55 B). Diagnostic for the keyboard-hangs-at-
    /// multi-user symptom. The IREG trace showed 13 IPL-6 edges total, all at
    /// instr ~230 M. This test answers: did the chip stop firing, or did the
    /// aggregator stop seeing edges?
    /// </summary>
    [TestFixture]
    public sealed class Sun3_60_SccIrqFiringCountTests
    {
        private static readonly string SunosImagePath = Path.Combine(
            TestContext.CurrentContext.TestDirectory,
            "..", "..", "..", "..", "test-fixtures", "HD0.sun360.sunos-4-1-1.img");

        private const long PreInjectInstructions = 1_450_000_000L;
        private const long PostInjectInstructions = 100_000_000L;
        private const long EarlyBootBoundary = 240_000_000L;
        private const int BatchSize = 4096;

        [Test]
        public void Sun3_60_SccIrqFiringCount_DuringSunosBoot()
        {
            string imagePath = Path.GetFullPath(SunosImagePath);
            if (!File.Exists(imagePath))
            {
                Assert.Ignore("SunOS 4.1.1 disk image not present at " + imagePath);
                return;
            }

            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            using Sun3TempDiskCopy disk = Sun3TempDiskCopy.Mount(machine, imagePath);

            // Counters partitioned by boot phase.
            int kbdRiseEarly = 0, kbdFallEarly = 0;
            int kbdRiseDark = 0, kbdFallDark = 0;
            int kbdRisePost = 0, kbdFallPost = 0;
            int conRiseEarly = 0, conFallEarly = 0;
            int conRiseDark = 0, conFallDark = 0;
            int conRisePost = 0, conFallPost = 0;
            long retired = 0;
            long lastKbdRiseInstr = -1, lastKbdFallInstr = -1;
            long lastConRiseInstr = -1, lastConFallInstr = -1;

            RetroCore.Chips.Zilog.SCC.Z8530.Z8530InterruptChanged kbdProbe =
                state =>
                {
                    if (retired < EarlyBootBoundary)
                    {
                        if (state) kbdRiseEarly++; else kbdFallEarly++;
                    }
                    else if (retired < PreInjectInstructions)
                    {
                        if (state) kbdRiseDark++; else kbdFallDark++;
                    }
                    else
                    {
                        if (state) kbdRisePost++; else kbdFallPost++;
                    }
                    if (state) lastKbdRiseInstr = retired;
                    else lastKbdFallInstr = retired;
                };

            RetroCore.Chips.Zilog.SCC.Z8530.Z8530InterruptChanged conProbe =
                state =>
                {
                    if (retired < EarlyBootBoundary)
                    {
                        if (state) conRiseEarly++; else conFallEarly++;
                    }
                    else if (retired < PreInjectInstructions)
                    {
                        if (state) conRiseDark++; else conFallDark++;
                    }
                    else
                    {
                        if (state) conRisePost++; else conFallPost++;
                    }
                    if (state) lastConRiseInstr = retired;
                    else lastConFallInstr = retired;
                };

            machine.SccKeyboard.OnInterruptChanged += kbdProbe;
            machine.SccConsole.OnInterruptChanged += conProbe;

            int kbdAccepted = 0, conAccepted = 0;
            try
            {
                machine.Reset();
                while (retired < PreInjectInstructions)
                {
                    int remaining = (int)(PreInjectInstructions - retired);
                    int batch = remaining < BatchSize ? remaining : BatchSize;
                    long thisBatch = machine.Run(batch);
                    retired += thisBatch;
                    if (thisBatch == 0) break;
                    if (machine.M68K.State.HaltedFlag != 0) break;
                }

                byte[] keystrokes = System.Text.Encoding.ASCII.GetBytes("root\n");
                foreach (byte b in keystrokes)
                {
                    if (machine.SccKeyboard.TryQueueReceiveData(channelA: true, b)) kbdAccepted++;
                    if (machine.SccConsole.TryQueueReceiveData(channelA: true, b)) conAccepted++;
                }

                long endTarget = retired + PostInjectInstructions;
                while (retired < endTarget)
                {
                    int remaining = (int)(endTarget - retired);
                    int batch = remaining < BatchSize ? remaining : BatchSize;
                    long thisBatch = machine.Run(batch);
                    retired += thisBatch;
                    if (thisBatch == 0) break;
                    if (machine.M68K.State.HaltedFlag != 0) break;
                }
            }
            finally
            {
                machine.SccKeyboard.OnInterruptChanged -= kbdProbe;
                machine.SccConsole.OnInterruptChanged -= conProbe;
            }

            TestContext.Out.WriteLine(
                "=== Z8530 OnInterruptChanged firings per phase ===\n"
                + "                          rises  falls\n"
                + $"  kbd early   (<240M)   : {kbdRiseEarly,6}  {kbdFallEarly,6}\n"
                + $"  kbd dark    (240M-1.45B): {kbdRiseDark,6}  {kbdFallDark,6}\n"
                + $"  kbd post    (1.45B-1.55B): {kbdRisePost,6}  {kbdFallPost,6}\n"
                + $"  con early   (<240M)   : {conRiseEarly,6}  {conFallEarly,6}\n"
                + $"  con dark    (240M-1.45B): {conRiseDark,6}  {conFallDark,6}\n"
                + $"  con post    (1.45B-1.55B): {conRisePost,6}  {conFallPost,6}\n"
                + $"  last kbd rise instr   : {lastKbdRiseInstr:N0}\n"
                + $"  last kbd fall instr   : {lastKbdFallInstr:N0}\n"
                + $"  last con rise instr   : {lastConRiseInstr:N0}\n"
                + $"  last con fall instr   : {lastConFallInstr:N0}\n"
                + $"  kbd bytes accepted    : {kbdAccepted}\n"
                + $"  con bytes accepted    : {conAccepted}\n"
                + $"  retired               : {retired:N0}\n"
                + "Reference: IREG trace showed 13 IPL-6 edges total, all at instr ~230 M.");

            Assert.Pass("SCC OnInterruptChanged firing count complete.");
        }
    }
}
