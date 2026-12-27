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
    /// MILESTONE B3 targets 1 + 2: the SEQUENTIAL TSB (FAS2) and the
    /// DSTS1/DSTS2 hardware-fault DETAIL bits - the last two milestone-6/6b
    /// deferrals.
    /// </summary>
    /// <remarks>
    /// <para><b>FAS2 - the hardware rules</b> (NEC-01, verbatim):
    /// §3.17.8.13 "Each part is divided into two sections. The lower section is
    /// addressed by a hashing algorithm, and the upper is addressed
    /// sequentially." §3.17.8.8 PROCC bit 6 FAS2 = "Enable use of sequential TSB
    /// (SNSB)". §3.17.8.14 ISTSB/DSTSB = "Top of sequential buffer. 0 means that
    /// the sequential buffer is empty, 0377 means that it is full (255 entries).
    /// ISNSB/DSNSB must be set and updated by software (micro program)."
    /// §3.17.8.2 bit 13 FAS2A = "Match not found in sequential TSB, if TSB
    /// fault. Sequential TSB is accessed only if TSEF = 1 and if FAS2 = 1 (in
    /// IPROCC/DPROCC) and if USED = 0 (in actual hashed TSB entry)" - bit 5 USED
    /// is inverted ("0: Used"), so "USED = 0" means the hashed slot is already
    /// OCCUPIED, i.e. a hash COLLISION.</para>
    /// <para><b>FAS2 - what the REAL microcode does with it</b> (all PROVEN,
    /// CONT-STORE-10611 data walker, octal addresses):
    /// <code>
    /// 012152/ ALU,AND A,AL#33 B,BM#15 COND,MZRO NEXT SET      # DMSTS bit 13 = FAS2A
    /// 012153/ ... D,DSCFA C,SEQ NEXT F,JMP 12164,6            # FAS2A set -> 012164
    /// 012164/ ALU,AND A,XD,MISTAT B,BM#17 COND,MZRO NEXT SET  # MISTAT bit 15
    /// 012165/ ... D,DSCFA C,SEQ NEXT F,JMP 12170,6            # bit 15 set -> 012170
    /// 012166/ ALU,AND A,XD,SARG B,AL#32 D,DPROCC ... 277      # CLEAR FAS2 (0277 = ~0100)
    /// 012167/ ALU,OR A,AL#32 B,BM#4 D,DPROCC JMP 12154,0      # + TSB-write mode -> hashed write
    /// 012170/ ALU,ADIR A,AL#35 D,DTSB                         # sequential write (FAS2 still on)
    /// 012171/ ALU_TRUE=17 CRY,ONE A,XD,DCINHLU D,AL#33 TYP,HW # scratch[6] + 1 = new top
    /// 012172/ ALU,AND A,AL#33 B,BM#10 COND,MZRO NEXT SET      # bit 8 = 256 entries = FULL
    /// 012173/ ... D,DSCFA C,SEQ COND,PDONE NEXT SET F,JMPNS 12176,6
    /// 012174/ ALU,ADIR A,AL#33 D,DSCRF                        # store the new top in scratch slot 6
    /// 012175/ ALU,ADIR A,AL#33 D,DSTSB JMP 12160,0            # DSTSB := top, then the walk tail
    /// 012176/ C,SEQ COND,MZRO NEXT SET F,JMP 12403,0          # overflow -> 012177 DPROCC := 0
    /// 012177/ ALU,FZRO D,DPROCC                               #    -> 012200+ = clear the whole TSB
    /// </code>
    /// So: scratch-file slot 6 is the microprogram's copy of the DSTSB top
    /// pointer, the sequential buffer grows by one entry per collision and a
    /// full buffer (bit 8 of the counter) throws the whole TSB away and starts
    /// over. That is the complete FAS2 semantics of this microcode.</para>
    /// <para><b>The one thing that is NOT provable</b> (INFERRED item 102):
    /// MISTAT bit 15. NEC-01 p.61 describes the 5019 board's "Micro status
    /// registers of 15 bits" (bits 0-14), so bit 15 has no defined source and
    /// the engine reads MISTAT as 0 (item 38, unchanged since milestone 6).
    /// With that reading the arm ALWAYS takes 012166/012167: on a sequential
    /// miss the microprogram simply DISABLES FAS2 for the process and writes
    /// the entry into the hashed section, and 012170B-012176B is dead code on
    /// this hardware. Everything below executes the live arm; the dead arm is
    /// documented, not simulated.</para>
    /// <para><b>DSTS1/DSTS2</b> (NEC-01 §3.17.4.1/§3.17.4.2): STS1 bits 0-7 are
    /// the memory/cache parity bits of ONE cache module, selected by CON1 bits
    /// 0-1; bits 8-15 are module-independent (module number, memory timeout,
    /// illegal partition, cache-control parity, cache-clear-active). STS2 bits
    /// 0-7 are the memory channels. The 44B/51B fault collector 011172B-011210B
    /// composes them - see <see cref="Collector_ComposesDsts1Upper_Or_Dsts2Low"/>
    /// for the proof and for why its second half is always zero.</para>
    /// </remarks>
    [TestFixture]
    public class Fas2AndStsDetailMilestoneTests
    {
        private const int IdleLow = 0x120C;         // 011014B
        private const int IdleHigh = 0x1211;        // 011021B

        // Walker word addresses (octal -> hex) used as execution pins.
        private const int Cs012152 = 0x146A;        // FAS2A test
        private const int Cs012154 = 0x146C;        // D,DTSB (the hashed write)
        private const int Cs012164 = 0x1474;        // MISTAT bit 15 test
        private const int Cs012166 = 0x1476;        // DPROCC := image AND 0277 (clear FAS2)
        private const int Cs012167 = 0x1477;        // DPROCC := image OR bit 4 -> JMP 012154
        private const int Cs012170 = 0x1478;        // the SEQUENTIAL write arm (dead - MISTAT bit 15)

        // ─────────── part 1: the channel-level sequential-TSB rules ───────────

        /// <summary>Configures a bare DMM channel: paging on, FAS2 on, process
        /// 0, domain 0, all permits.</summary>
        private static MmsChannel Fas2Channel()
        {
            MmsChannel dmm = new MmsChannel(false);
            dmm.Procc = MmsChannel.ProccPon | MmsChannel.ProccFas2;
            dmm.Domr = 0;
            dmm.Adom = 0;
            dmm.Cseg = 0;
            return dmm;
        }

        /// <summary>Finds a second logical address that hashes to the SAME TSB
        /// slot as <paramref name="firstLa"/> - i.e. a real hash collision under
        /// the engine's own index function.</summary>
        private static uint FindCollidingLa(MmsChannel probe, uint firstLa, out int slot)
        {
            probe.Translate(firstLa, false, false, out _);
            slot = probe.PresentedIndex;
            probe.TsbWrite(0);                      // unlock (throwaway entry)
            for (uint page = 1; page < 1024; page++)
            {
                uint la = page * 2048 + (firstLa & 0x7FF);
                if (la == firstLa)
                {
                    continue;
                }
                probe.Translate(la, false, false, out _);
                int idx = probe.PresentedIndex;
                probe.TsbWrite(0);
                if (idx == slot)
                {
                    return la;
                }
            }
            Assert.Fail("no colliding logical address found in the first 1024 pages");
            return 0;
        }

        /// <summary>
        /// The FAS2 lookup rules, executed: a miss on an EMPTY hashed slot is a
        /// plain TSEF fault (no sequential access - "USED = 0 in actual hashed
        /// TSB entry" is not satisfied), while a miss on an OCCUPIED slot walks
        /// the sequential section and, finding nothing there, adds FAS2A.
        /// </summary>
        [Test]
        public void Fas2_SequentialSearchOnlyOnCollision_MissSetsFas2A()
        {
            const uint FirstLa = 4 * 2048 + 0x20;
            MmsChannel dmm = Fas2Channel();
            uint secondLa = FindCollidingLa(Fas2Channel(), FirstLa, out int slot);
            TestContext.Out.WriteLine($"DIAG: colliding pair LA {FirstLa:X} / {secondLa:X} -> slot {slot}");

            // (1) empty hashed slot -> plain TSEF, sequential NOT consulted.
            Assert.That(dmm.Translate(FirstLa, false, false, out _), Is.EqualTo(MmsResult.Fault));
            Assert.That(dmm.Sts & MmsChannel.StsTsef, Is.Not.Zero, "TSEF");
            Assert.That(dmm.Sts & MmsChannel.StsFas2A, Is.Zero,
                "an EMPTY hashed slot is not a collision - the sequential section is not accessed");
            Assert.That(dmm.SequentialMisses, Is.Zero);
            dmm.TsbWrite(0x0C);                     // map it (page 12), unlocks

            Assert.That(dmm.Translate(FirstLa, false, false, out uint phys), Is.EqualTo(MmsResult.Hit));
            Assert.That(phys, Is.EqualTo(0x0Cu * 2048 + 0x20));

            // (2) the colliding address: hashed slot OCCUPIED + FAS2 on ->
            // sequential section searched, STSB = 0 (empty) -> FAS2A.
            Assert.That(dmm.Translate(secondLa, false, false, out _), Is.EqualTo(MmsResult.Fault));
            Assert.That(dmm.Sts & MmsChannel.StsTsef, Is.Not.Zero, "still a TSB fault");
            Assert.That(dmm.Sts & MmsChannel.StsFas2A, Is.Not.Zero,
                "NEC-01 §3.17.8.2 bit 13: match not found in the sequential TSB");
            Assert.That(dmm.SequentialMisses, Is.EqualTo(1));
            Assert.That(dmm.PresentedIndex, Is.EqualTo(slot),
                "the presented slot stays the HASHED one - that is where 012154B's D,DTSB lands");
        }

        /// <summary>
        /// The sequential section really is searched and really is BOUNDED by
        /// DSTSB (§3.17.8.14 "0 means that the sequential buffer is empty"). The
        /// entry is placed the way the microcode's 012170B arm would place it
        /// (that arm is dead on this hardware - MISTAT bit 15, item 102 - so the
        /// test writes the slot directly).
        /// </summary>
        [Test]
        public void Fas2_SequentialHit_IsBoundedByStsbTopPointer()
        {
            const uint FirstLa = 4 * 2048 + 0x20;
            MmsChannel dmm = Fas2Channel();
            uint secondLa = FindCollidingLa(Fas2Channel(), FirstLa, out int slot);

            dmm.Translate(FirstLa, false, false, out _);
            dmm.TsbWrite(0x0C);                     // occupy the hashed slot
            Assert.That(dmm.Translate(secondLa, false, false, out _), Is.EqualTo(MmsResult.Fault));
            uint collidingTag = dmm.PresentedTag;
            dmm.TsbWrite(0x0C);                     // (unlock; overwrites the hashed slot's tag)

            // Re-establish the FIRST address in the hashed slot, then park the
            // colliding one in sequential slot 0 - the shape 012170B/012175B
            // would produce (DTSB write + DSTSB := 1).
            dmm.Translate(FirstLa, false, false, out _);
            dmm.TsbWrite(0x0C);
            int seqSlot = 256;                      // part 0, first sequential entry
            dmm.Tsb[seqSlot].Valid = true;
            dmm.Tsb[seqSlot].Tag = collidingTag;
            dmm.Tsb[seqSlot].Page = 0x11;
            dmm.Tsb[seqSlot].WritePermit = true;
            dmm.Tsb[seqSlot].ParamPermit = true;

            // STSB = 0: the buffer is EMPTY, so the entry is invisible.
            dmm.Stsb = 0;
            Assert.That(dmm.Translate(secondLa, false, false, out _), Is.EqualTo(MmsResult.Fault),
                "STSB = 0 means an empty sequential buffer - nothing is searched");
            // Unlock WITHOUT writing a TSB entry (a D,xTSB here would overwrite
            // the hashed slot with the colliding tag): the CON1 bit-4 scrub is
            // the microcode's own other unlock path (011340B-011347B).
            dmm.Con1Write(1u << 4);

            // STSB = 1: one entry exists -> the collision resolves without a fault.
            dmm.Stsb = 1;
            long hitsBefore = dmm.SequentialHits;
            Assert.That(dmm.Translate(secondLa, false, false, out uint phys), Is.EqualTo(MmsResult.Hit),
                "the sequential section resolves the collision");
            Assert.That(phys, Is.EqualTo(0x11u * 2048 + (secondLa & 0x7FF)));
            Assert.That(dmm.SequentialHits - hitsBefore, Is.EqualTo(1));

            // FAS2 off -> the sequential section is not consulted at all.
            dmm.Procc &= ~MmsChannel.ProccFas2;
            Assert.That(dmm.Translate(secondLa, false, false, out _), Is.EqualTo(MmsResult.Fault),
                "PROCC bit 6 clear = 'Enable use of sequential TSB' off");
            Assert.That(dmm.Sts & MmsChannel.StsFas2A, Is.Zero, "not consulted -> no FAS2A");
        }

        // ─────────── part 2: the REAL walker's FAS2 arm, end to end ───────────

        private const uint MsgBase = 0x40;
        private const ushort X5Cpu = 2;
        private const uint CtxBase = (uint)(X5Cpu + 1) * 0x100;
        private const uint ProgramBase = 0x600;
        private const uint Ps = 1;
        private const uint DitPage = 2;
        private const uint Psn = 5;
        private const uint IndexPage = 3;
        private const uint Dit = DitPage * 2048;                    // domain 0
        private const uint CapAddr = Dit + 0 * 2 + 64;              // data capability, segment 0

        /// <summary>
        /// THE FAS2 MILESTONE: a translated 3START whose context PROCC image has
        /// FAS2 (bit 6) SET runs two loads whose logical addresses COLLIDE in the
        /// hash. The first walks normally and takes the HASHED slot. The second
        /// faults with FAS2A, and the REAL microcode takes its FAS2 arm:
        /// 012152B -&gt; 012164B (MISTAT bit 15, reads NONZERO - the sequential
        /// buffer is not full) -&gt; 012165B routes to 012170B, the SEQUENTIAL-TSB
        /// write arm, which raises DSTSB. The collision refill lands in the
        /// SEQUENTIAL section instead of evicting the first load's hashed entry,
        /// so both addresses stay resident - the fix for the hashed-collision
        /// livelock (commit 647ed65fd, ND500UC_MISTAT15).
        /// <para>The dead hashed-thrash arm (012166B/012167B, which would clear
        /// FAS2 and re-write the hashed slot) does NOT run. This test was
        /// originally written against the pre-fix engine, when 012170B never
        /// fired and both writes thrashed the one hashed slot; it now asserts the
        /// corrected behaviour, matching the spec model pinned in
        /// <c>MmsHashTests.CollisionRefill_GoesToTheSequentialSection_NotTheHashedSlot</c>
        /// (NEC-01 §3.17.8.13/.14/.15).</para>
        /// </summary>
        [Test]
        public void Real3Start_Fas2Collision_WalkerRoutesRefillToSequential()
        {
            // Find the colliding pair under the SAME register configuration the
            // running process will have (process 0, domain 0, CSEG 0, HX8 0).
            MmsChannel probe = new MmsChannel(false);
            probe.Procc = MmsChannel.ProccPon | MmsChannel.ProccFas2;
            const uint La1 = 4 * 2048 + 0x20;
            uint la2 = FindCollidingLa(probe, La1, out int slot);
            uint page1 = La1 >> 11;
            uint page2 = la2 >> 11;
            TestContext.Out.WriteLine($"DIAG: LA1={La1:X} (page {page1}) LA2={la2:X} (page {page2}) share slot {slot}");

            const uint Phys1Page = 8;
            const uint Phys2Page = 9;
            const uint Value1 = 0x11112222u;
            const uint Value2 = 0x33334444u;

            byte[] program =
            {
                0x0C, 0xC4, (byte)(La1 >> 24), (byte)(La1 >> 16), (byte)((La1 >> 8) & 0xFF), (byte)(La1 & 0xFF),  // W1 := abs LA1
                0x0D, 0xC4, (byte)(la2 >> 24), (byte)(la2 >> 16), (byte)((la2 >> 8) & 0xFF), (byte)(la2 & 0xFF),  // W2 := abs LA2
                0x00,                                   // illegal - the terminator
            };

            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            Nd3022Model nd3022 = new Nd3022Model();
            cpu.IoSink = nd3022;
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True, "init path must reach IDLE first");
            cpu.Run(10);

            ArrayMicroMemory mem = new ArrayMicroMemory(128 * 1024);
            cpu.Memory = mem;
            mem.Write(Ps * 2, 2, DitPage);                          // PST[1] = direct -> DIT page
            mem.Write(Psn * 2, 2, 0x4000u | IndexPage);             // PST[5] = single-index
            mem.Write(CapAddr, 2, 0xC000u | Psn);                   // data capability: WPM + PAC
            mem.Write(IndexPage * 2048 + page1 * 2, 2, Phys1Page);
            mem.Write(IndexPage * 2048 + page2 * 2, 2, Phys2Page);
            mem.Write(Phys1Page * 2048 + (La1 & 0x7FF), 4, Value1);
            mem.Write(Phys2Page * 2048 + (la2 & 0x7FF), 4, Value2);

            mem.Write(CtxBase + 0, 4, ProgramBase);                 // slot 1: P
            // AL#17 (slot 18) = the DPROCC image: paging on + FAS2 | PS in the low half.
            mem.Write(CtxBase + 4 * 18, 4,
                ((MmsChannel.ProccPon | MmsChannel.ProccFas2) << 16) | Ps);
            mem.Write(CtxBase + 4 * 23, 4, 0);                      // AM#15: main domain 0

            for (uint i = 0; i < program.Length; i++)
            {
                mem.Bytes[ProgramBase + i] = program[i];
            }

            ushort[] m = nd3022.Nd100Memory;
            m[MsgBase + 0] = 0xFFFF;
            m[MsgBase + 1] = 0xFFFF;
            m[MsgBase + 2] = 1;
            m[MsgBase + 4] = X5Cpu;
            m[MsgBase + 6] = 0x13;                                  // MICFU 23B = 3START
            for (uint i = 7; i < 32; i++)
            {
                m[MsgBase + i] = 0;
            }
            nd3022.Activate(MsgBase);
            cpu.Regs.S2 = 1u << 5;

            const int ActivateEntry = 0xF78;
            bool reached = false;
            for (int i = 0; i < 20 && !reached; i++)
            {
                cpu.Tick();
                reached = cpu.State.Mpc == ActivateEntry;
            }
            Assert.That(reached, Is.True, "activate never dispatched");
            bool idle = false;
            for (int i = 0; i < 60000 && !idle; i++)
            {
                cpu.Tick();
                idle = cpu.State.Mpc >= IdleLow && cpu.State.Mpc <= IdleHigh;
            }
            Assert.That(idle, Is.True,
                $"must run back to IDLE; parked at CS {Convert.ToString(cpu.State.Mpc, 8)}B");

            TestContext.Out.WriteLine(
                $"DIAG: W1={cpu.Regs.X[0]:X8} W2={cpu.Regs.X[1]:X8} misses={cpu.Regs.Dmm.TsbMisses} "
                + $"seqMiss={cpu.Regs.Dmm.SequentialMisses} DPROCC={cpu.Regs.Dmm.Procc:X2} "
                + $"012152={cpu.ExecCount[Cs012152]} 012164={cpu.ExecCount[Cs012164]} "
                + $"012166={cpu.ExecCount[Cs012166]} 012167={cpu.ExecCount[Cs012167]} "
                + $"012170={cpu.ExecCount[Cs012170]} 012154={cpu.ExecCount[Cs012154]} "
                + $"seqHits={cpu.Regs.Dmm.SequentialHits} "
                + $"TRAPN={Convert.ToString(nd3022.Nd100Memory[MsgBase + 14], 8)}B");

            Assert.That(cpu.Regs.X[0], Is.EqualTo(Value1), "first load completed through a normal walk");
            Assert.That(cpu.Regs.X[1], Is.EqualTo(Value2), "colliding load completed through the FAS2 arm");
            Assert.That(cpu.Regs.Dmm.TsbMisses, Is.EqualTo(2), "two walks - one per load");
            Assert.That(cpu.Regs.Dmm.SequentialMisses, Is.EqualTo(1),
                "only the COLLIDING access consults the sequential section");

            // The FAS2 arm ran and routed the refill into the SEQUENTIAL section;
            // the dead hashed-thrash arm (012166B/012167B) did NOT run.
            Assert.That(cpu.ExecCount[Cs012152], Is.GreaterThan(0), "012152B: the DMSTS bit-13 test");
            Assert.That(cpu.ExecCount[Cs012164], Is.EqualTo(1), "012164B: MISTAT bit 15 - the FAS2A arm");
            Assert.That(cpu.ExecCount[Cs012170], Is.EqualTo(1),
                "012170B: the SEQUENTIAL write arm fires - MISTAT bit 15 reads nonzero (the fix)");
            Assert.That(cpu.ExecCount[Cs012166], Is.Zero,
                "012166B (hashed-thrash arm: DPROCC := image AND 0277) does NOT run");
            Assert.That(cpu.ExecCount[Cs012167], Is.Zero,
                "012167B (hashed-thrash arm: TSB-write mode then JMP 012154B) does NOT run");

            // FAS2 survives the walk: the process keeps its sequential TSB enabled
            // for the next collision.
            Assert.That(cpu.Regs.Dmm.Procc & MmsChannel.ProccFas2, Is.Not.Zero,
                "the process PROCC image keeps FAS2 set across the walk");

            // ── The fabricated-source instrument (plan item 0.2, 2026-09-28) ──
            // This scenario is the ONLY way in this suite to reach 012164B, the single
            // word in all 8192 that reads MISTAT - so it is also the only place that can
            // prove the instrument records a consultation rather than staying silent.
            // The whole point of item 0.2 is that reading an invented value must not be
            // invisible; a report that never fills in would be an instrument with no
            // caller, which this project has shipped before.
            System.Collections.Generic.IReadOnlyList<string> fab = cpu.FabricatedReadReport;
            TestContext.Out.WriteLine($"DIAG: fabricated sources consulted = {fab.Count}");
            for (int i = 0; i < fab.Count; i++)
            {
                TestContext.Out.WriteLine($"DIAG:   {fab[i]}");
            }

            // Plan items 1.1 and 1.3, reported from a scenario that runs real microcode end to end:
            // how often the engine wrote AM#37 outside a microword, and whether D,SETLIM was reached
            // while limit checking is not modelled. Numbers, not assumptions.
            TestContext.Out.WriteLine(
                $"DIAG: MemData values lost to the shared latch = {cpu.Regs.MemDataLostWrites} "
                + "(plan item 1.5 - nonzero means the aliasing really does drop values)");
            TestContext.Out.WriteLine(
                $"DIAG: UNLOCK executions = {cpu.UnlockWriteCount}"
                + (cpu.UnlockFirstCs < 0
                    ? " (never reached on this path)"
                    : $" first at CS {System.Convert.ToString(cpu.UnlockFirstCs, 8)}B"));
            TestContext.Out.WriteLine(
                $"DIAG: AM#37 engine writes = {cpu.Am37EngineWriteCount}, "
                + $"D,SETLIM executions = {cpu.SetLimWriteCount}"
                + (cpu.SetLimFirstCs < 0
                    ? " (SETLIM never reached on this path)"
                    : $" first at CS {System.Convert.ToString(cpu.SetLimFirstCs, 8)}B"));

            // ── PIN THE DIAGNOSTIC COUNTERS (2026-09-28). Several conclusions in the island
            // plan rest on these reading a particular value on this exact scenario, and until
            // now NOTHING asserted on any of them - which is how a fall-through that corrupted
            // the UNLOCK counter survived two full suite runs green. A counter nobody checks is
            // not covered by a passing suite.
            //
            // These are EXACT pins, not floors, for the same reason the sweep's per-family
            // diverge counts are exact: a change in either direction is news. If one trips, the
            // microcode path through this scenario changed - find out why before re-pinning.
            Assert.That(cpu.Am37EngineWriteCount, Is.Zero,
                "the AM#37 frame-push island must NOT fire on a plain translated 3START - plan item 1.1 "
                + "records it as reachable only on the re-parsed CALL path");
            Assert.That(cpu.SetLimWriteCount, Is.EqualTo(16),
                "D,SETLIM executes 16 times in one process start (plan item 1.3 / ND5000UC BUGS.md B37) - "
                + "the microcode asking 16 times for limit conditions the engine does not set");
            // 007605B = 3973 decimal. Written in OCTAL via Convert rather than as a hex literal:
            // the first version of this pin said 0x785, which is 1925 = 003605B, and the assertion
            // caught it. The addresses in this engine are octal everywhere, so converting by hand
            // is an avoidable error - let the conversion be explicit.
            Assert.That(cpu.SetLimFirstCs, Is.EqualTo(System.Convert.ToInt32("7605", 8)),
                "the first D,SETLIM is the limit-arm sub 007605B");
            Assert.That(cpu.UnlockWriteCount, Is.Zero,
                "UNLOCK (plan item 3D.2) is not reached on this path - only 007775B and 011404B carry it");
            Assert.That(cpu.Regs.MemDataLostWrites, Is.Zero,
                "no MemData value is overwritten unread on this path (plan item 1.5)");

            bool sawMistat = false;
            for (int i = 0; i < fab.Count; i++)
            {
                if (fab[i].StartsWith("MISTAT ", System.StringComparison.Ordinal))
                {
                    sawMistat = true;
                    // 012164B is the consulting word, and it executed exactly once above,
                    // so the count and both addresses are fully determined here.
                    Assert.That(fab[i], Does.Contain("count=1"),
                        "MISTAT is read once, by the one word that reads it");
                    Assert.That(fab[i], Does.Contain("firstCS=12164B"),
                        "the consulting word must be 012164B, not something that merely ran nearby");
                }
            }
            Assert.That(sawMistat, Is.True,
                "012164B consulted MISTAT - a synthesised value whose bit layout no manual gives - "
                + "so the fabricated-source report must name it. An empty report here would mean the "
                + "instrument is not wired to the read.");
            // WHERE each entry went is proved by WHICH write word ran: 012154B is
            // the hashed-section D,DTSB, 012170B the sequential one. Only the FIRST
            // (non-colliding) load used the hashed word 012154B; the collider used
            // the sequential arm 012170B, so the first load's hashed entry is NOT
            // evicted - both addresses stay resident. (The TSB itself cannot be
            // inspected after the run: the terminator's stop path re-initialises it
            // through sub 010346B; the channel-level residency is pinned directly in
            // MmsHashTests.SequentialEntry_IsOnlyFoundOnceStsbIsRaisedPastIt.)
            Assert.That(cpu.ExecCount[Cs012154], Is.EqualTo(1),
                "only the non-colliding first load wrote through the HASHED-section word 012154B");
            // The colliding load's RESTART (after its sequential-arm walk) now
            // finds its entry in the sequential section and HITS - pre-fix this
            // was structurally 0 because nothing was ever placed there. A nonzero
            // hit count is the end-to-end proof the livelock is gone.
            Assert.That(cpu.Regs.Dmm.SequentialHits, Is.GreaterThan(0),
                "the colliding load's restart re-hits its sequential-section entry (was 0 before the fix)");
            Assert.That(nd3022.Nd100Memory[MsgBase + 14], Is.EqualTo((ushort)0x21),
                "clean run - the terminator's TRAPN 41B");
        }

        // ─────────── part 3: the DSTS1/DSTS2 collector ───────────

        /// <summary>
        /// The 44B/51B fault collector's DSTS composition, PROVEN off the
        /// listing and executed with INJECTED module status:
        /// <code>
        /// 011170/ A,BM#10 D,AM#30 JMPNS 11172,0                   # AM#30 := BM#10 - 1 = 0377 (ALU code 0 = A-1)
        /// 011172/ ALU,ADIR A,XD,DSTS0 D,AL#30 TYP,HW
        /// 011173/ ALU,ADIR A,XD,DRADDR D,AL#31
        /// 011174/ ALU,AND A,XD,LARG B,AL#31 D,AL#31 377,177777    # &amp; 0x00FFFFFF
        /// 011175/ ALU,ADIR A,AM#31 D,AL#32                        # the fault LA
        /// 011176/ ALU,ANDCB A,XD,DSTS1 B,AM#30 D,AL#33 TYP,HW     # DSTS1 AND NOT 0377
        /// 011177/ ALU,AND  A,XD,DSTS2 B,AM#30 D,AL#34             # DSTS2 AND 0377
        /// 011200/ ALU,OR   A,AL#33 B,AL#34 D,AL#33                # THE COMPOSITE
        /// </code>
        /// so the record's DSTS halfword is
        /// <c>(DSTS1 &amp; 0xFF00) | (DSTS2 &amp; 0x00FF)</c> - the
        /// module-INDEPENDENT half of DSTS1 (module number, memory timeout,
        /// illegal partition, cache-control parity, cache-clear-active) plus the
        /// eight memory-channel bits of DSTS2.
        /// <para>The SECOND half of the collector is a CON1 module scan:
        /// <code>
        /// 011201/ AL#35 := 4
        /// 011202/ DCON1 := AL#35                                  # bits 0-1 = cache module select
        /// 011203/ B,AM#30 D,AM#30 EX,CTF XRES EXFUNC=12 10        # AM#30 := AM#30 SHL 8
        /// 011204/ ALU,AND A,XD,DSTS1 B,AM#30 D,AL#34              # AL#34 := DSTS1 AND AM#30
        /// 011205/ A,AL#35 D,AL#35 COND,MZRO NEXT SET              # AL#35 := AL#35 - 1
        /// 011206/ ALU,OR A,AM#30 B,AL#34 D,AM#30 C,SEQ F,JMP 11202
        /// 011207/ ALU,ADIR A,AM#30 D,AL#34
        /// </code>
        /// The accumulator AM#30 starts at 0377 and is the SAME register the AND
        /// masks with, so <c>AM#30 |= (DSTS1 &amp; AM#30)</c> cannot change it -
        /// the loop only shifts the mask left by 8 four times, and 0377 shifted
        /// 32 bits is 0. The collector's second value is therefore ZERO for ANY
        /// DSTS1 content, on real hardware as much as here. (011211B-011231B is
        /// the byte-identical instruction-side twin.)</para>
        /// </summary>
        [Test]
        public void Collector_ComposesDsts1Upper_Or_Dsts2Low()
        {
            // Reuse the milestone-6b write-protect route to reach the collector:
            // a store through a read-only page answers TRAPN 44B, whose record is
            // built by 011172B-011210B.
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            Nd3022Model nd3022 = new Nd3022Model();
            cpu.IoSink = nd3022;
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True);
            cpu.Run(10);

            ArrayMicroMemory mem = new ArrayMicroMemory(128 * 1024);
            cpu.Memory = mem;
            const uint LaPage = 4;
            const uint PhysPage = 8;
            mem.Write(Ps * 2, 2, DitPage);
            mem.Write(Psn * 2, 2, 0x4000u | IndexPage);
            mem.Write(CapAddr, 2, 0x4000u | Psn);           // PAC but NO WPM -> read-only
            mem.Write(IndexPage * 2048 + LaPage * 2, 2, PhysPage);

            byte[] program =
            {
                0x1C, 0xC4, 0x00, 0x00, 0x20, 0x20,         // W1 =: absolute 0x2020 (protected store)
                0x00,
            };
            mem.Write(CtxBase + 0, 4, ProgramBase);
            mem.Write(CtxBase + 4 * 18, 4, (MmsChannel.ProccPon << 16) | Ps);
            mem.Write(CtxBase + 4 * 23, 4, 0);
            for (uint i = 0; i < program.Length; i++)
            {
                mem.Bytes[ProgramBase + i] = program[i];
            }

            ushort[] m = nd3022.Nd100Memory;
            m[MsgBase + 0] = 0xFFFF;
            m[MsgBase + 1] = 0xFFFF;
            m[MsgBase + 2] = 1;
            m[MsgBase + 4] = X5Cpu;
            m[MsgBase + 6] = 0x13;
            for (uint i = 7; i < 32; i++)
            {
                m[MsgBase + i] = 0;
            }
            nd3022.Activate(MsgBase);
            cpu.Regs.S2 = 1u << 5;

            // ── INJECT the module status the engine has no hardware for. Bit 15
            // (cache clear active) stays 0 - the init polls already ran, but the
            // walker/collector must not spin either. ──
            cpu.Regs.Dmm.Sts1Upper = 0x0C00;                // memory timeout + illegal partition
            cpu.Regs.Dmm.Sts2 = 0x0005;                     // memory channels 0 and 2
            cpu.Regs.Dmm.Sts1Module[0] = 0x0F;              // per-module parity bytes - the scan's input
            cpu.Regs.Dmm.Sts1Module[1] = 0x11;
            cpu.Regs.Dmm.Sts1Module[2] = 0x22;
            cpu.Regs.Dmm.Sts1Module[3] = 0x44;

            const int ActivateEntry = 0xF78;
            bool reached = false;
            for (int i = 0; i < 20 && !reached; i++)
            {
                cpu.Tick();
                reached = cpu.State.Mpc == ActivateEntry;
            }
            Assert.That(reached, Is.True);
            bool idle = false;
            for (int i = 0; i < 60000 && !idle; i++)
            {
                cpu.Tick();
                idle = cpu.State.Mpc >= IdleLow && cpu.State.Mpc <= IdleHigh;
            }
            Assert.That(idle, Is.True,
                $"must run back to IDLE; parked at CS {Convert.ToString(cpu.State.Mpc, 8)}B");

            TestContext.Out.WriteLine("DIAG record: "
                + $"TRAPN={Convert.ToString(m[MsgBase + 14], 8)}B "
                + $"[19]={m[MsgBase + 19]:X4} [20]={m[MsgBase + 20]:X4} "
                + $"[21]={m[MsgBase + 21]:X4} [22]={m[MsgBase + 22]:X4} "
                + $"[23]={m[MsgBase + 23]:X4} [24]={m[MsgBase + 24]:X4} "
                + $"Con1={cpu.Regs.Dmm.Con1:X}");

            Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x24), "TRAPN 44B (PV) - the collector ran");
            Assert.That(m[MsgBase + 19], Is.EqualTo((ushort)0x0C05),
                "the DSTS halfword = (DSTS1 & 0xFF00) | (DSTS2 & 0x00FF) - 011176B/011177B/011200B");
            Assert.That(((uint)m[MsgBase + 21] << 16) | m[MsgBase + 22], Is.Zero,
                "the CON1 module scan's accumulator is structurally always 0 (011203B-011207B)");
            Assert.That(cpu.ExecCount[0x1282], Is.EqualTo(4),
                "011202B ran four times - one DCON1 module select per cache module (4,3,2,1)");
            Assert.That(cpu.Regs.Dmm.Con1, Is.EqualTo(0xF8u),
                "the trap writer's CON1 scrub (011233B, value 0370) is the LAST write - "
                + "the scan's module select does not survive it");
        }

        /// <summary>The STS1 module multiplexer itself (NEC-01 §3.17.4.2 "Select
        /// cache module no. for bits 0-7"): CON1 bits 0-1 pick which module byte
        /// appears in bits 7-0, the upper half is module-independent.</summary>
        [Test]
        public void Sts1_LowByte_FollowsCon1ModuleSelect()
        {
            MmsChannel dmm = new MmsChannel(false);
            dmm.Sts1Upper = 0x3400;
            dmm.Sts1Module[0] = 0xA1;
            dmm.Sts1Module[1] = 0xB2;
            dmm.Sts1Module[2] = 0xC3;
            dmm.Sts1Module[3] = 0xD4;
            uint[] expected = { 0x34A1, 0x34B2, 0x34C3, 0x34D4 };
            for (uint sel = 0; sel < 4; sel++)
            {
                dmm.Con1Write(sel);
                Assert.That(dmm.Sts1, Is.EqualTo(expected[sel]), $"CON1 module select {sel}");
            }
        }
    }
}
