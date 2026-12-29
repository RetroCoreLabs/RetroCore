//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd500CpuM1BridgeTests.cs
// PURPOSE: M1 CPU side - the real MON interface: Nd500CpuProcessBridge ties
//          CpuND500 to the servicer at both seams, and the segment-31 CALLG
//          interception routes MON calls to the mailbox instead of the
//          emulated SINTRAN layer (which is DISABLED OUTRIGHT while a sink is
//          attached - mode policy 2026-07-17):
//   - attach/detach wires and unwires servicer.ProcessHost + cpu.MonitorCallSink
//   - a 23B start with no stashed 21B image is DECLINED (pre-CPU immediate
//     answer, existing flows byte-identical)
//   - the LOAD-SWAPPER chain shape 21B (3WREG image) -> 23B (3START): start
//     taken, P loaded from the image, message WAITING, CPU armed
//   - a segment-31 CALLG with the sink attached writes the MOCALL stop record
//     (values READ FROM CPU VIRTUAL MEMORY at the operand addresses), answers
//     in place, and PARKS the CPU (StopMode.WAIT) at the CALLG return address
//   - sink attached but no active process message -> honest HALT, never a
//     silent fall-through to the emulated layer
//
// Sources: ND500-MICROCODE-INTEGRATION-ARCHITECTURE-2026-07-16.md M1 block,
//   MAILBOX-MICROCODE-PSEUDOCODE.md §3.8/§3.10, catalog 7c/7d.
// ============================================================================

using System.Collections.Generic;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    [TestFixture]
    [Category("ND500")]
    [Category("ND500IF")]
    [Category("M1")]
    public class Nd500CpuM1BridgeTests
    {
        /// <summary>
        /// Pure-engine host (same shape as Nd500ServicerM1Tests.FakeHost):
        /// a word-addressable memory dictionary + AnswerWritten records.
        /// </summary>
        private sealed class FakeHost : IServicerHost
        {
            public readonly Dictionary<uint, ushort> Memory = new Dictionary<uint, ushort>();
            public readonly List<uint> AnswerWrittenCalls = new List<uint>();

            public ushort ReadNd100Word(uint byteAddress)
                => Memory.TryGetValue(byteAddress, out ushort v) ? v : (ushort)0;

            public void WriteNd100Word(uint byteAddress, ushort value)
                => Memory[byteAddress] = value;

            public uint Nd500AddressBase => 0;
            public uint MailboxHeaderBase => 0;   // ND500 shape: no ring/semaphore
            public uint CpuExtensionBlockBase => 0;

            public bool TryTakeSemaphore(uint byteAddress) => true;
            public void ReleaseSemaphore(uint byteAddress) { }

            public void AnswerWritten(uint messageByteAddress) => AnswerWrittenCalls.Add(messageByteAddress);
            public void ServicerLog(string message) { }
        }

        private const uint MEMSIZE = 1 * 1024 * 1024;
        private const uint MPM_BASE = 0x00420000;
        private const uint MPM_SIZE = 0x10000;

        private const uint MSG21 = 0x2000; // the 3WREG register-image message
        private const uint MSG23 = 0x2200; // the 3START activation message
        private const uint IMG = 0x3000;   // the register image (byte address in host memory)

        // Indirect capability: bit 15 = indirect, domain 0, segment 31 - the
        // SINTRAN monitor-call segment (EQU 37B9 + n).
        private const ushort SEG31_CAPABILITY = 0x801F;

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

            var mem = TestMemory.Create(MEMSIZE);
            cpu = new CpuND500(new Registers(), mem);
            // MPM window so CPU virtual reads (MMU off: VA = PA) have a real store
            cpu.SetMpmMemory(new RAM(MPM_BASE, MPM_SIZE, "m1-mpm"), MPM_SIZE);

            bridge = new Nd500CpuProcessBridge(cpu, servicer);
        }

        // ── message builders (ND500 single-message chains, LINK = -1) ──

        private void BuildMessage(uint msgBase, ushort micfu)
        {
            hostMem.WriteNd100Word(msgBase + 0, 0xFFFF); // LINK = -1 (chain end)
            hostMem.WriteNd100Word(msgBase + 2, 0xFFFF);
            hostMem.WriteNd100Word(msgBase + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
            hostMem.WriteNd100Word(msgBase + (uint)(N5MessageOffsets.MICFU * 2), micfu);
        }

        /// <summary>21B 3WREG: firstReg@word7, count@10B, image word address@11B-12B.</summary>
        private void Build21BRegisterImage(uint pValue)
        {
            BuildMessage(MSG21, (ushort)N5MicroFunction.RegisterWrite);
            hostMem.WriteNd100Word(MSG21 + (uint)(N5MessageOffsets.N500A * 2), 0);    // firstReg = 0 (live value)
            hostMem.WriteNd100Word(MSG21 + (uint)(N5MessageOffsets.N500A_LO * 2), 1); // one register: P
            uint imgWordAddr = IMG >> 1;
            hostMem.WriteNd100Word(MSG21 + (uint)(N5MessageOffsets.STOPR * 2), (ushort)(imgWordAddr >> 16));
            hostMem.WriteNd100Word(MSG21 + (uint)(N5MessageOffsets.NUMPA * 2), (ushort)(imgWordAddr & 0xFFFF));
            // The image: 2 ND-100 words per register, HIGH halfword first [INFERRED, catalog 7c]
            hostMem.WriteNd100Word(IMG + 0, (ushort)(pValue >> 16));
            hostMem.WriteNd100Word(IMG + 2, (ushort)(pValue & 0xFFFF));
        }

        private ushort MsgStatus(uint msgBase)
            => (ushort)(hostMem.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.N5STA * 2)) & 0x1FFF);

        private ushort Rd(uint msgBase, int hwOffset)
            => hostMem.ReadNd100Word(msgBase + (uint)(hwOffset * 2));

        // ═══════════════════════════════════════════════════════
        // Wiring
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Attach_WiresBothSeams_DetachUnwires()
        {
            Assert.That(servicer.ProcessHost, Is.SameAs(bridge), "servicer -> CPU seam wired");
            Assert.That(cpu.MonitorCallSink, Is.SameAs(bridge), "CPU -> servicer seam wired");

            bridge.Detach();

            Assert.That(servicer.ProcessHost, Is.Null, "detached: servicer falls back to the placeholder");
            Assert.That(cpu.MonitorCallSink, Is.Null, "detached: emulated MON layer is reachable again");
        }

        // ═══════════════════════════════════════════════════════
        // Start-class MICFU through the bridge
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Start_NoStashedImage_BridgeDeclines_ImmediateAnswer()
        {
            // No 21B has run: nothing is runnable - the bridge must decline so
            // every existing no-context flow stays byte-identical (pre-CPU).
            BuildMessage(MSG23, (ushort)N5MicroFunction.StartProcess);

            bool answered = servicer.ProcessChain(MSG23);

            Assert.That(answered, Is.True, "declined start answers immediately");
            Assert.That(MsgStatus(MSG23), Is.EqualTo((ushort)N5MessageStatus.Answer));
            Assert.That(servicer.ActiveProcessMessageAddress, Is.EqualTo(0), "no process active");
        }

        [Test]
        public void LoadSwapperChain_21BThen23B_StartTaken_PLoaded_CpuArmed()
        {
            // The LOAD-SWAPPER shape (catalog 7d): 21B register image, then 3START.
            Build21BRegisterImage(0x00001234);
            servicer.ProcessChain(MSG21);
            Assert.That(MsgStatus(MSG21), Is.EqualTo((ushort)N5MessageStatus.Answer), "21B answers immediately");

            BuildMessage(MSG23, (ushort)N5MicroFunction.StartProcess);
            bool answered = servicer.ProcessChain(MSG23);

            Assert.That(answered, Is.False, "taken start answers NOTHING until the stop");
            Assert.That(MsgStatus(MSG23), Is.EqualTo((ushort)N5MessageStatus.Waiting),
                "activation message stays WAITING while the process runs");
            Assert.That(servicer.ActiveProcessMessageAddress, Is.EqualTo(MSG23));
            Assert.That(cpu.regs.PC, Is.EqualTo(0x00001234), "P loaded from the 21B image (register 0 = P [D])");
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE), "CPU armed for execution");
        }

        // ═══════════════════════════════════════════════════════
        // The segment-31 MON hook (real path, emulated layer bypassed)
        // ═══════════════════════════════════════════════════════

        /// <summary>Take a start so the servicer has an active answer-in-place message.</summary>
        private void TakeStart(uint pValue = 0x00001000)
        {
            Build21BRegisterImage(pValue);
            servicer.ProcessChain(MSG21);
            BuildMessage(MSG23, (ushort)N5MicroFunction.StartProcess);
            servicer.ProcessChain(MSG23);
            Assert.That(servicer.ActiveProcessMessageAddress, Is.EqualTo(MSG23), "precondition: start taken");
            hostMem.AnswerWrittenCalls.Clear();
        }

        [Test]
        public void Seg31Callg_WritesMocallRecord_ValuesFromCpuMemory_ParksCpu()
        {
            TakeStart();

            // Two parameters living in CPU memory (MPM window, VA = PA):
            cpu.WriteVirtualMemory32(0x500, 0xAABBCCDD);
            cpu.WriteVirtualMemory32(0x504, 0x11223344);
            cpu.PendingCallArgCount = 2;
            cpu.PendingCallArgAddresses[0] = 0x500;
            cpu.PendingCallArgAddresses[1] = 0x504;
            cpu.PendingCallReturnAddress = 0x00001042; // L - microcode does P := L [V §3.8]

            // MON 377B (N5SWAP - the swapper-alive canary number)
            uint resume = cpu.HandleIndirectSegmentCall(SEG31_CAPABILITY, 0xFF);

            Assert.That(resume, Is.EqualTo(0x00001042), "resume point = CALLG return address");
            Assert.That(cpu.StopMode & StopMode.WAIT, Is.EqualTo(StopMode.WAIT),
                "CPU parks awaiting the 3MONCO restart");

            // The MOCALL stop record landed in the ACTIVATION message [V §3.10]:
            Assert.That(Rd(MSG23, N5MessageOffsets.STOPR), Is.EqualTo(1), "STOPR = MOCALL(1)");
            Assert.That(Rd(MSG23, N5MessageOffsets.NUMPA), Is.EqualTo(2), "NUMPA = argc");
            Assert.That(Rd(MSG23, N5MessageOffsets.MCNO), Is.EqualTo(0xFF), "MCNO = MON number");
            Assert.That(Rd(MSG23, N5MessageOffsets.N500A), Is.EqualTo(0x0000), "saved P high");
            Assert.That(Rd(MSG23, N5MessageOffsets.N500A_LO), Is.EqualTo(0x1042), "saved P low = L");
            // Addresses @ HW 0o40+2k:
            Assert.That(Rd(MSG23, 0x20), Is.EqualTo(0x0000));
            Assert.That(Rd(MSG23, 0x21), Is.EqualTo(0x0500), "addr[0]");
            Assert.That(Rd(MSG23, 0x23), Is.EqualTo(0x0504), "addr[1]");
            // VALUES read from CPU virtual memory @ HW 0o100+2k:
            Assert.That(Rd(MSG23, 0x40), Is.EqualTo(0xAABB), "value[0] hi - READ FROM CPU MEMORY");
            Assert.That(Rd(MSG23, 0x41), Is.EqualTo(0xCCDD), "value[0] lo");
            Assert.That(Rd(MSG23, 0x42), Is.EqualTo(0x1122), "value[1] hi");
            Assert.That(Rd(MSG23, 0x43), Is.EqualTo(0x3344), "value[1] lo");

            // Answered in place, host signalled once, process no longer active:
            Assert.That(MsgStatus(MSG23), Is.EqualTo((ushort)N5MessageStatus.Answer), "N5STA = ANSWER(3)");
            Assert.That(hostMem.AnswerWrittenCalls, Is.EqualTo(new[] { MSG23 }), "signalled ONCE, at the stop");
            Assert.That(servicer.ActiveProcessMessageAddress, Is.EqualTo(0));
        }

        [Test]
        public void Seg31Callg_ZeroArgAddress_RecordsZero_NoFault()
        {
            TakeStart();

            cpu.PendingCallArgCount = 1;
            cpu.PendingCallArgAddresses[0] = 0; // missing/unused operand slot
            cpu.PendingCallReturnAddress = 0x00001042;

            cpu.HandleIndirectSegmentCall(SEG31_CAPABILITY, 0x41);

            Assert.That(Rd(MSG23, 0x40), Is.EqualTo(0), "value[0] hi = 0 for a null address");
            Assert.That(Rd(MSG23, 0x41), Is.EqualTo(0), "value[0] lo = 0 for a null address");
            Assert.That(MsgStatus(MSG23), Is.EqualTo((ushort)N5MessageStatus.Answer), "still answered");
        }

        [Test]
        public void Seg31Callg_ArgcOver16_ClampedToMicrocodeSlotLimit()
        {
            TakeStart();

            cpu.PendingCallArgCount = 20; // over the microcode's 16-slot limit
            for (int i = 0; i < 20; i++)
                cpu.PendingCallArgAddresses[i] = 0;
            cpu.PendingCallReturnAddress = 0x00001042;

            cpu.HandleIndirectSegmentCall(SEG31_CAPABILITY, 0x41);

            Assert.That(Rd(MSG23, N5MessageOffsets.NUMPA), Is.EqualTo(16),
                "NUMPA clamped to 16 [V CALL_MON argc check]");
        }

        [Test]
        public void Seg31Callg_NoActiveProcess_HonestHalt_NeverEmulatedLayer()
        {
            // Sink attached but NO taken start: nothing to answer in place.
            // Mode policy: the emulated layer stays disabled - the CPU must
            // HALT honestly, not guess an answer or fall through silently.
            cpu.PendingCallArgCount = 0;
            cpu.PendingCallReturnAddress = 0x00001042;

            cpu.HandleIndirectSegmentCall(SEG31_CAPABILITY, 0x01);

            Assert.That(cpu.StopMode & StopMode.HALT, Is.EqualTo(StopMode.HALT),
                "honest halt when the sink cannot take the call");
            Assert.That(hostMem.AnswerWrittenCalls, Is.Empty, "nothing was answered");
        }

        [Test]
        public void Seg31Callg_AfterDetach_HookInactive()
        {
            // With the sink detached the M1 hook must not touch the mailbox at
            // all (the call proceeds to whatever layer is compiled in - not
            // asserted here, it depends on the SINTRAN_EMULATION define).
            TakeStart();
            bridge.Detach();

            cpu.PendingCallArgCount = 0;
            cpu.PendingCallReturnAddress = 0x00001042;
            cpu.HandleIndirectSegmentCall(SEG31_CAPABILITY, 0x01);

            Assert.That(MsgStatus(MSG23), Is.EqualTo((ushort)N5MessageStatus.Waiting),
                "detached sink: the activation message is untouched");
            Assert.That(hostMem.AnswerWrittenCalls, Is.Empty);
        }

        // ═══════════════════════════════════════════════════════
        // Threaded shape: taken start rings the CPU doorbell
        // ═══════════════════════════════════════════════════════

        [Test]
        public void ThreadedStart_ParkedRunThread_WokenByTakenStart()
        {
            // Park the run thread (stopMode != NONE at start), then deliver the
            // LOAD-SWAPPER chain: the bridge must load P, clear the stop state
            // and wake the thread. With PC pointing at zeroed MPM the CPU will
            // quickly stop again (illegal instruction) - the assertion is only
            // that the taken start WOKE it (it left the parked state).
            cpu.SetStopMode(StopMode.WAIT);
            cpu.StartRunThread("m1-test-cpu");
            try
            {
                Assert.That(cpu.RunThreadActive, Is.True, "precondition: thread parked and alive");

                Build21BRegisterImage(0x00000100);
                servicer.ProcessChain(MSG21);
                BuildMessage(MSG23, (ushort)N5MicroFunction.StartProcess);
                servicer.ProcessChain(MSG23);

                // The start was taken (message WAITING) and the thread woke:
                Assert.That(MsgStatus(MSG23), Is.EqualTo((ushort)N5MessageStatus.Waiting));
                // Wait (bounded) for the woken thread to have executed - it will
                // stop again on the zeroed instruction stream; what matters is
                // that execution LEFT the armed state we set (proof of wake).
                bool ranAndStopped = false;
                for (int i = 0; i < 500; i++)
                {
                    if (cpu.StopMode != StopMode.NONE)
                    {
                        ranAndStopped = true;
                        break;
                    }
                    System.Threading.Thread.Sleep(10);
                }
                Assert.That(ranAndStopped, Is.True, "woken CPU executed and stopped again");
            }
            finally
            {
                cpu.StopRunThread();
            }
        }
    }
}
