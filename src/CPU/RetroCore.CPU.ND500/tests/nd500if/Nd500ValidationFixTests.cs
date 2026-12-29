//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd500ValidationFixTests.cs
// PURPOSE: Regression tests for the two confirmed findings of the M1/M2/T1
//          validation round (bus session report 2026-07-17,
//          M1-M2-T1-VALIDATION-FROM-BUS-SESSION-2026-07-17.md):
//   - DISCREPANCY 3a: a REAL SINTRAN-loaded process (14B copies + 21B image)
//     never seeds PCBTable, so its seg-31 CALLG took the DIRECT path through
//     CheckAndHandleIndirectCall and the MON sink never fired. Fixed by the
//     synthetic seg-31 capability when a sink is attached; these tests drive
//     the FULL gate (CheckAndHandleIndirectCall), not HandleIndirectSegmentCall
//     directly - exactly the coverage hole the validator identified.
//   - FLAG 1a: _inSyncMailboxProcessing was an unsynchronized bool - a
//     CPU-thread stop answer landing while the IOX thread was mid-ProcessChain
//     would be treated as "synchronous" and its completion silently skipped
//     (lost level-12 wakeup). Fixed with thread-identity (_syncMailboxThreadId);
//     the cross-thread test here fails against the old bool logic.
// ============================================================================

using System.Collections.Generic;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.Buses.NDBus;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    [TestFixture]
    [Category("ND500")]
    [Category("ND500IF")]
    [Category("M1")]
    public class Nd500ValidationFixTests
    {
        // ═══════════════════════════════════════════════════════
        // 3a: seg-31 reachability through the FULL CALLG gate
        // ═══════════════════════════════════════════════════════

        private sealed class FakeHost : IServicerHost
        {
            public readonly Dictionary<uint, ushort> Memory = new Dictionary<uint, ushort>();
            public readonly List<uint> AnswerWrittenCalls = new List<uint>();

            public ushort ReadNd100Word(uint byteAddress)
                => Memory.TryGetValue(byteAddress, out ushort v) ? v : (ushort)0;

            public void WriteNd100Word(uint byteAddress, ushort value)
                => Memory[byteAddress] = value;

            public uint Nd500AddressBase => 0;
            public uint MailboxHeaderBase => 0;
            public uint CpuExtensionBlockBase => 0;

            public bool TryTakeSemaphore(uint byteAddress) => true;
            public void ReleaseSemaphore(uint byteAddress) { }

            public void AnswerWritten(uint messageByteAddress) => AnswerWrittenCalls.Add(messageByteAddress);
            public void ServicerLog(string message) { }
        }

        private const uint MPM_BASE = 0x00420000;
        private const uint MPM_SIZE = 0x10000;
        private const uint MSG21 = 0x2000;
        private const uint MSG23 = 0x2200;
        private const uint IMG = 0x3000;

        private FakeHost hostMem;
        private Nd500MicrocodeServicer servicer;
        private CpuND500 cpu;
        private Nd500CpuProcessBridge bridge;

        [SetUp]
        public void Setup()
        {
            hostMem = new FakeHost();
            servicer = new Nd500MicrocodeServicer(hostMem, Nd500Generation.ND500);
            servicer.ContextBlockAreaBase = 0x800;   // the start of the register blocks, in SINTRAN's patched control store
            cpu = new CpuND500(new Registers(), TestMemory.Create(1024 * 1024));
            cpu.SetMpmMemory(new RAM(MPM_BASE, MPM_SIZE, "fix-mpm"), MPM_SIZE);
            bridge = new Nd500CpuProcessBridge(cpu, servicer);
        }

        /// <summary>The real load-path shape: 21B image + taken 3START, NO PCBTable seeding.</summary>
        private void TakeStartWithoutPcbSeeding()
        {
            hostMem.WriteNd100Word(MSG21 + 0, 0xFFFF);
            hostMem.WriteNd100Word(MSG21 + 2, 0xFFFF);
            hostMem.WriteNd100Word(MSG21 + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
            hostMem.WriteNd100Word(MSG21 + (uint)(N5MessageOffsets.MICFU * 2), (ushort)N5MicroFunction.RegisterWrite);
            hostMem.WriteNd100Word(MSG21 + (uint)(N5MessageOffsets.N500A * 2), 0);
            hostMem.WriteNd100Word(MSG21 + (uint)(N5MessageOffsets.N500A_LO * 2), 1);
            uint imgWordAddr = IMG >> 1;
            hostMem.WriteNd100Word(MSG21 + (uint)(N5MessageOffsets.STOPR * 2), (ushort)(imgWordAddr >> 16));
            hostMem.WriteNd100Word(MSG21 + (uint)(N5MessageOffsets.NUMPA * 2), (ushort)(imgWordAddr & 0xFFFF));
            hostMem.WriteNd100Word(IMG + 0, 0x0000);
            hostMem.WriteNd100Word(IMG + 2, 0x1000);
            servicer.ProcessChain(MSG21);

            hostMem.WriteNd100Word(MSG23 + 0, 0xFFFF);
            hostMem.WriteNd100Word(MSG23 + 2, 0xFFFF);
            hostMem.WriteNd100Word(MSG23 + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
            hostMem.WriteNd100Word(MSG23 + (uint)(N5MessageOffsets.MICFU * 2), (ushort)N5MicroFunction.StartProcess);
            servicer.ProcessChain(MSG23);
            Assert.That(servicer.ActiveProcessMessageAddress, Is.EqualTo(MSG23), "precondition: start taken");
            hostMem.AnswerWrittenCalls.Clear();
        }

        [Test]
        public void RealLoadPath_Seg31Callg_NoPcbSeeding_SinkFires_ThroughTheFullGate()
        {
            // The validator's coverage hole: the M1 tests called
            // HandleIndirectSegmentCall directly; the real CALLG goes through
            // CheckAndHandleIndirectCall, which gated on PC_INDIRECT that the
            // real load path never seeds. This test drives the FULL gate.
            TakeStartWithoutPcbSeeding();

            cpu.PendingCallArgCount = 0;
            cpu.PendingCallReturnAddress = 0x00001042;

            uint target = (31u << 27) | 0xFF; // segment 31, MON 377B (the swapper canary)
            bool isIndirect = cpu.CheckAndHandleIndirectCall(target, out uint resolved);

            Assert.That(isIndirect, Is.True, "seg-31 with a sink attached is ALWAYS the MON path");
            Assert.That(resolved, Is.EqualTo(0x00001042), "resume point = CALLG return address");
            Assert.That(cpu.StopMode & StopMode.WAIT, Is.EqualTo(StopMode.WAIT), "parked at the MON stop");
            Assert.That(hostMem.ReadNd100Word(MSG23 + (uint)(N5MessageOffsets.MCNO * 2)), Is.EqualTo(0xFF),
                "MCNO = 377B - the stop record landed");
            Assert.That(hostMem.AnswerWrittenCalls, Is.EqualTo(new[] { MSG23 }), "answered in place");
        }

        [Test]
        public void Seg31Callg_NoSink_NoPcbSeeding_StaysDirect()
        {
            // Without a sink the pre-fix behavior must be untouched: no
            // capability seeded -> direct call, no mailbox interaction.
            TakeStartWithoutPcbSeeding();
            bridge.Detach();

            uint target = (31u << 27) | 0xFF;
            bool isIndirect = cpu.CheckAndHandleIndirectCall(target, out uint resolved);

            Assert.That(isIndirect, Is.False, "no sink: unchanged direct-call behavior");
            Assert.That(resolved, Is.EqualTo(target));
            Assert.That(hostMem.AnswerWrittenCalls, Is.Empty, "mailbox untouched");
        }

        // ═══════════════════════════════════════════════════════
        // 1a: cross-thread stop answer during a synchronous activate
        // ═══════════════════════════════════════════════════════

        private sealed class BlockingProcessHost : INd500ProcessHost
        {
            public readonly System.Threading.ManualResetEventSlim EnteredStart = new System.Threading.ManualResetEventSlim(false);
            public readonly System.Threading.ManualResetEventSlim Release = new System.Threading.ManualResetEventSlim(false);

            public bool OnStartProcess(uint msgByteAddress, ushort micfu)
            {
                EnteredStart.Set();
                Release.Wait(5000); // hold the IOX thread inside ProcessChain
                return true;
            }
        }

        [Test]
        public void CrossThreadStopAnswer_DuringSyncActivate_StillFiresCompletion()
        {
            // Validation flag 1a: with the old unsynchronized bool, an answer
            // written on ANOTHER thread while the IOX thread is mid-ProcessChain
            // was treated as synchronous and its completion silently skipped -
            // a lost level-12 wakeup (fatal for the driver). The thread-identity
            // fix suppresses completion only on the activating thread itself.
            var nd500IF = new NDBusND500IF(thumbwheel: 0);
            var blocker = new BlockingProcessHost();
            nd500IF.Servicer.ProcessHost = blocker;

            uint msgByteOffset = 0x1000;
            nd500IF.WriteSharedMemoryWord(msgByteOffset + 0, 0xFFFF);
            nd500IF.WriteSharedMemoryWord(msgByteOffset + 2, 0xFFFF);
            nd500IF.WriteSharedMemoryWord(msgByteOffset + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
            nd500IF.WriteSharedMemoryWord(msgByteOffset + (uint)(N5MessageOffsets.MICFU * 2), (ushort)N5MicroFunction.StartProcess);

            uint msgWordAddr = (nd500IF.SharedMemoryStart + msgByteOffset) >> 1;

            // The IOX thread performs the activate and blocks inside ProcessChain
            var ioxThread = new System.Threading.Thread(() =>
            {
                nd500IF.Write(1, (ushort)((msgWordAddr >> 16) & 0xFF));
                nd500IF.Write(1, (ushort)(msgWordAddr & 0xFFFF));
                nd500IF.Write(5, 5); // activate + int-enable
            })
            { IsBackground = true, Name = "iox-activate" };
            ioxThread.Start();

            try
            {
                Assert.That(blocker.EnteredStart.Wait(5000), Is.True, "IOX thread reached the servicer");

                // THIS thread plays the CPU thread: a stop answer for a message
                // that is NOT part of the running synchronous activate.
                ((IServicerHost)nd500IF).AnswerWritten(0x1234);

                ushort status = nd500IF.Read(2);
                Assert.That(status & 0x0008, Is.Not.Zero,
                    "cross-thread stop answer fires FINISHED even while the IOX thread is mid-activate " +
                    "(the old bool logic silently skipped this = lost wakeup)");
            }
            finally
            {
                blocker.Release.Set();
                ioxThread.Join(5000);
            }
        }

        // ═══════════════════════════════════════════════════════
        // R2-2 (bus R2 review): the CPU must be WAIT-parked BEFORE the sink
        // answers - the microcode stops the process first, then writes the
        // record. Otherwise a fast 3MONCO/3TRACO can race the park and be
        // declined by the bridge's "not WAIT-parked" guard (process hang).
        // ═══════════════════════════════════════════════════════

        private sealed class StopModeRecordingSinks : IMonitorCallSink, ITrapSink
        {
            private readonly CpuND500 cpu;
            public StopMode SeenAtMonCall;
            public StopMode SeenAtTrap;

            public StopModeRecordingSinks(CpuND500 c) { cpu = c; }

            public bool OnMonitorCall(ushort monNumber, uint argCount, uint[] argAddresses, uint returnAddress)
            {
                SeenAtMonCall = cpu.StopMode;
                return true;
            }

            public bool OnUnhandledTrap(ushort trapNumber, uint trappingPc, uint trapAddress)
            {
                SeenAtTrap = cpu.StopMode;
                return true;
            }
        }

        [Test]
        public void MonSink_SeesWaitAlreadySet_ParkBeforeAnswer()
        {
            bridge.Detach();
            var sinks = new StopModeRecordingSinks(cpu);
            cpu.MonitorCallSink = sinks;

            cpu.PendingCallArgCount = 0;
            cpu.PendingCallReturnAddress = 0x1042;
            cpu.HandleIndirectSegmentCall(0x801F, 0x41);

            Assert.That(sinks.SeenAtMonCall & StopMode.WAIT, Is.EqualTo(StopMode.WAIT),
                "the CPU is parked BEFORE the sink runs - a restart racing the answer finds WAIT set");
        }

        [Test]
        public void MonSink_NotTaken_WaitUndone_HonestHalt()
        {
            bridge.Detach();
            var declining = new DecliningMonSink();
            cpu.MonitorCallSink = declining;

            cpu.PendingCallArgCount = 0;
            cpu.PendingCallReturnAddress = 0x1042;
            cpu.HandleIndirectSegmentCall(0x801F, 0x41);

            Assert.That(cpu.StopMode & StopMode.WAIT, Is.EqualTo(StopMode.NONE),
                "declined call: the pre-set WAIT is undone");
            Assert.That(cpu.StopMode & StopMode.HALT, Is.EqualTo(StopMode.HALT),
                "and the honest HALT stands");
        }

        private sealed class DecliningMonSink : IMonitorCallSink
        {
            public bool OnMonitorCall(ushort monNumber, uint argCount, uint[] argAddresses, uint returnAddress)
                => false;
        }

        [Test]
        public void TrapSink_SeesWaitAlreadySet_ParkBeforeAnswer()
        {
            bridge.Detach();
            var sinks = new StopModeRecordingSinks(cpu);
            cpu.TrapSink = sinks;

            cpu.RaiseTrap(CpuND500.TrapCondition.PGF, trapAddress: 0x100, dataAddress: 0x200);

            Assert.That(sinks.SeenAtTrap & StopMode.WAIT, Is.EqualTo(StopMode.WAIT),
                "trap path parks before the sink answers, same as the MON path");
        }
    }
}
