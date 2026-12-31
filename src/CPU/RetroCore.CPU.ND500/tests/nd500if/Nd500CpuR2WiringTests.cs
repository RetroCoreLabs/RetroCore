//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd500CpuR2WiringTests.cs
// PURPOSE: R2 - the ND500 3022's one-call production wiring
//          (NDBusND500IF.AttachRealCpu): AttachCpu (TAG + MPM one-array) +
//          Nd500CpuProcessBridge + run thread started PARKED, with the ND500
//          threading shape (activate synchronous on the IOX thread, stop
//          answers on the CPU thread via the servicer engine lock + the host's
//          completion thread identity).
// ============================================================================

using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.Buses.NDBus;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    [TestFixture]
    [Category("ND500")]
    [Category("ND500IF")]
    [Category("R2")]
    public class Nd500CpuR2WiringTests
    {
        [Test]
        public void AttachRealCpu_WiresEverything_ThreadParkedIdle()
        {
            var nd500IF = new NDBusND500IF(thumbwheel: 0);
            var cpu = new CpuND500(new Registers(),
                TestMemory.Create(1024 * 1024));

            var bridge = nd500IF.AttachRealCpu(cpu);
            try
            {
                Assert.That(nd500IF.Servicer.ProcessHost, Is.SameAs(bridge), "bridge wired to servicer");
                Assert.That(cpu.MonitorCallSink, Is.SameAs(bridge), "MON sink wired (emulated MON layer disabled)");
                Assert.That(cpu.TrapSink, Is.SameAs(bridge), "trap sink wired");
                Assert.That(cpu.RunThreadActive, Is.True, "run thread started");
                Assert.That(cpu.StopMode & StopMode.WAIT, Is.EqualTo(StopMode.WAIT),
                    "thread starts PARKED (WAIT = the microcode IDLE state)");
            }
            finally
            {
                bridge.Detach();
                cpu.StopRunThread();
            }
        }

        [Test]
        public void AttachRealCpu_NoThreadMode_DeterministicWiringOnly()
        {
            var nd500IF = new NDBusND500IF(thumbwheel: 0);
            var cpu = new CpuND500(new Registers(),
                TestMemory.Create(1024 * 1024));

            var bridge = nd500IF.AttachRealCpu(cpu, startRunThread: false);
            try
            {
                Assert.That(cpu.RunThreadActive, Is.False, "deterministic mode: no thread");
                Assert.That(nd500IF.Servicer.ProcessHost, Is.SameAs(bridge), "bridge still wired");
            }
            finally
            {
                bridge.Detach();
            }
        }

        /// <summary>
        /// <see cref="CpuND500"/> has no microprogram that could unlock the card, so the card does it in the write TERMINATE.
        /// </summary>
        [Test]
        public void AttachRealCpu_TerminateUnlocksInTheWrite()
        {
            NDBusND500IF nd500IF = new NDBusND500IF(thumbwheel: 0);
            CpuND500 cpu = new CpuND500(new Registers(), TestMemory.Create(1024 * 1024));
            var bridge = nd500IF.AttachRealCpu(cpu, startRunThread: false);
            try
            {
                nd500IF.Write(12, 1);   // SLOC5
                Assert.That(nd500IF.isLocked, Is.True);
                nd500IF.Write(7, 0);    // TERM5
                Assert.That(nd500IF.isLocked, Is.False);
            }
            finally
            {
                bridge.Detach();
            }
        }

        [Test]
        public void AttachRealCpu_ThreadedClassic_TakenStartWakesAndStopCompletesAsync()
        {
            // The full ND500 threaded loop through the PRODUCTION wiring:
            // ACT50 on this (IOX) thread takes the start (no FINISHED), the
            // parked CPU thread wakes and runs (garbage memory -> it stops
            // again quickly); the test then answers the stop FROM THIS THREAD
            // (cross-thread, exercising engine lock + thread-identity
            // completion) and FINISHED must appear.
            var nd500IF = new NDBusND500IF(thumbwheel: 0);
            var cpu = new CpuND500(new Registers(),
                TestMemory.Create(1024 * 1024));

            var bridge = nd500IF.AttachRealCpu(cpu);
            try
            {
                // 21B register image (P = 0x100) + 3START, real message shapes:
                uint img = 0x3000;
                nd500IF.WriteSharedMemoryWord(img + 0, 0x0000);
                nd500IF.WriteSharedMemoryWord(img + 2, 0x0100);

                uint msg21 = 0x1000;
                nd500IF.WriteSharedMemoryWord(msg21 + 0, 0xFFFF);
                nd500IF.WriteSharedMemoryWord(msg21 + 2, 0xFFFF);
                nd500IF.WriteSharedMemoryWord(msg21 + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
                nd500IF.WriteSharedMemoryWord(msg21 + (uint)(N5MessageOffsets.MICFU * 2), (ushort)N5MicroFunction.RegisterWrite);
                nd500IF.WriteSharedMemoryWord(msg21 + (uint)(N5MessageOffsets.N500A * 2), 0);
                nd500IF.WriteSharedMemoryWord(msg21 + (uint)(N5MessageOffsets.N500A_LO * 2), 1);
                uint imgWordAddr = (nd500IF.SharedMemoryStart + img) >> 1;
                nd500IF.WriteSharedMemoryWord(msg21 + (uint)(N5MessageOffsets.STOPR * 2), (ushort)(imgWordAddr >> 16));
                nd500IF.WriteSharedMemoryWord(msg21 + (uint)(N5MessageOffsets.NUMPA * 2), (ushort)(imgWordAddr & 0xFFFF));

                uint msg21WordAddr = (nd500IF.SharedMemoryStart + msg21) >> 1;
                nd500IF.Write(1, (ushort)((msg21WordAddr >> 16) & 0xFF));
                nd500IF.Write(1, (ushort)(msg21WordAddr & 0xFFFF));
                nd500IF.Write(5, 5); // activate: 21B answers synchronously
                Assert.That(nd500IF.Read(2) & 0x0008, Is.Not.Zero, "21B answered synchronously (finished)");
                nd500IF.Write(7, 0); // TERM5: release for the next activate

                uint msg23 = 0x1200;
                nd500IF.WriteSharedMemoryWord(msg23 + 0, 0xFFFF);
                nd500IF.WriteSharedMemoryWord(msg23 + 2, 0xFFFF);
                nd500IF.WriteSharedMemoryWord(msg23 + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
                nd500IF.WriteSharedMemoryWord(msg23 + (uint)(N5MessageOffsets.MICFU * 2), (ushort)N5MicroFunction.StartProcess);

                uint msg23WordAddr = (nd500IF.SharedMemoryStart + msg23) >> 1;
                nd500IF.Write(1, (ushort)((msg23WordAddr >> 16) & 0xFF));
                nd500IF.Write(1, (ushort)(msg23WordAddr & 0xFFFF));
                nd500IF.Write(5, 5); // activate: taken start - NOTHING answered

                Assert.That(nd500IF.Read(2) & 0x0008, Is.Zero,
                    "taken start: no FINISHED until the stop answers");

                // The woken CPU thread executes garbage and stops again - wait for it
                bool ranAndStopped = false;
                for (int i = 0; i < 500 && !ranAndStopped; i++)
                {
                    System.Threading.Thread.Sleep(10);
                    ranAndStopped = cpu.StopMode != StopMode.NONE;
                }
                Assert.That(ranAndStopped, Is.True, "woken CPU ran and stopped");

                // Two legitimate stop outcomes for garbage code, both async:
                // (a) an unhandled trap fired the TRAP SINK on the CPU thread -
                //     the activation message is ALREADY answered (the real
                //     cross-thread async completion, no test assistance);
                // (b) a crash without trap dispatch - the message is still
                //     WAITING and this thread answers it (cross-thread MON stop).
                if (nd500IF.Servicer.ActiveProcessMessageAddress != 0)
                {
                    bool ok = nd500IF.Servicer.AnswerMonitorCallStop(0x104, 0x41, 0, null, null);
                    Assert.That(ok, Is.True, "manual cross-thread stop answers the activation message");
                }

                // Either path: the async completion must have fired FINISHED.
                bool finished = false;
                for (int i = 0; i < 200 && !finished; i++)
                {
                    finished = (nd500IF.Read(2) & 0x0008) != 0;
                    if (!finished)
                        System.Threading.Thread.Sleep(10);
                }
                Assert.That(finished, Is.True, "async stop completion fires FINISHED (trap-sink or manual path)");
            }
            finally
            {
                bridge.Detach();
                cpu.StopRunThread();
            }
        }
    }
}
