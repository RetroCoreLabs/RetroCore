//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd500ND5000StartTests.cs
// PURPOSE: R2b - the ND-5000/SAMSON process start (the confirmed gap from the
//          octobus validation: 21B is MSG_ILLEG on Samson, so before R2b every
//          3START declined and the 5000 CPU could never run). The microcode's
//          NEWCNTXT is now modeled: 3START computes the context-block address
//          (0o4000 + 0o400*(X5CPU+1) [V GET_CNTXT B30 @013370, decode doc
//          CNTXT-BLOCK-DECODE-2026-07-17.md]) and loads the field map
//          (P/L/B/R @0x00-0x0C, I1-I4 @0x10, A1-A4 @0x20, E1-E4 @0x30,
//          CED @0x5C, CAD @0x60 - all [V] load/save symmetric).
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
    [Category("R2")]
    public class Nd500ND5000StartTests
    {
        private sealed class FakeHost : IServicerHost
        {
            /// <summary>
            /// Where SINTRAN's patched control store says the register blocks start; 0 = not loaded.
            /// </summary>
            public uint RegisterBlockStart = 0x800;

            public bool TryGetContextBlockAreaBase(out uint byteBase)
            {
                byteBase = RegisterBlockStart;
                return byteBase != 0;
            }

            public readonly Dictionary<uint, ushort> Memory = new Dictionary<uint, ushort>();
            public readonly List<uint> AnswerWrittenCalls = new List<uint>();

            public ushort ReadNd100Word(uint byteAddress)
                => Memory.TryGetValue(byteAddress, out ushort v) ? v : (ushort)0;

            public void WriteNd100Word(uint byteAddress, ushort value)
                => Memory[byteAddress] = value;

            public uint Nd500AddressBase => 0;
            // Header base 0 keeps the ND500 answer shape - the Samson ring
            // tail is covered by the octobus O1 tests; THIS fixture pins the
            // context-block start, not the answer plumbing.
            public uint MailboxHeaderBase => 0;
            public uint CpuExtensionBlockBase => 0;

            public bool TryTakeSemaphore(uint byteAddress) => true;
            public void ReleaseSemaphore(uint byteAddress) { }

            public void AnswerWritten(uint messageByteAddress) => AnswerWrittenCalls.Add(messageByteAddress);
            public void ServicerLog(string message) { }
        }

        private const uint MPM_BASE = 0x00420000;
        private const uint MPM_SIZE = 0x10000;
        private const uint MSG23 = 0x2200;

        private FakeHost hostMem;
        private Nd500MicrocodeServicer servicer;
        private CpuND500 cpu;
        private Nd500CpuProcessBridge bridge;
        private RAM mpm;

        [SetUp]
        public void Setup()
        {
            hostMem = new FakeHost();
            servicer = new Nd500MicrocodeServicer(hostMem, Nd500Generation.ND5000);
            cpu = new CpuND500(new Registers(), TestMemory.Create(1024 * 1024));
            mpm = new RAM(MPM_BASE, MPM_SIZE, "samson-mpm");
            cpu.SetMpmMemory(mpm, MPM_SIZE);
            bridge = new Nd500CpuProcessBridge(cpu, servicer);
        }

        private void BuildStartMessage(ushort x5cpu)
        {
            hostMem.WriteNd100Word(MSG23 + 0, 0xFFFF); // LINK = -1
            hostMem.WriteNd100Word(MSG23 + 2, 0xFFFF);
            hostMem.WriteNd100Word(MSG23 + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
            hostMem.WriteNd100Word(MSG23 + (uint)(N5MessageOffsets.X5CPU * 2), x5cpu);
            hostMem.WriteNd100Word(MSG23 + (uint)(N5MessageOffsets.MICFU * 2), (ushort)N5MicroFunction.StartProcess);
        }

        /// <summary>Write a 32-bit big-endian value into the MPM at an ND-500 physical byte address.</summary>
        private void WriteCtx32(uint nd500Byte, uint value)
        {
            mpm.Write(MPM_BASE + nd500Byte + 0, (byte)(value >> 24));
            mpm.Write(MPM_BASE + nd500Byte + 1, (byte)(value >> 16));
            mpm.Write(MPM_BASE + nd500Byte + 2, (byte)(value >> 8));
            mpm.Write(MPM_BASE + nd500Byte + 3, (byte)value);
        }

        private ushort MsgStatus()
            => (ushort)(hostMem.ReadNd100Word(MSG23 + (uint)(N5MessageOffsets.N5STA * 2)) & 0x1FFF);

        [Test]
        public void SamsonStart_LoadsContextBlock_TakesStart_MessageWaiting()
        {
            // X5CPU = 0 -> idx 1 -> ctx = 0o4000 + 0o400 = 0x900 bytes [V formula]
            const uint ctx = 0x900;
            WriteCtx32(ctx + 0x00, 0x00001234); // P
            WriteCtx32(ctx + 0x04, 0x00001100); // L
            WriteCtx32(ctx + 0x08, 0x00002000); // B
            WriteCtx32(ctx + 0x0C, 0x00003000); // R
            WriteCtx32(ctx + 0x10, 0x11111111); // X1/I1
            WriteCtx32(ctx + 0x1C, 0x44444444); // X4/I4
            WriteCtx32(ctx + 0x20, 0xAAAA0001); // A1
            WriteCtx32(ctx + 0x30, 0xEEEE0001); // E1
            WriteCtx32(ctx + 0x5C, 0x00000002); // CED
            WriteCtx32(ctx + 0x60, 0x00000003); // CAD
            BuildStartMessage(x5cpu: 0);

            bool answered = servicer.ProcessChain(MSG23);

            Assert.That(answered, Is.False, "taken start answers nothing until the stop");
            Assert.That(MsgStatus(), Is.EqualTo((ushort)N5MessageStatus.Waiting), "message stays WAITING");
            Assert.That(servicer.ActiveProcessMessageAddress, Is.EqualTo(MSG23));
            Assert.That(cpu.regs.PC, Is.EqualTo(0x00001234), "P @0x00 [V]");
            Assert.That(cpu.regs.L, Is.EqualTo(0x00001100), "L @0x04 [V]");
            Assert.That(cpu.regs.B, Is.EqualTo(0x00002000), "B @0x08 [V]");
            Assert.That(cpu.regs.R, Is.EqualTo(0x00003000), "R @0x0C [V]");
            Assert.That(cpu.regs.I1, Is.EqualTo(0x11111111), "X1/I1 @0x10 [V]");
            Assert.That(cpu.regs.I4, Is.EqualTo(0x44444444), "X4/I4 @0x1C [V]");
            Assert.That(cpu.regs.A1, Is.EqualTo(0xAAAA0001), "A1 @0x20 [V]");
            Assert.That(cpu.regs.E1, Is.EqualTo(0xEEEE0001), "E1 @0x30 [V]");
            Assert.That(cpu.regs.CED, Is.EqualTo(2), "CED @0x5C [V]");
            Assert.That(cpu.regs.CAD, Is.EqualTo(3), "CAD @0x60 [V]");
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE), "CPU armed - EXECUTE at loaded P");
        }

        [Test]
        public void SamsonStart_CpuNumberSelectsContextBlock()
        {
            // X5CPU = 2 -> idx 3 -> ctx = 0x800 + 3*0x100 = 0xB00
            const uint ctx = 0xB00;
            WriteCtx32(ctx + 0x00, 0x00004321); // P
            BuildStartMessage(x5cpu: 2);

            servicer.ProcessChain(MSG23);

            Assert.That(cpu.regs.PC, Is.EqualTo(0x00004321),
                "per-CPU stride: ctx = 0o4000 + 0o400*(X5CPU+1)");
        }

        [Test]
        public void SamsonStart_RegisterBlockAddressNotKnown_IsRefused_AndReadsNoOtherMemory()
        {
            // The control store is not loaded, so nobody has told where the blocks are. A program
            // address stands at the place that was made up until 2026-12-29 (0x800 + 0x100): it
            // must not be started.
            hostMem.RegisterBlockStart = 0;
            WriteCtx32(0x900, 0x00001234);
            BuildStartMessage(x5cpu: 0);

            bool answered = servicer.ProcessChain(MSG23);

            Assert.That(answered, Is.True, "a refused start is answered at once");
            Assert.That(MsgStatus(), Is.EqualTo((ushort)N5MessageStatus.ErrorAnswer), "answered as an error");
            Assert.That(servicer.LastStartTaken, Is.False);
            Assert.That(cpu.regs.PC, Is.Not.EqualTo(0x00001234u), "nothing was loaded from unrelated memory");
            Assert.Throws<System.InvalidOperationException>(() => servicer.GetProcessContextAddress(0));
        }

        [Test]
        public void SamsonStart_UninitializedContext_Declines_ImmediateAnswer()
        {
            // No context written (P reads 0): the bridge declines [D guard] and
            // the servicer answers the visible placeholder way - the pre-R2b
            // behavior for anything not actually runnable.
            BuildStartMessage(x5cpu: 0);

            bool answered = servicer.ProcessChain(MSG23);

            Assert.That(answered, Is.True, "declined start answers immediately");
            Assert.That(MsgStatus(), Is.EqualTo((ushort)N5MessageStatus.Answer));
            Assert.That(servicer.ActiveProcessMessageAddress, Is.EqualTo(0));
        }

        [Test]
        public void SamsonStart_ThenMonStop_AnswersTheStartMessage()
        {
            // The Samson loop closes exactly like the ND500 one: taken start
            // -> seg-31 CALLG -> MOCALL record in the SAME activation message.
            const uint ctx = 0x900;
            WriteCtx32(ctx + 0x00, 0x00001234);
            BuildStartMessage(x5cpu: 0);
            servicer.ProcessChain(MSG23);
            Assert.That(servicer.ActiveProcessMessageAddress, Is.EqualTo(MSG23), "precondition");

            cpu.PendingCallArgCount = 0;
            cpu.PendingCallReturnAddress = 0x00001240;
            cpu.HandleIndirectSegmentCall(0x801F, 0x41); // MON 101B

            Assert.That(MsgStatus(), Is.EqualTo((ushort)N5MessageStatus.Answer), "stop answered in place");
            Assert.That(hostMem.ReadNd100Word(MSG23 + (uint)(N5MessageOffsets.MCNO * 2)), Is.EqualTo(0x41));
            Assert.That(cpu.StopMode & StopMode.WAIT, Is.EqualTo(StopMode.WAIT), "parked");
        }

        [Test]
        public void SamsonTrapContinue_OnParkedProcess_ResumesInPlace_NoStaleReload()
        {
            // R2-6, Samson shape: until CNTXTSAVE-on-stop exists the context
            // block is stale once the process runs - 25B on a parked process
            // must resume the LIVE register state, not reload the block.
            const uint ctx = 0x900;
            WriteCtx32(ctx + 0x00, 0x00001234); // block P (would be the stale rewind target)
            BuildStartMessage(x5cpu: 0);
            servicer.ProcessChain(MSG23);
            Assert.That(cpu.regs.PC, Is.EqualTo(0x00001234), "precondition: started from the block");

            // Park at a MON stop, then mark the live P.
            cpu.PendingCallArgCount = 0;
            cpu.PendingCallReturnAddress = 0x00001240;
            cpu.HandleIndirectSegmentCall(0x801F, 0x41);
            Assert.That(cpu.StopMode & StopMode.WAIT, Is.EqualTo(StopMode.WAIT), "precondition: parked");
            cpu.regs.PC = 0x00003333; // the live (post-stop) P

            const uint MSG25 = 0x2600;
            hostMem.WriteNd100Word(MSG25 + 0, 0xFFFF);
            hostMem.WriteNd100Word(MSG25 + 2, 0xFFFF);
            hostMem.WriteNd100Word(MSG25 + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
            hostMem.WriteNd100Word(MSG25 + (uint)(N5MessageOffsets.X5CPU * 2), 0);
            hostMem.WriteNd100Word(MSG25 + (uint)(N5MessageOffsets.MICFU * 2), (ushort)N5MicroFunction.TrapContinue);
            servicer.ProcessChain(MSG25);

            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE), "resumed");
            Assert.That(cpu.regs.PC, Is.EqualTo(0x00003333),
                "live P preserved - NOT rewound to the stale block's 0x1234 (R2-6/R2-5)");
        }

        [Test]
        public void WaitMonitorCallRestart_NamingAnotherProcess_SwitchesToItFirst()
        {
            // Two users each running LED-NEW, 2026-09-19: SINTRAN's 26B wake for process 1 arrived
            // while another process was loaded. The 26B path resumed whatever was loaded, so the
            // named process never ran again and the first user's LED hung. 26B must run the same
            // context-switch prologue as 24B (microcode 011473B).
            const uint ctx0 = 0x900;
            const uint ctx1 = 0xA00; // X5CPU = 1 -> ctx = 0x800 + 2*0x100
            WriteCtx32(ctx0 + 0x00, 0x00001234);
            WriteCtx32(ctx1 + 0x00, 0x00005678);
            BuildStartMessage(x5cpu: 0);
            servicer.ProcessChain(MSG23);

            cpu.PendingCallArgCount = 0;
            cpu.PendingCallReturnAddress = 0x00001240;
            cpu.HandleIndirectSegmentCall(0x801F, 0x41);
            Assert.That(cpu.StopMode & StopMode.WAIT, Is.EqualTo(StopMode.WAIT), "precondition: parked");

            const uint MSG26 = 0x2600;
            hostMem.WriteNd100Word(MSG26 + 0, 0xFFFF);
            hostMem.WriteNd100Word(MSG26 + 2, 0xFFFF);
            hostMem.WriteNd100Word(MSG26 + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
            hostMem.WriteNd100Word(MSG26 + (uint)(N5MessageOffsets.X5CPU * 2), 1);
            hostMem.WriteNd100Word(MSG26 + (uint)(N5MessageOffsets.MICFU * 2), (ushort)N5MicroFunction.WaitMonitorCall);
            servicer.ProcessChain(MSG26);

            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE), "resumed");
            Assert.That(cpu.regs.PC, Is.EqualTo(0x00005678),
                "the process NAMED by the 26B message runs, not the one that happened to be loaded");
        }

        [Test]
        public void SamsonStart_CedCad_MaskedToDomainByte()
        {
            // Bus R2 review flag R2-4: NEW_CED/NEW_CAD are BYTE transfers [V] -
            // dirty high words in the block must not create phantom domains.
            const uint ctx = 0x900;
            WriteCtx32(ctx + 0x00, 0x00001234); // P
            WriteCtx32(ctx + 0x5C, 0xDEADBE02); // CED with garbage high bytes
            WriteCtx32(ctx + 0x60, 0xFFFFFF03); // CAD with garbage high bytes
            BuildStartMessage(x5cpu: 0);

            servicer.ProcessChain(MSG23);

            Assert.That(cpu.regs.CED, Is.EqualTo(2), "CED masked to the domain byte");
            Assert.That(cpu.regs.CAD, Is.EqualTo(3), "CAD masked to the domain byte");
        }

        [Test]
        public void Samson21B_StillIlleg_5ERANSWER()
        {
            // The generation table is untouched by R2b: 21B stays MSG_ILLEG on
            // Samson [V both listings] - the context path replaces it, it does
            // not resurrect it.
            hostMem.WriteNd100Word(MSG23 + 0, 0xFFFF);
            hostMem.WriteNd100Word(MSG23 + 2, 0xFFFF);
            hostMem.WriteNd100Word(MSG23 + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
            hostMem.WriteNd100Word(MSG23 + (uint)(N5MessageOffsets.MICFU * 2), (ushort)N5MicroFunction.RegisterWrite);

            servicer.ProcessChain(MSG23);

            Assert.That(MsgStatus(), Is.EqualTo((ushort)N5MessageStatus.ErrorAnswer),
                "21B on the ND-5000 = MSG_ILLEG = 5ERANSWER");
        }
    }
}
