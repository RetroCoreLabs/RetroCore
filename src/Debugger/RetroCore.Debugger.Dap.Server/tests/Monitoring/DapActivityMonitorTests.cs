//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;
using RetroCore.Debugger.Dap.Server.Monitoring;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Monitoring
{
    /// <summary>The live view of the debugger server's traffic: each new line as it happens.</summary>
    [TestFixture]
    public class DapActivityMonitorTests
    {
        private static (DapActivityLog Log, List<string> Lines, MockRegisters Regs, DapActivityMonitor Monitor) Build(bool withRegisters = true)
        {
            DapActivityLog log = new DapActivityLog();
            List<string> lines = new List<string>();
            MockRegisters regs = new MockRegisters { A = 0xAB, B = 1, C = 0, SP = 0x1234 };
            DapActivityMonitor monitor = withRegisters
                ? new DapActivityMonitor(log, lines.Add, () => regs)
                : new DapActivityMonitor(log, lines.Add, () => null);
            return (log, lines, regs, monitor);
        }

        [Test]
        public void StartAndStop_SayWhetherAnythingChanged()
        {
            (_, _, _, DapActivityMonitor monitor) = Build();

            Assert.That(monitor.IsActive, Is.False);
            Assert.That(monitor.Start(), Is.True);
            Assert.That(monitor.IsActive, Is.True);
            Assert.That(monitor.Start(), Is.False, "it was on already");
            Assert.That(monitor.Stop(), Is.True);
            Assert.That(monitor.IsActive, Is.False);
            Assert.That(monitor.Stop(), Is.False, "it was off already");
        }

        [Test]
        public void WhileItIsOn_EachNewLineIsWritten_WithTheOldMarkInFront()
        {
            (DapActivityLog log, List<string> lines, _, DapActivityMonitor monitor) = Build();
            monitor.Start();

            log.AddRequest("threads");
            log.AddResponse("threads", success: true, durationMs: 4, detail: null);

            DapActivityEntry[] kept = log.GetSnapshot();
            Assert.That(lines, Is.EqualTo(new[]
            {
                "[DAP] " + kept[0].FormatCompact(),
                "[DAP] " + kept[1].FormatCompact(),
            }));
            Assert.That(lines[0], Does.Contain("\u2192 threads"));
        }

        [Test]
        public void BeforeItIsOn_AndAfterItIsOff_NothingIsWritten()
        {
            (DapActivityLog log, List<string> lines, _, DapActivityMonitor monitor) = Build();

            log.AddRequest("before");
            monitor.Start();
            monitor.Stop();
            log.AddRequest("after");

            Assert.That(lines, Is.Empty);
        }

        [Test]
        public void StartedTwice_ALineIsStillWrittenOnce()
        {
            (DapActivityLog log, List<string> lines, _, DapActivityMonitor monitor) = Build();
            monitor.Start();
            monitor.Start();

            log.AddRequest("threads");

            Assert.That(lines, Has.Count.EqualTo(1));
        }

        [Test]
        public void TurnedOffAndOnAgain_ALineIsStillWrittenOnce()
        {
            (DapActivityLog log, List<string> lines, _, DapActivityMonitor monitor) = Build();
            monitor.Start();
            monitor.Stop();
            monitor.Start();

            log.AddRequest("threads");

            Assert.That(lines, Has.Count.EqualTo(1));
        }

        [Test]
        public void WhenTheCpuStops_TheFirstRegisterGroupFollows_InSixteenBasedNumbers()
        {
            (DapActivityLog log, List<string> lines, _, DapActivityMonitor monitor) = Build();
            monitor.Start();

            log.AddEvent("stopped", "breakpoint");

            Assert.That(lines, Has.Count.EqualTo(2));
            Assert.That(lines[0], Does.StartWith("[DAP] ").And.Contain("stopped"));
            // Group "Main" comes first (order 1): A, B, C. SP is in the second group and is left out.
            Assert.That(lines[1], Is.EqualTo("[DAP] Registers: A=AB B=1 C=0 X1=0 "));
        }

        [Test]
        public void OnlyTheStoppedEvent_BringsTheRegisters()
        {
            (DapActivityLog log, List<string> lines, _, DapActivityMonitor monitor) = Build();
            monitor.Start();

            log.AddEvent("continued", null);
            log.AddRequest("stopped");
            log.AddResponse("stopped", success: true, durationMs: 0, detail: null);

            Assert.That(lines, Has.Count.EqualTo(3));
            Assert.That(string.Join("\n", lines), Does.Not.Contain("Registers"));
        }

        [Test]
        public void WithNoCpu_TheStoppedLineStandsAlone()
        {
            (DapActivityLog log, List<string> lines, _, DapActivityMonitor monitor) = Build(withRegisters: false);
            monitor.Start();

            log.AddEvent("stopped", "pause");

            Assert.That(lines, Has.Count.EqualTo(1));
            Assert.That(monitor.WriteRegisters(), Is.False);
        }

        [Test]
        public void TheRegistersCanBeAskedFor_AndShowTheValuesOfThatMoment()
        {
            (_, List<string> lines, MockRegisters regs, DapActivityMonitor monitor) = Build();

            regs.A = 0x0F;
            Assert.That(monitor.WriteRegisters(), Is.True);

            Assert.That(lines, Is.EqualTo(new[] { "[DAP] Registers: A=F B=1 C=0 X1=0 " }));
        }

        [Test]
        public void TheRegisterLine_HasAtMostEightRegisters()
        {
            Assert.That(DapActivityMonitor.FormatRegisters(new TenRegisters()),
                Is.EqualTo("[DAP] Registers: R0=10 R1=11 R2=12 R3=13 R4=14 R5=15 R6=16 R7=17 "));
        }

        [Test]
        public void Disposed_ItIsOff()
        {
            (DapActivityLog log, List<string> lines, _, DapActivityMonitor monitor) = Build();
            monitor.Start();

            monitor.Dispose();
            log.AddRequest("threads");

            Assert.That(monitor.IsActive, Is.False);
            Assert.That(lines, Is.Empty);
        }

        /// <summary>Ten registers in one group, to show the line stops at eight.</summary>
        [RegisterGroup("All", "All registers", 1)]
        private sealed class TenRegisters : RegistersBase
        {
            [Register("R0", Group = "All", DisplayOrder = 0)] public byte R0 { get; set; } = 0x10;
            [Register("R1", Group = "All", DisplayOrder = 1)] public byte R1 { get; set; } = 0x11;
            [Register("R2", Group = "All", DisplayOrder = 2)] public byte R2 { get; set; } = 0x12;
            [Register("R3", Group = "All", DisplayOrder = 3)] public byte R3 { get; set; } = 0x13;
            [Register("R4", Group = "All", DisplayOrder = 4)] public byte R4 { get; set; } = 0x14;
            [Register("R5", Group = "All", DisplayOrder = 5)] public byte R5 { get; set; } = 0x15;
            [Register("R6", Group = "All", DisplayOrder = 6)] public byte R6 { get; set; } = 0x16;
            [Register("R7", Group = "All", DisplayOrder = 7)] public byte R7 { get; set; } = 0x17;
            [Register("R8", Group = "All", DisplayOrder = 8)] public byte R8 { get; set; } = 0x18;
            [Register("R9", Group = "All", DisplayOrder = 9)] public byte R9 { get; set; } = 0x19;
        }
    }
}
