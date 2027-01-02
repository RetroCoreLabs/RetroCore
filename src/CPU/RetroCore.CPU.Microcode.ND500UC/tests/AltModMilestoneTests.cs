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
    /// MILESTONE 6b: ALT-mode (alternative domain) memory requests.
    /// </summary>
    /// <remarks>
    /// <para><b>The pinned model:</b> ALTMOD = "SELECT BIT 1 IN MEMORY MODUS"
    /// (Appendix A token table) / "SELECT APT/PTI ACCORDING TO FIRST OPERAND"
    /// (guide ch.16). MMOD bit 0 = "Alternative address area (default)", bit 1
    /// = "Alternative address area selected by AIMMOD" (NEC-01 §3.17.5). So a
    /// memory request consults MMOD bit 0 by default and bit 1 when the
    /// microword carries ALTMOD; a set bit makes the request ALT-mode: the TSB
    /// tag/hash use the ALTERNATIVE domain register (ADOM = AM#14's home,
    /// NEC-01 §3.17.8.10) and a fault records DMSTS.PAMT = 0.</para>
    /// <para><b>The walker's ALT arm is real microcode</b> (012077 reads
    /// DMSTS.PAMT, 012100 branches, 012102-012104: domain := AM#14, DDOMR :=
    /// AM#14, capability-table select bit): the re-pointed DDOMR is WHY the
    /// walker's normal-mode probe/TSB-write land on the ALT request's slot,
    /// and the tail restores DDOMR := AM#15 (012160). The ALT capability is
    /// read at DIT(alt dom) + 200000B + seg*2 (+100B data) - the 200000B comes
    /// from 012104's BM#17 OR doubled at 012105, read off the listing.</para>
    /// <para><b>Honesty note:</b> NO word in CONT-STORE-10611 carries the
    /// ALTMOD bit (bit 97) - grep verified - and no executed real path sets
    /// MMOD bits 0-1, so the SELECTION rule is INFERRED (item 42) and pinned
    /// here: the ALTMOD bit itself with synthetic words, the ALT translation +
    /// the real walker ALT arm with a full 3START run under MMOD bit 0.</para>
    /// </remarks>
    [TestFixture]
    public class AltModMilestoneTests
    {
        private const int IdleLow = 0x120C;         // 011014B
        private const int IdleHigh = 0x1211;        // 011021B
        private const uint MsgBase = 0x40;
        private const ushort X5Cpu = 2;
        private const uint CtxBase = (uint)(X5Cpu + 1) * 0x100;
        private const uint ProgramBase = 0x600;

        // ── classic tables: PST at 0, DIT page 2. Main domain 0 leaves data
        // seg 0 UNMAPPED (cap 0); alternative domain 1 maps it. ──
        private const uint Ps = 1;
        private const uint DitPage = 2;
        private const uint AltDom = 1;
        private const uint AltPsn = 5;
        private const uint AltIndexPage = 3;        // 0x1800
        private const uint DataLaPage = 4;
        private const uint AltPhysPage = 8;         // 0x4000

        private const uint LoadLa = DataLaPage * 2048 + 0x20;           // logical 0x2020
        private const uint AltLoadPhys = AltPhysPage * 2048 + 0x20;     // ALT physical 0x4020
        private const uint AltValue = 0xA17A17A1u;

        // DIT of domain 1 = DitPage*2048 + (dom & 7)*256 (sub 012025).
        private const uint AltDit = DitPage * 2048 + AltDom * 256;      // 0x1100
        // ALT DATA capability address = DIT + 200000B + seg*2 + 100B
        // (012104 BM#17 OR into the segment, doubled at 012105; BM#6 = 100B
        // data-table offset at 012107).
        private const uint AltCapAddr = AltDit + 0x10000 + 0 * 2 + 64;  // 0x11140

        /// <summary>
        /// Stages a translated 3START whose ALTERNATIVE domain (AM#14 = 1) maps
        /// data segment 0; the MAIN domain's capability is zero. The ALT
        /// capability carries WPM (bit 15) and, per <paramref name="paramPermit"/>,
        /// PAC (bit 14, parameter access - the permit an ALT access needs).
        /// </summary>
        private static CpuND500UC ActivatedStart(byte[] program, bool paramPermit,
            out Nd3022Model nd3022, out ArrayMicroMemory mem)
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            nd3022 = new Nd3022Model();
            cpu.IoSink = nd3022;

            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True, "init path must reach IDLE first");
            cpu.Run(10);

            mem = new ArrayMicroMemory(128 * 1024);         // the ALT cap table sits at DIT + 200000B
            cpu.Memory = mem;

            mem.Write(Ps * 2, 2, DitPage);                  // PST[1] = direct -> DIT page (both domains)
            mem.Write(AltPsn * 2, 2, 0x4000u | AltIndexPage);   // PST[5] = single-index
            // Main domain 0: data cap for seg 0 stays 0 (segment absent).
            // Alternative domain 1: ALT data capability.
            uint cap = 0x8000u | (paramPermit ? 0x4000u : 0u) | AltPsn;
            mem.Write(AltCapAddr, 2, cap);
            mem.Write(AltIndexPage * 2048 + DataLaPage * 2, 2, AltPhysPage);

            mem.Write(CtxBase + 0, 4, ProgramBase);         // slot 1: P
            mem.Write(CtxBase + 16, 4, 0x11111111);         // slot 5: X#0
            mem.Write(CtxBase + 4 * 18, 4, (MmsChannel.ProccPon << 16) | Ps);   // AL#17: data paging on
            mem.Write(CtxBase + 4 * 23, 4, 0);              // AM#15: main domain 0
            mem.Write(CtxBase + 4 * 24, 4, AltDom);         // AM#14: ALTERNATIVE domain 1

            for (uint i = 0; i < program.Length; i++)
            {
                mem.Bytes[ProgramBase + i] = program[i];
            }
            mem.Write(AltLoadPhys, 4, AltValue);

            ushort[] m = nd3022.Nd100Memory;
            m[MsgBase + 0] = 0xFFFF;
            m[MsgBase + 1] = 0xFFFF;
            m[MsgBase + 2] = 1;
            m[MsgBase + 4] = X5Cpu;
            m[MsgBase + 6] = 0x13;                  // MICFU = 23B 3START
            for (uint i = 7; i < 32; i++)
            {
                m[MsgBase + i] = 0;
            }

            nd3022.Activate(MsgBase);
            cpu.Regs.S2 = 1u << 5;
            return cpu;
        }

        /// <summary>
        /// Runs the activate + start path, then pauses right BEFORE the
        /// PRF,START word (011400) and sets MMOD bit 0 - "alternative address
        /// area (default)" - so every data-operand presentation of the macro
        /// program is ALT-mode. (No real microcode path sets the bit; this is
        /// the test's injection point for the INFERRED item-42 selection.)
        /// </summary>
        private static void RunToIdleWithAltDefault(CpuND500UC cpu)
        {
            const int ActivateEntry = 0xF78;        // 007570B
            const int PrfStartWord = 0x1300;        // 011400B
            bool reached = false;
            for (int i = 0; i < 20 && !reached; i++)
            {
                cpu.Tick();
                reached = cpu.State.Mpc == ActivateEntry;
            }
            Assert.That(reached, Is.True, "activate never dispatched");
            Assert.That(cpu.RunUntil(PrfStartWord, PrfStartWord, 2000), Is.True,
                "start path must reach the PRF,START word 011400");
            // HOLD the bit across ticks: the REAL restart tail clears MMOD
            // (the 012544-012557 chain writes MMOD := 0 - observed when a
            // single poke lost its ALT-ness after the walk's instruction
            // restart), so a per-request ALT selection cannot be a sticky
            // MMOD poke. On real hardware the decode re-derives it from the
            // operand's ALT prefix (AIMMOD) at every PRF,START; holding the
            // bit here models exactly that persistent ALT-prefixed operand.
            bool idle = false;
            for (int i = 0; i < 20000 && !idle; i++)
            {
                cpu.Regs.Mmod |= 1;                 // MMOD bit 0: default area = ALT
                cpu.Tick();
                idle = cpu.State.Mpc >= IdleLow && cpu.State.Mpc <= IdleHigh;
            }
            Assert.That(idle, Is.True,
                $"must run back to IDLE; parked at CS {Convert.ToString(cpu.State.Mpc, 8)}B");
        }

        /// <summary>
        /// THE MILESTONE: an ALT-mode load misses the TSB, the REAL walker takes
        /// its ALT arm (012102-012104: domain := AM#14, DDOMR re-pointed), reads
        /// the ALT capability table, maps the page and restarts - the value
        /// arrives from the ALTERNATIVE domain's physical page even though the
        /// MAIN domain has no capability for the segment at all.
        /// </summary>
        [Test]
        public void Real3Start_AltDefault_LoadThroughRealWalkerAltArm()
        {
            byte[] program =
            {
                0x0C, 0xC4, 0x00, 0x00, 0x20, 0x20,     // W1 := absolute 0x2020 (ALT via MMOD bit 0)
                0x00,
            };
            CpuND500UC cpu = ActivatedStart(program, paramPermit: true,
                out Nd3022Model nd3022, out ArrayMicroMemory mem);
            RunToIdleWithAltDefault(cpu);

            TestContext.Out.WriteLine(
                $"DIAG: TRAPN={Convert.ToString(nd3022.Nd100Memory[MsgBase + 14], 8)}B "
                + $"misses={cpu.Regs.Dmm.TsbMisses} hits={cpu.Regs.Dmm.TsbHits} prot={cpu.Regs.Dmm.ProtectFaults} "
                + $"altArm102={cpu.ExecCount[0x1442]} 103={cpu.ExecCount[0x1443]} 104={cpu.ExecCount[0x1444]} main101={cpu.ExecCount[0x1441]} "
                + $"zeroCap12405={cpu.ExecCount[0x1505]} dtsb12154={cpu.ExecCount[0x146C]} "
                + $"Domr={cpu.Regs.Dmm.Domr} Adom={cpu.Regs.Dmm.Adom} Cseg={cpu.Regs.Dmm.Cseg:X2} Mmod={cpu.Regs.Mmod:X} "
                + $"rec: {nd3022.Nd100Memory[MsgBase + 15]:X4} {nd3022.Nd100Memory[MsgBase + 16]:X4} "
                + $"{nd3022.Nd100Memory[MsgBase + 17]:X4} {nd3022.Nd100Memory[MsgBase + 18]:X4} "
                + $"{nd3022.Nd100Memory[MsgBase + 23]:X4} {nd3022.Nd100Memory[MsgBase + 24]:X4} {nd3022.Nd100Memory[MsgBase + 25]:X4}");

            Assert.That(cpu.Regs.X[0], Is.EqualTo(AltValue),
                "W1 loaded from the ALTERNATIVE domain's physical page - the main domain has NO capability");
            Assert.That(cpu.Regs.Dmm.TsbMisses, Is.EqualTo(1), "one ALT TSB miss -> one real walk");
            Assert.That(cpu.Regs.Dmm.ProtectFaults, Is.Zero, "PAC permitted - no ALTPV");

            // The REAL walker's ALT arm executed; the main-domain arm did not.
            Assert.That(cpu.ExecCount[0x1442], Is.GreaterThan(0), "012102: ALT arm - domain := AM#14");
            Assert.That(cpu.ExecCount[0x1443], Is.GreaterThan(0), "012103: DDOMR := AM#14 (re-point for the probe)");
            Assert.That(cpu.ExecCount[0x1444], Is.GreaterThan(0), "012104: ALT capability-table select");
            Assert.That(cpu.ExecCount[0x1441], Is.Zero, "012101 (main-domain arm) NOT taken");

            // The walk tail restored the MAIN domain register (012160).
            Assert.That(cpu.Regs.Dmm.Domr, Is.EqualTo(0u), "DDOMR restored to AM#15 (main domain)");
            Assert.That(cpu.Regs.Dmm.Adom, Is.EqualTo(AltDom), "DADOM = the alternative domain");

            // Clean run: normal illegal-instruction stop.
            Assert.That(nd3022.Nd100Memory[MsgBase + 14], Is.EqualTo((ushort)0x21), "TRAPN 41B (terminator)");
        }

        /// <summary>
        /// ALT PROTECT: the ALT capability WITHOUT parameter access (PAC, bit
        /// 14) lets the walk complete but the retried ALT access faults ALTPV
        /// (DMSTS bit 9, NEC-01 §3.17.8.2) - no TSEF, so the sorter takes the
        /// same 011142 -&gt; 011146 protect-class route as WRPV and answers
        /// TRAPN 44B (PV: "set ... when an ALT or WRITE protection is
        /// violated", ND-05.020.01).
        /// </summary>
        [Test]
        public void Real3Start_AltWithoutParamAccess_Answers44B()
        {
            byte[] program =
            {
                0x0C, 0xC4, 0x00, 0x00, 0x20, 0x20,
                0x00,
            };
            CpuND500UC cpu = ActivatedStart(program, paramPermit: false,
                out Nd3022Model nd3022, out ArrayMicroMemory mem);
            RunToIdleWithAltDefault(cpu);

            Assert.That(cpu.Regs.X[0], Is.EqualTo(0x11111111u), "W1 untouched - the ALT load never completed");
            Assert.That(cpu.Regs.Dmm.TsbMisses, Is.EqualTo(1), "the walk ran");
            Assert.That(cpu.Regs.Dmm.ProtectFaults, Is.EqualTo(1), "the retry faulted ALTPV");
            Assert.That(cpu.ExecCount[0x1442], Is.GreaterThan(0), "the ALT arm walked the tables");
            Assert.That(cpu.ExecCount[0x1262], Is.GreaterThan(0), "011142: protect-class subtype word");

            ushort[] m = nd3022.Nd100Memory;
            Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x24), "TRAPN 44B (PV)");
            Assert.That(((uint)m[MsgBase + 17] << 16) | m[MsgBase + 18], Is.EqualTo(LoadLa),
                "hw 21-22 = DLADDR = the ALT access's logical address");
            // DMSTS: PAMT=0 (ALT mode!) | NEWS 0x80 | MWTR 0x100 | ALTPV 0x200 | PQN 0x800.
            Assert.That(((uint)m[MsgBase + 23] << 16) | m[MsgBase + 24], Is.EqualTo(0xB80u),
                "hw 27-30 = DMSTS with ALTPV set, PAMT = 0 (ALT), no TSEF");
        }

        // ─────────────── the ALTMOD microword bit (synthetic) ───────────────

        private const int ScratchCs = 0x1F00;

        private static void Compose(ControlStore cs, int address, params (MicroField Field, ulong Value)[] fields)
        {
            ulong hi = 0;
            ulong mid = 0;
            ushort arg = 0;
            for (int i = 0; i < fields.Length; i++)
            {
                Bits144.Insert(ref hi, ref mid, ref arg, fields[i].Field.HighBit, fields[i].Field.LowBit, fields[i].Value);
            }
            cs.WriteWord(address, hi, mid, arg);
        }

        /// <summary>Composes a plain `MEM,RD4 PASSAA AA,EA1 W,MEM NEXT` word,
        /// optionally with the ALTMOD bit (bit 97).</summary>
        private static void ComposeRead(ControlStore cs, int address, bool altMod)
        {
            if (altMod)
            {
                Compose(cs, address,
                    (MicroFields.AaCtl, 4),                 // PASSAA
                    (MicroFields.Aa, 1),                    // AA,EA1
                    (MicroFields.MemRq, 1),
                    (MicroFields.MemNby, 3),
                    (MicroFields.AltMod, 1),
                    (MicroFields.Wait, 6),                  // W,MEM
                    (MicroFields.SeqTrue, (ulong)Sequencer.CodeNext));
            }
            else
            {
                Compose(cs, address,
                    (MicroFields.AaCtl, 4),
                    (MicroFields.Aa, 1),
                    (MicroFields.MemRq, 1),
                    (MicroFields.MemNby, 3),
                    (MicroFields.Wait, 6),
                    (MicroFields.SeqTrue, (ulong)Sequencer.CodeNext));
            }
        }

        /// <summary>
        /// The ALTMOD SELECTION MATRIX with synthetic words (no real word
        /// carries bit 97 - grep-verified): a plain request follows MMOD bit 0,
        /// an ALTMOD request follows MMOD bit 1; the ALT side of the TSB is a
        /// different entry (ADOM tag) mapping to a different physical page.
        /// </summary>
        [Test]
        public void AltMod_SyntheticWord_SelectsMmodBit1_PlainFollowsBit0()
        {
            const uint La = 0x2000;
            const uint NormPhys = 0x6000;           // page 12, normal-domain mapping
            const uint AltPhys = 0x7000;            // page 14, ALT-domain mapping

            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            ArrayMicroMemory mem = new ArrayMicroMemory(64 * 1024);
            cpu.Memory = mem;
            mem.Write(NormPhys, 4, 0x11110000u);
            mem.Write(AltPhys, 4, 0x22220000u);

            // Configure the DMM directly and pre-fill BOTH TSB sides the way
            // the walker would (fault -> D,xTSB write; CSEG = 0 grants all
            // permits at TSB-write time).
            MmsChannel dmm = cpu.Regs.Dmm;
            dmm.Con1Write(0xF8);          // 370B, as 000645B at the start
            dmm.Procc = MmsChannel.ProccPon;
            dmm.Domr = 0;
            dmm.Adom = 3;
            dmm.Cseg = 0;
            Assert.That(dmm.Translate(La, false, false, out _), Is.EqualTo(MmsResult.Fault), "normal miss");
            Assert.That((dmm.Sts & MmsChannel.StsPamt), Is.Not.Zero, "normal fault: PAMT = 1");
            dmm.Con1Write(0xF8);
            dmm.TsbWrite(NormPhys >> 11);           // normal entry (unlocks)
            Assert.That(dmm.Translate(La, false, true, out _), Is.EqualTo(MmsResult.Fault), "ALT miss (ADOM tag)");
            Assert.That((dmm.Sts & MmsChannel.StsPamt), Is.Zero, "ALT fault: PAMT = 0");
            dmm.Con1Write(0xF8);
            dmm.TsbWrite(AltPhys >> 11);            // ALT entry

            cpu.Regs.Ea1 = La;

            // ── matrix: (word ALTMOD?, MMOD) -> which page the read sees ──
            (bool altMod, uint mmod, uint expected, string what)[] cases =
            {
                (false, 0u, 0x11110000u, "plain + MMOD 0 -> normal"),
                (false, 1u, 0x22220000u, "plain + MMOD bit0 -> ALT (default area)"),
                (true, 0u, 0x11110000u, "ALTMOD + MMOD 0 -> normal (bit 1 clear)"),
                (true, 2u, 0x22220000u, "ALTMOD + MMOD bit1 (AIMMOD) -> ALT"),
                (true, 1u, 0x11110000u, "ALTMOD ignores bit 0 - it SELECTS bit 1"),
            };
            long altModBefore = cpu.Regs.AltModRequests;
            for (int i = 0; i < cases.Length; i++)
            {
                ComposeRead(cpu.Cs, ScratchCs + i, cases[i].altMod);
                cpu.Regs.Mmod = cases[i].mmod;
                cpu.Regs.MemData = 0;
                cpu.State.Mpc = (ushort)(ScratchCs + i);
                cpu.Tick();
                Assert.That(cpu.Regs.MemData, Is.EqualTo(cases[i].expected), cases[i].what);
            }
            Assert.That(cpu.Regs.AltModRequests - altModBefore, Is.EqualTo(3), "three ALTMOD words counted");
            Assert.That(dmm.TsbHits, Is.EqualTo(5), "every matrix case was a TSB hit");
        }
    }
}
