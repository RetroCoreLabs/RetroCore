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
    /// The LADDR family takes an ADDRESS, so it must NOT page-fault on a
    /// non-resident operand page (2026-08-18).
    /// </summary>
    /// <remarks>
    /// <para>Authority: the carved entries 000442B-000450B are the whole
    /// instruction -
    /// <c>000442/ ALU,ADIR A,XD,DLADDR D,AM#20 COND,DATOP JMP SET SLOW2 W,PMEM 2774,0</c>
    /// - they read the DMM's latched logical address and issue NO memory
    /// request. ND-05.009.4 §15.4: "The address of the operand is loaded into
    /// the specified register. Registers and constants have no address in
    /// memory and are illegal as operands" - non-resident is not among the
    /// illegal cases.</para>
    /// <para>WHY IT MATTERS - measured on a real SINTRAN III VSX/500 L boot
    /// with the real CONT-STORE-10611: the swapper's cold-start work order
    /// (fn 5, MSWIN) runs
    /// <c>08007B0E: W1 := 0003E79C</c> then
    /// <c>08007B14: BY1 LADDR 08038000(I1)</c> - both operands are inline
    /// CONSTANTS in the swapper's own code - so the effective address is
    /// data segment 1 : 0x7679C, a page SINTRAN's own tables leave unmapped.
    /// The engine's blanket decode-time operand probe translated it and raised
    /// a 46B page fault, SINTRAN's TRAPDECODER declared "FATAL ERROR, PAGE
    /// FAULT IN SWAPPER" and the console printed "The Swapper stopped".
    /// A real machine that faulted there could never have booted.</para>
    /// <para>The fixture is the milestone-6 MM setup (see
    /// <c>MmTranslationMilestoneTests</c>): a REAL 3START whose context AL#17
    /// word turns DATA paging on, the classic 16-bit capability/PST/index
    /// tables in physical memory, and the data page DELIBERATELY left
    /// unmapped (zero last-level index entry).</para>
    /// </remarks>
    [TestFixture]
    public sealed class LaddrAddressOnlyTests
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

        /// <summary>The UNMAPPED logical operand address every case below names.</summary>
        private const uint UnmappedLa = DataLaPage * 2048 + 0x20;   // logical 0x2020

        /// <summary>
        /// Boots to IDLE, stages the classic MM tables + a context block whose
        /// AL#17 word turns DATA paging on, stages the macro program (fetched
        /// PHYSICALLY - the instruction side keeps PON off here) and the 3START
        /// message, and raises the activate. The data page is NEVER mapped.
        /// </summary>
        private static CpuND500UC ActivatedStartUnmapped(byte[] program, out Nd3022Model nd3022)
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            nd3022 = new Nd3022Model();
            cpu.IoSink = nd3022;

            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True, "init path must reach IDLE first");
            cpu.Run(10);

            ArrayMicroMemory mem = new ArrayMicroMemory(16 * 1024);
            cpu.Memory = mem;

            mem.Write(Ps * 2, 2, DitPage);                      // PST[1] = direct -> DIT page
            mem.Write(Psn * 2, 2, 0x4000u | IndexPage);         // PST[3] = single-index
            mem.Write(DitPage * 2048 + 64, 2, 0x8000u | Psn);   // DIT dom 0, DATA cap seg 0: WPM + PSN
            // The last-level index entry for logical page 4 stays ZERO: the page
            // is not resident. A real operand READ here faults 46B subtype 2
            // (MmTranslationMilestoneTests.Real3Start_PageFault_Answers46BRecord).

            mem.Write(CtxBase + 0, 4, ProgramBase);             // slot 1: P
            mem.Write(CtxBase + 16, 4, 0x11111111);             // slot 5: X#0 = W1/I1
            mem.Write(CtxBase + 4 * 18, 4, (MmsChannel.ProccPon << 16) | Ps);   // AL#17: DPROCC image = PON
            mem.Write(CtxBase + 4 * 23, 4, 0);                  // AM#15 main domain
            mem.Write(CtxBase + 4 * 24, 4, 0);                  // AM#14 alternative domain

            for (uint i = 0; i < program.Length; i++)
            {
                mem.Bytes[ProgramBase + i] = program[i];
            }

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
        /// The exact shape that killed the real swapper: a BYTE LADDR
        /// (177044B -&gt; entry 000442B) whose operand sits on an UNMAPPED page.
        /// The address must land in I1 and NOTHING must fault.
        /// </summary>
        [Test]
        public void ByLaddr_OnUnmappedPage_TakesTheAddressWithoutFaulting()
        {
            byte[] program =
            {
                0xFE, 0x24, 0xC4, 0x00, 0x00, 0x20, 0x20,   // BY1 LADDR absolute 0x2020 (UNMAPPED)
                0x00,                                       // terminator: illegal -> stop
            };
            CpuND500UC cpu = ActivatedStartUnmapped(program, out Nd3022Model nd3022);
            uint address = RunToIdle(cpu, 0x122);           // 000442B, A,XD,DLADDR

            Assert.That(cpu.Regs.X[0], Is.EqualTo(UnmappedLa),
                "I1 := addr(operand) - ND-05.009.4 §15.4 addr(<operand>) -> Rn");
            Assert.That(address, Is.EqualTo(UnmappedLa),
                "DLADDR latched the presented EA - entry 000442B reads it back through A,XD,DLADDR");
            Assert.That(cpu.Regs.Dmm.AddressOnlyPresents, Is.GreaterThanOrEqualTo(1),
                "the operand was PRESENTED, not probed");
            Assert.That(cpu.Regs.Dmm.TsbMisses, Is.Zero, "no translation was requested, so no TSB miss");
            Assert.That(cpu.Regs.Dmm.Locked, Is.False, "the channel must not be locked by a LADDR");

            // The stop is the ordinary illegal-instruction stop at the
            // terminator - NOT a 46B page fault.
            ushort[] m = nd3022.Nd100Memory;
            Assert.That(m[MsgBase + 9], Is.EqualTo((ushort)2), "STOPR = 2 (stop on trap)");
            Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x21),
                "TRAPN = 41B illegal instruction (the terminator), NOT 46B page fault");
        }

        /// <summary>
        /// The W form through the EXPLICIT-register entries (176474B -&gt;
        /// 000443B) - a different entry, same rule.
        /// </summary>
        [Test]
        public void WLaddr_OnUnmappedPage_TakesTheAddressWithoutFaulting()
        {
            byte[] program =
            {
                0xFD, 0x3C, 0xC4, 0x00, 0x00, 0x20, 0x20,   // W1 LADDR absolute 0x2020 (UNMAPPED)
                0x00,
            };
            CpuND500UC cpu = ActivatedStartUnmapped(program, out Nd3022Model nd3022);
            RunToIdle(cpu);

            Assert.That(cpu.Regs.X[0], Is.EqualTo(UnmappedLa), "W1 := addr(operand)");
            Assert.That(cpu.Regs.Dmm.TsbMisses, Is.Zero, "no TSB miss");
            ushort[] m = nd3022.Nd100Memory;
            Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x21), "TRAPN = 41B, not 46B");
        }

        /// <summary>
        /// RLADDR (276B -&gt; entry 000447B) and BLADDR (176543B -&gt; 000450B)
        /// are the same family and must behave the same way.
        /// </summary>
        [Test]
        public void RladdrAndBladdr_OnUnmappedPage_TakeTheAddressWithoutFaulting()
        {
            byte[] program =
            {
                0xBE, 0xC4, 0x00, 0x00, 0x20, 0x20,         // W RLADDR absolute 0x2020 -> R
                0xFD, 0x63, 0xC4, 0x00, 0x00, 0x20, 0x20,   // W BLADDR absolute 0x2020 -> B
                0x00,
            };
            CpuND500UC cpu = ActivatedStartUnmapped(program, out Nd3022Model nd3022);
            RunToIdle(cpu);

            Assert.That(cpu.Regs.R, Is.EqualTo(UnmappedLa), "R := addr(operand)");
            Assert.That(cpu.Regs.B, Is.EqualTo(UnmappedLa), "B := addr(operand)");
            Assert.That(cpu.Regs.Dmm.TsbMisses, Is.Zero, "no TSB miss");
            ushort[] m = nd3022.Nd100Memory;
            Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x21), "TRAPN = 41B, not 46B");
        }

        /// <summary>
        /// THE CONTROL: a real LOAD of the SAME unmapped address still walks and
        /// still faults 46B. The fix must not have disarmed ordinary paging.
        /// </summary>
        [Test]
        public void PlainLoad_OnTheSameUnmappedPage_StillPageFaults()
        {
            byte[] program =
            {
                0x0C, 0xC4, 0x00, 0x00, 0x20, 0x20,         // W1 := absolute 0x2020 (UNMAPPED)
                0x00,
            };
            CpuND500UC cpu = ActivatedStartUnmapped(program, out Nd3022Model nd3022);
            RunToIdle(cpu);

            ushort[] m = nd3022.Nd100Memory;
            Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x26), "TRAPN = 46B PAGE FAULT");
            Assert.That(((uint)m[MsgBase + 15] << 16) | m[MsgBase + 16], Is.EqualTo(UnmappedLa),
                "fault LA = the unmapped logical address");
            Assert.That(cpu.Regs.Dmm.TsbMisses, Is.GreaterThanOrEqualTo(1), "the walk really ran");
        }
    }
}
