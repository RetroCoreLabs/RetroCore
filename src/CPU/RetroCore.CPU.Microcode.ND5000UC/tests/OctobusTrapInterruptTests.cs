//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.CPU.Microcode.ND5000UC.Accp;
using RetroCore.CPU.Microcode.ND5000UC.OctobusStub;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// MEASURES how the REAL B30 (ND-5800 SAMSON) microcode handles traps/interrupts that
    /// arrive from the ND-100 over the ACCP / octobus while the CPU sits in its IDLE loop,
    /// so a HIGH-LEVEL functional <c>CpuND500</c> can reproduce the same contract.
    /// </summary>
    /// <remarks>
    /// <para><b>What this fixture proves, and how</b></para>
    /// Everything here is executed against the shipped <c>MICRO-5800-B30.DATA</c> control
    /// store (one 128-bit microword per <see cref="CpuND5000UC.Tick"/>). Nothing is asserted
    /// from prose; every CS address is cited from <c>tests\MC\MICRO-5800-B30.LABE</c> (the
    /// microprogram cross-reference, CR-stripped) and the disassembly
    /// <c>E:\Dev\Ronny\ND5000UC\microcode\MICRO-5800-B30.md</c>.
    ///
    /// <para><b>The idle poll spine [V, traced from the .md]</b></para>
    /// IDLE (0o24670) runs a cooperative poll each pass:
    /// <list type="number">
    /// <item>0o24670 IDLE -> <c>ATRAP_CHK</c> (0o16572): drain any ASYNC trap word already
    ///   parked in RF2 by <c>ACCP_RDYW</c> during a command exchange (the two-word stash).</item>
    /// <item>0o24671..0o24677: address the per-CPU extension block (#CPUDF srf 0o2017) and the
    ///   CPU flag word.</item>
    /// <item>0o24702 IDLE_1 -> <c>SCAN_ACCP</c> (0o16554): read the LIVE AFLAG register and test
    ///   bits 11,12,5,6 (see <see cref="ScanAccp_EachAflagBit_NamesItsRealDispatch"/>).</item>
    /// <item>0o24715..0o24720: read X5ACT (ext block + 0x0A, ORCON 0x0A) and, while it is
    ///   NONZERO, branch back to IDLE_1 -> the machine SPINS here.</item>
    /// <item>0o24721 IDLE_2: when X5ACT reads 0 (the DOORBELL), re-arm it (WR,POF writes SC14
    ///   back) then fall into <c>ACTIVATE</c> (0o24723) -> <c>LOCK_QUE</c> -> walk X5BEX.</item>
    /// </list>
    ///
    /// <para><b>The two wake paths are physically different [V]</b></para>
    /// A KICK / OCB message is an ACCP TRAP: the ACCP sets an AFLAG bit and/or parks a word,
    /// and <c>SCAN_ACCP</c> / <c>ATRAP_CHK</c> dispatch it (a PREEMPT). The ordinary activation
    /// is the <c>X5ACT := 0</c> DOORBELL, found by the plain memory poll at ORCON 0x0A - no
    /// trap, no AFLAG bit. This fixture demonstrates each independently.
    ///
    /// Layout mirrors <c>MailboxIdleTests</c> and <c>MailboxClrKickTests</c> deliberately, so
    /// the three fixtures describe one model.
    /// </remarks>
    [TestFixture]
    public class OctobusTrapInterruptTests
    {
        // --- Idle poll spine (octal -> hex), from MICRO-5800-B30.LABE / .md ---
        private const int Idle = 0x29B8;        // 0o24670 IDLE
        private const int Idle1 = 0x29C2;       // 0o24702 IDLE_1 (calls SCAN_ACCP)
        private const int Idle2 = 0x29D1;       // 0o24721 IDLE_2 (re-arm X5ACT, then ACTIVATE)
        private const int Activate = 0x29D3;    // 0o24723 ACTIVATE (found work via doorbell)

        // --- ACCP poll / trap dispatch ---
        private const int ScanAccp = 0x1D6C;    // 0o16554 SCAN_ACCP (reads live AFLAG -> SC13)
        private const int AtrapChk = 0x1D7A;    // 0o16572 ATRAP_CHK (drains RF2-parked trap word)
        private const int TrapOcba = 0x1D68;    // 0o16550 TRAP_OCBA  (LC=7 -> TRAP_ATRP)
        private const int TrapOcbak = 0x1D6A;   // 0o16552 TRAP_OCBAK (LC=8 -> TRAP_OMESS)
        private const int TrapOtrp = 0x1D76;    // 0o16566 TRAP_OTRP  ("other trap", NOTREC 210)
        private const int TrapPwf = 0x172D;     // 0o13455 TRAP_PWF   (power-fail warning)
        private const int TrapAccp = 0x16CB;    // 0o13313 TRAP_ACCP  (MIC,VECT := LC classifier)
        private const int TrapVect = 0x16CE;    // 0o13316 TRAP_VECT  (JMPREL on the vector)

        // --- Inbound message decode chain ---
        private const int TrapOmess = 0x1D0A;   // 0o16412 TRAP_OMESS  (ACCP_READ the word)
        private const int TrapOmess1 = 0x1D0B;  // 0o16413 TRAP_OMESS1 (PROC0==0 -> OCB_DECODE)
        private const int OcbDecode = 0x1D0F;   // 0o16417 OCB_DECODE
        private const int OcbMesK = 0x1D14;     // 0o16424 OCB_MES_K (fast-path 0o100501)
        private const int OcbDecK = 0x1D18;     // 0o16430 OCB_DEC_K (64-entry kick table)
        private const int OcbKick03 = 0x2B52;   // 0o25522 OCB_KICK03 (CLRKICK / X5CLR)

        // --- Mailbox geometry (mirrors MailboxIdleTests / MailboxClrKickTests) ---
        private const uint ExtBlock = 0x1000;   // per-CPU extension block byte address (#CPUDF)
        private const uint HeaderBase = 0x2000; // X500DF global header (image-baked START_MESS)
        private const uint RingBase = 0x3000;   // X5FIF answer-ring byte address (srf 0o2002)

        private const uint X5BexOffset = 0x00;  // word 0  - ex-queue chain head (-1 = empty)
        private const uint X5ActOffset = 0x0A;  // halfword 5 - IDLE doorbell (nonzero=idle, 0=work)
        private const uint X5ProOffset = 0x0C;  // word 6  - loaded process (-1 = ND-500 IDLE)
        private const uint X5ClrOffset = 0x10;  // word 0o10 - clear mask / CLRKICK ack cell
        private const uint X5CclOffset = 0x12;  // word 0o11 - cache-clear counter

        /// <summary>ST0PSYS clear mask: 0o77 = clear tsb+cache+dump+forget process.</summary>
        private const uint StopSystemMask = 0x003F;

        /// <summary>CLRKICK framed kick word 0o100503 (0x8143) - the validated oracle kick.</summary>
        private const uint ClrKickWord = 0x8143;

        // =====================================================================
        // 1. THE IDLE LOOP: what it polls, and what does NOT wake it.
        // =====================================================================

        /// <summary>
        /// From IDLE with a QUIET bus (X5ACT nonzero, no AFLAG bits, empty chain), the machine
        /// spins the poll: it visits <c>ATRAP_CHK</c> and <c>SCAN_ACCP</c> every pass and reads
        /// X5ACT, but it NEVER reaches ACTIVATE and never enters a trap handler.
        /// </summary>
        /// <remarks>
        /// This is the negative control for wake-up: it establishes that neither a parked trap
        /// (ATRAP_CHK finds nothing) nor a live AFLAG bit (SCAN_ACCP finds nothing) nor a
        /// doorbell (X5ACT stays nonzero) is present, and therefore no work is dispatched.
        /// </remarks>
        [Test]
        public void IdleLoop_QuietBus_PollsAccpButNeverActivates()
        {
            CpuND5000UC cpu = Build(out ArrayMicroMemory mem, out StubAccpController accp, StopSystemMask);

            // X5ACT nonzero = "idle, no work". Empty chain. No AFLAG bit asserted.
            mem.Write(ExtBlock + X5BexOffset, 4, 0xFFFFFFFF);
            mem.Write(ExtBlock + X5ActOffset, 2, 0xFFFF);
            cpu.State.Mpc = Idle;

            HashSet<int> visited = new HashSet<int>();
            bool sawActivate = false;
            bool sawTrapHandler = false;
            for (int tick = 0; tick < 30000; tick++)
            {
                int pc = cpu.State.Mpc;
                visited.Add(pc);
                if (pc == Activate)
                {
                    sawActivate = true;
                }
                if (pc == TrapOmess || pc == OcbKick03 || pc == TrapAccp)
                {
                    sawTrapHandler = true;
                }
                cpu.Tick();
            }

            TestContext.Out.WriteLine("--- quiet idle poll ---");
            TestContext.Out.WriteLine($"visited SCAN_ACCP (0o16554): {visited.Contains(ScanAccp)}");
            TestContext.Out.WriteLine($"visited ATRAP_CHK (0o16572): {visited.Contains(AtrapChk)}");
            TestContext.Out.WriteLine($"visited IDLE_1    (0o24702): {visited.Contains(Idle1)}");
            TestContext.Out.WriteLine($"reached ACTIVATE  (0o24723): {sawActivate}");
            TestContext.Out.WriteLine($"reached any trap handler:    {sawTrapHandler}");

            Assert.That(visited.Contains(ScanAccp), Is.True,
                "the idle loop must poll the ACCP through SCAN_ACCP (0o16554) each pass");
            Assert.That(visited.Contains(AtrapChk), Is.True,
                "the idle loop must drain parked async traps through ATRAP_CHK (0o16572)");
            Assert.That(sawActivate, Is.False,
                "a quiet bus (X5ACT nonzero, no AFLAG) must NOT reach ACTIVATE - nothing woke it");
            Assert.That(sawTrapHandler, Is.False,
                "a quiet bus must not enter any trap handler");
        }

        /// <summary>
        /// The ordinary DOORBELL: writing <c>X5ACT := 0</c> (no AFLAG bit, no kick) makes the
        /// idle poll fall through IDLE_2 into ACTIVATE. This is NOT a trap - it is the plain
        /// memory poll at ORCON 0x0A finding zero.
        /// </summary>
        [Test]
        public void IdleLoop_X5actZeroDoorbell_FallsIntoActivate_NotATrap()
        {
            CpuND5000UC cpu = Build(out ArrayMicroMemory mem, out StubAccpController accp, StopSystemMask);

            // The doorbell: X5ACT = 0 = "work available". Chain empty so ACTIVATE has nothing
            // to walk and simply returns to idle - we only care that ACTIVATE is REACHED.
            mem.Write(ExtBlock + X5BexOffset, 4, 0xFFFFFFFF);
            mem.Write(ExtBlock + X5ActOffset, 2, 0);
            cpu.State.Mpc = Idle;

            bool reachedActivate = false;
            bool enteredTrapDispatch = false;
            for (int tick = 0; tick < 30000; tick++)
            {
                int pc = cpu.State.Mpc;
                if (pc == Activate)
                {
                    reachedActivate = true;
                }
                if (pc == TrapAccp || pc == TrapOmess)
                {
                    enteredTrapDispatch = true;
                }
                if (reachedActivate)
                {
                    break;
                }
                cpu.Tick();
            }

            TestContext.Out.WriteLine("--- X5ACT:=0 doorbell ---");
            TestContext.Out.WriteLine($"reached ACTIVATE (0o24723): {reachedActivate}");
            TestContext.Out.WriteLine($"entered trap dispatch:      {enteredTrapDispatch}");

            Assert.That(reachedActivate, Is.True,
                "an X5ACT:=0 write is the activation doorbell - the idle poll must fall into "
                + "ACTIVATE (0o24723) to walk the queue");
            Assert.That(enteredTrapDispatch, Is.False,
                "the doorbell is a memory poll, NOT an ACCP trap - it must not pass through "
                + "TRAP_ACCP/TRAP_OMESS");
        }

        // =====================================================================
        // 2. THE AFLAG BIT MAP as the microcode TESTS it (SCAN_ACCP).
        // =====================================================================

        /// <summary>
        /// Sets each AFLAG dispatch bit (5, 6, 11, 12) individually, enters <c>SCAN_ACCP</c>,
        /// and records the real destination the microcode jumps to. This is the authoritative
        /// bit map, read off the running B30 rather than any document.
        /// </summary>
        /// <remarks>
        /// SCAN_ACCP has a ONE-WORD CONDITION DELAY: word N's <c>COND,MZRO</c> tests the ALU
        /// result of word N-1. Read with that delay the chain (0o16554..0o16565) resolves to:
        /// bit 11 -> TRAP_PWF, bit 12 -> TRAP_OCBAK, bit 5 -> TRAP_OCBA, bit 6 -> TRAP_OTRP.
        /// This test confirms all four at once and fails if any two collide (which would mean
        /// the routine never discriminated and the measurement is vacuous).
        /// </remarks>
        [Test]
        public void ScanAccp_EachAflagBit_NamesItsRealDispatch()
        {
            string b5 = ScanFor(a => a.AsyncTrapPending = 1);
            string b6 = ScanFor(a => a.OtherTrapPending = 1);
            string b11 = ScanFor(a => a.PowerFailWarning = 1);
            string b12 = ScanFor(a => a.OcbPending = 1);

            TestContext.Out.WriteLine("=== SCAN_ACCP live-AFLAG dispatch (real B30) ===");
            TestContext.Out.WriteLine($"AFLAG bit  5 (BM05, async trap)    -> {b5}");
            TestContext.Out.WriteLine($"AFLAG bit  6 (BM06, other trap)    -> {b6}");
            TestContext.Out.WriteLine($"AFLAG bit 11 (BM13, power fail)    -> {b11}");
            TestContext.Out.WriteLine($"AFLAG bit 12 (BM14, OCB kick/msg)  -> {b12}");
            TestContext.Out.WriteLine(
                "TRAP_OCBA=0o16550 TRAP_OCBAK=0o16552 TRAP_OTRP=0o16566 TRAP_PWF(dispatch to)=0o13455");

            // The kick/message bit (12) must reach the OMESS dispatch arm; the async-trap bit
            // (5) must reach the ATRP dispatch arm. These are the two the contract depends on.
            Assert.That(b12, Does.Contain("TRAP_OCBAK"),
                "AFLAG bit 12 (OCB kick / message pending) must dispatch via TRAP_OCBAK -> TRAP_OMESS");
            Assert.That(b5, Does.Contain("TRAP_OCBA"),
                "AFLAG bit 5 (async trap word pending) must dispatch via TRAP_OCBA -> TRAP_ATRP");

            // Anti-vacuous: all four destinations must be distinct.
            HashSet<string> distinct = new HashSet<string> { b5, b6, b11, b12 };
            Assert.That(distinct.Count, Is.EqualTo(4),
                "the four AFLAG bits must reach four different destinations or the scan never "
                + "discriminated");
        }

        /// <summary>
        /// Sets one AFLAG bit via <paramref name="arm"/>, enters SCAN_ACCP, and returns a label
        /// for the first CS address reached outside the SCAN_ACCP body.
        /// </summary>
        private static string ScanFor(Action<AccessModule> arm)
        {
            CpuND5000UC cpu = Build(out ArrayMicroMemory _, out StubAccpController _, 0);
            arm(cpu.Regs.Access);
            cpu.State.Mpc = ScanAccp;

            int landed = -1;
            for (int tick = 0; tick < 64; tick++)
            {
                cpu.Tick();
                int pc = cpu.State.Mpc;
                // SCAN_ACCP body is 0o16554..0o16565 (0x1D6C..0x1D75). The first address
                // outside it is the dispatch target.
                if (pc < ScanAccp || pc > 0x1D75)
                {
                    landed = pc;
                    break;
                }
            }

            if (landed < 0)
            {
                return "did-not-leave-SCAN_ACCP";
            }
            string name =
                landed == TrapOcba ? "TRAP_OCBA" :
                landed == TrapOcbak ? "TRAP_OCBAK" :
                landed == TrapOtrp ? "TRAP_OTRP" :
                landed == 0x1D77 ? "TRAP_PWF-arm(0o16567)" :   // 0o16557 fall-through toward TRAP_PWF
                "unnamed";
            return $"{name} @ 0o{Convert.ToString(landed, 8)}";
        }

        // =====================================================================
        // 3. THE FULL KICK/MESSAGE PATH: ATRAP -> TRAP_OMESS -> OCB_DECODE -> handler.
        // =====================================================================

        /// <summary>
        /// Drives a real CLRKICK through the trap dispatch (the validated KickHarness shape),
        /// records the exact CS path ATRAP -> TRAP_OMESS -> OCB_DECODE -> OCB_MES_K ->
        /// OCB_DEC_K -> OCB_KICK03, and asserts the kick-3 acknowledge contract.
        /// </summary>
        /// <remarks>
        /// The kick word is FRAMED (0o1005nn = 0x8143 for CLRKICK), delivered into AOB with
        /// ATRAP, and AFLAG bit 12 (OcbPending) asserted. Entry at TRAP_OMESS (0o16412) is the
        /// proven harness entry from <c>MailboxClrKickTests</c>. OCB_KICK03's outcome is the
        /// independently-known oracle: X5CLR:=0, X5CCL:=1, X5PRO:=-1.
        /// </remarks>
        [Test]
        public void KickPath_ClrKick_TracesDecodeChainAndAcknowledges()
        {
            CpuND5000UC cpu = Build(out ArrayMicroMemory mem, out StubAccpController accp, StopSystemMask);

            accp.DeliverNow(ClrKickWord, true);   // word in AOB + ATRAP
            cpu.Regs.Access.OcbPending = 1;        // AFLAG bit 12 = OCB kick/message pending
            cpu.State.Mpc = TrapOmess;

            // Ordered log of the milestone CS addresses actually stepped through.
            List<string> milestones = new List<string>();
            int[] wanted = { TrapOmess, TrapOmess1, OcbDecode, OcbMesK, OcbDecK, OcbKick03 };
            string[] labels =
            {
                "TRAP_OMESS 0o16412", "TRAP_OMESS1 0o16413", "OCB_DECODE 0o16417",
                "OCB_MES_K 0o16424", "OCB_DEC_K 0o16430", "OCB_KICK03 0o25522"
            };
            HashSet<int> seen = new HashSet<int>();
            bool reachedKick03 = false;

            for (int tick = 0; tick < 20000; tick++)
            {
                int pc = cpu.State.Mpc;
                for (int i = 0; i < wanted.Length; i++)
                {
                    if (pc == wanted[i] && seen.Add(pc))
                    {
                        milestones.Add(labels[i]);
                    }
                }
                if (pc == OcbKick03)
                {
                    reachedKick03 = true;
                }
                cpu.Tick();
            }

            TestContext.Out.WriteLine("--- CLRKICK decode chain (in order reached) ---");
            for (int i = 0; i < milestones.Count; i++)
            {
                TestContext.Out.WriteLine($"  {i + 1}. {milestones[i]}");
            }
            uint x5clr = mem.Read(ExtBlock + X5ClrOffset, 2);
            uint x5ccl = mem.Read(ExtBlock + X5CclOffset, 2);
            uint x5pro = mem.Read(ExtBlock + X5ProOffset, 2);
            TestContext.Out.WriteLine($"X5CLR={x5clr:X4} X5CCL={x5ccl:X4} X5PRO={x5pro:X4} AOBF={cpu.Regs.Access.AobFull}");

            Assert.That(reachedKick03, Is.True,
                "a framed CLRKICK delivered into AOB must decode through OCB_DECODE/OCB_DEC_K "
                + "to OCB_KICK03");
            Assert.That(seen.Contains(OcbDecode), Is.True, "the path must pass OCB_DECODE");
            // The kick-3 acknowledge contract (the CpuND500 equivalent must reproduce all three).
            Assert.That(x5clr, Is.EqualTo(0u), "X5CLR:=0 - the CLRKICK acknowledge ST0PSYS polls for");
            Assert.That(x5ccl, Is.EqualTo(1u), "X5CCL:=1 - cache-clear counter");
            Assert.That(x5pro, Is.EqualTo(0xFFFFu), "X5PRO:=-1 - ND-500 IDLE (forget process)");
            Assert.That(cpu.Regs.Access.AobFull, Is.EqualTo(0),
                "the kick word must be COLLECTED from AOB (AOBF clear) - the ACCP would otherwise "
                + "report 'AOB not read by microprogram within timeout'");
        }

        /// <summary>
        /// The kick preempts IDLE: entering at IDLE with AFLAG bit 12 set and a framed kick in
        /// AOB, the idle poll's <c>SCAN_ACCP</c> catches the bit and dispatches all the way to
        /// OCB_KICK03 - i.e. the wake-from-idle-by-kick path really runs end to end.
        /// </summary>
        [Test]
        public void KickPath_FromIdle_ScanAccpPreemptsToHandler()
        {
            CpuND5000UC cpu = Build(out ArrayMicroMemory mem, out StubAccpController accp, StopSystemMask);

            // X5ACT nonzero so the DOORBELL is NOT what wakes it - only the kick can.
            mem.Write(ExtBlock + X5BexOffset, 4, 0xFFFFFFFF);
            mem.Write(ExtBlock + X5ActOffset, 2, 0xFFFF);

            accp.DeliverNow(ClrKickWord, true);
            cpu.Regs.Access.OcbPending = 1;
            cpu.State.Mpc = Idle;

            bool sawScan = false;
            bool sawOcbak = false;
            bool sawOmess = false;
            bool reachedKick03 = false;
            for (int tick = 0; tick < 30000; tick++)
            {
                int pc = cpu.State.Mpc;
                if (pc == ScanAccp) { sawScan = true; }
                if (pc == TrapOcbak) { sawOcbak = true; }
                if (pc == TrapOmess) { sawOmess = true; }
                if (pc == OcbKick03) { reachedKick03 = true; }
                // Do NOT break at OCB_KICK03 - the handler's writes happen on the ticks that
                // FOLLOW entry, so run the full budget and read X5CLR at the end.
                cpu.Tick();
            }

            TestContext.Out.WriteLine("--- kick preempts idle ---");
            TestContext.Out.WriteLine(
                $"SCAN_ACCP={sawScan} TRAP_OCBAK={sawOcbak} TRAP_OMESS={sawOmess} OCB_KICK03={reachedKick03}");
            TestContext.Out.WriteLine(
                $"X5CLR after={mem.Read(ExtBlock + X5ClrOffset, 2):X4} (0 = acknowledged)");

            Assert.That(sawScan, Is.True, "the idle poll must reach SCAN_ACCP");
            Assert.That(reachedKick03, Is.True,
                "SCAN_ACCP must catch AFLAG bit 12 and dispatch the kick through to OCB_KICK03 "
                + "- proving the kick is a genuine preempt of the idle loop, not just the doorbell");
            Assert.That(mem.Read(ExtBlock + X5ClrOffset, 2), Is.EqualTo(0u),
                "the preempted kick must still produce the CLRKICK acknowledge");
        }

        // =====================================================================
        // 4/5. THE CONTRACT: what an incoming-message trap leaves changed vs unchanged.
        // =====================================================================

        /// <summary>
        /// Records the register / memory state before and after servicing a CLRKICK trap, so the
        /// "contract" a high-level <c>CpuND500</c> must reproduce is measured, not guessed.
        /// </summary>
        /// <remarks>
        /// <para><b>What the trap touches (the CpuND500 must reproduce):</b></para>
        /// the mailbox cells the handler is defined to write (here X5CLR/X5CCL/X5PRO for kick 3),
        /// the AOB buffer (the kick word is consumed - AOBF clears), and the dispatch scratch
        /// (SC13 holds the AFLAG snapshot, MIC.VECT holds the trap vector).
        /// <para><b>What it must LEAVE ALONE:</b></para>
        /// the message LINK sentinel, the global queue header, and the answer-ring counters -
        /// a bare kick does not post an answer, so a functional core answering an OCB message
        /// must not disturb these on the kick path.
        /// </remarks>
        [Test]
        public void IncomingTrap_Contract_RecordsChangedAndUnchangedState()
        {
            CpuND5000UC cpu = Build(out ArrayMicroMemory mem, out StubAccpController accp, StopSystemMask);

            mem.Write(ExtBlock + X5BexOffset, 4, 0xFFFFFFFF);
            mem.Write(ExtBlock + X5ActOffset, 2, 0xFFFF);

            // Snapshot the "must not change" cells before servicing.
            uint hdrLockBefore = mem.Read(HeaderBase + 0, 4);
            uint ringFylBefore = mem.Read(HeaderBase + 8, 2);
            uint ringSlot0Before = mem.Read(RingBase, 4);

            accp.DeliverNow(ClrKickWord, true);
            cpu.Regs.Access.OcbPending = 1;
            cpu.State.Mpc = TrapOmess;

            uint micVect = 0;
            for (int tick = 0; tick < 20000; tick++)
            {
                if (cpu.State.Mpc == TrapAccp)
                {
                    micVect = cpu.Regs.MicVect;   // vector loaded at the classifier
                }
                cpu.Tick();
            }

            TestContext.Out.WriteLine("--- incoming-trap contract (CLRKICK) ---");
            TestContext.Out.WriteLine("CHANGED by the trap:");
            TestContext.Out.WriteLine($"  X5CLR  = {mem.Read(ExtBlock + X5ClrOffset, 2):X4} (was {StopSystemMask:X4})");
            TestContext.Out.WriteLine($"  X5CCL  = {mem.Read(ExtBlock + X5CclOffset, 2):X4}");
            TestContext.Out.WriteLine($"  X5PRO  = {mem.Read(ExtBlock + X5ProOffset, 2):X4}");
            TestContext.Out.WriteLine($"  AOBF   = {cpu.Regs.Access.AobFull} (kick word consumed)");
            TestContext.Out.WriteLine($"  SC13   = {cpu.Regs.Wrf[22]:X8} (AFLAG snapshot)");
            TestContext.Out.WriteLine($"  MIC.VECT at TRAP_ACCP = {micVect:X8}");
            TestContext.Out.WriteLine("UNCHANGED by the trap:");
            TestContext.Out.WriteLine($"  header lock word 0 = {mem.Read(HeaderBase + 0, 4):X8} (was {hdrLockBefore:X8})");
            TestContext.Out.WriteLine($"  ring X5FYL         = {mem.Read(HeaderBase + 8, 2):X4} (was {ringFylBefore:X4})");
            TestContext.Out.WriteLine($"  ring slot 0        = {mem.Read(RingBase, 4):X8} (was {ringSlot0Before:X8})");

            // A bare kick posts NO answer: the answer-ring and its counters stay put.
            Assert.That(mem.Read(HeaderBase + 8, 2), Is.EqualTo(ringFylBefore),
                "a CLRKICK must NOT advance the X5FYL answer-ring counter (it answers via X5CLR, "
                + "not via the ring)");
            Assert.That(mem.Read(RingBase, 4), Is.EqualTo(ringSlot0Before),
                "a CLRKICK must NOT write the answer ring");
            Assert.That(mem.Read(HeaderBase + 0, 4), Is.EqualTo(hdrLockBefore),
                "the global queue lock word must be released back to its pre-trap value");
            // And the acknowledge itself must be present.
            Assert.That(mem.Read(ExtBlock + X5ClrOffset, 2), Is.EqualTo(0u),
                "X5CLR:=0 acknowledge must be produced");
        }

        // =====================================================================
        // Shared harness.
        // =====================================================================

        /// <summary>
        /// Builds a CpuND5000UC on the real B30 image with the srf comm block and a hand-laid
        /// mailbox (extension block, global header, answer ring), plus a stub ACCP on the
        /// Access Module seam. Mirrors MailboxIdleTests / MailboxClrKickTests exactly.
        /// </summary>
        /// <param name="mem">The backing memory, for laying down / reading mailbox cells.</param>
        /// <param name="accp">The stub ACCP controller (for delivering kicks into AOB).</param>
        /// <param name="clrMask">Value preloaded into X5CLR.</param>
        /// <returns>The configured CPU (Mpc left for the caller to set).</returns>
        private static CpuND5000UC Build(
            out ArrayMicroMemory mem, out StubAccpController accp, uint clrMask)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));

            mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            accp = new StubAccpController(cpu.Regs.Access);

            // srf comm block: #CPUDF (0o2017 -> 0x40F) = extension block; FIFOB (0o2002 ->
            // 0x402) = answer-ring base; 0o2001 = ring capacity; SYSPAR word 1 (0o2006) = 0;
            // PROC0 (0o2013 -> 0x40B) = 0 so TRAP_OMESS1 routes to OCB_DECODE, not OCTO_SOFT.
            cpu.Regs.Srf[0x40F] = ExtBlock;
            cpu.Regs.Srf[0x402] = RingBase;
            cpu.Regs.Srf[0x401] = 8;
            cpu.Regs.Srf[0x406] = 0;
            cpu.Regs.Srf[0x40B] = 0;

            // Extension block: empty chain, idle work flag, the clear mask under test.
            mem.Write(ExtBlock + X5BexOffset, 4, 0xFFFFFFFF);
            mem.Write(ExtBlock + X5ActOffset, 2, 0xFFFF);
            mem.Write(ExtBlock + X5ClrOffset, 2, clrMask);

            // Global header: queue lock free, ring counters zeroed, capacity set.
            mem.Write(HeaderBase + 0, 4, 0);
            mem.Write(HeaderBase + 6, 2, 0);
            mem.Write(HeaderBase + 8, 2, 0);
            mem.Write(HeaderBase + 10, 2, 8);

            return cpu;
        }
    }
}
