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
    /// GIME (TCC1014) MMU tests. They hold the translation from CPU address to RAM, so that the
    /// CPU's banked writes and the video DMA's reads can never drift apart (if they do, the
    /// screen shows one solid colour).
    /// </summary>
    /// <remarks>
    /// <para><b>Source: Color Computer 3 Service Manual (Tandy, 26-3334), pages 15 and 16:</b></para>
    ///  - the MMU is 16 registers of 6 bits in two sets of 8 ($FFA0-$FFA7 and $FFA8-$FFAF);
    ///    the TR bit of $FF91 chooses the set.
    ///  - bits 5-0 of the register are RAM address bits A18-A13, so one block is 8 KB.
    ///  - blocks $38-$3F are $70000-$7FFFF, the top 64 KB of a 512 KB machine.
    /// <para>No document found for the values after a reset (the manual says that software must
    /// load the registers first), nor for $FF9B as extra address bits for 2 MB.
    /// Both are our choice.</para>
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

        // The physical RAM address of an offset in an MMU block: 8 KB for each block number, and the
        // number wraps round at the end of the RAM.
        private static int PhysicalOf(int block, int offset, int ramSize)
            => ((block * Block) % ramSize) + offset;

        // ── Reset / standard map ─────────────────────────────────────────────

        [Test]
        public void ResetMap_IsTheTopEightBlocks()
        {
            // With the MMU disabled the standard map is the top 64 KB (blocks 56-63) of physical RAM:
            // blocks $38-$3F (service manual, page 16).
            Gime g = new Gime(Ram512K);
            for (int page = 0; page < 8; page++)
            {
                int expectedBlock = 56 + page;
                Assert.That(g.MapCpuToPhysical((ushort)(page * Block)),
                    Is.EqualTo(PhysicalOf(expectedBlock, 0, Ram512K)),
                    $"standard-map page {page}");
            }
        }

        // ── High bank values (the values EOU actually writes) ────────────────

        [Test]
        public void HighBankValues_FoldByModulo()
        {
            // NitrOS-9 EOU writes 8-bit bank values whose top bits exceed the 64
            // blocks a 512 KB machine has (seen: $94, $FD, $BE). The register has 6 bits (service manual,
            // page 15), so bits 7-6 cannot move the address: `(block % 64) * 0x2000`, which is the same
            // as `(block * 0x2000) % ram_size` here.
            int[] liveBankValues = { 0x94, 0xFD, 0xBE, 0x37, 0x00, 0x3B };
            Gime g = new Gime(Ram512K);
            g.WriteRegister(0xFF90, 0x40); // INIT0 MMU enable, task 0
            for (int i = 0; i < liveBankValues.Length; i++)
            {
                int bank = liveBankValues[i];
                g.WriteRegister(0xFFA0, (byte)bank);   // task0 page0
                Assert.That(g.MapCpuToPhysical(0x0000),
                    Is.EqualTo(PhysicalOf(bank, 0, Ram512K)),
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
            Assert.That(physical, Is.EqualTo(PhysicalOf(0xFB, 0, Ram512K)));
            Assert.That(physical, Is.EqualTo(0x76000), "$FB folds to block $3B on 512 KB");

            g.WriteCpu(0x0010, 0x5A);
            Assert.That(g.ReadPhysical((uint)(physical + 0x10)), Is.EqualTo(0x5A));
        }

        // ── $FF9B 2 MB bank bits fold away on 512 KB ──────────────────────────

        [Test]
        public void Ff9bBankBits_DoNotChangePhysical_On512K()
        {
            // On a 2 MB machine bits 5-4 of $FF9B are bits 9-8 of the block number (no document found).
            // 256 (one $FF9B step) is a multiple of the 64-block count, so on 512 KB
            // it folds away. Our MMU ignores $FF9B for 512 KB: that must give
            // the same address (so we never read the wrong 512 KB bank).
            Gime g = new Gime(Ram512K);
            g.WriteRegister(0xFFA0, 0x05);
            g.WriteRegister(0xFF90, 0x40);
            int baseline = g.MapCpuToPhysical(0x0000);

            g.WriteRegister(0xFF9B, 0x30); // set $FF9B bits 5:4 = 3 (a 2 MB-style bank)
            Assert.That(g.MapCpuToPhysical(0x0000), Is.EqualTo(baseline),
                "$FF9B 2 MB bank bits must not move the 512 KB physical address");

            // The block number with the $FF9B bits in it lands at the same place.
            int blockWithFf9b = 0x05 | (((0x30 >> 4) & 3) << 8); // 0x305
            Assert.That(baseline, Is.EqualTo(PhysicalOf(blockWithFf9b, 0, Ram512K)));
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
                Assert.That(g.MapCpuToPhysical(lo), Is.EqualTo(PhysicalOf(banks[page], 0, Ram512K)), $"page {page} first byte");
                Assert.That(g.MapCpuToPhysical(hi), Is.EqualTo(PhysicalOf(banks[page], 0x1FFF, Ram512K)), $"page {page} last byte");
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
                int physical = PhysicalOf(banks[page], 0x55, Ram512K);
                Assert.That(g.ReadPhysical((uint)physical), Is.EqualTo((byte)(0xC0 + page)),
                    $"video DMA must see the CPU write for page {page}");
            }
        }

        // ── MMU register read-back is 6-bit ──────────────────────────────────

        [Test]
        public void MmuRegister_ReadBack_IsMaskedToSixBits()
        {
            // The GIME's MMU registers have 6 bits (service manual, page 15), so reading one returns only
            // the low-6 block number. The manual calls the registers write only; no document found for
            // what a read gives. EOU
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
            Assert.That(g.MapCpuToPhysical(0x0000), Is.EqualTo(PhysicalOf(0x40, 0, Ram512K)),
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
