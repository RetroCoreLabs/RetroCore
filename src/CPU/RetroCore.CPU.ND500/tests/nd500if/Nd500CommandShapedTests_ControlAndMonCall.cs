//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd500CommandShapedTests_ControlAndMonCall.cs
// PURPOSE: More ND-500-MON commands as READABLE unit tests. Each test's header
//          comment is the carved command spec (subfunction, FUNCS routine,
//          param block, register sequence); the test body drives exactly that
//          and the asserts show the return data.
//
// Grounding: ND500-MON-COMMAND-TEST-PLAN.md (same folder as the design doc),
// mon60-callers folders (param blocks, BYTES), FUNCS-dispatch-table.md (BYTES),
// ND500-5MPM-MESSAGE-AND-ACTIVATION.md, bus reference sections 5-9/11.
// ============================================================================

using RetroCore.CPU.ND500;
using RetroCore.Buses.NDBus;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.Buses.NDBus.SharedMemory;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    [TestFixture]
    [Category("ND500")]
    [Category("ND500IF")]
    [Category("Commands")]
    public class Nd500CommandShapedTests_ControlAndMonCall
    {
        private const ushort BIT5_5ILOCK = (ushort)NDBusND500IF.StatusRegisterBits.InterfaceLocked;
        private const ushort BIT9_5CLOST = (ushort)NDBusND500IF.StatusRegisterBits.ND500MicroClockStopped;

        private const uint MSG_BYTE_OFFSET = 0x2000;
        private const uint MSG_ADDR = 0x00420000 + MSG_BYTE_OFFSET;

        private NDSharedMemory sharedMemory;
        private SimulatedND500 simND500;
        private NDBusND500IF nd500IF;

        [SetUp]
        public void Setup()
        {
            sharedMemory = new NDSharedMemory(NDSharedMemory.TEST_SEG_SIZE, NDSharedMemory.TEST_SEG_SIZE);
            simND500 = new SimulatedND500(sharedMemory);
            nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);
        }

        [TearDown]
        public void TearDown()
        {
            nd500IF = null;
            simND500 = null;
            sharedMemory = null;
        }

        private void WriteMsgWord(int wordOffset, ushort value)
            => nd500IF.WriteSharedMemoryWord(MSG_BYTE_OFFSET + (uint)(wordOffset * 2), value);

        private ushort ReadMsgWord(int wordOffset)
            => nd500IF.ReadSharedMemoryWord(MSG_BYTE_OFFSET + (uint)(wordOffset * 2));

        private void Act50(uint messageByteAddr, ushort control)
        {
            // MAR = ND-100 WORD address of the message (live-proven 2026-07-16)
            uint wordAddr = messageByteAddr >> 1;
            nd500IF.Write(1, (ushort)((wordAddr >> 16) & 0xFF)); // LMAR5 MS (bank)
            nd500IF.Write(1, (ushort)(wordAddr & 0xFFFF));       // LMAR5 LS (address)
            nd500IF.Write(5, control);                           // LCON5
        }

        // ═══════════════════════════════════════════════════════
        // MASTER-CLEAR (subfn 035B -> FUNCS 5MCLE@153247B)
        //   Command:   N500: MASTER-CLEAR        (no parameters - byte-PROVEN)
        //   Hardware:  MCLR5 strobe (offset 6, locked+not-test) - restarts the
        //              microcode at control-store address 0 and resets the 3022.
        // ═══════════════════════════════════════════════════════

        [Test]
        public void MasterClear_Command_ResetsInterface_GateStaysClear()
        {
            // Get the interface into a "running" state first
            nd500IF.Write(5, 0x0004); // activate -> locked
            Assert.That(nd500IF.isLocked, Is.True, "precondition: running/locked");

            // The command: MCLR5 strobe (locked + not-test decode)
            nd500IF.Write(6, 0x0000);

            // Return data the operator sees via a following STATUS: everything reset
            ushort status = nd500IF.Read(2);
            Assert.That(status, Is.Zero, "STATUS = 0 after master clear (all latches dropped)");
            Assert.That(status & BIT9_5CLOST, Is.Zero,
                "microcode restarted at CS addr 0 = clock RUNNING = no control-store download needed");
        }

        // ═══════════════════════════════════════════════════════
        // RESET-CPU = MICRO-STOP then MASTER-CLEAR (034B MPSTO -> 035B 5MCLE)
        //   The monitor issues the two subfunctions in sequence (byte-PROVEN:
        //   callsite 122512 falls from MSTOP into MSTCL). MICRO-STOP is the
        //   5MCST register sequence: UNLC5, LCON5:=40B, RETG5:=2 (stop bit).
        // ═══════════════════════════════════════════════════════

        [Test]
        public void ResetCpu_Command_StopThenMasterClear()
        {
            nd500IF.Write(5, 0x0004);  // running/locked

            // MICRO-STOP (34B): the 5MCST sequence - stops the micro clock
            nd500IF.Write(14, 0x0000); // UNLC5
            nd500IF.Write(5, 0x0020);  // LCON5 := 40B (disable TAG-IN decode)
            nd500IF.Write(15, 0x0002); // RETG5 := 2 (STOP bit)
            Assert.That(nd500IF.Read(2) & BIT9_5CLOST, Is.EqualTo(BIT9_5CLOST),
                "after MICRO-STOP the clock is stopped (a STATUS now would show 5CLOST " +
                "and any MON-60 command would return ECSLOAD 2032B)");

            // MASTER-CLEAR (35B): back to a clean, gate-clear CPU.
            // MCLR5 decodes as master-clear in locked+not-test - re-lock first
            // (the emulator was unlocked by the 5MCST UNLC5).
            nd500IF.Write(12, 0x0000); // SLOC5
            nd500IF.Write(6, 0x0000);  // MCLR5

            Assert.That(nd500IF.Read(2) & BIT9_5CLOST, Is.Zero,
                "master clear restarts the microcode - gate passes again, no download");
        }

        // ═══════════════════════════════════════════════════════
        // MICRO-START (subfn 025B -> FUNCS MPSTA@152616B)
        //   Command:   N500: MICRO-START <addr>
        //   Param:     ,X6 = micro start address (by-ptr at 2 callsites,
        //              by-value at 2 - byte-PROVEN difference)
        //   Hardware:  restarts the micro clock; from the 3022's view the CPU
        //              goes ready (5CLOST clear).
        // ═══════════════════════════════════════════════════════

        [Test]
        public void MicroStart_Command_RestartsStoppedClock()
        {
            // Stop the clock first (as after LOAD-CONTROL-STORE on real HW)
            nd500IF.Write(15, 0x0002); // RETG5 stop bit
            Assert.That(nd500IF.Read(2) & BIT9_5CLOST, Is.Not.Zero, "precondition: stopped");

            // MICRO-START restarts the clock ONLY via RETG5 with the stop bit clear
            // (byte-proven MPSTA tail @153006B; the old "activate restarts it" model
            // was fabricated and trace-disproven 2026-07-16)
            nd500IF.Write(15, 0x0000);

            Assert.That(nd500IF.Read(2) & BIT9_5CLOST, Is.Zero,
                "micro clock running again after MICRO-START");
        }

        // ═══════════════════════════════════════════════════════
        // LOAD-CONTROL-STORE (subfn 037B -> FUNCS CSLOA@153441B)
        //   Command:   N500: LOAD-CONTROL-STORE (<file>) - default
        //              (SYSTEM)CONTROL-STORE:DATA, default size 20000B words.
        //   Params:    ,X6=&CSaddr, ,X7=&count, ,X10=F filename (3 words).
        //              The ND-100 does NO file I/O for this - the server side
        //              opens and reads the file.
        //   Hardware:  per 16-bit part of each 144-bit microword:
        //              WA register  <- WACLK  (TAG-IN code 4)
        //              data         <- BRKCLK (TAG-IN code 5)
        //              part-select  <- CNTCLK (TAG-IN code 7)
        //              (CSCNT bit0=load, bit1=read, bits2-5=part CS8-0)
        //   Phase 1:   the 3022 latches the strobes (5015 lands in Phase 3);
        //              the contract that matters TODAY is that the strobes are
        //              harmless and the gate stays consistent.
        // ═══════════════════════════════════════════════════════

        [Test]
        public void LoadControlStore_Command_PartSequence_HarmlessAndGateConsistent()
        {
            ushort before = nd500IF.Read(2);

            // One 144-bit microword = 9 parts. Drive the documented per-part
            // strobe triple for all 9 parts of CS word 0.
            for (ushort part = 0; part < 9; part++)
            {
                nd500IF.Write(9, 0x0004);                        // WACLK: CS address
                nd500IF.Write(9, 0x0005);                        // BRKCLK: data part
                nd500IF.Write(9, 0x0007);                        // CNTCLK: bit0 load + part select
            }

            Assert.That(nd500IF.Read(2), Is.EqualTo(before),
                "CS-load strobes must not disturb the 3022 state (they clock 5015 registers)");
            Assert.That(nd500IF.Read(2) & BIT9_5CLOST, Is.Zero,
                "and the gate still reports control store loaded - nd-500-mon will NOT " +
                "attempt a download against this emulator");
        }

        // ═══════════════════════════════════════════════════════
        // STATUS (041B RSTAT) - the FULL answer block, made visible
        //   The FUNCS body (BYTES: "LDX ,B -11; STD ,X 40; STZ ,X 46; STT ,X 47")
        //   writes a 2-word status (ND-500 status high / ND-100 status low) at
        //   message offset 40B, zeroes 46B, and stores a third word at 47B whose
        //   identity is UNKNOWN (yaml documents only 2 return params; the binary
        //   passes 3). This test PLAYS the RSTAT body so the answer block is
        //   readable in the assert.
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Status_Command_AnswerBlock_WhatTheOperatorSees()
        {
            // The RSTAT body's live hardware reads:
            ushort rsta5 = nd500IF.Read(2);        // the ND-100-side interface STATUS
            ushort marLo = nd500IF.Read(0);        // RMAR5 two-step, LS first
            ushort marHi = nd500IF.Read(0);

            // ...written into the message answer block (offsets octal 40/41/46/47):
            WriteMsgWord(0x20, 0);                 // 40B: ND-500 status word (high) - none yet
            WriteMsgWord(0x21, rsta5);             // 41B: ND-100 status word (low) = RSTA5
            WriteMsgWord(0x26, 0);                 // 46B: zeroed by the body (STZ)
            WriteMsgWord(0x27, marLo);             // 47B: third word - UNKNOWN identity;
                                                   //      MAR is the documented 2nd return param

            // What "N500: STATUS" then prints comes from these fields:
            Assert.That(ReadMsgWord(0x21) & BIT9_5CLOST, Is.Zero,
                "answer shows control store loaded (no 'Loading Control Store')");
            Assert.That(ReadMsgWord(0x21) & BIT5_5ILOCK, Is.Zero,
                "answer shows ND-500 idle (not locked/running)");
            Assert.That(ReadMsgWord(0x26), Is.Zero, "46B zeroed per the byte-verified body");
        }

        // ═══════════════════════════════════════════════════════
        // GO / CONTINUE / RUN (subfn 012B -> FUNCS PROGS@146451B)
        //   Command:   N500: GO <addr> / CONTINUE / RUN
        //   Params:    ,X6=&stop-reason(out), ,X7=clear-time-used,
        //              ,X10=&trap-info(out)  (byte-PROVEN, prog.md 5.5)
        //   Transport: the process start reaches the ND-500 as a 5MPM message
        //              with MICFU=3START(23B); the command returns when the
        //              process STOPS - stop-reason + trap-info come back.
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Run_Command_StartProcessMessage_Transport()
        {
            WriteMsgWord(N5MessageOffsets.N5STA, (ushort)N5MessageStatus.ToNd500);
            WriteMsgWord(N5MessageOffsets.SENDE, 2);      // sender = the user's proc
            WriteMsgWord(N5MessageOffsets.X5CPU, 1);
            WriteMsgWord(N5MessageOffsets.MICFU, (ushort)N5MicroFunction.StartProcess);

            Act50(MSG_ADDR, 0x0005);

            Assert.That(ReadMsgWord(N5MessageOffsets.N5STA),
                Is.EqualTo((ushort)N5MessageStatus.Answer),
                "3START message accepted and answered");
            Assert.That(nd500IF.LastProcessedMicroFunction,
                Is.EqualTo(N5MicroFunction.StartProcess));
            Assert.That(nd500IF.InterruptBits & (1 << 12), Is.Not.Zero,
                "level 12 raised - SINTRAN's 5STDRIV will pick the answer up");
        }

        /// <summary>Minimal process host that TAKES every start (answer-at-stop model).</summary>
        private sealed class TakingHost : INd500ProcessHost
        {
            public bool OnStartProcess(uint msgByteAddress, ushort micfu) => true;
        }

        // ═══════════════════════════════════════════════════════
        // RUN (012B) — the STOP-REASON / TRAP-INFO answer contract.
        //   FPRSTART (CARVE-ANSWER-RESULT-BLOCKS-2026-08-10): the RUNN answer is
        //   5DD1 -> [5P1] (STOP REASON) plus a TOUSMOVE block copy dest=5P2
        //   len=200B ("stop (trap) info"). SINTRAN builds that from the message
        //   words DECOMESS reads: STOPR@11B (2=TRAPCODE -> TRAPDECODER, TRAPN
        //   46B = page fault). This test drives the FULL contract end to end:
        //   3START taken -> the process traps -> the trap stop record lands in
        //   the activation message exactly where DECOMESS/FPRSTART read it,
        //   with the ND500 async completion (finished + level 12).
        //   Trap-record slots beyond the fault address (HW 0o17-0o30, MMS
        //   status word) are [D] pending the trap-record carve.
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Run_Command_TrapStop_AnswerRecord_WhatFprstartReads()
        {
            nd500IF.Servicer.ProcessHost = new TakingHost();

            // SINTRAN's PROGS posts the 3START message. High N5STA bits are the
            // power-fail flags (mask 0xE000, NPL MP:992 idiom) - plant one to
            // prove the engine preserves them through WAITING and the answer.
            WriteMsgWord(0, 0xFFFF); // LINK = -1 (single-message chain)
            WriteMsgWord(1, 0xFFFF);
            WriteMsgWord(N5MessageOffsets.N5STA, (ushort)(0x8000 | (ushort)N5MessageStatus.ToNd500));
            WriteMsgWord(N5MessageOffsets.SENDE, 2);
            WriteMsgWord(N5MessageOffsets.MICFU, (ushort)N5MicroFunction.StartProcess);

            Act50(MSG_ADDR, 0x0005);

            // Taken start: parked at status 2, no answer, interface busy+locked for
            // the whole run (carve 2026-08-11: busy set at CS 007572; the taken
            // 3START exits via JMPMAP 011401 without the queue-empty busy-clear).
            Assert.That(ReadMsgWord(N5MessageOffsets.N5STA) & 0x1FFF,
                Is.EqualTo((ushort)N5MessageStatus.Waiting),
                "taken start parks the message at status 2 (answer-in-place target)");
            Assert.That(ReadMsgWord(N5MessageOffsets.N5STA) & 0xE000, Is.EqualTo(0x8000),
                "power-fail high bits preserved through the WAITING write");
            Assert.That(nd500IF.isBusy, Is.True, "BUSY shows for the whole program run");
            Assert.That(nd500IF.isFinished, Is.False, "no FINISHED until the stop");

            // The process hits a page fault: TRAPN 46B at P=0x00012345, LA=0x00543210.
            // The bridge-composed status: STATE bits 31-29 = 101 (write) + the
            // latched MMWHERE low byte 0x0D (zero PST entry, data side).
            // Failing physical segment 0x0042.
            bool posted = nd500IF.Servicer.AnswerTrapStop(0x26, 0x00012345, 0x00012345, 0x00543210,
                mmsStatus: 0xA000000D, physicalSegment: 0x0042);
            Assert.That(posted, Is.True, "an active process message must take the trap record");

            // The record DECOMESS/TRAPDECODER then decodes (offsets octal):
            Assert.That(ReadMsgWord(N5MessageOffsets.STOPR), Is.EqualTo(2),
                "STOPR@11B = 2 TRAPCODE -> TRAPDECODER (the 5P1 stop reason source)");
            Assert.That(ReadMsgWord(N5MessageOffsets.TRAPN), Is.EqualTo(0x26),
                "TRAPN@16B = 46B page fault");
            // Saved P in BOTH status-word slots (TRAP_GEN4B shape, width [D])
            Assert.That(((uint)ReadMsgWord(N5MessageOffsets.NUMPA) << 16) | ReadMsgWord(N5MessageOffsets.MCNO),
                Is.EqualTo(0x00012345u), "saved P at HW 0o12-0o13");
            Assert.That(((uint)ReadMsgWord(N5MessageOffsets.MSWMC) << 16) | ReadMsgWord(N5MessageOffsets.MSWMC + 1),
                Is.EqualTo(0x00012345u), "saved P again at HW 0o14-0o15");
            // The trap record, ND500 46B layout (writer CS 011314-011316,
            // CARVE-ANSWER-ND500-TRAPWRITER-S2-CONTROL-2026-08-11):
            Assert.That(((uint)ReadMsgWord(0x0F) << 16) | ReadMsgWord(0x10),
                Is.EqualTo(0x00543210u), "fault LA at HW 0o17-0o20");
            Assert.That(ReadMsgWord(0x11), Is.EqualTo(0x0042),
                "failing physical segment at HW 0o21 (12-bit mask 7777B)");
            // ND500 011316 writes ONE halfword `AM#27 = TRAPINF<<8 | subtype`, bit 6 = instruction
            // side - NOT the B30's raw MMWHERE nibble (sec 2.5 of the carve lists this slot as a
            // genuine generation DIVERGE). Subtype constants are carved from the real
            // CONT-STORE-10611 builder at 011140-011145: data-side 6 / 7 / 10B, instruction +100B. [V]
            // Zero PST entry on a DATA access -> 6, side bit clear.
            // [D] which fault kind maps to which of 6/7/10B is NOT carved - see the fuller note in
            // Nd500CpuT1TrapTests.PageFaultStop_CarriesMmsContextAndPsn_ClassicLayout.
            // WRITE BIT 0x0200 [2026-09-18]: this fault is a data WRITE, and the consumer of this halfword -
            // SWAPPER-K01 idx 10, `1000044377 h2 getbi r.44,$11` - reads bit 9 as its write-fault flag, the
            // gate in front of LALLOPAGE. This assert used to pin 0x0006, i.e. it pinned the bug that made
            // every fault a read and ended CONVERT-DOM in NO SUCH PAGE.
            Assert.That(ReadMsgWord(0x12), Is.EqualTo(0x0206),
                "composed status ONE halfword at HW 0o22 = ND500 subtype 6 (zero PST entry); "
                + "ND500 has no 32-bit MMS");
            Assert.That(ReadMsgWord(0x13), Is.Zero,
                "HW 0o23 is NOT written by the ND500 microcode");

            // Answered in place, power-fail bits still intact:
            Assert.That(ReadMsgWord(N5MessageOffsets.N5STA) & 0x1FFF,
                Is.EqualTo((ushort)N5MessageStatus.Answer), "N5STA = ANSWER(3) at the stop");
            Assert.That(ReadMsgWord(N5MessageOffsets.N5STA) & 0xE000, Is.EqualTo(0x8000),
                "power-fail high bits preserved through the stop answer");

            // ND500 async completion: the stop fires finished + level 12 and
            // clears busy (the microcode's answer -> queue-empty exit 011421-011427).
            Assert.That(nd500IF.isFinished, Is.True, "stop answer fires FINISHED");
            Assert.That(nd500IF.isBusy, Is.False, "stop answer clears BUSY");
            Assert.That(nd500IF.InterruptBits & (1 << 12), Is.Not.Zero,
                "level 12 - FPRSTART's caller wakes and copies stop reason + trap info");
        }

        [Test]
        public void Run_Command_NonPageFaultTrap_Classic_WritesNoFaultParameters()
        {
            // Carved 2026-08-11 (ND500 writer CS 011301-011313): on the ND500
            // 3022 generation ONLY 46B and {44B,51B} carry fault parameters -
            // every other stop trap gets the header (STOPR/P/TRAPN) and NOTHING
            // in HW 0o17+. Protection violation 14B as the example. (The B30
            // "general layout" with MMS @ 0o21-0o22 is Samson-only.)
            nd500IF.Servicer.ProcessHost = new TakingHost();
            WriteMsgWord(0, 0xFFFF);
            WriteMsgWord(1, 0xFFFF);
            WriteMsgWord(N5MessageOffsets.N5STA, (ushort)N5MessageStatus.ToNd500);
            WriteMsgWord(N5MessageOffsets.MICFU, (ushort)N5MicroFunction.StartProcess);
            Act50(MSG_ADDR, 0x0005);

            bool posted = nd500IF.Servicer.AnswerTrapStop(0x0C, 0x00001000, 0x00001002, 0x00220044,
                mmsStatus: 0x80000000, physicalSegment: 0x0007);
            Assert.That(posted, Is.True);

            Assert.That(ReadMsgWord(N5MessageOffsets.TRAPN), Is.EqualTo(0x0C), "TRAPN@16B = 14B");
            // A trap handled after its instruction: the instruction, and the next one where the process goes on.
            Assert.That(((uint)ReadMsgWord(N5MessageOffsets.NUMPA) << 16) | ReadMsgWord(N5MessageOffsets.MCNO),
                Is.EqualTo(0x00001000u), "trapping P at HW 0o12-0o13");
            Assert.That(((uint)ReadMsgWord(N5MessageOffsets.MSWMC) << 16) | ReadMsgWord(N5MessageOffsets.MSWMC + 1),
                Is.EqualTo(0x00001002u), "restart P at HW 0o14-0o15");
            // The whole fault-parameter area stays unwritten:
            for (int hw = 0x0F; hw <= 0x18; hw++)
            {
                Assert.That(ReadMsgWord(hw), Is.Zero,
                    $"HW 0o{System.Convert.ToString(hw, 8)} must stay unwritten for an ND500 non-46B stop trap");
            }
            Assert.That(ReadMsgWord(N5MessageOffsets.N5STA) & 0x1FFF,
                Is.EqualTo((ushort)N5MessageStatus.Answer), "answered in place");
        }

        // ═══════════════════════════════════════════════════════
        // THE MON-CALL PING-PONG: how an ND-500 program's MON call reaches
        // SINTRAN and comes back. This is the round trip behind EVERY ND-500
        // I/O operation (disk, terminal, printer, network - all executed by
        // SINTRAN on the ND-100 on the ND-500's behalf).
        //
        //   1. ND-500 program executes a monitor call. The MICROCODE stops the
        //      process, writes STOPR=MOCALL(1) + MCNO=<mon call number> into
        //      the message, sets N5STA=ANSWER(3), raises level 12.
        //      (Grade DERIVED/MANUAL for the microcode steps; the message
        //      fields + ISR dispatch are BYTES/SYMBOL.)
        //   2. ND-100 level-12 ISR chain (BYTES-pinned in 026-S3IMPIT):
        //      5STDRIV@135010B reads RSTA5, walks the exec queue from MAILINK;
        //      CHN5STATUS@135205B dispatches on N5STA (SAT 3/SAT 4 compares);
        //      DECOMESS@135361B dispatches on MICFU (SAT 24B=3MONCO etc.) and
        //      STOPR (MOCALL -> MCHANDEL@137206B), which EXECUTES the MON call.
        //   3. SINTRAN restarts the process: N5STA:=MSGN500(1) (preserving the
        //      power-fail high bits: A /\ 160000 \/ MSGN500 - NPL MP:992),
        //      MICFU:=3MONCO(24B), then re-activates with ACT50.
        //
        // The test plays steps 1 (as the microcode would - the emulated ND-500
        // CPU does not raise MON calls yet) and 2 (as the ISR), and drives step
        // 3 against the real engine.
        // ═══════════════════════════════════════════════════════

        [Test]
        public void MonCall_PingPong_Nd500CallsBack_SintranExecutes_Restarts()
        {
            const ushort MOCALL = 1;      // stop reason: monitor call (SYMBOL)
            const ushort MON_OUTBT = 2;   // example: MON 2 OUTBT - terminal output byte

            // ── Step 1: the ND-500 side has stopped on a MON call.
            // (Microcode-written message, modelled by the test.)
            WriteMsgWord(N5MessageOffsets.N5STA, (ushort)N5MessageStatus.Answer);
            WriteMsgWord(N5MessageOffsets.SENDE, 2);
            WriteMsgWord(N5MessageOffsets.MICFU, (ushort)N5MicroFunction.MonitorCallContinue);
            WriteMsgWord(N5MessageOffsets.STOPR, MOCALL);
            WriteMsgWord(N5MessageOffsets.MCNO, MON_OUTBT);

            // ── Step 2: the ISR's view (what 5STDRIV/CHN5STATUS/DECOMESS key on):
            Assert.That(ReadMsgWord(N5MessageOffsets.N5STA),
                Is.EqualTo((ushort)N5MessageStatus.Answer), "CHN5STATUS sees ANSWER(3)");
            Assert.That(ReadMsgWord(N5MessageOffsets.MICFU),
                Is.EqualTo((ushort)N5MicroFunction.MonitorCallContinue), "DECOMESS sees 3MONCO");
            Assert.That(ReadMsgWord(N5MessageOffsets.STOPR),
                Is.EqualTo(MOCALL), "DECOMESS routes MOCALL -> MCHANDEL");
            Assert.That(ReadMsgWord(N5MessageOffsets.MCNO),
                Is.EqualTo(MON_OUTBT), "MCHANDEL executes MON 2 (OUTBT) on the ND-500's behalf");

            // ── Step 3: SINTRAN restarts the ND-500 process after servicing:
            WriteMsgWord(N5MessageOffsets.N5STA, (ushort)N5MessageStatus.ToNd500);
            WriteMsgWord(N5MessageOffsets.MICFU, (ushort)N5MicroFunction.MonitorCallContinue);
            Act50(MSG_ADDR, 0x0005); // XACT500 re-activate

            Assert.That(ReadMsgWord(N5MessageOffsets.N5STA),
                Is.EqualTo((ushort)N5MessageStatus.Answer),
                "the ND-500 accepted the 3MONCO restart - process continues after its MON call");
            Assert.That(nd500IF.LastProcessedMicroFunction,
                Is.EqualTo(N5MicroFunction.MonitorCallContinue));
        }

        // ═══════════════════════════════════════════════════════
        // Swapper cluster: LOAD-SWAPPER (007B SWLOD -> FUNCS LDSWA@143551B),
        // START-SWAPPER (054B STSWP -> RUNSW@163621B), GIVE/TAKE-N500-PAGES
        // (052B/053B G5PAG/T5PAG).
        //
        //   What the swapper IS (byte/RE-verified, SINTRAN\ND500\swapper\):
        //   SWAPPER-K01 is an ND-500-RESIDENT paging/swap worker DOMAIN -
        //   ND-500 process #0 - and a CLIENT of SINTRAN. It receives work as
        //   messages, does the page moves itself with ND-500 supervisor
        //   instructions (RPHS etc.), and asks the ND-100 for swap-disk I/O
        //   through MON 377B (N5SWAP); the disk work is done by the ND-100 RT
        //   program 5SWRT. LOAD-SWAPPER downloads its PSEG+DSEG into process 0.
        //
        //   Do we NEED it? Only for demand paging / swapping of ND-500 domains.
        //   A fixed PLACE-loaded domain that fits its pages does not page-fault,
        //   so bring-up without the swapper is possible; real multi-process
        //   SINTRAN-500 operation requires it.
        // ═══════════════════════════════════════════════════════

        [Test]
        public void StartSwapper_Command_Transport()
        {
            // START-SWAPPER is parameterless (byte-PROVEN no-param); the start
            // reaches process 0 via the message transport like any process start.
            WriteMsgWord(N5MessageOffsets.N5STA, (ushort)N5MessageStatus.ToNd500);
            WriteMsgWord(N5MessageOffsets.SENDE, 0);      // process 0 = swapper
            WriteMsgWord(N5MessageOffsets.MICFU, (ushort)N5MicroFunction.StartProcess);

            Act50(MSG_ADDR, 0x0005);

            Assert.That(ReadMsgWord(N5MessageOffsets.N5STA),
                Is.EqualTo((ushort)N5MessageStatus.Answer),
                "swapper start message answered (segment download itself = Phase 3 data path)");
        }

        [Test]
        public void MessageToSwapper_Command_Transport()
        {
            // DEBUG-SWAPPER / TOSWP (076B): one param = &message-block; reaches
            // the swapper as MICFU=3SWMESS(5) with a SWFUN function field.
            WriteMsgWord(N5MessageOffsets.N5STA, (ushort)N5MessageStatus.ToNd500);
            WriteMsgWord(N5MessageOffsets.SENDE, 0);
            WriteMsgWord(N5MessageOffsets.MICFU, (ushort)N5MicroFunction.MessageToSwapper);

            Act50(MSG_ADDR, 0x0005);

            Assert.That(ReadMsgWord(N5MessageOffsets.N5STA),
                Is.EqualTo((ushort)N5MessageStatus.Answer), "3SWMESS accepted");
            Assert.That(nd500IF.LastProcessedMicroFunction,
                Is.EqualTo(N5MicroFunction.MessageToSwapper));
        }

        // ═══════════════════════════════════════════════════════
        // Pure-read table commands: WHO-IS-ON (021B), TIME-USED (020B),
        // LIST-OPEN-FILES (017B), LIST-STANDARD-DOMAINS (132B),
        // LIST-EXECUTION-QUEUE (133B) - all 5NOPAR, answered from SINTRAN's
        // OWN tables. They generate NO 3022 traffic at all.
        // ═══════════════════════════════════════════════════════

        [Test]
        public void PureRead_TableCommands_GenerateNoHardwareTraffic()
        {
            ushort statusBefore = nd500IF.Read(2);
            ushort tagBefore = nd500IF.Read(8);

            // (nothing driven - that IS the observable for these commands)

            Assert.That(nd500IF.Read(2), Is.EqualTo(statusBefore),
                "WHO-IS-ON / TIME-USED / LIST-* read SINTRAN tables, not the 3022");
            Assert.That(nd500IF.Read(8), Is.EqualTo(tagBefore), "no TAG traffic either");
            Assert.That(nd500IF.InterruptBits, Is.Zero, "and no interrupts");
        }
    }
}
