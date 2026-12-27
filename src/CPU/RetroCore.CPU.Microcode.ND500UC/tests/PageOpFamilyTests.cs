//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// MILESTONE 12 - the WIP/PGU page-op family through the REAL microcode:
    /// RPGU/RWIP (bit + group reads), ZPGU/ZWIP (clear bit), CPGU/CWIP (clear
    /// table). Entries 000353B-000362B, bodies 010562B-010656B in
    /// CONT-STORE-10611 (see the DispatchMap500 milestone-12 block for the
    /// word-by-word carve). These are the swapper's page bookkeeping ops -
    /// the fn-3 slot-table-initialization path issues zpgu/zwip per released
    /// page (SWAPPER-K01 PSEG 1000061017/1000061022).
    /// </summary>
    /// <remarks>
    /// The PUWP model under test (TICK-MODEL items 75-78): per-channel PGU/WIP
    /// tables of 1024 x 16-bit groups (16 Kbit = 32 MB of 2KB pages -
    /// ND-30.013.02 §3.17.8.4), the MCNTR bit-9 broadside strobe with the
    /// PROCC bit-7 SWIP table select, the presentation idiom (sub 010562:
    /// DP := physical address, MMOD bit 5, AD,ILC PASSAA), and the IMSTS/DMSTS
    /// dynamic PUS/WIP bits 3-4 the BIT reads extract. Differential cases run
    /// the functional CpuND500 as the answer key (its single-table
    /// GetPGUBit/SetPGUBit model is seeded on both channels here - the
    /// microcode ORs the two channels, so identical seeds compare exactly).
    /// </remarks>
    [TestFixture]
    public class PageOpFamilyTests
    {
        // Instruction encodings (ND-05.009.4 §16.16-16.22; octal codes
        // 177210B+/177214B+/177220B/177224B+/177230B+/177234B/177432B/177433B).
        private const byte OpFe = 0xFE;
        private const byte OpFf = 0xFF;

        private static byte[] RpguBit(byte operand) => new byte[] { OpFe, 0x88, operand };   // BI1 RPGU
        private static byte[] RpguGroup(byte operand) => new byte[] { OpFe, 0x8C, operand }; // H1 RPGU
        private static byte[] Zpgu(byte operand) => new byte[] { OpFe, 0x90, operand };      // BI ZPGU
        private static byte[] RwipBit(byte operand) => new byte[] { OpFe, 0x94, operand };   // BI1 RWIP
        private static byte[] RwipGroup(byte operand) => new byte[] { OpFe, 0x98, operand }; // H1 RWIP
        private static byte[] Zwip(byte operand) => new byte[] { OpFe, 0x9C, operand };      // BI ZWIP
        private static byte[] Cpgu() => new byte[] { OpFf, 0x1A };
        private static byte[] Cwip() => new byte[] { OpFf, 0x1B };

        // ------------------------------------------------------------------
        // GROUP reads (Hn RPGU / Hn RWIP): body 010614/010616 - broadside
        // strobes on both channels, collect 010623 ORs them into Rn.
        // ------------------------------------------------------------------

        [Test]
        public void RpguGroup_OrsBothChannels_IntoRn()
        {
            OracleState end = OracleRunner.RunMicroOnly(RpguGroup(2), new OracleState(),
                null, null, out _, privileged: true,
                microSetup: cpu =>
                {
                    cpu.Regs.Imm.PguTable[2] = 0x0F00;
                    cpu.Regs.Dmm.PguTable[2] = 0x00F0;
                    // Canary: the WIP tables must NOT show through a PGU read.
                    cpu.Regs.Imm.WipTable[2] = 0x8000;
                    cpu.Regs.Dmm.WipTable[2] = 0x0001;
                });
            Assert.That(end.X[0], Is.EqualTo(0x0FF0u), "Rn = I-PGU group OR D-PGU group");
            Assert.That(end.Zro, Is.Zero, "nonzero group clears Z (manual: group = 0 -> Z)");
        }

        [Test]
        public void RpguGroup_EmptyGroup_ReadsZero_SetsZ()
        {
            OracleState end = OracleRunner.RunMicroOnly(RpguGroup(3), new OracleState(),
                null, null, out _, privileged: true,
                microSetup: cpu =>
                {
                    cpu.Regs.Imm.PguTable[2] = 0xFFFF;      // a NEIGHBOR group must not leak
                });
            Assert.That(end.X[0], Is.Zero);
            Assert.That(end.Zro, Is.EqualTo(1), "group = 0 -> Z (ND-05.009.4 §16.20)");
        }

        [Test]
        public void RwipGroup_ReadsWipTables_NotPgu()
        {
            OracleState end = OracleRunner.RunMicroOnly(RwipGroup(5), new OracleState(),
                null, null, out _, privileged: true,
                microSetup: cpu =>
                {
                    cpu.Regs.Imm.WipTable[5] = 0x1234;
                    cpu.Regs.Dmm.WipTable[5] = 0x4321;
                    cpu.Regs.Imm.PguTable[5] = 0x8888;      // canary
                });
            Assert.That(end.X[0], Is.EqualTo(0x1234u | 0x4321u));
        }

        // ------------------------------------------------------------------
        // BIT reads (BIn RPGU / BIn RWIP): body 010572/010574 - the presented
        // page's PUS/WIP status bits (IMSTS/DMSTS bits 3/4), C,ALU delivery
        // 0 / 0+carry=1 through ORD.
        // ------------------------------------------------------------------

        [Test]
        public void RpguBit_SetInOneChannel_ReadsOne()
        {
            // Page 037B: bit 15 of group 1 (page = group*16 + bit).
            OracleState end = OracleRunner.RunMicroOnly(RpguBit(0x1F), new OracleState(),
                null, null, out _, privileged: true,
                microSetup: cpu =>
                {
                    cpu.Regs.Dmm.PguTable[1] = 0x8000;      // D side only - the OR must see it
                });
            Assert.That(end.X[0], Is.EqualTo(1u), "set PGU bit reads 1");
            Assert.That(end.Zro, Is.Zero);
        }

        [Test]
        public void RpguBit_Clear_ReadsZero_SetsZ()
        {
            OracleState end = OracleRunner.RunMicroOnly(RpguBit(0x1F), new OracleState(),
                null, null, out _, privileged: true,
                microSetup: cpu =>
                {
                    cpu.Regs.Dmm.PguTable[1] = 0x7FFF;      // every OTHER bit of the group
                    cpu.Regs.Imm.WipTable[1] = 0x8000;      // the WIP twin must not show
                });
            Assert.That(end.X[0], Is.Zero);
            Assert.That(end.Zro, Is.EqualTo(1), "bit = 0 -> Z");
        }

        [Test]
        public void RwipBit_SetViaInstructionChannel_ReadsOne()
        {
            OracleState end = OracleRunner.RunMicroOnly(RwipBit(0x10), new OracleState(),
                null, null, out _, privileged: true,
                microSetup: cpu =>
                {
                    cpu.Regs.Imm.WipTable[1] = 0x0001;      // page 16 = group 1 bit 0, I side
                });
            Assert.That(end.X[0], Is.EqualTo(1u));
        }

        // ------------------------------------------------------------------
        // ZPGU/ZWIP: clear ONE bit in BOTH channels' selected table, leave
        // everything else alone. Flags unaffected (no ST,SAVA on the path).
        // ------------------------------------------------------------------

        [Test]
        public void Zpgu_ClearsBit_InBothChannels_PguOnly_FlagsUntouched()
        {
            // Page 25B = 21 = group 1 bit 5. NOTE the operand is a SHORT
            // CONSTANT (6-bit, sign-extended) - page numbers above 31 need a
            // data-part constant specifier; 0x25 as a specifier byte would
            // decode as -27, not 37 (found the hard way).
            OracleState seed = new OracleState { Cry = 1, Sgn = 1 };
            OracleState end = OracleRunner.RunMicroOnly(Zpgu(0x15), seed,
                null, null, out _, privileged: true,
                microSetup: cpu =>
                {
                    cpu.Regs.Imm.PguTable[1] = 0xFFFF;
                    cpu.Regs.Dmm.PguTable[1] = 0x0020;      // only the target bit
                    cpu.Regs.Imm.WipTable[1] = 0xFFFF;      // canaries
                    cpu.Regs.Dmm.WipTable[1] = 0xFFFF;
                    cpu.Regs.Imm.PguTable[2] = 0xFFFF;
                },
                microInspect: cpu =>
                {
                    Assert.That(cpu.Regs.Imm.PguTable[1], Is.EqualTo((ushort)0xFFDF), "I-PGU bit 5 cleared");
                    Assert.That(cpu.Regs.Dmm.PguTable[1], Is.EqualTo((ushort)0x0000), "D-PGU bit 5 cleared");
                    Assert.That(cpu.Regs.Imm.WipTable[1], Is.EqualTo((ushort)0xFFFF), "WIP untouched by ZPGU");
                    Assert.That(cpu.Regs.Dmm.WipTable[1], Is.EqualTo((ushort)0xFFFF));
                    Assert.That(cpu.Regs.Imm.PguTable[2], Is.EqualTo((ushort)0xFFFF), "neighbor group untouched");
                });
            Assert.That(end.Cry, Is.EqualTo(1), "data status unaffected (ND-05.009.4 §16.21)");
            Assert.That(end.Sgn, Is.EqualTo(1));
        }

        [Test]
        public void Zwip_ClearsBit_InBothChannels_WipOnly()
        {
            OracleRunner.RunMicroOnly(Zwip(0x03), new OracleState(),            // page 3 = group 0 bit 3
                null, null, out _, privileged: true,
                microSetup: cpu =>
                {
                    cpu.Regs.Imm.WipTable[0] = 0x000F;
                    cpu.Regs.Dmm.WipTable[0] = 0xFFFF;
                    cpu.Regs.Imm.PguTable[0] = 0xFFFF;      // canary
                },
                microInspect: cpu =>
                {
                    Assert.That(cpu.Regs.Imm.WipTable[0], Is.EqualTo((ushort)0x0007), "I-WIP bit 3 cleared");
                    Assert.That(cpu.Regs.Dmm.WipTable[0], Is.EqualTo((ushort)0xFFF7), "D-WIP bit 3 cleared");
                    Assert.That(cpu.Regs.Imm.PguTable[0], Is.EqualTo((ushort)0xFFFF), "PGU untouched by ZWIP");
                });
        }

        // ------------------------------------------------------------------
        // CPGU/CWIP: the whole-table sweep (loop 010651-010656; 1024 groups,
        // first presentation lands on group 0 through the 32-bit wrap of the
        // -100000B start cursor).
        // ------------------------------------------------------------------

        [Test]
        public void Cpgu_ClearsWholePguTable_BothChannels_WipSurvives()
        {
            OracleRunner.RunMicroOnly(Cpgu(), new OracleState(),
                null, null, out _, privileged: true,
                microSetup: cpu =>
                {
                    cpu.Regs.Imm.PguTable[0] = 0xFFFF;      // group 0 - the wrap arithmetic's landing spot
                    cpu.Regs.Imm.PguTable[123] = 0x0001;
                    cpu.Regs.Dmm.PguTable[1023] = 0x8000;   // the last group before the bit-25 stop
                    cpu.Regs.Imm.WipTable[123] = 0xBEEF;    // canary
                },
                microInspect: cpu =>
                {
                    // The instruction stream at 0x5000 lives in physical page
                    // 10 - the fetches AFTER the sweep legitimately re-mark
                    // that page's I-PGU bit (hardware-set on use), so group 0
                    // is checked with page 10 masked out.
                    Assert.That(cpu.Regs.Imm.PguTable[0] & ~(1 << 10), Is.Zero);
                    Assert.That(cpu.Regs.Imm.PguTable[123], Is.Zero);
                    Assert.That(cpu.Regs.Dmm.PguTable[1023], Is.Zero);
                    Assert.That(cpu.Regs.Imm.WipTable[123], Is.EqualTo((ushort)0xBEEF), "WIP survives CPGU");
                },
                budgetOverride: 40000);
        }

        /// <summary>
        /// MILESTONE 14 - the TICK-MODEL item-78 anomaly RESOLVED (item 83):
        /// an operand-less CPGU/CWIP advances P past itself through the
        /// SPAREBIT exit terminator (010613B `A,P D,DP PRF,CLEAR` -> 002327B
        /// PRF,START re-decodes the SAME instruction -> 002325B `SPAREBIT
        /// JMPMAP PRF,EOP` steps over it). Two of them back to back must BOTH
        /// complete, with P landing after the second - under the retired
        /// milestone-12 model the first one re-dispatched itself forever.
        /// </summary>
        [Test]
        public void CpguThenCwip_BothComplete_PAdvances_Item83()
        {
            byte[] code = new byte[] { OpFf, 0x1A, OpFf, 0x1B };    // CPGU; CWIP
            OracleRunner.RunMicroOnly(code, new OracleState(),
                null, null, out _, microCompletions: 2, privileged: true,
                microSetup: cpu =>
                {
                    cpu.Regs.Imm.PguTable[123] = 0x0001;
                    cpu.Regs.Dmm.WipTable[321] = 0x8000;
                },
                microInspect: cpu =>
                {
                    Assert.That(cpu.Regs.Imm.PguTable[123], Is.Zero, "CPGU ran");
                    Assert.That(cpu.Regs.Dmm.WipTable[321], Is.Zero, "CWIP ran - the engine ADVANCED past CPGU");
                    // P = past both 2-byte opcodes (the SPAREBIT exit decoded
                    // the successor of the second CWIP at 0x5004).
                    Assert.That(cpu.Regs.P, Is.EqualTo(0x5004u), "P advanced past both operand-less page ops");
                },
                budgetOverride: 80000);
        }

        [Test]
        public void Cwip_ClearsWholeWipTable_PguSurvives()
        {
            OracleRunner.RunMicroOnly(Cwip(), new OracleState(),
                null, null, out _, privileged: true,
                microSetup: cpu =>
                {
                    cpu.Regs.Dmm.WipTable[0] = 0xFFFF;
                    cpu.Regs.Imm.WipTable[512] = 0x1234;
                    cpu.Regs.Dmm.PguTable[512] = 0x00FF;    // canary
                },
                microInspect: cpu =>
                {
                    Assert.That(cpu.Regs.Dmm.WipTable[0], Is.Zero);
                    Assert.That(cpu.Regs.Imm.WipTable[512], Is.Zero);
                    Assert.That(cpu.Regs.Dmm.PguTable[512], Is.EqualTo((ushort)0x00FF), "PGU survives CWIP");
                },
                budgetOverride: 40000);
        }

        // ------------------------------------------------------------------
        // Hardware-set bits: a data-memory WRITE marks PGU + WIP for the
        // physical page ("the bit is automatically set by hardware" -
        // ND-05.009.4 §16.16/16.20), which is what the swapper later reads
        // back and clears. Program: W1 =: <abs 0x2A00> (page 5).
        // ------------------------------------------------------------------

        [Test]
        public void DataWrite_SetsPguAndWip_OfPhysicalPage()
        {
            // W1 =: <absolute 0x2A00>: opcode 0x20, address code 0xC4
            // (absolute, 4-byte address part).
            byte[] store = { 0x20, 0xC4, 0x00, 0x00, 0x2A, 0x00 };
            OracleState seed = new OracleState();
            seed.X[0] = 0xDEADBEEF;
            OracleRunner.RunMicroOnly(store, seed,
                null, null, out _, privileged: false,
                microInspect: cpu =>
                {
                    // page 5 = group 0 bit 5 on the DATA channel.
                    Assert.That(cpu.Regs.Dmm.PguTable[0] & (1 << 5), Is.Not.Zero, "PGU set by the store");
                    Assert.That(cpu.Regs.Dmm.WipTable[0] & (1 << 5), Is.Not.Zero, "WIP set by the store");
                });
        }

        // ------------------------------------------------------------------
        // Privilege gate: S1 bit 1 clear routes every entry to the 005227B
        // arm (`OR S2, BM#1; REP`) - S2 bit 1 = illegal instruction, the same
        // stop code 41B the illegal entry 000453B raises.
        // ------------------------------------------------------------------

        [Test]
        public void Zpgu_Unprivileged_RaisesS2IllegalBit()
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            Assert.That(cpu.RunUntil(0x120C, 0x1211, 200), Is.True, "init path reaches IDLE");
            cpu.Run(10);

            ArrayMicroMemory mem = new ArrayMicroMemory(64 * 1024);
            byte[] code = Zpgu(0x05);
            for (uint i = 0; i < code.Length; i++)
            {
                mem.Bytes[0x5000 + i] = code[i];
            }
            mem.Bytes[0x5000 + (uint)code.Length] = 0x03;   // NOOP terminator
            cpu.Memory = mem;
            cpu.Regs.P = 0x5000;                            // S1 bit 1 NOT set

            cpu.State.Mpc = 0x12FF;                         // the 011377B dispatch idiom
            cpu.Tick();
            cpu.Tick();
            cpu.Tick();
            for (int i = 0; i < 32 && (cpu.Regs.S2 & 2) == 0; i++)
            {
                cpu.Tick();
            }
            Assert.That(cpu.Regs.S2 & 2, Is.Not.Zero,
                "unprivileged page op raises S2 bit 1 (the 005227B arm)");
        }

        // ------------------------------------------------------------------
        // Differential oracle vs the functional CpuND500 (its single
        // PGU/WIP table pair is seeded identically on both engine channels -
        // the microcode's channel OR then matches exactly).
        // ------------------------------------------------------------------

        [Test]
        public void Oracle_PageOpFamily()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("page-ops");

            // RPGU bit read - set and clear cases.
            tally.Count("rpgu-bit-set", OracleRunner.RunBoth(RpguBit(0x1F), new OracleState(),
                privileged: true,
                microSetup: c => { c.Regs.Imm.PguTable[1] = 0x8000; c.Regs.Dmm.PguTable[1] = 0x8000; },
                functionalSetup: f => f.SetPGUBit(0x1F)));
            tally.Count("rpgu-bit-clear", OracleRunner.RunBoth(RpguBit(0x1E), new OracleState(),
                privileged: true));

            // RPGU group read.
            tally.Count("rpgu-group", OracleRunner.RunBoth(RpguGroup(1), new OracleState(),
                privileged: true,
                microSetup: c => { c.Regs.Imm.PguTable[1] = 0x00F1; c.Regs.Dmm.PguTable[1] = 0x00F1; },
                functionalSetup: f =>
                {
                    f.SetPGUBit(16);
                    f.SetPGUBit(20);
                    f.SetPGUBit(21);
                    f.SetPGUBit(22);
                    f.SetPGUBit(23);
                }));

            // RWIP bit + group.
            tally.Count("rwip-bit-set", OracleRunner.RunBoth(RwipBit(0x10), new OracleState(),
                privileged: true,
                microSetup: c => { c.Regs.Imm.WipTable[1] = 0x0001; c.Regs.Dmm.WipTable[1] = 0x0001; },
                functionalSetup: f => f.SetWIPBit(16)));
            tally.Count("rwip-group", OracleRunner.RunBoth(RwipGroup(0), new OracleState(),
                privileged: true,
                microSetup: c => { c.Regs.Imm.WipTable[0] = 0x0300; c.Regs.Dmm.WipTable[0] = 0x0300; },
                functionalSetup: f => { f.SetWIPBit(8); f.SetWIPBit(9); }));

            // ZPGU then read the bit back - a two-instruction program proving
            // the CLEAR through the read on both engines (page 25B = 21,
            // inside the 6-bit short-constant range).
            byte[] zpguThenRead = { OpFe, 0x90, 0x15, OpFe, 0x88, 0x15 };
            tally.Count("zpgu-then-rpgu", OracleRunner.RunBoth(zpguThenRead, new OracleState(),
                functionalInstructions: 2, privileged: true,
                microSetup: c => { c.Regs.Imm.PguTable[1] = 0xFFFF; c.Regs.Dmm.PguTable[1] = 0xFFFF; },
                functionalSetup: f =>
                {
                    for (uint p = 16; p < 32; p++)
                    {
                        f.SetPGUBit(p);
                    }
                }));

            // ZWIP then read back.
            byte[] zwipThenRead = { OpFe, 0x9C, 0x03, OpFe, 0x94, 0x03 };
            tally.Count("zwip-then-rwip", OracleRunner.RunBoth(zwipThenRead, new OracleState(),
                functionalInstructions: 2, privileged: true,
                microSetup: c => { c.Regs.Imm.WipTable[0] = 0x0008; c.Regs.Dmm.WipTable[0] = 0x0008; },
                functionalSetup: f => f.SetWIPBit(3)));

            tally.AssertAndPrint();
        }
    }

    /// <summary>
    /// MILESTONE 12 - the fn-3 worker's arithmetic: Wn / (entry 000065B, the
    /// DOUBLE-pipeline integer divide) and W ADD2 (entry 000071B, the
    /// add-to-first-operand RMW). Differential against the functional
    /// CpuND500 (Divide.cs / Add2.cs).
    /// </summary>
    [TestFixture]
    public class Fn3ArithmeticOracleTests
    {
        [Test]
        public void Oracle_WDivide()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("W /");

            // W2 / #2 - the fn-3 worker's own shape (PSEG 1000061216).
            OracleState s = new OracleState();
            s.X[1] = 100;
            tally.Count("100/2", OracleRunner.RunBoth(new byte[] { 0x79, 0x02 }, s));

            s = new OracleState();
            s.X[1] = 7;
            tally.Count("7/2-truncates", OracleRunner.RunBoth(new byte[] { 0x79, 0x02 }, s));

            s = new OracleState();
            s.X[1] = unchecked((uint)-7);
            tally.Count("-7/2-toward-zero", OracleRunner.RunBoth(new byte[] { 0x79, 0x02 }, s));

            s = new OracleState();
            s.X[0] = 0x12345678;
            tally.Count("big/3", OracleRunner.RunBoth(new byte[] { 0x78, 0x03 }, s));

            // W1 / r2 - register divisor.
            s = new OracleState();
            s.X[0] = 44444;
            s.X[1] = unchecked((uint)-11);
            tally.Count("reg-divisor", OracleRunner.RunBoth(new byte[] { 0x78, 0xD1 }, s));

            // Memory divisor (absolute 0x6000).
            s = new OracleState();
            s.X[2] = 987654;
            tally.Count("mem-divisor", OracleRunner.RunBoth(new byte[] { 0x7A, 0xC4, 0x00, 0x00, 0x60, 0x00 }, s,
                memSeed: new[] { new OracleRunner.MemCell(0x6000, 4, 321) }));

            tally.AssertAndPrint();
        }

        [Test]
        public void Oracle_Add2()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("W ADD2");

            // [0x6000] += 5 (absolute first operand, constant second).
            tally.Count("mem+=const", OracleRunner.RunBoth(
                new byte[] { 0x53, 0xC4, 0x00, 0x00, 0x60, 0x00, 0x05 }, new OracleState(),
                memSeed: new[] { new OracleRunner.MemCell(0x6000, 4, 0x1234) },
                memCheck: new[] { new OracleRunner.MemCell(0x6000, 4, 0) }));

            // [0x6000] += r2 (register second operand) - the fn-3 worker's
            // `w add2 [0x128EC],b.44` shape uses a local, same class.
            // Carry-free values here - the CARRY edge is probe-pinned in
            // Add2_CarryOut_KnownFunctionalCpuDiscrepancy below.
            OracleState s = new OracleState();
            s.X[1] = 40;
            tally.Count("mem+=reg", OracleRunner.RunBoth(
                new byte[] { 0x53, 0xC4, 0x00, 0x00, 0x60, 0x00, 0xD1 }, s,
                memSeed: new[] { new OracleRunner.MemCell(0x6000, 4, 0x10) },
                memCheck: new[] { new OracleRunner.MemCell(0x6000, 4, 0) }));

            // B-relative first operand (the worker's actual addressing).
            // (see the probe-pin test below for the carry edge)
            s = new OracleState();
            s.B = 0x7000;
            tally.Count("brel+=const", OracleRunner.RunBoth(
                new byte[] { 0x53, 0x81, 0x10, 0x07 }, s,          // b.20B += 7 (0x81 = B-rel 1-byte disp)
                memSeed: new[] { new OracleRunner.MemCell(0x7010, 4, 100) },
                memCheck: new[] { new OracleRunner.MemCell(0x7010, 4, 0) }));

            tally.AssertAndPrint();
        }

        [Test]
        public void Oracle_ClebiMemoryForm()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("W CLEBI");

            // W CLEBI <abs 0x6000>, #5 - clear bit 5 of a memory word.
            tally.Count("mem-bit5", OracleRunner.RunBoth(
                new byte[] { 0xFE, 0x7F, 0xC4, 0x00, 0x00, 0x60, 0x00, 0x05 }, new OracleState(),
                memSeed: new[] { new OracleRunner.MemCell(0x6000, 4, 0xFFFFFFFF) },
                memCheck: new[] { new OracleRunner.MemCell(0x6000, 4, 0) }));

            // Bit already clear - value survives.
            tally.Count("mem-bit-already-clear", OracleRunner.RunBoth(
                new byte[] { 0xFE, 0x7F, 0xC4, 0x00, 0x00, 0x60, 0x00, 0x1F }, new OracleState(),
                memSeed: new[] { new OracleRunner.MemCell(0x6000, 4, 0x7FFFAAAA) },
                memCheck: new[] { new OracleRunner.MemCell(0x6000, 4, 0) }));

            // B-relative field (address code 0xC1 = B + 1-byte disp - the
            // fn-3 worker's record shape class), bit 34B like the worker's
            // Table-C clear (PSEG 1000061040).
            OracleState s = new OracleState();
            s.B = 0x7000;
            tally.Count("brel-bit28", OracleRunner.RunBoth(
                new byte[] { 0xFE, 0x7F, 0xC1, 0x20, 0x1C }, s,        // b.40B, bit 34B
                memSeed: new[] { new OracleRunner.MemCell(0x7020, 4, 0xFFFFFFFF) },
                memCheck: new[] { new OracleRunner.MemCell(0x7020, 4, 0) }));

            tally.AssertAndPrint();
        }

        /// <summary>
        /// P5 (2026-08-19) - the SETBI memory forms (177200B-177202B ->
        /// entries 000206B/000207B/000210B), the OR twin of CLEBI above. They
        /// are the fifth wall SINTRAN's swapper walked into on the way to
        /// running a user domain, at program address 1 54575B.
        /// <para>All three widths are exercised, both the "already set" and
        /// the "was clear" case, so a wrong one-hot or a wrong width shows up
        /// as a changed neighbouring bit rather than as a changed value.</para>
        /// </summary>
        [Test]
        public void Oracle_SetbiMemoryForms()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("SETBI");

            // W SETBI <abs 0x6000>, #5 - set bit 5 of a memory word.
            tally.Count("W mem-bit5", OracleRunner.RunBoth(
                new byte[] { 0xFE, 0x82, 0xC4, 0x00, 0x00, 0x60, 0x00, 0x05 }, new OracleState(),
                memSeed: new[] { new OracleRunner.MemCell(0x6000, 4, 0) },
                memCheck: new[] { new OracleRunner.MemCell(0x6000, 4, 0) }));

            // W SETBI, top bit - the sign edge.
            tally.Count("W mem-bit31", OracleRunner.RunBoth(
                new byte[] { 0xFE, 0x82, 0xC4, 0x00, 0x00, 0x60, 0x00, 0x1F }, new OracleState(),
                memSeed: new[] { new OracleRunner.MemCell(0x6000, 4, 0x12345678) },
                memCheck: new[] { new OracleRunner.MemCell(0x6000, 4, 0) }));

            // W SETBI on a bit that is ALREADY set - the word must not change.
            tally.Count("W mem-already-set", OracleRunner.RunBoth(
                new byte[] { 0xFE, 0x82, 0xC4, 0x00, 0x00, 0x60, 0x00, 0x03 }, new OracleState(),
                memSeed: new[] { new OracleRunner.MemCell(0x6000, 4, 0xFFFFFFFF) },
                memCheck: new[] { new OracleRunner.MemCell(0x6000, 4, 0) }));

            // BY SETBI, B-relative field - the narrow width writes ONE byte,
            // so the following byte is checked too.
            OracleState s = new OracleState { B = 0x7000 };
            tally.Count("BY brel-bit3", OracleRunner.RunBoth(
                new byte[] { 0xFE, 0x80, 0xC1, 0x20, 0x03 }, s,
                memSeed: new[]
                {
                    new OracleRunner.MemCell(0x7020, 1, 0x00),
                    new OracleRunner.MemCell(0x7021, 1, 0x5A),
                },
                memCheck: new[]
                {
                    new OracleRunner.MemCell(0x7020, 1, 0),
                    new OracleRunner.MemCell(0x7021, 1, 0),
                }));

            // H SETBI, B-relative field, bit 15 - the halfword sign edge.
            OracleState s2 = new OracleState { B = 0x7000 };
            tally.Count("H brel-bit15", OracleRunner.RunBoth(
                new byte[] { 0xFE, 0x81, 0xC1, 0x30, 0x0F }, s2,
                memSeed: new[]
                {
                    new OracleRunner.MemCell(0x7030, 2, 0x0001),
                    new OracleRunner.MemCell(0x7032, 2, 0xBEEF),
                },
                memCheck: new[]
                {
                    new OracleRunner.MemCell(0x7030, 2, 0),
                    new OracleRunner.MemCell(0x7032, 2, 0),
                }));

            tally.AssertAndPrint();
        }

        /// <summary>
        /// P5 (2026-08-19) - the NARROW GETBI twins (176264B BYn / 176270B Hn
        /// -&gt; entries 000203B / 000204B), the read half of the same
        /// four-triple family as SETBI/CLEBI. H2 GETBI is where SINTRAN's
        /// swapper stopped while servicing RUN, at PSEG 0x48FF.
        /// <para><c>tn GETBI &lt;operand&gt;,&lt;bit no&gt;</c> loads bit
        /// &lt;bit no&gt; of the operand into bit 0 of Rn (ch.10.27), so the
        /// register must come out exactly 0 or 1 with the whole upper part
        /// cleared - seeded dirty here to prove it.</para>
        /// </summary>
        [Test]
        public void Oracle_GetbiNarrowWidths()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("GETBI BY/H");

            // H2 GETBI <abs 0x6000>, #12 - bit 12 of a halfword, set.
            OracleState s = new OracleState();
            s.X[1] = 0xDEADBEEF;                                    // dirty destination
            tally.Count("H2 bit12 set", OracleRunner.RunBoth(
                new byte[] { 0xFC, 0xB9, 0xC4, 0x00, 0x00, 0x60, 0x00, 0x0C }, s,
                memSeed: new[] { new OracleRunner.MemCell(0x6000, 2, 0x1000) }));

            // H2 GETBI, same bit, CLEAR.
            OracleState s2 = new OracleState();
            s2.X[1] = 0xDEADBEEF;
            tally.Count("H2 bit12 clear", OracleRunner.RunBoth(
                new byte[] { 0xFC, 0xB9, 0xC4, 0x00, 0x00, 0x60, 0x00, 0x0C }, s2,
                memSeed: new[] { new OracleRunner.MemCell(0x6000, 2, 0xEFFF) }));

            // H1 GETBI, bit 15 - the halfword's top bit.
            OracleState s3 = new OracleState();
            tally.Count("H1 bit15", OracleRunner.RunBoth(
                new byte[] { 0xFC, 0xB8, 0xC4, 0x00, 0x00, 0x60, 0x00, 0x0F }, s3,
                memSeed: new[] { new OracleRunner.MemCell(0x6000, 2, 0x8000) }));

            // BY3 GETBI, bit 0 and bit 7 of a byte, B-relative field.
            OracleState s4 = new OracleState { B = 0x7000 };
            tally.Count("BY3 bit0", OracleRunner.RunBoth(
                new byte[] { 0xFC, 0xB6, 0xC1, 0x20, 0x00 }, s4,
                memSeed: new[] { new OracleRunner.MemCell(0x7020, 1, 0x01) }));

            OracleState s5 = new OracleState { B = 0x7000 };
            tally.Count("BY3 bit7", OracleRunner.RunBoth(
                new byte[] { 0xFC, 0xB6, 0xC1, 0x20, 0x07 }, s5,
                memSeed: new[] { new OracleRunner.MemCell(0x7020, 1, 0x80) }));

            tally.AssertAndPrint();
        }

        /// <summary>
        /// PROBE PIN - ADD2 carry semantics. The microcode (continuation
        /// 001150B `ALU,A+B ... ST,SAVA`) saves the 74181's UNSIGNED carry
        /// out of bit 31: 0xFFFFFFF0 + 40 carries (C = 1). The functional
        /// CpuND500's Add2.cs widens both addends SIGNED
        /// (`(long)(int)a + (long)(int)b`, bit-32 test) and reports C = 0 for
        /// the same case (-16 + 40 = 24, no bit 32) - a functional-CPU
        /// DISCREPANCY. The microcode is the authority (working rule); the
        /// functional CPU is NOT edited - this test pins the microword
        /// behavior and documents the disagreement.
        /// </summary>
        [Test]
        public void Add2_CarryOut_KnownFunctionalCpuDiscrepancy()
        {
            OracleState s = new OracleState();
            s.X[1] = 40;
            OracleState end = OracleRunner.RunMicroOnly(
                new byte[] { 0x53, 0xC4, 0x00, 0x00, 0x60, 0x00, 0xD1 }, s,
                new[] { new OracleRunner.MemCell(0x6000, 4, 0xFFFFFFF0) },
                new[] { new OracleRunner.MemCell(0x6000, 4, 0) }, out uint[] memVals);
            Assert.That(memVals[0], Is.EqualTo(0x18u), "0xFFFFFFF0 + 40 wraps to 0x18");
            Assert.That(end.Cry, Is.EqualTo(1), "unsigned carry out of bit 31 (the real ALU; functional says 0)");
            Assert.That(end.Ovfl, Is.Zero, "no signed overflow (-16 + 40)");
        }
    }
}
