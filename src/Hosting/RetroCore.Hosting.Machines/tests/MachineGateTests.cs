//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using System.Threading;
using NUnit.Framework;
using RetroCore.Hosting.Machines.Bootstrap;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// The turns of a machine loop and the commands of its host.
    /// </summary>
    [TestFixture]
    public sealed class MachineGateTests
    {
        /// <summary>
        /// The loop runs slice after slice with no pause. Each piece of work still gets in, and never
        /// while a slice runs.
        /// </summary>
        [Test]
        public void Work_GetsInBetweenSlices_AndNeverBesideOne()
        {
            MachineGate gate = new MachineGate();
            bool inSlice = false;
            bool finished = false;
            bool outOfTime = false;
            int beside = 0;
            Stopwatch time = Stopwatch.StartNew();
            Thread loop = new Thread(() =>
            {
                while (!Volatile.Read(ref finished))
                {
                    // Work that never gets in must fail the test, not hold it for ever.
                    if (time.Elapsed.TotalSeconds > 30)
                    {
                        outOfTime = true;
                        return;
                    }
                    gate.RunSlice(() =>
                    {
                        Volatile.Write(ref inSlice, true);
                        Thread.SpinWait(2000);
                        Volatile.Write(ref inSlice, false);
                    });
                }
            }) { IsBackground = true };
            loop.Start();

            int done = 0;
            for (int i = 0; i < 500; i++)
            {
                Assert.That(gate.IsHeldByCaller(), Is.False);
                gate.Run(() =>
                {
                    if (Volatile.Read(ref inSlice)) beside++;
                    if (gate.IsHeldByCaller()) done++;
                });
            }
            Volatile.Write(ref finished, true);
            loop.Join();

            Assert.That(outOfTime, Is.False, "the work did not get in within 30 seconds");
            Assert.That(done, Is.EqualTo(500));
            Assert.That(beside, Is.Zero);
        }
    }
}
