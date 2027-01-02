//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// MILESTONE 9: the MONITOR-CALL stop path and the 3MONCO resume, end to
    /// end through the REAL CONT-STORE-10611 microcode.
    /// </summary>
    /// <remarks>
    /// <para><b>The carved MON route</b>: a MON call is a CALL whose target
    /// address lies in an INDIRECT segment (SINTRAN's segment 37B; the target's
    /// low bits ARE the MON number). The CALL's redirect (002344B/002345B
    /// PRF,START) faults the instruction channel on the unmapped segment; the
    /// sorter's I-triage dispatches the real I-walker (012207B+), which reads
    /// the PROGRAM capability at DIT + 2*seg (012245B-012250B) and finds BIT 15
    /// set - the indirect arm 012253B <c>F,JMP 2354</c>. 002354B-002360B verify
    /// a CALL is pending (AM#37, ISE arm 2353B), test capability bit 14 and
    /// route to the MOCALL writer via 010470B-010475B (a message-kind screen)
    /// into <b>010501B-010543B</b>:</para>
    /// <para>010502B/010503B: argc &gt; 16 -&gt; ISE; DP := AM#36 (the CALL's
    /// argument-count operand address) + PRF,CLEAR; 010504B PRF,START = the
    /// ARGUMENT RE-PARSE; 010505B-010511B preamble (PSTAT privilege arm, the
    /// 504B/511B special-MON screens); the FADC loop 010514B-010526B reads each
    /// argument's EA back through A,XD,DLADDR and its VALUE through a MEM,RD1
    /// at EA1, writing them to the message's TWO STRIDED ARRAYS (MAR walks
    /// 40B+2k for addresses, 100B+2k for values - the cursor arithmetic
    /// -36B/+40B nets +2 halfwords per argument); 010527B AD,PC (P := after the
    /// last argument = the return address); then the record: saved P at HW
    /// 7B-10B (010531B/010532B), <b>STOPR := 1</b> at HW 11B (010533B), argc at
    /// 12B (010534B), MCNO = the CALL target's low halfword at 13B (010535B);
    /// AM#37 := -1 (010542B) and the SHARED answer block 011405B (N5STA := 3,
    /// finished, queue walk). EXECUTED offsets match the functional servicer's
    /// AnswerMonitorCallStopLocked layout exactly.</para>
    /// <para><b>The 24B resume</b> (MICFU 24B -&gt; 007662B -&gt; 010212B):
    /// reads HW 11B-12B as KFLIP|MASK (010216B), KFLIP -&gt; K = S1 bit 8
    /// (010217B/010220B), FUNCV (HW 13B-14B) -&gt; X#0 = macro X1 (010222B),
    /// then the MASK write-back loop 010272B-010306B (bit k -&gt; mem32[addr at
    /// 40B+2k] := value at 100B+2k, the -36B/+40B cursor sub 010302B-010306B),
    /// rewrites the message's MICFU cell to 23B (010276B) and falls into the
    /// start-path re-entry 011370B - the program RESUMES at the parked P (the
    /// return address; registers stayed live, no context reload).</para>
    /// </remarks>
    [TestFixture]
    public class MonCallStopMilestoneTests
    {
        private const int IdleLow = 0x120C;         // 011014B
        private const int IdleHigh = 0x1211;        // 011021B
        private const uint MsgBase = 0x40;
        private const ushort X5Cpu = 2;
        private const uint CtxBase = (uint)(X5Cpu + 1) * 0x100;

        // ── instruction-side paging tables (the milestone-6b harness) ──
        private const uint Ps = 1;
        private const uint DitPage = 2;
        private const uint ProgPsn = 3;
        private const uint IndexPage = 1;
        private const uint ProgLaPage = 3;
        private const uint ProgPhysPage = 7;
        private const uint ProgramLa = ProgLaPage * 2048;           // logical 0x1800
        private const uint ProgramPhys = ProgPhysPage * 2048;       // physical 0x3800

        // The MON call: segment 37B (bits 31-27) + the MON number in the low
        // bits - "OUTBYTE : EQU 37B9 + 2B results in MON 2 with offset 2"
        // (functional CpuND500.IndirectSegments): the seg-31 byte offset IS
        // the MON number, so MCNO = the target's low halfword.
        private const ushort MonNumber = 0x41;      // MON 101B
        private const uint MonTarget = 0xF8000000u | MonNumber;

        // Argument cells (data side physical in this harness).
        private const uint Arg0Addr = 0x2020;
        private const uint Arg1Addr = 0x2028;
        private const uint Arg0Value = 0x11223344;
        private const uint Arg1Value = 0x55667788;

        // Where the ND-100 wants the buffer of a monitor call that carries one.
        private const ushort BufferWord = 0x300;

        /// <summary>
        /// The macro program: <c>CALL MonTarget, 2, [0x2020], [0x2028]</c>,
        /// then <c>W2 := 5</c> (executes only after a resume), then the 41B
        /// terminator. Returns the CALL's byte length (= return-address
        /// offset).
        /// </summary>
        private static byte[] MonProgram(out int callLen)
        {
            byte[] p =
            {
                0xC3,                                       // CALL (303B)
                (byte)(MonTarget >> 24), (byte)((MonTarget >> 16) & 0xFF), (byte)((MonTarget >> 8) & 0xFF), (byte)(MonTarget & 0xFF),
                0x02,                                       // argument count = 2 (short constant)
                0xC4, 0x00, 0x00, 0x20, 0x20,               // arg1: absolute 0x2020
                0xC4, 0x00, 0x00, 0x20, 0x28,               // arg2: absolute 0x2028
                0x0D, 0x05,                                 // W2 := 5 (after the resume)
                0x00,                                       // terminator -> 41B stop
            };
            callLen = 16;
            return p;
        }

        /// <summary>
        /// Boots to IDLE, stages the paged program + the indirect seg-37B
        /// capability + the argument cells + the 3START message, activates.
        /// </summary>
        private static CpuND500UC ActivatedMonStart(out Nd3022Model nd3022, out ArrayMicroMemory mem, out int callLen)
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            nd3022 = new Nd3022Model();
            cpu.IoSink = nd3022;

            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True, "init path must reach IDLE first");
            cpu.Run(10);

            mem = new ArrayMicroMemory(16 * 1024);
            cpu.Memory = mem;

            // Classic tables: PST at 0, DIT page 2; program seg 0 -> PSN 3 ->
            // single-index page 1 mapping logical page 3 -> physical page 7.
            mem.Write(Ps * 2, 2, DitPage);
            mem.Write(ProgPsn * 2, 2, 0x4000u | IndexPage);
            mem.Write(DitPage * 2048 + 0, 2, ProgPsn);                  // program cap seg 0 (direct)
            mem.Write(IndexPage * 2048 + ProgLaPage * 2, 2, ProgPhysPage);
            // The INDIRECT program capability for segment 37B: bit 15 =
            // indirect (the walker's 012252B/012253B test routes to 002354B),
            // bit 14 = the 002357B/002360B monitor-call route select.
            mem.Write(DitPage * 2048 + 31 * 2, 2, 0xC000u);

            // Context: P = the logical program address; IPROCC.PON packs into
            // AL#17 bits 31-24; data side physical (DPROCC image 0).
            mem.Write(CtxBase + 0, 4, ProgramLa);
            mem.Write(CtxBase + 16, 4, 0x11111111);                     // slot 5: X#0 = W1
            mem.Write(CtxBase + 4 * 18, 4, (MmsChannel.ProccPon << 24) | Ps);
            mem.Write(CtxBase + 4 * 23, 4, 0);                          // AM#15 main domain
            mem.Write(CtxBase + 4 * 24, 4, 0);                          // AM#14 alternative domain

            byte[] program = MonProgram(out callLen);
            for (uint i = 0; i < program.Length; i++)
            {
                mem.Bytes[ProgramPhys + i] = program[i];
            }
            mem.Write(Arg0Addr, 4, Arg0Value);
            mem.Write(Arg1Addr, 4, Arg1Value);

            ushort[] m = nd3022.Nd100Memory;
            m[MsgBase + 0] = 0xFFFF;                // link = -1 (end of chain)
            m[MsgBase + 1] = 0xFFFF;
            m[MsgBase + 2] = 1;                     // N5STA = 1
            m[MsgBase + 4] = X5Cpu;
            m[MsgBase + 6] = 0x13;                  // MICFU = 23B 3START
            for (uint i = 7; i < 72; i++)
            {
                m[MsgBase + i] = 0;                 // record area clean (incl. both arrays)
            }

            nd3022.Activate(MsgBase);
            cpu.Regs.S2 = 1u << 5;
            return cpu;
        }

        private static void RunToIdle(CpuND500UC cpu)
        {
            const int ActivateEntry = 0xF78;        // 007570B
            bool reached = false;
            for (int i = 0; i < 20 && !reached; i++)
            {
                cpu.Tick();
                reached = cpu.State.Mpc == ActivateEntry;
            }
            Assert.That(reached, Is.True, "activate never dispatched");
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 20000), Is.True,
                $"must run back to IDLE; parked at CS {Convert.ToString(cpu.State.Mpc, 8)}B");
        }

        /// <summary>
        /// Stages a 3MONCO (24B) restart on the SAME message and re-activates:
        /// HW 11B := KFLIP, 12B := write-back mask, 13B-14B := FUNCV; the
        /// address array (40B+2k) survives from the stop record; the caller
        /// may overwrite value slots first.
        /// </summary>
        private static void StageMonco(CpuND500UC cpu, Nd3022Model nd3022, ushort kflip, ushort mask, uint funcv)
        {
            ushort[] m = nd3022.Nd100Memory;
            m[MsgBase + 2] = 1;                     // N5STA = 1 again
            m[MsgBase + 6] = 0x14;                  // MICFU = 24B 3MONCO
            m[MsgBase + 9] = kflip;                 // HW 11B reinterpreted: KFLIP
            m[MsgBase + 10] = mask;                 // HW 12B: write-back mask
            m[MsgBase + 11] = (ushort)(funcv >> 16);        // HW 13B-14B: FUNCV
            m[MsgBase + 12] = (ushort)(funcv & 0xFFFF);
            nd3022.Activate(MsgBase);
            cpu.Regs.S2 = 1u << 5;
        }

        /// <summary>
        /// THE STOP: CALL into the indirect seg-37B target -&gt; the REAL MOCALL
        /// writer answers STOPR = 1 with argc, MCNO and the two strided
        /// argument arrays - every offset asserted as EXECUTED and against the
        /// functional servicer's layout (Nd500MicrocodeServicer
        /// .AnswerMonitorCallStopLocked: STOPR@11B, NUMPA@12B, MCNO@13B, saved
        /// P@7B-10B, addresses@40B+2k, values@100B+2k). ZERO divergence found.
        /// </summary>
        [Test]
        public void MonCall_Stops_WithStopR1Record()
        {
            CpuND500UC cpu = ActivatedMonStart(out Nd3022Model nd3022, out _, out int callLen);
            RunToIdle(cpu);

            ushort[] m = nd3022.Nd100Memory;
            uint returnAddr = ProgramLa + (uint)callLen;

            // Route diagnostics (kept: names the carved MON words when red).
            TestContext.Out.WriteLine(
                $"TRAPN={m[MsgBase + 14]:X} STOPR={m[MsgBase + 9]} " +
                $"walkIndir(12253)={cpu.ExecCount[0x14AB]} 2354={cpu.ExecCount[0x4EC]} 2356={cpu.ExecCount[0x4EE]} " +
                $"2360={cpu.ExecCount[0x4F0]} 2361={cpu.ExecCount[0x4F1]} 10470={cpu.ExecCount[0x1138]} " +
                $"10475={cpu.ExecCount[0x113D]} 10501={cpu.ExecCount[0x1141]} 10514={cpu.ExecCount[0x114C]} " +
                $"zerocap(12415)={cpu.ExecCount[0x150D]} 12454={cpu.ExecCount[0x152C]} trapwr(11271)={cpu.ExecCount[0x12B9]}");
            TestContext.Out.WriteLine(
                $"savedP={((uint)m[MsgBase + 7] << 16) | m[MsgBase + 8]:X} P={cpu.Regs.P:X} " +
                $"addr0={((uint)m[MsgBase + 32] << 16) | m[MsgBase + 33]:X} addr1={((uint)m[MsgBase + 34] << 16) | m[MsgBase + 35]:X} " +
                $"val0={((uint)m[MsgBase + 64] << 16) | m[MsgBase + 65]:X} val1={((uint)m[MsgBase + 66] << 16) | m[MsgBase + 67]:X} " +
                $"hw5={m[MsgBase + 5]:X} hw6={m[MsgBase + 6]:X}");
            TestContext.Out.WriteLine($"DP={cpu.Regs.Dp:X}");

            Assert.That(m[MsgBase + 2], Is.EqualTo((ushort)3), "N5STA = 3 (ANSWER) at the stop");
            Assert.That(m[MsgBase + 9], Is.EqualTo((ushort)1), "STOPR (HW 11B) = 1 - MOCALL");
            Assert.That(m[MsgBase + 10], Is.EqualTo((ushort)2), "argc (HW 12B)");
            Assert.That(m[MsgBase + 11], Is.EqualTo(MonNumber), "MCNO (HW 13B) = the target's low halfword");
            Assert.That(((uint)m[MsgBase + 7] << 16) | m[MsgBase + 8], Is.EqualTo(returnAddr),
                "saved P (HW 7B-10B) = the return address (after the CALL's last argument)");

            // The two STRIDED arrays (servicer layout: addresses @ 40B+2k,
            // values @ 100B+2k - hi halfword first).
            Assert.That(((uint)m[MsgBase + 32] << 16) | m[MsgBase + 33], Is.EqualTo(Arg0Addr), "arg0 ADDRESS @ HW 40B");
            Assert.That(((uint)m[MsgBase + 34] << 16) | m[MsgBase + 35], Is.EqualTo(Arg1Addr), "arg1 ADDRESS @ HW 42B");
            Assert.That(((uint)m[MsgBase + 64] << 16) | m[MsgBase + 65], Is.EqualTo(Arg0Value), "arg0 VALUE @ HW 100B");
            Assert.That(((uint)m[MsgBase + 66] << 16) | m[MsgBase + 67], Is.EqualTo(Arg1Value), "arg1 VALUE @ HW 102B");

            // The engine parked cleanly: P = the return address (the resume
            // point - "the microcode did P := L before parking"), the CALL
            // interlock released, S2 clean, message finished.
            Assert.That(cpu.Regs.P, Is.EqualTo(returnAddr), "P parked at the return address");
            Assert.That(cpu.Regs.Am[31], Is.EqualTo(0xFFFFFFFFu), "AM#37 (CALL interlock) released");
            Assert.That(cpu.Regs.S2, Is.Zero, "S2 clean at IDLE");
            Assert.That(nd3022.Status & Nd3022Model.StatusFinished, Is.Not.Zero, "finished up at exit");
            Assert.That(cpu.Regs.X[1], Is.Zero, "W2 untouched - the program did NOT continue past the MON");

            // The carved writer really executed (not some other stop path).
            Assert.That(cpu.ExecCount[0x1141], Is.GreaterThan(0), "010501B: MOCALL writer head");
            Assert.That(cpu.ExecCount[0x115B], Is.EqualTo(1), "010533B: the STOPR := 1 write");
            Assert.That(cpu.ExecCount[0x114C], Is.GreaterThan(0), "010514B: the argument FADC loop ran");
        }

        /// <summary>
        /// THE RESUME: a 3MONCO (24B) on the answered message - the write-back
        /// MASK (bit 0 set) writes value slot 0 back through address slot 0,
        /// FUNCV lands in X1 (X#0), KFLIP sets K (S1 bit 8), and the program
        /// CONTINUES at the parked P: <c>W2 := 5</c> executes and the 41B
        /// terminator answers a normal trap stop. Resume contract as EXECUTED =
        /// the functional bridge's OnMonitorCallRestart (write-back per mask,
        /// FUNCV -&gt; X1, KFLIP -&gt; K, P untouched).
        /// </summary>
        [Test]
        public void MonCall_Resume24B_WritesBack_FuncvToX1_KflipToK_AndContinues()
        {
            CpuND500UC cpu = ActivatedMonStart(out Nd3022Model nd3022, out ArrayMicroMemory mem, out int callLen);
            RunToIdle(cpu);
            Assert.That(nd3022.Nd100Memory[MsgBase + 9], Is.EqualTo((ushort)1), "precondition: MOCALL stop answered");

            // Overwrite VALUE slot 0 (the answer SINTRAN would deposit) and
            // restart with mask = bit 0 only, FUNCV = 0xBEEF, KFLIP = 1.
            nd3022.Nd100Memory[MsgBase + 64] = 0x0BAD;
            nd3022.Nd100Memory[MsgBase + 65] = 0xC0DE;
            StageMonco(cpu, nd3022, kflip: 1, mask: 0x0001, funcv: 0xBEEF);
            RunToIdle(cpu);

            // ── the resume contract, as EXECUTED ──
            Assert.That(mem.Read(Arg0Addr, 4), Is.EqualTo(0x0BADC0DEu),
                "masked write-back: mem32[address slot 0] := value slot 0");
            Assert.That(mem.Read(Arg1Addr, 4), Is.EqualTo(Arg1Value),
                "mask bit 1 clear: arg1 cell untouched");
            Assert.That(cpu.Regs.X[0], Is.EqualTo(0xBEEFu), "FUNCV -> X1 (X#0, 010222B D,X#0)");
            Assert.That(cpu.Regs.S1 & Registers.S1K, Is.Not.Zero, "KFLIP = 1 -> K set (010217B/010220B)");

            // ── the program CONTINUED at the parked P ──
            Assert.That(cpu.Regs.X[1], Is.EqualTo(5u), "W2 := 5 executed after the resume");
            ushort[] m = nd3022.Nd100Memory;
            Assert.That(m[MsgBase + 2], Is.EqualTo((ushort)3), "the terminator's stop answered");
            Assert.That(m[MsgBase + 9], Is.EqualTo((ushort)2), "STOPR = 2 (trap stop) after the resume");
            Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x21), "TRAPN = 41B (the terminator)");
            Assert.That(((uint)m[MsgBase + 12] << 16) | m[MsgBase + 13],
                Is.EqualTo(ProgramLa + (uint)callLen + 2), "stop P = the terminator (after W2 := 5)");
            Assert.That(m[MsgBase + 6], Is.EqualTo((ushort)0x13),
                "the 24B path rewrote the message's MICFU cell to 23B (010276B)");
            Assert.That(cpu.Regs.S2, Is.Zero, "S2 clean at IDLE");
        }

        /// <summary>
        /// THE MASK LOOP with more than one bit. 010272B tests bit 0 of AM#21
        /// with the ALU (AND BM#0, COND,MZRO) and in the SAME word shifts the
        /// mask right through the EX unit (EX,SHL SARG=-1, XRES -> AM#21);
        /// 010274B steps the slot pointer by 40B and loops while the mask is
        /// non-zero. Two real programs showed only the LAST out-parameter
        /// landing: cpu-stat's GSWSP (mask over params 1 and 2, only param 2
        /// written) and AUTOMAKE (a length cell never written, so a later
        /// byte store used length 0 and clobbered a list pointer). Both lanes
        /// get the same message; the functional bridge writes every masked
        /// slot. So: mask 0x0003 must write BOTH argument cells.
        /// </summary>
        [Test]
        public void MonCall_Resume24B_MaskWithTwoBits_WritesBothCells()
        {
            CpuND500UC cpu = ActivatedMonStart(out Nd3022Model nd3022, out ArrayMicroMemory mem, out int callLen);
            RunToIdle(cpu);
            Assert.That(nd3022.Nd100Memory[MsgBase + 9], Is.EqualTo((ushort)1), "precondition: MOCALL stop answered");

            nd3022.Nd100Memory[MsgBase + 64] = 0x1111;      // value slot 0
            nd3022.Nd100Memory[MsgBase + 65] = 0x2222;
            nd3022.Nd100Memory[MsgBase + 66] = 0x3333;      // value slot 1
            nd3022.Nd100Memory[MsgBase + 67] = 0x4444;
            StageMonco(cpu, nd3022, kflip: 0, mask: 0x0003, funcv: 0);
            RunToIdle(cpu);

            TestContext.Out.WriteLine($"arg0 cell = 0x{mem.Read(Arg0Addr, 4):X8}  arg1 cell = 0x{mem.Read(Arg1Addr, 4):X8}  "
                + $"loop(10272)={cpu.ExecCount[0x10BA]} write(10306)={cpu.ExecCount[0x10C6]}");
            Assert.That(mem.Read(Arg0Addr, 4), Is.EqualTo(0x11112222u), "mask bit 0: arg0 cell written from value slot 0");
            Assert.That(mem.Read(Arg1Addr, 4), Is.EqualTo(0x33334444u), "mask bit 1: arg1 cell written from value slot 1");
        }

        /// <summary>Mask bit 1 alone: only the SECOND cell changes.</summary>
        [Test]
        public void MonCall_Resume24B_MaskBit1Only_WritesSecondCell()
        {
            CpuND500UC cpu = ActivatedMonStart(out Nd3022Model nd3022, out ArrayMicroMemory mem, out int callLen);
            RunToIdle(cpu);
            nd3022.Nd100Memory[MsgBase + 66] = 0x5555;
            nd3022.Nd100Memory[MsgBase + 67] = 0x6666;
            StageMonco(cpu, nd3022, kflip: 0, mask: 0x0002, funcv: 0);
            RunToIdle(cpu);
            TestContext.Out.WriteLine($"arg0 cell = 0x{mem.Read(Arg0Addr, 4):X8}  arg1 cell = 0x{mem.Read(Arg1Addr, 4):X8}");
            Assert.That(mem.Read(Arg0Addr, 4), Is.EqualTo(Arg0Value), "mask bit 0 clear: arg0 untouched");
            Assert.That(mem.Read(Arg1Addr, 4), Is.EqualTo(0x55556666u), "mask bit 1: arg1 cell written from value slot 1");
        }

        /// <summary>
        /// KFLIP = 0 clears K (the resume writes K unconditionally - the
        /// conditional-ALU idiom 010220B: AND-out bit 8, OR it back when the
        /// KFLIP bit was set), and a zero MASK writes nothing back.
        /// </summary>
        [Test]
        public void MonCall_Resume24B_KflipZero_MaskZero()
        {
            CpuND500UC cpu = ActivatedMonStart(out Nd3022Model nd3022, out ArrayMicroMemory mem, out _);
            RunToIdle(cpu);
            cpu.Regs.S1 |= Registers.S1K;           // K set before the resume - KFLIP 0 must CLEAR it

            nd3022.Nd100Memory[MsgBase + 64] = 0x0BAD;
            nd3022.Nd100Memory[MsgBase + 65] = 0xC0DE;
            StageMonco(cpu, nd3022, kflip: 0, mask: 0x0000, funcv: 0);
            RunToIdle(cpu);

            Assert.That(mem.Read(Arg0Addr, 4), Is.EqualTo(Arg0Value), "zero mask: no write-back");
            Assert.That(mem.Read(Arg1Addr, 4), Is.EqualTo(Arg1Value), "zero mask: no write-back");
            Assert.That(cpu.Regs.S1 & Registers.S1K, Is.Zero, "KFLIP = 0 -> K cleared");
            Assert.That(cpu.Regs.X[0], Is.Zero, "FUNCV 0 -> X1 = 0");
            Assert.That(cpu.Regs.X[1], Is.EqualTo(5u), "program continued");
        }

        /// <summary>
        /// Stages a 3WMONCO (26B) restart: the 24B fields PLUS the block copy -
        /// dest process address at HW 15B-16B, count bytes at HW 17B, source
        /// ND-100 WORD address at HW 140B.
        /// </summary>
        private static void StageWmonco(CpuND500UC cpu, Nd3022Model nd3022, ushort kflip, ushort mask,
            uint funcv, uint destAddr, ushort countBytes, ushort sourceWordAddr)
        {
            ushort[] m = nd3022.Nd100Memory;
            m[MsgBase + 2] = 1;
            m[MsgBase + 6] = 0x16;                  // MICFU = 26B 3WMONCO
            m[MsgBase + 9] = kflip;
            m[MsgBase + 10] = mask;
            m[MsgBase + 11] = (ushort)(funcv >> 16);
            m[MsgBase + 12] = (ushort)(funcv & 0xFFFF);
            m[MsgBase + 13] = (ushort)(destAddr >> 16);     // HW 15B-16B: process dest address
            m[MsgBase + 14] = (ushort)(destAddr & 0xFFFF);
            m[MsgBase + 15] = countBytes;                   // HW 17B: byte count
            m[MsgBase + 96] = 0;                            // HW 140B-141B: ND-100 word address (32-bit, hi first)
            m[MsgBase + 97] = sourceWordAddr;
            nd3022.Activate(MsgBase);
            cpu.Regs.S2 = 1u << 5;
        }

        /// <summary>
        /// THE 26B RESUME (3WMONCO): the 24B contract PLUS a bounded block copy
        /// from ND-100 memory (source WORD address at HW 140B) into the process
        /// space (dest at HW 15B-16B, byte count at HW 17B) - the carved copy
        /// engine 010234B-010270B (count and alignment dispatch through JMPREL,
        /// the aligned 32-bit loop 010257B/010260B). ORDER AS EXECUTED: the
        /// classic microcode copies FIRST and runs the mask write-back AFTER
        /// (010242B-010270B, then 010271B falls into the 010272B mask loop) -
        /// on overlap the WRITE-BACK wins. *** DIVERGENCE FROM THE FUNCTIONAL
        /// SERVICER (documented loudly, servicer NOT edited): the servicer's
        /// 3WMONCO applies write-back FIRST then the copy ("copy wins on
        /// overlap", Nd500MicrocodeServicer R2-7). The microcode is the
        /// authority; the servicer note stands until its own re-verification. ***
        /// </summary>
        [Test]
        public void MonCall_Resume26B_BlockCopy_ThenWriteBack()
        {
            CpuND500UC cpu = ActivatedMonStart(out Nd3022Model nd3022, out ArrayMicroMemory mem, out _);
            RunToIdle(cpu);
            Assert.That(nd3022.Nd100Memory[MsgBase + 9], Is.EqualTo((ushort)1), "precondition: MOCALL stop");

            // 8 bytes of ND-100 data at word address 0x200.
            const ushort SrcWord = 0x200;
            const uint Dest = 0x2100;
            nd3022.Nd100Memory[SrcWord + 0] = 0x1122;
            nd3022.Nd100Memory[SrcWord + 1] = 0x3344;
            nd3022.Nd100Memory[SrcWord + 2] = 0x5566;
            nd3022.Nd100Memory[SrcWord + 3] = 0x7788;
            // Overlap pin: write-back slot 0 TARGETS the copy destination -
            // the classic order (copy, THEN write-back) leaves the write-back
            // value in place. The servicer's order would leave the copy data.
            nd3022.Nd100Memory[MsgBase + 32] = (ushort)(Dest >> 16);       // address slot 0 := Dest
            nd3022.Nd100Memory[MsgBase + 33] = (ushort)(Dest & 0xFFFF);
            nd3022.Nd100Memory[MsgBase + 64] = 0xAAAA;                     // value slot 0
            nd3022.Nd100Memory[MsgBase + 65] = 0x5555;

            StageWmonco(cpu, nd3022, kflip: 1, mask: 0x0001, funcv: 0x77,
                destAddr: Dest, countBytes: 8, sourceWordAddr: SrcWord);
            RunToIdle(cpu);

            Assert.That(mem.Read(Dest + 4, 4), Is.EqualTo(0x55667788u), "block copy: second word arrived");
            Assert.That(mem.Read(Dest, 4), Is.EqualTo(0xAAAA5555u),
                "OVERLAP ORDER (classic): copy FIRST, mask write-back AFTER - the write-back value wins. "
                + "The functional servicer does write-back first (copy wins) - ADJUDICATED DIVERGENCE, microcode is authority");
            Assert.That(cpu.Regs.X[0], Is.EqualTo(0x77u), "FUNCV -> X1");
            Assert.That(cpu.Regs.S1 & Registers.S1K, Is.Not.Zero, "KFLIP -> K");
            Assert.That(cpu.Regs.X[1], Is.EqualTo(5u), "program continued");
            Assert.That(nd3022.Nd100Memory[MsgBase + 14], Is.EqualTo((ushort)0x21), "clean 41B stop after");
        }

        /// <summary>
        /// Before a monitor call writes its message, the microprogram reads the function word of the message (010470B, 010471B).
        /// While that word is 3, 4 or 5 it reads the two words at 40B and looks again (010472B to 010500B): nothing is written. When
        /// the word is something else, the message is written as usual.
        /// </summary>
        /// <remarks>
        /// The guide (ND-05.012.01, chapter 13) has no function 3, 4 or 5 in its list.
        /// </remarks>
        /// <param name="busy">
        /// The value of the function word that holds the monitor call back.
        /// </param>
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        public void MonCall_WaitsWhileTheFunctionWordIs3To5(int busy)
        {
            CpuND500UC cpu = ActivatedMonStart(out Nd3022Model nd3022, out _, out _);
            ushort[] m = nd3022.Nd100Memory;
            int ticks = 0;
            while (cpu.State.Mpc != 0x1138)                 // 010470B
            {
                cpu.Tick();
                ticks++;
                Assert.That(ticks, Is.LessThan(5000), "the monitor call never started");
            }

            ushort function = m[MsgBase + 6];
            m[MsgBase + 6] = (ushort)busy;
            for (int i = 0; i < 5000; i++)
            {
                cpu.Tick();
            }

            Assert.That(cpu.ExecCount[0x1140], Is.GreaterThan(10), "010500B, the way round");
            Assert.That(m[MsgBase + 9], Is.Zero, "nothing written yet");

            m[MsgBase + 6] = function;
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 20000), Is.True, $"not back in the idle loop; at {Convert.ToString(cpu.State.Mpc, 8)}B");
            Assert.That(m[MsgBase + 9], Is.EqualTo((ushort)1), "the monitor call is reported");
            Assert.That(m[MsgBase + 2], Is.EqualTo((ushort)3), "answered");
        }

        /// <summary>
        /// The copy of the continue function 26B moves the exact number of bytes: whole 32-bit words in the loop (010257B, 010260B), then
        /// the rest by the count's two lowest bits (010250B to 010256B): one byte from the high half of the next ND-100 word (010261B to
        /// 010263B), two bytes (010264B, 010265B) or three (010266B to 010270B). The byte after the last one is left alone.
        /// </summary>
        /// <param name="count">
        /// The number of bytes.
        /// </param>
        [Test]
        public void MonCall_Resume26B_CopiesTheExactNumberOfBytes([Values(1, 2, 3, 4, 5, 9, 10, 11)] int count)
        {
            CpuND500UC cpu = ActivatedMonStart(out Nd3022Model nd3022, out ArrayMicroMemory mem, out _);
            RunToIdle(cpu);

            const ushort SrcWord = 0x200;
            const uint Dest = 0x2100;
            for (int i = 0; i < 8; i++)
            {
                nd3022.Nd100Memory[SrcWord + i] = (ushort)(((0x11 + 2 * i) << 8) | (0x12 + 2 * i));
            }

            for (uint i = 0; i < 16; i++)
            {
                mem.Bytes[Dest + i] = 0xEE;
            }

            StageWmonco(cpu, nd3022, kflip: 0, mask: 0x0000, funcv: 0x77,
                destAddr: Dest, countBytes: (ushort)count, sourceWordAddr: SrcWord);
            RunToIdle(cpu);

            for (int i = 0; i < 16; i++)
            {
                Assert.That(mem.Bytes[Dest + i], Is.EqualTo(i < count ? 0x11 + i : 0xEE), $"byte {i} of the destination");
            }

            Assert.That(cpu.Regs.X[0], Is.EqualTo(0x77u), "X1");
            Assert.That(cpu.Regs.X[1], Is.EqualTo(5u), "the program went on");
        }

        /// <summary>
        /// The 26B TOO-BIG-COUNT arm (010237B/010241B): a byte count above
        /// 4000B (2048) skips the copy but still resumes - FUNCV := 174B and
        /// K := 1 (the carved 010241B word: `A,XD,SARG D,X#0 JMP K,ONE ...
        /// 174B`), then the normal write-back and continuation. NOTE the
        /// classic threshold is count &gt; 4000B as EXECUTED - the functional
        /// servicer skips at count &gt;= 0x2000; same protocol shape, different
        /// bound (flagged, not reconciled).
        /// </summary>
        [Test]
        public void MonCall_Resume26B_CountTooBig_SkipsCopy_Funcv174_K1()
        {
            CpuND500UC cpu = ActivatedMonStart(out Nd3022Model nd3022, out ArrayMicroMemory mem, out _);
            RunToIdle(cpu);

            const uint Dest = 0x2100;
            StageWmonco(cpu, nd3022, kflip: 0, mask: 0x0000, funcv: 0x77,
                destAddr: Dest, countBytes: 0x900, sourceWordAddr: 0x200);
            RunToIdle(cpu);

            Assert.That(mem.Read(Dest, 4), Is.Zero, "copy skipped (count > 4000B)");
            Assert.That(cpu.Regs.X[0], Is.EqualTo(0x7Cu), "FUNCV := 174B (the too-big answer code)");
            Assert.That(cpu.Regs.S1 & Registers.S1K, Is.Not.Zero, "K := 1 on the too-big arm");
            Assert.That(cpu.Regs.X[1], Is.EqualTo(5u), "program continued anyway (not an error)");
        }

        /// <summary>
        /// A ZERO-ARGUMENT MON call: the writer skips the FADC loop (010512B's
        /// LCZ arm to 010527B), argc = 0, MCNO still delivered, saved P = right
        /// after the count operand.
        /// </summary>
        [Test]
        public void MonCall_ZeroArgs_StopsWithArgcZero()
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            Nd3022Model nd3022 = new Nd3022Model();
            cpu.IoSink = nd3022;
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True);
            cpu.Run(10);

            ArrayMicroMemory mem = new ArrayMicroMemory(16 * 1024);
            cpu.Memory = mem;
            mem.Write(Ps * 2, 2, DitPage);
            mem.Write(ProgPsn * 2, 2, 0x4000u | IndexPage);
            mem.Write(DitPage * 2048 + 0, 2, ProgPsn);
            mem.Write(IndexPage * 2048 + ProgLaPage * 2, 2, ProgPhysPage);
            mem.Write(DitPage * 2048 + 31 * 2, 2, 0xC000u);
            mem.Write(CtxBase + 0, 4, ProgramLa);
            mem.Write(CtxBase + 4 * 18, 4, (MmsChannel.ProccPon << 24) | Ps);
            mem.Write(CtxBase + 4 * 23, 4, 0);
            mem.Write(CtxBase + 4 * 24, 4, 0);

            byte[] program =
            {
                0xC3,                                       // CALL MON 0 (LEAVE), no arguments
                0xF8, 0x00, 0x00, 0x00,
                0x00,                                       // argument count = 0
                0x00,                                       // terminator (never reached)
            };
            for (uint i = 0; i < program.Length; i++)
            {
                mem.Bytes[ProgramPhys + i] = program[i];
            }

            ushort[] m = nd3022.Nd100Memory;
            m[MsgBase + 0] = 0xFFFF;
            m[MsgBase + 1] = 0xFFFF;
            m[MsgBase + 2] = 1;
            m[MsgBase + 4] = X5Cpu;
            m[MsgBase + 6] = 0x13;
            for (uint i = 7; i < 72; i++)
            {
                m[MsgBase + i] = 0;
            }
            nd3022.Activate(MsgBase);
            cpu.Regs.S2 = 1u << 5;
            RunToIdle(cpu);

            Assert.That(m[MsgBase + 2], Is.EqualTo((ushort)3), "answered");
            Assert.That(m[MsgBase + 9], Is.EqualTo((ushort)1), "STOPR = 1");
            Assert.That(m[MsgBase + 10], Is.EqualTo((ushort)0), "argc = 0");
            Assert.That(m[MsgBase + 11], Is.EqualTo((ushort)0), "MCNO = 0 (MON 0 = LEAVE)");
            Assert.That(((uint)m[MsgBase + 7] << 16) | m[MsgBase + 8], Is.EqualTo(ProgramLa + 6),
                "saved P = after the argument count");
            Assert.That(m[MsgBase + 32], Is.Zero.And.EqualTo(m[MsgBase + 33]), "no address slots written");
        }

        // A monitor call with a count as second argument and a buffer of 32 bytes (B0, B1, ...) as third. The ND-100 address for the
        // buffer is in the message at 140B and 141B: the microprogram reads it 136B after its own pointer, which stands 2 words in
        // (010714B and 010715B).
        private static CpuND500UC BufferCall(ushort number, uint count, int arguments, out ushort[] m, params (uint Address, uint Value)[] cells)
        {
            CpuND500UC cpu = ActivatedMonStart(out Nd3022Model nd3022, out ArrayMicroMemory mem, out _);
            // CALL, the monitor call as target, the number of arguments, then one absolute address for each: 2020, 2028, 2040 (the
            // buffer), 2060, 2068 hex. After the call W2 := 5 and the terminator.
            ReadOnlySpan<ushort> places = [0x2020, 0x2028, 0x2040, 0x2060, 0x2068];
            byte[] program = new byte[6 + 5 * arguments + 3];
            program[0] = 0xC3;
            program[1] = 0xF8;
            program[3] = (byte)(number >> 8);
            program[4] = (byte)number;
            program[5] = (byte)arguments;
            for (int i = 0; i < arguments; i++)
            {
                program[6 + 5 * i] = 0xC4;
                program[6 + 5 * i + 3] = (byte)(places[i] >> 8);
                program[6 + 5 * i + 4] = (byte)places[i];
            }

            program[6 + 5 * arguments] = 0x0D;
            program[6 + 5 * arguments + 1] = 0x05;
            for (uint i = 0; i < program.Length; i++)
            {
                mem.Bytes[ProgramPhys + i] = program[i];
            }

            mem.Write(Arg1Addr, 4, count);
            for (int i = 0; i < cells.Length; i++)
            {
                mem.Write(cells[i].Address, 4, cells[i].Value);
            }

            for (uint i = 0; i < 32; i++)
            {
                mem.Bytes[0x2040 + i] = (byte)(0xB0 + i);
            }

            m = nd3022.Nd100Memory;
            for (int i = 72; i < 100; i++)
            {
                m[MsgBase + i] = 0;
            }

            m[MsgBase + 97] = BufferWord;
            for (int i = 0; i < 24; i++)
            {
                m[BufferWord + i] = 0x5555;
            }

            RunToIdle(cpu);
            return cpu;
        }

        /// <summary>
        /// The buffer of monitor call 511B goes over a page boundary and the second page is missing. The copy stops with trap 46B half way. When the page is
        /// there and the process is started again, the whole CALL runs again but the copy goes on where it stopped.
        /// </summary>
        /// <remarks>
        /// 010722B sets the part done mark, bit 2 of the status register, before the first word. Word 010715B finds it on the second time, so 010717B to
        /// 010722B are left out and the count in AM#11 and the end in AL#11 are those from before (010723B to 010734B). Both are in the process block.
        /// </remarks>
        [Test]
        public void MonCall_WithABuffer_GoesOnAfterAMissingPage()
        {
            const uint DataPsn = 4;
            const uint DataIndexPage = 3;
            const uint Buffer = 0x2800 - 16;                            // 16 bytes in page 4 and 16 bytes in page 5
            CpuND500UC cpu = ActivatedMonStart(out Nd3022Model nd3022, out ArrayMicroMemory mem, out _);
            mem.Write(DataPsn * 2, 2, 0x4000u | DataIndexPage);
            mem.Write(DitPage * 2048 + 64, 2, 0x8000u | DataPsn);
            mem.Write(DataIndexPage * 2048 + 4 * 2, 2, 4);
            mem.Write(DataIndexPage * 2048 + 5 * 2, 2, 0);
            mem.Write(CtxBase + 4 * 18, 4, (MmsChannel.ProccPon << 24) | (MmsChannel.ProccPon << 16) | Ps);

            // CALL 511B, 3 arguments: 2020H, 2028H (the number of bytes) and the buffer. Then W2 := 5 and the terminator.
            byte[] program = [0xC3, 0xF8, 0x00, 0x01, 0x49, 0x03, 0xC4, 0, 0, 0x20, 0x20, 0xC4, 0, 0, 0x20, 0x28, 0xC4, 0, 0, (byte)(Buffer >> 8), (byte)(Buffer & 0xFF), 0x0D, 0x05, 0x00];
            program.CopyTo(mem.Bytes, (int)ProgramPhys);
            mem.Write(Arg1Addr, 4, 32);
            for (uint i = 0; i < 32; i++)
            {
                mem.Bytes[Buffer + i] = (byte)(0xB0 + i);
            }

            ushort[] m = nd3022.Nd100Memory;
            for (int i = 72; i < 100; i++)
            {
                m[MsgBase + i] = 0;
            }

            m[MsgBase + 97] = BufferWord;
            for (int i = 0; i < 24; i++)
            {
                m[BufferWord + i] = 0x5555;
            }

            RunToIdle(cpu);
            Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x26), "46B, page fault");
            Assert.That(((uint)m[MsgBase + 15] << 16) | m[MsgBase + 16], Is.EqualTo(Buffer + 16), "the address that failed");
            Assert.That((BufferByte(m, 0), BufferByte(m, 15), BufferByte(m, 16)), Is.EqualTo((0xB0, 0xBF, 0x55)), "the part before the missing page");

            // The page is there now. What was copied is wiped, so that a second copy of it would show.
            mem.Write(DataIndexPage * 2048 + 5 * 2, 2, 5);
            for (int i = 0; i < 8; i++)
            {
                m[BufferWord + i] = 0x5555;
            }

            m[MsgBase + 2] = 1;
            m[MsgBase + 6] = 0x13;
            nd3022.Activate(MsgBase);
            cpu.Regs.S2 = 1u << 5;
            RunToIdle(cpu);
            Assert.That((m[MsgBase + 2], m[MsgBase + 9], m[MsgBase + 10], m[MsgBase + 11]), Is.EqualTo(((ushort)3, (ushort)1, (ushort)3, (ushort)0x149)), "the monitor call is reported");
            for (int i = 0; i < 32; i++)
            {
                Assert.That(BufferByte(m, i), Is.EqualTo(i < 16 ? 0x55 : 0xB0 + i), $"byte {i}");
            }

            Assert.That(BufferByte(m, 32), Is.EqualTo(0x55), "nothing after the buffer");
            Assert.That(cpu.ExecCount[0x11D2], Is.EqualTo(1), "010722B, the start of a copy");
            Assert.That(cpu.Regs.S1 & 4, Is.Zero, "the part done mark is off again");
        }

        private static int BufferByte(ushort[] m, int i) => i % 2 == 0 ? m[BufferWord + i / 2] >> 8 : m[BufferWord + i / 2] & 0xFF;

        /// <summary>
        /// The monitor calls 504B, 511B and 512B carry a buffer: the second argument is a number of bytes and the third the buffer.
        /// The microprogram picks them out (010511B, 010657B to 010661B) and copies the buffer itself to the ND-100 memory, in words of
        /// 32 bits, at the address the ND-100 left in the message (010714B to 010734B). The call is then reported as any other.
        /// </summary>
        /// <param name="number">
        /// The number of the monitor call.
        /// </param>
        /// <param name="count">
        /// The number of bytes in the second argument.
        /// </param>
        /// <param name="copied">
        /// The number of bytes that go over: the count rounded up to whole words.
        /// </param>
        [TestCase((ushort)0x144, 12u, 12)]
        [TestCase((ushort)0x149, 12u, 12)]
        [TestCase((ushort)0x14A, 12u, 12)]
        [TestCase((ushort)0x149, 13u, 16)]
        [TestCase((ushort)0x149, 1u, 4)]
        [TestCase((ushort)0x149, 0u, 0)]
        public void MonCall_WithABuffer_CopiesItToTheNd100(ushort number, uint count, int copied)
        {
            CpuND500UC cpu = BufferCall(number, count, 3, out ushort[] m);
            for (int i = 0; i < 48; i++)
            {
                Assert.That(BufferByte(m, i), Is.EqualTo(i < copied ? 0xB0 + i : 0x55), $"byte {i} of the ND-100 buffer");
            }

            Assert.That(m[MsgBase + 2], Is.EqualTo((ushort)3), "answered");
            Assert.That(m[MsgBase + 9], Is.EqualTo((ushort)1), "a monitor call");
            Assert.That(m[MsgBase + 10], Is.EqualTo((ushort)3), "the number of arguments");
            Assert.That(m[MsgBase + 11], Is.EqualTo(number), "the number of the call");
            Assert.That(((uint)m[MsgBase + 7] << 16) | m[MsgBase + 8], Is.EqualTo(ProgramLa + 21), "the return address");
            Assert.That(((uint)m[MsgBase + 34] << 16) | m[MsgBase + 35], Is.EqualTo(Arg1Addr), "the address of the count");
            Assert.That(((uint)m[MsgBase + 36] << 16) | m[MsgBase + 37], Is.EqualTo(0x2040u), "the address of the buffer");
            Assert.That(((uint)m[MsgBase + 66] << 16) | m[MsgBase + 67], Is.EqualTo(count), "the count");
            Assert.That(cpu.Regs.S1 & 0x100, Is.Zero, "K");
            Assert.That(cpu.ExecCount[0x11B2], Is.EqualTo(1), "010662B");
            Assert.That(cpu.ExecCount[0x11D8], Is.EqualTo(copied / 4), "010730B, once for each word");
        }

        /// <summary>
        /// With arguments after the buffer the third one is fetched by another word (010700B and not 010706B), and after the copy the
        /// microprogram goes on with the rest of them (010735B to 010740B): all of them are reported, and the buffer is copied.
        /// </summary>
        /// <param name="arguments">
        /// The number of arguments.
        /// </param>
        [TestCase(4)]
        [TestCase(5)]
        public void MonCall_WithABuffer_AndMoreArguments_ReportsThemAll(int arguments)
        {
            CpuND500UC cpu = BufferCall(0x149, 12, arguments, out ushort[] m, (0x2060, 0x0A0B0C0D), (0x2068, 0x01020304));
            for (int i = 0; i < 48; i++)
            {
                Assert.That(BufferByte(m, i), Is.EqualTo(i < 12 ? 0xB0 + i : 0x55), $"byte {i} of the ND-100 buffer");
            }

            Assert.That(m[MsgBase + 2], Is.EqualTo((ushort)3), "answered");
            Assert.That(m[MsgBase + 10], Is.EqualTo((ushort)arguments), "the number of arguments");
            Assert.That(((uint)m[MsgBase + 7] << 16) | m[MsgBase + 8], Is.EqualTo(ProgramLa + 6 + 5 * (uint)arguments), "the return address");
            Assert.That(((uint)m[MsgBase + 36] << 16) | m[MsgBase + 37], Is.EqualTo(0x2040u), "the address of the buffer");
            Assert.That(((uint)m[MsgBase + 38] << 16) | m[MsgBase + 39], Is.EqualTo(0x2060u), "the address of the fourth argument");
            Assert.That(((uint)m[MsgBase + 70] << 16) | m[MsgBase + 71], Is.EqualTo(0x0A0B0C0Du), "the fourth argument");
            if (arguments == 5)
            {
                Assert.That(((uint)m[MsgBase + 40] << 16) | m[MsgBase + 41], Is.EqualTo(0x2068u), "the address of the fifth argument");
                Assert.That(((uint)m[MsgBase + 72] << 16) | m[MsgBase + 73], Is.EqualTo(0x01020304u), "the fifth argument");
            }

            Assert.That(cpu.Regs.S1 & 0x100, Is.Zero, "K");
            Assert.That(cpu.ExecCount[0x11C0], Is.EqualTo(1), "010700B");
        }

        /// <summary>
        /// A buffer of more than 4000B bytes (010717B), or a call with fewer than three arguments (010662B, 010663B, 010671B), copies
        /// nothing: the first index register gets 174B and K goes on (010741B), and the call is reported all the same.
        /// </summary>
        /// <param name="count">
        /// The number of bytes in the second argument.
        /// </param>
        /// <param name="arguments">
        /// The number of arguments.
        /// </param>
        [TestCase(2049u, 3)]
        [TestCase(12u, 2)]
        public void MonCall_WithABuffer_ThatCannotBeCopied_SetsKAnd174(uint count, int arguments)
        {
            CpuND500UC cpu = BufferCall(0x149, count, arguments, out ushort[] m);
            for (int i = 0; i < 48; i++)
            {
                Assert.That(BufferByte(m, i), Is.EqualTo(0x55), $"byte {i} of the ND-100 buffer");
            }

            Assert.That(cpu.Regs.X[0], Is.EqualTo(0x7Cu), "the first index register");
            Assert.That(cpu.Regs.S1 & 0x100, Is.EqualTo(0x100u), "K");
            Assert.That(m[MsgBase + 2], Is.EqualTo((ushort)3), "answered");
            Assert.That(m[MsgBase + 10], Is.EqualTo((ushort)arguments), "the number of arguments");
            Assert.That(m[MsgBase + 11], Is.EqualTo((ushort)0x149), "the number of the call");
            Assert.That(cpu.ExecCount[0x11E1], Is.EqualTo(1), "010741B");
        }

        // Sends a read (10B) or write (11B) of the data memory of the process that has just stopped in its monitor call: ND-500 address
        // 2040 hex, ND-100 address BufferWord, and a number of bytes (guide ND-05.012.01, 13.5 and 13.6). The data side of this process
        // has paging off.
        private static ushort[] DataMemoryMessage(ushort function, ushort count, out ArrayMicroMemory mem)
        {
            CpuND500UC cpu = ActivatedMonStart(out Nd3022Model nd3022, out mem, out _);
            RunToIdle(cpu);
            for (uint i = 0; i < 32; i++)
            {
                mem.Bytes[0x2040 + i] = (byte)(0xB0 + i);
            }

            ushort[] m = nd3022.Nd100Memory;
            for (int i = 0; i < 24; i++)
            {
                m[BufferWord + i] = function == 8 ? (ushort)0x5555 : (ushort)(0xC0C1 + 0x202 * i);
            }

            m[MsgBase + 2] = 1;
            m[MsgBase + 6] = function;
            m[MsgBase + 7] = 0;
            m[MsgBase + 8] = 0x2040;
            m[MsgBase + 9] = 0;
            m[MsgBase + 10] = BufferWord;
            m[MsgBase + 11] = count;
            nd3022.Activate(MsgBase);
            cpu.Regs.S2 = 1u << 5;
            RunToIdle(cpu);
            Assert.That(m[MsgBase + 2], Is.EqualTo((ushort)3), "answered");
            return m;
        }

        /// <summary>
        /// Message function 10B reads the data memory of a process for the ND-100 (010010B to 010035B): words of 32 bits as long as the
        /// count lasts, then 16 bits, then one byte, which goes to the high half of the ND-100 word and leaves the low half.
        /// </summary>
        /// <param name="count">
        /// The number of bytes asked for.
        /// </param>
        [Test]
        public void Micfu10_ReadsTheDataMemoryOfTheProcess([Values(0, 1, 2, 3, 4, 12, 13, 14, 15)] int count)
        {
            ushort[] m = DataMemoryMessage(8, (ushort)count, out _);
            for (int i = 0; i < 40; i++)
            {
                Assert.That(BufferByte(m, i), Is.EqualTo(i < count ? 0xB0 + i : 0x55), $"byte {i} of the ND-100 buffer");
            }
        }

        /// <summary>
        /// Message function 11B writes the data memory of a process from the ND-100 (010040B to 010062B), the same way round: words of
        /// 32 bits, then 16 bits, then one byte from the high half of the ND-100 word.
        /// </summary>
        /// <param name="count">
        /// The number of bytes to write.
        /// </param>
        [Test]
        public void Micfu11_WritesTheDataMemoryOfTheProcess([Values(0, 1, 2, 3, 4, 12, 13, 14, 15)] int count)
        {
            DataMemoryMessage(9, (ushort)count, out ArrayMicroMemory mem);
            for (int i = 0; i < 32; i++)
            {
                Assert.That(mem.Bytes[0x2040 + i], Is.EqualTo((byte)(i < count ? 0xC0 + i : 0xB0 + i)), $"byte {i} of the ND-500 memory");
            }
        }
    }
}
