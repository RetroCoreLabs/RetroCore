//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Sun;
using RetroCore.Machines.Sun3.Mmu;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Verbatim port of the legacy <c>Emulated.Tests/Sun3MMUTests.cs</c>
    /// suite. The legacy test drove the MMU via byte-level reads/writes at
    /// the canonical FC=3 region addresses (0x10000000 = PAGEMAP,
    /// 0x20000000 = SEGMAP, 0x30000000 = CONTEXT). The new MMU split that
    /// surface into chip wrappers (<see cref="Sun3PagemapRegister"/>,
    /// <see cref="Sun3SegmapRegister"/>, <see cref="Sun3ContextRegister"/>),
    /// so this fixture exercises them through the SAME address protocol --
    /// the kernel's getpgmap/setpgmap/getsegmap/setsegmap helpers (see
    /// <c>sys/sun3/debug/map.s</c>) issue moves.b/moves.l to exactly these
    /// addresses with DFC=3.
    /// </summary>
    /// <remarks>
    /// <para>The legacy suite passed against an emulator that BOOTED
    /// SunOS 4.1.1. Any divergence here is a regression. In particular
    /// <see cref="SegmentMap_DifferentContextsAreIndependent"/> is the
    /// new property the existing <c>Sun3MMUTests.cs</c> doesn't cover.</para>
    /// </remarks>
    [TestFixture]
    public sealed class Sun3MmuLegacyPortTests
    {
        private Sun3MMU _mmu = null!;
        private Sun3PagemapRegister _pagemap = null!;
        private Sun3SegmapRegister _segmap = null!;
        private Sun3ContextRegister _context = null!;

        [SetUp]
        public void SetUp()
        {
            _mmu = new Sun3MMU();
            _pagemap = new Sun3PagemapRegister(_mmu);
            _segmap = new Sun3SegmapRegister(_mmu);
            _context = new Sun3ContextRegister(_mmu);
        }

        // Dispatch a legacy-style Read(addr) against the right chip wrapper.
        private byte Read(uint addr)
        {
            uint type = (addr >> 28) & 0xF;
            return type switch
            {
                0x1 => _pagemap.ReadByte(addr),
                0x2 => _segmap.ReadByte(addr),
                0x3 => _context.ReadByte(addr),
                _ => 0xFF,
            };
        }

        // Dispatch a legacy-style Write(addr, value).
        private void Write(uint addr, byte value)
        {
            uint type = (addr >> 28) & 0xF;
            switch (type)
            {
                case 0x1: _pagemap.WriteByte(addr, value); break;
                case 0x2: _segmap.WriteByte(addr, value); break;
                case 0x3: _context.WriteByte(addr, value); break;
            }
        }

        // ── Reset / Initialization ────────────────────────────────────────

        [Test]
        public void Reset_SetsAllSegmapEntriesToInvalidPmeg()
        {
            // Legacy convention: PMEG 255 = catch-all "invalid". The new MMU's
            // Sun3 invalid pmeg is whatever the code calls SEGINV; verify the
            // post-reset byte read returns SOMETHING with the high bit set or
            // a documented sentinel value. If the value diverges between
            // legacy and new the kernel's SEGINV checks (locore.s) will see
            // a different layout.
            _mmu.Reset();
            for (uint seg = 0; seg < 16; seg++)
            {
                uint addr = 0x20000000u | (seg << 17);
                byte pmeg = Read(addr);
                Assert.That(pmeg, Is.EqualTo((byte)0xFF),
                    "Segment " + seg + " must read as PMEG 0xFF after reset to match the legacy MMU's invalid sentinel.");
            }
        }

        [Test]
        public void Reset_ClearsAllPagemapEntries()
        {
            Write(0x20000000u, 0); // segmap[ctx=0, seg=0] = PMEG 0
            Write(0x10000000u, 0x80); // PTE byte 0 = 0x80 (V)
            Write(0x10000001u, 0x00);
            Write(0x10000002u, 0x00);
            Write(0x10000003u, 0x01); // PGFRAME = 1

            _mmu.Reset();

            Write(0x20000000u, 0); // re-set segmap
            byte b0 = Read(0x10000000u);
            Assert.That(b0, Is.EqualTo((byte)0), "PTE byte 0 must be 0 after reset.");
        }

        // ── Segment Map ──────────────────────────────────────────────────

        [Test]
        public void SegmentMap_WriteAndReadBack()
        {
            uint segAddr = 0x20000000u | (10u << 17);
            Write(segAddr, 42);
            Assert.That(Read(segAddr), Is.EqualTo((byte)42));
        }

        /// <summary>
        /// THE critical test missing from the existing
        /// <c>Sun3MMUTests.cs</c>. Verifies that each of the 8 contexts has
        /// its own 4096-entry segment map. SunOS uses multiple contexts at
        /// boot (KCONTEXT for kernel, USERCONTEXT for proc1 etc); if the
        /// chip wrapper accidentally ignored the context register, both
        /// contexts would see the same value here.
        /// </summary>
        [Test]
        public void SegmentMap_DifferentContextsAreIndependent()
        {
            // Context 0, write PMEG 10 to segment 5.
            Write(0x30000000u, 0);
            uint segAddr = 0x20000000u | (5u << 17);
            Write(segAddr, 10);

            // Context 1, write PMEG 20 to the same segment.
            Write(0x30000000u, 1);
            Write(segAddr, 20);

            // Switch back to context 0: PMEG 10 must still be there.
            Write(0x30000000u, 0);
            Assert.That(Read(segAddr), Is.EqualTo((byte)10),
                "Context 0 segment 5 must retain PMEG 10 across a context switch.");

            // Switch to context 1: PMEG 20.
            Write(0x30000000u, 1);
            Assert.That(Read(segAddr), Is.EqualTo((byte)20),
                "Context 1 segment 5 must hold PMEG 20.");
        }

        // ── Page Map ─────────────────────────────────────────────────────

        [Test]
        public void PageMap_Write32BitPteAndReadBack_ByteByByte()
        {
            // Mirror SunOS kernel's getpgmap/setpgmap: 4 byte writes via
            // FC=3 0x1xxxxxxx then 4 byte reads.
            Write(0x30000000u, 0);
            Write(0x20000000u, 0); // segmap[ctx=0, seg=0] = PMEG 0

            uint pteVal = 0xE0C00001u; // V|W|S|PGTYPE=3|PGFRAME=1
            Write(0x10000000u, (byte)((pteVal >> 24) & 0xFF));
            Write(0x10000001u, (byte)((pteVal >> 16) & 0xFF));
            Write(0x10000002u, (byte)((pteVal >> 8) & 0xFF));
            Write(0x10000003u, (byte)(pteVal & 0xFF));

            byte b0 = Read(0x10000000u);
            byte b1 = Read(0x10000001u);
            byte b2 = Read(0x10000002u);
            byte b3 = Read(0x10000003u);
            uint readPte = (uint)((b0 << 24) | (b1 << 16) | (b2 << 8) | b3);
            Assert.That(readPte, Is.EqualTo(pteVal),
                "PTE must round-trip byte-by-byte: expected 0x" + pteVal.ToString("X8")
                + ", got 0x" + readPte.ToString("X8"));
        }

        // ── Context Register ─────────────────────────────────────────────

        [Test]
        public void ContextRegister_WriteAndReadBack()
        {
            Write(0x30000000u, 5);
            Assert.That(Read(0x30000000u), Is.EqualTo((byte)5));
        }

        [Test]
        public void ContextRegister_OnlyLower3BitsUsed()
        {
            Write(0x30000000u, 0xFF);
            Assert.That(Read(0x30000000u), Is.EqualTo((byte)7),
                "Context must mask to 3 bits (Sun-3 supports 8 contexts).");
        }

        // ── Cross-context PAGEMAP write/read ─────────────────────────────

        /// <summary>
        /// Kernel sequence reproduction: in context 0, set segmap seg 0 ->
        /// PMEG 0, write PTE; switch to context 1, set segmap seg 0 -> PMEG
        /// 0 (same physical pmeg), the PTE there must STILL be the value
        /// written in context 0. PTEs are PMEG-indexed, NOT context-indexed
        /// -- contexts only differ in segmap, the PMEGs themselves are
        /// shared across contexts.
        /// </summary>
        [Test]
        public void PageMap_SharedAcrossContexts_WhenSegmapPointsToSamePmeg()
        {
            Write(0x30000000u, 0);
            Write(0x20000000u, 0); // ctx 0 seg 0 -> PMEG 0
            Write(0x10000000u, 0x80); // PTE byte 0 = V

            Write(0x30000000u, 1);
            Write(0x20000000u, 0); // ctx 1 seg 0 -> PMEG 0 (same PMEG!)

            Assert.That(Read(0x10000000u), Is.EqualTo((byte)0x80),
                "PTE for PMEG 0 must be the same regardless of context (PTEs live in PMEGs, not contexts).");
        }

        /// <summary>
        /// Counter-test: in context 0 use PMEG 0, in context 1 use PMEG 1.
        /// The PTEs at seg 0 must differ -- because they're in different
        /// PMEGs even though the VA is the same.
        /// </summary>
        [Test]
        public void PageMap_DifferentPmegs_DifferentPtes_EvenAcrossContexts()
        {
            Write(0x30000000u, 0);
            Write(0x20000000u, 0); // ctx 0 seg 0 -> PMEG 0
            Write(0x10000000u, 0xC0); // ctx 0 view: PTE byte 0 = V|W

            Write(0x30000000u, 1);
            Write(0x20000000u, 1); // ctx 1 seg 0 -> PMEG 1
            Write(0x10000000u, 0x80); // ctx 1 view: PTE byte 0 = V only

            Write(0x30000000u, 0);
            Assert.That(Read(0x10000000u), Is.EqualTo((byte)0xC0),
                "Ctx 0 sees its own PMEG 0 PTE.");

            Write(0x30000000u, 1);
            Assert.That(Read(0x10000000u), Is.EqualTo((byte)0x80),
                "Ctx 1 sees its own PMEG 1 PTE.");
        }
    }
}
