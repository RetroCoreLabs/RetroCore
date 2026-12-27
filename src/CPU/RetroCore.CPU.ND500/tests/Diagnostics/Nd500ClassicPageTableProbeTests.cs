//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Diagnostics
{
    /// <summary>
    /// Pins the classic ND-500 segment and page table decode that <see cref="Nd500ClassicPageTableProbe"/>
    /// reports, including the two cases where a wrong answer would look like a measurement.
    /// </summary>
    /// <remarks>
    /// The probe exists to answer plan item X5, so its failure modes matter more than its happy
    /// path. Two are pinned deliberately:
    ///  - an UNREADABLE entry must never print as zero, because zero is a real table value here.
    ///  - the protection bits must not fold into the page frame, which is the bug the functional
    ///    walker's own remarks record for the PST width.
    /// A fake memory is used rather than a machine, so these run without a boot.
    /// </remarks>
    [TestFixture]
    public sealed class Nd500ClassicPageTableProbeTests
    {
        /// <summary>The PST base used throughout; an arbitrary but page-aligned physical address.</summary>
        private const uint PstBase = 0x00035000;

        /// <summary>
        /// Builds a reader over a fixed set of halfword cells. Any address not in the dictionary is
        /// reported as unreadable, which is what the real reader does outside installed memory.
        /// </summary>
        /// <param name="cells">
        /// Physical byte address to halfword value.
        /// </param>
        /// <returns>
        /// A reader shaped like the one <see cref="Nd500ClassicPageTableProbe.Describe"/> takes.
        /// </returns>
        private static Func<uint, int, uint?> ReaderOver(Dictionary<uint, uint> cells)
        {
            return (addr, width) =>
            {
                if (cells.TryGetValue(addr, out uint v))
                {
                    return v;
                }
                return null;
            };
        }

        /// <summary>
        /// A zero PST word is named as the no-mapping condition, not decoded as mode 0 frame 0.
        /// </summary>
        [Test]
        public void ZeroPstWord_isNamedNotDecoded()
        {
            Dictionary<uint, uint> cells = new Dictionary<uint, uint>();
            cells[PstBase + 13 * 2] = 0;

            string line = Nd500ClassicPageTableProbe.Describe(ReaderOver(cells), PstBase, 13, 0x00000000);

            Assert.That(line, Does.Contain("PST WORD IS ZERO"));
            Assert.That(line, Does.Contain("psn=13"));
        }

        /// <summary>
        /// An unreadable PST entry prints a marker, never a zero that would read as no mapping.
        /// </summary>
        [Test]
        public void UnreadablePstEntry_printsMarkerNotZero()
        {
            Dictionary<uint, uint> cells = new Dictionary<uint, uint>();

            string line = Nd500ClassicPageTableProbe.Describe(ReaderOver(cells), PstBase, 13, 0x00000000);

            Assert.That(line, Does.Contain("UNREADABLE"));
            Assert.That(line, Does.Not.Contain("PST WORD IS ZERO"));
        }

        /// <summary>
        /// The 6+10+11 split is taken from the right bits of the logical address.
        /// </summary>
        /// <remarks>
        /// L1 = bits 26-21, L2 = bits 20-11, offset = bits 10-0. The address here sets L1 to 5, L2
        /// to 3 and the offset to 0x123, so a 7+9+11 split (the ND-5000's) would report different
        /// numbers for all three.
        /// </remarks>
        [Test]
        public void IndexSplit_isSixTenEleven()
        {
            uint la = (5u << 21) | (3u << 11) | 0x123u;
            Dictionary<uint, uint> cells = new Dictionary<uint, uint>();

            string line = Nd500ClassicPageTableProbe.Describe(ReaderOver(cells), PstBase, 1, la);

            Assert.That(line, Does.Contain("L1=5"));
            Assert.That(line, Does.Contain("L2=3"));
            Assert.That(line, Does.Contain("off=0x123"));
        }

        /// <summary>
        /// A direct-mode segment maps the offset into the frame the PST names.
        /// </summary>
        [Test]
        public void DirectMode_mapsOffsetIntoPstFrame()
        {
            Dictionary<uint, uint> cells = new Dictionary<uint, uint>();
            cells[PstBase + 2 * 2] = 0x0040;          // mode 0, frame 0x40

            string line = Nd500ClassicPageTableProbe.Describe(ReaderOver(cells), PstBase, 2, 0x0000001F);

            Assert.That(line, Does.Contain("mode=0"));
            Assert.That(line, Does.Contain("phys=0x0002001F"));
        }

        /// <summary>
        /// A direct-mode segment asked about an address beyond its single page says so.
        /// </summary>
        [Test]
        public void DirectMode_withIndexBits_reportsOutsideSegment()
        {
            Dictionary<uint, uint> cells = new Dictionary<uint, uint>();
            cells[PstBase + 2 * 2] = 0x0040;

            string line = Nd500ClassicPageTableProbe.Describe(ReaderOver(cells), PstBase, 2, 1u << 11);

            Assert.That(line, Does.Contain("outside it"));
            Assert.That(line, Does.Not.Contain("phys=0x"));
        }

        /// <summary>
        /// A single-level segment walks one table and reaches a physical address.
        /// </summary>
        [Test]
        public void SingleLevel_walksOneTable()
        {
            Dictionary<uint, uint> cells = new Dictionary<uint, uint>();
            cells[PstBase + 4 * 2] = 0x4050;          // mode 1, frame 0x50
            uint table = 0x50u << 11;
            cells[table + 3 * 2] = 0x0077;            // prot 0, pfn 0x77

            string line = Nd500ClassicPageTableProbe.Describe(
                ReaderOver(cells), PstBase, 4, (3u << 11) | 0x010u);

            Assert.That(line, Does.Contain("mode=1"));
            Assert.That(line, Does.Contain("pfn=0x0077"));
            Assert.That(line, Does.Contain("phys=0x0003B810"));
        }

        /// <summary>
        /// A two-level segment walks L1 then L2 and names both entry addresses.
        /// </summary>
        [Test]
        public void DoubleLevel_walksBothLevelsAndNamesEntryAddresses()
        {
            Dictionary<uint, uint> cells = new Dictionary<uint, uint>();
            cells[PstBase + 13 * 2] = 0x8060;         // mode 2, L1 table frame 0x60
            uint l1Table = 0x60u << 11;
            cells[l1Table + 1 * 2] = 0x0061;          // L1 entry -> L2 table frame 0x61
            uint l2Table = 0x61u << 11;
            cells[l2Table + 2 * 2] = 0x0062;          // L2 entry -> page frame 0x62

            uint la = (1u << 21) | (2u << 11) | 0x004u;
            string line = Nd500ClassicPageTableProbe.Describe(ReaderOver(cells), PstBase, 13, la);

            Assert.That(line, Does.Contain("mode=2"));
            Assert.That(line, Does.Contain($"L1@0x{(l1Table + 2):X8}"));
            Assert.That(line, Does.Contain($"L2@0x{(l2Table + 4):X8}"));
            Assert.That(line, Does.Contain("phys=0x00031004"));
        }

        /// <summary>
        /// A zero L2 entry is reported as not present, with its own address on the line.
        /// </summary>
        /// <remarks>
        /// The address is the point of the test: a never-written entry and an entry holding zero are
        /// the same read, and only a write history at that address separates them.
        /// </remarks>
        [Test]
        public void DoubleLevel_zeroL2Entry_reportsNotPresentWithItsAddress()
        {
            Dictionary<uint, uint> cells = new Dictionary<uint, uint>();
            cells[PstBase + 13 * 2] = 0x8060;
            uint l1Table = 0x60u << 11;
            cells[l1Table + 0 * 2] = 0x0061;
            uint l2Table = 0x61u << 11;
            cells[l2Table + 7 * 2] = 0x0000;          // present in memory, holding zero

            string line = Nd500ClassicPageTableProbe.Describe(
                ReaderOver(cells), PstBase, 13, (7u << 11));

            Assert.That(line, Does.Contain("NOT PRESENT"));
            Assert.That(line, Does.Contain($"L2@0x{(l2Table + 14):X8}"));
            Assert.That(line, Does.Not.Contain("phys=0x"));
        }

        /// <summary>
        /// An unreadable L2 entry is distinguished from one that holds zero.
        /// </summary>
        [Test]
        public void UnreadableL2Entry_isNotReportedAsNotPresent()
        {
            Dictionary<uint, uint> cells = new Dictionary<uint, uint>();
            cells[PstBase + 13 * 2] = 0x8060;
            uint l1Table = 0x60u << 11;
            cells[l1Table + 0 * 2] = 0x0061;
            // the L2 entry is deliberately absent from the fake memory

            string line = Nd500ClassicPageTableProbe.Describe(
                ReaderOver(cells), PstBase, 13, (7u << 11));

            Assert.That(line, Does.Contain("UNREADABLE"));
            Assert.That(line, Does.Not.Contain("NOT PRESENT"));
        }

        /// <summary>
        /// Protection bits are decoded separately and do not fold into the page frame.
        /// </summary>
        /// <remarks>
        /// Masking a classic halfword entry with a wider page-number mask folds the two top bits
        /// into the frame; the functional walker records that exact bug for the PST. Entry 0xC001 is
        /// protection 3, frame 1 - not frame 0x3001 or 0xC001.
        /// </remarks>
        [Test]
        public void ProtectionBits_doNotFoldIntoTheFrame()
        {
            Dictionary<uint, uint> cells = new Dictionary<uint, uint>();
            cells[PstBase + 4 * 2] = 0x4050;          // mode 1
            uint table = 0x50u << 11;
            cells[table + 0 * 2] = 0xC001;            // prot 3, pfn 1

            string line = Nd500ClassicPageTableProbe.Describe(ReaderOver(cells), PstBase, 4, 0);

            Assert.That(line, Does.Contain("prot=3"));
            Assert.That(line, Does.Contain("pfn=0x0001"));
            Assert.That(line, Does.Contain("phys=0x00000800"));
        }

        /// <summary>
        /// Mode 3 is walked as a double level but flagged, because it is not a documented mode.
        /// </summary>
        [Test]
        public void ModeThree_isFlaggedRatherThanSmoothedOver()
        {
            Dictionary<uint, uint> cells = new Dictionary<uint, uint>();
            cells[PstBase + 9 * 2] = 0xC060;          // mode 3

            string line = Nd500ClassicPageTableProbe.Describe(ReaderOver(cells), PstBase, 9, 0);

            Assert.That(line, Does.Contain("mode=3"));
            Assert.That(line, Does.Contain("not a documented classic mode"));
        }

        /// <summary>
        /// A missing reader is reported rather than throwing into the run being measured.
        /// </summary>
        [Test]
        public void NoReader_isReportedNotThrown()
        {
            string line = Nd500ClassicPageTableProbe.Describe(null, PstBase, 13, 0);

            Assert.That(line, Does.Contain("no reader"));
        }
    }
}
