//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd500CpuM2RestartTests.cs
// PURPOSE: M2 - the 3MONCO (24B, MSG_CONMC) restart-after-MON-call closing the
//          MON round-trip loop [V MAILBOX-MICROCODE-PSEUDOCODE.md §3.8 restart
//          + the decoded write-back loop MSG_CONMC_33/4/5 015734-015751]:
//   - FUNCV (32-bit @ HW 0o13-0o14) -> the process's X1/I1 (015721: D,X1)
//   - KFLIP (@ HW 0o11) -> the K flag (015727/015731 - CALLG error convention)
//   - NUMPA re-used as WRITE-BACK MASK: bit k => 32-bit value @0o100+2k is
//     written to the 32-bit address @0o40+2k in PROCESS memory (carver R6)
//   - the restart message is NOT answered: it becomes the process's new
//     answer-in-place target and MICFU is rewritten 23B (MSG_CON10 bookkeeping)
//   - a CPU that is not WAIT-parked declines -> pre-CPU immediate answer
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
    [Category("M2")]
    public class Nd500CpuM2RestartTests
    {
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

        private const uint MEMSIZE = 1 * 1024 * 1024;
        private const uint MPM_BASE = 0x00420000;
        private const uint MPM_SIZE = 0x10000;

        private const uint MSG21 = 0x2000; // 3WREG register image
        private const uint MSG23 = 0x2200; // 3START activation
        private const uint MSG24 = 0x2400; // 3MONCO restart
        private const uint IMG = 0x3000;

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
            cpu.SetMpmMemory(new RAM(MPM_BASE, MPM_SIZE, "m2-mpm"), MPM_SIZE);

            bridge = new Nd500CpuProcessBridge(cpu, servicer);
        }

        private void BuildMessage(uint msgBase, ushort micfu)
        {
            hostMem.WriteNd100Word(msgBase + 0, 0xFFFF); // LINK = -1
            hostMem.WriteNd100Word(msgBase + 2, 0xFFFF);
            hostMem.WriteNd100Word(msgBase + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
            hostMem.WriteNd100Word(msgBase + (uint)(N5MessageOffsets.MICFU * 2), micfu);
        }

        private ushort MsgStatus(uint msgBase)
            => (ushort)(hostMem.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.N5STA * 2)) & 0x1FFF);

        /// <summary>Drive the process to a parked MON stop: 21B image, 3START taken, seg-31 CALLG.</summary>
        private void ParkAtMonStop()
        {
            BuildMessage(MSG21, (ushort)N5MicroFunction.RegisterWrite);
            hostMem.WriteNd100Word(MSG21 + (uint)(N5MessageOffsets.N500A * 2), 0);
            hostMem.WriteNd100Word(MSG21 + (uint)(N5MessageOffsets.N500A_LO * 2), 1);
            uint imgWordAddr = IMG >> 1;
            hostMem.WriteNd100Word(MSG21 + (uint)(N5MessageOffsets.STOPR * 2), (ushort)(imgWordAddr >> 16));
            hostMem.WriteNd100Word(MSG21 + (uint)(N5MessageOffsets.NUMPA * 2), (ushort)(imgWordAddr & 0xFFFF));
            hostMem.WriteNd100Word(IMG + 0, 0x0000);
            hostMem.WriteNd100Word(IMG + 2, 0x1000); // P = 0x1000
            servicer.ProcessChain(MSG21);

            BuildMessage(MSG23, (ushort)N5MicroFunction.StartProcess);
            servicer.ProcessChain(MSG23);
            Assert.That(servicer.ActiveProcessMessageAddress, Is.EqualTo(MSG23), "precondition: start taken");

            cpu.PendingCallArgCount = 1;
            cpu.PendingCallArgAddresses[0] = 0x600;
            cpu.PendingCallReturnAddress = 0x00001042;
            cpu.HandleIndirectSegmentCall(SEG31_CAPABILITY, 0x41); // MON 101B
            Assert.That(cpu.StopMode & StopMode.WAIT, Is.EqualTo(StopMode.WAIT), "precondition: parked at MON stop");
            Assert.That(MsgStatus(MSG23), Is.EqualTo((ushort)N5MessageStatus.Answer), "precondition: stop answered");
            hostMem.AnswerWrittenCalls.Clear();
        }

        /// <summary>24B restart message: KFLIP@0o11, mask@0o12, FUNCV@0o13-0o14, pairs @0o40/0o100.</summary>
        private void Build24BRestart(uint funcv, ushort kflip, ushort mask,
            (uint addr, uint value)[] pairs = null)
        {
            BuildMessage(MSG24, (ushort)N5MicroFunction.MonitorCallContinue);
            hostMem.WriteNd100Word(MSG24 + (uint)(N5MessageOffsets.STOPR * 2), kflip);
            hostMem.WriteNd100Word(MSG24 + (uint)(N5MessageOffsets.NUMPA * 2), mask);
            hostMem.WriteNd100Word(MSG24 + (uint)(N5MessageOffsets.MCNO * 2), (ushort)(funcv >> 16));
            hostMem.WriteNd100Word(MSG24 + (uint)(N5MessageOffsets.MSWMC * 2), (ushort)(funcv & 0xFFFF));
            if (pairs == null)
                return;
            for (uint k = 0; k < pairs.Length; k++)
            {
                uint addrSlot = MSG24 + (0x40u + 4u * k);
                uint valSlot = MSG24 + (0x80u + 4u * k);
                hostMem.WriteNd100Word(addrSlot, (ushort)(pairs[k].addr >> 16));
                hostMem.WriteNd100Word(addrSlot + 2, (ushort)(pairs[k].addr & 0xFFFF));
                hostMem.WriteNd100Word(valSlot, (ushort)(pairs[k].value >> 16));
                hostMem.WriteNd100Word(valSlot + 2, (ushort)(pairs[k].value & 0xFFFF));
            }
        }

        // ═══════════════════════════════════════════════════════
        // The taken restart
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Restart_DeliversFuncvToI1_SetsK_Resumes_MessageBecomesActive()
        {
            ParkAtMonStop();
            Build24BRestart(funcv: 0xDEADBEEF, kflip: 1, mask: 0);

            bool answered = servicer.ProcessChain(MSG24);

            Assert.That(answered, Is.False, "a taken restart ANSWERS nothing (answer at the NEXT stop)");
            Assert.That(cpu.regs.I1, Is.EqualTo(0xDEADBEEF), "FUNCV -> X1/I1 [V 015721 D,X1]");
            Assert.That(cpu.regs.ST.K, Is.True, "KFLIP != 0 -> K set (error convention)");
            Assert.That(cpu.StopMode & StopMode.WAIT, Is.EqualTo(StopMode.NONE), "un-parked");
            Assert.That(servicer.ActiveProcessMessageAddress, Is.EqualTo(MSG24),
                "the restart message is the NEW answer-in-place target");
            Assert.That(MsgStatus(MSG24), Is.EqualTo((ushort)N5MessageStatus.Waiting),
                "restart message stays WAITING while the process runs");
            Assert.That(hostMem.ReadNd100Word(MSG24 + (uint)(N5MessageOffsets.MICFU * 2)), Is.EqualTo(0x13),
                "MSG_CON10 bookkeeping: MICFU rewritten 23B [V 015715]");
            Assert.That(hostMem.AnswerWrittenCalls, Is.Empty, "no completion at restart");
        }

        [Test]
        public void Restart_KflipZero_ClearsK()
        {
            ParkAtMonStop();
            cpu.regs.ST.K = true; // stale error flag from before
            Build24BRestart(funcv: 0, kflip: 0, mask: 0);

            servicer.ProcessChain(MSG24);

            Assert.That(cpu.regs.ST.K, Is.False, "KFLIP == 0 -> K cleared [V K,ZRO path]");
        }

        [Test]
        public void Restart_WriteBackMask_WritesSelectedPairsToProcessMemory()
        {
            ParkAtMonStop();
            // Mask 0b101: params 0 and 2 written back, param 1 skipped.
            Build24BRestart(funcv: 0, kflip: 0, mask: 0b101, pairs: new[]
            {
                (0x700u, 0xCAFED00Du),
                (0x704u, 0x11111111u), // NOT selected by the mask
                (0x708u, 0x22334455u),
            });
            // Pair SLOTS are indexed by parameter k (bit k => slot k), so slot 1
            // holds the skipped pair and slots 0/2 hold the written ones.
            cpu.WriteVirtualMemory32(0x704, 0x99999999); // sentinel for the skipped slot

            servicer.ProcessChain(MSG24);

            Assert.That(cpu.ReadVirtualMemory32(0x700), Is.EqualTo(0xCAFED00D), "bit 0 -> slot 0 written");
            Assert.That(cpu.ReadVirtualMemory32(0x704), Is.EqualTo(0x99999999), "bit 1 clear -> slot 1 untouched");
            Assert.That(cpu.ReadVirtualMemory32(0x708), Is.EqualTo(0x22334455), "bit 2 -> slot 2 written");
        }

        [Test]
        public void Restart_ThenNextMonStop_AnswersTheRestartMessage()
        {
            // The full loop: MON stop answered MSG23; restart via MSG24; the
            // process's NEXT stop must answer MSG24 (answer-in-place chain).
            ParkAtMonStop();
            Build24BRestart(funcv: 0, kflip: 0, mask: 0);
            servicer.ProcessChain(MSG24);

            cpu.PendingCallArgCount = 0;
            cpu.PendingCallReturnAddress = 0x00001100;
            cpu.HandleIndirectSegmentCall(SEG31_CAPABILITY, 0x02); // next MON call

            Assert.That(MsgStatus(MSG24), Is.EqualTo((ushort)N5MessageStatus.Answer),
                "the restart message is answered at the next stop");
            Assert.That(hostMem.ReadNd100Word(MSG24 + (uint)(N5MessageOffsets.MCNO * 2)), Is.EqualTo(2),
                "MCNO of the new stop record");
            Assert.That(hostMem.AnswerWrittenCalls, Is.EqualTo(new[] { MSG24 }));
            Assert.That(servicer.ActiveProcessMessageAddress, Is.EqualTo(0));
        }

        // ═══════════════════════════════════════════════════════
        // Declines fall back to the pre-CPU immediate answer
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Restart_CpuNotParked_Declines_ImmediateAnswer()
        {
            // No MON stop happened - the CPU is not WAIT-parked; resuming
            // nothing must decline and answer the placeholder way.
            Build24BRestart(funcv: 0x12345678, kflip: 1, mask: 0);

            bool answered = servicer.ProcessChain(MSG24);

            Assert.That(answered, Is.True, "declined restart answers immediately");
            Assert.That(MsgStatus(MSG24), Is.EqualTo((ushort)N5MessageStatus.Answer));
            Assert.That(cpu.regs.I1, Is.EqualTo(0), "I1 untouched - nothing was resumed");
            Assert.That(servicer.ActiveProcessMessageAddress, Is.EqualTo(0));
        }

        [Test]
        public void Restart_NoProcessHost_ImmediateAnswer_PreM2Behavior()
        {
            bridge.Detach();
            Build24BRestart(funcv: 0x12345678, kflip: 1, mask: 0);

            bool answered = servicer.ProcessChain(MSG24);

            Assert.That(answered, Is.True);
            Assert.That(MsgStatus(MSG24), Is.EqualTo((ushort)N5MessageStatus.Answer),
                "without a host, 24B answers immediately exactly as before M2");
        }

        // ═══════════════════════════════════════════════════════
        // 26B 3WMONCO (MSG_CONWR): the 24B restart + the decoded block copy
        // [V bus-session decode 015752-016004: source = ND-100 word addr
        // @HW 0o140 (ABUFA), dest = 26ADD @HW 0o15-0o16, count = 26NRB bytes
        // @HW 0o17; >=0x2000 guard skips the copy, resumes K=1 X1=0o174]
        // ═══════════════════════════════════════════════════════

        private const uint MSG26 = 0x2800; // the 3WMONCO restart message
        private const uint BUF = 0x4000;   // the ND-100-side answer buffer (ABUFA target)

        private void Build26BRestart(uint funcv, ushort kflip, uint destAddr, ushort byteCount)
        {
            BuildMessage(MSG26, (ushort)N5MicroFunction.WaitMonitorCall);
            hostMem.WriteNd100Word(MSG26 + (uint)(N5MessageOffsets.STOPR * 2), kflip);
            hostMem.WriteNd100Word(MSG26 + (uint)(N5MessageOffsets.NUMPA * 2), 0); // no write-back pairs
            hostMem.WriteNd100Word(MSG26 + (uint)(N5MessageOffsets.MCNO * 2), (ushort)(funcv >> 16));
            hostMem.WriteNd100Word(MSG26 + (uint)(N5MessageOffsets.MSWMC * 2), (ushort)(funcv & 0xFFFF));
            hostMem.WriteNd100Word(MSG26 + 0x1A, (ushort)(destAddr >> 16));   // 26ADD hi @ HW 0o15
            hostMem.WriteNd100Word(MSG26 + 0x1C, (ushort)(destAddr & 0xFFFF)); // 26ADD lo @ HW 0o16
            hostMem.WriteNd100Word(MSG26 + 0x1E, byteCount);                   // 26NRB @ HW 0o17
            uint bufWordAddr = BUF >> 1;
            hostMem.WriteNd100Word(MSG26 + 0xC0, (ushort)(bufWordAddr >> 16)); // ABUFA @ HW 0o140
            hostMem.WriteNd100Word(MSG26 + 0xC2, (ushort)(bufWordAddr & 0xFFFF));
        }

        [Test]
        public void WaitRestart_26B_CopiesAnswerData_ThenResumes()
        {
            ParkAtMonStop();
            // 6 bytes of answer data in the ND-100 buffer (big-endian words)
            hostMem.WriteNd100Word(BUF + 0, 0x1122);
            hostMem.WriteNd100Word(BUF + 2, 0x3344);
            hostMem.WriteNd100Word(BUF + 4, 0x5566);
            Build26BRestart(funcv: 0xCAFE0000, kflip: 0, destAddr: 0x700, byteCount: 6);

            bool answered = servicer.ProcessChain(MSG26);

            Assert.That(answered, Is.False, "taken 3WMONCO answers nothing (answer at next stop)");
            Assert.That(cpu.ReadVirtualMemory32(0x700), Is.EqualTo(0x11223344),
                "answer data copied into process memory BEFORE the resume");
            Assert.That(cpu.ReadVirtualMemory16(0x704), Is.EqualTo(0x5566), "byte tail copied");
            Assert.That(cpu.regs.I1, Is.EqualTo(0xCAFE0000), "FUNCV delivered like 24B");
            Assert.That(cpu.StopMode & StopMode.WAIT, Is.EqualTo(StopMode.NONE), "un-parked");
            Assert.That(servicer.ActiveProcessMessageAddress, Is.EqualTo(MSG26),
                "3WMONCO message is the new answer-in-place target");
            Assert.That(hostMem.ReadNd100Word(MSG26 + (uint)(N5MessageOffsets.MICFU * 2)), Is.EqualTo(0x13),
                "MICFU rewritten 23B (MSG_CON10 bookkeeping)");
        }

        [Test]
        public void WaitRestart_26B_OversizeGuard_SkipsCopy_ResumesWithError()
        {
            ParkAtMonStop();
            cpu.WriteVirtualMemory32(0x700, 0x99999999); // sentinel - must NOT be overwritten
            Build26BRestart(funcv: 0xCAFE0000, kflip: 0, destAddr: 0x700, byteCount: 0x2000);

            bool answered = servicer.ProcessChain(MSG26);

            Assert.That(answered, Is.False, "the guard does NOT reject the message [V]");
            Assert.That(cpu.ReadVirtualMemory32(0x700), Is.EqualTo(0x99999999), "copy skipped");
            Assert.That(cpu.regs.I1, Is.EqualTo(0x7C), "X1 := 0o174 (forced error result) [V]");
            Assert.That(cpu.regs.ST.K, Is.True, "K := 1 [V]");
            Assert.That(cpu.StopMode & StopMode.WAIT, Is.EqualTo(StopMode.NONE),
                "process still RESUMES - oversize is an in-band error, not a stop");
        }

        // ═══════════════════════════════════════════════════════
        // 26B whose answer copy lands on a MISSING page
        // ═══════════════════════════════════════════════════════

        private const uint PSTP_BASE = 0x60000;   // guest PST, all zero = every entry a page fault
        private const int COPY_PSN = 5;           // physical segment the copy target maps to
        private const uint COPY_PFN = 0x40;       // page it gets once "paged in" (phys 0x20000)
        private const uint COPY_DEST = 0x08000100; // logical segment 1, offset 0x100

        /// <summary>Data MMU on; segment 1 of the running domain points at PSN 5, whose PST entry is zero.</summary>
        private void MapCopyTargetToAbsentPage()
        {
            cpu.PSTP = PSTP_BASE;
            cpu.SetDataCapability(cpu.regs.CED, 1, (ushort)(0x8000 /* DC_WRP */ | COPY_PSN));
            cpu.EnableDataMMU();
        }

        /// <summary>What the swapper's page-in does for this test: give PSN 5 a direct page.</summary>
        private void PageInCopyTarget()
        {
            // PS_AZI (mode 0) + PFN, in the width the walk reads (CpuND500.ReadPstEntry).
            if (cpu.Nd500HalfwordTables)
            {
                cpu.WritePhysicalByteForMonitor(PSTP_BASE + COPY_PSN * 2, (byte)(COPY_PFN >> 8));
                cpu.WritePhysicalByteForMonitor(PSTP_BASE + COPY_PSN * 2 + 1, (byte)COPY_PFN);
                return;
            }
            uint at = PSTP_BASE + COPY_PSN * 4;
            cpu.WritePhysicalByteForMonitor(at, (byte)(COPY_PFN >> 24));
            cpu.WritePhysicalByteForMonitor(at + 1, (byte)(COPY_PFN >> 16));
            cpu.WritePhysicalByteForMonitor(at + 2, (byte)(COPY_PFN >> 8));
            cpu.WritePhysicalByteForMonitor(at + 3, (byte)COPY_PFN);
        }

        /// <summary>
        /// A 26B whose answer copy hits a missing page must be answered as a PAGE-FAULT TRAP STOP
        /// on the 26B message itself, keep MICFU 26B, leave the process parked with P unmoved -
        /// and the same 26B sent again after the page-in must then copy everything and resume.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The microcode, MICRO-5800-B30: MSG_CONWR (015703) does NEWCNTXT and ADR_MESS, so the 26B
        /// message is the current message, then the copy MSG_CONWR_1 (015752-016004) writes the
        /// bytes into process memory through the MMU. A missing page traps there, and the trap
        /// stop is written on the current message. MSG_CON10 (015715 addresses message byte 0x0C,
        /// 015716 writes the constant 0x0013 = 23B there) comes AFTER the copy, just before
        /// EXECUTE, so a copy that trapped never reaches it and MICFU stays 26B.
        /// </para>
        /// <para>
        /// SINTRAN depends on that: SWPDECODER (MP-P2-N500.NPL, near 135641) sees a 46B trap on
        /// a message whose MICFU is 3WMONCO, restores 26NRB/26ADD from SM26N/SM26A after the
        /// page-in and sends the same 26B again. With 23B in MICFU it takes the start path
        /// instead and the copy is never done again.
        /// </para>
        /// <para>
        /// MEASURED in nd100x/nd500x on 2026-11-03 (Backup Manager B02, first COPY): fault at
        /// 0x0805F39C, swapper MON 377B, the 26B resent, all 42 bytes written, and the program
        /// carried on. Before the fix the bytes on the missing page were skipped and the
        /// program read zeros.
        /// </para>
        /// <para>
        /// The resend restores only what SINTRAN restores (N5STA, 26ADD, 26NRB). FUNCV is not
        /// asserted on the resend: whether the microcode reads it again there (the TESTOBJ 38
        /// branch at 015720) is NOT VERIFIED.
        /// </para>
        /// </remarks>
        [Test]
        public void WaitRestart_26B_CopyHitsMissingPage_TrapStopOnTheMessage_ThenResendCompletes()
        {
            ParkAtMonStop();
            uint parkedP = cpu.regs.PC;
            MapCopyTargetToAbsentPage();
            hostMem.WriteNd100Word(BUF + 0, 0x1122);
            hostMem.WriteNd100Word(BUF + 2, 0x3344);
            Build26BRestart(funcv: 0xCAFE0000, kflip: 0, destAddr: COPY_DEST, byteCount: 4);

            servicer.ProcessChain(MSG26);

            Assert.That(MsgStatus(MSG26), Is.EqualTo((ushort)N5MessageStatus.Answer),
                "the trap stop is answered on the 26B message itself");
            Assert.That(hostMem.ReadNd100Word(MSG26 + (uint)(N5MessageOffsets.STOPR * 2)), Is.EqualTo(2),
                "STOPR = TRAPCODE(2)");
            Assert.That(hostMem.ReadNd100Word(MSG26 + (uint)(N5MessageOffsets.TRAPN * 2)), Is.EqualTo(38),
                "TRAPN = 46B page fault");
            Assert.That(hostMem.ReadNd100Word(MSG26 + 0x0F * 2), Is.EqualTo((ushort)(COPY_DEST >> 16)),
                "fault address hi @ 0o17 = the copy target");
            Assert.That(hostMem.ReadNd100Word(MSG26 + 0x10 * 2), Is.EqualTo((ushort)(COPY_DEST & 0xFFFF)),
                "fault address lo @ 0o20");
            Assert.That(hostMem.ReadNd100Word(MSG26 + (uint)(N5MessageOffsets.MICFU * 2)), Is.EqualTo(0x16),
                "MICFU stays 26B: MSG_CON10 (the 23B write) comes after the copy and was never reached");
            Assert.That(hostMem.ReadNd100Word(MSG26 + (uint)(N5MessageOffsets.MCNO * 2)), Is.EqualTo((ushort)(parkedP & 0xFFFF)),
                "restart P in the record = P after the CALLG; the MON call must not run again");
            Assert.That(cpu.regs.PC, Is.EqualTo(parkedP), "live P not moved");
            Assert.That(cpu.StopMode & StopMode.WAIT, Is.EqualTo(StopMode.WAIT),
                "the process stays parked until SINTRAN has paged in and resent");
            Assert.That(hostMem.AnswerWrittenCalls, Is.EqualTo(new[] { MSG26 }), "host signalled once");

            // SINTRAN's resend after the page-in: N5STA, 26ADD and 26NRB put back, nothing else.
            PageInCopyTarget();
            hostMem.WriteNd100Word(MSG26 + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
            hostMem.WriteNd100Word(MSG26 + 0x1A, (ushort)(COPY_DEST >> 16));
            hostMem.WriteNd100Word(MSG26 + 0x1C, (ushort)(COPY_DEST & 0xFFFF));
            hostMem.WriteNd100Word(MSG26 + 0x1E, 4);
            hostMem.AnswerWrittenCalls.Clear();

            bool answered = servicer.ProcessChain(MSG26);

            Assert.That(answered, Is.False, "the resent 26B is taken (answer at the next stop)");
            Assert.That(cpu.ReadVirtualMemory32(COPY_DEST), Is.EqualTo(0x11223344u),
                "all the answer bytes are in process memory");
            Assert.That(hostMem.ReadNd100Word(MSG26 + (uint)(N5MessageOffsets.MICFU * 2)), Is.EqualTo(0x13),
                "the completed copy reaches MSG_CON10: MICFU := 23B");
            Assert.That(cpu.StopMode & StopMode.WAIT, Is.EqualTo(StopMode.NONE), "un-parked");
            Assert.That(cpu.regs.PC, Is.EqualTo(parkedP), "resumes after the CALLG");
            Assert.That(servicer.ActiveProcessMessageAddress, Is.EqualTo(MSG26));
        }

        [Test]
        public void WaitRestart_26B_CpuNotParked_Declines_ImmediateAnswer()
        {
            Build26BRestart(funcv: 0, kflip: 0, destAddr: 0x700, byteCount: 4);

            bool answered = servicer.ProcessChain(MSG26);

            Assert.That(answered, Is.True, "declined 3WMONCO answers immediately (pre-CPU placeholder)");
            Assert.That(MsgStatus(MSG26), Is.EqualTo((ushort)N5MessageStatus.Answer));
        }
    }
}
