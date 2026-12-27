//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using RetroCore.Common.Memory;
using NUnit.Framework;

namespace RetroCore.Common.Tests
{
    /// <summary>
    /// The memory limit: when it warns, when it stops, and that it does not stop again at once
    /// after the user carried on. The memory in use is a number the test sets.
    /// </summary>
    [TestFixture]
    public sealed class MemoryLimitMonitorTests
    {
        private const long Mb = 1024 * 1024;
        private long _used;
        private bool _running;
        private int _warnings;
        private int _limits;
        private long _lastUsed;
        private long _lastLimit;
        private MemoryLimitMonitor _monitor = null!;

        [SetUp]
        public void MakeMonitor()
        {
            _used = 0;
            _running = true;
            _warnings = 0;
            _limits = 0;
            _monitor = new MemoryLimitMonitor(() => _used) { IsMachineRunning = () => _running };
            _monitor.OnWarning += (used, limit) => { _warnings++; _lastUsed = used; _lastLimit = limit; };
            _monitor.OnLimitReached += (used, limit) => { _limits++; _lastUsed = used; _lastLimit = limit; };
        }

        [TearDown]
        public void DropMonitor()
        {
            _monitor.Dispose();
        }

        [Test]
        public void Default_Is4Gb()
        {
            Assert.That(_monitor.LimitMegabytes, Is.EqualTo(4096));
        }

        [Test]
        public void Warning_ComesOnceAt75Percent()
        {
            At(3071);
            Assert.That(_warnings, Is.EqualTo(0));
            At(3072);
            At(3500);
            Assert.That(_warnings, Is.EqualTo(1));
            Assert.That(_lastUsed, Is.EqualTo(3072 * Mb));
            Assert.That(_lastLimit, Is.EqualTo(4096 * Mb));
            Assert.That(_limits, Is.EqualTo(0));
        }

        /// <summary>
        /// Memory that nothing uses any more, such as that of closed machines, is given back first, and
        /// only what is then still in use counts.
        /// </summary>
        [Test]
        public void MemoryNothingUses_RaisesNothing()
        {
            long unused = 3000 * Mb;
            using MemoryLimitMonitor monitor = new MemoryLimitMonitor(() => _used + unused, () => unused = 0) { IsMachineRunning = () => true };
            monitor.OnWarning += (_, _) => _warnings++;
            monitor.OnLimitReached += (used, _) => { _limits++; _lastUsed = used; };

            _used = 2500 * Mb;
            monitor.Check();
            Assert.That(_warnings + _limits, Is.Zero, "2500 MB are really in use");

            _used = 4200 * Mb;
            unused = 1000 * Mb;
            monitor.Check();
            Assert.That(_limits, Is.EqualTo(1));
            Assert.That(_lastUsed, Is.EqualTo(4200 * Mb));
        }

        /// <summary>
        /// The real release takes a large array that nothing holds out of the private bytes at once.
        /// </summary>
        [Test]
        public void ReleaseUnused_GivesALargeArrayBackToTheSystem()
        {
            ProcessMemory.ReleaseUnused();
            long before = ProcessMemory.ReadPrivateBytes();
            FillAndForget(256);
            Assert.That(ProcessMemory.ReadPrivateBytes() - before, Is.GreaterThan(200 * Mb), "the array was made");
            ProcessMemory.ReleaseUnused();
            Assert.That(ProcessMemory.ReadPrivateBytes() - before, Is.LessThan(56 * Mb));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void FillAndForget(int megabytes)
        {
            byte[] block = new byte[megabytes * (int)Mb];
            Array.Fill(block, (byte)1);
            GC.KeepAlive(block);
        }

        [Test]
        public void Warning_ComesAgainOnlyAfterUseFellBelow70Percent()
        {
            At(3100);
            At(2900);
            At(3100);
            Assert.That(_warnings, Is.EqualTo(1), "2900 MB is above 70 %");
            At(2800);
            At(3100);
            Assert.That(_warnings, Is.EqualTo(2));
        }

        [Test]
        public void Limit_IsRaisedOnceAt100Percent()
        {
            At(4095);
            Assert.That(_limits, Is.EqualTo(0));
            At(4096);
            At(9000);
            Assert.That(_limits, Is.EqualTo(1), "nothing more until the listener answered");
        }

        [Test]
        public void AfterCarryingOn_NextPauseIsAQuarterOfTheLimitAboveTheUseThen()
        {
            At(4096);
            PauseAsAHostDoes();

            // Something else grows while the machine is paused: no second pause.
            At(6000);
            Assert.That(_limits, Is.EqualTo(1));

            _running = true;
            At(6000);
            Assert.That(_limits, Is.EqualTo(1), "not paused again at once");
            At(7022);
            Assert.That(_limits, Is.EqualTo(1));
            At(7024);
            Assert.That(_limits, Is.EqualTo(2), "1 GB more than when the user carried on");
        }

        [Test]
        public void StillRunningBeforeTheHostHasPaused_IsNotCarryingOn()
        {
            At(4096);
            At(5200);
            PauseAsAHostDoes();
            Assert.That(_monitor.IsWaitingForUser, Is.True);
            Assert.That(_limits, Is.EqualTo(1));
        }

        [Test]
        public void NothingToPause_RaisesAgainAfterTheSameGrowth()
        {
            _running = false;
            At(4096);
            _monitor.LimitHandled(paused: false);
            At(5119);
            Assert.That(_limits, Is.EqualTo(1));
            At(5121);
            Assert.That(_limits, Is.EqualTo(2));
        }

        [Test]
        public void UseThatFellBack_PausesAtTheLimitAgain()
        {
            At(4096);
            PauseAsAHostDoes();
            _running = true;
            At(4200);
            At(1000);
            At(4096);
            Assert.That(_limits, Is.EqualTo(2));
        }

        [Test]
        public void NewLimit_CountsFromItsOwnLevels()
        {
            At(3100);
            _monitor.LimitMegabytes = 8192;
            At(5000);
            Assert.That(_warnings, Is.EqualTo(1));
            Assert.That(_limits, Is.EqualTo(0));
            At(8192);
            Assert.That(_limits, Is.EqualTo(1));
        }

        [Test]
        public void UnknownReading_IsNotChecked()
        {
            At(3200);
            At(0);
            At(3200);
            Assert.That(_warnings, Is.EqualTo(1), "a reading of 0 is not memory that fell back");
        }

        [Test]
        public void Limit_TakesWholeMegabytesOnly()
        {
            Assert.That(MemoryLimitMonitor.TryParseLimit("8192", out int mb), Is.True);
            Assert.That(mb, Is.EqualTo(8192));
            Assert.That(MemoryLimitMonitor.TryParseLimit("0", out _), Is.False);
            Assert.That(MemoryLimitMonitor.TryParseLimit("-1", out _), Is.False);
            Assert.That(MemoryLimitMonitor.TryParseLimit("lots", out _), Is.False);
            Assert.That(MemoryLimitMonitor.TryParseLimit("99999999", out _), Is.False);
            Assert.That(() => _monitor.LimitMegabytes = 0, Throws.TypeOf<ArgumentOutOfRangeException>());
        }

        [Test]
        public void Check_AllocatesNothing()
        {
            At(100);
            long allocated = BytesAllocatedByChecks(1000);
            Assert.That(allocated, Is.EqualTo(0));
        }

        /// <summary>The started monitor checks by itself, on its own thread.</summary>
        [Test]
        public void Started_ChecksOnItsOwnThread()
        {
            using System.Threading.ManualResetEventSlim raised = new System.Threading.ManualResetEventSlim(false);
            _monitor.OnLimitReached += (used, limit) => raised.Set();
            _used = 4096 * Mb;
            _monitor.Start();
            Assert.That(raised.Wait(30000), Is.True);
        }

        /// <summary>
        /// The real reading counts memory that is not on the .NET heap and is not in the working
        /// set: 64 MB promised by the system and never touched.
        /// </summary>
        [Test]
        public void PrivateBytes_CountNativeMemoryNeverTouched()
        {
            const long Size = 64 * Mb;
            long before = ProcessMemory.ReadPrivateBytes();
            Assert.That(before, Is.GreaterThan(0));
            IntPtr block = Marshal.AllocHGlobal((IntPtr)Size);
            try
            {
                Assert.That(ProcessMemory.ReadPrivateBytes() - before, Is.GreaterThan(Size / 2));
            }
            finally
            {
                Marshal.FreeHGlobal(block);
            }
        }

        /// <summary>
        /// Runs the check many times and gives the bytes this thread allocated meanwhile.
        /// </summary>
        /// <remarks>
        /// Must stay a method of its own that is not inlined. <c>Assert.That</c> puts the number it
        /// is given in an object of 24 bytes, and in a Release build with both readings in the same
        /// method as the assert, that object was counted too: 24 bytes were measured with no code
        /// at all between the two readings, and 0 in a Debug build (.NET 11.0.0, 2026-12-27).
        /// </remarks>
        /// <param name="checks">
        /// How many checks to run.
        /// </param>
        /// <returns>
        /// The bytes allocated.
        /// </returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private long BytesAllocatedByChecks(int checks)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < checks; i++) _monitor.Check();
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        private void At(long megabytes)
        {
            _used = megabytes * Mb;
            _monitor.Check();
        }

        // The order a host uses: stop the run loop, then tell the monitor.
        private void PauseAsAHostDoes()
        {
            _running = false;
            _monitor.LimitHandled(paused: true);
        }
    }
}
