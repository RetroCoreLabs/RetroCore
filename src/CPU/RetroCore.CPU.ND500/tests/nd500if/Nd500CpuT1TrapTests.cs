//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd500CpuT1TrapTests.cs
// PURPOSE: T1 - unhandled traps become stops-to-ND-100 (the microcode's
//          TRAP_GENx -> MSG_END path, pseudocode §3.9 + offset table §3.10):
//   - an unhandled non-ignorable/fatal trap with the bridge attached writes
//     the trap stop record (STOPR=2 TRAPCODE, TRAPN@16B, saved P in the
//     status-word slots 0o12/0o14, fault address in the record area) into the
//     process's activation message, answers it (N5STA=3) and PARKS the CPU
//   - the ST bit number IS the TRAPN vocabulary: PGF = bit 38 = 46B, the
//     page-fault number SINTRAN routes to the swapper
//   - no active process message -> the sink declines and the legacy
//     CPUException halt is preserved (byte-identical pre-T1 behavior)
//   - a 25B 3TRACO after the trap stop re-arms the process (shares MSG_START)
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
    [Category("T1")]
    public class Nd500CpuT1TrapTests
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

        private const uint MSG21 = 0x2000;
        private const uint MSG23 = 0x2200;
        private const uint MSG25 = 0x2600; // 3TRACO trap-continue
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

            var mem = TestMemory.Create(MEMSIZE);
            cpu = new CpuND500(new Registers(), mem);
            cpu.SetMpmMemory(new RAM(MPM_BASE, MPM_SIZE, "t1-mpm"), MPM_SIZE);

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

        private ushort Rd(uint msgBase, int hwOffset)
            => hostMem.ReadNd100Word(msgBase + (uint)(hwOffset * 2));

        /// <summary>21B image + taken 3START so the process has an active message.</summary>
        private void TakeStart()
        {
            BuildMessage(MSG21, (ushort)N5MicroFunction.RegisterWrite);
            hostMem.WriteNd100Word(MSG21 + (uint)(N5MessageOffsets.N500A * 2), 0);
            hostMem.WriteNd100Word(MSG21 + (uint)(N5MessageOffsets.N500A_LO * 2), 1);
            uint imgWordAddr = IMG >> 1;
            hostMem.WriteNd100Word(MSG21 + (uint)(N5MessageOffsets.STOPR * 2), (ushort)(imgWordAddr >> 16));
            hostMem.WriteNd100Word(MSG21 + (uint)(N5MessageOffsets.NUMPA * 2), (ushort)(imgWordAddr & 0xFFFF));
            hostMem.WriteNd100Word(IMG + 0, 0x0000);
            hostMem.WriteNd100Word(IMG + 2, 0x1000);
            servicer.ProcessChain(MSG21);

            BuildMessage(MSG23, (ushort)N5MicroFunction.StartProcess);
            servicer.ProcessChain(MSG23);
            Assert.That(servicer.ActiveProcessMessageAddress, Is.EqualTo(MSG23), "precondition: start taken");
            hostMem.AnswerWrittenCalls.Clear();
        }

        // ═══════════════════════════════════════════════════════
        // The trap stop
        // ═══════════════════════════════════════════════════════

        [Test]
        public void UnhandledPageFault_WritesTrapStopRecord_ParksCpu()
        {
            TakeStart();

            // PGF (fatal, ST bit 38 = TRAPN 46B); no THA handler installed
            // (THA = 0) -> the sink takes it instead of the legacy throw.
            cpu.RaiseTrap(CpuND500.TrapCondition.PGF, trapAddress: 0x00001010, dataAddress: 0x00345678);

            Assert.That(cpu.StopMode & StopMode.WAIT, Is.EqualTo(StopMode.WAIT),
                "CPU parks awaiting a 3TRACO continue");

            // The trap stop record [V §3.9/§3.10]:
            Assert.That(Rd(MSG23, N5MessageOffsets.STOPR), Is.EqualTo(2), "STOPR = TRAPCODE(2)");
            Assert.That(Rd(MSG23, N5MessageOffsets.TRAPN), Is.EqualTo(38), "TRAPN = 46B page fault");
            // Saved P in the status-word slots (TRAP_GEN4B shape [V], width [D]):
            Assert.That(Rd(MSG23, N5MessageOffsets.NUMPA), Is.EqualTo(0x0000), "saved P hi @ 0o12");
            Assert.That(Rd(MSG23, N5MessageOffsets.MCNO), Is.EqualTo(0x1010), "saved P lo @ 0o13");
            Assert.That(Rd(MSG23, N5MessageOffsets.MSWMC), Is.EqualTo(0x0000), "saved P hi again @ 0o14");
            Assert.That(Rd(MSG23, N5MessageOffsets.MSWMC + 1), Is.EqualTo(0x1010), "saved P lo again @ 0o15");
            // Fault address in the first record slot [D]:
            Assert.That(Rd(MSG23, 0x0F), Is.EqualTo(0x0034), "fault address hi @ 0o17");
            Assert.That(Rd(MSG23, 0x10), Is.EqualTo(0x5678), "fault address lo @ 0o20");

            // Answered in place:
            Assert.That(MsgStatus(MSG23), Is.EqualTo((ushort)N5MessageStatus.Answer), "N5STA = ANSWER(3)");
            Assert.That(hostMem.AnswerWrittenCalls, Is.EqualTo(new[] { MSG23 }), "host signalled once");
            Assert.That(servicer.ActiveProcessMessageAddress, Is.EqualTo(0), "process no longer active");
        }

        /// <summary>
        /// A trap that is handled after its instruction: that instruction is done, so the process goes on at the next one. The message names both
        /// (ND-500 011243B, 011274B, 011276B; ND-5000 012636B, 012637B).
        /// </summary>
        [Test]
        public void TrapAfterAnInstruction_ProcessGoesOnAtTheNextOne()
        {
            TakeStart();
            uint first = cpu.regs.PC;
            cpu.WritePhysical32(first, 0x90909090);      // W1 NEG
            cpu.regs.I1 = 0x80000000;                    // its negation overflows
            cpu.regs.OTE1 = 1u << 9;
            cpu.regs.THA = 0;
            cpu.ExecuteOne();

            Assert.That(Rd(MSG23, N5MessageOffsets.TRAPN), Is.EqualTo(9), "integer overflow");
            Assert.That(Rd(MSG23, N5MessageOffsets.MCNO), Is.EqualTo((ushort)first), "the instruction that gave it @ 0o13");
            Assert.That(Rd(MSG23, N5MessageOffsets.MSWMC + 1), Is.EqualTo((ushort)(first + 1)), "where the process goes on @ 0o15");
            Assert.That(cpu.regs.PC, Is.EqualTo(first + 1), "and P is there");
        }

        [Test]
        public void UnhandledTrap_NoActiveProcess_LegacyCpuExceptionPreserved()
        {
            // Bridge attached but NO taken start: the sink declines (there is
            // no message to answer) and the pre-T1 halt path must remain.
            Assert.Throws<CPUException>(() =>
                cpu.RaiseTrap(CpuND500.TrapCondition.IIC, trapAddress: 0x100, dataAddress: 0,
                    description: "illegal instruction with no process"));
            Assert.That(hostMem.AnswerWrittenCalls, Is.Empty, "nothing was answered");
        }

        [Test]
        public void UnhandledTrap_AfterDetach_LegacyCpuExceptionPreserved()
        {
            TakeStart();
            bridge.Detach();

            Assert.Throws<CPUException>(() =>
                cpu.RaiseTrap(CpuND500.TrapCondition.PV, trapAddress: 0x100));
            Assert.That(MsgStatus(MSG23), Is.EqualTo((ushort)N5MessageStatus.Waiting),
                "detached sink: the activation message is untouched");
        }

        [Test]
        public void IgnorableTrap_NeverReachesTheSink()
        {
            // Ignorable traps only set the status bit - no stop, no record.
            TakeStart();

            cpu.RaiseTrap(CpuND500.TrapCondition.DZ, trapAddress: 0x100);

            Assert.That(MsgStatus(MSG23), Is.EqualTo((ushort)N5MessageStatus.Waiting),
                "ignorable trap: message untouched, process still running");
            Assert.That(cpu.StopMode & StopMode.WAIT, Is.EqualTo(StopMode.NONE), "not parked");
        }

        [Test]
        public void TrapStop_Then3TRACO_ReArmsTheProcess()
        {
            // The SINTRAN continue after a trap stop: 25B 3TRACO shares
            // MSG_START [V] - the process re-arms and the 3TRACO message
            // becomes the new answer-in-place target.
            TakeStart();
            cpu.RaiseTrap(CpuND500.TrapCondition.PGF, trapAddress: 0x00001010, dataAddress: 0x00345678);
            Assert.That(cpu.StopMode & StopMode.WAIT, Is.EqualTo(StopMode.WAIT), "precondition: parked");
            hostMem.AnswerWrittenCalls.Clear();

            // Mark the parked (trapped) P: the continue must RESUME here, not
            // reload the 21B image (R2-6 - reloading would rewind P to the
            // swapper entry point after every trap stop).
            cpu.regs.PC = 0x00002222;

            BuildMessage(MSG25, (ushort)N5MicroFunction.TrapContinue);
            bool answered = servicer.ProcessChain(MSG25);

            Assert.That(answered, Is.False, "taken continue answers nothing until the next stop");
            Assert.That(MsgStatus(MSG25), Is.EqualTo((ushort)N5MessageStatus.Waiting));
            Assert.That(servicer.ActiveProcessMessageAddress, Is.EqualTo(MSG25));
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE), "CPU re-armed");
            Assert.That(cpu.regs.PC, Is.EqualTo(0x00002222),
                "3TRACO on a parked process RESUMES IN PLACE - P not rewound to the image entry point (R2-6)");
        }

        // ═══════════════════════════════════════════════════════
        // MMS status + physical segment in the trap record
        // (CARVE-ANSWER-TRAP-RECORD-OFFSETS-AND-MMS-BITS-2026-08-11)
        // ═══════════════════════════════════════════════════════

        [Test]
        public void PageFaultStop_CarriesMmsContextAndPsn_ClassicLayout()
        {
            // Deterministic: latch the MMU fault context the way the walk does
            // (zero PST entry = MMWHERE 0xD, a data WRITE, PSN 0x0042), then
            // raise the page fault. This fixture's servicer is ND500, so the
            // bridge's folded context must land in the ND500 46B layout
            // (writer CS 011314-011316): phys seg @ 0o21 (12-bit mask), composed
            // status ONE halfword @ 0o22, HW 0o23 untouched.
            TakeStart();
            cpu.MmuFaultWhere = 0xD;      // MM_PFZPST, MMINST clear (data access)
            cpu.MmuFaultIsWrite = true;
            cpu.MmuFaultPsn = 0x0042;

            cpu.RaiseTrap(CpuND500.TrapCondition.PGF, trapAddress: 0x00001010, dataAddress: 0x00345678);

            Assert.That(Rd(MSG23, N5MessageOffsets.TRAPN), Is.EqualTo(38), "TRAPN = 46B page fault");
            Assert.That(Rd(MSG23, 0x11), Is.EqualTo(0x0042),
                "failing physical segment at HW 0o21 (ND500 12-bit mask)");
            // HW 0o22 on ND500 is NOT the B30's raw MMWHERE nibble - this slot is one of the
            // places the two generations genuinely DIVERGE (CARVE-ANSWER-ND500-TRAPWRITER-S2-
            // CONTROL-2026-08-11 sec 2.5): B30 writes a 32-bit MMS status at 0o22-0o23, while the
            // ND500 writer 011316 writes ONE halfword `AM#27 = TRAPINF<<8 | subtype`, bit 6 =
            // instruction side. The subtype comes from the ND500 builder at 011140-011145, whose
            // constants are carved out of the real CONT-STORE-10611 image: data-side 6 / 7 / 10B,
            // instruction-side +100B (and +100B IS bit 6, since 0x06|0x40 = 0x46). [V]
            //
            // Here: a zero PST entry (our MM_PFZPST 0xD) on a DATA access, so subtype 6 and the
            // side bit clear. TRAPINF high byte stays 0 - we have nothing carved to put in it.
            //
            // [D] WHICH of our three fault kinds maps to WHICH of 6/7/10B is NOT carved. The three
            // builder words are adjacent and our kinds escalate in the same order (PST -> 1st level
            // -> 2nd level), which is suggestive and nothing more - "adjacency is not dispatch" has
            // produced a wrong answer on this project before. Settling it needs the ND500 144-bit
            // field definitions, which we do not have (our field JSON is the 128-bit B30 word).
            // What IS pinned here: the slot, the one-halfword width, the side bit, and that the
            // value comes from the ND500 {6,7,10B} set rather than the MMWHERE nibble.
            // WRITE BIT 0x0200 [2026-09-18]: this fault is a data WRITE, and the consumer of this halfword -
            // SWAPPER-K01 idx 10, `1000044377 h2 getbi r.44,$11` - reads bit 9 as its write-fault flag, the
            // gate in front of LALLOPAGE. This assert used to pin 0x0006, i.e. it pinned the bug that made
            // every fault a read and ended CONVERT-DOM in NO SUCH PAGE.
            Assert.That(Rd(MSG23, 0x12), Is.EqualTo(0x0206),
                "composed status halfword at HW 0o22 = ND500 subtype (6 = zero PST entry), "
                + "data side so bit 6 clear");
            Assert.That(Rd(MSG23, 0x13), Is.Zero, "HW 0o23 not written on ND500");
            Assert.That(cpu.MmuFaultWhere, Is.Zero, "latch consumed and cleared by the sink path");
            Assert.That(cpu.MmuFaultPsn, Is.Zero, "PSN latch cleared with it");
        }

        [Test]
        public void NonMmuTrapAfterMmuFault_DoesNotInheritStaleMmsContext()
        {
            // The leak the clear-in-the-sink-path exists to prevent: an MMU
            // fault stop consumes its latch; a LATER non-MMU trap stop must
            // write mms/psn = 0 ("not collected"), not the previous fault's.
            TakeStart();
            cpu.MmuFaultWhere = 0xD;
            cpu.MmuFaultIsWrite = true;
            cpu.MmuFaultPsn = 0x0042;
            cpu.RaiseTrap(CpuND500.TrapCondition.PGF, trapAddress: 0x00001010, dataAddress: 0x00345678);

            // Continue (3TRACO), then a non-MMU stop trap: Instruction Sequence Error
            BuildMessage(MSG25, (ushort)N5MicroFunction.TrapContinue);
            servicer.ProcessChain(MSG25);
            cpu.RaiseTrap(CpuND500.TrapCondition.ISE, trapAddress: 0x00002000, dataAddress: 0);

            // General (non-46B) layout slots must be untouched zeros in MSG25:
            uint mms = ((uint)Rd(MSG25, 0x11) << 16) | Rd(MSG25, 0x12);
            Assert.That(mms, Is.Zero, "no MMU fault context - MMS slot stays 0 (not the stale 0xA000000D)");
            Assert.That(Rd(MSG25, 0x15), Is.Zero, "phys seg slot stays 0");
        }
    }
}
