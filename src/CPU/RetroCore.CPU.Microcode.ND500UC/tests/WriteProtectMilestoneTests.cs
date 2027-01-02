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
    /// MILESTONE 6b: WRITE-PROTECT enforcement through the REAL microcode.
    /// </summary>
    /// <remarks>
    /// <para><b>The pinned model</b> (see TICK-MODEL milestone-6b section):</para>
    /// <list type="bullet">
    /// <item>The write-permit home is the DATA CAPABILITY's bit 15 (WPM,
    ///   ND-05.009.4 Figure 9). The classic microprogram "moves the capability
    ///   WPM bit into the TSB WPM-bit" (ND-05.020.01 Table 12, the PRESENT
    ///   ND-500/1+2 solution); the visible vehicle in CONT-STORE-10611 is the
    ///   walker's DCSEG write 012135-012137 (`DCSEG := 340B AND NOT (cap >> 8)`
    ///   - CSEG bits 7-5 = complement of capability bits 15-13, NEC-01
    ///   §3.17.8.11: bit 7 "0: Write permitted") right before D,DTSB.</item>
    /// <item>A WRITE through a protected entry raises DMSTS.WRPV (bit 10) +
    ///   MWTR (locked) WITHOUT TSEF, and S2 bit 9 (data failure - NEC-01
    ///   §3.17.3). The sorter's MM triage routes DSTS0.4=1 + DMSTS.23=0 +
    ///   DMSTS.6(TSEF)=0 to the 011142 subtype-10B word and the 011146
    ///   protect-class arm - the SAME arm the zero-capability walk exit uses
    ///   (012405, subtype 22B).</item>
    /// <item>The stop is <b>TRAPN 44B</b> = the architectural PV trap (trap 36,
    ///   ND-05.009.4 trap list; ND-05.020.01: "PV ... is set by the
    ///   microprogram when a segment without a capability is accessed, or when
    ///   an ALT or WRITE protection is violated"). NOT 45B - that is THM (trap
    ///   handler missing, trap 37). The 44B record is the carved 7-slot
    ///   failure-class record (CARVE-ANSWER-CLASSIC-TRAPWRITER-S2-CONTROL,
    ///   011331-011337 + tail 011316): REAL addr @ hw 17-20, LOGICAL addr @
    ///   21-22, DSTS1/2 composite @ 23, DSTS0 @ 24, collect state @ 25-26,
    ///   DMSTS @ 27-30, composed status @ 31.</item>
    /// </list>
    /// </remarks>
    [TestFixture]
    public class WriteProtectMilestoneTests
    {
        private const int IdleLow = 0x120C;         // 011014B
        private const int IdleHigh = 0x1211;        // 011021B
        private const uint MsgBase = 0x40;

        private const ushort X5Cpu = 2;
        private const uint CtxBase = (uint)(X5Cpu + 1) * 0x100;

        private const uint ProgramBase = 0x600;     // physical program (IPROCC.PON = 0)

        // ── classic MM tables (PSTBASE = 0), same layout as the milestone-6
        // translation tests ──
        private const uint Ps = 1;
        private const uint DitPage = 2;
        private const uint Psn = 3;
        private const uint IndexPage = 1;
        private const uint DataLaPage = 4;
        private const uint DataPhysPage = 6;

        private const uint LoadLa = DataLaPage * 2048 + 0x20;       // logical 0x2020
        private const uint StoreLa = DataLaPage * 2048 + 0x40;      // logical 0x2040
        private const uint LoadPhys = DataPhysPage * 2048 + 0x20;   // physical 0x3020
        private const uint StorePhys = DataPhysPage * 2048 + 0x40;  // physical 0x3040
        private const uint Value = 0xCAFEBABEu;

        /// <summary>
        /// Boots to IDLE and stages a translated 3START whose data segment 0
        /// capability optionally DENIES writes (WPM bit 15 clear).
        /// </summary>
        private static CpuND500UC ActivatedStart(byte[] program, bool writePermit,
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

            mem.Write(Ps * 2, 2, DitPage);                  // PST[1] = direct -> DIT page
            mem.Write(Psn * 2, 2, 0x4000u | IndexPage);     // PST[3] = single-index
            // DIT dom 0, DATA cap seg 0: PSN, WPM (bit 15) per parameter -
            // clearing it makes the whole segment READ-ONLY (ND-05.009.4 fig 9).
            mem.Write(DitPage * 2048 + 64, 2, (writePermit ? 0x8000u : 0u) | Psn);
            mem.Write(IndexPage * 2048 + DataLaPage * 2, 2, DataPhysPage);

            mem.Write(CtxBase + 0, 4, ProgramBase);         // slot 1: P
            mem.Write(CtxBase + 16, 4, 0x11111111);         // slot 5: X#0 = W1
            mem.Write(CtxBase + 4 * 18, 4, (MmsChannel.ProccPon << 16) | Ps);   // AL#17: data paging on
            mem.Write(CtxBase + 4 * 23, 4, 0);              // AM#15 main domain
            mem.Write(CtxBase + 4 * 24, 4, 0);              // AM#14 alternative domain

            for (uint i = 0; i < program.Length; i++)
            {
                mem.Bytes[ProgramBase + i] = program[i];
            }
            mem.Write(LoadPhys, 4, Value);

            ushort[] m = nd3022.Nd100Memory;
            m[MsgBase + 0] = 0xFFFF;
            m[MsgBase + 1] = 0xFFFF;
            m[MsgBase + 2] = 1;                     // N5STA = 1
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
        /// THE MILESTONE: a READ from the read-only page works (through a real
        /// TSB-miss walk), the following STORE is refused - the real sorter
        /// takes the 011142 subtype-10B route into the 011146 protect-class arm
        /// and the trap writer answers the carved 44B (PV) record. Nothing
        /// lands in memory at either the logical or the physical store address.
        /// </summary>
        [Test]
        public void Real3Start_StoreToReadOnlyPage_ReadWorks_StoreAnswers44B()
        {
            byte[] program =
            {
                0x0C, 0xC4, 0x00, 0x00, 0x20, 0x20,     // W1 := absolute 0x2020 (read - allowed)
                0x20, 0xC4, 0x00, 0x00, 0x20, 0x40,     // W1 =: absolute 0x2040 (write - PROTECTED)
                0x00,
            };
            CpuND500UC cpu = ActivatedStart(program, writePermit: false,
                out Nd3022Model nd3022, out ArrayMicroMemory mem);
            uint address = RunToIdle(cpu, 0x1262);          // 011142B, after the walk of the load

            // The read completed through the walk; the store never landed.
            Assert.That(cpu.Regs.X[0], Is.EqualTo(Value), "W1 loaded - READ from a read-only page is legal");
            Assert.That(mem.Read(StorePhys, 4), Is.Zero, "store blocked at the PHYSICAL address");
            Assert.That(mem.Read(StoreLa, 4), Is.Zero, "store blocked at the LOGICAL address too");
            Assert.That(cpu.Regs.Dmm.TsbMisses, Is.EqualTo(1), "one walk (the load's page miss)");
            Assert.That(cpu.Regs.Dmm.ProtectFaults, Is.EqualTo(1), "one WRPV edge (the store probe)");

            // The sorter's protect route executed: 011142 (subtype 10B), the
            // 011146 arm, the D-side collector 011172 and the 44B/51B record
            // writer 011331.
            Assert.That(cpu.ExecCount[0x1262], Is.GreaterThan(0), "011142: TSEF=0 -> subtype 10B word");
            Assert.That(cpu.ExecCount[0x1266], Is.GreaterThan(0), "011146: protect-class arm entry");
            Assert.That(cpu.ExecCount[0x127A], Is.GreaterThan(0), "011172: D-side failure collector");
            Assert.That(cpu.ExecCount[0x12D9], Is.GreaterThan(0), "011331: the 44B/51B record writer");

            ushort[] m = nd3022.Nd100Memory;
            Assert.That(m[MsgBase + 2], Is.EqualTo((ushort)3), "N5STA = 3 - answered in place");
            Assert.That(m[MsgBase + 9], Is.EqualTo((ushort)2), "STOPR = 2");
            Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x24),
                "TRAPN = 44B - PV, architectural trap 36 (NOT 45B, which is THM)");
            // Restart-P and P = the STORE instruction (the load completed and
            // P advanced; the store's decode probe faulted).
            Assert.That(((uint)m[MsgBase + 10] << 16) | m[MsgBase + 11], Is.EqualTo(ProgramBase + 6),
                "restart P (hw 12-13) = the store instruction's start");
            Assert.That(((uint)m[MsgBase + 12] << 16) | m[MsgBase + 13], Is.EqualTo(ProgramBase + 6),
                "P (hw 14-15) = same - the store never completed");

            // ── the carved 44B failure-class record (011331-011337 + 011316) ──
            Assert.That(((uint)m[MsgBase + 15] << 16) | m[MsgBase + 16], Is.EqualTo(LoadPhys >> 1),
                "hw 17-20 = DRADDR (24-bit REAL halfword address of the LAST SUCCESSFUL translation = the load)");
            Assert.That(((uint)m[MsgBase + 17] << 16) | m[MsgBase + 18], Is.EqualTo(StoreLa),
                "hw 21-22 = DLADDR = the protected store's LOGICAL address");
            Assert.That(m[MsgBase + 19], Is.Zero, "hw 23 = DSTS1/DSTS2 composite (no memory-module errors)");
            Assert.That(m[MsgBase + 20], Is.EqualTo((ushort)0x90), "hw 24 = DSTS0 (bit 4 = MM trap pending, bit 7 = blocked)");
            TestContext.Out.WriteLine($"hw 25-26 (collect-loop state) = {m[MsgBase + 21]:X4} {m[MsgBase + 22]:X4}");
            // DMSTS: PAMT=1 (normal mode) | NEWS=0x80 (not a new segment) |
            // MWTR=0x100 (locked) | WRPV=0x400 | PQN=0x800 - and NO TSEF.
            Assert.That(((uint)m[MsgBase + 23] << 16) | m[MsgBase + 24], Is.EqualTo(0xD81u),
                "hw 27-30 = DMSTS with WRPV (bit 10) set and TSEF (bit 6) CLEAR");
            // TRAPINF = 47H (5109 sheet 6): bit 0, the word with the store has EOP (000011B), bit 1, a write, which the swapper reads
            // as message bit 9; bits 2 and 6 are active low and rest on one.
            Assert.That(m[MsgBase + 25], Is.EqualTo((ushort)0x4708),
                "hw 31 = composed status = TRAPINF(47H: EOP, write, trace counts, no outside request)<<8 | subtype 10B");

            Assert.That(address, Is.EqualTo(StoreLa), "DLADDR latched the protect fault LA");
            Assert.That(cpu.Regs.S2, Is.Zero, "S2 clean at IDLE");
        }

        /// <summary>
        /// A loop whose index is on a page that may only be read. The loops store the index after PRF,CEOPT, in the word with the PRF,WFIN
        /// that moves P to the next instruction (002254B, 002323B). The refused store still belongs to the loop: the LOOP bit of
        /// the trap information word sends the trap routine to saved P (011107B, 011103B).
        /// </summary>
        /// <param name="program">The loop; the index is at 2020H.</param>
        [TestCase(new byte[] { 0xBF, 0xC4, 0x00, 0x00, 0x20, 0x20, 0x1F, 0x10, 0x00 }, Description = "W LOOPI that jumps")]
        [TestCase(new byte[] { 0xBF, 0xC4, 0x00, 0x00, 0x20, 0x20, 0x02, 0x10, 0x00 }, Description = "W LOOPI that ends")]
        [TestCase(new byte[] { 0xFD, 0x25, 0xC4, 0x00, 0x00, 0x20, 0x20, 0x02, 0x10, 0x00 }, Description = "W LOOPD that jumps")]
        [TestCase(new byte[] { 0xFD, 0x1D, 0xC4, 0x00, 0x00, 0x20, 0x20, 0xD1, 0x10, 0x00 }, Description = "D LOOPI: stored in two words, the first before PRF,WFIN")]
        public void LoopWithAReadOnlyIndex_TheTrapIsInTheLoop(byte[] program)
        {
            CpuND500UC cpu = ActivatedStart(program, writePermit: false,
                out Nd3022Model nd3022, out ArrayMicroMemory mem);
            mem.Write(LoadPhys, 4, 5);

            RunToIdle(cpu);

            ushort[] m = nd3022.Nd100Memory;
            Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x24), "44B, protect violation");
            Assert.That(mem.Read(LoadPhys, 4), Is.EqualTo(5u), "the index is not stored");
            Assert.That((((uint)m[MsgBase + 10] << 16) | m[MsgBase + 11], ((uint)m[MsgBase + 12] << 16) | m[MsgBase + 13]),
                Is.EqualTo((ProgramBase, ProgramBase)), "where to start again, and P");
        }

        /// <summary>
        /// The WALK-path enforcement: the very FIRST access is the protected
        /// store. The miss walks first (the walker fills the TSB entry with the
        /// capability's permits via DCSEG), the restart hits the entry and the
        /// WRITE faults WRPV - a write through a read-only entry is refused on
        /// the walk path too, never silently written.
        /// </summary>
        [Test]
        public void Real3Start_StoreFirst_WalkThenProtect_Answers44B()
        {
            byte[] program =
            {
                0x20, 0xC4, 0x00, 0x00, 0x20, 0x40,     // W1 =: absolute 0x2040 - PROTECTED, unwalked page
                0x00,
            };
            CpuND500UC cpu = ActivatedStart(program, writePermit: false,
                out Nd3022Model nd3022, out ArrayMicroMemory mem);
            cpu.Regs.X[0] = 0;      // (context X#0 overrides at start anyway)
            RunToIdle(cpu);

            // One real walk (TSEF), then the restart's probe hits and faults WRPV.
            Assert.That(cpu.Regs.Dmm.TsbMisses, Is.EqualTo(1), "the first probe missed -> real walk");
            Assert.That(cpu.Regs.Dmm.ProtectFaults, Is.EqualTo(1), "the restarted probe faulted WRPV");
            Assert.That(cpu.ExecCount[0x143C], Is.GreaterThan(0), "012074: the real walker ran first");
            Assert.That(cpu.ExecCount[0x146C], Is.GreaterThan(0), "012154: D,DTSB write (permits from DCSEG)");
            Assert.That(cpu.ExecCount[0x1262], Is.GreaterThan(0), "011142: then the protect route");

            Assert.That(mem.Read(StorePhys, 4), Is.Zero, "nothing written at the physical address");
            Assert.That(mem.Read(StoreLa, 4), Is.Zero, "nothing written at the logical address");

            ushort[] m = nd3022.Nd100Memory;
            Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x24), "TRAPN = 44B (PV)");
            Assert.That(((uint)m[MsgBase + 10] << 16) | m[MsgBase + 11], Is.EqualTo(ProgramBase),
                "restart P = the store instruction");
            Assert.That(((uint)m[MsgBase + 17] << 16) | m[MsgBase + 18], Is.EqualTo(StoreLa),
                "hw 21-22 = DLADDR = the store LA");
            // The real address register has the last access that was carried out: the last word of the process block that the start read with paging off
            // (offset 124B). The table reads of the walk are made while the address registers are held. INFERRED: that a refused store does not load it.
            Assert.That(((uint)m[MsgBase + 15] << 16) | m[MsgBase + 16], Is.EqualTo((CtxBase + 0x54) >> 1),
                "hw 17-20 = DRADDR = the last word read when the process started");
            Assert.That(((uint)m[MsgBase + 23] << 16) | m[MsgBase + 24], Is.EqualTo(0xD81u),
                "hw 27-30 = DMSTS with WRPV, no TSEF");
        }

        /// <summary>
        /// A WRITE-PERMITTED capability keeps the store working - the permit
        /// path is capability-driven, not a blanket block (regression guard for
        /// the enforcement change).
        /// </summary>
        [Test]
        public void Real3Start_WritePermittedCapability_StoreStillLands()
        {
            byte[] program =
            {
                0x0C, 0xC4, 0x00, 0x00, 0x20, 0x20,
                0x20, 0xC4, 0x00, 0x00, 0x20, 0x40,
                0x00,
            };
            CpuND500UC cpu = ActivatedStart(program, writePermit: true,
                out Nd3022Model nd3022, out ArrayMicroMemory mem);
            RunToIdle(cpu);

            Assert.That(mem.Read(StorePhys, 4), Is.EqualTo(Value), "store landed (WPM set)");
            Assert.That(cpu.Regs.Dmm.ProtectFaults, Is.Zero, "no protect edge");
            Assert.That(nd3022.Nd100Memory[MsgBase + 14], Is.EqualTo((ushort)0x21),
                "normal illegal-instruction stop (41B) - the run was clean");
        }

        /// <summary>
        /// BMOVE's DESTINATION (its MIDDLE operand, <c>t BMOVE &lt;src&gt;,&lt;dest&gt;,
        /// &lt;count/W&gt;</c>) faults as a WRITE. The decode-time operand probe used
        /// to present all three BMOVE operands as reads, so a destination on a page
        /// that does not exist yet reached the swapper as a READ fault, and a read of
        /// a never-written page answers NO SUCH PAGE instead of allocating it
        /// (LALLOPAGE is only asked for on a write). Measured on the SINTRAN
        /// microcode lane 2026-09-19: CONVERT-DOM's `by bmove @b.0x14,r1.(0x0),$0x800`
        /// at 0x08006293 into its output segment 9 (0x48001800) retried as a read
        /// until NO SUCH PAGE; the functional lane reports the same fault as WRITE
        /// and converts. Here the destination page 5 has no index entry, so the
        /// walk ends in a page fault; the composed status (hw 31) carries TRAPINF,
        /// whose bit 1 (message bit 9) is the write bit the swapper reads.
        /// </summary>
        [Test]
        public void Real3Start_BmoveDestinationFaultsAsWrite()
        {
            byte[] program =
            {
                0xFD, 0x20,                             // BY BMOVE (176440B)
                0xC4, 0x00, 0x00, 0x20, 0x20,           //   src  = absolute 0x2020 (page 4, mapped)
                0xC4, 0x00, 0x00, 0x28, 0x40,           //   dest = absolute 0x2840 (page 5, NO index entry)
                0x04,                                   //   count = 4
                0x00,
            };
            CpuND500UC cpu = ActivatedStart(program, writePermit: true,
                out Nd3022Model nd3022, out ArrayMicroMemory mem);
            RunToIdle(cpu);

            ushort[] m = nd3022.Nd100Memory;
            // The 46B page-fault record (TRAP_GEN4, CARVE-ANSWER-TRAP-RECORD-OFFSETS-AND-
            // MMS-BITS 0.2): link 17-20 = fault LA, link 21 = physical segment, link 22-23
            // = the status word, whose high byte of its first halfword is TRAPINF
            // (measured on the bug: 0x0102 = TRAPINF 1 read | subtype 2).
            TestContext.Out.WriteLine($"TRAPN={m[MsgBase + 14]:X4} LA={m[MsgBase + 15]:X4}{m[MsgBase + 16]:X4} PSN={m[MsgBase + 17]:X4} status={m[MsgBase + 18]:X4}{m[MsgBase + 19]:X4}");
            Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x26), "TRAPN = 46B, page fault");
            Assert.That(((uint)m[MsgBase + 15] << 16) | m[MsgBase + 16], Is.EqualTo(0x2840u),
                "link 17-20 = fault LA = the BMOVE destination");
            Assert.That((m[MsgBase + 18] >> 8) & 2, Is.EqualTo(2),
                "status TRAPINF bit 1 (message bit 9) = the fault came from a WRITE (the destination)");
        }

        /// <summary>
        /// T2.3 (LINKER-B01 at B0015B30, 2026-09-19): the not-taken exit of a
        /// W LOOPI:H must not decode the bytes INSIDE the loop instruction. The
        /// exit runs 002255B `DP := P` (P = start + 3, the boundary before the
        /// halfword displacement) -> 002326B PRF,CLEAR -> 002327B PRF,START ->
        /// 002325B `SPAREBIT JMPMAP PRF,EOP`, and the EOP's item-83 step-over
        /// then moves on to the loop's byte end. But the PRF,START decode of the
        /// displacement bytes probes its operands FIRST: when the garbage decode
        /// has a memory operand on a missing page, the probe faults before the
        /// EOP ever steps over. LINKER's `E1 60 68 FD 17` decodes `FD 17 ...` into
        /// an ALT operand at 0x03B45BD2 and faulted there forever. The register-
        /// operand guard tests never saw it: their displacement bytes decode to
        /// nothing that probes memory, and they run with paging off.
        /// Here the displacement is `0C C4`, so the bytes from start+3 decode as
        /// `W1 := absolute 0x2840` (page 5, no index entry). W1 (0x11111111)
        /// already exceeds W2 (0), so the loop exits at once; the successor at
        /// start+5 is the `00` illegal stop.
        /// </summary>
        [Test]
        public void Real3Start_LoopiHExit_DoesNotProbeTheDisplacementBytes()
        {
            byte[] program =
            {
                0xE1, 0xD0, 0xD1, 0x0C, 0xC4,           // W LOOPI:H W1,W2,<disp 0x0CC4> (not taken)
                0x00, 0x00, 0x28, 0x40,                 // start+5: 00 = illegal stop; with the bug the
                                                        // decode at start+3 reads `0C C4 00 00 28 40`
                0x00,
            };
            CpuND500UC cpu = ActivatedStart(program, writePermit: true,
                out Nd3022Model nd3022, out ArrayMicroMemory _);
            RunToIdle(cpu);

            ushort[] m = nd3022.Nd100Memory;
            uint restartP = ((uint)m[MsgBase + 10] << 16) | m[MsgBase + 11];
            TestContext.Out.WriteLine($"TRAPN={m[MsgBase + 14]:X4} restartP=0x{restartP:X8} misses={cpu.Regs.Dmm.TsbMisses}");
            Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x21),
                "TRAPN = 41B (the illegal stop at start+5) - NOT 46B from probing the displacement bytes");
            Assert.That(restartP, Is.EqualTo(ProgramBase + 5),
                "the stop is at the loop's byte end, start + 5");
            Assert.That(cpu.Regs.Dmm.TsbMisses, Is.Zero, "no data access at all - the garbage decode never probed");
        }

        // ───────────────────── the differential oracle ─────────────────────

        /// <summary>
        /// Oracle (read side): loads from a read-only segment match the
        /// functional CPU exactly - protection must not disturb reads. The
        /// microword side takes its real TSB-miss walk per case.
        /// </summary>
        [Test]
        public void Oracle_ReadOnlySegment_LoadsMatch()
        {
            OracleRunner.MmuPage[] map = { new OracleRunner.MmuPage(4, 16) };
            OracleRunner.Tally tally = new OracleRunner.Tally("MMU read-only loads");
            uint[] values = { 0u, 0x12345678u, 0xFFFFFFFFu, 0x80000000u };
            uint la = 4 * 2048 + 0x30;
            uint ph = 16 * 2048 + 0x30;
            for (int i = 0; i < values.Length; i++)
            {
                OracleRunner.Result r = OracleRunner.RunBoth(
                    new byte[] { 0x0C, 0xC4, (byte)(la >> 24), (byte)(la >> 16), (byte)(la >> 8), (byte)la },
                    new OracleState(),
                    new[] { new OracleRunner.MemCell(ph, 4, values[i]) },
                    null, map, dataWritePermit: false);
                tally.Count($"W1:=abs RO {values[i]:X8}", r);
            }
            tally.AssertAndPrint();
        }

        /// <summary>
        /// Oracle (write side): BOTH CPUs refuse a store to a write-protected
        /// segment and classify it as PV / 44B. The functional CpuND500 checks
        /// DC_WRP in the capability (CpuND500.MMU.cs: MM_PVWVIOL +
        /// TriggerProtectionViolation -> ST trap bit 36 = PV = TRAPN 44B); the
        /// microword engine answers the carved 44B stop (asserted in the
        /// full-path tests above). Compared here: the refusal (memory byte-
        /// identical and UNCHANGED on both sides) and the PV classification.
        /// </summary>
        [Test]
        public void Oracle_WriteProtect_BothSidesRefuseAndClassifyPV()
        {
            // ── microword side: full 3START, store to the read-only page ──
            byte[] program =
            {
                0x20, 0xC4, 0x00, 0x00, 0x20, 0x40,     // W1 =: absolute 0x2040
                0x00,
            };
            CpuND500UC micro = ActivatedStart(program, writePermit: false,
                out Nd3022Model nd3022, out ArrayMicroMemory microMem);
            RunToIdle(micro);
            Assert.That(microMem.Read(StorePhys, 4), Is.Zero, "micro: store refused");
            Assert.That(nd3022.Nd100Memory[MsgBase + 14], Is.EqualTo((ushort)0x24), "micro: TRAPN 44B (PV)");

            // ── functional side: same mapping, same read-only capability ──
            RetroCore.SystemBus.SystemBus mem = FunctionalMemory.Create(1024 * 1024);
            RetroCore.CPU.ND500.CpuND500 func = new RetroCore.CPU.ND500.CpuND500(
                new RetroCore.CPU.ND500.Registers(), mem);

            const uint pstp = 0x80000;
            const uint ptPage = 0x81000 / 2048;
            func.PSTP = pstp;
            // PST[PSN] single-index (bits 31-30 = 01) -> page table; PTE[4] = phys page 6.
            WriteBe(mem, pstp + Psn * 4, (1u << 30) | ptPage);
            WriteBe(mem, ptPage * 2048 + DataLaPage * 4, DataPhysPage);
            func.SetDataCapability(0, 0, (ushort)Psn);          // NO DC_WRP - read-only segment
            func.EnableDataMMU();

            const uint funcProgram = 0x5000;
            for (uint i = 0; i < program.Length; i++)
            {
                mem.WriteMemory(funcProgram + i, program[i]);
            }
            RetroCore.CPU.ND500.IND500Cpu ifunc = func;
            ifunc.WriteRegister(RetroCore.CPU.ND500.IND500Cpu.ND500Register.P, funcProgram);
            ifunc.WriteRegister(RetroCore.CPU.ND500.IND500Cpu.ND500Register.I1, Value);
            func.regs.PC = funcProgram;

            // Run the store; the PV trap aborts it (no THA handler, no trap
            // sink -> the CPU halts with the ST PV bit latched; some fatal-trap
            // paths throw CPUException - either way the ST bit is the signal).
            try
            {
                for (int i = 0; i < 100; i++)
                {
                    func.ExecuteOne();
                    if (func.regs.ST.PV)
                    {
                        break;
                    }
                }
            }
            catch (Exception e)
            {
                TestContext.Out.WriteLine($"functional halted with: {e.Message}");
            }
            Assert.That(func.regs.ST.PV, Is.True, "functional: ST trap bit 36 (PV = TRAPN 44B) latched");
            Assert.That(ReadBe(mem, StorePhys), Is.Zero, "functional: store refused at the physical address");
            Assert.That(ReadBe(mem, StoreLa), Is.Zero, "functional: store refused at the logical address");

            TestContext.Out.WriteLine("write-protect oracle: both sides refused the store and classified PV (44B)");
        }

        private static void WriteBe(RetroCore.SystemBus.SystemBus mem, uint addr, uint value)
        {
            for (int i = 0; i < 4; i++)
            {
                mem.WriteMemory(addr + (uint)i, (byte)(value >> ((3 - i) * 8)));
            }
        }

        private static uint ReadBe(RetroCore.SystemBus.SystemBus mem, uint addr)
        {
            uint v = 0;
            for (int i = 0; i < 4; i++)
            {
                v = (v << 8) | (uint)(mem.ReadMemory(addr + (uint)i) & 0xFF);
            }
            return v;
        }
    }
}
