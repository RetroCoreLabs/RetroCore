//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Threading;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory;
using RetroCore.Buses.NDBus;
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// TSET on a memory several ND-5000 CPUs share.
    /// <para>
    /// ND-05.009.4 section 16.3: TSET is "lock / read operand and set status bits / set operand
    /// to all ones / unlock" and "uninterruptible by other processors". With up to four CPUs,
    /// each on its own host thread, on one shared memory, a read followed by a write lets two
    /// CPUs both find the cell free, and lets a release that lands between the two be
    /// overwritten. The store is therefore one exchange (<see cref="RAM.Exchange"/>).
    /// </para>
    /// <para>
    /// The octobus stations take X5SEM in the same memory. Each station has an
    /// <see cref="MpmWindow"/> of its own, so the lock those takes hold must belong to the
    /// memory and not to the window (<see cref="RAM.TestAndSetLock"/>).
    /// </para>
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Instructions")]
    public class TestND500_TsetSharedMemory
    {
        private const uint POOL_BYTES = 0x10000;
        private const uint SEMAPHORE = 0x3000;
        private const uint COUNTER = 0x3010;
        private const uint CODE = 0x1000;

        private static void Step(CpuND500 cpu, uint address)
        {
            cpu.regs.PC = address;
            int cycles = 0;
            do
            {
                cpu.ExecuteOneClockCycle(false);
                Assert.That(++cycles, Is.LessThan(10000), "the instruction did not finish");
            }
            while (cpu.regs.Cycles > 0);
        }

        private static CpuND500 NewCpuOn(RAM pool)
        {
            var cpu = new CpuND500(new Registers(), new SystemBusAdapter(new GenericMachineMemory(1024 * 1024)));
            cpu.SetMpmMemory(pool, POOL_BYTES);
            return cpu;
        }

        [Test]
        public void Exchange_ReturnsTheOldByte_AndStoresTheNew()
        {
            var pool = new RAM(0, POOL_BYTES, "pool");
            pool.Write(SEMAPHORE, 0x00);
            Assert.That(pool.Exchange(SEMAPHORE, 0xFF), Is.EqualTo(0x00), "the cell was free");
            Assert.That(pool.Read(SEMAPHORE), Is.EqualTo(0xFF), "and is now set");
            Assert.That(pool.Exchange(SEMAPHORE, 0xFF), Is.EqualTo(0xFF), "a second exchange finds it set");
        }

        [Test]
        public void TsetInstruction_OnSharedMemory_TakesAFreeCellOnce()
        {
            var pool = new RAM(0, POOL_BYTES, "pool");
            CpuND500 cpu = NewCpuOn(pool);
            // FD 40 40 = TSET b.0, the bytes nd100x's bridge test executes.
            pool.Write(CODE, 0xFD); pool.Write(CODE + 1, 0x40); pool.Write(CODE + 2, 0x40);
            pool.Write(SEMAPHORE, 0x00);
            cpu.regs.B = SEMAPHORE;

            Step(cpu, CODE);
            Assert.That(pool.Read(SEMAPHORE), Is.EqualTo(0xFF), "TSET set the cell to all ones");
            Assert.That(cpu.regs.ST.Z, Is.True, "Z: the cell was free");
            Assert.That(cpu.TestAndSetExchanges, Is.EqualTo(1), "through one exchange on the shared memory");

            Step(cpu, CODE);
            Assert.That(cpu.regs.ST.Z, Is.False, "a second TSET finds it taken");
            Assert.That(cpu.regs.ST.S, Is.True, "S: the old value had its top bit set");
            Assert.That(pool.Read(SEMAPHORE), Is.EqualTo(0xFF));
        }

        /// <summary>
        /// Four CPUs, four host threads, one byte semaphore guarding a counter that is
        /// incremented with a plain read and a plain write. Every increment that is lost is a
        /// moment two CPUs were inside together.
        /// </summary>
        [Test]
        public void FourCpus_OneByteSemaphore_NoIncrementIsLost()
        {
            const int CPUS = 4;
            const int ROUNDS = 20000;
            var pool = new RAM(0, POOL_BYTES, "pool");
            var cpus = new CpuND500[CPUS];
            for (int i = 0; i < CPUS; i++) cpus[i] = NewCpuOn(pool);
            cpus[0].WriteVirtualMemory(SEMAPHORE, 0);
            cpus[0].WriteVirtualMemory32(COUNTER, 0);

            var threads = new Thread[CPUS];
            var start = new ManualResetEventSlim(false);
            for (int i = 0; i < CPUS; i++)
            {
                CpuND500 cpu = cpus[i];
                threads[i] = new Thread(() =>
                {
                    start.Wait();
                    for (int n = 0; n < ROUNDS; n++)
                    {
                        while (true)
                        {
                            Assert.That(cpu.TestAndSetVirtualMemory8(SEMAPHORE, out byte old), Is.True);
                            if (old == 0) break;
                            Thread.Yield();
                        }
                        uint value = cpu.ReadVirtualMemory32(COUNTER);
                        cpu.WriteVirtualMemory32(COUNTER, value + 1);
                        cpu.WriteVirtualMemory(SEMAPHORE, 0);   // released with an ordinary store
                    }
                });
                threads[i].Start();
            }
            start.Set();
            foreach (Thread t in threads)
            {
                Assert.That(t.Join(120000), Is.True, "a CPU thread did not finish: the semaphore is stuck");
            }

            Assert.That(cpus[0].ReadVirtualMemory32(COUNTER), Is.EqualTo((uint)(CPUS * ROUNDS)),
                        "every increment under the semaphore is there");
            Assert.That(pool.Read(SEMAPHORE), Is.EqualTo(0), "and the semaphore is free at the end");
        }

        [Test]
        public void TwoWindowsOnOneMemory_ShareTheSemaphoreLock()
        {
            var pool = new RAM(0, POOL_BYTES, "pool");
            var a = new MpmWindow();
            var b = new MpmWindow();
            Assert.That(a.SemaphoreLock, Is.Not.SameAs(b.SemaphoreLock), "unattached windows have nothing to share");
            a.Attach(pool, 0, POOL_BYTES);
            b.Attach(pool, 0, POOL_BYTES);
            Assert.That(a.SemaphoreLock, Is.SameAs(b.SemaphoreLock), "two windows on one memory take one lock");
            Assert.That(a.SemaphoreLock, Is.SameAs(pool.TestAndSetLock), "and it is the memory's");

            Assert.That(a.TryTakeSemaphore(SEMAPHORE), Is.True, "station A takes X5SEM");
            Assert.That(b.TryTakeSemaphore(SEMAPHORE), Is.False, "station B finds it taken");
            a.ReleaseSemaphore(SEMAPHORE);
            Assert.That(b.TryTakeSemaphore(SEMAPHORE), Is.True, "and gets it after the release");
        }

        /// <summary>
        /// Four stations, each with its own window, take and release one X5SEM word around a
        /// plain increment - what four servicer threads do with the shared mailbox header.
        /// </summary>
        [Test]
        public void FourWindows_OneSemaphoreWord_NoIncrementIsLost()
        {
            const int STATIONS = 4;
            const int ROUNDS = 20000;
            var pool = new RAM(0, POOL_BYTES, "pool");
            var windows = new MpmWindow[STATIONS];
            for (int i = 0; i < STATIONS; i++)
            {
                windows[i] = new MpmWindow();
                windows[i].Attach(pool, 0, POOL_BYTES);
            }
            windows[0].TryWriteWord(COUNTER, 0);
            windows[0].TryWriteWord(COUNTER + 2, 0);

            var threads = new Thread[STATIONS];
            var start = new ManualResetEventSlim(false);
            for (int i = 0; i < STATIONS; i++)
            {
                MpmWindow w = windows[i];
                threads[i] = new Thread(() =>
                {
                    start.Wait();
                    for (int n = 0; n < ROUNDS; n++)
                    {
                        while (!w.TryTakeSemaphore(SEMAPHORE)) Thread.Yield();
                        uint value = ((uint)w.ReadWord(COUNTER) << 16) | w.ReadWord(COUNTER + 2);
                        value++;
                        w.TryWriteWord(COUNTER, (ushort)(value >> 16));
                        w.TryWriteWord(COUNTER + 2, (ushort)value);
                        w.ReleaseSemaphore(SEMAPHORE);
                    }
                });
                threads[i].Start();
            }
            start.Set();
            foreach (Thread t in threads)
            {
                Assert.That(t.Join(120000), Is.True, "a station thread did not finish");
            }
            uint total = ((uint)windows[0].ReadWord(COUNTER) << 16) | windows[0].ReadWord(COUNTER + 2);
            Assert.That(total, Is.EqualTo((uint)(STATIONS * ROUNDS)));
        }
    }
}
