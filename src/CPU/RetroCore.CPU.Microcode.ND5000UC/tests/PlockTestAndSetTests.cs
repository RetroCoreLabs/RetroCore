//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// The B30's queue lock, LOCK_QUE @0o25442 -> LOCK_COM1 @0o25456, run on the real microcode:
    /// it saves SPEC,MOD, ORs 0o10040 (bit 12 PLOCK "semaphore access" + bit 5 DISDC) into it,
    /// reads the semaphore X5SEM at START_MESS, restores MOD, and writes (value | 0xFF00) back.
    /// ND-05.020.01 ch. 5: "In a test-and-set cycle, the memory is locked between the read and
    /// write cycles". The engine mirrors that as <see cref="CpuState.MemoryLockHeld"/>: set by the
    /// read under PLOCK, cleared by the write. The octobus station keeps ticking while it is held
    /// so the ND-100's SUNLOCK/TSET can never land between the two (ND5000UC run663-665).
    /// </summary>
    [TestFixture]
    public class PlockTestAndSetTests
    {
        private const int NoopEntry = 130;        // 0o202
        private const int LockQue = 0x2B22;       // 0o25442
        private const int LockRead = 0x2B32;      // 0o25462 - RD,POF of X5SEM under PLOCK
        private const int LockWrite = 0x2B37;     // 0o25467 - WR,POF of (value | 0xFF00)

        [Test]
        public void LockCom1_HoldsTheMemoryLock_FromThePlockRead_ToTheWrite()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(1024 * 1024);
            cpu.Memory = mem;
            MicroSrfConstants.Seed(cpu);

            // X5SEM is the halfword at START_MESS, a control-store constant (word 0o26) that
            // SINTRAN patches at boot; take the address from the CPU itself: LOCK_QUE+2 @0o25444
            // loads it into DPA. The fresh memory reads 0 there = free.
            uint x5sem = 0xFFFFFFFFu;

            // LOCK_QUE is CALLed from ACTIVATE; give the RETURN somewhere harmless to land.
            cpu.State.Stack1 = NoopEntry;
            cpu.State.Stack2 = NoopEntry;
            cpu.State.Stack3 = NoopEntry;
            cpu.State.Stack4 = NoopEntry;
            cpu.State.Mpc = LockQue;
            cpu.Regs.Mod = 0;

            bool sawRead = false, sawWrite = false, lockAfterRead = false, lockAfterWrite = true;
            List<int> path = new List<int>();
            for (int t = 0; t < 200 && !(sawRead && sawWrite); t++)
            {
                int mpc = cpu.State.Mpc;
                path.Add(mpc);
                cpu.Tick();
                if (mpc == 0x2B24 /* 0o25444: DPA := START_MESS */)
                {
                    x5sem = cpu.Regs.Dpa;
                }
                if (mpc == LockRead)
                {
                    sawRead = true;
                    lockAfterRead = cpu.State.MemoryLockHeld;
                    Assert.That(cpu.Regs.Mod & CpuND5000UC.ModPlockBit, Is.Not.EqualTo(0u),
                        "LOCK_COM1 must have PLOCK (modus bit 12) set when it reads X5SEM");
                }
                if (mpc == LockWrite)
                {
                    sawWrite = true;
                    lockAfterWrite = cpu.State.MemoryLockHeld;
                }
            }

            Assert.That(sawRead, Is.True, "the PLOCK read @0o25462 was never executed: " + string.Join(",", path.ConvertAll(p => System.Convert.ToString(p, 8))));
            Assert.That(lockAfterRead, Is.True, "MemoryLockHeld must be set by the read under PLOCK");
            Assert.That(sawWrite, Is.True, "the write-back @0o25467 was never executed");
            Assert.That(lockAfterWrite, Is.False, "MemoryLockHeld must be cleared by the write cycle");
            Assert.That(x5sem, Is.Not.EqualTo(0xFFFFFFFFu), "LOCK_QUE+2 @0o25444 never loaded DPA with START_MESS");
            Assert.That(mem.Read(x5sem, 2), Is.EqualTo(0xFF00u), $"the microcode takes a free X5SEM @0x{x5sem:X} with 0xFF00 (value | 0xFF00)");
        }

        [Test]
        public void PlainRead_WithoutPlock_DoesNotHoldTheLock()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(64 * 1024);
            cpu.Memory = mem;
            MicroSrfConstants.Seed(cpu);
            cpu.State.Stack1 = NoopEntry; cpu.State.Stack2 = NoopEntry; cpu.State.Stack3 = NoopEntry; cpu.State.Stack4 = NoopEntry;

            // UNLOCK_QUE @0o25505 reads X5SEM at 0o25511 with no PLOCK set - an ordinary read.
            cpu.State.Mpc = 0x2B45;   // 0o25505
            cpu.Regs.Mod = 0;
            bool sawRead = false;
            for (int t = 0; t < 60 && !sawRead; t++)
            {
                int mpc = cpu.State.Mpc;
                cpu.Tick();
                if (mpc == 0x2B49 /* 0o25511 */)
                {
                    sawRead = true;
                    Assert.That(cpu.State.MemoryLockHeld, Is.False, "a read without PLOCK must not hold the memory lock");
                }
            }
            Assert.That(sawRead, Is.True, "UNLOCK_QUE's X5SEM read @0o25511 was never executed");
        }
    }
}
