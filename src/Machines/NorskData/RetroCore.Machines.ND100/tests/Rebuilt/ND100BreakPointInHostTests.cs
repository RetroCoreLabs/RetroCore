//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Threading;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// A break point set with a command stops the ND-100 once, and machine.run goes on from it.
    /// </summary>
    [TestFixture]
    [NonParallelizable] // makes a whole machine
    public sealed class ND100BreakPointInHostTests
    {
        private const int LongestWait = 10_000;
        private const uint Loop = 64;
        private const ushort AddOneToA = 62721;     // AAA 1, 172401 octal
        private const ushort JumpBack = 43263;      // JMP *-1, 124377 octal

        private ND100InHost _host = null!;
        private int _reports;

        [SetUp]
        public void SetUp()
        {
            _reports = 0;
            _host = new ND100InHost();
            CPU.ND100.CpuND100 cpu = _host.Machine.Dbg_Cpu;
            cpu.Dbg_WritePhysicalWord(Loop, AddOneToA);
            cpu.Dbg_WritePhysicalWord(Loop + 1, JumpBack);
            _host.Machine.OnRunStateChanged += (prev, next, reason) =>
            {
                if (next == Base.MachineRunState.Paused) Interlocked.Increment(ref _reports);
            };
            _host.Command("break.set " + System.Convert.ToString(Loop + 1, 8));
            _host.Run(Loop);
            WaitForReports(1);
        }

        [TearDown]
        public void TearDown()
        {
            _host.Dispose();
        }

        [Test]
        public void TheMachineStandsThere_AndTheStopIsReportedOnce()
        {
            Assert.That(SpinWait.SpinUntil(() => !_host.Engine.AutoRun, LongestWait), Is.True, "the engine still runs the stopped machine");
            Assert.That(Volatile.Read(ref _reports), Is.EqualTo(1));
        }

        [Test]
        public void MachineRun_GoesOnFromTheBreakPoint_ToTheNextTimeRound()
        {
            ushort before = A();

            _host.Command("machine.run");
            WaitForReports(2);

            Assert.That(A(), Is.EqualTo((ushort)(before + 1)), "one more time round the loop");
        }

        private ushort A()
        {
            ushort a = 0;
            _host.Engine.Invoke(() => a = _host.Machine.Dbg_Cpu.regs.currentRegisters.A);
            return a;
        }

        private void WaitForReports(int count)
        {
            Assert.That(SpinWait.SpinUntil(() => Volatile.Read(ref _reports) >= count, LongestWait), Is.True,
                "the machine did not reach the break point " + count + " time(s)");
        }
    }
}
