//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using RetroCore.Chips.Zilog.SCC.Z8530;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Diagnostic test for the multi-user-login "keyboard hangs" symptom.
    /// Boots Sun-3/60 + SunOS 4.1.1 to past the multi-user login banner,
    /// injects synthetic keystrokes into both Z8530 SCCs (zs1 keyboard +
    /// zs0 ttya console), and traces every SCC register access so we can
    /// see (a) whether the chip raises RX IRQ, (b) whether the kernel
    /// services it and reads RR8 (data), (c) which SCC the kernel responds
    /// to. Outputs two TSVs (`Sun3_SCC_Keyboard_RxTrace.tsv`,
    /// `Sun3_SCC_Console_RxTrace.tsv`) sibling to the test binary.
    /// </summary>
    /// <remarks>
    /// Hypothesis (post 2026-05-23 SCSI-trace evidence): the user-visible
    /// "keyboard hangs at login" is NOT a SCSI bug. SCSI activity goes
    /// quiet 77 M instructions before the test capped at 1.5 B, kernel
    /// halt flag is zero, CPU keeps advancing — consistent with the kernel
    /// idling at login waiting for RX. This test exercises the RX path
    /// directly so we know whether the chip+IRQ chain works in headless
    /// mode (kernel reads back the byte) or doesn't.
    /// </remarks>
    [TestFixture]
    public sealed class Sun3_60_SccRxKeyboardTraceTests
    {
        private static readonly string SunosImagePath = Path.Combine(
            TestContext.CurrentContext.TestDirectory,
            "..", "..", "..", "..", "test-fixtures", "HD0.sun360.sunos-4-1-1.img");

        // Run long enough to clear the boot SCSI window (last SCSI activity
        // observed at instr ~1.42 B in the SCSI trace) before injecting.
        private const long PreInjectInstructions = 1_450_000_000L;
        // After injection, run another batch to capture the kernel's
        // response (or lack thereof). Spread across both SCCs so we know
        // which one the kernel responds to.
        private const long PostInjectInstructions = 100_000_000L;
        private const int BatchSize = 4096;
        private const int RingCapacity = 1 << 20;

        private readonly struct SccEvent
        {
            public readonly long Instr;
            public readonly uint Address;
            public readonly byte Value;
            public readonly bool IsWrite;
            public SccEvent(long i, uint a, byte v, bool w)
            { Instr = i; Address = a; Value = v; IsWrite = w; }
        }

        [Test]
        public void Sun3_60_SccRx_KeyboardInjection()
        {
            string imagePath = Path.GetFullPath(SunosImagePath);
            if (!File.Exists(imagePath))
            {
                Assert.Ignore("SunOS 4.1.1 disk image not present at " + imagePath);
                return;
            }

            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            using Sun3TempDiskCopy disk = Sun3TempDiskCopy.Mount(machine, imagePath);

            SccEvent[] kbdRing = new SccEvent[RingCapacity];
            SccEvent[] conRing = new SccEvent[RingCapacity];
            int kbdHead = 0, conHead = 0;
            long kbdTotal = 0, conTotal = 0;
            long retired = 0;

            Z8530SCC.Z8530RegisterAccess kbdProbe =
                (address, value, isWrite) =>
                {
                    kbdRing[kbdHead] = new SccEvent(retired, address, value, isWrite);
                    kbdHead = (kbdHead + 1) % RingCapacity;
                    kbdTotal++;
                };

            Z8530SCC.Z8530RegisterAccess conProbe =
                (address, value, isWrite) =>
                {
                    conRing[conHead] = new SccEvent(retired, address, value, isWrite);
                    conHead = (conHead + 1) % RingCapacity;
                    conTotal++;
                };

            machine.SccKeyboard.OnRegisterAccess += kbdProbe;
            machine.SccConsole.OnRegisterAccess += conProbe;

            long instrAtKbdInject = 0;
            long instrAtConInject = 0;
            int kbdEventsBeforeInject = 0;
            int conEventsBeforeInject = 0;
            int kbdAcceptedCount = 0;
            int conAcceptedCount = 0;

            try
            {
                machine.Reset();

                // Phase 1: drive boot to past multi-user login.
                while (retired < PreInjectInstructions)
                {
                    int remaining = (int)(PreInjectInstructions - retired);
                    int batch = remaining < BatchSize ? remaining : BatchSize;
                    long thisBatch = machine.Run(batch);
                    retired += thisBatch;
                    if (thisBatch == 0) break;
                    if (machine.M68K.State.HaltedFlag != 0) break;
                }

                // Snapshot pre-injection counters so we can quote "kernel
                // activity AFTER inject" cleanly.
                kbdEventsBeforeInject = (int)kbdTotal;
                conEventsBeforeInject = (int)conTotal;

                // Phase 2: inject into SccKeyboard Channel A (Sun keyboard
                // path - what a key-press on the bwtwo-attached keyboard
                // would deliver). Sun keyboard sends scancodes, but the
                // generic NetBSD getty/login on serial console expects
                // ASCII; the keyboard driver translates. For this
                // diagnostic we drop a single byte and look for ANY
                // kernel reaction in the trace.
                instrAtKbdInject = retired;
                byte[] kbdKeystrokes = Encoding.ASCII.GetBytes("root\n");
                foreach (byte b in kbdKeystrokes)
                {
                    if (machine.SccKeyboard.TryQueueReceiveData(channelA: true, b))
                        kbdAcceptedCount++;
                }

                long afterKbdTarget = retired + PostInjectInstructions / 2;
                while (retired < afterKbdTarget)
                {
                    int remaining = (int)(afterKbdTarget - retired);
                    int batch = remaining < BatchSize ? remaining : BatchSize;
                    long thisBatch = machine.Run(batch);
                    retired += thisBatch;
                    if (thisBatch == 0) break;
                    if (machine.M68K.State.HaltedFlag != 0) break;
                }

                // Phase 3: inject into SccConsole Channel A (ttya - serial
                // console path). Same diagnostic shape.
                instrAtConInject = retired;
                byte[] conKeystrokes = Encoding.ASCII.GetBytes("root\n");
                foreach (byte b in conKeystrokes)
                {
                    if (machine.SccConsole.TryQueueReceiveData(channelA: true, b))
                        conAcceptedCount++;
                }

                long afterConTarget = retired + PostInjectInstructions / 2;
                while (retired < afterConTarget)
                {
                    int remaining = (int)(afterConTarget - retired);
                    int batch = remaining < BatchSize ? remaining : BatchSize;
                    long thisBatch = machine.Run(batch);
                    retired += thisBatch;
                    if (thisBatch == 0) break;
                    if (machine.M68K.State.HaltedFlag != 0) break;
                }
            }
            finally
            {
                machine.SccKeyboard.OnRegisterAccess -= kbdProbe;
                machine.SccConsole.OnRegisterAccess -= conProbe;
            }

            int kbdEventsAfterKbdInject = (int)kbdTotal - kbdEventsBeforeInject;
            int conEventsAfterConInject = (int)conTotal - conEventsBeforeInject;

            // Write both TSVs.
            WriteTsv("Sun3_SCC_Keyboard_RxTrace.tsv", "SccKeyboard (zs1, OBIO @ 0x000000)",
                kbdRing, kbdHead, kbdTotal, instrAtKbdInject, kbdAcceptedCount, retired);
            WriteTsv("Sun3_SCC_Console_RxTrace.tsv", "SccConsole (zs0, OBIO @ 0x020000)",
                conRing, conHead, conTotal, instrAtConInject, conAcceptedCount, retired);

            TestContext.Out.WriteLine(
                "=== SCC RX injection diagnostic ===\n"
                + $"  retired                : {retired:N0}\n"
                + $"  pre-inject kbd events  : {kbdEventsBeforeInject:N0}\n"
                + $"  pre-inject con events  : {conEventsBeforeInject:N0}\n"
                + $"  kbd inject @ instr     : {instrAtKbdInject:N0}\n"
                + $"  kbd bytes accepted     : {kbdAcceptedCount} / 5\n"
                + $"  kbd events after inject: {kbdEventsAfterKbdInject:N0}\n"
                + $"  con inject @ instr     : {instrAtConInject:N0}\n"
                + $"  con bytes accepted     : {conAcceptedCount} / 5\n"
                + $"  con events after inject: {conEventsAfterConInject:N0}\n"
                + $"  cpu halted             : {machine.M68K.State.HaltedFlag}");

            Assert.Pass("SCC RX trace capture complete. Inspect TSVs to diagnose keyboard hang.");
        }

        private static void WriteTsv(string filename, string banner, SccEvent[] ring, int head,
            long total, long injectInstr, int acceptedBytes, long retired)
        {
            string path = Path.Combine(TestContext.CurrentContext.TestDirectory, filename);
            using StreamWriter sw = new StreamWriter(path, append: false, Encoding.ASCII);
            sw.WriteLine("# " + banner);
            sw.WriteLine($"# total events       : {total:N0}");
            sw.WriteLine($"# captured (ring max): {System.Math.Min(total, RingCapacity)}");
            sw.WriteLine($"# inject @ instr     : {injectInstr:N0}");
            sw.WriteLine($"# bytes accepted     : {acceptedBytes}");
            sw.WriteLine($"# instructions       : {retired:N0}");
            sw.WriteLine("instr\tdir\taddress\tvalue");

            int n = (int)System.Math.Min(total, RingCapacity);
            int start = total < RingCapacity ? 0 : head;
            for (int i = 0; i < n; i++)
            {
                int idx = (start + i) % RingCapacity;
                SccEvent e = ring[idx];
                sw.WriteLine(e.Instr.ToString() + "\t"
                    + (e.IsWrite ? "W" : "R") + "\t0x"
                    + e.Address.ToString("X8") + "\t0x"
                    + e.Value.ToString("X2"));
            }
        }
    }
}
