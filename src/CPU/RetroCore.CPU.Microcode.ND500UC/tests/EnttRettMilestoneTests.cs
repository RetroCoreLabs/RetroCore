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
    /// MILESTONE 18: the LOCAL TRAP HANDLER world - ENTT (274B -> entry
    /// 000330B) and RETT (203B -> entry 000337B) executed END TO END through
    /// the REAL microcode, including the trap-handler INVOCATION path
    /// (011606B-011636B) that the milestone-5 stop tests always screened
    /// through with a zero enable mask.
    /// </summary>
    /// <remarks>
    /// <para><b>The carved cycle</b> (every address CONT-STORE-10611 octal):
    /// a real 3START runs a program that hits an ILLEGAL opcode (S2 bit 1,
    /// stop code 41B = architectural trap 33 IIC). The armed trap system
    /// forces the sorter (000627B -> 011022B), the writer prelude saves
    /// restart-P/P/ctx cells (011232B-011245B) and composes the stop code
    /// (011246B-011260B); with no message being answered (AL#10 bit 1 clear)
    /// the LOCAL SCREEN 011606B runs: stop code &lt;= 44B, ctx[234B] == 0
    /// (handler not already active), and - THE NEW PART - the local
    /// trap-enable word ctx[170B] (stop codes 40B+; ctx[164B] serves trap
    /// numbers &lt; 40B) has the BMR-decoded bit of the stop code SET
    /// (011634B-011616B). The invocation (011617B-011630B) then clears PSD,
    /// reads the handler address from the THA vector at AL#7 + 4*trapN
    /// (<b>AL#7 = the THA register home</b> - context load slot 23), arms
    /// the UNIQUE interlock token AM#37 := 1 (ENTT's entry word tests it
    /// with an implicit A-1 ALU: COND,MZRO true only for the value 1 - a
    /// CALL's 0 or the normal -1 takes the ISE arm), and dispatches the
    /// handler's first instruction - which MUST be ENTT.</para>
    /// <para><b>ENTT</b> (body 011640B-011736B) builds the ND-05.009.4
    /// figure-41 frame at B = THA + 400B: PREVB/RETA/L zeroed, SP = B+main
    /// demand, AUX = ctx[244B] (trap information), the 29-slot register
    /// block at B+30B (arg2..arg40 in the Table-5 numbering, saved by the
    /// 010332B save driver + the TE-block copy loop), arg1 = trapping P
    /// (ctx[224B]), the true old HL patched into arg23, TOS = B+total
    /// demand, ctx[234B] := 1 ("OTE is cleared by hardware at the ENTT
    /// instruction"), and a 10-word COPY OF PROGRAM MEMORY around trapping
    /// P into arg41-50 - read through the INSTRUCTION channel (MMOD bit 5 +
    /// AD,ILC + the A,XD,IDAT/A,XD,CONST read-back ports, sub 007555B).</para>
    /// <para><b>RETT</b> (body 011737B-012024B) reloads the register block
    /// from frame arg2.. (the 010340B load driver - so the handler's own
    /// register changes are DISCARDED), keeps the live domain registers
    /// (parked 011742B-011746B, restored 011750B-011754B), clears
    /// ctx[234B], merges the frame ST1 with ctx[270B] under the
    /// 37757,177740B modifiable mask, reloads LL/HL from frame arg22/23,
    /// restores S2 from ctx[274B], and resumes AT THE SAVED P (frame arg2)
    /// through PRF,START + the 012024B fresh-start `JMPMAP PRF,EOP`.</para>
    /// <para>The harness handler clears ctx[170B] before returning, so the
    /// re-executed illegal instruction stops NORMALLY (TRAPN 41B answer) -
    /// the manual's "re-executed" semantics close the cycle. The functional
    /// CpuND500's Entt/Rett live in a message-level trap world with no
    /// microword-equivalent staging, so the frame is pinned against the
    /// MANUAL (fig.41 + Table 5), not the functional CPU.</para>
    /// </remarks>
    [TestFixture]
    public class EnttRettMilestoneTests
    {
        private const int IdleLow = 0x120C;         // 011014B
        private const int IdleHigh = 0x1211;        // 011021B
        private const uint MsgBase = 0x40;

        private const ushort X5Cpu = 2;
        private const uint CtxBase = (uint)(X5Cpu + 1) * 0x100;     // 0x300

        private const uint ProgramBase = 0x600;
        private const uint IllegalLa = ProgramBase + 2;             // the trapping instruction
        private const uint Tha = 0x800;                             // trap handler address register (AL#7)
        private const uint Frame = Tha + 0x100;                     // ENTT frame = THA + 400B
        private const uint HandlerBase = 0xA00;

        // Seeds observable in the frame's register-block copy.
        private const uint LSeed = 0x00001111;
        private const uint BSeed = 0x00002222;
        private const uint RSeed = 0x00003333;
        private const uint W1Seed = 0x11111111;
        private const uint TosSeed = 0x00007000;
        private const uint LlSeed = 0x00012345;
        private const uint HlSeed = 0x00543210;

        private const byte MainDemand = 0x10;       // 16 bytes
        private const byte TotalDemand = 0x20;      // 32 bytes

        /// <summary>
        /// Boots to IDLE, stages the context block (with the local
        /// trap-enable bit for stop 41B and the THA slot), the THA vector,
        /// the trapping program and the ENTT..RETT handler, then activates a
        /// real 3START.
        /// </summary>
        private static CpuND500UC ActivatedTrapStart(out Nd3022Model nd3022, out ArrayMicroMemory mem)
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            nd3022 = new Nd3022Model();
            cpu.IoSink = nd3022;

            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True, "init path must reach IDLE first");
            cpu.Run(10);

            mem = new ArrayMicroMemory(16 * 1024);
            cpu.Memory = mem;

            // ── context block (physical addressing; load slot table order) ──
            mem.Write(CtxBase + 0, 4, ProgramBase);         // slot 1: P
            mem.Write(CtxBase + 4, 4, LSeed);               // slot 2: L
            mem.Write(CtxBase + 8, 4, BSeed);               // slot 3: B
            mem.Write(CtxBase + 12, 4, RSeed);              // slot 4: R
            mem.Write(CtxBase + 16, 4, W1Seed);             // slot 5: X#0 = macro W1
            mem.Write(CtxBase + 76, 4, TosSeed);            // slot 20: AM#7 = TOS
            mem.Write(CtxBase + 80, 4, LlSeed);             // slot 21 (ctx 120B): LL
            mem.Write(CtxBase + 84, 4, HlSeed);             // ctx 124B: HL
            mem.Write(CtxBase + 88, 4, Tha);                // slot 23: AL#7 = THA
            // Local trap-enable word for stop codes 40B+ (ctx 170B): bit 1 =
            // stop 41B (illegal instruction; BMR truncates 41B to bit 1).
            mem.Write(CtxBase + 0x78, 4, 2);
            // ctx[164B]/[204B] (TE cells) and ctx[234B] (handler-active) = 0.

            // ── THA vector: entry for trap 41B (= 33 decimal, IIC) ──
            mem.Write(Tha + 4 * 33, 4, HandlerBase);

            // ── the trapping program: W2 := 5, then the illegal opcode ──
            mem.Bytes[ProgramBase + 0] = 0x0D;              // W2 :=
            mem.Bytes[ProgramBase + 1] = 0x05;              //   5
            mem.Bytes[ProgramBase + 2] = 0x00;              // unmapped -> 41B trap

            // ── the handler: ENTT 16,32; W1 := 42; W4 := 0;
            //    W4 =: [ctx+170B] (disable further local handling); RETT ──
            byte[] handler =
            {
                0xBC, MainDemand, TotalDemand,              // ENTT (274B), two short-constant W demands
                0x0C, 0x2A,                                 // W1 := 42 (discarded by RETT's reload)
                0x0F, 0x00,                                 // W4 := 0
                0x23, 0xC4, 0x00, 0x00, 0x03, 0x78,         // W4 =: absolute ctx+0x78 (the enable word)
                0x83,                                       // RETT (203B)
            };
            for (uint i = 0; i < handler.Length; i++)
            {
                mem.Bytes[HandlerBase + i] = handler[i];
            }

            // ── one end-of-chain 3START message ──
            ushort[] m = nd3022.Nd100Memory;
            m[MsgBase + 0] = 0xFFFF;
            m[MsgBase + 1] = 0xFFFF;
            m[MsgBase + 2] = 1;                             // N5STA = 1
            m[MsgBase + 3] = 0;
            m[MsgBase + 4] = X5Cpu;
            m[MsgBase + 5] = 0;
            m[MsgBase + 6] = 0x13;                          // MICFU = 23B 3START
            for (uint i = 7; i < 16; i++)
            {
                m[MsgBase + i] = 0;
            }

            nd3022.Activate(MsgBase);
            cpu.Regs.S2 = 1u << 5;
            return cpu;
        }

        private static void RunCycleToIdle(CpuND500UC cpu)
        {
            const int ActivateEntry = 0xF78;                // 007570B
            bool reached = false;
            for (int i = 0; i < 20 && !reached; i++)
            {
                cpu.Tick();
                reached = cpu.State.Mpc == ActivateEntry;
            }
            Assert.That(reached, Is.True, "activate never dispatched");
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 60000), Is.True,
                $"must run back to IDLE; parked at CS {Convert.ToString(cpu.State.Mpc, 8)}B");
        }

        private static uint Rd(ArrayMicroMemory mem, uint addr)
        {
            return ((uint)mem.Bytes[addr] << 24) | ((uint)mem.Bytes[addr + 1] << 16)
                 | ((uint)mem.Bytes[addr + 2] << 8) | mem.Bytes[addr + 3];
        }

        /// <summary>
        /// THE FULL CYCLE: trap -&gt; local invocation -&gt; ENTT frame build -&gt;
        /// handler body -&gt; RETT reload -&gt; re-execution of the trapping
        /// instruction -&gt; normal 41B stop answer. Frame cells asserted
        /// against ND-05.009.4 figure 41 + Table 5.
        /// </summary>
        [Test]
        public void EnttRett_LocalTrapHandler_FullCycle()
        {
            CpuND500UC cpu = ActivatedTrapStart(out Nd3022Model nd3022, out ArrayMicroMemory mem);
            RunCycleToIdle(cpu);

            // Route diagnostics (names the carved words when red).
            TestContext.Out.WriteLine(
                $"screen(11606)={cpu.ExecCount[0x1386]} maskRead(11634)={cpu.ExecCount[0x139C]} " +
                $"invoke(11623)={cpu.ExecCount[0x1393]} dispatch(11630)={cpu.ExecCount[0x1398]} " +
                $"entt(11640)={cpu.ExecCount[0x13A0]} saveDrv(10332)={cpu.ExecCount[0x10DA]} " +
                $"pgmCopy(7555)={cpu.ExecCount[0xF6D]} exit(11736)={cpu.ExecCount[0x13DE]} " +
                $"rett(11737)={cpu.ExecCount[0x13DF]} resume(12024)={cpu.ExecCount[0x1414]} " +
                $"writer(11271)={cpu.ExecCount[0x12B9]}");

            // ── the invocation and both bodies executed ──
            Assert.That(cpu.ExecCount[0x1398], Is.EqualTo(1), "011630B JMPMAP - the handler dispatch fired ONCE");
            Assert.That(cpu.ExecCount[0x13A0], Is.EqualTo(1), "011640B - the ENTT body entered ONCE");
            Assert.That(cpu.ExecCount[0x13DF], Is.EqualTo(1), "011737B - the RETT body entered ONCE");
            Assert.That(cpu.ExecCount[0x1414], Is.EqualTo(1), "012024B - the RETT resume dispatcher fired ONCE");

            // ── the ENTT frame (ND-05.009.4 figure 41 + Table 5) ──
            Assert.That(Rd(mem, Frame + 0), Is.EqualTo(0u), "B.PREVB = 0");
            Assert.That(Rd(mem, Frame + 4), Is.EqualTo(0u), "B.RETA = 0");
            Assert.That(Rd(mem, Frame + 8), Is.EqualTo(Frame + MainDemand), "B.SP = B + main demand");
            Assert.That(Rd(mem, Frame + 12), Is.EqualTo(0x4400u),
                "B.AUX: the trap information of the first trap in the high byte (trace counts, no outside request)");
            // The second trap has written the cell again since. It comes right after the last word of RETT (012024B), which clears the trace bits
            // and clocks them with its own PRF,EOP, so they count again (IGNTR high, 5109 sheet 4).
            Assert.That(Rd(mem, CtxBase + 0xA4), Is.EqualTo(0x4400u), "ctx[244B]: the second trap (trace counts, no outside request)");
            Assert.That(Rd(mem, Frame + 20), Is.EqualTo(IllegalLa), "arg1 = trapping P");
            Assert.That(Rd(mem, Frame + 24), Is.EqualTo(IllegalLa), "arg2 = saved P (trap before execution)");
            Assert.That(Rd(mem, Frame + 28), Is.EqualTo(LSeed), "arg3 = L");
            Assert.That(Rd(mem, Frame + 32), Is.EqualTo(BSeed), "arg4 = old B");
            Assert.That(Rd(mem, Frame + 36), Is.EqualTo(RSeed), "arg5 = R");
            Assert.That(Rd(mem, Frame + 40), Is.EqualTo(W1Seed), "arg6 = I1 (X#0)");
            Assert.That(Rd(mem, Frame + 20 + 4 * 20), Is.EqualTo(TosSeed), "arg21 = TOS");
            Assert.That(Rd(mem, Frame + 20 + 4 * 21), Is.EqualTo(LlSeed), "arg22 = LL");
            Assert.That(Rd(mem, Frame + 20 + 4 * 22), Is.EqualTo(HlSeed),
                "arg23 = the TRUE old HL (patched at 011652B/011653B after the save driver saw the collapsed HL)");
            Assert.That(Rd(mem, Frame + 20 + 4 * 23), Is.EqualTo(Tha), "arg24 = THA");
            // arg41-50: copy of program memory - 10 words starting AT the
            // ALIGNED trapping word (011665B masks, 011666B subtracts 4, but
            // the loop's 011671B pre-increments BEFORE each 007555B read, so
            // the window is aligned(trappingP) .. +36).
            Assert.That(Rd(mem, Frame + 20 + 4 * 40), Is.EqualTo(0x0D050000u),
                "arg41 = the trapping instruction's own program word (W2 := 5; illegal) - the A,XD,CONST inverted read-back delivers TRUE bytes");
            Assert.That(Rd(mem, Frame + 20 + 4 * 41), Is.EqualTo(Rd(mem, (IllegalLa & ~3u) + 4)),
                "arg42 = the following program word");

            // ── the handler body ran: its store survives; its register write does not ──
            Assert.That(Rd(mem, CtxBase + 0x78), Is.EqualTo(0u),
                "ctx[170B] cleared by the handler's W4 =: store");
            Assert.That(cpu.Regs.X[0], Is.EqualTo(W1Seed),
                "W1 reverts to the frame copy - RETT reloads the register block (the handler's W1 := 42 is discarded)");
            Assert.That(cpu.Regs.X[3], Is.EqualTo(0u), "W4 was 0 in the frame copy (seeded 0) - reloaded 0");

            // ── ENTT's context bookkeeping, undone by RETT ──
            Assert.That(Rd(mem, CtxBase + 0x9C), Is.EqualTo(0u),
                "ctx[234B] (handler-active / OTE-cleared flag): 1 during the handler, cleared by RETT");
            Assert.That(cpu.Regs.Al[7], Is.EqualTo(Tha), "AL#7 (THA) survives the cycle");
            Assert.That(cpu.Regs.Am[7], Is.EqualTo(TosSeed), "TOS restored from frame arg21 by RETT's reload");
            Assert.That(cpu.Regs.Ll, Is.EqualTo(LlSeed), "LL reloaded from frame arg22");
            Assert.That(cpu.Regs.Hl, Is.EqualTo(HlSeed), "HL reloaded from frame arg23");

            // ── the re-executed illegal instruction stops NORMALLY ──
            ushort[] m = nd3022.Nd100Memory;
            Assert.That(m[MsgBase + 2], Is.EqualTo((ushort)3), "N5STA = 3 (answered) at the final stop");
            Assert.That(m[MsgBase + 9], Is.EqualTo((ushort)2), "STOPR = 2 (trap stop)");
            Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x21), "TRAPN = 41B - the re-executed illegal instruction");
            Assert.That(((uint)m[MsgBase + 12] << 16) | m[MsgBase + 13], Is.EqualTo(IllegalLa),
                "P at the final stop = the trapping instruction");
            Assert.That(cpu.Regs.X[1], Is.EqualTo(5u), "W2 := 5 executed before the first trap (and survives in ctx)");
        }

        /// <summary>
        /// The negative control: with the SAME staging but the enable bit
        /// CLEAR, the trap answers the message directly (the milestone-5
        /// route) and the handler NEVER runs - pinning that ctx[170B] is
        /// what gates the invocation.
        /// </summary>
        [Test]
        public void Trap_WithoutLocalEnable_AnswersDirectly()
        {
            CpuND500UC cpu = ActivatedTrapStart(out Nd3022Model nd3022, out ArrayMicroMemory mem);
            mem.Write(CtxBase + 0x78, 4, 0);                // enable bit OFF
            RunCycleToIdle(cpu);

            Assert.That(cpu.ExecCount[0x1386], Is.GreaterThanOrEqualTo(1), "the local screen 011606B still runs");
            Assert.That(cpu.ExecCount[0x13A0], Is.EqualTo(0), "the ENTT body never entered");
            ushort[] m = nd3022.Nd100Memory;
            Assert.That(m[MsgBase + 9], Is.EqualTo((ushort)2), "STOPR = 2");
            Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x21), "TRAPN = 41B on the FIRST trap");
        }

        /// <summary>
        /// The address in the trap vector leads to an instruction that is not ENTT. The process stops with trap 37, "trap handler missing: the location
        /// pointed to by the trap handler vector does not contain an ENTT instruction" (ND-05.009.4, 6.5.3). P in the message is the instruction that
        /// trapped, not the handler: 011631B moves P to the handler, and 011166B gives it back. The handler does not run.
        /// </summary>
        [Test]
        public void HandlerWithoutEntt_IsAMissingHandler()
        {
            CpuND500UC cpu = ActivatedTrapStart(out Nd3022Model nd3022, out ArrayMicroMemory mem);
            mem.Bytes[HandlerBase] = 0x0C;                  // W1 := 42, where the ENTT was
            mem.Bytes[HandlerBase + 1] = 0x2A;
            RunCycleToIdle(cpu);
            ushort[] m = nd3022.Nd100Memory;
            Assert.That(cpu.ExecCount[0x1399], Is.EqualTo(1), "011631B");
            Assert.That((m[MsgBase + 2], m[MsgBase + 9], m[MsgBase + 14]), Is.EqualTo(((ushort)3, (ushort)2, (ushort)37)));
            Assert.That(((uint)m[MsgBase + 12] << 16) | m[MsgBase + 13], Is.EqualTo(IllegalLa));
            Assert.That(cpu.Regs.X[0], Is.EqualTo(W1Seed), "the handler did not run");
        }

        /// <summary>
        /// An address trap that only the mother domain has enabled goes to the ND-100 with trap number 21, 22 or 23. Only these three have LL and HL in
        /// the message, in words 15 to 18 (011301B to 011307B).
        /// </summary>
        /// <param name="number">
        /// The trap number.
        /// </param>
        /// <param name="operation">
        /// The instruction code, W2 := or W2 =:.
        /// </param>
        /// <param name="low">
        /// LL.
        /// </param>
        /// <param name="trapping">
        /// P of the instruction that trapped.
        /// </param>
        /// <param name="saved">
        /// P to start again at.
        /// </param>
        [TestCase(21, (byte)0x0D, ProgramBase + 5, ProgramBase + 6, ProgramBase + 7)]
        [TestCase(22, (byte)0x0D, 0x1FFFu, ProgramBase, ProgramBase + 6)]
        [TestCase(23, (byte)0x21, 0x1FFFu, ProgramBase, ProgramBase + 6)]
        public void AddressTrapOfTheMother_ReportsTheLimits(int number, byte operation, uint low, uint trapping, uint saved)
        {
            CpuND500UC cpu = ActivatedTrapStart(out Nd3022Model nd3022, out ArrayMicroMemory mem);
            byte[] program = [operation, 0xC4, 0, 0, 0x20, 0, 0x03, 0x03];      // W2 := 2000H, NOOP, NOOP
            for (int i = 0; i < program.Length; i++)
            {
                mem.Bytes[ProgramBase + i] = program[i];
            }

            mem.Write(CtxBase + 80, 4, low);
            mem.Write(CtxBase + 84, 4, low + 1);
            mem.Write(CtxBase + 0x74, 4, 0);                // the traps of the domain itself
            mem.Write(CtxBase + 0x84, 4, 1u << number);     // the traps of its mother
            RunCycleToIdle(cpu);
            ushort[] m = nd3022.Nd100Memory;
            uint Word(uint at) => ((uint)m[MsgBase + at] << 16) | m[MsgBase + at + 1];
            Assert.That((m[MsgBase + 2], m[MsgBase + 9], (int)m[MsgBase + 14]), Is.EqualTo(((ushort)3, (ushort)2, number)));
            Assert.That((Word(10), Word(12)), Is.EqualTo((trapping, saved)));
            Assert.That((Word(15), Word(17)), Is.EqualTo((low, low + 1)));
        }
    }
}
