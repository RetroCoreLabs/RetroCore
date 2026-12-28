//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Debugger.Dap.Server.Monitoring;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Monitoring
{
    /// <summary>The running log of what the debugger server did.</summary>
    [TestFixture]
    public class DapActivityLogTests
    {
        [Test]
        public void ItKeeps500Lines_UnlessToldOtherwise()
        {
            Assert.That(new DapActivityLog().Capacity, Is.EqualTo(500));
        }

        [Test]
        public void WhenItIsFull_TheOldestLineGoes()
        {
            DapActivityLog log = new DapActivityLog(capacity: 2);

            log.AddRequest("one");
            log.AddRequest("two");
            log.AddRequest("three");

            DapActivityEntry[] lines = log.GetSnapshot();
            Assert.That(log.Count, Is.EqualTo(2));
            Assert.That(lines[0].Command, Is.EqualTo("two"));
            Assert.That(lines[1].Command, Is.EqualTo("three"));
        }

        [Test]
        public void EachNewLine_IsToldToTheListeners()
        {
            DapActivityLog log = new DapActivityLog();
            List<DapActivityEntry> told = new List<DapActivityEntry>();
            log.EntryAdded += told.Add;

            log.AddRequest("threads");
            log.AddResponse("threads", success: true, durationMs: 4, detail: null);
            log.AddEvent("stopped", "breakpoint");

            Assert.That(told.Count, Is.EqualTo(3));
            Assert.That(told[0].Direction, Is.EqualTo(DapActivityDirection.Request));
            Assert.That(told[1].Direction, Is.EqualTo(DapActivityDirection.Response));
            Assert.That(told[1].Success, Is.True);
            Assert.That(told[1].DurationMs, Is.EqualTo(4));
            Assert.That(told[2].Direction, Is.EqualTo(DapActivityDirection.Event));
            Assert.That(told[2].Detail, Is.EqualTo("breakpoint"));
        }

        [Test]
        public void TheRowOfARequest_HasAnArrowIn_AndTheName()
        {
            DapActivityEntry line = new DapActivityEntry(DateTime.UtcNow, DapActivityDirection.Request, "threads", false, 0, "");

            Assert.That(line.FormatCompact(), Does.Match(@"^\d\d:\d\d:\d\d\.\d\d\d  \u2192 threads {24}$"));
        }

        [Test]
        public void TheRowOfAnAnswer_SaysOkOrFail_AndTheTime()
        {
            DapActivityEntry good = new DapActivityEntry(DateTime.UtcNow, DapActivityDirection.Response, "threads", true, 12, "");
            DapActivityEntry bad = new DapActivityEntry(DateTime.UtcNow, DapActivityDirection.Response, "goto", false, 0, "no such line");

            Assert.That(good.FormatCompact(), Does.Match(@"  \u2190 threads {24}OK    12ms  $"));
            Assert.That(bad.FormatCompact(), Does.Match(@"  \u2190 goto {27}FAIL        no such line$"));
        }

        [Test]
        public void TheRowOfAnEvent_HasAStar()
        {
            DapActivityEntry line = new DapActivityEntry(DateTime.UtcNow, DapActivityDirection.Event, "stopped", false, 0, "step");

            Assert.That(line.FormatCompact(), Does.Match(@"  \u2606 stopped {24}step$"));
        }

        [Test]
        public void TheTimeInTheRow_IsTheLocalTimeOfDay()
        {
            DateTime utc = new DateTime(2026, 6, 15, 12, 34, 56, 789, DateTimeKind.Utc);
            DapActivityEntry line = new DapActivityEntry(utc, DapActivityDirection.Event, "x", false, 0, "");

            Assert.That(line.FormatCompact(), Does.StartWith(utc.ToLocalTime().ToString("HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture)));
        }

        [Test]
        public void Clear_EmptiesIt()
        {
            DapActivityLog log = new DapActivityLog(capacity: 2);
            log.AddRequest("one");
            log.AddRequest("two");
            log.AddRequest("three");

            log.Clear();
            log.AddRequest("after");

            Assert.That(log.Count, Is.EqualTo(1));
            Assert.That(log.GetSnapshot()[0].Command, Is.EqualTo("after"));
        }
    }
}
