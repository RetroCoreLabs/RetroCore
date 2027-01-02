//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using MemCell = RetroCore.CPU.Microcode.ND500UC.Tests.OracleRunner.MemCell;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// MILESTONE B3 target 3: the operand ALT PREFIX (address code 0310B =
    /// 0xC8) - the last decoder throw of the milestone-6b deferred list.
    /// </summary>
    /// <remarks>
    /// <para><b>What the prefix is</b> (ND-05.009.4 §8.14 "Alternative
    /// addressing", verbatim): "ALT(&lt;operand&gt;) ... &lt;operand&gt; can be
    /// any operand specifier that does not contain a new ALT operand specifier
    /// prefix. If the operand specifies indirect addressing, the indirect
    /// address is taken from the current addressing domain. If the operand
    /// specifies descriptor access, the descriptor is taken from the current
    /// addressing domain. Only the last memory access which actually fetches the
    /// data goes to the alternative addressing domain." And: "Alternative
    /// addressing is illegal for register addressing and constant operand
    /// addressing" (-&gt; IOS, status bit 34, §6 - not modeled here, so the
    /// decoder throws).</para>
    /// <para><b>Where the alternative domain lives</b>: §5 "data will be taken
    /// from CAD when the address code prefix ALT is used" - CAD = the Current
    /// Alternative Domain = the DADOM register (NEC-01 §3.17.8.10 "Alternative
    /// domain registers"). That is EXACTLY the milestone-6b ALT-mode request:
    /// the TSB tag/hash use ADOM, a fault records DMSTS.PAMT = 0 and the real
    /// walker takes its ALT arm 012102B-012104B.</para>
    /// <para><b>The one INFERRED step (item 101)</b>: how the prefix reaches the
    /// memory request. No microword in CONT-STORE-10611 carries ALTMOD (bit 97 -
    /// grep verified in milestone 6b), so the prefix cannot be riding a
    /// microorder; it must ride the MMOD bit-0 default-area line ("Alternative
    /// address area (default)", NEC-01 §3.17.5) driven by the 5018 prefetch when
    /// it decodes the prefix. The supporting fact is MMOD's LIFETIME: the
    /// restart tail 012544B-012557B clears MMOD, i.e. MMOD is
    /// per-instruction-attempt state re-established at each decode - precisely
    /// what a prefetch-set bit needs. The engine carries the ALT-ness PER
    /// OPERAND (DecodedOperand.Alt) so a multi-operand instruction with one
    /// prefixed operand behaves correctly; the milestone-6b MMOD-bit-0 injection
    /// path is untouched and still tested by AltModMilestoneTests.</para>
    /// <para><b>Functional-CPU status</b>: CpuND500 DECODES the prefix
    /// identically (CpuND500.Fetch.cs:588 prefix loop) but its
    /// <c>ProcessALTPrefix</c> is an explicit NO-OP ("Note: Full implementation
    /// would temporarily swap CED with CAD during memory access") - so it is a
    /// valid oracle for the DECODE and for the value when the two domains map
    /// the same, and NOT a valid oracle for the domain switch. Both facts are
    /// pinned below.</para>
    /// </remarks>
    [TestFixture]
    public class AltPrefixMilestoneTests
    {
        private const int IdleLow = 0x120C;         // 011014B
        private const int IdleHigh = 0x1211;        // 011021B
        private const uint MsgBase = 0x40;
        private const ushort X5Cpu = 2;
        private const uint CtxBase = (uint)(X5Cpu + 1) * 0x100;
        private const uint ProgramBase = 0x600;

        // ── classic tables (identical layout to AltModMilestoneTests): PST at
        // 0, DIT page 2. MAIN domain 0 leaves data segment 0 UNMAPPED (its
        // capability is zero); ALTERNATIVE domain 1 maps it. So a load that
        // SUCCEEDS can only have gone through the alternative domain. ──
        private const uint Ps = 1;
        private const uint DitPage = 2;
        private const uint AltDom = 1;
        private const uint AltPsn = 5;
        private const uint AltIndexPage = 3;
        private const uint DataLaPage = 4;
        private const uint AltPhysPage = 8;

        private const uint LoadLa = DataLaPage * 2048 + 0x20;           // logical 0x2020
        private const uint AltLoadPhys = AltPhysPage * 2048 + 0x20;     // 0x4020
        private const uint AltValue = 0xA17A17A1u;

        private const uint AltDit = DitPage * 2048 + AltDom * 256;
        private const uint AltCapAddr = AltDit + 0x10000 + 0 * 2 + 64;

        /// <summary>
        /// Stages the same translated 3START as the milestone-6b ALT fixture:
        /// AM#14 (ADOM) = domain 1 which maps data segment 0; the MAIN domain's
        /// capability is zero. Unlike that fixture NOTHING pokes MMOD - the
        /// macro program carries the real 0310B prefix.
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

            mem = new ArrayMicroMemory(128 * 1024);
            cpu.Memory = mem;

            mem.Write(Ps * 2, 2, DitPage);                      // PST[1] = direct -> DIT page
            mem.Write(AltPsn * 2, 2, 0x4000u | AltIndexPage);   // PST[5] = single-index
            uint cap = 0x8000u | (paramPermit ? 0x4000u : 0u) | AltPsn;
            mem.Write(AltCapAddr, 2, cap);
            mem.Write(AltIndexPage * 2048 + DataLaPage * 2, 2, AltPhysPage);

            mem.Write(CtxBase + 0, 4, ProgramBase);             // slot 1: P
            mem.Write(CtxBase + 16, 4, 0x11111111);             // slot 5: X#0
            mem.Write(CtxBase + 4 * 18, 4, (MmsChannel.ProccPon << 16) | Ps);   // AL#17: data paging on
            mem.Write(CtxBase + 4 * 23, 4, 0);                  // AM#15: main domain 0
            mem.Write(CtxBase + 4 * 24, 4, AltDom);             // AM#14: ALTERNATIVE domain 1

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
            m[MsgBase + 6] = 0x13;                              // MICFU = 23B 3START
            for (uint i = 7; i < 32; i++)
            {
                m[MsgBase + i] = 0;
            }

            nd3022.Activate(MsgBase);
            cpu.Regs.S2 = 1u << 5;
            return cpu;
        }

        /// <summary>Runs the activate + the whole macro program back to IDLE.
        /// No MMOD injection anywhere - the prefix is the only ALT source.</summary>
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
            bool idle = false;
            for (int i = 0; i < 40000 && !idle; i++)
            {
                cpu.Tick();
                idle = cpu.State.Mpc >= IdleLow && cpu.State.Mpc <= IdleHigh;
            }
            Assert.That(idle, Is.True,
                $"must run back to IDLE; parked at CS {Convert.ToString(cpu.State.Mpc, 8)}B");
        }

        /// <summary>
        /// THE MILESTONE: `W1 := ALT(absolute 0x2020)` - the 0310B prefix alone
        /// (MMOD untouched) makes the operand's final data access ALT-mode, the
        /// access misses the TSB, the REAL walker takes its ALT arm
        /// (012102B-012104B), maps the page from the ALTERNATIVE domain's
        /// capability and restarts. The MAIN domain has NO capability for the
        /// segment, so a value in W1 can only have come through CAD.
        /// </summary>
        [Test]
        public void Real3Start_AltPrefix_LoadThroughRealWalkerAltArm()
        {
            byte[] program =
            {
                // 0x0C = W1 := <operand>, 0xC8 = ALT prefix, 0xC4 = absolute :W
                0x0C, 0xC8, 0xC4, 0x00, 0x00, 0x20, 0x20,
                0x00,                                   // illegal - the terminator
            };
            CpuND500UC cpu = ActivatedStart(program, paramPermit: true,
                out Nd3022Model nd3022, out ArrayMicroMemory mem);
            RunToIdle(cpu);

            TestContext.Out.WriteLine(
                $"DIAG: W1={cpu.Regs.X[0]:X8} misses={cpu.Regs.Dmm.TsbMisses} hits={cpu.Regs.Dmm.TsbHits} "
                + $"altArm={cpu.ExecCount[0x1442]}/{cpu.ExecCount[0x1443]}/{cpu.ExecCount[0x1444]} "
                + $"mainArm={cpu.ExecCount[0x1441]} Mmod={cpu.Regs.Mmod:X} "
                + $"TRAPN={Convert.ToString(nd3022.Nd100Memory[MsgBase + 14], 8)}B");

            Assert.That(cpu.Regs.X[0], Is.EqualTo(AltValue),
                "W1 loaded through the ALT PREFIX from the alternative domain's physical page");
            Assert.That(cpu.Regs.Dmm.TsbMisses, Is.EqualTo(1), "one ALT TSB miss -> one real walk");
            Assert.That(cpu.Regs.Dmm.ProtectFaults, Is.Zero, "PAC permitted - no ALTPV");
            Assert.That(cpu.Regs.Mmod, Is.Zero,
                "the prefix carries the ALT-ness PER OPERAND - no MMOD poke anywhere");

            // The REAL walker's ALT arm executed; the main-domain arm did not.
            Assert.That(cpu.ExecCount[0x1442], Is.GreaterThan(0), "012102B: ALT arm - domain := AM#14");
            Assert.That(cpu.ExecCount[0x1443], Is.GreaterThan(0), "012103B: DDOMR := AM#14");
            Assert.That(cpu.ExecCount[0x1444], Is.GreaterThan(0), "012104B: ALT capability-table select");
            Assert.That(cpu.ExecCount[0x1441], Is.Zero, "012101B (main-domain arm) NOT taken");

            Assert.That(nd3022.Nd100Memory[MsgBase + 14], Is.EqualTo((ushort)0x21),
                "clean run - the terminator's TRAPN 41B");
        }

        /// <summary>
        /// A store and an increment through the prefix. The page of the alternative domain is not in the translation
        /// buffer: the walker takes its ALT arm, and the instruction starts again and writes once.
        /// </summary>
        /// <param name="code">W1 =: or W INCR.</param>
        /// <param name="expected">The word in the alternative domain afterwards.</param>
        [TestCase((byte)0x20, 0x11111111u)]
        [TestCase((byte)0x4F, AltValue + 1)]
        public void Real3Start_AltPrefix_Writes(byte code, uint expected)
        {
            CpuND500UC cpu = ActivatedStart([code, 0xC8, 0xC4, 0x00, 0x00, 0x20, 0x20, 0x00], paramPermit: true,
                out Nd3022Model nd3022, out ArrayMicroMemory mem);
            RunToIdle(cpu);
            Assert.That(mem.Read(AltLoadPhys, 4), Is.EqualTo(expected));
            Assert.That(cpu.Regs.Dmm.TsbMisses, Is.EqualTo(1), "one miss");
            Assert.That(cpu.ExecCount[0x1442], Is.GreaterThan(0), "012102B: the ALT arm");
            Assert.That(cpu.Prefetch.Board.OperandInstructionsTaken, Is.EqualTo(2), "started again on the prefetch board");
            Assert.That(nd3022.Nd100Memory[MsgBase + 14], Is.EqualTo((ushort)0x21), "TRAPN 41B, the end of the program");
        }

        /// <summary>
        /// ALT PROTECT through the prefix: an alternative capability WITHOUT
        /// parameter access (bit 14 PAC - ND-05.009.4 §5 "Bit 14 indicates
        /// whether routines in other domains may refer to this segment through
        /// the ALT prefix ... Violation ... causes a protect violation trap")
        /// answers TRAPN 44B with ALTPV and PAMT = 0, exactly like the
        /// milestone-6b MMOD-driven case.
        /// </summary>
        [Test]
        public void Real3Start_AltPrefix_WithoutParamAccess_Answers44B()
        {
            byte[] program =
            {
                0x0C, 0xC8, 0xC4, 0x00, 0x00, 0x20, 0x20,
                0x00,
            };
            CpuND500UC cpu = ActivatedStart(program, paramPermit: false,
                out Nd3022Model nd3022, out ArrayMicroMemory mem);
            RunToIdle(cpu);

            Assert.That(cpu.Regs.X[0], Is.EqualTo(0x11111111u), "W1 untouched - the ALT load never completed");
            Assert.That(cpu.Regs.Dmm.ProtectFaults, Is.EqualTo(1), "the retry faulted ALTPV");

            ushort[] m = nd3022.Nd100Memory;
            Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x24), "TRAPN 44B (PV)");
            Assert.That(((uint)m[MsgBase + 17] << 16) | m[MsgBase + 18], Is.EqualTo(LoadLa),
                "hw 21-22 = DLADDR = the ALT access's logical address");
            // PAMT=0 (ALT!) | NEWS 0x80 | MWTR 0x100 | ALTPV 0x200 | PQN 0x800.
            Assert.That(((uint)m[MsgBase + 23] << 16) | m[MsgBase + 24], Is.EqualTo(0xB80u),
                "hw 27-30 = DMSTS with ALTPV set and PAMT = 0 (ALT mode)");
        }

        /// <summary>
        /// §8.14's SPLIT, executed: for an INDIRECT operand the pointer cell is
        /// read from the CURRENT domain and only the final data fetch goes to
        /// the alternative one. Driven at the channel level (no 3START needed):
        /// the pointer page is mapped ONLY in the main domain and the data page
        /// ONLY in the alternative domain - the load can complete only if the
        /// engine splits the two accesses exactly the way the manual says.
        /// </summary>
        [Test]
        public void AltPrefix_IndirectPointerUsesCurrentDomain_DataUsesAlternative()
        {
            const uint PointerLa = 0x3000;          // pointer cell - MAIN domain only
            const uint DataLa = 0x4000;             // data - ALTERNATIVE domain only
            const uint PointerPhys = 0x9000;
            const uint DataPhys = 0xB000;

            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            ArrayMicroMemory mem = new ArrayMicroMemory(64 * 1024);
            cpu.Memory = mem;
            mem.Write(PointerPhys, 4, DataLa);      // the pointer cell holds the DATA logical address
            mem.Write(DataPhys, 4, 0x5A5A1234u);

            MmsChannel dmm = cpu.Regs.Dmm;
            dmm.Con1Write(0xF8);          // 370B, as 000645B at the start
            dmm.Procc = MmsChannel.ProccPon;
            dmm.Domr = 0;                           // CED
            dmm.Adom = 3;                           // CAD
            dmm.Cseg = 0;                           // all permits granted at TSB-write time

            // Fill the TSB the way the walker would: pointer page under the MAIN
            // domain tag, data page under the ALT (ADOM) tag - and nothing else.
            Assert.That(dmm.Translate(PointerLa, false, false, out _), Is.EqualTo(MmsResult.Fault));
            dmm.Con1Write(0xF8);
            dmm.TsbWrite(PointerPhys >> 11);
            Assert.That(dmm.Translate(DataLa, false, true, out _), Is.EqualTo(MmsResult.Fault));
            dmm.Con1Write(0xF8);
            dmm.TsbWrite(DataPhys >> 11);

            // Cross-check the setup: the data page is NOT reachable in the main
            // domain and the pointer page is NOT reachable in the alternative one.
            Assert.That(dmm.Translate(DataLa, false, false, out _), Is.EqualTo(MmsResult.Fault),
                "data page must be ALT-only");
            dmm.Con1Write(0xF8);
            dmm.TsbWrite(DataPhys >> 11);           // (unlock; the stray entry is harmless - different tag)
            long missesBefore = dmm.TsbMisses;

            // `W1 := ALT(local-indirect)` with B = 0 and displacement = PointerLa:
            // 0x0C opcode, 0xC8 ALT prefix, 0xC7 = local indirect :W.
            byte[] program = { 0x0C, 0xC8, 0xC7, 0x00, 0x00, 0x30, 0x00, 0x00 };
            for (uint i = 0; i < program.Length; i++)
            {
                mem.Bytes[0x200 + i] = program[i];
            }
            cpu.Regs.B = 0;
            cpu.Regs.P = 0x200;
            cpu.Regs.Dp = 0x200;
            cpu.Prefetch.Start(0);          // csAddress is diagnostic; the fetch address is DP
            cpu.Prefetch.EndOfOperation(0); // the PRF,EOP in the next word takes the instruction

            Assert.That(dmm.TsbMisses, Is.EqualTo(missesBefore),
                "BOTH accesses hit: the pointer cell in CED, the operand EA probe in CAD");
            Assert.That(cpu.Prefetch.Board.OperandInMemory, Is.True);
            Assert.That(cpu.Regs.Ea1, Is.EqualTo(DataLa),
                "the indirect pointer resolved through the CURRENT domain");
        }

        /// <summary>
        /// "Alternative addressing is illegal for register addressing and
        /// constant operand addressing" (§8.14) = an IOS trap (status bit 34,
        /// §6.2). The prefetch raises it with the command that presents the operand;
        /// IllegalOperandTests runs whole instructions.
        /// </summary>
        [Test]
        public void AltPrefix_OnRegisterOrConstantOperand_Traps()
        {
            Assert.That(RunDecode(new byte[] { 0x0C, 0xC8, 0xD1 }), Is.EqualTo(1u << 2),
                "ALT(register) is an IOS trap - must not decode silently");
            Assert.That(RunDecode(new byte[] { 0x0C, 0xC8, 0x05 }), Is.EqualTo(1u << 2),
                "ALT(short constant) is an IOS trap");
            Assert.That(RunDecode(new byte[] { 0x0C, 0xC8, 0xC8, 0xC4, 0, 0, 0x20, 0x20 }), Is.EqualTo(1u << 2),
                "a doubled ALT prefix is illegal (§8.14 'does not contain a new ALT ... prefix')");
        }

        /// <summary>Decodes one macro instruction at 0x200 with paging off and presents its operand.</summary>
        /// <returns>The second status register.</returns>
        private static uint RunDecode(byte[] program)
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            ArrayMicroMemory mem = new ArrayMicroMemory(16 * 1024);
            cpu.Memory = mem;
            for (uint i = 0; i < program.Length; i++)
            {
                mem.Bytes[0x200 + i] = program[i];
            }
            cpu.Regs.P = 0x200;
            cpu.Regs.Dp = 0x200;
            cpu.Prefetch.Start(0);          // csAddress is diagnostic; the fetch address is DP
            cpu.Prefetch.EndOfOperation(0); // the PRF,EOP in the next word takes the instruction
            cpu.Prefetch.Board.Present(out _);
            return cpu.Regs.S2;
        }

        // ───────────────────────── the oracle ─────────────────────────

        private const uint Prog = OracleRunner.Program;
        private const uint LocalBase = 0x6000;
        private const uint RecordBase = 0x6800;

        private static OracleState Seed()
        {
            OracleState s = new OracleState
            {
                L = 0x00051111,
                B = LocalBase,
                R = RecordBase,
            };
            s.X[0] = 0x01010101;
            s.X[1] = 0x02020202;
            s.X[2] = 0x03030303;
            s.X[3] = 0x04040404;
            for (int i = 0; i < 4; i++)
            {
                s.A[i] = 0xA0A0A000u + (uint)i;
                s.E[i] = 0xE0E0E000u + (uint)i;
            }
            return s;
        }

        /// <summary>
        /// The DECODE is oracle-graded: with paging OFF (no domains at all) an
        /// ALT-prefixed operand must behave exactly like the unprefixed one on
        /// BOTH CPUs - same value, same flags, and above all the same P (the
        /// prefix byte is consumed, so a decoder that forgot to eat it would
        /// shift P and diverge on every case).
        /// </summary>
        [Test]
        public void Oracle_AltPrefix_DecodeMatchesFunctional()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("ALT prefix decode");

            // W1 := ALT(local :B)  /  W1 + ALT(local :B)  /  W1 =: ALT(local :B)
            RunCase(tally, "W1 := ALT(local:B)", new byte[] { 0x0C, 0xC8, 0xC1, 0x14 }, Seed(),
                new MemCell[] { new MemCell(LocalBase + 0x14, 4, 0x0BADF00D) });
            RunCase(tally, "W1 + ALT(local:B)", new byte[] { 0x54, 0xC8, 0xC1, 0x14 }, Seed(),
                new MemCell[] { new MemCell(LocalBase + 0x14, 4, 0x00000101) });
            RunCase(tally, "W2 + ALT(absolute)", new byte[] { 0x55, 0xC8, 0xC4, 0x00, 0x00, 0x60, 0x20 }, Seed(),
                new MemCell[] { new MemCell(LocalBase + 0x20, 4, 0x00010000) });
            RunCase(tally, "W1 =: ALT(local:B)", new byte[] { 0x1C, 0xC8, 0xC1, 0x28 }, Seed(),
                null, new MemCell[] { new MemCell(LocalBase + 0x28, 4, 0) });
            RunCase(tally, "W1 := ALT(record short)", new byte[] { 0x0C, 0xC8, 0x84 }, Seed(),
                new MemCell[] { new MemCell(RecordBase + 16, 4, 0x11223344) });
            RunCase(tally, "W1 := ALT(local indirect)", new byte[] { 0x0C, 0xC8, 0xC5, 0x30 }, Seed(),
                new MemCell[]
                {
                    new MemCell(LocalBase + 0x30, 4, LocalBase + 0x40),
                    new MemCell(LocalBase + 0x40, 4, 0xFEEDFACE),
                });

            tally.AssertAndPrint();
        }

        private static void RunCase(OracleRunner.Tally tally, string name, byte[] code,
            OracleState seed, MemCell[]? memSeed = null, MemCell[]? memCheck = null)
        {
            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, memSeed, memCheck);
            tally.Count(name, r);
        }

        /// <summary>
        /// KNOWN FUNCTIONAL-CPU DISCREPANCY (documented, NOT fixed from this
        /// package - the functional CpuND500 is a read-only answer key): its
        /// <c>ProcessALTPrefix</c> logs the prefix and RETURNS THE ADDRESS
        /// UNCHANGED, with a comment saying so out loud ("Note: Full
        /// implementation would temporarily swap CED with CAD during memory
        /// access"). So the functional CPU reads an ALT-prefixed operand from
        /// the CURRENT domain. The microcode's authority is the walker's own ALT
        /// arm 012102B-012104B (domain := AM#14 = ADOM), driven here by
        /// <see cref="Real3Start_AltPrefix_LoadThroughRealWalkerAltArm"/> where
        /// the main domain has NO capability at all and the load still succeeds.
        /// This probe pins the gap so the day the functional CPU implements the
        /// switch, the oracle can be widened to translated ALT cases.
        /// </summary>
        [Test]
        public void AltPrefix_DomainSwitch_KnownFunctionalCpuDiscrepancy_Probe()
        {
            // The microword side: same LA, main domain vs alternative domain,
            // two DIFFERENT physical pages - the ALT prefix must pick the ALT one.
            const uint La = 0x2000;
            const uint NormPhys = 0x6000;
            const uint AltPhys = 0x7000;

            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            ArrayMicroMemory mem = new ArrayMicroMemory(64 * 1024);
            cpu.Memory = mem;
            mem.Write(NormPhys, 4, 0x11111111u);
            mem.Write(AltPhys, 4, 0x22222222u);

            MmsChannel dmm = cpu.Regs.Dmm;
            dmm.Con1Write(0xF8);          // 370B, as 000645B at the start
            dmm.Procc = MmsChannel.ProccPon;
            dmm.Domr = 0;
            dmm.Adom = 3;
            dmm.Cseg = 0;
            Assert.That(dmm.Translate(La, false, false, out _), Is.EqualTo(MmsResult.Fault));
            dmm.Con1Write(0xF8);
            dmm.TsbWrite(NormPhys >> 11);
            Assert.That(dmm.Translate(La, false, true, out _), Is.EqualTo(MmsResult.Fault));
            dmm.Con1Write(0xF8);
            dmm.TsbWrite(AltPhys >> 11);

            // Two decodes of the SAME absolute operand, one prefixed.
            byte[] plain = { 0x0C, 0xC4, 0x00, 0x00, 0x20, 0x00 };
            byte[] alt = { 0x0C, 0xC8, 0xC4, 0x00, 0x00, 0x20, 0x00 };
            Assert.That(ReadOperandThroughPrefetch(cpu, mem, plain), Is.EqualTo(0x11111111u),
                "unprefixed operand reads the CURRENT domain's page");
            Assert.That(ReadOperandThroughPrefetch(cpu, mem, alt), Is.EqualTo(0x22222222u),
                "ALT-prefixed operand reads the ALTERNATIVE domain's page - the functional "
                + "CpuND500's ProcessALTPrefix is a documented no-op and would return the former");
        }

        /// <summary>Decodes one `W1 := &lt;operand&gt;` at 0x200 and returns the
        /// value the ORB delivery reads for the operand.</summary>
        private static uint ReadOperandThroughPrefetch(CpuND500UC cpu, ArrayMicroMemory mem, byte[] program)
        {
            for (uint i = 0; i < program.Length; i++)
            {
                mem.Bytes[0x200 + i] = program[i];
            }
            cpu.Regs.P = 0x200;
            cpu.Regs.Dp = 0x200;
            cpu.Prefetch.Start(0);          // csAddress is diagnostic; the fetch address is DP
            cpu.Prefetch.EndOfOperation(0); // the PRF,EOP in the next word takes the instruction
            cpu.Prefetch.Board.Present(out _);      // the same PRF,EOP does this
            return cpu.Prefetch.Board.ReadB();
        }
    }
}
