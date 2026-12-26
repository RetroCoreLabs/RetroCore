//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// End-to-end validation of the Award 286 BIOS DRAM-refresh-timing POST. Boots the
    /// real ROM and captures DX at the exact instant the refresh-test IRQ0 handler
    /// commits its verdict — <c>F000:0409 out 0x21,0xFF</c> masks the PICs immediately
    /// before <c>F000:040B cmp dx, cs:[E73C]</c>. The ROM's own thresholds (read straight
    /// out of the image at cs:[E73C]=0x08EF=2287 and cs:[E73E]=0x055C=1372) define the
    /// pass window <c>1372 &lt; DX &lt;= 2287</c>.
    /// <para>
    /// DX is the number of DRAM-refresh cycles (port-0x61 bit-4 toggles) the tight poll
    /// loop at F000:03F0-03FD catches inside one IRQ0 window. Both intervals are
    /// PIT-derived, so DX is CPU-clock-independent PROVIDED the poll loop is fast enough
    /// to observe every bit-4 edge. When the 80286 instruction-cycle model over-charges
    /// tight loops (the prefetch-floor double-count), the loop is slower than the
    /// ~45-cycle refresh half-period, aliases, and DX collapses below 1372 — the
    /// REFRESH TIMING ERROR. This test locks the correct 80286 timing in place.
    /// </para>
    /// [Explicit] — needs the staged ROM; run on demand.
    /// </summary>
    [TestFixture]
    public class PcAtRefreshTimingTests
    {
        private const string Rom =
            @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCAT\ROMs\sweep_award286.rom";


        [Test]
        [Explicit("needs the staged Award 286 ROM")]
        public void Award_refresh_timing_DX_is_in_the_BIOS_pass_window()
        {
            if (!File.Exists(Rom)) Assert.Ignore("Award 286 ROM not staged.");

            PcAt286Machine machine = PcAtTestBios.New286(Rom);

            int capturedDx = -1;
            int captureCount = 0;

            // Measure the two PIT-derived intervals that determine DX = window / period.
            //   counter-0 rising edge  = IRQ0 fires  = end of one refresh-count window.
            //   counter-1 falling edge = one refresh toggle (bit4 flips; 2 per full cycle).
            double pitHz = 1_193_182.0;
            long lastC0RiseNs = -1, lastC1FallNs = -1;
            double c0PeriodNsSum = 0; int c0PeriodN = 0;
            double c1PeriodNsSum = 0; int c1PeriodN = 0;
            machine.Pit.OnClockOut += (counterId, state) =>
            {
                long ns = machine.DeviceScheduler!.CurrentTime.Nanoseconds;
                if (counterId == 0 && state)
                {
                    if (lastC0RiseNs >= 0) { c0PeriodNsSum += ns - lastC0RiseNs; c0PeriodN++; }
                    lastC0RiseNs = ns;
                }
                else if (counterId == 1 && !state)
                {
                    if (lastC1FallNs >= 0) { c1PeriodNsSum += ns - lastC1FallNs; c1PeriodN++; }
                    lastC1FallNs = ns;
                }
            };
            long loopStartNs = -1, captureNs = -1;
            long unmaskNs = -1, irq1Ns = -1;
            double irq1PhaseTicks = -1; // ticks since the last counter-0 rising edge when IRQ0 #1 fired
            string? picStateAtUnmask = null;
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                var s = machine.Cpu80x86.Registers.State;
                long nowNs = machine.DeviceScheduler!.CurrentTime.Nanoseconds;

                // The IRQ0-unmask that arms the sync spin: F000:03DB out 0x21,0xFE.
                if (isWrite && port == 0x21 && value == 0xFE && s.CS == 0xF000 && s.IP >= 0x03DB && s.IP <= 0x03DF && captureCount == 0)
                {
                    unmaskNs = nowNs;
                    if (picStateAtUnmask == null) picStateAtUnmask = machine.MasterPic.GetDebugState();
                }

                // IRQ0 #1 handler's EOI: F000:03ED out 0x20,0x20 (first one after the unmask).
                if (isWrite && port == 0x20 && value == 0x20 && s.CS == 0xF000 && s.IP >= 0x03ED && s.IP <= 0x03F1
                    && unmaskNs >= 0 && irq1Ns < 0)
                {
                    irq1Ns = nowNs;
                    if (lastC0RiseNs >= 0) irq1PhaseTicks = (nowNs - lastC0RiseNs) * 1_193_182.0 / 1e9;
                }

                // First read inside the poll loop F000:03F0-03FD → loop start time.
                if (!isWrite && port == 0x61 && s.CS == 0xF000 && s.IP >= 0x03F0 && s.IP <= 0x03FE && loopStartNs < 0 && captureCount == 0)
                    loopStartNs = nowNs;

                if (!isWrite || port != 0x21 || value != 0xFF) return;
                // The refresh-test EOI/mask sequence: F000:0407 mov al,0xFF ; 0409 out 0x21,al.
                // After the OUT retires, IP points at 0x040B (the compare). CS must be F000.
                if (s.CS == 0xF000 && s.IP >= 0x0409 && s.IP <= 0x040D)
                {
                    if (captureCount == 0) { capturedDx = s.DX; captureNs = machine.DeviceScheduler!.CurrentTime.Nanoseconds; }
                    captureCount++;
                }
            };

            machine.Reset();

            for (int c = 0; c < 400 && captureCount == 0; c++)
            {
                machine.Run(5_000_000);
                if (machine.RunState == MachineRunState.Halted) break;
            }


            double c0PeriodTicks = c0PeriodN > 0 ? (c0PeriodNsSum / c0PeriodN) * pitHz / 1e9 : 0;
            double c1PeriodTicks = c1PeriodN > 0 ? (c1PeriodNsSum / c1PeriodN) * pitHz / 1e9 : 0;
            // DX increments once per bit-4 rising edge = once per 2 counter-1 falling edges (toggle).
            double predictedDx = c1PeriodTicks > 0 ? c0PeriodTicks / (2.0 * c1PeriodTicks) : 0;
            TestContext.Out.WriteLine($"[RefreshTiming] captured DX = {capturedDx} (captures={captureCount}); " +
                                      "pass window 1372 < DX <= 2287");
            double loopTicks = (loopStartNs >= 0 && captureNs >= 0) ? (captureNs - loopStartNs) * pitHz / 1e9 : 0;
            TestContext.Out.WriteLine($"[RefreshTiming] IRQ0 window (counter-0 period) ≈ {c0PeriodTicks:F1} PIT ticks; " +
                                      $"refresh toggle (counter-1 period) ≈ {c1PeriodTicks:F2} PIT ticks; " +
                                      $"predicted DX = window/(2·period) ≈ {predictedDx:F0}");
            TestContext.Out.WriteLine($"[RefreshTiming] actual poll-loop duration ≈ {loopTicks:F0} PIT ticks " +
                                      $"({loopTicks / 2 / c1PeriodTicks:F0} full bit4 cycles expected in that time)");
            double unmaskToIrq1 = (unmaskNs >= 0 && irq1Ns >= 0) ? (irq1Ns - unmaskNs) * pitHz / 1e9 : -1;
            TestContext.Out.WriteLine($"[RefreshTiming] unmask→IRQ0#1 ≈ {unmaskToIrq1:F0} PIT ticks; " +
                                      $"IRQ0#1 phase past last counter-0 rising edge ≈ {irq1PhaseTicks:F0} ticks " +
                                      "(≈0 ⇒ fired on a real edge; large ⇒ STALE pending IRQ0 fired at unmask)");
            TestContext.Out.WriteLine($"[RefreshTiming] master-PIC at unmask: {picStateAtUnmask ?? "(not captured)"}");

            Assert.That(captureCount, Is.GreaterThan(0),
                "never reached the refresh-test verdict (F000:0409 out 0x21) — boot did not get that far.");
            Assert.That(capturedDx, Is.GreaterThan(1372),
                $"DX={capturedDx} <= 1372 → BIOS reports REFRESH TIMING ERROR (CPU poll loop too slow / aliasing).");
            Assert.That(capturedDx, Is.LessThanOrEqualTo(2287),
                $"DX={capturedDx} > 2287 → BIOS reports REFRESH TIMING ERROR (refresh too fast).");
        }
    }
}
