//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Cpu;
using RetroCore.Machines.Coco.Chips;
using NUnit.Framework;

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>
    /// GIME (TCC1014) MMU tests aligned line-for-line with MAME <c>gime.cpp</c>'s
    /// memory model. These lock the exact translation the real chip performs so the
    /// CPU's banked writes and the video DMA's reads can never drift apart (the
    /// failure mode that left gshell rendering a solid colour).
    /// </summary>
    /// <remarks>
    /// <para><b>MAME reference (src/mame/trs/gime.cpp):</b></para>
    /// Reference rules captured here:
    ///  - MMU reset map (init): <c>m_mmu[i] = m_mmu[i+8] = 56 + i</c> (lines 308-310).
    ///  - Task select: <c>bank += (m_gime_registers[1] &amp; 0x01) ? 8 : 0</c> (line 544).
    ///  - Block lookup: <c>block = m_mmu[bank]</c> (line 547).
    ///  - 2-8 MB high bits: <c>block |= (($FF9B &gt;&gt; 4) &amp; 3) &lt;&lt; 8</c> (line 550).
    ///  - RAM address: <c>memory_pointer(block * 0x2000)</c> = <c>ram[(block*0x2000) % ram_size]</c> (lines 588, 611-613).
    ///  - Video base: <c>($FF9E &lt;&lt; 3) | ($FF9D &lt;&lt; 11)</c> (lines 1220-1221).
    /// </remarks>
    [TestFixture]
    [Category("Coco")]
    [Category("Gime")]
    [Category("GimeMmu")]
    public class GimeMmuReferenceTests
    {
        private const int Ram512K = 512 * 1024;
        private const int Block = 0x2000;     // 8 KB page
        private const int Blocks512K = Ram512K / Block; // 64

        // MAME memory_pointer(block * 0x2000) % ram_size — the authoritative
        // CPU-visible physical address for a given MMU block on a given RAM size.
        private static int MamePhysical(int block, int offset, int ramSize)
            => ((block * Block) % ramSize) + offset;

        // ── Reset / standard map ─────────────────────────────────────────────

        [Test]
        public void ResetMap_MatchesMame_TopEightBlocks()
        {
            // MAME init: m_mmu[i] = m_mmu[i+8] = 56 + i. With the MMU disabled the
            // standard map is the top 64 KB (blocks 56-63) of physical RAM.
            Gime g = new Gime(Ram512K);
            for (int page = 0; page < 8; page++)
            {
                int expectedBlock = 56 + page;
                Assert.That(g.MapCpuToPhysical((ushort)(page * Block)),
                    Is.EqualTo(MamePhysical(expectedBlock, 0, Ram512K)),
                    $"standard-map page {page}");
            }
        }

        // ── High bank values (the values EOU actually writes) ────────────────

        [Test]
        public void HighBankValues_FoldByModulo_LikeMame()
        {
            // NitrOS-9 EOU writes 8-bit bank values whose top bits exceed the 64
            // blocks a 512 KB machine has (observed live: $94, $FD, $BE). MAME folds
            // these with `(block * 0x2000) % ram_size`; for a power-of-two RAM size
            // that equals `(block % 64) * 0x2000`. Verify our decode agrees.
            int[] liveBankValues = { 0x94, 0xFD, 0xBE, 0x37, 0x00, 0x3B };
            Gime g = new Gime(Ram512K);
            g.WriteRegister(0xFF90, 0x40); // INIT0 MMU enable, task 0
            for (int i = 0; i < liveBankValues.Length; i++)
            {
                int bank = liveBankValues[i];
                g.WriteRegister(0xFFA0, (byte)bank);   // task0 page0
                Assert.That(g.MapCpuToPhysical(0x0000),
                    Is.EqualTo(MamePhysical(bank, 0, Ram512K)),
                    $"bank value ${bank:X2}");
            }
        }

        // ── The critical invariant the orange gshell screen violated ─────────

        [Test]
        public void CpuWrite_IsReadBackByVideoDma_AtSamePhysical()
        {
            // gshell drew its desktop into a page the MMU mapped to physical $76000
            // (block $3B) and pointed the video base ($FF9D/$FF9E) at the same spot.
            // The CPU write MUST be visible to the video DMA read — if these diverge,
            // the screen renders as a flat colour (which is exactly what happened).
            Gime g = new Gime(Ram512K);
            g.WriteRegister(0xFFA0, 0x3B);   // task0 page0 → block $3B ($76000)
            g.WriteRegister(0xFF90, 0x40);   // INIT0 MMU enable

            // Set the video base to that same block: $76000 >> 11 = $EC.
            g.WriteRegister(0xFF9D, 0xEC);
            g.WriteRegister(0xFF9E, 0x00);
            Assert.That(g.VideoBaseAddress, Is.EqualTo(0x76000), "video base = block $3B");

            // CPU writes a recognisable pattern across the first bytes of the page.
            for (int i = 0; i < 16; i++)
                g.WriteCpu((ushort)i, (byte)(0xA0 + i));

            // The video DMA (ReadPhysical) must see exactly those bytes.
            for (int i = 0; i < 16; i++)
                Assert.That(g.ReadPhysical((uint)(g.VideoBaseAddress + i)),
                    Is.EqualTo((byte)(0xA0 + i)),
                    $"video DMA byte {i} must equal the CPU write");
        }

        [Test]
        public void CpuWrite_VideoRoundTrip_Task1_HighBank()
        {
            // The same round-trip under the exact live gshell conditions: task 1
            // active (INIT1 TR=1) and an 8-bit bank value. The write and the video
            // read must still agree.
            Gime g = new Gime(Ram512K);
            g.WriteRegister(0xFFA8, 0xFB);   // task1 page0 → $FB folds to block $3B ($76000)
            g.WriteRegister(0xFF90, 0x40);   // MMU enable
            g.WriteRegister(0xFF91, 0x01);   // INIT1 TR=1 → task 1
            Assert.That(g.ActiveTask, Is.EqualTo(1));

            int physical = g.MapCpuToPhysical(0x0000);
            Assert.That(physical, Is.EqualTo(MamePhysical(0xFB, 0, Ram512K)));
            Assert.That(physical, Is.EqualTo(0x76000), "$FB folds to block $3B on 512 KB");

            g.WriteCpu(0x0010, 0x5A);
            Assert.That(g.ReadPhysical((uint)(physical + 0x10)), Is.EqualTo(0x5A));
        }

        // ── $FF9B 2 MB bank bits fold away on 512 KB (MAME parity) ────────────

        [Test]
        public void Ff9bBankBits_DoNotChangePhysical_On512K()
        {
            // MAME ORs ($FF9B>>4 & 3)<<8 into the block, then takes % ram_size.
            // 256 (one $FF9B step) is a multiple of the 64-block count, so on 512 KB
            // it folds away. Our MMU ignores $FF9B for 512 KB — verify that matches
            // MAME's folded result (so we never read the wrong 512 KB bank).
            Gime g = new Gime(Ram512K);
            g.WriteRegister(0xFFA0, 0x05);
            g.WriteRegister(0xFF90, 0x40);
            int baseline = g.MapCpuToPhysical(0x0000);

            g.WriteRegister(0xFF9B, 0x30); // set $FF9B bits 5:4 = 3 (a 2 MB-style bank)
            Assert.That(g.MapCpuToPhysical(0x0000), Is.EqualTo(baseline),
                "$FF9B 2 MB bank bits must not move the 512 KB physical address");

            // And the MAME formula for the same inputs lands at the same place.
            int blockWithFf9b = 0x05 | (((0x30 >> 4) & 3) << 8); // 0x305
            Assert.That(baseline, Is.EqualTo(MamePhysical(blockWithFf9b, 0, Ram512K)));
        }

        // ── Page boundary across the whole 64 KB window ──────────────────────

        [Test]
        public void EveryPage_MapsThroughItsOwnBank()
        {
            // Map each of the 8 CPU pages to a distinct block and confirm the offset
            // within the page is preserved and the page boundaries are exact.
            Gime g = new Gime(Ram512K);
            byte[] banks = { 0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17 };
            for (int page = 0; page < 8; page++)
                g.WriteRegister((uint)(0xFFA0 + page), banks[page]);
            g.WriteRegister(0xFF90, 0x40); // MMU enable

            for (int page = 0; page < 8; page++)
            {
                ushort lo = (ushort)(page * Block);
                ushort hi = (ushort)(page * Block + 0x1FFF);
                Assert.That(g.MapCpuToPhysical(lo), Is.EqualTo(MamePhysical(banks[page], 0, Ram512K)), $"page {page} first byte");
                Assert.That(g.MapCpuToPhysical(hi), Is.EqualTo(MamePhysical(banks[page], 0x1FFF, Ram512K)), $"page {page} last byte");
            }
        }

        // ── Full-window CPU-write → video-read round-trip (all 8 pages) ───────

        [Test]
        public void EveryPage_CpuWrite_VisibleToVideoDma()
        {
            // The comprehensive form of the orange-screen invariant: map all 8 CPU
            // pages to 8 distinct RAM blocks, stamp a unique byte into each page, and
            // confirm the video DMA (ReadPhysical) sees every one at its physical slot.
            Gime g = new Gime(Ram512K);
            // Use blocks 0..7 (plain low RAM, never ROM-gated) so reads come straight back.
            byte[] banks = { 0, 1, 2, 3, 4, 5, 6, 7 };
            for (int page = 0; page < 8; page++)
                g.WriteRegister((uint)(0xFFA0 + page), banks[page]);
            g.WriteRegister(0xFF90, 0x40); // MMU enable

            for (int page = 0; page < 8; page++)
            {
                ushort logical = (ushort)(page * Block + 0x55);
                g.WriteCpu(logical, (byte)(0xC0 + page));
            }

            for (int page = 0; page < 8; page++)
            {
                int physical = MamePhysical(banks[page], 0x55, Ram512K);
                Assert.That(g.ReadPhysical((uint)physical), Is.EqualTo((byte)(0xC0 + page)),
                    $"video DMA must see the CPU write for page {page}");
            }
        }

        // ── MMU register read-back is 6-bit (MAME read_mmu_register) ─────────

        [Test]
        public void MmuRegister_ReadBack_IsMaskedToSixBits()
        {
            // The GIME's 8 MMU bank registers are 6-bit: reading one returns only the
            // low-6 block number (MAME gime.cpp read_mmu_register: m_mmu & 0x3f). EOU
            // writes 8-bit values (e.g. $94, $FD, $BE, $40) whose high bits must NOT
            // survive the read-back, or code that reads a bank register computes the
            // wrong block.
            Gime g = new Gime(Ram512K);
            int[] written = { 0x94, 0xFD, 0xBE, 0x40, 0xC5, 0x3E, 0x05 };
            for (int i = 0; i < written.Length; i++)
            {
                g.WriteRegister(0xFFA0, (byte)written[i]);
                Assert.That(g.ReadRegister(0xFFA0), Is.EqualTo((byte)(written[i] & 0x3F)),
                    $"read-back of bank value ${written[i]:X2} must be its low 6 bits");
            }

            // The physical mapping still uses the full written value folded by RAM size
            // (so the read-back masking does NOT change where memory actually lands).
            g.WriteRegister(0xFFA0, 0x40);
            g.WriteRegister(0xFF90, 0x40); // MMU enable
            Assert.That(g.MapCpuToPhysical(0x0000), Is.EqualTo(MamePhysical(0x40, 0, Ram512K)),
                "$40 still folds to block 0 for the actual mapping");
        }

        // ── IMmuInspectable debug surface ─────────────────────────────────────

        [Test]
        public void Inspectable_Mappings_CoverWholeWindow_AndMatchTranslation()
        {
            // The generic mmu.map / mmu.translate surface must agree with the real
            // MapCpuToPhysical, and the 8 mapping windows must tile $0000-$FFFF exactly.
            Gime g = new Gime(Ram512K);
            byte[] banks = { 0x08, 0x09, 0x0A, 0x0B, 0x0C, 0x0D, 0x0E, 0x0F };
            for (int page = 0; page < 8; page++)
                g.WriteRegister((uint)(0xFFA0 + page), banks[page]);
            g.WriteRegister(0xFF90, 0x40); // MMU enable

            IMmuInspectable mmu = g;
            Assert.That(mmu.MmuEnabled, Is.True);

            IReadOnlyList<MmuMappingEntry> map = mmu.GetMmuMappings();
            Assert.That(map.Count, Is.EqualTo(8), "8 GIME pages");

            for (int page = 0; page < 8; page++)
            {
                MmuMappingEntry e = map[page];
                Assert.That(e.LogicalStart, Is.EqualTo((ulong)(page * Block)), $"page {page} logical start");
                Assert.That(e.LogicalEnd, Is.EqualTo((ulong)(page * Block + 0x1FFF)), $"page {page} logical end");
                Assert.That(e.PhysicalStart, Is.EqualTo((ulong)g.MapCpuToPhysical((ushort)(page * Block))),
                    $"page {page} physical matches MapCpuToPhysical");
                Assert.That(e.Kind, Is.EqualTo("RAM"), $"page {page} is RAM (blocks $08-$0F)");
            }
        }

        [Test]
        public void Inspectable_Translate_MatchesMapCpuToPhysical()
        {
            Gime g = new Gime(Ram512K);
            g.WriteRegister(0xFFA3, 0x3B);   // page 3 ($6000) → block $3B ($76000)
            g.WriteRegister(0xFF90, 0x40);

            IMmuInspectable mmu = g;
            bool mapped = mmu.TryTranslateForDebug(0x6010, out MmuTranslationResult r);
            Assert.That(mapped, Is.True);
            Assert.That(r.PhysicalAddress, Is.EqualTo((ulong)g.MapCpuToPhysical(0x6010)));
            Assert.That(r.PhysicalAddress, Is.EqualTo(0x76010ul));
            Assert.That(r.Kind, Is.EqualTo("RAM"));
        }

        [Test]
        public void Inspectable_ReportsRom_ForRomGatedPage()
        {
            // With a ROM present, TY=0, and a page mapped into the ROM block region
            // ($3C-$3F), the inspectable surface must classify it as ROM (matching
            // what ReadCpu returns), while still reporting the underlying RAM physical.
            Gime g = new Gime(Ram512K) { Rom = new byte[0x8000] };
            g.WriteRegister(0xFFA6, 0x3C);   // page 6 ($C000) → block $3C (ROM region)
            g.WriteRegister(0xFF90, 0x40);   // MMU enable (TY defaults to 0 = ROM map)

            IMmuInspectable mmu = g;
            mmu.TryTranslateForDebug(0xC000, out MmuTranslationResult r);
            Assert.That(r.Kind, Does.Contain("ROM"), "block $3C with TY=0 reads as ROM");

            // Flip SAM TY → all-RAM; the same page now reports RAM.
            g.SamTyRam = true;
            mmu.TryTranslateForDebug(0xC000, out MmuTranslationResult r2);
            Assert.That(r2.Kind, Is.EqualTo("RAM"), "TY=1 makes the whole window RAM");
        }

        [Test]
        public void Inspectable_DisabledMmu_ReportsStandardTopOfRam()
        {
            // MMU off → the inspectable map is the standard top-64 KB map (blocks 56-63).
            Gime g = new Gime(Ram512K);
            IMmuInspectable mmu = g;
            Assert.That(mmu.MmuEnabled, Is.False);

            IReadOnlyList<MmuMappingEntry> map = mmu.GetMmuMappings();
            Assert.That(map[0].PhysicalStart, Is.EqualTo((ulong)(56 * Block)));
            Assert.That(map[7].PhysicalStart, Is.EqualTo((ulong)(63 * Block)));
        }

        [Test]
        public void Inspectable_Status_ReflectsTaskAndEnable()
        {
            Gime g = new Gime(Ram512K);
            g.WriteRegister(0xFF90, 0x40);   // MMU enable
            g.WriteRegister(0xFF91, 0x01);   // task 1

            IMmuInspectable mmu = g;
            Assert.That(mmu.MmuEnabled, Is.True);
            IReadOnlyList<MmuStatusEntry> status = mmu.GetMmuStatus();

            bool sawEnabled = false, sawTask = false;
            for (int i = 0; i < status.Count; i++)
            {
                if (status[i].Name == "Active task" && status[i].Value.StartsWith("1")) sawTask = true;
                if (status[i].Name == "Enabled" && status[i].Value.StartsWith("yes")) sawEnabled = true;
            }
            Assert.That(sawEnabled, Is.True, "status lists Enabled=yes");
            Assert.That(sawTask, Is.True, "status lists Active task=1");
        }
    }
}
