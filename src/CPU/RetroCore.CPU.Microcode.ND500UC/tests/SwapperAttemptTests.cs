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
    /// MILESTONE 10: the SWAPPER attempt - run the REAL SWAPPER-K01 program
    /// (ND-500 process 0, SINTRAN's native swapper domain) on the microword
    /// engine, staged the way SINTRAN stages it, and record exactly how far it
    /// gets and where/why it stops.
    /// </summary>
    /// <remarks>
    /// <para><b>The staged physical layout mirrors the LIVE SINTRAN-L boot</b>
    /// (recon 2026-08-11; sources: the D4/GATE1 traces referenced from
    /// <c>E:\Dev\Ronny\NDInsight\SINTRAN\ND500\swapper\README.md</c> and
    /// <c>ND500-MAILBOX-MESSAGE-CATALOG.md</c>, and the functional bridge
    /// <c>Nd500CpuProcessBridge.InstallSwapperMapping</c>):</para>
    /// <list type="bullet">
    /// <item>SWAPPER-K01.PSEG (38,161 bytes, 19 pages) at physical 0x6F800 -
    /// the live image is byte-for-byte there (boot-harness verification
    /// 2026-07-19), delivered by SINTRAN's "Loading Swapper" step.</item>
    /// <item>The DSEG area at physical 0x24800, 107 pages (0x35800 bytes) -
    /// the live data page table reserves exactly this extent. On the LIVE
    /// image the content stays ZERO (the open functional-world question); the
    /// attempt runs BOTH shapes: zero DSEG (faithful - the functional oracle
    /// crashed at 0x0800913B) and the SWAPPER-K01.DSEG file content (to see
    /// how much further the program logic carries).</item>
    /// <item>Logical mapping: program segment 1 AND data segment 1 (the live
    /// carve: <c>dom=0 progSeg=1 dataSeg=1 P=0x08000004</c>), classic 16-bit
    /// tables (PST/DIT/index pages - TICK-MODEL milestone 6 formats), data
    /// capability writable (WPM). Segment 37B program capability = 0xC000
    /// (indirect + monitor) - the MON 377B route (milestone 9).</item>
    /// <item>Process: X5CPU = 0 (the live LOAD-SWAPPER value), so the context
    /// block sits at (X5CPU+1)*400B = 0x100 and the 17B deposits patch cells
    /// there: index 0 (P) := 0x08000004, index 16 (S1) := 2, index 33 (the
    /// context 204B TE cell) := 0x08000000 - the live-trace deposit triple.</item>
    /// </list>
    /// </remarks>
    [TestFixture]
    public class SwapperAttemptTests
    {
        private const int IdleLow = 0x120C;             // 011014B
        private const int IdleHigh = 0x1211;            // 011021B
        private const uint MsgBase = 0x40;              // message block at ND-100 word 100B
        private const ushort X5Cpu = 0;                 // live LOAD-SWAPPER value
        private const uint CtxBase = (uint)(X5Cpu + 1) * 0x100;

        // ── the live physical layout ──
        private const uint PsegPhys = 0x6F800;          // live: byte-for-byte SWAPPER-K01.PSEG
        private const uint DsegPhys = 0x24800;          // live: the data page table's base PFN 0x49
        private const int DsegPages = 107;              // live table extent (0x35800 bytes)
        private const uint SwapperEntry = 0x08000004;   // segment 1, offset 4 (INIT)

        // ── classic MM tables (engine physical; PSTBASE = 0 in this image) ──
        private const uint Ps = 1;                      // process segment number (carve literal)
        private const uint DitPage = 2;                 // DIT at 0x1000
        private const uint ProgPsn = 3;                 // program segment 1 -> PSN 3
        private const uint DataPsn = 4;                 // data segment 1 -> PSN 4
        private const uint ProgIndexPage = 4;           // program PT page (0x2000)
        private const uint DataIndexPage = 5;           // data PT page (0x2800)

        // ── milestone 13: data segment 6 = TABLE C (the swapper's per-page
        // state table, stride 8 bytes - the release loop's `by rladdr
        // $6000000000+` / the leaf's putbf targets live at VA 0x30000000 +
        // page*8). The live swapper domain maps the shared Table-C segment;
        // the harness supplies one writable zero page (the released pages'
        // entries start in state 0, which is exactly what routes the loop
        // PAST the optional 1000003057 MON arm). ──
        private const uint TableCPsn = 5;               // data segment 6 -> PSN 5
        private const uint TableCIndexPage = 6;         // Table-C PT page (0x3000)
        private const uint TableCPhys = 0x7A000;        // one physical zero page

        // ── milestone 14: data segment 15B (VA 0x68000000+) = the shared
        // descriptor table fn 5's sub 1000003444 stamps (`by rladdr
        // $15000000000+` slot = [0x14D2C]*0x400; putbf/putbi at r3.(0)).
        // The live swapper domain maps it shared like Table C; the harness
        // supplies writable zeros (INFERRED staging - the SINTRAN init that
        // populates it is uncarved). ──
        private const uint TableDPsn = 6;               // data segment 15B -> PSN 6
        private const uint TableDIndexPage = 7;         // segment-15B PT page (0x3800)
        private const uint TableDPhys = 0xC8000;        // 96 zero pages 0xC8000-0xF8000
        private const uint TableDPages = 96;

        // ── milestone 14: data segment 4 (VA 0x20000000+) = TABLE B, the
        // 255-entry per-segment table (base offset 0x900, stride 0x400 - the
        // handlers-doc table). fn 5's worker spine stamps a field into EVERY
        // entry (1000077746 `by rladdr $4000004400+` + `h2 =: r.330`, the
        // 1000077760 `loopi b.30,$376`), so the whole extent must be mapped
        // writable. Zeros = INFERRED staging like Table C / segment 15B. ──
        private const uint TableBPsn = 7;               // data segment 4 -> PSN 7
        private const uint TableBIndexPage = 8;         // segment-4 PT page (0x4000)
        private const uint TableBPhys = 0x80000;        // 132 zero pages 0x80000-0xC2000
        private const uint TableBPages = 132;

        // ── milestone 14: data segment 5 (VA 0x28000000+) = the handlers-doc
        // "Table D" (seg-5 array). fn 5's sub 1000066411 putbf-stamps entries
        // at `$5000204000+` (offset 0x10800 + index*2) - the harness maps the
        // offset window 0x10000-0x20000 (pages 32-63) as writable zeros. ──
        private const uint TableEPsn = 8;               // data segment 5 -> PSN 8
        private const uint TableEIndexPage = 9;         // segment-5 PT page (0x4800)
        private const uint TableEPhys = 0x5A000;        // 32 zero pages 0x5A000-0x6A000
        private const uint TableEFirstPage = 32;        // segment offset 0x10000
        private const uint TableEPages = 32;

        // ── milestone 15: the fn-5 COMPLETION staging (TICK-MODEL item 89;
        // carve: FN5-COMPLETION-STAGING-CARVE-RELAY-2026-08-17.md + the
        // completion addendum in CARVE-ANSWER-N5SWAP-FN5-SWAP-IN-2026-08-17.md).
        // The Table-A rebuild path (sub 1000071273 -> 1000066411 -> the
        // 1422/1755 PTE pair) treats the segment-5 slot descriptors (halfword
        // at seg5 offset 0x10800 + 2*slot: bits 0-13 = base page frame, bits
        // 14-15 = state) as REAL page tables and walks physical memory under
        // dmof. 66411 is a two-level table CONSTRUCTOR: it stamps slot 6's
        // state 0 -> 1 -> 2 while building the slot from slot-1's (Q's)
        // pages 102-105: base := Q[102] = D, dir D[0..2] := Q[103..105] =
        // T0/T1/T2, then the probe routes its leaf write through the 1165
        // walk into T0 (T0[0] := F). The harness plays SINTRAN's uncarved
        // init with a small closed world of page frames (all values < 0x100
        // except the alias, so the seg-6 link cells at value*8 stay inside
        // the staged Table-C pages). ──
        // The free chain 34517 searches is built by 71273's OWN record tail:
        // the seg-6 entry indexes 1..count-1 of the fn-5 message's segment
        // record, linked 1 -> 2 -> ... -> count-1 -> 0 (the tail reads its
        // "old head" from a frame-LOCAL zero, ORPHANING anything pre-staged
        // at [0x128F8] - executed observation). So every frame the rebuild
        // later unlinks (slot bases, the 70054 harvest trio, phase 2's F/T0)
        // must BE an index inside 1..count-1: all frames here are SMALL.
        private const uint FrameQ = 10;                 // phys 0x05000 - slot-1 (A) table
        private const uint FrameD = 11;                 // phys 0x05800 - slot-6's dir page (Q[102])
        private const uint FrameT0 = 12;                // phys 0x06000 - dir[0] leaf (Q[103])
        private const uint FrameT1 = 13;                // phys 0x06800 - dir[1] leaf (Q[104])
        private const uint FrameT2 = 14;                // phys 0x07000 - dir[2] leaf (Q[105])
        private const uint FrameY = 15;                 // phys 0x07800 - slot-4's table (via the 65112 rewrite of Q[100])
        private const uint TokenF = 16;                 // the probe-found PTE VALUE Q[108] (the 66411 probe
                                                        //   copies it into T0[0]; phase 2 unlinks it as an index)
        private const uint RecordPages = 20;            // fn-5 record page count -> free chain = indexes 1..19
        // ── milestone 15: DSEG pages BEYOND the 107-page live extent that the
        // completion path writes (the DSEG file ends at 0x35405 - these are
        // BSS the real system maps at run time; supplier uncarved):
        //   page 112 (0x38000+) = the Table-A record block (6 slots, stride
        //   0o144, the 72767 loop-A stamps + the 2762 record pushes);
        //   page 236 (0x76000) = the heap block 1000075410 zero-stores and
        //   releases into the free list [0x14D00]. ──
        private const uint DsegPage112Phys = 0xC2000;   // free: Table B phys ends at 0xC2000
        private const uint DsegPage236Phys = 0xC2800;
        // page 108 (0x36000) = the staged [0x1280C] Table-A base target - the
        // 66411 bootstrap dereferences the pointer MAPPED as well as
        // page-numbering it (observed: 46B on LA 0x08036000 at P 0x08006D34
        // without this page).
        private const uint DsegPage108Phys = 0xC3000;
        // pages 237-239 (0x76800-0x78000): 75410's [0o436604] drain re-maps
        // the 70054-harvested frames D/T2/T1 as A[237..239] and its heap
        // release zero-stores DSEG pages 236-239 (4 * 2048 bytes). (The
        // probe anchor is page 236, observed: LA 0x0807679C at the 75410
        // park - the relay's page-246 arithmetic was off by 0o20.)
        private const uint DsegPage237Phys = 0xC4000;
        private const uint DsegPage238Phys = 0xC4800;
        private const uint DsegPage239Phys = 0xC5000;
        // page 240: the observed heap window is pages 237-240 ([0x14D04] =
        // VA-page 0x100ED = 237, [0x14D08] = 0x100F1 = 241 exclusive).
        private const uint DsegPage240Phys = 0xC5800;

        private static string SwapperPath(string name) =>
            System.IO.Path.Combine(TestContext.CurrentContext.TestDirectory, "SWAPPER", name);

        /// <summary>
        /// Boots the real init path to IDLE and stages the swapper world:
        /// image(s), classic MM tables, context block. The message rhythm is
        /// exercised by the caller (SendMessage / the rhythm tests).
        /// </summary>
        /// <param name="mapDsegBssPage236">
        /// Milestone-21 (INFERRED item 89): when FALSE the DSEG BSS page 236
        /// mapping is left OUT, which is exactly the state real SINTRAN starts
        /// the swapper in - it delivers ONE data page (ND-500 0x00024800) and
        /// 43 program pages, and never maps DSEG page 236. Sub 1000075410's
        /// free-page probe then faults at LA 0x0807679C, the address the REAL
        /// machine printed. See
        /// E:\Dev\Ronny\ND500UC\docs\CARVE-ANSWER-ITEMS-89-90-ADJUDICATION-2026-08-18.md
        /// </param>
        private static CpuND500UC BootSwapperWorld(bool populateDseg,
            out Nd3022Model nd3022, out ArrayMicroMemory mem,
            bool mapDsegBssPage236 = true)
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            nd3022 = new Nd3022Model(memoryWords: 0x10000);
            cpu.IoSink = nd3022;
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True, "init path must reach IDLE first");
            cpu.Run(10);

            mem = new ArrayMicroMemory(0x100000);       // 1 MB - PSEG ends below 0x79000
            cpu.Memory = mem;

            // ── the swapper program segment (SINTRAN's "Loading Swapper"
            // places it; the harness plays SINTRAN, so a direct placement is
            // the faithful staging - boot-harness note "SINTRAN places the
            // REAL swapper executable itself ... nothing to load here") ──
            byte[] pseg = System.IO.File.ReadAllBytes(SwapperPath("SWAPPER-K01.PSEG"));
            Assert.That(pseg.Length, Is.EqualTo(38161), "SWAPPER-K01.PSEG byte-exact");
            for (int i = 0; i < pseg.Length; i++)
            {
                mem.Bytes[PsegPhys + (uint)i] = pseg[i];
            }

            if (populateDseg)
            {
                byte[] dseg = System.IO.File.ReadAllBytes(SwapperPath("SWAPPER-K01.DSEG"));
                Assert.That(dseg.Length, Is.EqualTo(218117), "SWAPPER-K01.DSEG byte-exact");
                for (int i = 0; i < dseg.Length; i++)
                {
                    mem.Bytes[DsegPhys + (uint)i] = dseg[i];
                }
            }

            // ── classic 16-bit MM tables (TICK-MODEL milestone-6 formats) ──
            int psegPages = (pseg.Length + 2047) / 2048;                // 19
            mem.Write(Ps * 2, 2, DitPage);                              // PST[PS] direct -> DIT page
            mem.Write(ProgPsn * 2, 2, 0x4000u | ProgIndexPage);         // PST[3] single-index
            mem.Write(DataPsn * 2, 2, 0x4000u | DataIndexPage);         // PST[4] single-index
            mem.Write(DitPage * 2048 + 1 * 2, 2, ProgPsn);              // program cap seg 1
            mem.Write(DitPage * 2048 + 31 * 2, 2, 0xC000u);             // seg 37B: indirect + monitor (MON route)
            mem.Write(DitPage * 2048 + 64 + 1 * 2, 2, 0x8000u | DataPsn);   // data cap seg 1: WPM (writable)
            mem.Write(DitPage * 2048 + 64 + 6 * 2, 2, 0x8000u | TableCPsn); // data cap seg 6: Table C (milestone 13)
            mem.Write(TableCPsn * 2, 2, 0x4000u | TableCIndexPage);         // PST[5] single-index
            mem.Write(TableCIndexPage * 2048 + 0 * 2, 2, TableCPhys >> 11); // Table C page 0
            mem.Write(DitPage * 2048 + 64 + 13 * 2, 2, 0x8000u | TableDPsn); // data cap seg 15B (milestone 14 - fn 5's 1000003444 table)
            mem.Write(TableDPsn * 2, 2, 0x4000u | TableDIndexPage);          // PST[6] single-index
            for (uint p = 0; p < TableDPages; p++)
            {
                mem.Write(TableDIndexPage * 2048 + p * 2, 2, (TableDPhys >> 11) + p);
            }
            mem.Write(DitPage * 2048 + 64 + 4 * 2, 2, 0x8000u | TableBPsn);  // data cap seg 4: Table B (milestone 14)
            mem.Write(TableBPsn * 2, 2, 0x4000u | TableBIndexPage);          // PST[7] single-index
            for (uint p = 0; p < TableBPages; p++)
            {
                mem.Write(TableBIndexPage * 2048 + p * 2, 2, (TableBPhys >> 11) + p);
            }
            mem.Write(DitPage * 2048 + 64 + 5 * 2, 2, 0x8000u | TableEPsn);  // data cap seg 5: "Table D" (milestone 14)
            mem.Write(TableEPsn * 2, 2, 0x4000u | TableEIndexPage);          // PST[8] single-index
            for (uint p = 0; p < TableEPages; p++)
            {
                mem.Write(TableEIndexPage * 2048 + (TableEFirstPage + p) * 2, 2, (TableEPhys >> 11) + p);
            }
            for (uint p = 0; p < (uint)psegPages; p++)
            {
                mem.Write(ProgIndexPage * 2048 + p * 2, 2, (PsegPhys >> 11) + p);
            }
            for (uint p = 0; p < DsegPages; p++)
            {
                mem.Write(DataIndexPage * 2048 + p * 2, 2, (DsegPhys >> 11) + p);
            }
            // Milestone 15: the two BSS pages past the live 107-page extent
            // that the fn-5 completion path writes (Table-A records at 0x38000,
            // the 75410 heap block at 0x7B000) - mapped to free physical zero
            // pages. The live system maps this area too (the DSEG descriptor
            // at 0x12800 describes 2560 Table-A entries reaching far past the
            // file); WHO supplies the memory on the real machine is uncarved.
            mem.Write(DataIndexPage * 2048 + 112 * 2, 2, DsegPage112Phys >> 11);
            // Page 236 is the 1000075410 free-page PROBE anchor (LA 0x0807679C).
            // Leaving it unmapped reproduces the real SINTRAN cold start - see
            // the parameter remarks and the item-89 pin below.
            if (mapDsegBssPage236)
            {
                mem.Write(DataIndexPage * 2048 + 236 * 2, 2, DsegPage236Phys >> 11);
            }
            mem.Write(DataIndexPage * 2048 + 108 * 2, 2, DsegPage108Phys >> 11);
            mem.Write(DataIndexPage * 2048 + 237 * 2, 2, DsegPage237Phys >> 11);
            mem.Write(DataIndexPage * 2048 + 238 * 2, 2, DsegPage238Phys >> 11);
            mem.Write(DataIndexPage * 2048 + 239 * 2, 2, DsegPage239Phys >> 11);
            mem.Write(DataIndexPage * 2048 + 240 * 2, 2, DsegPage240Phys >> 11);

            // ── context block at (X5CPU+1)*400B = 0x100 ──
            // AL#17 (slot 19): IPROCC image << 24 | DPROCC image << 16 | PS -
            // both sides paged (the swapper is fully logical).
            mem.Write(CtxBase + 4 * 18, 4,
                (MmsChannel.ProccPon << 24) | (MmsChannel.ProccPon << 16) | Ps);
            mem.Write(CtxBase + 4 * 23, 4, 0);          // AM#15 main domain = 0 (live carve dom=0)
            mem.Write(CtxBase + 4 * 24, 4, 0);          // AM#14 alternative domain
            return cpu;
        }

        /// <summary>
        /// Applies the 17B deposit triple DIRECTLY to the context cells (the
        /// rhythm tests drive the same values through the real 17B messages):
        /// index 0 = P := entry, index 16 = S1 := 2, index 33 = ctx 204B TE
        /// cell := 0x08000000 (the live-trace deposit values).
        /// </summary>
        private static void DepositContextDirect(ArrayMicroMemory mem)
        {
            mem.Write(CtxBase + 4 * 0, 4, SwapperEntry);    // reg-block index 0: P
            mem.Write(CtxBase + 4 * 16, 4, 2);              // index 16: S1 := 2
            mem.Write(CtxBase + 4 * 33, 4, 0x08000000);     // index 33: TE (ctx 204B) := 0x08000000
        }

        /// <summary>
        /// Stages a mailbox message (offsets pinned by the header fetch
        /// 007615-007631), raises the activate, ticks into the handler and
        /// runs back to IDLE. Returns false if IDLE was not reached (the
        /// caller reports the parked CS address).
        /// </summary>
        private static bool SendMessage(CpuND500UC cpu, Nd3022Model nd3022, ushort micfu,
            long budget = 20000, ushort[]? extraWords = null, uint extraAt = 7)
        {
            ushort[] m = nd3022.Nd100Memory;
            m[MsgBase + 0] = 0xFFFF;                    // link = -1 (end of chain)
            m[MsgBase + 1] = 0xFFFF;
            m[MsgBase + 2] = 1;                         // N5STA = 1 (MSGN500)
            m[MsgBase + 3] = 0;                         // SENDE
            m[MsgBase + 4] = X5Cpu;                     // X5CPU
            m[MsgBase + 5] = 0;                         // X5ACT
            m[MsgBase + 6] = micfu;                     // MICFU
            for (uint i = 7; i < 96; i++)
            {
                m[MsgBase + i] = 0;                     // params + record area clean
            }
            if (extraWords != null)
            {
                for (uint i = 0; i < extraWords.Length; i++)
                {
                    m[MsgBase + extraAt + i] = extraWords[i];
                }
            }
            nd3022.Activate(MsgBase);
            cpu.Regs.S2 |= 1u << 5;                     // activate trap bit (NEC-01 §3.17.3)

            const int ActivateEntry = 0xF78;            // 007570B
            bool reached = false;
            for (int i = 0; i < 20 && !reached; i++)
            {
                cpu.Tick();
                reached = cpu.State.Mpc == ActivateEntry;
            }
            Assert.That(reached, Is.True, "activate never dispatched");
            return cpu.RunUntil(IdleLow, IdleHigh, budget);
        }

        /// <summary>
        /// Delivers a byte region into ND-500 memory through REAL 14B RESIWR
        /// messages (2048-byte chunks staged in the modeled ND-100 memory at
        /// word 0x400) - the exact mechanism SINTRAN's image delivery uses.
        /// </summary>
        private static void DeliverVia14B(CpuND500UC cpu, Nd3022Model nd3022, byte[] data, uint nd500Dest)
        {
            const uint StageWord = 0x400;
            int offset = 0;
            while (offset < data.Length)
            {
                int chunk = Math.Min(2048, data.Length - offset);
                ushort[] m = nd3022.Nd100Memory;
                for (int i = 0; i < chunk; i += 2)
                {
                    int lo = i + 1 < chunk ? data[offset + i + 1] : 0;
                    m[StageWord + (uint)(i >> 1)] = (ushort)((data[offset + i] << 8) | lo);
                }
                uint dest = nd500Dest + (uint)offset;
                bool ok = SendMessage(cpu, nd3022, micfu: 0x0C, budget: 60000, extraWords: new ushort[]
                {
                    (ushort)(dest >> 16), (ushort)(dest & 0xFFFF),          // HW 7-10B: ND-500 dest byte addr
                    0, (ushort)StageWord,                                   // HW 11B-12B: ND-100 WORD addr
                    (ushort)chunk,                                          // HW 13B: byte count
                });
                Assert.That(ok, Is.True, $"14B RESIWR chunk at 0x{dest:X} must be answered");
                Assert.That(nd3022.Nd100Memory[MsgBase + 2], Is.EqualTo((ushort)3), "RESIWR answered 3");
                offset += chunk;
            }
        }

        /// <summary>
        /// Runs SINTRAN's carved load rhythm against the staged world:
        /// 12B CacheControl(147717B) -> 21B 3WREG (a minimal register image:
        /// zeros + the AL#17 MM-identity slot) -> the 17B deposit triple ->
        /// leaves the world ready for the 23B start.
        /// </summary>
        private static void RunLoadRhythm(CpuND500UC cpu, Nd3022Model nd3022, ArrayMicroMemory mem)
        {
            // 12B CacheControl, the live parameter 147717B.
            Assert.That(SendMessage(cpu, nd3022, micfu: 0x0A, extraWords: new ushort[] { 0xCFCF }),
                Is.True, "12B CacheControl must be answered (rejecting it loops 'Loading Swapper' forever)");
            Assert.That(nd3022.Nd100Memory[MsgBase + 2], Is.EqualTo((ushort)3), "12B answered 3");

            // 21B 3WREG: a 41-slot register image - zeros except the AL#17
            // MM-identity slot (18) and the domain slots; SINTRAN's real image
            // content is not preserved, so the harness supplies the values the
            // context load needs (IPROCC/DPROCC PON + PS - the same cells the
            // direct-staging tests write).
            const uint BufWord = 0x300;
            ushort[] m = nd3022.Nd100Memory;
            uint al17 = (MmsChannel.ProccPon << 24) | (MmsChannel.ProccPon << 16) | Ps;
            for (int i = 0; i < 41; i++)
            {
                uint v = i == 18 ? al17 : 0u;
                m[BufWord + (uint)(i * 2)] = (ushort)(v >> 16);
                m[BufWord + (uint)(i * 2) + 1] = (ushort)(v & 0xFFFF);
            }
            Assert.That(SendMessage(cpu, nd3022, micfu: 0x11, budget: 60000, extraWords: new ushort[]
            {
                0, 41, 0, (ushort)BufWord,
            }), Is.True, "21B 3WREG must be answered");
            Assert.That(mem.Read(CtxBase + 4 * 18, 4), Is.EqualTo(al17), "AL#17 slot delivered via 3WREG");

            // The live 17B deposit triple (mailbox catalog / servicer trace).
            Assert.That(SendMessage(cpu, nd3022, micfu: 0x0F, extraWords: new ushort[] { 0, 0x0800, 0x0004 }), Is.True);
            Assert.That(SendMessage(cpu, nd3022, micfu: 0x0F, extraWords: new ushort[] { 16, 0, 0x0002 }), Is.True);
            Assert.That(SendMessage(cpu, nd3022, micfu: 0x0F, extraWords: new ushort[] { 33, 0x0800, 0 }), Is.True);
            Assert.That(mem.Read(CtxBase + 0, 4), Is.EqualTo(SwapperEntry), "P deposited");
            Assert.That(mem.Read(CtxBase + 16 * 4, 4), Is.EqualTo(2u), "S1 deposited");
            Assert.That(mem.Read(CtxBase + 33 * 4, 4), Is.EqualTo(0x08000000u), "TE (ctx 204B) deposited");
        }

        /// <summary>
        /// THE ATTEMPT (populated DSEG): the full SINTRAN rhythm - DSEG via
        /// real 14B RESIWR chunks, 12B CacheControl, 21B register image, the
        /// 17B deposit triple, then 23B 3START - and the real SWAPPER-K01
        /// runs on the microword engine until it stops. The test PRINTS the
        /// attempt report (how far, what traffic, the stop record) and pins
        /// the observed wall so progress is measured, never faked.
        /// </summary>
        [Test]
        public void SwapperAttempt_PopulatedDseg_FullRhythm()
        {
            CpuND500UC cpu = BootSwapperWorld(populateDseg: false, out Nd3022Model nd3022, out ArrayMicroMemory mem);

            // DSEG content through the REAL 14B mechanism (the way the image
            // delivery works on the wire; SINTRAN's live boot delivers only a
            // 256-byte seed here - the populated variant is the attempt's
            // "how far can the program logic carry" axis).
            byte[] dseg = System.IO.File.ReadAllBytes(SwapperPath("SWAPPER-K01.DSEG"));
            DeliverVia14B(cpu, nd3022, dseg, DsegPhys);
            RunLoadRhythm(cpu, nd3022, mem);

            long ticksBefore = cpu.TickCount;
            bool idle = SendMessage(cpu, nd3022, micfu: 0x13, budget: 5_000_000);   // 23B 3START
            TestContext.Out.WriteLine($"[ATTEMPT] start idle={idle} " + StopReport(cpu, nd3022));

            // ── SINTRAN's role: every MOCALL stop (STOPR = 1) is answered
            // with a 24B 3MONCO resume (benign: KFLIP = 0, mask = 0, FUNCV =
            // 0 - the live N5SWAP handler's values are not preserved) and the
            // swapper continues. The loop records the MON traffic. ──
            ushort[] m = nd3022.Nd100Memory;
            int monCalls = 0;
            bool workIssued = false;
            while (idle && m[MsgBase + 2] == 3 && m[MsgBase + 9] == 1 && monCalls < 12)
            {
                monCalls++;
                TestContext.Out.WriteLine(
                    $"[ATTEMPT] MON #{monCalls}: MCNO={Convert.ToString(m[MsgBase + 11], 8)}B argc={m[MsgBase + 10]} " +
                    $"savedP=0x{((uint)m[MsgBase + 7] << 16) | m[MsgBase + 8]:X8} " +
                    $"addrs=[0x{((uint)m[MsgBase + 32] << 16) | m[MsgBase + 33]:X8} 0x{((uint)m[MsgBase + 34] << 16) | m[MsgBase + 35]:X8} " +
                    $"0x{((uint)m[MsgBase + 36] << 16) | m[MsgBase + 37]:X8} 0x{((uint)m[MsgBase + 38] << 16) | m[MsgBase + 39]:X8}] " +
                    $"args=[0x{((uint)m[MsgBase + 64] << 16) | m[MsgBase + 65]:X8} 0x{((uint)m[MsgBase + 66] << 16) | m[MsgBase + 67]:X8} " +
                    $"0x{((uint)m[MsgBase + 68] << 16) | m[MsgBase + 69]:X8} 0x{((uint)m[MsgBase + 70] << 16) | m[MsgBase + 71]:X8}]");
                // 24B 3MONCO on the same message: HW 11B := KFLIP, 12B :=
                // mask, 13B-14B := FUNCV. The address array survives.
                //
                // ── ONE WORK CYCLE (SINTRAN's N5SWAP role): the main-loop MON
                // (savedP = 0x08008255) offers the function-code cell
                // (0x080240B0, arg slot 1) and the ND-100 message-address cell
                // (0x080240B4, slot 2) in its ADDRESS array - the reply's
                // write-back mask delivers the next work order. The harness
                // hands out exactly one: function 1 with a staged SWMSG at
                // ND-100 word 0x300. (Milestone-11 correction: the loop head's
                // `r := $1000440274` is a :W CONSTANT load, descriptor 317B -
                // R becomes the intake buffer ADDRESS 0x080240BC, the first
                // message word is NOT read back as a pointer. The staged
                // pointer-shaped first word is plain message data.) Everything
                // after is recorded, not steered. ──
                ushort mask = 0;
                uint savedP = ((uint)m[MsgBase + 7] << 16) | m[MsgBase + 8];
                uint addr1 = ((uint)m[MsgBase + 34] << 16) | m[MsgBase + 35];
                uint addr2 = ((uint)m[MsgBase + 36] << 16) | m[MsgBase + 37];
                if (savedP == 0x08008255 && !workIssued
                    && addr1 == 0x080240B0 && addr2 == 0x080240B4)
                {
                    workIssued = true;
                    const uint SwmsgWord = 0x300;
                    m[SwmsgWord + 0] = 0x0802;      // message word 0 = DSEG pointer 0x080240C4
                    m[SwmsgWord + 1] = 0x40C4;      //   (just past the intake pointer cell)
                    for (uint i = 2; i < 13; i++)
                    {
                        m[SwmsgWord + i] = (ushort)(0x0100 + i);    // recognizable payload
                    }
                    // The VALUE slots the mask consumes (100B+2k); the ADDRESS
                    // slots (40B+2k) survive from the stop record untouched.
                    m[MsgBase + 66] = 0; m[MsgBase + 67] = 1;               // slot 1: function code 1
                    m[MsgBase + 68] = (ushort)(SwmsgWord >> 16);
                    m[MsgBase + 69] = (ushort)(SwmsgWord & 0xFFFF);
                    mask = 0b0110;                  // write back slots 1 and 2
                    TestContext.Out.WriteLine($"[ATTEMPT] -> issuing work: fn=1, SWMSG at ND-100 word 0x{SwmsgWord:X}");
                }
                m[MsgBase + 2] = 1;                 // N5STA = 1 again
                m[MsgBase + 6] = 0x14;              // MICFU = 24B 3MONCO
                m[MsgBase + 9] = 0;                 // KFLIP
                m[MsgBase + 10] = mask;             // write-back mask
                m[MsgBase + 11] = 0;                // FUNCV hi
                m[MsgBase + 12] = 0;                // FUNCV lo
                nd3022.Activate(MsgBase);
                cpu.Regs.S2 |= 1u << 5;
                // Tick OUT of the IDLE spin into the activate handler first -
                // RunUntil would return immediately inside the IDLE range.
                bool reached = false;
                for (int t = 0; t < 20 && !reached; t++)
                {
                    cpu.Tick();
                    reached = cpu.State.Mpc == 0xF78;       // 007570B
                }
                Assert.That(reached, Is.True, "24B activate never dispatched");
                idle = cpu.RunUntil(IdleLow, IdleHigh, 5_000_000);
            }

            TestContext.Out.WriteLine($"[ATTEMPT] final idle={idle} monCalls={monCalls} " + StopReport(cpu, nd3022));
            TestContext.Out.WriteLine($"[ATTEMPT] run ticks={cpu.TickCount - ticksBefore} " +
                $"instr={cpu.Prefetch.InstructionsCompleted} lastOpcode={Convert.ToString(cpu.Prefetch.Opcode, 8)}B " +
                $"P=0x{cpu.Regs.P:X8} tsbMissD={cpu.Regs.Dmm.TsbMisses} tsbMissI={cpu.Regs.Imm.TsbMisses}");

            // ── THE MILESTONE PINS (observed 2026-08-11; regressions here mean
            // the swapper lost ground): ──
            Assert.That(workIssued, Is.True,
                "the main-loop MON 377B self-announce appeared with the handshake cells "
                + "(fn cell 0x080240B0 + message cell 0x080240B4 in the argument ADDRESS array)");
            Assert.That(monCalls, Is.GreaterThanOrEqualTo(2),
                "the swapper came back for MORE work after the issued function - the main loop CYCLES");
            // The work order was consumed: RIOM's real body ran (entry 000363B)
            // and delivered the staged SWMSG into the DSEG intake buffer at
            // logical 0x080240BC (the carved write-at-op2-EA semantics).
            Assert.That(cpu.ExecCount[0x0F3], Is.GreaterThan(0), "RIOM entry 000363B executed");
            // Durable work-cycle artifacts (the intake buffer itself is
            // CLEARED by the swapper after processing - observed):
            // - the write-back landed PAGED in the message-address cell
            //   [0x080240B4] (DSEG offset 0x240B4),
            // - the intake sequence stored the wconv'd message field
            //   (`h2 := r.10; h wconv r2,r1; w1 =: [0x080129DC]` - the value
            //   is the staged SWMSG's halfword 8 = 0x0108, widened),
            // - the message counter [0x08026280] incremented.
            Assert.That(mem.Read(DsegPhys + 0x240B4, 4), Is.EqualTo(0x300u),
                "the 24B write-back delivered the SWMSG ND-100 address into the DSEG cell (PAGED)");
            TestContext.Out.WriteLine(
                $"[ATTEMPT] durable cells: [0x129DC]=0x{mem.Read(DsegPhys + 0x129DC, 4):X} " +
                $"counter[0x26280]=0x{mem.Read(DsegPhys + 0x26280, 4):X} fnEcho[0x240B8]=0x{mem.Read(DsegPhys + 0x240B8, 4):X}");
            // The message counter [0x08026280] incremented - one work message
            // fully processed. NOTE: function 1 routes through the SMALL-FN
            // special arm (the `if <= go` chain at 0x08008344-0x0800835D), not
            // the 29-way jumpg table - the jumpg dispatch itself is
            // oracle-verified separately (SwapperFamilyOracleTests) and waits
            // for a bigger function number (milestone 11: the real N5SWAP
            // function vocabulary).
            Assert.That(mem.Read(DsegPhys + 0x26280, 4), Is.GreaterThanOrEqualTo(1u),
                "the message counter [0x08026280] incremented - a work message was processed end to end");
            Assert.That(idle, Is.True, "the engine always returned to IDLE - no park, no hang");
        }

        /// <summary>
        /// MILESTONE 11 - a REAL N5SWAP work function driven END TO END through
        /// the swapper's 29-way jumpg dispatch table (DSEG 0x08026198), the way
        /// SINTRAN drives it. Protocol per the milestone-11 carve
        /// (<c>E:\Dev\Ronny\NDInsight\SINTRAN\ND500\CARVE-ANSWER-N5SWAP-FUNCTION-VOCABULARY-2026-08-17.md</c>):
        /// the swapper's main-loop MON 377B announce (sub-function selector 1 =
        /// LNEWSWAP, savedP 0x08008255) offers the fn cell 0x080240B0 and the
        /// SWMSG-address cell 0x080240B4 as by-reference OUT arguments; SINTRAN's
        /// MONICO reply (MICFU 24B) writes the next MSW* function code and the
        /// ND-100 WORD address of the requester's message through the write-back
        /// mask; the swapper RIOMs the message, bound-checks fn 0..34B, and for
        /// fn outside {3,5} gates the jumpg on the slot-table bound [0x128E4]
        /// (octal data addr 224344B) &gt; 24B (PSEG 1000101526:
        /// <c>comp2 $1000224344,$24; if &lt;= go $1643</c> -
        /// fn 5/3 bypass the gate via the checks at 1000101504/1000101515, which
        /// is how the table gets initialized in the first place).
        /// </summary>
        /// <remarks>
        /// <para><b>The driven function: fn 22B (decimal 18)</b> - "set swapper
        /// configuration words". Stub 0x08008524 (PSEG 1000102444):
        /// <c>r := $1000440274</c> is descriptor 317B = a <b>:W CONSTANT</b>,
        /// so R becomes the intake buffer's ADDRESS 0x080240BC (NOT its
        /// content - there is no record pointer in the message); then
        /// <c>by1 laddr r.20</c> (record-short 204B, word-scaled d=4: +16
        /// bytes) passes the worker the record base = intake + 16 = SWMSG
        /// halfword 8. Worker 1000064476 stores three halfword fields,
        /// byte-exact from the listing (data addresses octal):
        /// <c>h1 := r.12; w1 =: [224114B]</c> (SWMSG hw 13 -&gt; 0x1284C),
        /// <c>h2 := r.2; w2 =: [246434B]</c> (SWMSG hw 9 -&gt; 0x14D1C),
        /// <c>h3 := r.4; w3 =: [246440B]</c> (SWMSG hw 10 -&gt; 0x14D20) - no
        /// bound check, no paging, no MON. The name "set config" is INFERRED
        /// (the MSW symbol table has a gap at 22B); the STORES are proven.</para>
        /// <para><b>Second cycle: fn 24B = MSWSWAIT</b> (decimal 20) - the code
        /// the byte-carved S3SM5 full-body builder stamps (162155B+ carve). Its
        /// handler 0x08008652 is a PROVEN no-op (go -&gt; common exit) - the
        /// end-to-end observable is the loop cycling back for more work with
        /// the config cells untouched.</para>
        /// <para><b>Milestone 12 - the gate is DRIVEN, not poked</b>: fn 3
        /// (MSWMI per the SWMSG dossier; the gate-BYPASS arm at PSEG
        /// 1000101515) runs FIRST as a real work order. Its worker 1000060473
        /// walks the SWMSG's inline {start page, page count} entries (hw 8 =
        /// entry count; entries at hw 10+, stride 4 bytes - the `laddr r.24`
        /// / `by rladdr @b.60+` pair) and at 1000061202 COMPUTES the gate
        /// cell: [0x128E4] := [0x128EC] + [0x128E8].</para>
        /// <para><b>Milestone 13 - the PER-PAGE RELEASE LOOP runs for real</b>
        /// (GETBF/PUTBF/UDIV + the SHC machinery exist now): the fn-3 entry
        /// carries 64 pages, and per page the worker runs the Table-C getbf
        /// state check (state 0 skips the optional 1000003057 MON arm),
        /// `bi zpgu`/`bi zwip` on the page, `w clebi` on the Table-C entry
        /// and the leaf 1000023641 (getbf state fields, the `w1 udiv` slot
        /// arithmetic against the DSEG's own divisor cell [0x12A0C] =
        /// 0x10000, putbf state := 4 into Table C). The milestone-12 staging
        /// of the [0x128EC] accumulator (INFERRED item 79) is RETIRED - the
        /// tail's `add2 [0x128EC],b.44` feeds it from the message. Remaining
        /// staging one level deeper (item 82): Table C = a mapped zero page
        /// (data segment 6, faithful to the shared-segment mapping) and the
        /// leaf's state-0 slot-table BASE cell [0x12974] := a zero DSEG
        /// scratch area (the SINTRAN init that populates the 8-entry state
        /// table at [0x0801296C] is uncarved). [0x128F8] (the swap-list head
        /// handed to sub 1000034221) stays 0 so the sub takes its PROVEN
        /// empty-list fast path.</para>
        /// <para><b>Milestone 14 - fn 5 (MSWIN, the OTHER gate-bypass arm)
        /// driven as a FOURTH work order</b>: the worker 1000077534 runs its
        /// first-time spine deep (sub3/mulad/sfill/bmove in 1000110007, the
        /// jumpg helper's l=:/ced=:, the segment-15B descriptor stamp, the
        /// slot-table reset, the SWMSG hw-68/69 physical descriptor-block
        /// unpack, the dmof mailbox list-walk, the 255-entry Table-B LOOPI
        /// stamp).</para>
        /// <para><b>Milestone 15 - fn 5 runs TO COMPLETION</b> (item 87
        /// retired, item 89 = the staged Table-A world): the per-segment
        /// rebuild 1000071273, the 66411 two-level table constructor, 70054's
        /// harvest+collapse, 75410's heap seeding, 76133's four per-code
        /// passes, cwip, the copier re-run, 65112/65622, the record pool and
        /// 72767's chain-unlink rebuild all execute on the real microcode
        /// down to <c>set1 [0x14CFC]; ret</c>. Carve docs:
        /// <c>CARVE-ANSWER-N5SWAP-FN5-SWAP-IN-2026-08-17.md</c> (+ the dated
        /// completion addenda) and
        /// <c>FN5-COMPLETION-STAGING-CARVE-RELAY-2026-08-17.md</c>. A
        /// mid-worker SWPFA announce is TERMINAL per the ND-100 protocol
        /// carve (ESWPFATAL -&gt; XRSTARTALL sends no reply) - the harness
        /// breaks the drive loop instead of resuming.</para>
        /// </remarks>
        [Test]
        public void SwapperN5Swap_Fn22B_SetConfig_ThroughJumpgTable()
        {
            Fn22BAndFn5Drive(mapDsegBssPage236: true);
        }

        /// <summary>
        /// <para><b>INFERRED item 89 - the staged DSEG BSS page 236 is NOT
        /// needed.</b> Identical drive to
        /// <see cref="SwapperN5Swap_Fn22B_SetConfig_ThroughJumpgTable"/> except
        /// that DSEG BSS page 236 is left UNMAPPED - which is the state real
        /// SINTRAN actually starts the swapper in. fn 5 must run its whole
        /// spine to <c>set1 [0x14CFC]; ret</c> anyway, reaching the SAME
        /// observable state (both entries share every assertion in the drive).</para>
        /// <para>Milestone 15 staged that page because sub 1000075410's
        /// free-page probe appeared to fault at LA <c>0x0807679C</c>. It does
        /// not: the instruction there is <c>1000075424 by1 laddr
        /// $1000700000+</c> (with <c>w1 = 0o763634</c>; 0o1000700000 + 0o763634
        /// = 0x0807679C, and 0x08007B14 = 0o75424), and LADDR entry 000442B
        /// carries MEMRQ = MEMWR = MEMMV = 0 - it reads the DLADDR latch and
        /// makes no data memory request. Taking the address of an unmapped page
        /// IS what a free-page probe does. The fault was an engine defect in
        /// the decode-time EA probe, fixed 2026-08-18 (A3's LADDR address-only
        /// work); this test is the tripwire that catches its return.</para>
        /// <para>The same defect is what killed the real SINTRAN gate-2/3 boot
        /// ("The Swapper stopped"). NOTE the double-counting trap: the engine
        /// wrote that boot's trap record too, so the boot never corroborated
        /// the fault - it was the same engine failing the same way twice.</para>
        /// <para>Full adjudication:
        /// <c>E:\Dev\Ronny\ND500UC\docs\CARVE-ANSWER-ITEMS-89-90-ADJUDICATION-2026-08-18.md</c></para>
        /// </summary>
        [Test]
        public void Fn5_Dseg236Unmapped_CompletesIdentically_LaddrIsAddressOnly()
        {
            Fn22BAndFn5Drive(mapDsegBssPage236: false);
        }

        private void Fn22BAndFn5Drive(bool mapDsegBssPage236)
        {
            CpuND500UC cpu = BootSwapperWorld(populateDseg: false, out Nd3022Model nd3022, out ArrayMicroMemory mem,
                mapDsegBssPage236: mapDsegBssPage236);
            byte[] dseg = System.IO.File.ReadAllBytes(SwapperPath("SWAPPER-K01.DSEG"));
            DeliverVia14B(cpu, nd3022, dseg, DsegPhys);
            RunLoadRhythm(cpu, nd3022, mem);

            bool idle = SendMessage(cpu, nd3022, micfu: 0x13, budget: 5_000_000);   // 23B 3START
            Assert.That(idle, Is.True, "3START must reach a first stop");

            // The SWMSG the harness plays SINTRAN with, staged at ND-100 word
            // 0x300. RIOM lands SWMSG halfword k at 0x240BC + 2k. The fn-22B
            // stub sets R := the intake buffer ADDRESS (the `r := $1000440274`
            // loads are :W CONSTANTS, descriptor 317B) and hands the worker
            // laddr(r.20) = intake + 16 bytes, so the record base = SWMSG
            // halfword 8. The worker's fields map to staged halfwords
            // (worker 1000064476, offsets octal):
            //   h2 := r.2  -> 0x240CE = SWMSG hw 9  = 0x3E09 -> [0x14D1C]
            //   h3 := r.4  -> 0x240D0 = SWMSG hw 10 = 0x3E0A -> [0x14D20]
            //   h1 := r.12 -> 0x240D6 = SWMSG hw 13 = 0x3E0D -> [0x1284C]
            // (sentinels keep bit 15 clear so the halfword-to-word widening
            // of the register store is one unambiguous value).
            const uint SwmsgWord = 0x300;
            ushort[] m = nd3022.Nd100Memory;

            int monCalls = 0;
            int workIndex = 0;                          // 0 = fn 3, 1 = fn 22B, 2 = fn 24B, 3 = fn 5 (milestone 14), 4 = done
            bool midWorkerAnnounce = false;             // milestone 15: a SWPFA announce = staging failed
            while (idle && m[MsgBase + 2] == 3 && m[MsgBase + 9] == 1 && monCalls < 12)
            {
                monCalls++;
                uint savedP = ((uint)m[MsgBase + 7] << 16) | m[MsgBase + 8];
                uint addr1 = ((uint)m[MsgBase + 34] << 16) | m[MsgBase + 35];
                uint addr2 = ((uint)m[MsgBase + 36] << 16) | m[MsgBase + 37];
                TestContext.Out.WriteLine(
                    $"[FN22] MON #{monCalls}: argc={m[MsgBase + 10]} savedP=0x{savedP:X8} addr1=0x{addr1:X8}");
                if (workIndex >= 4 && savedP == 0x08008255)
                {
                    // Back at the MAIN-LOOP announce with all four work orders
                    // issued - THE FN-5 COMPLETION OBSERVABLE (milestone 15):
                    // the worker ran its whole spine (Table-A rebuild, cwip,
                    // the copier re-run, `set1 [0x14CFC]`, ret) and the stub
                    // returned the swapper to its LNEWSWAP announce. Park the
                    // way live SINTRAN parks an empty queue.
                    break;
                }
                if (workIndex >= 4)
                {
                    // A MID-WORKER announce from the fn-5 flow (the
                    // 1000003057 SWPFA announce - arg-1 cell [0x12A20] ships
                    // 0o2047). MILESTONE-15 protocol carve (MP-P2-N500.NPL
                    // 1192-1193 ESWPFATAL -> XRSTARTALL): SINTRAN sends NO
                    // reply to a SWPFA announce - it marks every queued ND-500
                    // message with error 0o2047, restarts the ND-100 owner
                    // programs, sets FERROR and abandons the ND-500 side; the
                    // swapper process stays parked at the MON stop forever
                    // (the announce loop's K=1 unwind never fires because no
                    // 3MONCO ever arrives - KFLIP bit 0 is the ONLY source of
                    // K on resume, TICK-MODEL 010217/010220). The faithful
                    // harness therefore parks too: record and stop driving.
                    midWorkerAnnounce = true;
                    TestContext.Out.WriteLine($"[FN22]   fn-5 mid-worker SWPFA announce (savedP=0x{savedP:X8}) "
                        + $"args=[0x{((uint)m[MsgBase + 64] << 16) | m[MsgBase + 65]:X8} 0x{((uint)m[MsgBase + 66] << 16) | m[MsgBase + 67]:X8}] "
                        + $"code[0x23E9C]=0x{mem.Read(DsegPhys + 0x23E9C, 4):X} - FAITHFUL NO-REPLY (ESWPFATAL park)");
                    break;
                }
                ushort mask = 0;
                if (savedP == 0x08008255 && addr1 == 0x080240B0 && addr2 == 0x080240B4 && workIndex < 4)
                {
                    // Milestone 12 order: fn 3 FIRST (the slot-table init that
                    // OPENS the gate), then fn 22B (a gated function proving
                    // the gate the fn-3 worker computed), then fn 24B.
                    // Milestone 14: fn 5 (MSWIN, the OTHER gate-bypass arm)
                    // LAST - its worker 1000077534 re-runs the shared
                    // three-halfword copier 1000064476 with a DIFFERENT record
                    // base (buffer+0o150), overwriting the fn-22B cells, so it
                    // must come after the fn-22B assertions.
                    ushort fn = workIndex == 0 ? (ushort)0x03
                        : workIndex == 1 ? (ushort)0x12
                        : workIndex == 2 ? (ushort)0x14 : (ushort)0x05;         // 3, 22B, 24B (MSWSWAIT), 5 (MSWIN)
                    // The per-function RIOM halfword-count table lives at DSEG
                    // 0x0802403C (`h riom ...,$1000440074+`, 29 32-bit WORDS
                    // indexed fn*4, ending at the fn cell 0x240B0): fn 3 reads
                    // 212B (138) halfwords, fn 22B 30B (24), fn 24B 10B (8).
                    if (fn == 3)
                    {
                        // ── Milestone 13: the [0x128EC] accumulator staging
                        // (INFERRED item 79) is RETIRED - the per-page release
                        // loop runs FOR REAL now that GETBF/PUTBF/UDIV and the
                        // SHC machinery exist: 64 pages released (getbf state
                        // check on Table C -> state 0 skips the 1000003057 MON
                        // arm, bi zpgu/zwip per page, clebi on the Table-C
                        // entry, leaf 1000023641 with its getbf/putbf/udiv
                        // bookkeeping), and the tail's `add2 [0x128EC],b.44`
                        // feeds the accumulator from the MESSAGE's page count.
                        // What remains staged ONE LEVEL DEEPER (item 82):
                        // - the leaf's state-0 slot-table BASE [0x12974]
                        //   (read at [0x0801296C + 12*state] + 8; the SINTRAN
                        //   init function that populates the 8-entry state
                        //   table is uncarved) := a zero DSEG scratch area, so
                        //   the leaf's `h2 := r1.(4)` / `h3 =: r1.(4)` pair
                        //   lands on mapped writable zeros;
                        // - Table C itself = the mapped zero page (segment 6,
                        //   BootSwapperWorld). The divisor cell [0x12A0C] is
                        //   the DSEG FILE's own 0x10000 - not staged.
                        // The swap-list head cell [0x128F8] stays 0 = the
                        // EMPTY list (sub 1000034221's proven fast return).
                        mem.Write(DsegPhys + 0x12974, 4, 0x08033000);
                        // The fn-3 SWMSG (carved from worker 1000060473):
                        // hw 8 = entry count, entries INLINE at hw 10+ (stride
                        // 4 bytes): {h0 = start page, h1 = page count}. One
                        // entry, 64 pages from page 16 - the real worker walks
                        // the release loop 64 times and the gate becomes the
                        // accumulated page count (> 24B, which is what lets
                        // fn 22B through the gate).
                        for (uint i = 0; i < 138; i++)
                        {
                            m[SwmsgWord + i] = 0;
                        }
                        m[SwmsgWord + 8] = 1;           // one entry (< 77B - skips the 1000003057 arm)
                        m[SwmsgWord + 10] = 0x10;       // entry 0: start page 16
                        m[SwmsgWord + 11] = 0x40;       // entry 0: page count 64 (pages 16-79)
                    }
                    else if (fn == 5)
                    {
                        // ── Milestone 14: the fn-5 (MSWIN) SWMSG, carved from
                        // worker 1000077534 (RIOM count 70 halfwords). The
                        // FIRST-TIME path is driven: the init-done flag
                        // [0x14CFC] (octal 0o246374) ships 0 in the DSEG, so
                        // block A (the re-init flush with its dctsb/pctsb +
                        // MON announces) is skipped and the worker runs its
                        // unconditional build spine to `cwip` and the final
                        // `set1 [0x14CFC]; ret`. Fields the minimal path
                        // consumes (byte offsets off the intake 0x240BC):
                        //   +0o20/0o21 (hw 8) = the OPTIONS word -> 0: sub
                        //     1000066175 derives all-zero mode flags
                        //     ([0x23D1C]/[0x23D20]/[0x23D2C]/[0x23D30]),
                        //     which gates OFF the 1000000215 commit arm and
                        //     every 1000003057 MON announce - no MON 377B on
                        //     the success path.
                        //   +0o146 (hw 51) = SEGMENT COUNT -> 0: copied to
                        //     [0x12854] (the loop bound of the four rebuild
                        //     subs 71273/75410/76133/72767) - zero keeps
                        //     Table A (VA 0x38000 - OUTSIDE the mapped DSEG)
                        //     untouched.
                        //   +0o152/0o154/0o162 (hw 53/54/57) -> the shared
                        //     copier 1000064476 (the fn-22B worker!) with
                        //     record base buffer+0o150: [0x14D1C]/[0x14D20]/
                        //     [0x1284C].
                        for (uint i = 0; i < 70; i++)
                        {
                            m[SwmsgWord + i] = 0;
                        }
                        // ── Milestone 15: hw 44 = the PER-SEGMENT RECORD
                        // COUNT (the 1000071273 loop bound - NOT hw 51; the
                        // completion carve). It must be >= 1: with 0 the
                        // count-minus-1 cell [0x128D4] goes 0xFFFF and
                        // 76133's `w comp2 b.110,r1; if >> go` scan bound is
                        // compared UNSIGNED - the real microcode loops 65535
                        // times and walks off the DSEG (observed), so a
                        // zero-segment MSWIN is not a shape the live system
                        // can send. One record at hw 16/17 ({type, pages}):
                        // type = hw16 & 7 = 4 (the 4..7 arm routes the
                        // seg-6 chain build onto the PER-CODE list head
                        // [0x1296C + 4*12], NOT the staged free chain) and
                        // page count 1 (sum 1 <= capacity 256 skips the
                        // 67361 grow sub; C = 1 makes seg-6 entry 1's link
                        // halfword := the empty per-code head = 0, keeping
                        // phase 2's b.64 bound at 1).
                        m[SwmsgWord + 44] = 1;          // one per-segment record
                        m[SwmsgWord + 16] = 4;          // record 0: raw type 4 - the remap table at DSEG
                                                        //   0x24014 rewrites it to 3 (the 4..7 per-code arm
                                                        //   is UNREACHABLE with the shipped table), and the
                                                        //   REMAPPED type 3 is the arm whose tail writes the
                                                        //   [0x128F8] free-chain head (executed: raw type 0
                                                        //   routed the head elsewhere and left [0x128F8] = 0;
                                                        //   raw type 4 wrote head := first index)
                        m[SwmsgWord + 17] = (ushort)RecordPages;    // record 0: 20 pages -> the tail builds the free
                                                            //   chain as seg-6 indexes 1..19 (1 -> 2 -> ... ->
                                                            //   19 -> 0; the "old head" it links last to is a
                                                            //   frame-LOCAL zero, so pre-staged chains are
                                                            //   orphaned - executed observation)
                        m[SwmsgWord + 51] = 0;          // segment count (explicit)
                        m[SwmsgWord + 53] = 0xA553;     // -> [0x14D1C] (bit 15 set - pins the widening)
                        m[SwmsgWord + 54] = 0xA554;     // -> [0x14D20]
                        m[SwmsgWord + 57] = 0xA557;     // -> [0x1284C]
                        // ── The fn-5 SWMSG's TRAILING POINTER (hw 68-69, the
                        // last word of the 70-halfword RIOM window): the
                        // PHYSICAL address of an ND-100-side DESCRIPTOR
                        // BLOCK. The spine reads it (`r := b.24; w1 :=
                        // r.210` = intake+136) and sub 1000103415 unpacks
                        // it under dmof (DATA MAPPING OFF - physical
                        // reads): [0o461020] := h[base+2] (walk bound),
                        // [0o461024] := base+36 (list-head cell),
                        // [0o461030] := base+40, [0o461034] := base+0.
                        // Sub 1000107011 then WALKS the node list at
                        // [[base+36]] (per node: flag h[node+8] compared
                        // to 1, next = [node+4]); its two 1000003057
                        // announces are ERROR arms (the announce arg-1
                        // cell [0x12A20] ships 0o2047 = SWPFATAL): 0o200 =
                        // walk exceeded the bound, 0o201 = NO node seen.
                        // The harness stages one healthy done-flagged node
                        // in the free physical area 0xF8000 (INFERRED
                        // staging - the live block is SINTRAN's drive/
                        // media table, uncarved). ──
                        m[SwmsgWord + 68] = 0x000F;     // descriptor block phys addr hi
                        m[SwmsgWord + 69] = 0x8000;     //   = 0x000F8000
                        // Sub 1000066411's base pointer [0x1280C] (0o224014,
                        // a SINTRAN-maintained slot pointer - the DSEG ships
                        // the stale live value 0x080B8000, beyond the mapped
                        // extent). 66411 page-numbers it: pA = (value &
                        // 0x3FFF800) >> 11. Milestone 15 stages 0x08036000 ->
                        // pA = 108, AWAY from the identity pages 102-105 the
                        // bootstrap writes itself, so the free-page probe
                        // (`while 1422(A, pA+i) != 0`) finds exactly the ONE
                        // staged page Q[108] = F and stops at Q[109] = 0:
                        // b.34 = 0, capacity = 256 entries, B[0] = F (captured
                        // BEFORE the re-write loop turns Q[108] into the
                        // identity 108). (INFERRED staging; the live value
                        // pages into SINTRAN's real Table-A backing.)
                        mem.Write(DsegPhys + 0x1280C, 4, 0x08036000);
                        mem.Write(0xF8002, 2, 8);       // h[base+2]: walk bound
                        mem.Write(0xF8024, 4, 0x000F8040);  // [base+36]: head cell -> node
                        mem.Write(0xF8044, 4, 0);       // node.next = end of chain
                        mem.Write(0xF8048, 2, 1);       // node.flag (h[node+8]) = done
                        // ── MILESTONE 15 - the Table-A rebuild staging (item
                        // 89). Everything below plays the uncarved SINTRAN
                        // init the completion path reads; each value is pinned
                        // to the byte-carved consumer.
                        // (a) Segment-5 slot descriptors (halfword at seg5
                        // offset 0x10800 + 2*slot = phys 0x5A800 + 2*slot in
                        // the staged window; base | state<<14):
                        //  - slot 1 (= s_A [0x12A38]): state 1, base Q - the
                        //    66411 bootstrap 1755-writes pages 102-105/108
                        //    through it (state 0 would announce 0o20 at
                        //    1000002121 = the recorded milestone-14 wall);
                        //  - slots 2/3: state 0, base = slot number - 72767
                        //    phase 1 unlinks the base and takes the cheap
                        //    state-0 arm (state 2/3 would announce 0o141);
                        //  - slot 4 (= s_D [0x12A3C]): left 0 - 1000065112
                        //    REWRITES it to {state 1, base = Q[100] & 0x3FFF}
                        //    before 72767 runs;
                        //  - slot 6 (= s_B [0x12A48]): NOT staged - 66411
                        //    stamps its state 0 -> 1 -> 2 and overwrites the
                        //    base with Q[102] = D (any staged value is
                        //    discarded at the state-0 page-0 write).
                        mem.Write(0x5A800 + 2 * 1, 2, FrameQ | (1u << 14));
                        mem.Write(0x5A800 + 2 * 2, 2, 2);
                        mem.Write(0x5A800 + 2 * 3, 2, 3);
                        // (b) The page-table frames themselves (all physical,
                        // read/written under dmof by 1422/1755/1165):
                        //  - Q (slot-1's table): the 66411 constructor feeds
                        //    on Q[102..105] - dir page D + the three leaves
                        //    T0/T1/T2 (each a ZEROED physical page);
                        //    Q[108] = the token F is the ONE nonzero PTE the
                        //    free-page probe finds (pA = 108; the probe
                        //    routes its leaf write through the walk into
                        //    T0[0] := F, and no page ever backs the value);
//    Q[100] = Y is what 1000065112 reads for the
                        //    slot-4 descriptor base {state 1, base Y}; the
                        //    65112 rewrite ZEROES the cell in practice
                        //    (executed - matching the 66411 identity
                        //    rewrites, which also read back 0), so the
                        //    72767 slot-1 sweep does not see Y again and
                        //    slot 4's unlink of Y is single.
                        // Every one of these values doubles as a seg-6
                        // free-chain INDEX (1..19) - see the RecordPages
                        // comment: the 71273 record tail BUILDS the chain
                        // and orphans anything pre-staged at [0x128F8], so
                        // small indexes are the only reachable targets.
                        mem.Write(FrameQ * 0x800 + 102 * 2, 2, FrameD);
                        mem.Write(FrameQ * 0x800 + 103 * 2, 2, FrameT0);
                        mem.Write(FrameQ * 0x800 + 104 * 2, 2, FrameT1);
                        mem.Write(FrameQ * 0x800 + 105 * 2, 2, FrameT2);
                        mem.Write(FrameQ * 0x800 + 108 * 2, 2, TokenF);
                        mem.Write(FrameQ * 0x800 + 100 * 2, 2, FrameY);
                    }
                    else
                    {
                        m[SwmsgWord + 0] = 0x0802;      // hw 0-1: ordinary message words (the
                        m[SwmsgWord + 1] = 0x40C4;      // record base is intake+16, NOT a pointer here)
                        for (uint i = 2; i < 34; i++)
                        {
                            // Distinct field values WITH bit 15 set - pins the
                            // full 16-bit TAG-6 -> IODIN -> AM#20 -> TYP,HW
                            // store path (bit-15-clear values left the top bit
                            // untested).
                            m[SwmsgWord + i] = (ushort)(0xBE00 + i);
                        }
                    }
                    m[MsgBase + 66] = 0; m[MsgBase + 67] = fn;                  // value slot 1: fn code
                    m[MsgBase + 68] = (ushort)(SwmsgWord >> 16);
                    m[MsgBase + 69] = (ushort)(SwmsgWord & 0xFFFF);             // value slot 2: SWMSG addr
                    mask = 0b0110;                      // write back slots 1 + 2
                    workIndex++;
                    TestContext.Out.WriteLine($"[FN22] -> issuing fn={Convert.ToString(fn, 8)}B");
                }
                m[MsgBase + 2] = 1;                     // N5STA = 1
                m[MsgBase + 6] = 0x14;                  // MICFU = 24B 3MONCO
                m[MsgBase + 9] = 0;                     // KFLIP
                m[MsgBase + 10] = mask;                 // write-back mask
                m[MsgBase + 11] = 0;                    // FUNCV hi
                m[MsgBase + 12] = 0;                    // FUNCV lo
                nd3022.Activate(MsgBase);
                cpu.Regs.S2 |= 1u << 5;
                bool reached = false;
                for (int t = 0; t < 20 && !reached; t++)
                {
                    cpu.Tick();
                    reached = cpu.State.Mpc == 0xF78;   // 007570B activate handler
                }
                Assert.That(reached, Is.True, "24B activate never dispatched");
                idle = cpu.RunUntil(IdleLow, IdleHigh, 60_000_000);

                TestContext.Out.WriteLine($"[FN22]   after cycle: idle={idle} "
                    + $"fnEcho[0x240B8]=0x{mem.Read(DsegPhys + 0x240B8, 4):X} counter=0x{mem.Read(DsegPhys + 0x26280, 4):X} "
                    + $"gate[0x128E4]=0x{mem.Read(DsegPhys + 0x128E4, 4):X} "
                    + $"intake=[{string.Join(" ", Dump16(mem, DsegPhys + 0x240BC, 20))}] "
                    + $"cfg=[0x{mem.Read(DsegPhys + 0x1284C, 4):X} 0x{mem.Read(DsegPhys + 0x14D1C, 4):X} 0x{mem.Read(DsegPhys + 0x14D20, 4):X}] "
                    + StopReport(cpu, nd3022));

                if (workIndex == 1 && mask != 0)
                {
                    // ── The fn-3 cycle just completed (the swapper is back at
                    // its next stop). THE MILESTONE-13 RESULT: the per-page
                    // release loop ran FOR REAL - 64 pages, each through the
                    // Table-C getbf state check, bi zpgu/zwip, clebi and the
                    // leaf 1000023641 (getbf/putbf/udiv bookkeeping) - and
                    // the whole slot-table arithmetic followed from the
                    // MESSAGE alone: [0x128EC] += 64 (the tail's add2 - the
                    // milestone-12 staging of this cell is RETIRED), the GATE
                    // CELL [0x128E4] := [0x128EC] + [0x128E8] = 0x40
                    // (1000061202), [0x1284C] := gate/2 = 0x20 (1000061216
                    // `w2 / $2`, clamped by the 1000061226 comp2), and the
                    // page watermark [0x128E0] := LAST RELEASED PAGE = 0x4F
                    // (1000061154-1000061160: b.30 - 1 after the loop ran to
                    // page 79; with a 0-page entry this was start - 1). ──
                    Assert.That(mem.Read(DsegPhys + 0x128EC, 4), Is.EqualTo(0x40u),
                        "the released-page accumulator [0x080128EC] was fed by the REAL release run (item 79 retired)");
                    Assert.That(mem.Read(DsegPhys + 0x128E4, 4), Is.EqualTo(0x40u),
                        "fn 3 worker COMPUTED the slot-table gate cell [0x080128E4] (no poke)");
                    Assert.That(mem.Read(DsegPhys + 0x1284C, 4), Is.EqualTo(0x20u),
                        "fn 3 worker: [0x0801284C] := gate/2 through the real W / divide");
                    Assert.That(mem.Read(DsegPhys + 0x128E0, 4), Is.EqualTo(0x4Fu),
                        "fn 3 worker: page watermark [0x080128E0] := last released page");
                    Assert.That(mem.Read(DsegPhys + 0x240B8, 4), Is.EqualTo(3u),
                        "the dispatch-index cell [0x080240B8] echoes fn 3");
                    // The release loop's instructions ran IN THE SWAPPER: the
                    // W GETBF entry 000221B (state checks + the leaf), the W
                    // PUTBF entry 000224B (the leaf's Table-C state writes),
                    // UDIV 000134B (the leaf's slot arithmetic) and the
                    // ZPGU/ZWIP pair 000355B/000361B (one per released page).
                    Assert.That(cpu.ExecCount[0x091], Is.GreaterThan(0), "W GETBF entry 000221B executed in-swapper");
                    Assert.That(cpu.ExecCount[0x094], Is.GreaterThan(0), "W PUTBF entry 000224B executed in-swapper");
                    Assert.That(cpu.ExecCount[0x05C], Is.GreaterThan(0), "UDIV entry 000134B executed in-swapper");
                    Assert.That(cpu.ExecCount[0x0ED], Is.GreaterThanOrEqualTo(64), "BI ZPGU 000355B ran once per page");
                    Assert.That(cpu.ExecCount[0x0F1], Is.GreaterThanOrEqualTo(64), "BI ZWIP 000361B ran once per page");
                    // The leaf stamped every released page's Table-C entry:
                    // state field (bits 22-24 of entry word 1) := 4 (`w1 := $4;
                    // w1 putbf r4.(4),$26,$3` at 1000024023).
                    Assert.That((mem.Read(TableCPhys + 16 * 8 + 4, 4) >> 22) & 7, Is.EqualTo(4u),
                        "Table-C entry for page 16: state := 4 via the real PUTBF");
                    Assert.That((mem.Read(TableCPhys + 79 * 8 + 4, 4) >> 22) & 7, Is.EqualTo(4u),
                        "Table-C entry for page 79 (the last): state := 4");
                }

                if (workIndex == 2 && mask != 0)
                {
                    // ── The fn-22B cycle completed THROUGH THE GATE the fn-3
                    // worker opened (comp2 [0x128E4],$24 at 1000101526 read
                    // the computed 0x40 > 24B). The worker 1000064476's three
                    // halfword stores landed: the record base is the intake
                    // buffer + 16 (the stub's `r := $1000440274` is a :W
                    // CONSTANT - the intake ADDRESS, no pointer in the
                    // message; `by1 laddr r.20` = +16 bytes), so the fields
                    // are SWMSG halfwords 13, 9 and 10, zero-filled halfword
                    // -> word per ND-05.009.4 §7.4; bit 15 arrives intact
                    // through the RIOM intake. ──
                    Assert.That(mem.Read(DsegPhys + 0x1284C, 4), Is.EqualTo(0xBE0Du),
                        "fn 22B worker: [0x0801284C] := record.12B = message halfword 13");
                    Assert.That(mem.Read(DsegPhys + 0x14D1C, 4), Is.EqualTo(0xBE09u),
                        "fn 22B worker: [0x08014D1C] := record.2 = message halfword 9");
                    Assert.That(mem.Read(DsegPhys + 0x14D20, 4), Is.EqualTo(0xBE0Au),
                        "fn 22B worker: [0x08014D20] := record.4 = message halfword 10");
                    Assert.That(mem.Read(DsegPhys + 0x240B8, 4), Is.EqualTo(0x12u),
                        "the dispatch-index cell [0x080240B8] echoes fn 22B");
                }

                // (The fn-5 completion asserts live at the loop head - the
                // worker spans TWO stop cycles: the issue cycle parks at its
                // own mid-worker MON 377B announce, and the completion state
                // is only stable back at the next MAIN-LOOP announce.)
            }

            TestContext.Out.WriteLine($"[FN22] final idle={idle} monCalls={monCalls} workIssued={workIndex} "
                + StopReport(cpu, nd3022));
            // Frame-chain diagnostic (debug aid): B / RETA / arg slot of the
            // innermost frames at the final stop.
            {
                uint fb = cpu.Regs.B;
                for (int f = 0; f < 5 && fb >= 0x08000000 && fb < 0x08035800; f++)
                {
                    uint off = fb - 0x08000000;
                    TestContext.Out.WriteLine($"[FN22]   frame{f}: B=0x{fb:X8} RETA=0x{mem.Read(DsegPhys + off + 4, 4):X8} "
                        + $"b.24=0x{mem.Read(DsegPhys + off + 0x14, 4):X} b.30=0x{mem.Read(DsegPhys + off + 0x18, 4):X} "
                        + $"b.44=0x{mem.Read(DsegPhys + off + 0x24, 4):X} b.54=0x{mem.Read(DsegPhys + off + 0x2C, 4):X}");
                    fb = mem.Read(DsegPhys + off, 4);
                }
            }
            // Milestone-15 observation: the three slot-number cells the
            // Table-A bootstrap 1000066411 consumes ([0o225070]/[0o225074]/
            // [0o225110]; ship 1/4/6, possibly rewritten by 1000065427 ->
            // 1000003444 earlier in the same fn-5 run).
            TestContext.Out.WriteLine($"[FN22] slots sA[0x12A38]=0x{mem.Read(DsegPhys + 0x12A38, 4):X} "
                + $"sD[0x12A3C]=0x{mem.Read(DsegPhys + 0x12A3C, 4):X} sB[0x12A48]=0x{mem.Read(DsegPhys + 0x12A48, 4):X} "
                + $"[0x1280C]=0x{mem.Read(DsegPhys + 0x1280C, 4):X}");
            TestContext.Out.WriteLine($"[FN22] counter[0x26280]=0x{mem.Read(DsegPhys + 0x26280, 4):X} "
                + $"fnEcho[0x240B8]=0x{mem.Read(DsegPhys + 0x240B8, 4):X} "
                + $"cfg=[0x{mem.Read(DsegPhys + 0x1284C, 4):X} 0x{mem.Read(DsegPhys + 0x14D1C, 4):X} 0x{mem.Read(DsegPhys + 0x14D20, 4):X}]");
            // Milestone-15 spine progress cells (printed BEFORE the pins so a
            // partial run is diagnosable from the log):
            TestContext.Out.WriteLine($"[FN22] m15: done[0x14CFC]=0x{mem.Read(DsegPhys + 0x14CFC, 4):X} "
                + $"hw51[0x12854]=0x{mem.Read(DsegPhys + 0x12854, 4):X} freePage[0x14D04]=0x{mem.Read(DsegPhys + 0x14D04, 4):X} "
                + $"heap[0x14D00]=0x{mem.Read(DsegPhys + 0x14D00, 4):X} chain[0x128F8]=0x{mem.Read(DsegPhys + 0x128F8, 4):X} "
                + $"[0x12820]=0x{mem.Read(DsegPhys + 0x12820, 4):X} tblA=[0x{mem.Read(DsegPhys + 0x1280C, 4):X} 0x{mem.Read(DsegPhys + 0x12810, 4):X} 0x{mem.Read(DsegPhys + 0x12814, 4):X}]");
            TestContext.Out.WriteLine($"[FN22] m15: slot1=0x{mem.Read(0x5A800 + 2 * 1, 2):X4} slot4=0x{mem.Read(0x5A800 + 2 * 4, 2):X4} "
                + $"slot6=0x{mem.Read(0x5A800 + 2 * 6, 2):X4} Q[100]=0x{mem.Read(FrameQ * 0x800 + 100 * 2, 2):X4} "
                + $"Q[102..105,108]=[0x{mem.Read(FrameQ * 0x800 + 102 * 2, 2):X} 0x{mem.Read(FrameQ * 0x800 + 103 * 2, 2):X} 0x{mem.Read(FrameQ * 0x800 + 104 * 2, 2):X} 0x{mem.Read(FrameQ * 0x800 + 105 * 2, 2):X} 0x{mem.Read(FrameQ * 0x800 + 108 * 2, 2):X}] "
                + $"D[0..2]=[0x{mem.Read(FrameD * 0x800, 2):X} 0x{mem.Read(FrameD * 0x800 + 2, 2):X} 0x{mem.Read(FrameD * 0x800 + 4, 2):X}] T0[0]=0x{mem.Read(FrameT0 * 0x800, 2):X} "
                + $"T1[0]=0x{mem.Read(FrameT1 * 0x800, 2):X} T2[0]=0x{mem.Read(FrameT2 * 0x800, 2):X} "
                + $"drain[0x23D84]=0x{mem.Read(DsegPhys + 0x23D84, 4):X} seg6w8=0x{mem.Read(TableCPhys + 8, 4):X8}");
            {
                System.Text.StringBuilder pb = new System.Text.StringBuilder("[FN22] m15 tblA-recs nonzero: ");
                for (uint pk = 0; pk < 0x300; pk += 4)
                {
                    uint pv = mem.Read(DsegPage112Phys + pk, 4);
                    if (pv != 0)
                    {
                        pb.Append($"+0x{pk:X}=0x{pv:X} ");
                    }
                }
                TestContext.Out.WriteLine(pb.ToString());
            }
            TestContext.Out.WriteLine($"[FN22] m15 heap: head+lims=[0x{mem.Read(DsegPhys + 0x14D00, 4):X} 0x{mem.Read(DsegPhys + 0x14D04, 4):X} 0x{mem.Read(DsegPhys + 0x14D08, 4):X} 0x{mem.Read(DsegPhys + 0x14D0C, 4):X}] "
                + $"blk236=[0x{mem.Read(DsegPage236Phys, 4):X} 0x{mem.Read(DsegPage236Phys + 4, 4):X}] "
                + $"blk237=[0x{mem.Read(DsegPage237Phys, 4):X} 0x{mem.Read(DsegPage237Phys + 4, 4):X}] "
                + $"blk238=[0x{mem.Read(DsegPage238Phys, 4):X} 0x{mem.Read(DsegPage238Phys + 4, 4):X}] "
                + $"blk239=[0x{mem.Read(DsegPage239Phys, 4):X} 0x{mem.Read(DsegPage239Phys + 4, 4):X}]");

            // ── INFERRED item 89 PIN: fn 5 must complete IDENTICALLY with and
            // without the staged DSEG BSS page 236. Both [Test] entries fall
            // through into the SAME assertion set below - that identity IS the
            // pin, so nothing extra is asserted here.
            //
            // History, because it is the whole point of the pin. Milestone 15
            // staged page 236 because the fn-5 worker appeared to need it: sub
            // 1000075410's free-page probe "faulted" at LA 0x0807679C. It was
            // never a real requirement. The faulting instruction is
            //     1000075416  w1 :=      $763634
            //     1000075424  by1 laddr  $1000700000+     <- 0x08007B14
            // and 0o1000700000 + 0o763634 = 0x0807679C exactly. LADDR is an
            // ADDRESS computation: the listing's entry word
            // (CONT-STORE-10611.LISTING.TXT line 292)
            //     000442/ ALU,ADIR A,XD,DLADDR D,AM#20 COND,DATOP JMP SET SLOW2 W,PMEM 2774,0 ;
            // carries MEMRQ = MEMWR = MEMMV = 0 (raw fields, .DETAILS.TXT word
            // 000442: CS6 = 0o40000) - it reads the DMM's presented-logical-
            // address latch DLADDR. Stronger still: across ALL 14 words of the
            // family (entries 000442B-000450B, listing lines 292-298, plus the
            // seven tails at 1534-1547) there is no MEM field and NO ORB AT ALL
            // - the operand's value is never delivered to the microcode, and a
            // read whose value goes nowhere is pointless. The tails end in ORD /
            // D,X#0..X#3 / D,R / D,B, matching Wn LADDR / RLADDR / BLADDR one
            // for one. (W,PMEM proves nothing either way: entry 000426B carries
            // BOTH MEM,RD1 and W,PMEM, so it is a pipeline interlock, not
            // evidence of a fetch.)
            //
            // Taking the address of an UNMAPPED page is exactly what a free-page
            // probe is for - the heap head it builds, [0x14D00] = 0x8076810,
            // LIVES in page 236 and is handed to SINTRAN rather than
            // dereferenced. So the page fault was an engine defect, not a
            // missing page: the decode-time EA probe was translating for real.
            // A3 fixed it 2026-08-18 (LADDR address-only, Prefetch500/Mms).
            // Joint grade INFERRED (strong), not PROVEN - the listing constrains
            // the MICROCODE; that the real 5018 prefetch does not fault while
            // presenting the address is the inferred step.
            //
            // That defect is also what killed the real SINTRAN gate-2/3 boot
            // ("The Swapper stopped"): the engine wrote that trap record, so the
            // boot could never have corroborated it - same engine, same bug,
            // twice. With the fix in, this variant runs the whole fn-5 spine to
            // `set1 [0x14CFC]; ret` on 156,327 instructions, the same as the
            // staged variant. If LADDR ever starts touching memory again, THIS
            // test goes red first.
            Assert.That(m[MsgBase + 9], Is.Not.EqualTo((ushort)2),
                "no trap record: LADDR is address-only (entry 000442B has MEMRQ = 0), so the "
                + "1000075424 probe into unmapped DSEG page 236 must NOT page-fault");

            // All four work orders were issued; fn 3/22B/24B completed their
            // full cycles (asserted above), and fn 5 - the MILESTONE-14
            // ATTEMPT - ran DEEP into its worker before parking on the
            // uncarved-state wall. THE FN-5 ATTEMPT PINS (regressions here
            // mean fn 5 lost ground):
            Assert.That(workIndex, Is.EqualTo(4), "all four work functions were issued at main-loop announces");
            Assert.That(mem.Read(DsegPhys + 0x240B8, 4), Is.EqualTo(5u),
                "fn 5 DISPATCHED through the gate-BYPASS arm (1000101504) - the dispatch-index cell echoes 5");
            // The worker's real execution footprint (all first-run-in-swapper
            // for these families):
            Assert.That(cpu.ExecCount[0x04A], Is.GreaterThan(0), "W SUB3 entry 000112B ran (sub 1000110101)");
            Assert.That(cpu.ExecCount[0x0AE], Is.GreaterThan(0), "W MULAD entry 000256B ran (1000110110)");
            Assert.That(cpu.ExecCount[0x1C6], Is.GreaterThan(0), "W SFILL entry 000706B ran (1000110123 - the stats sweep)");
            Assert.That(cpu.ExecCount[0x1B3], Is.GreaterThan(0), "W BMOVE entry 000663B ran (1000110142 + the spine)");
            Assert.That(cpu.ExecCount[0x0C6], Is.GreaterThanOrEqualTo(254),
                "LOOPI entry 000306B ran the 255-entry Table-B stamp loop (1000077760)");
            Assert.That(cpu.ExecCount[0x07B] + cpu.ExecCount[0x07C], Is.GreaterThan(0), "H/W SHL entries 173B/174B ran");
            Assert.That(cpu.ExecCount[0x085], Is.GreaterThan(0), "W GETBI entry 000205B ran (sub 1000066175)");
            // (TUTTI sits only on 1000107011's ERROR arms - the healthy
            // mailbox staging skips them, so no execution pin; its 000452B
            // mapping stays INFERRED item 85.)
            // Durable fn-5 writes, all REAL microcode on the shipped program:
            // the sub-1000110007 stats sweep zeroed the counter block
            // ([0x26280] sits inside its sfill area) and the early spine
            // RESET the slot table (the fn-3 gate went 0x40 -> 0)...
            Assert.That(mem.Read(DsegPhys + 0x26280, 4), Is.EqualTo(0u),
                "fn 5's stats sweep (sfill) zeroed the total-message counter");
            Assert.That(mem.Read(DsegPhys + 0x128E4, 4), Is.EqualTo(0u),
                "fn 5's init reset the slot-table gate cell");
            // ...sub 1000103415 unpacked the SWMSG hw-68/69 descriptor block
            // (walk bound + list-head cell)...
            Assert.That(mem.Read(DsegPhys + 0x26210, 4), Is.EqualTo(8u),
                "descriptor unpack: [0o461020] := h[block+2] (the walk bound)");
            Assert.That(mem.Read(DsegPhys + 0x26214, 4), Is.EqualTo(0xF8024u),
                "descriptor unpack: [0o461024] := block+36 (the list-head cell)");
            // ...and the 255-iteration Table-B stamp loop ran (the LOOPI
            // ExecCount pin above; the per-entry FIELD layout stays uncarved
            // - no cell-level pin).
            // ── MILESTONE 15: fn 5 runs TO COMPLETION (item 87 retired, item
            // 89 = the staging). The milestone-14 wall (66411's state-0 1755
            // announce 0o20 at 1000002121 -> the 46B park) is CLEARED by the
            // staged slot descriptors; the worker runs the whole spine:
            // 1000071273 (hw44 = 0 empties its loops), the 66411 bootstrap
            // (probe finds Q[108] = F -> capacity 256, header triple
            // rewritten), 70054 (slot 6 -> state 2), 75410 (free DSEG page
            // 236 + the heap release), 76133 (the per-code group rebuild),
            // cwip, the hw-51 store, the 64476 copier re-run, 65112/65622,
            // the 24-record pool build, 72767 (the chain unlink rebuild) and
            // `set1 [0x14CFC]; ret` - then the stub returns the swapper to
            // its MAIN-LOOP announce (the loop-head break above).
            Assert.That(midWorkerAnnounce, Is.False,
                "NO mid-worker SWPFA announce - the staged Table-A world routed past every 1000003057 error arm");
            Assert.That(mem.Read(DsegPhys + 0x14CFC, 4), Is.Not.Zero,
                "fn-5 COMPLETION: the init-done flag [0x14CFC] was set1'd (1000100636) - the worker ran to its ret");
            // The post-wall spine artifacts, all REAL microcode on the shipped
            // program (byte offsets per the completion carve):
            // - the hw-51 segment count landed in [0x12854] (spine 1000100131,
            //   AFTER cwip - proves the spine passed the cwip site);
            Assert.That(mem.Read(DsegPhys + 0x12854, 4) & 0xFFFF, Is.Zero,
                "the spine stored SWMSG hw 51 (= 0) into [0x12854] past the cwip site");
            // - the shared copier 1000064476 re-ran with record base
            //   intake+0o150: [0x1284C] := hw 57, [0x14D1C] := hw 53,
            //   [0x14D20] := hw 54 (overwriting the fn-22B values);
            Assert.That(mem.Read(DsegPhys + 0x1284C, 4), Is.EqualTo(0xA557u),
                "copier re-run: [0x1284C] := SWMSG hw 57");
            Assert.That(mem.Read(DsegPhys + 0x14D1C, 4), Is.EqualTo(0xA553u),
                "copier re-run: [0x14D1C] := SWMSG hw 53");
            Assert.That(mem.Read(DsegPhys + 0x14D20, 4), Is.EqualTo(0xA554u),
                "copier re-run: [0x14D20] := SWMSG hw 54");
            // - 75410 found the first free slot-1 page (the probe anchors at
            //   the laddr of DSEG offset 0x7679C = page 236, first zero PTE
            //   at Q[236]) and stored the heap window as VA-PAGE numbers
            //   (VA >> 11: 0x100ED = 0x08076800 >> 11 = DSEG page 237, the
            //   first HEAP page - the anchor page itself is the probe base);
            Assert.That(mem.Read(DsegPhys + 0x14D04, 4), Is.EqualTo(0x100EDu),
                "75410: heap window start [0x14D04] = VA page 0x100ED (DSEG page 237)");
            Assert.That(mem.Read(DsegPhys + 0x14D00, 4), Is.Not.Zero,
                "75410: the heap free list [0x14D00] holds the released page-236 block");
            // - 72767's loop A stamped the six Table-A records (DSEG 0x38000 +
            //   n*0o144 + 0o124 := n - BSS page 112, staged writable);
            Assert.That(mem.Read(DsegPage112Phys + 1 * 100 + 84, 2), Is.EqualTo(1u),
                "72767 loop A: Table-A record 1 slot stamp (halfword at +0o124)");
            Assert.That(mem.Read(DsegPage112Phys + 6 * 100 + 84, 2), Is.EqualTo(6u),
                "72767 loop A: Table-A record 6 slot stamp");
            // - the free-frame chain was consumed down to empty (every staged
            //   frame unlinked exactly once by 34517);
            TestContext.Out.WriteLine($"[FN22] chain head after 72767: [0x128F8]=0x{mem.Read(DsegPhys + 0x128F8, 4):X} "
                + $"slot4desc=0x{mem.Read(0x5A800 + 2 * 4, 2):X4} slot6desc=0x{mem.Read(0x5A800 + 2 * 6, 2):X4} "
                + $"Q[100]=0x{mem.Read(FrameQ * 0x800 + 100 * 2, 2):X4}");
            // - slot 6 ends as {state 1, base T0}: 66411 built it two-level
            //   {state 2, base D}, 70054's b.44==1 collapse re-based it onto
            //   T0 with state 1, and 72767 phase 2's state-1 arm exits early
            //   (the `w1 comp $2; if >< go $530` at 1000074655 skips the
            //   final sweep and the state:=2 stamps):
            Assert.That(mem.Read(0x5A800 + 2 * 6, 2), Is.EqualTo(FrameT0 | (1u << 14)),
                "slot-6 descriptor ends {state 1, base T0} (the 70054 collapse + phase 2's state-1 early exit)");
            // ── INFERRED item 90 PIN (RETIRED-REFUTED, milestone 21): the
            // 1000066411 / 1000065112 write-backs the fn-5 carve relay called
            // "identity rewrites" are UNMAP writes - they store ZERO, and that
            // is the CORRECT semantics, not an engine defect.
            //
            // Why: sub 1000001755's value argument arrives in R1 (its first
            // instruction, 1000001763 `w1 =: b.34`, saves R1 into the local
            // b.34 that both store arms - 1000002343/1000002360 `w1 := b.34`
            // then `h1 =: r.0` / `w1 =: r.0` under dmof - write out). Each of
            // the three "identity" call sites executes opcode 0o204 in the
            // instruction immediately before the call:
            //     1000067132  bi1 clr      -> call 1000067133 (A[102..105])
            //     1000067266  bi1 clr      -> call 1000067267 (A[pA..])
            //     1000065221  bi1 clr      -> call 1000065222 (A[100])
            // and 0o204 is NOT an index-register clear: the swapper
            // disassembler prints R1 in BI (bit) type as "bi1", and opcodes
            // 0o204-0o207 = CLR R1-R4 (functional CpuND500 Clr.cs:18 "BIn CLR
            // (bit register clear) Hex 0x0084 + (n-1)"; DispatchMap500 row
            // 0x84-0x87 -> entry 000137B). The microcode listing settles the
            // width: CONT-STORE-10611.LISTING.TXT line 97,
            //     000137/ ALU,FZRO ORD ORT JMPMAP PRF,EOP SLOW2 ST,SAVA ;
            // carries NO TYP field, so the ORD register write is the default
            // 32 bits wide - CLR zeroes the WHOLE of R1 whatever type prefix
            // the assembler printed. (Contrast 000140B, Fn CLR, which does
            // carry TYP,F.)
            //
            // The discriminator is decisive: the one 1755 call that must write
            // a REAL value - the probe at 1000067217, which stores the PTE that
            // 1000001422 just returned - has NO `bi1 clr` before it, and it
            // duly lands nonzero (T0[0] = TokenF, asserted via the slot-6
            // descriptor above). Same for the dir-build loop's call at
            // 1000067006. So the swapper is deliberately zeroing the slot-1
            // entries for every page it has just handed to slot 6 / slot 4 -
            // ordinary pager unmapping - and the engine reproduces both arms.
            Assert.That(mem.Read(FrameQ * 0x800 + 100 * 2, 2), Is.Zero,
                "item 90: 1000065112's 1755 call is preceded by `bi1 clr` (CLR R1) - A[100] is UNMAPPED, not rewritten");
            for (uint qp = 102; qp <= 105; qp++)
            {
                Assert.That(mem.Read(FrameQ * 0x800 + qp * 2, 2), Is.Zero,
                    $"item 90: 66411 step (c) at 1000067111 zeroes A[{qp}] - the page moved into slot 6's table");
            }
            Assert.That(mem.Read(FrameQ * 0x800 + 108 * 2, 2), Is.Zero,
                "item 90: 66411 step (e) at 1000067240 zeroes A[pA] (pA = 108) - the probe page is unmapped from slot 1");
            Assert.That(mem.Read(FrameT0 * 0x800, 2), Is.EqualTo(TokenF),
                "item 90 discriminator: the PROBE store at 1000067217 has NO `bi1 clr` and DID write the real value F into T0[0]");
            Assert.That(idle, Is.True, "the engine always returned to IDLE");
        }

        /// <summary>
        /// The FAITHFUL variant: zero DSEG (the live SINTRAN boot never
        /// delivers DSEG content - the swapper runs against zeros). The
        /// build-tag comp2 pair at 0x08000016/0x08000027 must MISMATCH and
        /// the boot must route to the fatal reporter - the same shape the
        /// functional world observed.
        /// </summary>
        [Test]
        public void SwapperAttempt_ZeroDseg_Faithful()
        {
            CpuND500UC cpu = BootSwapperWorld(populateDseg: false, out Nd3022Model nd3022, out ArrayMicroMemory mem);
            RunLoadRhythm(cpu, nd3022, mem);

            long ticksBefore = cpu.TickCount;
            bool idle = SendMessage(cpu, nd3022, micfu: 0x13, budget: 2_000_000);
            TestContext.Out.WriteLine($"[ATTEMPT-ZERO] idle={idle} " + StopReport(cpu, nd3022));
            TestContext.Out.WriteLine($"[ATTEMPT-ZERO] run ticks={cpu.TickCount - ticksBefore} " +
                $"instr={cpu.Prefetch.InstructionsCompleted} lastOpcode={Convert.ToString(cpu.Prefetch.Opcode, 8)}B P=0x{cpu.Regs.P:X8}");

            // ── The FAITHFUL zero-DSEG shape, pinned: the build-tag comp2
            // pair (0x08000016/0x08000027 vs DSEG 'REV.'/'-K01') MISMATCHES
            // against zeros, the boot routes to the FATAL REPORTER
            // (0x0800062F), which runs dcc + MON 377B(2 args) - the process
            // parks on a MOCALL record from the reporter's call site, and the
            // main loop / RIOM intake are never reached. ──
            ushort[] m = nd3022.Nd100Memory;
            Assert.That(idle, Is.True, "clean park at IDLE");
            Assert.That(m[MsgBase + 2], Is.EqualTo((ushort)3), "answered");
            Assert.That(m[MsgBase + 9], Is.EqualTo((ushort)1), "STOPR = 1 - the fatal reporter's MON 377B");
            Assert.That(m[MsgBase + 11], Is.EqualTo((ushort)0xFF), "MCNO = 377B (N5SWAP)");
            Assert.That(m[MsgBase + 10], Is.EqualTo((ushort)2), "argc = 2 (the reporter's SWPFA + param block)");
            Assert.That(((uint)m[MsgBase + 7] << 16) | m[MsgBase + 8], Is.EqualTo(0x08000687u),
                "saved P = the fatal reporter's MON return address");
            Assert.That(cpu.ExecCount[0x0F3], Is.Zero, "RIOM never ran - the main loop was never reached");
        }

        /// <summary>Formats <paramref name="count"/> halfwords for a debug print.</summary>
        private static string[] Dump16(ArrayMicroMemory mem, uint addr, int count)
        {
            string[] r = new string[count];
            for (int i = 0; i < count; i++)
            {
                r[i] = mem.Read(addr + (uint)(i * 2), 2).ToString("X4");
            }
            return r;
        }

        /// <summary>
        /// Formats the answered message's stop record for the attempt report.
        /// </summary>
        private static string StopReport(CpuND500UC cpu, Nd3022Model nd3022)
        {
            ushort[] m = nd3022.Nd100Memory;
            uint restartP = ((uint)m[MsgBase + 10] << 16) | m[MsgBase + 11];
            uint stopP = ((uint)m[MsgBase + 12] << 16) | m[MsgBase + 13];
            uint la = ((uint)m[MsgBase + 15] << 16) | m[MsgBase + 16];
            return $"N5STA={m[MsgBase + 2]} STOPR={m[MsgBase + 9]} restartP=0x{restartP:X8} P=0x{stopP:X8} "
                 + $"TRAPN={Convert.ToString(m[MsgBase + 14], 8)}B LA=0x{la:X8} physSeg={m[MsgBase + 17]:X} "
                 + $"status={Convert.ToString(m[MsgBase + 18], 8)}B | engineP=0x{cpu.Regs.P:X8} "
                 + $"instr={cpu.Prefetch.InstructionsCompleted} ticks={cpu.TickCount}";
        }
    }
}
