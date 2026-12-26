//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using RetroCore.Machines.Sun3.Devices;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Captures every CPU-side read/write of the Sun3 interrupt register
    /// (OBIO 0x000A_0000) plus every <c>OnIplChanged</c> edge during a full
    /// SunOS 4.1.1 boot. Diagnostic for the multi-user keyboard hang:
    /// both zs0/ttya and zs1/keyboard SCC channels go silent simultaneously
    /// at multi-user transition. Two-channel-simultaneous-dead points at a
    /// global gate (INTS_ENAB, IPL-6 enable) being cleared and not restored.
    /// Outputs <c>Sun3_IntReg_Trace.tsv</c> next to the test binary.
    /// </summary>
    [TestFixture]
    public sealed class Sun3_60_IntRegTraceTests
    {
        private static readonly string SunosImagePath = Path.Combine(
            TestContext.CurrentContext.TestDirectory,
            "..", "..", "..", "..", "test-fixtures", "HD0.sun360.sunos-4-1-1.img");

        private const long PreInjectInstructions = 1_450_000_000L;
        private const long PostInjectInstructions = 100_000_000L;
        private const long MaxInstructions = PreInjectInstructions + PostInjectInstructions;
        private const int BatchSize = 4096;
        private const int RingCapacity = 1 << 20;

        private readonly struct Event
        {
            public readonly long Instr;
            public readonly byte Value;
            public readonly bool IsWrite;
            // -1 for IREG access; >=0 for OnIplChanged (the IPL level).
            public readonly int IplLevel;
            public Event(long instr, byte value, bool isWrite, int iplLevel)
            { Instr = instr; Value = value; IsWrite = isWrite; IplLevel = iplLevel; }
        }

        [Test]
        public void Sun3_60_IntRegTrace_DuringSunosBoot()
        {
            string imagePath = Path.GetFullPath(SunosImagePath);
            if (!File.Exists(imagePath))
            {
                Assert.Ignore("SunOS 4.1.1 disk image not present at " + imagePath);
                return;
            }

            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            using Sun3TempDiskCopy disk = Sun3TempDiskCopy.Mount(machine, imagePath);

            Event[] ring = new Event[RingCapacity];
            int head = 0;
            long total = 0;
            long retired = 0;
            int reads = 0, writes = 0, iplEdges = 0;

            Sun3InterruptRegister.IregAccessHandler accessProbe =
                (value, isWrite) =>
                {
                    ring[head] = new Event(retired, value, isWrite, iplLevel: -1);
                    head = (head + 1) % RingCapacity;
                    total++;
                    if (isWrite) writes++; else reads++;
                };

            Sun3InterruptRegister.IplChangedHandler iplProbe =
                level =>
                {
                    ring[head] = new Event(retired, (byte)level, isWrite: false, iplLevel: level);
                    head = (head + 1) % RingCapacity;
                    total++;
                    iplEdges++;
                };

            machine.InterruptRegister.OnRegisterAccess += accessProbe;
            machine.InterruptRegister.OnIplChanged += iplProbe;

            // Also tap the SCC keyboard chip-side IRQ events so we can correlate
            // chip rises against aggregator IPL-6 edges in the SAME run.
            int kbdChipRises = 0, kbdChipFalls = 0;
            int kbdChipRisesPostInject = 0, kbdChipFallsPostInject = 0;
            long injectInstr = -1;

            RetroCore.Chips.Zilog.SCC.Z8530.Z8530InterruptChanged kbdChipProbe =
                state =>
                {
                    if (state) kbdChipRises++; else kbdChipFalls++;
                    if (injectInstr >= 0)
                    {
                        if (state) kbdChipRisesPostInject++;
                        else kbdChipFallsPostInject++;
                    }
                };
            machine.SccKeyboard.OnInterruptChanged += kbdChipProbe;

            int iplSixEdgesPreInject = 0, iplSixEdgesPostInject = 0;
            // Wrap iplProbe to also count IPL-6 specifically.
            Sun3InterruptRegister.IplChangedHandler iplCounter = level =>
            {
                if (level == 6)
                {
                    if (injectInstr < 0) iplSixEdgesPreInject++;
                    else iplSixEdgesPostInject++;
                }
            };
            machine.InterruptRegister.OnIplChanged += iplCounter;

            int kbdAccepted = 0;
            try
            {
                machine.Reset();
                // Phase 1: boot.
                while (retired < PreInjectInstructions)
                {
                    int remaining = (int)(PreInjectInstructions - retired);
                    int batch = remaining < BatchSize ? remaining : BatchSize;
                    long thisBatch = machine.Run(batch);
                    retired += thisBatch;
                    if (thisBatch == 0) break;
                    if (machine.M68K.State.HaltedFlag != 0) break;
                }

                // Inject "root\n" as Sun keyboard SCANCODES (not ASCII).
                // Each keystroke is a press-byte (scancode) followed by a
                // release-byte (scancode | 0x80). Mirror of what the real
                // SDL2 host path produces via SunKeyboardMapper.MapHostKeyToSun.
                // ASCII injection (what the previous version did) produces
                // garbage scancodes that put the kernel keyboard driver into
                // an error retry loop hammering bell/click commands.
                injectInstr = retired;
                byte[] scancodes = new byte[]
                {
                    // 'r' down/up, 'o' down/up, 'o' down/up, 't' down/up, Enter down/up.
                    // Values from SunKeyboardMapper:
                    //   HostKey.R = 57, HostKey.O = 56, HostKey.T = 58, HostKey.Return = 89
                    57, (byte)(57 | 0x80),
                    56, (byte)(56 | 0x80),
                    56, (byte)(56 | 0x80),
                    58, (byte)(58 | 0x80),
                    89, (byte)(89 | 0x80),
                };
                foreach (byte b in scancodes)
                {
                    if (machine.SccKeyboard.TryQueueReceiveData(channelA: true, b)) kbdAccepted++;
                }

                // Phase 2: capture aftermath.
                while (retired < MaxInstructions)
                {
                    int remaining = (int)(MaxInstructions - retired);
                    int batch = remaining < BatchSize ? remaining : BatchSize;
                    long thisBatch = machine.Run(batch);
                    retired += thisBatch;
                    if (thisBatch == 0) break;
                    if (machine.M68K.State.HaltedFlag != 0) break;
                }
            }
            finally
            {
                machine.InterruptRegister.OnRegisterAccess -= accessProbe;
                machine.InterruptRegister.OnIplChanged -= iplProbe;
                machine.InterruptRegister.OnIplChanged -= iplCounter;
                machine.SccKeyboard.OnInterruptChanged -= kbdChipProbe;
            }

            // Read SCC keyboard IRQ-rise source histogram via reflection.
            string sccDiag = "  (could not reach SccKeyboard counters via reflection)\n";
            try
            {
                var scc = machine.SccKeyboard;
                var sccType = scc.GetType();
                long rises = (long)(sccType.GetField("IrqRiseTotalCount")?.GetValue(scc) ?? 0L);
                long falls = (long)(sccType.GetField("IrqFallTotalCount")?.GetValue(scc) ?? 0L);
                var arr = sccType.GetField("IrqRiseSourceCounts")?.GetValue(scc) as long[];
                long wcA = (long)(sccType.GetField("WriteDataCount_ChA")?.GetValue(scc) ?? 0L);
                long wcB = (long)(sccType.GetField("WriteDataCount_ChB")?.GetValue(scc) ?? 0L);
                // Top 10 TX byte values to ChA
                System.Text.StringBuilder topVals = new System.Text.StringBuilder(256);
                var histA = sccType.GetField("WriteDataHistogram_ChA")?.GetValue(scc) as long[];
                if (histA != null)
                {
                    var sortedHist = new System.Collections.Generic.List<(int val, long cnt)>(20);
                    for (int v = 0; v < 256; v++) if (histA[v] > 0) sortedHist.Add((v, histA[v]));
                    sortedHist.Sort((a, b) => b.cnt.CompareTo(a.cnt));
                    int show = sortedHist.Count < 10 ? sortedHist.Count : 10;
                    for (int i = 0; i < show; i++)
                        topVals.Append($"0x{sortedHist[i].val:X2}={sortedHist[i].cnt:N0}  ");
                }
                if (arr != null)
                {
                    sccDiag =
                        $"  SccKbd IRQ rises total : {rises:N0}\n"
                      + $"  SccKbd IRQ falls total : {falls:N0}\n"
                      + $"  rises ChA_Rx           : {arr[0]:N0}\n"
                      + $"  rises ChA_Tx           : {arr[1]:N0}\n"
                      + $"  rises ChA_Ext          : {arr[2]:N0}\n"
                      + $"  rises ChB_Rx           : {arr[3]:N0}\n"
                      + $"  rises ChB_Tx           : {arr[4]:N0}\n"
                      + $"  rises ChB_Ext          : {arr[5]:N0}\n"
                      + $"  WriteData ChA count    : {wcA:N0}\n"
                      + $"  WriteData ChB count    : {wcB:N0}\n"
                      + $"  ChA_Tx rises / writes  : {(wcA > 0 ? ((double)arr[1] / wcA).ToString("F2") : "n/a")} (1.0 = correct; >1 = chip over-firing)\n"
                      + $"  Top TX ChA byte values : {topVals}\n";
                }
            }
            catch { }

            TestContext.Out.WriteLine(
                $"=== SCC IRQ-rise source histogram (SccKeyboard) ===\n{sccDiag}"
                + "=== Combined inject-time correlation ===\n"
                + $"  inject @ instr           : {injectInstr:N0}\n"
                + $"  kbd bytes accepted       : {kbdAccepted} / 5\n"
                + $"  chip rises total         : {kbdChipRises}\n"
                + $"  chip falls total         : {kbdChipFalls}\n"
                + $"  chip rises POST-inject   : {kbdChipRisesPostInject}\n"
                + $"  chip falls POST-inject   : {kbdChipFallsPostInject}\n"
                + $"  IPL-6 edges PRE-inject   : {iplSixEdgesPreInject}\n"
                + $"  IPL-6 edges POST-inject  : {iplSixEdgesPostInject}\n"
                + $"  EXPECTATION: chip rises POST-inject should equal IPL-6 edges POST-inject\n"
                + $"  IF chip rises > IPL-6 edges -> aggregator drops them (the bug)\n"
                + $"  IF chip rises == IPL-6 edges -> aggregator delivers; bug is downstream (CPU IPL mask, IACK)");

            string tsvPath = Path.Combine(TestContext.CurrentContext.TestDirectory,
                "Sun3_IntReg_Trace.tsv");
            using (StreamWriter sw = new StreamWriter(tsvPath, append: false, Encoding.ASCII))
            {
                sw.WriteLine("# Sun-3/60 + SunOS 4.1.1 interrupt-register trace");
                sw.WriteLine($"# total events    : {total:N0}");
                sw.WriteLine($"# IREG reads      : {reads:N0}");
                sw.WriteLine($"# IREG writes     : {writes:N0}");
                sw.WriteLine($"# IPL edges       : {iplEdges:N0}");
                sw.WriteLine($"# instructions    : {retired:N0}");
                sw.WriteLine("# columns         : instr, kind (R/W/IPL), value-hex (or IPL level), bits");
                sw.WriteLine("# IREG bit layout : b7=CLK7  b5=CLK5  b4=VIDEO  b3=SOFT3  b2=SOFT2  b1=SOFT1  b0=INTS_ENAB");
                sw.WriteLine("instr\tkind\tvalue\tbits");

                int n = (int)System.Math.Min(total, RingCapacity);
                int start = total < RingCapacity ? 0 : head;
                for (int i = 0; i < n; i++)
                {
                    int idx = (start + i) % RingCapacity;
                    Event e = ring[idx];
                    if (e.IplLevel >= 0)
                    {
                        sw.WriteLine($"{e.Instr}\tIPL\t{e.IplLevel}\tipl={e.IplLevel}");
                    }
                    else
                    {
                        sw.WriteLine($"{e.Instr}\t{(e.IsWrite ? "W" : "R")}\t0x{e.Value:X2}\t{DescribeBits(e.Value)}");
                    }
                }
            }

            TestContext.Out.WriteLine(
                $"Sun-3/60 IREG trace: {total:N0} events ({reads:N0} R / {writes:N0} W IREG / {iplEdges:N0} IPL edges), "
                + $"retired={retired:N0}, halted={machine.M68K.State.HaltedFlag}\nTrace at: {tsvPath}");

            Assert.Pass("IREG trace capture complete. Inspect TSV for INTS_ENAB / IPL transitions.");
        }

        private static string DescribeBits(byte v)
        {
            StringBuilder sb = new StringBuilder(64);
            if ((v & Sun3InterruptRegister.IREG_CLOCK_ENAB_7) != 0) sb.Append("CLK7|");
            if ((v & Sun3InterruptRegister.IREG_CLOCK_ENAB_5) != 0) sb.Append("CLK5|");
            if ((v & Sun3InterruptRegister.IREG_VIDEO_ENAB) != 0) sb.Append("VIDEO|");
            if ((v & Sun3InterruptRegister.IREG_SOFT_INT_3) != 0) sb.Append("SOFT3|");
            if ((v & Sun3InterruptRegister.IREG_SOFT_INT_2) != 0) sb.Append("SOFT2|");
            if ((v & Sun3InterruptRegister.IREG_SOFT_INT_1) != 0) sb.Append("SOFT1|");
            if ((v & Sun3InterruptRegister.IREG_INTS_ENAB) != 0) sb.Append("INTS_ENAB|");
            if (sb.Length == 0) return "(none)";
            sb.Length -= 1; // trim trailing '|'
            return sb.ToString();
        }
    }
}
