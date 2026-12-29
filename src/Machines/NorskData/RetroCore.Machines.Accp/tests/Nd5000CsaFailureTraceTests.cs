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
    /// Finds out where <c>Start/stop microprogram test abc failed at CSA: 00FFH</c> gets its
    /// number from.
    /// <para>
    /// <b>Why this is a test and not more ROM reading.</b> Two successive hand-decodes of the
    /// printing code reached two different wrong answers - first that <c>00FFH</c> was "the
    /// signature of an unanswered read" from a hardware service call, then that it was the word
    /// at <c>0x001131FC</c>. Both came from reading a routine's SHAPE instead of measuring what it
    /// actually handled. The ACCP is emulated, so the value can simply be watched.
    /// </para>
    /// <para>
    /// <b>What the measurement settled.</b> <c>0x001131FC</c> changes exactly FOUR times in a
    /// 120-million-instruction boot, all of them inside the RAM walk-test (PC 0xBE6..0xDB6), and
    /// it never holds <c>0x00FF</c> - it settles at <c>0x0010</c> and stays there. So the print
    /// fragment at ROM <c>0xC0AE</c> reads that cell as a FORMAT/WIDTH selector (it is scaled
    /// <c>+0x20</c> then doubled to index a table), and the number it prints is the frame local at
    /// <c>(0x20,A6)</c> loaded immediately before <c>jsr 0x474C</c>. See
    /// <c>$RETRO_REPOS\NDInsight\SINTRAN\ND5000\HANDOFF-ACCP-LINK-SEAM-CONTRACT-2026-08-04.md</c>.
    /// </para>
    /// <para>
    /// <b>This fixture REPORTS.</b> It asserts only what is independently known - that the run
    /// reproduces the failure, and that the watch instrument actually ran. Pinning an expected PC
    /// or value before measuring one is what produced both wrong answers above.
    /// </para>
    /// </summary>
    [TestFixture]
    [Category("Slow")]
    public sealed class Nd5000CsaFailureTraceTests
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

        /// <summary>
        /// The cell the CSA print fragment reads at ROM 0xC0D6. MEASURED to be a format
        /// selector holding 0x0010, not the printed value.
        /// </summary>
        private const uint FormatSelectorCell = 0x001131FC;

        /// <summary>Accepts microwords so the control-store link is live, exactly as the load test does.</summary>
        private sealed class CountingSink : IControlStoreSink
        {
            private readonly Dictionary<int, (ulong Hi, ulong Lo)> _store = new Dictionary<int, (ulong, ulong)>();

            public int WordCount => 16384;

            public void WriteWord(int address, ulong hi, ulong lo) => _store[address] = (hi, lo);

            public bool TryReadWord(int address, out ulong hi, out ulong lo)
            {
                if (_store.TryGetValue(address, out (ulong Hi, ulong Lo) v))
                {
                    hi = v.Hi;
                    lo = v.Lo;
                    return true;
                }
                hi = 0;
                lo = 0;
                return false;
            }
        }

        private static AccpMachine BootWithNd5000(AccpMachineConfig config)
        {
            AccpMachine machine = new AccpMachine(config);
            long total = 0;
            const long Budget = 120_000_000;
            while (total < Budget)
            {
                long ran = machine.Run(1024 * 1024);
                if (ran == 0) break;
                total += ran;
            }
            return machine;
        }

        /// <summary>
        /// Watches the cell the print fragment reads, and reports every change with the PC that
        /// produced it.
        /// </summary>
        [Test]
        public void CsaPrintFragment_ReadsAFormatSelector_NotThePrintedValue()
        {
            AccpMachine machine = new AccpMachine(new AccpMachineConfig { ControlStoreSink = new CountingSink() });
            machine.WatchWordAddress = FormatSelectorCell;
            machine.WatchWordLimit = 4000;

            long total = 0;
            const long Budget = 120_000_000;
            while (total < Budget)
            {
                long ran = machine.Run(1024 * 1024);
                if (ran == 0) break;
                total += ran;
            }

            string console = machine.ConsoleText;

            TestContext.Out.WriteLine($"ran {total:N0} instructions");
            TestContext.Out.WriteLine($"changes at 0x{FormatSelectorCell:X8}: {machine.WatchWordHits.Count}");
            for (int i = 0; i < machine.WatchWordHits.Count; i++)
            {
                AccpMachine.WordWatchHit hit = machine.WatchWordHits[i];
                TestContext.Out.WriteLine(
                    $"  #{i,4} @{hit.Instruction,12:N0}  PC 0x{hit.Pc:X6}  "
                    + $"0x{hit.OldValue:X4} -> 0x{hit.NewValue:X4}");
            }

            TestContext.Out.WriteLine("--- console tail ---");
            TestContext.Out.WriteLine(console.Length > 1500 ? console.Substring(console.Length - 1500) : console);

            Assert.Multiple(() =>
            {
                // The symptom being investigated must actually have happened, or the trace
                // above is about some other run.
                Assert.That(console, Does.Contain("failed at CSA:"),
                    "the run must reproduce the CSA failure, otherwise there is nothing to trace");

                // A watch that recorded nothing would print an empty report that reads like
                // "the cell is never written" - a false conclusion rather than a result.
                Assert.That(machine.WatchWordHits, Is.Not.Empty,
                    "the watched cell must have been seen changing; an empty watch means the "
                    + "instrument did not run, not that the firmware left the cell alone");
            });
        }

        /// <summary>
        /// Confirms that the fragment at ROM <c>0xC0AE</c> is the one that prints the CSA line,
        /// and captures the frame local it actually prints.
        /// </summary>
        /// <remarks>
        /// Traps <c>0xC0FC</c> (<c>move.w (0x20,A6),D0</c>), the instruction that loads the
        /// number immediately before <c>jsr 0x474C</c>. If D0 comes out as <c>0x00FF</c> the
        /// decode is confirmed end to end; if the trap never fires, the fragment is not the
        /// printer and the ROM reading was wrong again.
        /// <para>
        /// A REPORT. Both outcomes are informative, and the whole point of this fixture's
        /// existence is that predictions about this message have a bad record.
        /// </para>
        /// </remarks>
        [Test]
        public void CsaPrinter_CapturesTheFrameLocalItPrints()
        {
            AccpMachine machine = new AccpMachine(new AccpMachineConfig { ControlStoreSink = new CountingSink() });
            machine.TrapPcAddress = 0x0000C0FC;
            machine.TrapFrameOffset = 0x20;

            long total = 0;
            const long Budget = 120_000_000;
            while (total < Budget)
            {
                long ran = machine.Run(1024 * 1024);
                if (ran == 0) break;
                total += ran;
            }

            string console = machine.ConsoleText;

            TestContext.Out.WriteLine($"ran {total:N0} instructions");
            TestContext.Out.WriteLine($"trap hits at 0xC0FC: {machine.TrapPcHits.Count}");
            for (int i = 0; i < machine.TrapPcHits.Count && i < 20; i++)
            {
                AccpMachine.PcTrapHit hit = machine.TrapPcHits[i];
                TestContext.Out.WriteLine(
                    $"  #{i,3} @{hit.Instruction,12:N0}  D0=0x{hit.D0:X8}  "
                    + $"A6=0x{hit.A6:X6}  (0x20,A6)=0x{hit.FrameWord:X4}");
            }

            int at = console.IndexOf("failed at CSA:", System.StringComparison.Ordinal);
            if (at >= 0)
            {
                int end = at + 25 < console.Length ? at + 25 : console.Length;
                TestContext.Out.WriteLine($"console says: {console.Substring(at, end - at)}");
            }

            Assert.That(console, Does.Contain("failed at CSA:"),
                "the run must reproduce the CSA failure, otherwise there is nothing to trace");
        }

        /// <summary>
        /// Finds which code writes the frame slot the CSA line prints.
        /// </summary>
        /// <remarks>
        /// MEASURED by <see cref="CsaPrinter_CapturesTheFrameLocalItPrints"/>: the printer runs
        /// with A6 = <c>0x11008C</c>, so the slot at <c>(0x20,A6)</c> is the fixed address
        /// <c>0x001100AC</c>. That is only the CSA value while this particular routine owns the
        /// frame - the same stack bytes belong to other routines at other times - so the report
        /// below prints EVERY change with its PC and instruction count, and the one that matters
        /// is the last change before instruction 8,574,088 (when the printer ran).
        /// </remarks>
        [Test]
        public void CsaFrameSlot_ReportsEveryWriteWithItsPc()
        {
            AccpMachine machine = new AccpMachine(new AccpMachineConfig { ControlStoreSink = new CountingSink() });
            machine.WatchWordAddress = 0x001100AC;
            machine.WatchWordLimit = 4000;
            machine.TrapPcAddress = 0x0000C0FC;

            long total = 0;
            const long Budget = 120_000_000;
            while (total < Budget)
            {
                long ran = machine.Run(1024 * 1024);
                if (ran == 0) break;
                total += ran;
            }

            long printedAt = machine.TrapPcHits.Count > 0 ? machine.TrapPcHits[0].Instruction : long.MaxValue;
            TestContext.Out.WriteLine($"printer ran at instruction {printedAt:N0}");
            TestContext.Out.WriteLine($"changes at 0x001100AC: {machine.WatchWordHits.Count}");

            // The last write before the printer ran is the one that produced 0x00FF.
            int culprit = -1;
            for (int i = 0; i < machine.WatchWordHits.Count; i++)
            {
                if (machine.WatchWordHits[i].Instruction <= printedAt) culprit = i;
            }

            int from = culprit - 25;
            if (from < 0) from = 0;
            for (int i = from; i < machine.WatchWordHits.Count && i <= culprit + 3; i++)
            {
                AccpMachine.WordWatchHit hit = machine.WatchWordHits[i];
                string mark = i == culprit ? "  <== last before the print" : "";
                TestContext.Out.WriteLine(
                    $"  #{i,4} @{hit.Instruction,12:N0}  PC 0x{hit.Pc:X6}  "
                    + $"0x{hit.OldValue:X4} -> 0x{hit.NewValue:X4}{mark}");
            }

            Assert.That(machine.ConsoleText, Does.Contain("failed at CSA:"),
                "the run must reproduce the CSA failure, otherwise there is nothing to trace");
        }

        /// <summary>
        /// Decides whether the printed <c>00FFH</c> is a real read-back value or just the fill
        /// this emulator hands out for a device it does not model.
        /// </summary>
        /// <remarks>
        /// The same boot prints <c>Result : 0000FFFFH</c> for the neighbouring A,MARG D,AIB test,
        /// which is the shape of an all-ones fill rather than a computed result. If both numbers
        /// track <see cref="AccpMachineConfig.AbsentDeviceDataValue"/> when it is changed to a
        /// distinctive byte, they are OUR fill and not the firmware's measurement - which means
        /// there is no off-by-one to hunt in the link, only an unmodelled port to build.
        /// <para>
        /// Deliberately a REPORT. Either outcome is informative and neither is currently known,
        /// so asserting one would be inventing the answer.
        /// </para>
        /// </remarks>
        [Test]
        public void CsaValue_TracksTheAbsentDeviceFill_OrItDoesNot()
        {
            const byte Marker = 0x5A;

            AccpMachine machine = BootWithNd5000(new AccpMachineConfig
            {
                ControlStoreSink = new CountingSink(),
                AbsentDeviceDataValue = Marker,
                StubReadValue = Marker
            });

            string console = machine.ConsoleText;

            TestContext.Out.WriteLine($"absent-device fill and stub fill both set to 0x{Marker:X2}");
            TestContext.Out.WriteLine("--- console tail ---");
            TestContext.Out.WriteLine(console.Length > 2000 ? console.Substring(console.Length - 2000) : console);

            int at = console.IndexOf("failed at CSA:", System.StringComparison.Ordinal);
            if (at >= 0)
            {
                int end = at + 30 < console.Length ? at + 30 : console.Length;
                TestContext.Out.WriteLine($"CSA line with fill 0x{Marker:X2}: {console.Substring(at, end - at)}");
            }
            else
            {
                TestContext.Out.WriteLine("no CSA failure line in this configuration");
            }
        }
    }
}
