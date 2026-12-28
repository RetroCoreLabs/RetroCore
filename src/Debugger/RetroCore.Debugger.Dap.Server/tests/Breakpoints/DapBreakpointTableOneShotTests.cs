//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Dap.Server.Breakpoints;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Breakpoints
{
    /// <summary>
    /// The one-time stop that "step over" and "step out" put down must not take away a break
    /// point the user has at the same address, and must not be lost when the user's break
    /// points are set again while the step is still under way.
    /// </summary>
    [TestFixture]
    public class DapBreakpointTableOneShotTests
    {
        [Test]
        public void AOneTimeStopOnAUsersBreakPoint_LeavesTheUsersBreakPointWhenItIsUsedUp()
        {
            DapBreakpointTable table = new DapBreakpointTable();
            int userId = table.Add(0x100);

            table.AddOneShot(0x100);
            Assert.That(table.ConsumeOneShot(0x100), Is.True);

            Assert.That(table.Contains(0x100), Is.True, "the user's break point is still there");
            Assert.That(table.GetId(0x100), Is.EqualTo(userId));
            Assert.That(table.ConsumeOneShot(0x100), Is.False, "the one-time stop is used up");
        }

        [Test]
        public void AOneTimeStopOnAUsersBreakPoint_KeepsItsConditionForLater()
        {
            DapBreakpointTable table = new DapBreakpointTable();
            Assert.That(DapBreakpointCheck.TryCreate("1 == 2", null, out DapBreakpointCheck? check, out _), Is.True);
            table.Add(0x100, "1 == 2", null, check);

            table.AddOneShot(0x100);
            Assert.That(table.HasOneShot(0x100), Is.True);
            table.ConsumeOneShot(0x100);

            Assert.That(table.HasOneShot(0x100), Is.False);
            Assert.That(table.TryGetCheck(0x100, out DapBreakpointCheck? kept), Is.True);
            Assert.That(kept, Is.SameAs(check));
        }

        [Test]
        public void AOneTimeStopAlone_IsGoneWhenUsedUp()
        {
            DapBreakpointTable table = new DapBreakpointTable();

            table.AddOneShot(0x100);
            Assert.That(table.HasOneShot(0x100), Is.True);
            Assert.That(table.ConsumeOneShot(0x100), Is.True);

            Assert.That(table.Contains(0x100), Is.False);
            Assert.That(table.HasAny, Is.False);
        }

        [Test]
        public void ClearLasting_TakesTheUsersBreakPoints_AndKeepsOneTimeStops()
        {
            DapBreakpointTable table = new DapBreakpointTable();
            table.Add(0x100);
            table.Add(0x200);
            table.AddOneShot(0x200);
            table.AddOneShot(0x300);

            table.ClearLasting();

            Assert.That(table.Contains(0x100), Is.False);
            Assert.That(table.Contains(0x200), Is.True, "the one-time stop that lay on a user's break point");
            Assert.That(table.Contains(0x300), Is.True);
            Assert.That(table.ConsumeOneShot(0x200), Is.True);
            Assert.That(table.ConsumeOneShot(0x300), Is.True);
            Assert.That(table.HasAny, Is.False);
        }

        [Test]
        public void AUsersBreakPointSetOnAOneTimeStop_KeepsBoth()
        {
            DapBreakpointTable table = new DapBreakpointTable();
            table.AddOneShot(0x100);

            int userId = table.Add(0x100);

            Assert.That(table.HasOneShot(0x100), Is.True);
            Assert.That(table.ConsumeOneShot(0x100), Is.True);
            Assert.That(table.GetId(0x100), Is.EqualTo(userId));
        }

        [Test]
        public void RemovingTheUsersBreakPointUnderAOneTimeStop_KeepsTheOneTimeStop()
        {
            DapBreakpointTable table = new DapBreakpointTable();
            int userId = table.Add(0x100);
            table.AddOneShot(0x100);

            Assert.That(table.Remove(userId), Is.True);

            Assert.That(table.Contains(0x100), Is.True);
            Assert.That(table.ConsumeOneShot(0x100), Is.True);
            Assert.That(table.Contains(0x100), Is.False);
        }

        [Test]
        public void ClearOneShots_TakesTheOneTimeStops_AndLeavesTheUsersBreakPoints()
        {
            DapBreakpointTable table = new DapBreakpointTable();
            int userId = table.Add(0x100);
            table.Add(0x200);
            table.AddOneShot(0x200);
            table.AddOneShot(0x300);

            table.ClearOneShots();

            Assert.That(table.Contains(0x100), Is.True);
            Assert.That(table.GetId(0x100), Is.EqualTo(userId));
            Assert.That(table.Contains(0x200), Is.True);
            Assert.That(table.HasOneShot(0x200), Is.False);
            Assert.That(table.Contains(0x300), Is.False);
        }

        [Test]
        public void Clear_TakesEverything()
        {
            DapBreakpointTable table = new DapBreakpointTable();
            table.Add(0x100);
            table.AddOneShot(0x100);
            table.AddOneShot(0x300);

            table.Clear();

            Assert.That(table.HasAny, Is.False);
            Assert.That(table.HasOneShot(0x100), Is.False);
        }

        [Test]
        public void ABreakPointSetAgainAtTheSameAddress_IsANewOne_OnAndNotReached()
        {
            DapBreakpointTable table = new DapBreakpointTable();
            table.Add(0x100);
            table.UseAt(0x100).NoteReached(1);
            table.UseAt(0x100).Enabled = false;

            table.Add(0x100);

            Assert.That(table.TryGetUse(0x100, out _), Is.False, "no record yet: on, and zero times");
        }

        [Test]
        public void ARemovedBreakPoint_TakesItsRecordAlong()
        {
            DapBreakpointTable table = new DapBreakpointTable();
            int id = table.Add(0x100);
            table.UseAt(0x100).NoteReached(1);

            table.Remove(id);

            Assert.That(table.TryGetUse(0x100, out _), Is.False);
        }

        [Test]
        public void TheNumberOfAOneTimeStop_IsNotAClientsBreakPoint()
        {
            DapBreakpointTable table = new DapBreakpointTable();
            int user = table.Add(0x100);
            int oneShot = table.AddOneShot(0x300);

            Assert.That(table.TryGetAddress(user, out uint address), Is.True);
            Assert.That(address, Is.EqualTo(0x100));
            Assert.That(table.TryGetAddress(oneShot, out _), Is.False);
            Assert.That(table.IsUserBreakpoint(0x300), Is.False);
        }
    }
}
