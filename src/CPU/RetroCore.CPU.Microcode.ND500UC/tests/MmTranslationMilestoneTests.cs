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
    /// MILESTONE 6: real ND-500 memory management. A REAL 3START starts a macro
    /// program whose DATA side runs with paging ON (DPROCC.PON from the context
    /// AL#17 word): the first data operand misses the TSB, the hardware latches
    /// DLADDR/DMSTS and raises S2 bit 9, the armed trap system forces the
    /// micro-trap sorter (011022), the sorter's MM triage (011126-011132)
    /// dispatches the REAL TSB-miss walker (012067+), the walker turns paging
    /// off (007606), reads the classic 16-bit capability/PST/index tables with
    /// plain memory requests, writes the TSB entry (D,DTSB) and RESTARTS the
    /// instruction - which now translates through the TSB hit and lands on the
    /// PHYSICAL page. A zero PST entry instead runs the 46B page-fault stop:
    /// TRAPN 46B with the carved record (LA @ HW 17-20, physical segment @ 21,
    /// composed status halfword @ 22).
    /// </summary>
    /// <remarks>
    /// The model and every table format are pinned in docs\TICK-MODEL.md
    /// (milestone-6 section) from NEC-01 §3.17, ND-05.009.4 ch.4 and the
    /// listing itself: 16-bit PST/index entries (bits 15-14 mode, 13-0 page),
    /// 12-bit PSN (cap &amp; 7777B), the 6+10+11 address split, PSTBASE = the
    /// LARG constant of microword 007771 (0 in this image, so the PST lives at
    /// physical 0), DIT = PSTwalk(PS from AL#17) + (dom &amp; 7)*256.
    /// </remarks>
    [TestFixture]
    public class MmTranslationMilestoneTests
    {
        private const int IdleLow = 0x120C;         // 011014B
        private const int IdleHigh = 0x1211;        // 011021B
        private const uint MsgBase = 0x40;          // message block at ND-100 word 100B

        private const ushort X5Cpu = 2;
        private const uint CtxBase = (uint)(X5Cpu + 1) * 0x100;     // (X5CPU+1)*400B

        private const uint ProgramBase = 0x600;     // physical program (IPROCC.PON = 0)

        // ── the classic MM tables (engine physical layout; PSTBASE = 0) ──
        private const uint Ps = 1;                  // process segment number
        private const uint DitPage = 2;             // DIT at page 2 (0x1000)
        private const uint Psn = 3;                 // data segment 0 -> physical segment 3
        private const uint IndexPage = 1;           // PST[3] single-index page (0x800)
        private const uint DataLaPage = 4;          // logical page 4 (LA 0x2000-0x27FF)
        private const uint DataPhysPage = 6;        // -> physical page 6 (0x3000-0x37FF)

        private const uint LoadLa = DataLaPage * 2048 + 0x20;       // logical 0x2020
        private const uint StoreLa = DataLaPage * 2048 + 0x40;      // logical 0x2040
        private const uint LoadPhys = DataPhysPage * 2048 + 0x20;   // physical 0x3020
        private const uint StorePhys = DataPhysPage * 2048 + 0x40;  // physical 0x3040
        private const uint Value = 0xCAFEBABEu;

        /// <summary>
        /// Boots to IDLE, stages the classic MM tables + a context block whose
        /// AL#17 word turns DATA paging on, stages the macro program (fetched
        /// PHYSICALLY - the instruction side keeps PON off in this slice) and
        /// the 3START message, and raises the activate.
        /// </summary>
        private static CpuND500UC ActivatedStart(byte[] program, bool mapDataPage,
            out Nd3022Model nd3022, out ArrayMicroMemory mem)
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            nd3022 = new Nd3022Model();
            cpu.IoSink = nd3022;

            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True, "init path must reach IDLE first");
            cpu.Run(10);

            mem = new ArrayMicroMemory(16 * 1024);
            cpu.Memory = mem;

            // ── the CLASSIC tables the real walker reads (16-bit entries) ──
            mem.Write(Ps * 2, 2, DitPage);                  // PST[1] = direct -> DIT page
            mem.Write(Psn * 2, 2, 0x4000u | IndexPage);     // PST[3] = single-index
            mem.Write(DitPage * 2048 + 64, 2, 0x8000u | Psn);   // DIT dom 0, DATA cap seg 0: WPM + PSN
            if (mapDataPage)
            {
                mem.Write(IndexPage * 2048 + DataLaPage * 2, 2, DataPhysPage);
            }
            // (an unmapped run leaves the index entry 0 = "zero in last-level
            // index entry" - ND-05.009.4 §4.3: zero pointer = page fault)

            // ── context block: paging config + registers ──
            mem.Write(CtxBase + 0, 4, ProgramBase);         // slot 1: P
            mem.Write(CtxBase + 16, 4, 0x11111111);         // slot 5: X#0 = W1
            // Slot 19 = AL#17: IPROCC<<24 | DPROCC<<16 | PS. DPROCC image = PON
            // (data paging on, process bits OR'd in by 011511); IPROCC = 0.
            mem.Write(CtxBase + 4 * 18, 4, (MmsChannel.ProccPon << 16) | Ps);
            // Slots 24/25 = AM#15 (main domain) / AM#14 (alternative) = 0.
            mem.Write(CtxBase + 4 * 23, 4, 0);
            mem.Write(CtxBase + 4 * 24, 4, 0);

            // ── the macro program (physical fetch) ──
            for (uint i = 0; i < program.Length; i++)
            {
                mem.Bytes[ProgramBase + i] = program[i];
            }

            // Seed the load value at the PHYSICAL home of logical 0x2020.
            mem.Write(LoadPhys, 4, Value);

            // ── the 3START message (offsets pinned by the header fetch 007615+) ──
            ushort[] m = nd3022.Nd100Memory;
            m[MsgBase + 0] = 0xFFFF;
            m[MsgBase + 1] = 0xFFFF;
            m[MsgBase + 2] = 1;                     // N5STA = 1
            m[MsgBase + 4] = X5Cpu;
            m[MsgBase + 6] = 0x13;                  // MICFU = 23B 3START
            for (uint i = 7; i < 16; i++)
            {
                m[MsgBase + i] = 0;
            }

            nd3022.Activate(MsgBase);
            cpu.Regs.S2 = 1u << 5;
            return cpu;
        }

        // Gives the logical address register as it is when the word at "watch" reads it. The microprogram makes accesses of its own after that, which change it.
        private static uint RunToIdle(CpuND500UC cpu, int watch = -1)
        {
            const int ActivateEntry = 0xF78;        // 007570B
            bool reached = false;
            for (int i = 0; i < 20 && !reached; i++)
            {
                cpu.Tick();
                reached = cpu.State.Mpc == ActivateEntry;
            }
            Assert.That(reached, Is.True, "activate never dispatched");
            uint address = 0;
            if (watch >= 0)
            {
                Assert.That(cpu.RunUntil(watch, watch, 20000), Is.True, $"{Convert.ToString(watch, 8)}B was not reached");
                address = cpu.Regs.Dmm.LAddr;
            }

            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 20000), Is.True,
                $"must run back to IDLE; parked at CS {Convert.ToString(cpu.State.Mpc, 8)}B");
            return address;
        }

        /// <summary>
        /// A page that is in the tables but has no memory behind it: the memory does not answer, the cache control board ends the wait and traps.
        /// </summary>
        /// <remarks>
        /// Cache control 5017 (print of 10 March 1981). Sheet 4: while a request waits, counter 1D counts; its top bit gives TIM, which sets TIMO
        /// (flip-flop 2H) and, as TMC, clears the request as an answer would. Sheet 6: TIMO is bit 10 of status register 1 (buffer 19B), and with TIMOE,
        /// bit 7 of control register 1 (register 4B), it gives the trap TRP (gate 3A), which leaves the board on the line of a translation fault
        /// (sheet 3, buffer 14B). The microprogram keeps bit 7 on (370B in AL#22, 007764B). Its sorter finds bit 4 of status register 0 off and takes
        /// cause 6 (011126B, 011127B to 011140B).
        /// </remarks>
        /// <param name="store">
        /// True: the program writes to the page; false: it reads from it.
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void DataPage_WithNoMemoryBehindIt_IsAMemoryTimeout(bool store)
        {
            const uint PageOutsideTheMemory = 100;      // 16 KB of memory is pages 0 to 7
            const int StatusTaken = 0x1281;             // 011201B: status registers 0 to 2 are in AL#30, AL#33 and AL#34
            byte[] program =
            {
                store ? (byte)0x20 : (byte)0x0C, 0xC4, 0x00, 0x00, 0x20, 0x20,     // W1 =: or := absolute 0x2020 (logical)
                0x00,
            };
            CpuND500UC cpu = ActivatedStart(program, mapDataPage: true, out Nd3022Model nd3022, out ArrayMicroMemory mem);
            mem.Write(IndexPage * 2048 + DataLaPage * 2, 2, PageOutsideTheMemory);
            RunToIdle(cpu, StatusTaken);

            Assert.That(cpu.ExecCount[0x1260], Is.EqualTo(1), "011140B, cause 6, ran once");
            Assert.That(cpu.ExecCount[0x1262], Is.Zero, "011142B, the cause of a translation fault, did not run");
            Assert.That(cpu.Regs.X[0], Is.EqualTo(0x11111111u), "the register kept its value");
            Assert.That(cpu.Regs.Dmm.Sts1Upper & 0x0400, Is.Zero, "011342B wrote control register 1 with bit 3 on, which clears the timeout");
        }

        /// <summary>
        /// The status registers of a channel whose memory does not answer, and what clears them (5017 sheets 4 and 6).
        /// </summary>
        /// <param name="control">
        /// The value written to control register 1 after the timeout.
        /// </param>
        /// <param name="cleared">
        /// Whether that clears the timeout.
        /// </param>
        [TestCase(0x08u, true)]
        [TestCase(0xF8u, true)]
        [TestCase(0xF0u, false)]
        public void MemoryTimeout_StaysInTheStatusUntilBlockIsCleared(uint control, bool cleared)
        {
            MmsChannel channel = new CpuND500UC(TestImage.LoadStore()).Regs.Dmm;
            Assert.That(channel.MemoryTimeout(), Is.False, "bit 7 of control register 1 is off: no trap");
            channel.Con1Write(0xF8);
            Assert.That(channel.MemoryTimeout(), Is.True, "bit 7 is on: trap");
            Assert.That(channel.Sts1 & 0x0400, Is.EqualTo(0x0400u), "bit 10 of status register 1");
            Assert.That(channel.Sts0 & 0x10, Is.Zero, "no translation fault");

            channel.Con1Write(control);
            Assert.That(channel.Sts1 & 0x0400, Is.EqualTo(cleared ? 0u : 0x0400u));
        }

        /// <summary>
        /// THE MILESTONE: `W1 := [0x2020:logical]` and `W1 =: [0x2040:logical]`
        /// run through a REAL TSB-miss walk - the load lands the value from the
        /// PHYSICAL page and the store writes to the PHYSICAL page; the second
        /// access is a TSB HIT (one walk for the shared page).
        /// </summary>
        [Test]
        public void Real3Start_DataTranslation_LoadStore_ThroughRealTsbWalk()
        {
            byte[] program =
            {
                0x0C, 0xC4, 0x00, 0x00, 0x20, 0x20,     // W1 := absolute 0x2020 (logical)
                0x20, 0xC4, 0x00, 0x00, 0x20, 0x40,     // W1 =: absolute 0x2040 (logical)
                0x00,                                   // terminator: illegal -> stop
            };
            CpuND500UC cpu = ActivatedStart(program, mapDataPage: true,
                out Nd3022Model nd3022, out ArrayMicroMemory mem);
            RunToIdle(cpu);

            // The program computed through TRANSLATED addresses.
            Assert.That(cpu.Regs.X[0], Is.EqualTo(Value), "W1 loaded from logical 0x2020 = PHYSICAL 0x3020");
            Assert.That(mem.Read(StorePhys, 4), Is.EqualTo(Value), "store landed at PHYSICAL 0x3040");
            Assert.That(mem.Read(StoreLa, 4), Is.Zero,
                "nothing landed at the LOGICAL store address - the address really translated");

            // Exactly ONE walk: both operands share logical page 4, so the
            // second access hits the TSB entry the REAL walker wrote.
            Assert.That(cpu.Regs.Dmm.TsbMisses, Is.EqualTo(1), "one TSB miss (the first operand probe)");
            Assert.That(cpu.Regs.Dmm.TsbHits, Is.GreaterThanOrEqualTo(2), "the retry + the second operand hit");
            Assert.That(cpu.Regs.Dmm.Locked, Is.False, "the walker ended the blocking (bit 3 of control register 1)");

            // The REAL walker executed: the data-walk head, the capability read,
            // the single-index sub and the TSB write word.
            Assert.That(cpu.ExecCount[0x143C], Is.GreaterThan(0), "012074: walker head (DLADDR reload)");
            Assert.That(cpu.ExecCount[0x1448], Is.GreaterThan(0), "012110: capability read");
            Assert.That(cpu.ExecCount[0x1494], Is.GreaterThan(0), "012224: single-index level");
            Assert.That(cpu.ExecCount[0x146C], Is.GreaterThan(0), "012154: D,DTSB write");

            // The stop is the NORMAL illegal-instruction stop - the MM walk left
            // no trace in the answer.
            ushort[] m = nd3022.Nd100Memory;
            Assert.That(m[MsgBase + 2], Is.EqualTo((ushort)3), "N5STA = 3 (answered at the stop)");
            Assert.That(m[MsgBase + 9], Is.EqualTo((ushort)2), "STOPR = 2");
            Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x21), "TRAPN = 41B (illegal instruction)");
            Assert.That(cpu.Regs.S2, Is.Zero, "S2 clean at IDLE");
        }

        /// <summary>
        /// The PAGE-FAULT path: the data page is NOT mapped (zero index entry),
        /// so the REAL walker faults out and the trap writer answers the carved
        /// 46B record - LA @ HW 17-20, physical segment @ 21 (cap &amp; 7777B),
        /// composed status halfword @ 22 = TRAPINF&lt;&lt;8 | subtype 2 ("zero
        /// in the last-level index entry" - the classic subtype set, TICK-MODEL
        /// milestone-6 item 11). This closes the loop with the SINTRAN-side
        /// carve of the classic 46B record.
        /// </summary>
        [Test]
        public void Real3Start_PageFault_Answers46BRecord()
        {
            byte[] program =
            {
                0x0C, 0xC4, 0x00, 0x00, 0x20, 0x20,     // W1 := absolute 0x2020 - UNMAPPED
                0x00,
            };
            CpuND500UC cpu = ActivatedStart(program, mapDataPage: false,
                out Nd3022Model nd3022, out ArrayMicroMemory mem);
            uint address = RunToIdle(cpu, 0x143C);          // 012074B, A,XD,DLADDR

            ushort[] m = nd3022.Nd100Memory;
            Assert.That(m[MsgBase + 2], Is.EqualTo((ushort)3), "N5STA = 3 - the stop is answered in place");
            Assert.That(m[MsgBase + 9], Is.EqualTo((ushort)2), "STOPR (HW 11B) = 2, stop-on-trap");
            Assert.That(((uint)m[MsgBase + 10] << 16) | m[MsgBase + 11], Is.EqualTo(ProgramBase),
                "restart P (HW 12B-13B) = the faulted instruction's start");
            Assert.That(((uint)m[MsgBase + 12] << 16) | m[MsgBase + 13], Is.EqualTo(ProgramBase),
                "P (HW 14B-15B) = same - the instruction never completed");
            Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x26), "TRAPN (HW 16B) = 46B PAGE FAULT");

            // The classic 46B fault parameters (carve: LA @ 17-20, phys seg @ 21
            // 12-bit, composed status halfword @ 22).
            Assert.That(((uint)m[MsgBase + 15] << 16) | m[MsgBase + 16], Is.EqualTo(LoadLa),
                "fault LA (HW 17B-20B) = the unmapped LOGICAL address");
            Assert.That(m[MsgBase + 17], Is.EqualTo((ushort)Psn),
                "physical segment (HW 21B) = the capability's PSN (cap & 7777B)");
            // Composed status: TRAPINF << 8, OR the walker's subtype 2 = zero LAST-LEVEL index
            // entry. TRAPINF bit 0 is EOP (5109 sheet 6), and the word that failed is 011401B, JMPMAP
            // with PRF,PCONT, so it is 0. This read 0x0102 while bit 0 was taken for "data trap pending". The stopped word is the entry of the
            // load, 000002B, which has EOP (bit 4); bits 2 and 6 are active low and rest on one.
            Assert.That(m[MsgBase + 18], Is.EqualTo((ushort)0x5402),
                "composed status (HW 22B) = TRAPINF<<8 | subtype 2 (zero last-level index entry)");

            // The register never loaded (still the context-staged value) and the
            // process is parked restartable.
            Assert.That(cpu.Regs.X[0], Is.EqualTo(0x11111111u), "W1 untouched (context value) - the load never completed");
            Assert.That(address, Is.EqualTo(LoadLa), "DLADDR latched the fault LA");
            Assert.That(cpu.Regs.S2, Is.Zero, "S2 clean at IDLE");
        }

        /// <summary>
        /// A ZERO CAPABILITY (segment not in the domain) does NOT take the 46B
        /// page-fault path: the walker's 012112 zero test routes to the 011146
        /// protect-violation-class arm (subtype 22B). The record's TRAPN is
        /// pinned by observation here (the walker path is real; the class arm
        /// is the general trap writer).
        /// </summary>
        [Test]
        public void Real3Start_ZeroCapability_IsNotAPageFault()
        {
            byte[] program =
            {
                // Data segment 1 (LA 0x08002020) - its capability is 0.
                0x0C, 0xC4, 0x08, 0x00, 0x20, 0x20,
                0x00,
            };
            CpuND500UC cpu = ActivatedStart(program, mapDataPage: true,
                out Nd3022Model nd3022, out ArrayMicroMemory mem);
            RunToIdle(cpu);

            ushort[] m = nd3022.Nd100Memory;
            Assert.That(m[MsgBase + 2], Is.EqualTo((ushort)3), "answered");
            Assert.That(m[MsgBase + 9], Is.EqualTo((ushort)2), "STOPR = 2");
            TestContext.Out.WriteLine(
                $"zero-capability stop: TRAPN={Convert.ToString(m[MsgBase + 14], 8)}B "
                + $"record hw17-22: {m[MsgBase + 15]:X4} {m[MsgBase + 16]:X4} {m[MsgBase + 17]:X4} {m[MsgBase + 18]:X4}");
            // OBSERVED (execution-pinned): the zero-capability arm (012112 ->
            // subtype 22B -> 011146) answers TRAPN 44B - the "failure" class
            // whose 7-slot record starts with the fault LA. Consistent with the
            // SINTRAN carve: the monitor's trap-stop builder special-cases the
            // {44B,46B,51B} group as carrying fault parameters, and 46B is
            // reserved for the page-fault (swappable) case.
            Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x24),
                "a zero capability is the 44B failure-class stop, NOT the 46B page fault "
                + "(microcode: 012112 -> subtype 22B -> the 011146 arm)");
            Assert.That(cpu.Regs.X[0], Is.EqualTo(0x11111111u), "W1 untouched (context value)");
        }

        /// <summary>
        /// Message functions 10B and 11B, read and write of the logical data memory of a process (guide ND-05.012.01, 13.5 and 13.6), go through the address
        /// tables of the process. When a page is missing half way, the message is answered with status 4, error return, and has the page fault in it. When the
        /// page is there and the same message comes again, it is done from the start.
        /// </summary>
        /// <remarks>
        /// 012434B finds "a message is being handled" (bit 1 of AL#10, set by 007615B), so the fault does not stop the process as in <see cref="Real3Start_PageFault_Answers46BRecord"/>:
        /// 012447B to 012450B put the record at word 16B of the message (14B after the status word, whose address is in AM#12) and status 4 in AL#25. The record is the number of the trap (011300B), the address (011314B), the
        /// physical segment (011315B) and the status word of the walk (011316B).
        /// </remarks>
        /// <param name="function">
        /// The function value: 10B or 11B.
        /// </param>
        [TestCase((ushort)8)]
        [TestCase((ushort)9)]
        public void DataMemoryMessage_WithAMissingPage_IsAnErrorReturn(ushort function)
        {
            const uint Buffer = 0x0100;                                     // word address in the ND-100
            const uint Address = (DataLaPage + 1) * 2048 - 8;               // 8 bytes in page 4, 8 bytes in page 5
            const uint NextPhysPage = 7;
            CpuND500UC cpu = ActivatedStart([0x00], mapDataPage: true, out Nd3022Model nd3022, out ArrayMicroMemory mem);
            RunToIdle(cpu);

            bool read = function == 8;
            ushort[] m = nd3022.Nd100Memory;
            for (uint i = 0; i < 8; i++)
            {
                m[Buffer + i] = (ushort)(read ? 0x5555 : 0xC0C1 + 0x0202 * i);
                mem.Write(DataPhysPage * 2048 + 2040 + i, 1, read ? 0xC0 + i : 0x55);
                mem.Write(NextPhysPage * 2048 + i, 1, read ? 0xC8 + i : 0x55);
            }

            Send();
            Assert.That(m[MsgBase + 2], Is.EqualTo((ushort)4), "error return");
            Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x26), "46B, page fault");
            Assert.That(((uint)m[MsgBase + 15] << 16) | m[MsgBase + 16], Is.EqualTo((DataLaPage + 1) * 2048), "the address that failed");
            Assert.That(m[MsgBase + 17], Is.EqualTo((ushort)Psn), "the physical segment");
            Assert.That(m[MsgBase + 18] & 0xFF, Is.EqualTo(2), "zero in the last index entry");
            Assert.That(Copied(), Is.EqualTo("C0C1C2C3C4C5C6C7" + "5555555555555555"), "what came before the missing page");

            mem.Write(IndexPage * 2048 + (DataLaPage + 1) * 2, 2, NextPhysPage);
            Send();
            Assert.That(m[MsgBase + 2], Is.EqualTo((ushort)3), "answered");
            Assert.That(Copied(), Is.EqualTo("C0C1C2C3C4C5C6C7" + "C8C9CACBCCCDCECF"));

            void Send()
            {
                ushort[] words = [1, 0, X5Cpu, 0, function, 0, (ushort)Address, 0, (ushort)Buffer, 16, 0, 0, 0, 0, 0, 0, 0];
                words.CopyTo(m, MsgBase + 2);
                nd3022.Activate(MsgBase);
                cpu.Regs.S2 = 1u << 5;
                RunToIdle(cpu);
            }

            string Copied()
            {
                string text = "";
                for (uint i = 0; i < 16; i++)
                {
                    uint value = read ? (uint)(m[Buffer + i / 2] >> (i % 2 == 0 ? 8 : 0)) & 0xFF
                        : mem.Read(i < 8 ? DataPhysPage * 2048 + 2040 + i : NextPhysPage * 2048 + i - 8, 1);
                    text += value.ToString("X2");
                }

                return text;
            }
        }

        /// <summary>
        /// Trace summary of the translated run - the walker word list for the
        /// TICK-MODEL doc.
        /// </summary>
        [Test]
        public void MmWalk_Trace_Summary()
        {
            byte[] program =
            {
                0x0C, 0xC4, 0x00, 0x00, 0x20, 0x20,
                0x00,
            };
            CpuND500UC cpu = ActivatedStart(program, mapDataPage: true, out _, out _);
            long before = cpu.TickCount;
            RunToIdle(cpu);

            int distinct = 0;
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int a = 0; a < ControlStore.WordCount; a++)
            {
                if (cpu.ExecCount[a] > 0 && a >= 0x1400 && a <= 0x14FF)
                {
                    distinct++;
                    sb.Append(Convert.ToString(a, 8)).Append(' ');
                }
            }
            TestContext.Out.WriteLine(
                $"translated 3START ticks: {cpu.TickCount - before}; walker words (012000-012377) executed: {distinct}");
            TestContext.Out.WriteLine(sb.ToString());
            Assert.That(distinct, Is.GreaterThan(20), "the real walker is dozens of words");
        }

        /// <summary>
        /// The ND-100 stops the processor at each microword of a program, also while the data of the next instruction is missing in the translation
        /// buffer: P and the registers belong to the same instruction every time.
        /// </summary>
        /// <remarks>
        /// The data fault of the next instruction, met in a word with PRF,EOP, when that instruction ends in its first word: 011113B and 011114B take
        /// saved P, but P when a request from outside came one word earlier (bit 6 of TRAPINF) and the process switch is on (011116B).
        /// </remarks>
        [Test]
        public void Terminate_AtEachWord_LeavesPWithItsRegisters()
        {
            const int ProcessStarts = 0x1300;           // 011400B
            const int PAsItIs = 0x124E;                 // 011116B
            byte[] program =
            [
                0x0C, 0x01,                             // W1 := 1
                0x54, 0x02,                             // W1 + 2
                0x0D, 0xC4, 0x00, 0x00, 0x20, 0x20,     // W2 := absolute 0x2020 (logical)
                0x54, 0x05,                             // W1 + 5
                0x00,
            ];
            int requestAndFault = 0;
            HashSet<uint> places = [];
            for (int words = 0; words < 176; words++)
            {
                CpuND500UC cpu = ActivatedStart(program, mapDataPage: true, out Nd3022Model nd3022, out _);
                Assert.That(cpu.RunUntil(ProcessStarts, ProcessStarts, 3000), Is.True);
                for (int i = 0; i < words; i++)
                {
                    cpu.Tick();
                }

                cpu.Regs.S2 |= 1u << 6;
                Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 20000), Is.True);

                (uint, uint) expected = (cpu.Regs.P - ProgramBase) switch
                {
                    0 => (0x11111111u, 0u),
                    2 => (1u, 0u),
                    4 => (3u, 0u),
                    10 => (3u, Value),
                    12 => (8u, Value),
                    _ => throw new AssertionException($"P = {cpu.Regs.P:X} after {words} words"),
                };
                Assert.That((cpu.Regs.X[0], cpu.Regs.X[1]), Is.EqualTo(expected), $"P = {cpu.Regs.P:X} after {words} words");
                Assert.That(nd3022.Nd100Memory[MsgBase + 2], Is.EqualTo((ushort)2), "the message is not answered");
                places.Add(cpu.Regs.P);
                requestAndFault += cpu.ExecCount[PAsItIs];
            }

            Assert.That(places, Has.Count.EqualTo(5), "a stop at each instruction");
            Assert.That(requestAndFault, Is.GreaterThan(0), "011116B ran");
        }
    }
}
