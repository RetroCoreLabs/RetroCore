//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd500R2ReviewTestPackage.cs
// PURPOSE: The bus-session R2 review test package against 373bdc28b:
//   (1) the ND500 swapper-alive canary through the REAL 3022 register
//       interface: 21B -> TERM5 -> ACT50 3START (no finished) -> MON 377B ->
//       ASYNC completion (finished + level 12 via the thread-identity path),
//       with the live status oracle ($29 pre-TERM5 / $09 post) and BOTH
//       int-enable shapes (settles flag R2-3 on the emulator side);
//   (2) adversarial 26B 3WMONCO: odd-count byte tails, the >=0x2000 guard
//       (in-band error, NOT an error answer), write-back vs copy ordering;
//   (3) R2-6 on the real 3022 path (trap -> 25B resume preserves P) plus the
//       spurious-25B question (carve answer in the test comment);
//   (4) the full ND500IF command-shaped suite re-run covers the R2-1 status
//       lock across every strobe path (run via TestCategory=ND500IF).
//
// EVIDENCE BASE: R2-VALIDATION-FROM-BUS-SESSION-2026-07-17.md (NDInsight),
// MSG_CONWR decode of B30 015752-016004, MP-P2-N500.NPL (DECOMESS/SWPD/
// TRAPDECODER), catalog sections 7c/7d.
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
    // ════════════════════════════════════════════════════════════════════
    // PART 1 + 3: the ND500 canary and the trap/25B round trip, through
    // the REAL NDBusND500IF register interface (AttachRealCpu, deterministic
    // no-thread mode - the test thread plays the CPU thread AFTER each
    // activate returns, which is exactly the async thread-identity shape:
    // the sync id is cleared when ProcessChain returns).
    // ════════════════════════════════════════════════════════════════════
    [TestFixture]
    [Category("ND500")]
    [Category("ND500IF")]
    [Category("R2Review")]
    public class Nd500R2ClassicCanaryTests
    {
        private const uint MEMSIZE = 1 * 1024 * 1024;

        // Message layout inside the MPM window (byte offsets in shared memory)
        private const uint MSG21_OFF = 0x3000; // 21B 3WREG register image message
        private const uint MSG23_OFF = 0x3200; // 23B 3START activation message
        private const uint MSG25_OFF = 0x3400; // 25B 3TRACO continue message
        private const uint IMG_OFF = 0x3600;   // the register image itself

        private const uint MPM_BASE = 0x00420000; // SharedMemoryStart (ND-100 byte addr)

        // Status oracle bits (live-proven 2026-07-16/17): $29 = int-enable(1)
        // + finished(8) + locked(20); $09 = finished + int-enable after TERM5.
        private const ushort ST_INTEN = (ushort)NDBusND500IF.StatusRegisterBits.InterruptEnabled;   // $01
        private const ushort ST_FINISHED = (ushort)NDBusND500IF.StatusRegisterBits.ND500Finished;   // $08
        private const ushort ST_LOCKED = (ushort)NDBusND500IF.StatusRegisterBits.InterfaceLocked;   // $20
        private const ushort ST_ORACLE_MASK = ST_INTEN | ST_FINISHED | ST_LOCKED;

        private const ushort LEVEL12 = 1 << 12; // NDBusDeviceBase.InterruptBits bit

        // Indirect capability: bit 15 = indirect, domain 0, segment 31.
        private const ushort SEG31_CAPABILITY = 0x801F;

        private NDBusND500IF nd500IF;
        private CpuND500 cpu;
        private Nd500CpuProcessBridge bridge;

        [SetUp]
        public void Setup()
        {
            nd500IF = new NDBusND500IF(thumbwheel: 0);
            var mem = TestMemory.Create(MEMSIZE);
            cpu = new CpuND500(new Registers(), mem);
            // Deterministic mode: no run thread - the test drives the "CPU
            // side" itself after each activate returns.
            bridge = nd500IF.AttachRealCpu(cpu, startRunThread: false);
            nd500IF.Servicer.ContextBlockAreaBase = 0x800;   // the start of the register blocks, in SINTRAN's patched control store
        }

        [TearDown]
        public void TearDown()
        {
            bridge.Detach();
            nd500IF = null;
            cpu = null;
        }

        // ── 3022 helpers (byte-proven SINTRAN shapes) ──

        private void WriteShared(uint byteOff, ushort value) => nd500IF.WriteSharedMemoryWord(byteOff, value);
        private ushort ReadShared(uint byteOff) => nd500IF.ReadSharedMemoryWord(byteOff);

        private void WriteMsg(uint msgOff, int hwOffset, ushort value) => WriteShared(msgOff + (uint)(hwOffset * 2), value);
        private ushort ReadMsg(uint msgOff, int hwOffset) => ReadShared(msgOff + (uint)(hwOffset * 2));

        /// <summary>ACT50: MAR (word address, MS first) then LCON5 := control.</summary>
        private void Act50(uint msgByteOff, ushort control)
        {
            uint wordAddr = (MPM_BASE + msgByteOff) >> 1;
            nd500IF.Write(1, (ushort)((wordAddr >> 16) & 0xFF));
            nd500IF.Write(1, (ushort)(wordAddr & 0xFFFF));
            nd500IF.Write(5, control);
        }

        /// <summary>TERM5 (offset 7): only acts when locked + not-test (byte-proven).</summary>
        private void Term5() => nd500IF.Write(7, 0x0000);

        private ushort Status() => (ushort)(nd500IF.Read(2) & ST_ORACLE_MASK);

        private void BuildMessage(uint msgOff, ushort micfu)
        {
            WriteMsg(msgOff, 0, 0xFFFF); // LINK = -1 (single-message chain)
            WriteMsg(msgOff, 1, 0xFFFF);
            WriteMsg(msgOff, N5MessageOffsets.N5STA, (ushort)N5MessageStatus.ToNd500);
            WriteMsg(msgOff, N5MessageOffsets.MICFU, micfu);
        }

        /// <summary>21B 3WREG: firstReg@7, count@10B, image WORD address@11B-12B.</summary>
        private void Build21B(uint pValue)
        {
            BuildMessage(MSG21_OFF, (ushort)N5MicroFunction.RegisterWrite);
            WriteMsg(MSG21_OFF, N5MessageOffsets.N500A, 0);    // firstReg = 0 (live value)
            WriteMsg(MSG21_OFF, N5MessageOffsets.N500A_LO, 1); // one register: P
            uint imgWordAddr = (MPM_BASE + IMG_OFF) >> 1;
            WriteMsg(MSG21_OFF, N5MessageOffsets.STOPR, (ushort)(imgWordAddr >> 16));
            WriteMsg(MSG21_OFF, N5MessageOffsets.NUMPA, (ushort)(imgWordAddr & 0xFFFF));
            WriteShared(IMG_OFF + 0, (ushort)(pValue >> 16));
            WriteShared(IMG_OFF + 2, (ushort)(pValue & 0xFFFF));
        }

        /// <summary>Simulate the swapper's MON 377B CALLG on the "CPU side".</summary>
        private uint InvokeMon377(uint returnAddress)
        {
            cpu.PendingCallArgCount = 0;
            cpu.PendingCallReturnAddress = returnAddress;
            return cpu.HandleIndirectSegmentCall(SEG31_CAPABILITY, 0xFF); // MON 377B = N5SWAP
        }

        // ═══════════════════════════════════════════════════════
        // (1) The ND500 canary, int-enable ON - the $29/$09 oracle
        // ═══════════════════════════════════════════════════════

        [Test]
        public void ClassicCanary_IntEnableOn_21B_Term5_3Start_Mon377_AsyncCompletion()
        {
            // -- 21B: engine-only MICFU answers SYNCHRONOUSLY in the activate --
            Build21B(0x00004321);
            nd500IF.InterruptBits = 0;
            Act50(MSG21_OFF, 0x0005); // CONTROL = int-enable + activate (the driver's ACT50 value)

            Assert.That(Status(), Is.EqualTo((ushort)0x29),
                "$29 after a synchronous answer: int-enable + finished + still locked (pre-TERM5 oracle)");
            Assert.That((ushort)(nd500IF.InterruptBits & LEVEL12), Is.EqualTo(LEVEL12),
                "level 12 raised for the synchronous 21B answer");
            Assert.That(ReadMsg(MSG21_OFF, N5MessageOffsets.N5STA) & 0x1FFF,
                Is.EqualTo((ushort)N5MessageStatus.Answer), "21B answered in place");

            // -- TERM5: the driver's XTER500 unlock --
            Term5();
            Assert.That(Status(), Is.EqualTo((ushort)0x09),
                "$09 after TERM5: finished + int-enable, lock released (post-TERM5 oracle)");

            // -- 23B 3START: taken start answers NOTHING - interface waits --
            BuildMessage(MSG23_OFF, (ushort)N5MicroFunction.StartProcess);
            // The ND-100 SERVICED the 21B completion interrupt before issuing the
            // next activate: model that real ACKNOWLEDGE with IDENT(12), which
            // clears the pending latch (and enable + line) - the section-5b
            // hold-until-IDENT model. A bare InterruptBits=0 would only drop the
            // LINE, leaving the pending latch to RE-ASSERT on this next activate
            // (line = pending AND enable), which is why the old fake-ack now fails.
            nd500IF.DbgIdent(12);
            Act50(MSG23_OFF, 0x0005);

            Assert.That((ushort)(Status() & ST_FINISHED), Is.Zero,
                "taken 3START: NO finished - the interface stays waiting for the stop");
            Assert.That((ushort)(Status() & ST_LOCKED), Is.EqualTo(ST_LOCKED),
                "taken 3START: interface stays LOCKED between ACT50 and the stop answer");
            Assert.That((ushort)(nd500IF.InterruptBits & LEVEL12), Is.Zero,
                "no completion interrupt before the process stops");
            Assert.That(ReadMsg(MSG23_OFF, N5MessageOffsets.N5STA) & 0x1FFF,
                Is.EqualTo((ushort)N5MessageStatus.Waiting),
                "activation message parks at WAITING(2) while the process runs");
            Assert.That(cpu.regs.PC, Is.EqualTo(0x00004321), "P loaded from the 21B image");

            // -- MON 377B (the swapper-alive canary): ASYNC completion --
            // The activate returned, so the sync thread-id is cleared: this
            // stop answer - even on the same physical thread - is the
            // asynchronous completion shape (thread-identity fix, 5408d5984).
            uint resume = InvokeMon377(0x00004388);

            Assert.That(resume, Is.EqualTo(0x00004388), "resume point = CALLG return address (P := L)");
            Assert.That((StopMode)(cpu.StopMode & StopMode.WAIT), Is.EqualTo(StopMode.WAIT), "CPU parked awaiting 3MONCO");
            Assert.That(Status(), Is.EqualTo((ushort)0x29),
                "$29 again: the ASYNC stop answer set finished with the lock still held");
            Assert.That((ushort)(nd500IF.InterruptBits & LEVEL12), Is.EqualTo(LEVEL12),
                "level 12 raised by the async stop answer (AnswerWritten -> SetOperationComplete)");
            Assert.That(ReadMsg(MSG23_OFF, N5MessageOffsets.N5STA) & 0x1FFF,
                Is.EqualTo((ushort)N5MessageStatus.Answer), "the process's OWN activation message answered in place");
            Assert.That(ReadMsg(MSG23_OFF, N5MessageOffsets.STOPR), Is.EqualTo(1), "STOPR = MOCALL(1)");
            Assert.That(ReadMsg(MSG23_OFF, N5MessageOffsets.MCNO), Is.EqualTo(0xFF), "MCNO = 377B");

            // -- TERM5 closes the op --
            Term5();
            Assert.That(Status(), Is.EqualTo((ushort)0x09), "$09 after the closing TERM5");
        }

        // ═══════════════════════════════════════════════════════
        // (1b) Int-enable OFF - the R2-3 shape, pinned emulator-side
        // ═══════════════════════════════════════════════════════

        [Test]
        public void ClassicCanary_IntEnableOff_AsyncFinishedSets_ButNoLevel12()
        {
            Build21B(0x00004000);
            Act50(MSG21_OFF, 0x0005);
            Term5();

            BuildMessage(MSG23_OFF, (ushort)N5MicroFunction.StartProcess);
            nd500IF.InterruptBits = 0;
            Act50(MSG23_OFF, 0x0004); // activate WITHOUT int-enable (R2-3 shape B)

            Assert.That((ushort)(Status() & ST_INTEN), Is.Zero, "precondition: interrupts disabled");

            InvokeMon377(0x00004010);

            // FLAG R2-3, emulator-side answer: the async stop answer sets
            // FINISHED but raises NO level 12 while int-enable is clear. NOTE
            // (Q7, 2026-07-18): this int-enable-OFF shape is NOT how SINTRAN
            // actually runs - Q7 proved completion detection is INTERRUPT-DRIVEN
            // (level 12), and RSTA5 has NO finished bit to poll
            // (XC-P2-N500.NPL:41-45), so a real driver would never discover this
            // stop by polling. The test pins the emulator's finished-vs-line
            // decoupling for the enable-clear case; the earlier "discover via
            // polling RSTA5" live-oracle question is settled by Q7 in SINTRAN's
            // favour (level 12 is the detector, not RSTA5).
            Assert.That((ushort)(Status() & ST_FINISHED), Is.EqualTo(ST_FINISHED),
                "finished sets regardless of int-enable");
            Assert.That((ushort)(nd500IF.InterruptBits & LEVEL12), Is.Zero,
                "no level 12 while int-enable is clear (R2-3 pinned)");

            // NOTE (R2-8 REVERSAL, made real 2026-07-18): while LOCKED, LCON5
            // writes are ignored (four-mode decode), so SINTRAN cannot enable
            // interrupts between the taken ACT50 and TERM5. After TERM5 a plain
            // LCON5:=1 sets the enable - and under the section-5b HOLD-UNTIL-IDENT
            // model (Ronny's hardware ruling: ND-bus interrupts are held until
            // IDENT; the line = pending AND enable, re-evaluated on every enable
            // change) the still-pending finished RE-ASSERTS level 12 the moment
            // interrupts are re-enabled. This is LEVEL semantics, not the old
            // edge model this test used to pin. The pending latch was never
            // IDENTed on this path (no ND-100 acknowledge), so it survives both
            // TERM5 and the InterruptBits=0 line-clear below.
            Term5();
            nd500IF.InterruptBits = 0; // clear only the LINE; the pending latch persists
            nd500IF.Write(5, 0x0001); // int-enable only, no activate
            Assert.That((ushort)(Status() & ST_INTEN), Is.EqualTo(ST_INTEN), "int-enable accepted once unlocked");
            Assert.That((ushort)(nd500IF.InterruptBits & LEVEL12), Is.EqualTo(LEVEL12),
                "R2-8 REVERSED (hold-until-IDENT): late int-enable RETRO-RAISES the held pending finished");
        }

        // ═══════════════════════════════════════════════════════
        // (3) R2-6 on the real path: trap stop -> 25B resumes IN PLACE
        // ═══════════════════════════════════════════════════════

        [Test]
        public void TrapStop_Then25B_ThroughThe3022_ResumesInPlace_PPreserved()
        {
            Build21B(0x00005000);
            Act50(MSG21_OFF, 0x0005);
            Term5();
            BuildMessage(MSG23_OFF, (ushort)N5MicroFunction.StartProcess);
            Act50(MSG23_OFF, 0x0005);
            Assert.That(cpu.regs.PC, Is.EqualTo(0x00005000), "precondition: started at the image P");

            // The process ran on to some later P, then page-faulted there.
            cpu.regs.PC = 0x00005678;
            nd500IF.InterruptBits = 0;
            cpu.RaiseTrap(CpuND500.TrapCondition.PGF, trapAddress: 0x00005678, dataAddress: 0x00123456);

            Assert.That((StopMode)(cpu.StopMode & StopMode.WAIT), Is.EqualTo(StopMode.WAIT), "parked at the trap stop");
            Assert.That(ReadMsg(MSG23_OFF, N5MessageOffsets.STOPR), Is.EqualTo(2), "STOPR = TRAPCODE(2)");
            Assert.That(ReadMsg(MSG23_OFF, N5MessageOffsets.TRAPN), Is.EqualTo(38), "TRAPN = 46B page fault (ST bit 38)");
            Assert.That((ushort)(Status() & ST_FINISHED), Is.EqualTo(ST_FINISHED), "async trap answer completed the op");
            Assert.That((ushort)(nd500IF.InterruptBits & LEVEL12), Is.EqualTo(LEVEL12), "level 12 for the trap stop");

            // SINTRAN: TRAPDECODER -> 5ACTSWAPPER -> swapper fixes the page ->
            // the faulted process's message is re-sent as 25B 3TRACO
            // (MP-P2-N500 135633-135637 rewrites 3START -> 3TRACO in place).
            Term5();
            BuildMessage(MSG25_OFF, (ushort)N5MicroFunction.TrapContinue);
            Act50(MSG25_OFF, 0x0005);

            // R2-6 through the REAL register interface: resume, not restart.
            Assert.That((StopMode)(cpu.StopMode & StopMode.WAIT), Is.EqualTo(StopMode.NONE), "un-parked by 25B");
            Assert.That(cpu.regs.PC, Is.EqualTo(0x00005678),
                "R2-6: P preserved across trap -> 25B (NOT rewound to the 21B entry point 0x5000)");
            Assert.That(ReadMsg(MSG25_OFF, N5MessageOffsets.N5STA) & 0x1FFF,
                Is.EqualTo((ushort)N5MessageStatus.Waiting),
                "the 25B message is the new answer-in-place target (unanswered)");
            Assert.That((ushort)(Status() & ST_FINISHED), Is.Zero, "taken 25B: no finished until the next stop");
        }

        [Test]
        public void Spurious25B_NotParked_PinnedAsFreshStart_CarveSaysUnreachable()
        {
            // CARVE ANSWER to the architect's question "can TRAPDECODER ever
            // produce a 25B against a NOT-parked process?": NO on a healthy
            // driver. The only 3TRACO producer is MP-P2-N500 135633-135637
            // (SWPD, after the swapper handled the fault): it rewrites the
            // trap-STOPPED process's OWN message MICFU from 3START to 3TRACO -
            // the target is by construction parked at a trap stop. DECOMESS/
            // DECOERRMESS only treat 3TRACO as a legality-list member. A 25B
            // against a running process therefore needs a corrupted queue or
            // a SINTRAN bug. CURRENT emulator behavior for that unreachable
            // shape is pinned here: it falls through to a FRESH START from the
            // stashed 21B image (P rewound) - visible and non-crashing.
            Build21B(0x00006000);
            Act50(MSG21_OFF, 0x0005);
            Term5();
            BuildMessage(MSG23_OFF, (ushort)N5MicroFunction.StartProcess);
            Act50(MSG23_OFF, 0x0005);

            cpu.regs.PC = 0x00006444; // running, NOT parked
            Term5();
            BuildMessage(MSG25_OFF, (ushort)N5MicroFunction.TrapContinue);
            Act50(MSG25_OFF, 0x0005);

            Assert.That(cpu.regs.PC, Is.EqualTo(0x00006000),
                "pinned: spurious 25B on a running process = fresh start from the 21B image " +
                "(unreachable per carve; flip this if the policy changes to decline)");
        }
    }

    // ════════════════════════════════════════════════════════════════════
    // PART 2: adversarial 26B 3WMONCO against the decoded copy engine
    // (pure-engine host + real CPU + bridge, the M2-fixture shape).
    // ════════════════════════════════════════════════════════════════════
    [TestFixture]
    [Category("ND500")]
    [Category("ND500IF")]
    [Category("R2Review")]
    public class Nd500Adversarial26BTests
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
        private const uint MSG21 = 0x2000;
        private const uint MSG23 = 0x2200;
        private const uint MSG26 = 0x2400;
        private const uint IMG = 0x3000;
        private const uint SRC = 0x4000;   // ND-100 BYTE address of the copy source buffer
        private const uint DEST = 0x600;   // process virtual address (26ADD)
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
            bridge = new Nd500CpuProcessBridge(cpu, servicer);
        }

        private void BuildMessage(uint msgBase, ushort micfu)
        {
            hostMem.WriteNd100Word(msgBase + 0, 0xFFFF);
            hostMem.WriteNd100Word(msgBase + 2, 0xFFFF);
            hostMem.WriteNd100Word(msgBase + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
            hostMem.WriteNd100Word(msgBase + (uint)(N5MessageOffsets.MICFU * 2), micfu);
        }

        private void Build21BRegisterImage(uint pValue)
        {
            BuildMessage(MSG21, (ushort)N5MicroFunction.RegisterWrite);
            hostMem.WriteNd100Word(MSG21 + (uint)(N5MessageOffsets.N500A * 2), 0);
            hostMem.WriteNd100Word(MSG21 + (uint)(N5MessageOffsets.N500A_LO * 2), 1);
            uint imgWordAddr = IMG >> 1;
            hostMem.WriteNd100Word(MSG21 + (uint)(N5MessageOffsets.STOPR * 2), (ushort)(imgWordAddr >> 16));
            hostMem.WriteNd100Word(MSG21 + (uint)(N5MessageOffsets.NUMPA * 2), (ushort)(imgWordAddr & 0xFFFF));
            hostMem.WriteNd100Word(IMG + 0, (ushort)(pValue >> 16));
            hostMem.WriteNd100Word(IMG + 2, (ushort)(pValue & 0xFFFF));
        }

        /// <summary>Start the process and park it at a MON stop (26B needs a parked CPU).</summary>
        private void StartAndParkAtMonStop()
        {
            Build21BRegisterImage(0x00001000);
            servicer.ProcessChain(MSG21);
            BuildMessage(MSG23, (ushort)N5MicroFunction.StartProcess);
            servicer.ProcessChain(MSG23);
            cpu.PendingCallArgCount = 0;
            cpu.PendingCallReturnAddress = 0x00001042;
            cpu.HandleIndirectSegmentCall(SEG31_CAPABILITY, 0x41);
            Assert.That((StopMode)(cpu.StopMode & StopMode.WAIT), Is.EqualTo(StopMode.WAIT),
                "precondition: parked at a MON stop");
        }

        /// <summary>
        /// Build the 26B restart message per the decoded layout [V 015752-016004]:
        /// 26ADD @ HW 0o15-0o16 (32-bit dest), 26NRB @ HW 0o17 (byte count),
        /// ABUFA @ HW 0o140 (32-bit ND-100 WORD address of the source),
        /// FUNCV @ HW 0o13-0o14, KFLIP @ HW 0o11, NUMPA mask @ HW 0o12.
        /// </summary>
        private void Build26B(ushort byteCount, uint funcv = 0x00000042, ushort numpaMask = 0)
        {
            BuildMessage(MSG26, (ushort)N5MicroFunction.WaitMonitorCall);
            hostMem.WriteNd100Word(MSG26 + 0x1A, (ushort)(DEST >> 16));      // 26ADD hi
            hostMem.WriteNd100Word(MSG26 + 0x1C, (ushort)(DEST & 0xFFFF));   // 26ADD lo
            hostMem.WriteNd100Word(MSG26 + 0x1E, byteCount);                 // 26NRB
            uint srcWordAddr = SRC >> 1;
            hostMem.WriteNd100Word(MSG26 + 0xC0, (ushort)(srcWordAddr >> 16));    // ABUFA hi
            hostMem.WriteNd100Word(MSG26 + 0xC2, (ushort)(srcWordAddr & 0xFFFF)); // ABUFA lo
            hostMem.WriteNd100Word(MSG26 + (uint)(N5MessageOffsets.MCNO * 2), (ushort)(funcv >> 16));  // FUNCV hi
            hostMem.WriteNd100Word(MSG26 + (uint)(N5MessageOffsets.MSWMC * 2), (ushort)(funcv & 0xFFFF)); // FUNCV lo
            hostMem.WriteNd100Word(MSG26 + (uint)(N5MessageOffsets.STOPR * 2), 0); // KFLIP = 0 (ok)
            hostMem.WriteNd100Word(MSG26 + (uint)(N5MessageOffsets.NUMPA * 2), numpaMask);
        }

        /// <summary>Source buffer: N ND-100 words, byte order hi-first (ND-500 big-endian).</summary>
        private void FillSource(params ushort[] words)
        {
            for (int i = 0; i < words.Length; i++)
                hostMem.WriteNd100Word(SRC + (uint)(i * 2), words[i]);
        }

        private ushort MsgStatus(uint msgBase)
            => (ushort)(hostMem.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.N5STA * 2)) & 0x1FFF);

        // ═══════════════════════════════════════════════════════

        [Test]
        public void Copy_OddCount7_ByteTailExact_NextByteUntouched()
        {
            StartAndParkAtMonStop();
            FillSource(0xA1B2, 0xC3D4, 0xE5F6, 0x7788);
            // Pre-seed the byte AFTER the copy window to prove the tail stops.
            cpu.WriteVirtualMemory(DEST + 7, 0xEE);
            Build26B(byteCount: 7);

            bool answered = servicer.ProcessChain(MSG26);

            Assert.That(answered, Is.False, "taken 26B answers nothing (answer at next stop)");
            Assert.That(cpu.ReadVirtualMemory32(DEST), Is.EqualTo(0xA1B2C3D4),
                "first word: ND-100 word bytes land hi-first (big-endian, the 14B convention)");
            // Bytes 4,5,6 copied; byte 7 must still be the pre-seeded 0xEE.
            Assert.That(cpu.ReadVirtualMemory32(DEST + 4), Is.EqualTo(0xE5F677EEu),
                "odd tail: exactly 7 bytes copied - byte 7 untouched (word loop + byte tail [V])");
            Assert.That((StopMode)(cpu.StopMode & StopMode.WAIT), Is.EqualTo(StopMode.NONE), "resumed");
            Assert.That(cpu.regs.I1, Is.EqualTo(0x00000042), "FUNCV -> X1/I1");
            Assert.That(MsgStatus(MSG26), Is.EqualTo((ushort)N5MessageStatus.Waiting),
                "26B message becomes the new answer-in-place target");
            Assert.That(hostMem.ReadNd100Word(MSG26 + (uint)(N5MessageOffsets.MICFU * 2)),
                Is.EqualTo(0x13), "MSG_CON10 bookkeeping: MICFU rewritten 23B [V 015715]");
        }

        [Test]
        public void Copy_SingleByte_PureByteTail()
        {
            StartAndParkAtMonStop();
            FillSource(0x9F00);
            cpu.WriteVirtualMemory(DEST + 1, 0x55);
            Build26B(byteCount: 1);

            servicer.ProcessChain(MSG26);

            Assert.That(cpu.ReadVirtualMemory32(DEST) >> 24, Is.EqualTo(0x9F), "one byte: the source word's HIGH byte");
            Assert.That((cpu.ReadVirtualMemory32(DEST) >> 16) & 0xFF, Is.EqualTo(0x55), "second byte untouched");
        }

        [Test]
        public void Copy_CountZero_NoCopy_StillResumes()
        {
            StartAndParkAtMonStop();
            cpu.WriteVirtualMemory32(DEST, 0xCAFEBABE);
            Build26B(byteCount: 0);

            bool answered = servicer.ProcessChain(MSG26);

            Assert.That(answered, Is.False, "taken");
            Assert.That(cpu.ReadVirtualMemory32(DEST), Is.EqualTo(0xCAFEBABE), "count 0: nothing copied");
            Assert.That((StopMode)(cpu.StopMode & StopMode.WAIT), Is.EqualTo(StopMode.NONE), "resumed");
        }

        [Test]
        public void OversizeGuard_0x2000_NoCopy_NotErrorAnswered_ResumesWithK1_X1_174()
        {
            StartAndParkAtMonStop();
            FillSource(0x1111, 0x2222);
            cpu.WriteVirtualMemory32(DEST, 0xCAFEBABE);
            // Write-back pair on bit 0 - the microcode runs MSG_CONMC_0 (incl.
            // the write-back) BEFORE the size guard in MSG_CONWR_1 [V flow
            // 015706 before 015707], so the write-back must land even oversize.
            hostMem.WriteNd100Word(MSG26 + 0x40, 0x0000);
            hostMem.WriteNd100Word(MSG26 + 0x42, 0x0700);      // addr[0] = VA 0x700
            hostMem.WriteNd100Word(MSG26 + 0x80, 0xDEAD);
            hostMem.WriteNd100Word(MSG26 + 0x82, 0xBEEF);      // value[0]
            Build26B(byteCount: 0x2000, numpaMask: 0x0001);
            // Build26B overwrote NUMPA - restore the mask after the builder:
            hostMem.WriteNd100Word(MSG26 + (uint)(N5MessageOffsets.NUMPA * 2), 0x0001);

            bool answered = servicer.ProcessChain(MSG26);

            // [V decode]: the guard is an IN-BAND error - the message is NOT
            // error-answered; the process resumes with K=1 and X1=0o174.
            Assert.That(answered, Is.False, "oversize is NOT an answer of any kind");
            Assert.That(MsgStatus(MSG26), Is.EqualTo((ushort)N5MessageStatus.Waiting),
                "message still parked as the answer-in-place target (NOT 5ERANSWER(4), NOT Answer(3))");
            Assert.That(cpu.ReadVirtualMemory32(DEST), Is.EqualTo(0xCAFEBABE), "copy skipped");
            Assert.That((StopMode)(cpu.StopMode & StopMode.WAIT), Is.EqualTo(StopMode.NONE), "process RESUMED anyway");
            Assert.That(cpu.regs.I1, Is.EqualTo(0x0000007C), "X1 = 0o174 (the in-band error result)");
            Assert.That(cpu.regs.ST.K, Is.True, "K flag set");
            Assert.That(cpu.ReadVirtualMemory32(0x700), Is.EqualTo(0xDEADBEEF),
                "write-back still applied (MSG_CONMC_0 precedes the guard [V])");
        }

        [Test]
        public void WriteBackCopyOverlap_MicrocodeOrder_CopyWins_R2_7_Fixed()
        {
            // MICROCODE ORDER [V]: MSG_CONMC_0 (write-back) at 015706, THEN the
            // copy at 015707 - on overlap the COPY value survives on hardware.
            // Flag R2-7 (this test originally pinned the bridge's INVERTED
            // order) was FIXED by the architect 2026-07-17: the bridge now runs
            // write-back -> FUNCV/KFLIP -> copy -> un-park, so the copy wins,
            // matching the hardware. Reachability note kept: both L07 26B
            // builders send NUMPA=0 on the CLOCK path, but the X5 file-function
            // path (MP 143150, XMRETMASK) can send a nonzero mask, so the
            // overlap is reachable in principle.
            StartAndParkAtMonStop();
            FillSource(0x1122, 0x3344);
            hostMem.WriteNd100Word(MSG26 + 0x40, (ushort)(DEST >> 16));
            hostMem.WriteNd100Word(MSG26 + 0x42, (ushort)(DEST & 0xFFFF)); // write-back addr = copy dest
            hostMem.WriteNd100Word(MSG26 + 0x80, 0xDEAD);
            hostMem.WriteNd100Word(MSG26 + 0x82, 0xBEEF);
            Build26B(byteCount: 4, numpaMask: 0x0001);
            hostMem.WriteNd100Word(MSG26 + (uint)(N5MessageOffsets.NUMPA * 2), 0x0001);

            servicer.ProcessChain(MSG26);

            Assert.That(cpu.ReadVirtualMemory32(DEST), Is.EqualTo(0x11223344),
                "microcode order: the COPY wins on a write-back/copy overlap " +
                "(MSG_CONMC_0 @015706 before MSG_CONWR_1 @015707 [V]) - R2-7 fixed");
        }

        [Test]
        public void Copy_NotParked_Declines_ImmediateAnswer()
        {
            // No process parked: the 26B falls back to the pre-CPU placeholder.
            Build21BRegisterImage(0x00001000);
            servicer.ProcessChain(MSG21);
            FillSource(0xAAAA);
            Build26B(byteCount: 2);

            bool answered = servicer.ProcessChain(MSG26);

            Assert.That(answered, Is.True, "declined 26B answers immediately (placeholder)");
            Assert.That(MsgStatus(MSG26), Is.EqualTo((ushort)N5MessageStatus.Answer));
        }
    }
}
