//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.CPU.Microcode.ND5000UC.OctobusStub;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// P5.1 / NLL-P1 - the MON SERVICE + RESUME loop on the microword CPU.
    ///
    /// The existing <see cref="Nd5000CpuProcessBridgeTests"/> proves a program's MON call comes
    /// OUT through the bridge as a MOCALL stop, and (separately) that a restart writes back. What
    /// neither shows is the full cycle a REAL program needs: a MON call is SERVICED and the CPU
    /// RESUMES and runs the NEXT instruction. This fixture establishes that.
    ///
    /// A tiny hand-assembled program does one MON call (via CALLG into segment 31), then a `1 CLR`
    /// that clears X1, then LEAVE. The test services the MON call and resumes the CPU; the fact
    /// that X1 goes from 0xDEADBEEF to 0 proves the CLR ran AFTER the MON - i.e. the CPU resumed.
    /// </summary>
    /// <remarks>
    /// THE CONTRACT (2026-09-09, ND5000UC rung 10 - replaces the 2026-07-24 park): a segment-31
    /// CALL/CALLG sets Regs.L = Regs.P = returnAddress; the bridge writes the MOCALL stop RECORD
    /// (N500A, STOPR=1, NUMPA, MCNO, the argument address array at 0o40, the value array at 0o100)
    /// and the CPU continues in the REAL microcode: LOCK_QUE -> CALL_END9 -> MSG_END0 (N5STA := 3)
    /// -> GIVEINT (doorbell) -> CNTXTSAVE (the process's registers into its context block) -> IDLE.
    /// Nothing parks. To resume, SINTRAN posts a 3MONCO (MICFU 24B, KFLIP, NUMPA as a write-back
    /// mask, FUNCV, the returned values in the value array) and rings X5ACT; the IDLE poll claims
    /// it and MSG_CONMC delivers FUNCV -> X1, KFLIP -> K, copies each masked value to the address
    /// the outbound record noted, and EXECUTEs at P = L. The tests here drive exactly that: they
    /// post the 3MONCO into the mailbox and tick, never touching State.Stopped or Mpc.
    ///
    /// Why the park had to go: with the CPU parked in C#, nothing saved its registers and nothing
    /// polled X5ACT; once a second process (CPU-STAT) was started natively and page-faulted, the
    /// swapper's 3MONCO was claimed by IDLE and restarted from a stale context block (run672).
    /// </remarks>
    [TestFixture]
    public class Nd5000MonServiceLoopTests
    {
        // Mailbox geometry - same addresses as Nd5000CpuProcessBridgeTests / MailboxOracleRunner.
        private const uint ExtBlock = 0x1000;
        private const uint HeaderBase = 0x2000;
        private const uint Message = 0x2800;
        private const uint RingBase = 0x3000;
        private const uint ContextBlock = 0x900;      // X5CPU=0 -> SRF17=1 -> 0x900 (MailboxStartTests geometry)
        private const uint PcbTableBase = 0x00;

        private const uint CodeBase = 0x6000;         // program entry (context-block P)

        private const ushort MicfuStart = 0x13;       // 23B 3START
        private const uint Seg31 = 0xF8000000;        // segment 31 (31 << 27) - SINTRAN MON calls
        private const uint MonNoArg = Seg31 + 0x0B;   // an arbitrary no-arg MON (13B) - serviced as a no-op
        private const uint MonLeave = Seg31 + 0;      // MON 0 = LEAVE

        private const uint X1Preset = 0xDEADBEEF;     // preset into X1; the loaded `1 CLR` must zero it

        /// <summary>
        /// A program on the microword CPU calls a MON, then `1 CLR`. The bridge writes the stop
        /// record, the REAL microcode answers the message and idles, the test posts SINTRAN's
        /// 3MONCO and rings X5ACT, and the microcode's own MSG_CONMC resumes the program; X1 going
        /// 0xDEADBEEF -> FUNCV -> 0 proves FUNCV was delivered and the CLR ran after the MON.
        /// </summary>
        [Test]
        public void MonThenClr_IsServicedAndResumed_OnTheMicrowordCpu()
        {
            ArrayMicroMemory mem = BuildImage();
            uint returnAddress = CodeBase + 7;   // CALLG = opcode + 0xCF + 4 target bytes + argcount byte (AssembleCallg)
            RunNativeMonCycle(mem, MonNoArg, expectedNumpa: 0, returnAddress, funcv: 0x00001234u,
                writeBackAddress: 0, writeBackValue: 0);
        }

        /// <summary>
        /// The whole native stop/restart cycle, asserted step by step against the real microcode:
        ///   1. the program reaches its seg-31 CALLG; the bridge writes the MOCALL record and the CPU
        ///      does NOT park (State.Stopped stays 0);
        ///   2. the microcode itself writes N5STA := 3 (MSG_END0 017420), saves the context
        ///      (CNTXTSAVE: the block's P is the return address), releases X5SEM and idles;
        ///   3. a 3MONCO with KFLIP=0, NUMPA=mask, FUNCV and a returned value is posted and X5ACT
        ///      rung; the IDLE poll claims it, MSG_CONMC writes FUNCV into X1, copies the masked
        ///      value to the address the outbound record noted, and EXECUTEs at P = L, so the
        ///      `1 CLR` after the CALLG runs and zeroes X1.
        /// </summary>
        private static void RunNativeMonCycle(ArrayMicroMemory mem, uint monTarget, ushort expectedNumpa,
            uint returnAddress, uint funcv, uint writeBackAddress, uint writeBackValue)
        {
            CpuND5000UC cpu = BuildCpu(mem);
            MailboxOracleRunner.OracleServicerHost host = new MailboxOracleRunner.OracleServicerHost(mem);
            Nd500MicrocodeServicer servicer = new Nd500MicrocodeServicer(host, Nd500Generation.ND5000);
            Nd5000CpuProcessBridge bridge = new Nd5000CpuProcessBridge(cpu, mem, servicer);
            Assert.That(cpu.NativeMonitorCallExit, Is.True, "the microword bridge hands the stop's exit to the microcode");
            Assert.That(servicer.MicrocodeOwnsProcessActivations, Is.True, "and leaves 3START/3MONCO to the IDLE poll");

            // The 3START is the microcode's: the walk must leave it (N5STA stays 1) and IDLE claims it.
            servicer.ProcessChain(((IServicerHost)host).ResolveMailboxLink(Message));
            Assert.That(mem.Read(Message + (uint)(N5MessageOffsets.N5STA * 2), 2), Is.EqualTo(1u),
                "the servicer must NOT claim a 3START on the microword round - it is the IDLE poll's");
            Assert.That(servicer.StartMessagesSeen, Is.EqualTo(1), "but it still counts the start as SEEN");
            cpu.State.Mpc = 0x29B8;   // IDLE (024670): the poll claims the start and runs MSG_START natively

            const int MaxTicks = 400_000;
            int ticks = 0;
            uint staAddr = Message + (uint)(N5MessageOffsets.N5STA * 2);

            // 1+2. Run until the MICROCODE has answered the stop (N5STA := 3 at MSG_END0 017420).
            while (ticks < MaxTicks && mem.Read(staAddr, 2) != 3)
            {
                cpu.Tick();
                ticks++;
                Assert.That(cpu.State.Stopped, Is.EqualTo(0), $"the CPU must never park on the MON call (tick {ticks}, Mpc=0o{Convert.ToString(cpu.State.Mpc, 8)})");
            }
            Assert.That(mem.Read(staAddr, 2), Is.EqualTo(3u), "the microcode must answer the MON stop itself (N5STA := 3)");
            Assert.That(bridge.Calls, Is.EqualTo(1), "exactly one MON call went through the seam");
            Assert.That(servicer.MonitorCallStopsLeftToMicrocode, Is.EqualTo(1), "and its exit was left to the microcode");

            ushort stopr = (ushort)mem.Read(Message + (uint)(N5MessageOffsets.STOPR * 2), 2);
            ushort numpa = (ushort)mem.Read(Message + (uint)(N5MessageOffsets.NUMPA * 2), 2);
            ushort mcno = (ushort)mem.Read(Message + (uint)(N5MessageOffsets.MCNO * 2), 2);
            Assert.That(stopr, Is.EqualTo((ushort)1), "a MON stop must be STOPR=1 (MOCALL)");
            Assert.That(numpa, Is.EqualTo(expectedNumpa), "NUMPA = the captured argument count");
            Assert.That(mcno, Is.EqualTo((ushort)(monTarget & 0x07FFFFFF)), "the serviced MON is the one the program called");
            if (writeBackAddress != 0)
            {
                Assert.That(mem.Read(Message + 0x40, 4), Is.EqualTo(writeBackAddress),
                    "the argument ADDRESS array at 0o40 holds arg 1's address - MSG_CONMC's write-back target");
            }

            // The microcode's own tail: GIVEINT rang the doorbell (the oracle host records it),
            // CNTXTSAVE saved the process (P = the return address), UNLOCK_QUE released X5SEM, IDLE.
            while (ticks < MaxTicks && !(cpu.State.Mpc >= 0x29B8 && cpu.State.Mpc <= 0x29D3))
            {
                cpu.Tick();
                ticks++;
            }
            TestContext.Out.WriteLine($"after the stop: ticks={ticks} Mpc=0o{Convert.ToString(cpu.State.Mpc, 8)} "
                + $"ctx.P=0x{mem.Read(ContextBlock, 4):X8} X5SEM=0x{mem.Read(HeaderBase, 2):X4} X5FYL={mem.Read(HeaderBase + 8, 2)}");
            Assert.That(cpu.State.Mpc, Is.InRange(0x29B8, 0x29D3), "the microcode must return to IDLE after the stop");
            // GIVEINT (025422-025441) inserts the answered message into the X5FIF ring and bumps the
            // fill index X5FYL at header+8 (measured in the ladder trace: 0x8808 0x12 -> 0x13), then
            // ACCP_WRITE sends the doorbell frame. The oracle host's AnswerWritten is the C# path's
            // hook and is deliberately NOT expected here.
            Assert.That(mem.Read(HeaderBase + 8, 2), Is.EqualTo(1u), "GIVEINT must insert the answer into the ring (X5FYL 0 -> 1)");
            Assert.That(mem.Read(ContextBlock, 4), Is.EqualTo(returnAddress),
                "CNTXTSAVE must have saved P = L (the return address) into the process's context block");
            Assert.That(mem.Read(HeaderBase, 2), Is.EqualTo(0u), "UNLOCK_QUE must release X5SEM");
            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(X1Preset), "X1 is still the preset value: the CLR has not run yet");

            // 3. SINTRAN's restart: OKMONICO (reference §5.1) - KFLIP := 0, NUMPA := write-back mask,
            //    FUNCV := function value, the returned value in 5DP1, MICFU := 3MONCO, N5STA := 1,
            //    then ACTIVATE = ring X5ACT (0 = work pending; IDLE re-arms it to 1).
            bool writeBack = writeBackAddress != 0;
            mem.Write(Message + (uint)(N5MessageOffsets.STOPR * 2), 2, 0);                       // KFLIP = 0 (no error)
            mem.Write(Message + (uint)(N5MessageOffsets.NUMPA * 2), 2, writeBack ? 1u : 0u);   // bit 0 = parameter 1
            mem.Write(Message + (uint)(N5MessageOffsets.MCNO * 2), 2, funcv >> 16);              // FUNCV high
            mem.Write(Message + (uint)(N5MessageOffsets.MSWMC * 2), 2, funcv & 0xFFFF);         // FUNCV low
            if (writeBack)
            {
                mem.Write(Message + 0x80, 4, writeBackValue);                                      // 5AP1/5DP1 = returned value
            }
            mem.Write(Message + (uint)(N5MessageOffsets.MICFU * 2), 2, 0x14);                    // 24B 3MONCO
            mem.Write(staAddr, 2, 1);                                                             // N5STA := MSGN500
            mem.Write(ExtBlock + 0x0A, 2, 0);                                                     // X5ACT: work pending

            bool sawFuncvInX1 = false;
            while (ticks < MaxTicks && cpu.Regs.Wrf[0] != 0)
            {
                cpu.Tick();
                ticks++;
                if (cpu.Regs.Wrf[0] == funcv) sawFuncvInX1 = true;
                Assert.That(cpu.State.Stopped, Is.EqualTo(0), $"no park on the restart either (tick {ticks}, Mpc=0o{Convert.ToString(cpu.State.Mpc, 8)})");
            }

            TestContext.Out.WriteLine($"after the restart: ticks={ticks} X1=0x{cpu.Regs.Wrf[0]:X8} P=0x{cpu.Regs.P:X8} "
                + $"sawFuncvInX1={sawFuncvInX1} wb=0x{(writeBack ? mem.Read(writeBackAddress, 4) : 0):X8}");
            Assert.That(sawFuncvInX1, Is.True, "MSG_CONMC must deliver FUNCV into X1 before the program continues");
            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(0u),
                "the `1 CLR` after the MON ran: the microcode's own 3MONCO restart resumed the program at P = L");
            if (writeBack)
            {
                Assert.That(mem.Read(writeBackAddress, 4), Is.EqualTo(writeBackValue),
                    "MSG_CONMC must copy the masked returned value to the argument's address (reference §5.3)");
            }
            Assert.That(servicer.MonitorCallRestartsSeen, Is.EqualTo(0),
                "the servicer never saw the 3MONCO - it was the IDLE poll's alone (no walk was run for it)");
        }

        /// <summary>
        /// A NORMAL (non-seg-31) CALLG WITH one argument must advance the return address PAST the
        /// argument operand on the microword CPU. The CALLG transfer at CsAddr.CallG1 sets
        /// L := (return address). A 1-arg CALLG is 12 bytes (opcode + 0xCF+4 target + 1 argcount +
        /// 0xC4+4 arg-addr), so a correct capture leaves L = CodeBase+12; the pre-fix bug left it at
        /// CodeBase+7 (target+argcount only), i.e. mid-instruction. This is the regression guard for
        /// the shared CaptureCallArguments loop on the CALLG path. [CALLG arg capture 2026-08-10]
        /// </summary>
        [Test]
        public void NormalCallgWithOneArg_AdvancesReturnAddressPastTheArgument()
        {
            const uint NormalTarget = 0x00007000;   // NOT segment 31 - an ordinary subroutine entry
            uint argAddr = ContextBlock + 0x10;     // any absolute memory operand address

            byte[] callg = AssembleCallg(NormalTarget, argAddr);
            Assert.That(callg.Length, Is.EqualTo(12), "1-arg CALLG must be 12 bytes (opcode+target+argcount+arg)");
            byte[] program = new byte[callg.Length + 0x100];
            for (int i = 0; i < callg.Length; i++) program[i] = callg[i];
            for (int i = 0; i < 0x100; i++) program[callg.Length + i] = 0x03;  // NOOP fill at the target byte too

            ArrayMicroMemory mem = BuildImageWithProgram(program);
            mem.Write(NormalTarget, 1, 0xB8);   // target holds a valid ENTS entry (CALLG entry-point check)
            CpuND5000UC cpu = BuildCpu(mem);
            MailboxOracleRunner.OracleServicerHost host = new MailboxOracleRunner.OracleServicerHost(mem);
            Nd500MicrocodeServicer servicer = new Nd500MicrocodeServicer(host, Nd500Generation.ND5000);
            _ = new Nd5000CpuProcessBridge(cpu, mem, servicer);
            servicer.ProcessChain(((IServicerHost)host).ResolveMailboxLink(Message));
            cpu.State.Mpc = 0x29B8;   // IDLE: the 3START is the microcode's to claim (MicrocodeOwnsProcessActivations)

            // Tick until the CALLG transfer redirects P to the target (normal path sets P := target at
            // CsAddr.CallG1), or we run out of budget. Reading L then reveals the captured return address.
            const int MaxTicks = 400_000;
            int ticks = 0;
            while (ticks < MaxTicks && cpu.Regs.P != NormalTarget && cpu.State.Stopped == 0)
            {
                cpu.Tick();
                ticks++;
            }

            TestContext.Out.WriteLine($"ticks={ticks} P=0x{cpu.Regs.P:X8} L=0x{cpu.Regs.L:X8}");
            Assert.That(cpu.Regs.P, Is.EqualTo(NormalTarget), "CALLG must transfer P to the normal target");
            Assert.That(cpu.Regs.L, Is.EqualTo(CodeBase + 12u),
                "CALLG return address (in L) must be PAST the 1 argument operand (CodeBase+12), "
                + "not mid-instruction at CodeBase+7");
        }

        /// <summary>
        /// The real-program case: a MON call WITH one argument (e.g. OUTBT dev,char) is serviced and
        /// resumed on the microword CPU. The CALLG carries a segment-31 target and 1 argument address;
        /// the stop record must carry NUMPA=1, MCNO and the argument's ADDRESS in the 0o40 array, and
        /// the microcode's own MSG_CONMC restart must copy SINTRAN's returned value to that address
        /// (the swapper's MON 377B depends on exactly this: FN and HSWPI come back through the mask)
        /// before landing on the `1 CLR` that follows the FULL instruction (past the argument).
        /// </summary>
        [Test]
        public void MonWithOneArg_IsServicedAndResumed_OnTheMicrowordCpu()
        {
            uint argAddr = ContextBlock + 0x20;   // any absolute memory operand address (the MON arg)

            byte[] monCall = AssembleCallg(MonNoArg, argAddr);   // seg-31 MON + 1 arg = 12 bytes
            Assert.That(monCall.Length, Is.EqualTo(12), "1-arg seg-31 CALLG must be 12 bytes");
            byte[] program = new byte[monCall.Length + 1 + 0x100];
            int q = 0;
            for (int i = 0; i < monCall.Length; i++) program[q++] = monCall[i];
            program[q++] = 0x84;                              // 1 CLR -> X1 := 0 (the resume proof)
            for (int i = 0; i < 0x100; i++) program[q++] = 0x03;  // NOOP fill

            ArrayMicroMemory mem = BuildImageWithProgram(program);
            mem.Write(argAddr, 4, 0x11111111u);               // the variable SINTRAN's answer must overwrite
            RunNativeMonCycle(mem, MonNoArg, expectedNumpa: 1, returnAddress: CodeBase + 12,
                funcv: 0x00005678u, writeBackAddress: argAddr, writeBackValue: 0x0000CAFEu);
        }

        /// <summary>
        /// The real-I/O payoff of the CALLG-args fix: an OUTBT (MON 2) with TWO arguments - a device
        /// and a character - is serviced, and the handler reads the CHARACTER back through the passed
        /// argument ADDRESS. Proves the microword CALLG delivers every argument's effective address to
        /// the MON sink (not just the count) AND that the program resumes past the whole multi-arg
        /// instruction (the following `1 CLR` runs). This is exactly how a real program prints output;
        /// before the CALLG-args fix the second argument was never decoded and the return address
        /// desynced. The sink answers inline (returns false = not handed to the ND-100), so the CPU
        /// continues without parking. [CALLG-args I/O delivery 2026-08-10]
        /// </summary>
        [Test]
        public void OutbtTwoArgs_DeliversTheCharacterThroughItsArgAddress_AndResumes()
        {
            const uint Mon2Outbt = Seg31 + 2;   // MON 2 = OUTBT (device, char)
            const uint DevAddr = 0x700;         // arg0 cell (device number) - free low memory
            const uint CharAddr = 0x704;        // arg1 cell (the character to print)
            const byte TheChar = 0x41;          // 'A'

            byte[] callg = AssembleCallg(Mon2Outbt, DevAddr, CharAddr);
            byte[] program = new byte[callg.Length + 1 + 0x100];
            int q = 0;
            for (int i = 0; i < callg.Length; i++) program[q++] = callg[i];
            program[q++] = 0x84;                             // 1 CLR -> X1 := 0 (resume proof)
            for (int i = 0; i < 0x100; i++) program[q++] = 0x03;

            ArrayMicroMemory mem = BuildImageWithProgram(program);
            mem.Write(DevAddr, 4, 1);            // device 1
            mem.Write(CharAddr, 1, TheChar);     // the character 'A'

            CpuND5000UC cpu = BuildCpu(mem);
            cpu.State.Mpc = 0x29B8;   // IdleAddress: the CPU microcode picks up the armed MSG_START
            CapturingMonSink sink = new CapturingMonSink(mem);
            cpu.MonitorCallSink = sink;

            // Start the program via the mailbox MSG_START (context-load sets P, X1=0xDEADBEEF), then
            // run: the OUTBT is answered inline by the sink (no park), and the `1 CLR` after it runs.
            // Break once the OUTBT has been serviced AND the CLR has cleared X1 (X1 is 0 before the
            // context loads too, so the sink-fired guard is what makes the exit meaningful).
            const int MaxTicks = 400_000;
            int ticks = 0;
            while (ticks < MaxTicks && !(sink.LastArgc > 0 && cpu.Regs.Wrf[0] == 0))
            {
                cpu.Tick();
                ticks++;
            }

            TestContext.Out.WriteLine(
                $"OUTBT: mon={sink.LastMon} argc={sink.LastArgc} char=0x{sink.CapturedChar:X2} "
                + $"X1=0x{cpu.Regs.Wrf[0]:X8} ticks={ticks}");

            Assert.That(sink.LastMon, Is.EqualTo((ushort)(Mon2Outbt & 0x07FFFFFF)), "the serviced MON is OUTBT (2)");
            Assert.That(sink.LastArgc, Is.EqualTo(2u), "OUTBT passes 2 arguments (device, char)");
            Assert.That(sink.CapturedChar, Is.EqualTo(TheChar),
                "the handler read the CHARACTER back through the 2nd argument's address - arg delivery works");
            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(0u),
                "the `1 CLR` after the 2-arg OUTBT ran: the CPU resumed past the whole multi-arg CALLG");
        }

        /// <summary>
        /// A minimal <see cref="IMonitorCallSink"/> that answers a MON INLINE (returns false, so the
        /// CPU does not park) and, for a 2+ argument call, reads the character at the SECOND argument
        /// address - proving the argument's effective address was delivered.
        /// </summary>
        private sealed class CapturingMonSink : IMonitorCallSink
        {
            private readonly ArrayMicroMemory _mem;
            public ushort LastMon;
            public uint LastArgc;
            public byte CapturedChar;
            public readonly System.Text.StringBuilder Output = new System.Text.StringBuilder();
            public bool Left;   // set when the program calls LEAVE (MON 0)

            public CapturingMonSink(ArrayMicroMemory mem) { _mem = mem; }

            public bool OnMonitorCall(ushort monNumber, uint argCount, uint[] argAddresses, uint returnAddress)
            {
                LastMon = monNumber;
                LastArgc = argCount;
                if (monNumber == 2 && argCount >= 2 && argAddresses != null && argAddresses.Length >= 2)
                {
                    // OUTBT: read the character through the delivered 2nd-argument address.
                    CapturedChar = (byte)_mem.Read(argAddresses[1], 1);
                    Output.Append((char)CapturedChar);
                }
                else if (monNumber == 0)
                {
                    Left = true;    // LEAVE - program ended
                }
                return false;   // answered inline - do NOT park the CPU
            }
        }

        /// <summary>
        /// A whole (hand-built) program runs to a clean end on the microword lane: it prints two
        /// characters via OUTBT (MON 2, each a 2-argument call) then calls LEAVE (MON 0). The sink
        /// accumulates the output and flags LEAVE. Getting "HI" out and reaching LEAVE proves the CPU
        /// executed a SEQUENCE of multi-argument MON calls, resuming correctly past each one - the full
        /// run-to-completion mechanism a real program uses, all riding on the CALLG-args fix. (A real
        /// compiled dom additionally needs its data segment + real SINTRAN MON answers - tracked in
        /// NLL-P2's run-to-completion follow-up.)
        /// </summary>
        [Test]
        public void MultiMonProgram_PrintsHI_ThenLeaves_RunsToCompletion()
        {
            const uint Mon2Outbt = Seg31 + 2;   // OUTBT
            const uint MonLeaveN = Seg31 + 0;   // LEAVE
            const uint DevAddr = 0x700;
            const uint CharHAddr = 0x704;       // 'H'
            const uint CharIAddr = 0x708;       // 'I'

            byte[] outH = AssembleCallg(Mon2Outbt, DevAddr, CharHAddr);
            byte[] outI = AssembleCallg(Mon2Outbt, DevAddr, CharIAddr);
            byte[] leave = AssembleCallg(MonLeaveN);
            byte[] program = new byte[outH.Length + outI.Length + leave.Length + 0x100];
            int q = 0;
            foreach (byte b in outH) program[q++] = b;
            foreach (byte b in outI) program[q++] = b;
            foreach (byte b in leave) program[q++] = b;
            for (int i = 0; i < 0x100; i++) program[q++] = 0x03;

            ArrayMicroMemory mem = BuildImageWithProgram(program);
            mem.Write(DevAddr, 4, 1);
            mem.Write(CharHAddr, 1, (byte)'H');
            mem.Write(CharIAddr, 1, (byte)'I');

            CpuND5000UC cpu = BuildCpu(mem);
            cpu.State.Mpc = 0x29B8;   // IdleAddress
            CapturingMonSink sink = new CapturingMonSink(mem);
            cpu.MonitorCallSink = sink;

            const int MaxTicks = 400_000;
            int ticks = 0;
            while (ticks < MaxTicks && !sink.Left)
            {
                cpu.Tick();
                ticks++;
            }

            TestContext.Out.WriteLine($"program output='{sink.Output}' left={sink.Left} ticks={ticks}");

            Assert.That(sink.Output.ToString(), Is.EqualTo("HI"),
                "the program emitted both characters via a sequence of 2-arg OUTBT calls");
            Assert.That(sink.Left, Is.True, "the program reached LEAVE (MON 0) - it ran to completion");
        }

        /// <summary>Builds the shared image: the MON/CLR/LEAVE program, mailbox, context block (X1 preset).</summary>
        private static ArrayMicroMemory BuildImage()
        {
            // --- program: CALLG MON (no args) ; 1 CLR (X1 := 0) ; NOOP field ---
            // (No trailing LEAVE: a second seg-31 MON would need a fresh mailbox activation, which
            // the direct-OnMonitorCallRestart resume in this slice does not re-arm. The `1 CLR`
            // running after the serviced MON is the resume proof; the NOOPs keep the CPU from
            // running off the end while the test observes X1.)
            byte[] monCall = AssembleCallg(MonNoArg);
            byte[] program = new byte[monCall.Length + 1 + 0x100];
            int q = 0;
            for (int i = 0; i < monCall.Length; i++) program[q++] = monCall[i];
            program[q++] = 0x84;                              // 1 CLR -> X1 := 0
            for (int i = 0; i < 0x100; i++) program[q++] = 0x03;  // NOOP fill
            return BuildImageWithProgram(program);
        }

        /// <summary>Builds an image with an arbitrary program at CodeBase, plus the mailbox + context block.</summary>
        private static ArrayMicroMemory BuildImageWithProgram(byte[] program)
        {
            ArrayMicroMemory mem = new ArrayMicroMemory((int)(CodeBase + 0x40000));

            uint p = CodeBase;
            for (int i = 0; i < program.Length; i++) mem.Write(p++, 1, program[i]);

            // --- mailbox: ext block, header, activation message (MICFU 23B) ---
            mem.Write(ExtBlock + 0x00, 4, Message);
            mem.Write(ExtBlock + 0x0A, 2, 0);
            mem.Write(HeaderBase + 0, 4, 0);
            mem.Write(HeaderBase + 6, 2, 0);
            mem.Write(HeaderBase + 8, 2, 0);
            mem.Write(HeaderBase + 10, 2, 8);
            mem.Write(Message + 0, 4, 0xFFFFFFFF);
            mem.Write(Message + (uint)(N5MessageOffsets.N5STA * 2), 2, 1);
            mem.Write(Message + (uint)(N5MessageOffsets.X5CPU * 2), 2, 0);   // CPU 0 -> context 0x900
            mem.Write(Message + (uint)(N5MessageOffsets.MICFU * 2), 2, MicfuStart);

            // --- context block: P = program entry; X1 preset at +0x10 (ORCON-4: X1 at base+0x10) ---
            mem.Write(ContextBlock + 0x00, 4, CodeBase);
            mem.Write(ContextBlock + 0x04, 4, 0);
            mem.Write(ContextBlock + 0x08, 4, 0);
            mem.Write(ContextBlock + 0x0C, 4, 0);
            mem.Write(ContextBlock + 0x10, 4, X1Preset);

            MmsUnit.SetDomainPia(mem, PcbTableBase, 0);
            return mem;
        }

        /// <summary>Boots a microword CPU on the image (without starting it).</summary>
        private static CpuND5000UC BuildCpu(ArrayMicroMemory mem)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            cpu.Memory = mem;
            _ = new StubAccpController(cpu.Regs.Access);
            cpu.Regs.Srf[0x40F] = ExtBlock;
            cpu.Regs.Srf[0x402] = RingBase;
            cpu.Regs.Srf[0x401] = 8;
            cpu.Regs.Srf[0x406] = 0;
            cpu.Regs.Srf[0x40E] = 0;
            cpu.Regs.Srf[0x40B] = 0xFFFFFFFF;   // SRF11 = no current process -> skip CNTXTSAVE
            return cpu;
        }

        /// <summary>
        /// Assemble a CALLG: opcode 0xB5, operand0 = target (0xCF CONSTANT + 4 big-endian bytes),
        /// operand1 = arg count (byte 0-63), operands 2..N = arg ADDRESSES (0xC4 ABSOLUTE + 4 bytes).
        /// Same encoding as the functional-lane TestMON2_OUTBT_HelloWorld helper.
        /// </summary>
        private static byte[] AssembleCallg(uint targetAddress, params uint[] argAddresses)
        {
            List<byte> b = new List<byte>();
            b.Add(0xB5);                                  // CALLG
            b.Add(0xCF);                                  // operand0: CONSTANT, WORD
            b.Add((byte)(targetAddress >> 24));
            b.Add((byte)(targetAddress >> 16));
            b.Add((byte)(targetAddress >> 8));
            b.Add((byte)targetAddress);
            b.Add((byte)argAddresses.Length);             // operand1: arg count
            for (int i = 0; i < argAddresses.Length; i++)
            {
                uint a = argAddresses[i];
                b.Add(0xC4);                              // ABSOLUTE, WORD (arg address)
                b.Add((byte)(a >> 24));
                b.Add((byte)(a >> 16));
                b.Add((byte)(a >> 8));
                b.Add((byte)a);
            }
            return b.ToArray();
        }
    }
}
