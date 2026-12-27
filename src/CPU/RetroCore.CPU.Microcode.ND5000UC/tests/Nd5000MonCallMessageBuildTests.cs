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
    /// MEASUREMENT fixture for the full ND-5000 MON-call round-trip on the microword CPU: a loaded
    /// macro program executes a segment-31 CALLG (a SINTRAN monitor call), the process STOPS, the
    /// 5MPM message is BUILT, and the process RESTARTS when the answer comes back. These tests read
    /// the ACTUAL message bytes offset-by-offset and the ACTUAL register state so the observed
    /// contract can be compared against the microcode pseudocode
    /// (E:\Dev\Ronny\ND5000UC\microcode\MAILBOX-MICROCODE-PSEUDOCODE.md sec 3.8-3.10).
    /// </summary>
    /// <remarks>
    /// <para><b>ARCHITECTURE FINDING measured here (read this first):</b></para>
    /// The real B30 microcode recognises a MON call as an instruction-fetch TRAP: the CALLG target
    /// lies in segment 31, its fetch raises IMM fault code 6, TRAP_IFC (@012743) routes code 6 to
    /// TRAP_MONC (@012740) -> CALL_MON (@003744), and CALL_MON builds the stop record then answers
    /// via CALL_END (@013613) / CALL_END9 (@013635).
    /// <para>
    /// CpuND5000UC does NOT execute that microcode path. The flat model uses IDENTITY address
    /// translation, so the seg-31 fetch never faults and TRAP_MONC never fires. Instead the C#
    /// engine INTERCEPTS at CallG1 (CsAddr.CallG1 = @003714, the CALLG control-transfer word):
    /// when the resolved target is segment 31 it calls IMonitorCallSink.OnMonitorCall(...) rather
    /// than jumping to the target. The message build (STOPR/NUMPA/MCNO + arg arrays + saved P +
    /// N5STA:=ANSWER + doorbell) is then performed IN C# by Nd500MicrocodeServicer
    /// .AnswerMonitorCallStop, driven by the Nd5000CpuProcessBridge sink. See CpuND5000UC.cs ~L850-887.
    /// </para>
    /// <para>
    /// So what these tests measure is: (1) the seam fires with the right MON number / argc / arg EAs,
    /// (2) the C# transport writes the message at EXACTLY the microcode-verified offsets, and (3) the
    /// stop/restart register contract (P:=L park; FUNCV->X1; KFLIP->K; write-back) matches the
    /// microcode. Where the transport reproduces the microcode it is asserted against the pseudocode's
    /// offset table; where it substitutes for the microcode it is called out in the assert message.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class Nd5000MonCallMessageBuildTests
    {
        // Mailbox geometry - same as Nd5000MonServiceLoopTests / MailboxStartTests.
        private const uint ExtBlock = 0x1000;
        private const uint HeaderBase = 0x2000;
        private const uint Message = 0x2800;
        private const uint RingBase = 0x3000;
        private const uint ContextBlock = 0x900;      // X5CPU=0 -> SRF17=1 -> 0x900
        private const uint PcbTableBase = 0x00;
        private const uint CodeBase = 0x6000;         // program entry (context-block P)

        private const ushort MicfuStart = 0x13;       // 23B 3START
        private const uint Seg31 = 0xF8000000;        // segment 31 (31 << 27) - SINTRAN MON calls
        private const uint X1Preset = 0xDEADBEEF;

        // A MON that is NOT one of CALL_END's special-cased numbers (600/515/117/120/144/201/270/
        // 271/333/335/500/501/502/504/511/512) so it takes the plain CALL_END9 answer path.
        private const uint MonNumber = 11;            // 13B octal - an ordinary no-shortcut MON

        // Two argument cells with recognisable values, to prove the (address,value) arrays.
        private const uint Arg0Addr = 0x700;
        private const uint Arg1Addr = 0x740;
        private const uint Arg0Val = 0x11112222;
        private const uint Arg1Val = 0x33334444;

        /// <summary>
        /// FULL round-trip measurement: a 2-argument MON call stops the process; the 5MPM message is
        /// read offset-by-offset and checked against the microcode-verified layout; then a restart
        /// delivers FUNCV->X1 and KFLIP->K and the program resumes past the whole CALLG.
        /// </summary>
        [Test]
        public void MonCall_BuildsMessage_StopsAndRestarts_MeasuredOffsetByOffset()
        {
            // --- program: CALLG seg-31 MON(2 args) ; 1 CLR (X1:=0) ; NOOP field ---
            byte[] callg = AssembleCallg(Seg31 + MonNumber, Arg0Addr, Arg1Addr);
            Assert.That(callg.Length, Is.EqualTo(17),
                "2-arg CALLG = opcode+target(6)+argcount(1)+2*arg(5) = 17 bytes");
            uint returnAddr = CodeBase + (uint)callg.Length;   // resume point = past the whole CALLG

            byte[] program = new byte[callg.Length + 1 + 0x100];
            int q = 0;
            for (int i = 0; i < callg.Length; i++) program[q++] = callg[i];
            program[q++] = 0x84;                              // 1 CLR -> X1 := 0 (resume proof)
            for (int i = 0; i < 0x100; i++) program[q++] = 0x03;   // NOOP fill

            ArrayMicroMemory mem = BuildImage(program);
            mem.Write(Arg0Addr, 4, Arg0Val);
            mem.Write(Arg1Addr, 4, Arg1Val);

            CpuND5000UC cpu = BuildCpu(mem);
            MailboxOracleRunner.OracleServicerHost host = new MailboxOracleRunner.OracleServicerHost(mem);
            Nd500MicrocodeServicer servicer = new Nd500MicrocodeServicer(host, Nd500Generation.ND5000);
            Nd5000CpuProcessBridge bridge = new Nd5000CpuProcessBridge(cpu, mem, servicer);

            // Post the 23B start: the walk leaves it for the microcode's IDLE poll, which claims it and
            // sets its own srf[ADR_MESS] - the message every later stop is answered on.
            servicer.ProcessChain(((IServicerHost)host).ResolveMailboxLink(Message));
            Assert.That(servicer.ActivationsLeftToMicrocode, Is.EqualTo(1), "the 3START is the IDLE poll's to claim");
            cpu.State.Mpc = (ushort)Nd5000CpuProcessBridge.IdleAddress;

            const int MaxTicks = 400_000;
            int ticks = 0;

            // 1. Run until the MICROCODE has answered the MON stop (CallG1 seg-31 seam writes the record,
            //    LOCK_QUE -> CALL_END9 -> MSG_END0 writes N5STA := 3). The CPU never parks.
            bool answered = NativeMonCycle.TickUntilStopAnswered(cpu, mem, Message, ref ticks, MaxTicks);
            Assert.That(answered, Is.True,
                $"the program must reach its MON call and the microcode must answer it (ticks={ticks}, Mpc=0o{Convert.ToString(cpu.State.Mpc, 8)})");
            Assert.That(NativeMonCycle.TickUntilIdle(cpu, ref ticks, MaxTicks), Is.True, "and return to IDLE");

            // ---- (3) STOP: the process's state as CNTXTSAVE left it ----
            // The seam sets Regs.L := Regs.P (the return address, operands already consumed) and the
            // microcode's tail saves the registers into the context block: P = L (CALL_MON9 @004012).
            uint savedCtxP = mem.Read(ContextBlock, 4);
            TestContext.Out.WriteLine(
                $"STOP: ctx.P=0x{savedCtxP:X8} P=0x{cpu.Regs.P:X8} L=0x{cpu.Regs.L:X8} X1=0x{cpu.Regs.Wrf[0]:X8} K={cpu.Regs.K} ticks={ticks}");
            Assert.That(savedCtxP, Is.EqualTo(returnAddr),
                "CNTXTSAVE saved P = the resume point past the whole CALLG (return address)");
            Assert.That(cpu.Regs.L, Is.EqualTo(returnAddr),
                "L holds the return address (seam did L:=P; microcode CALL_MON9 does P:=L @004012)");
            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(X1Preset),
                "X1 is still the preset at the stop - the `1 CLR` has NOT run yet (process is frozen)");

            // ---- (2) MESSAGE BUILD: read every offset the microcode writes, in order ----
            ushort n5sta = ReadHw(mem, Message, N5MessageOffsets.N5STA);
            ushort stopr = ReadHw(mem, Message, N5MessageOffsets.STOPR);
            ushort numpa = ReadHw(mem, Message, N5MessageOffsets.NUMPA);
            ushort mcno = ReadHw(mem, Message, N5MessageOffsets.MCNO);
            uint savedP = ((uint)ReadHw(mem, Message, N5MessageOffsets.N500A) << 16)
                          | ReadHw(mem, Message, N5MessageOffsets.N500A_LO);
            uint addr0 = ReadWordAt(mem, Message + 0x40 + 0);   // HW 0o40 = 5PPA1
            uint addr1 = ReadWordAt(mem, Message + 0x40 + 4);   // HW 0o42 = 5PPA2
            uint val0 = ReadWordAt(mem, Message + 0x80 + 0);    // HW 0o100 = 5AP1/5DP1
            uint val1 = ReadWordAt(mem, Message + 0x80 + 4);    // HW 0o102 = 5AP2/5DP2

            TestContext.Out.WriteLine(
                $"MSG @0x{Message:X4}: N5STA={n5sta} STOPR={stopr} NUMPA={numpa} MCNO=0o{Convert.ToString(mcno, 8)} "
                + $"savedP=0x{savedP:X8}");
            TestContext.Out.WriteLine(
                $"     addr[0]@HW40=0x{addr0:X8} addr[1]@HW42=0x{addr1:X8} val[0]@HW100=0x{val0:X8} val[1]@HW102=0x{val1:X8}");

            Assert.Multiple(() =>
            {
                // N5STA@2: the answer path wrote ANSWER(3) (CALL_END9 @013635 -> MSG_END0 N5STA:=3).
                Assert.That(n5sta, Is.EqualTo((ushort)3),
                    "N5STA@2 = ANSWER(3) after the stop is answered in place [microcode CALL_END9 @013635]");
                // STOPR@0o11 := MOCALL(1)  [microcode CALL_MON9 @004007]
                Assert.That(stopr, Is.EqualTo((ushort)1), "STOPR@0o11 = MOCALL(1) [CALL_MON9 @004007]");
                // NUMPA@0o12 := argc  [microcode CALL_MON9 @004010]
                Assert.That(numpa, Is.EqualTo((ushort)2), "NUMPA@0o12 = argc(2) [CALL_MON9 @004010]");
                // MCNO@0o13 := call number  [microcode CALL_MON9 @004011]
                Assert.That(mcno, Is.EqualTo((ushort)MonNumber), "MCNO@0o13 = MON number [CALL_MON9 @004011]");
                // saved P at N500A HW 7-8  [microcode CALL_MON9 @004006]
                Assert.That(savedP, Is.EqualTo(returnAddr),
                    "saved P written to N500A@7-8 (the transport writes the resume P here) [CALL_MON9 @004006]");
                // arg ADDRESS array @0o40+2k, VALUE array @0o100+2k  [microcode CALL_MON 003777/004000]
                Assert.That(addr0, Is.EqualTo(Arg0Addr), "arg[0] ADDRESS @HW 0o40 [CALL_MON 003777]");
                Assert.That(addr1, Is.EqualTo(Arg1Addr), "arg[1] ADDRESS @HW 0o42 [CALL_MON 003777]");
                Assert.That(val0, Is.EqualTo(Arg0Val), "arg[0] VALUE @HW 0o100 [CALL_MON 004000]");
                Assert.That(val1, Is.EqualTo(Arg1Val), "arg[1] VALUE @HW 0o102 [CALL_MON 004000]");
            });

            // ---- (4)/(5) RESTART: SINTRAN's 3MONCO, run by the microcode's own MSG_CONMC ----
            // EMONICO shape (reference §5.1): KFLIP := 1, FUNCV := the result, NUMPA := mask bit 0
            // (parameter 1 written back), 5AP1/5DP1 := the returned value, MICFU := 24B, ring X5ACT.
            const uint FuncvResult = 0x0000002A;   // the MON result SINTRAN returns in X1
            NativeMonCycle.PostMonitorCallRestart(mem, Message, ExtBlock, FuncvResult, kFlag: true,
                mask: 0x1, values: new uint[] { 0xCAFEF00D });

            // Keep ticking: IDLE claims the 3MONCO, MSG_CONMC delivers FUNCV -> X1 (seen on the way),
            // KFLIP -> K, copies the masked value to arg 0's address, and EXECUTEs at P = L, so the
            // `1 CLR` after the FULL CALLG runs and re-zeroes X1.
            bool sawFuncv = false;
            while (ticks < MaxTicks && cpu.Regs.Wrf[0] != 0)
            {
                cpu.Tick();
                ticks++;
                if (cpu.Regs.Wrf[0] == FuncvResult) sawFuncv = true;
                Assert.That(cpu.State.Stopped, Is.EqualTo(0), "no park on the restart either");
            }
            TestContext.Out.WriteLine($"RESUME: X1=0x{cpu.Regs.Wrf[0]:X8} P=0x{cpu.Regs.P:X8} K={cpu.Regs.K} "
                + $"arg0=0x{mem.Read(Arg0Addr, 4):X8} sawFuncv={sawFuncv} ticks={ticks}");
            Assert.Multiple(() =>
            {
                Assert.That(sawFuncv, Is.True,
                    "FUNCV delivered into X1 [microcode MSG_CONMC_0 @015721 D,X1]");
                Assert.That(cpu.Regs.K, Is.EqualTo(1),
                    "KFLIP delivered into the K flag [microcode MSG_CONMC_2 @015727/015731]");
                Assert.That(mem.Read(Arg0Addr, 4), Is.EqualTo(0xCAFEF00Du),
                    "write-back landed at the param address [microcode MSG_CONMC_33..5 @015734-015751]");
                Assert.That(mem.Read(Arg1Addr, 4), Is.EqualTo(Arg1Val),
                    "parameter 2 was NOT in the mask, so its variable is untouched");
                Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(0u),
                    "the `1 CLR` after the MON ran on resume: the process resumed past the whole CALLG");
            });
        }

        /// <summary>
        /// A NO-ARGUMENT MON call: NUMPA must be 0 and no arg slots are written. Pins the argc=0
        /// arm of the header build (STOPR/MCNO still written, saved P still written).
        /// </summary>
        [Test]
        public void MonCall_NoArgs_NumpaZero_HeaderStillBuilt()
        {
            byte[] callg = AssembleCallg(Seg31 + MonNumber);   // no args
            uint returnAddr = CodeBase + (uint)callg.Length;
            byte[] program = new byte[callg.Length + 1 + 0x100];
            int q = 0;
            for (int i = 0; i < callg.Length; i++) program[q++] = callg[i];
            program[q++] = 0x84;
            for (int i = 0; i < 0x100; i++) program[q++] = 0x03;

            ArrayMicroMemory mem = BuildImage(program);
            CpuND5000UC cpu = BuildCpu(mem);
            MailboxOracleRunner.OracleServicerHost host = new MailboxOracleRunner.OracleServicerHost(mem);
            Nd500MicrocodeServicer servicer = new Nd500MicrocodeServicer(host, Nd500Generation.ND5000);
            _ = new Nd5000CpuProcessBridge(cpu, mem, servicer);
            servicer.ProcessChain(((IServicerHost)host).ResolveMailboxLink(Message));
            cpu.State.Mpc = (ushort)Nd5000CpuProcessBridge.IdleAddress;   // the 3START is the IDLE poll's

            const int MaxTicks = 400_000;
            int ticks = 0;
            Assert.That(NativeMonCycle.TickUntilStopAnswered(cpu, mem, Message, ref ticks, MaxTicks), Is.True,
                "no-arg MON must stop and be answered by the microcode");

            Assert.Multiple(() =>
            {
                Assert.That(ReadHw(mem, Message, N5MessageOffsets.STOPR), Is.EqualTo((ushort)1), "STOPR=MOCALL(1)");
                Assert.That(ReadHw(mem, Message, N5MessageOffsets.NUMPA), Is.EqualTo((ushort)0), "NUMPA=0 (no args)");
                Assert.That(ReadHw(mem, Message, N5MessageOffsets.MCNO), Is.EqualTo((ushort)MonNumber), "MCNO set");
                uint savedP = ((uint)ReadHw(mem, Message, N5MessageOffsets.N500A) << 16)
                              | ReadHw(mem, Message, N5MessageOffsets.N500A_LO);
                Assert.That(savedP, Is.EqualTo(returnAddr), "saved P at N500A@7-8");
            });
        }

        // --- helpers (self-contained; this fixture measures the transport, not production code) ---

        /// <summary>Reads a 16-bit halfword message field at the given WORD offset.</summary>
        private static ushort ReadHw(ArrayMicroMemory mem, uint msgBase, int wordOffset)
            => (ushort)mem.Read(msgBase + (uint)(wordOffset * 2), 2);

        /// <summary>Reads a 32-bit big-endian word assembled from two consecutive halfwords.</summary>
        private static uint ReadWordAt(ArrayMicroMemory mem, uint byteAddr)
            => ((uint)(ushort)mem.Read(byteAddr, 2) << 16) | (ushort)mem.Read(byteAddr + 2, 2);

        /// <summary>Builds the shared image: program at CodeBase, mailbox, context block (X1 preset).</summary>
        private static ArrayMicroMemory BuildImage(byte[] program)
        {
            ArrayMicroMemory mem = new ArrayMicroMemory((int)(CodeBase + 0x40000));

            uint p = CodeBase;
            for (int i = 0; i < program.Length; i++) mem.Write(p++, 1, program[i]);

            mem.Write(ExtBlock + 0x00, 4, Message);
            mem.Write(ExtBlock + 0x0A, 2, 0);
            mem.Write(HeaderBase + 0, 4, 0);
            mem.Write(HeaderBase + 6, 2, 0);
            mem.Write(HeaderBase + 8, 2, 0);
            mem.Write(HeaderBase + 10, 2, 8);
            mem.Write(Message + 0, 4, 0xFFFFFFFF);   // LINK = -1
            mem.Write(Message + (uint)(N5MessageOffsets.N5STA * 2), 2, 1);   // MSGN500
            mem.Write(Message + (uint)(N5MessageOffsets.X5CPU * 2), 2, 0);   // CPU 0 -> context 0x900
            mem.Write(Message + (uint)(N5MessageOffsets.MICFU * 2), 2, MicfuStart);

            mem.Write(ContextBlock + 0x00, 4, CodeBase);   // P = program entry
            mem.Write(ContextBlock + 0x04, 4, 0);
            mem.Write(ContextBlock + 0x08, 4, 0);
            mem.Write(ContextBlock + 0x0C, 4, 0);
            mem.Write(ContextBlock + 0x10, 4, X1Preset);   // X1 preset (ORCON-4: X1 at base+0x10)

            MmsUnit.SetDomainPia(mem, PcbTableBase, 0);
            return mem;
        }

        /// <summary>Boots a microword CPU on the image (servicer SRFs set; not started).</summary>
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
        /// operand1 = arg count byte, operands 2..N = arg ADDRESSES (0xC4 ABSOLUTE + 4 bytes).
        /// Same encoding as Nd5000MonServiceLoopTests.AssembleCallg.
        /// </summary>
        private static byte[] AssembleCallg(uint targetAddress, params uint[] argAddresses)
        {
            List<byte> b = new List<byte>();
            b.Add(0xB5);
            b.Add(0xCF);
            b.Add((byte)(targetAddress >> 24));
            b.Add((byte)(targetAddress >> 16));
            b.Add((byte)(targetAddress >> 8));
            b.Add((byte)targetAddress);
            b.Add((byte)argAddresses.Length);
            for (int i = 0; i < argAddresses.Length; i++)
            {
                uint a = argAddresses[i];
                b.Add(0xC4);
                b.Add((byte)(a >> 24));
                b.Add((byte)(a >> 16));
                b.Add((byte)(a >> 8));
                b.Add((byte)a);
            }
            return b.ToArray();
        }
    }
}
