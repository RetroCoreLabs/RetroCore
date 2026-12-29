//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// DVMA translation by the microSPARC-II IOMMU (<see cref="MicroSparc2Mmu.TranslateIo"/>)
    /// against the microSPARC-II User's Manual (Rev 1.1, July 1994): the IOCR and IBAR (Figures
    /// 5.16 and 5.17), the IOPTE (Figures 5.7 and 5.8), the one-level IO walk (page 115, Table 31)
    /// and the error table (page 198).
    /// </summary>
    [TestFixture]
    public sealed class MicroSparc2IommuSpecTests
    {
        private const uint Base = 0x1000_0000u;
        // IOCR: ME bit 0, RANGE 4:2 (Figure 5.16).
        private const uint IocrEnable = 0x1u;
        // An IBAR whose IBA[30:14] puts the IOPTE table at PA 0x01000000 (IBA in bits 26:10).
        private const uint IbarTable = 0x0100_0000u >> 4;
        // IOPTE (Figure 5.7): PPN 26:8, W 2, V 1.
        private const uint IoPteWritable = 0x4u;
        private const uint IoPteValid = 0x2u;
        // TRCR (Figure 5.15): WP 63, TC set (the counter holds still), TLBRC 5.
        private const uint TrcrSlot5 = (63u << 7) | (1u << 6) | 5u;

        private Dictionary<uint, uint> _memory = new Dictionary<uint, uint>();

        [SetUp]
        public void SetUp()
        {
            _memory = new Dictionary<uint, uint>();
        }

        [Test]
        public void ADvmaRead_WalksTheIoptAtTheIbar_AndLoadsTheIopteIntoTheTlb()
        {
            MicroSparc2Mmu mmu = NewMmu();
            // RANGE 0: 16 MB, X = 23. VA[23:12] of 0xFFED9123 is 0xED9: the entry is at
            // PA[30:14] = IBA, PA[13:2] = 0xED9 (page 115).
            _memory[0x0100_0000u + 0xED9u * 4] = (0x0234_5000u >> 4) | IoPteWritable | IoPteValid;

            Assert.That(mmu.TranslateIo(0xFFED_9123u, isWrite: false, IocrEnable, IbarTable, out uint pa),
                Is.EqualTo(MicroSparc2Mmu.IoTranslation.Translated));
            Assert.That(pa, Is.EqualTo(0x0234_5123u), "PPN on PA[30:12], VA[11:0] below it (Figure 5.7)");

            // Loaded at the entry the counter names (page 65): Lvl 111, the PPN, W, bit 5 = 0 for an
            // IOPTE, ET reads 10 (Figure 5.8); tag VA[31:12], level 000, V (page 67); lower tag IO.
            Assert.That(mmu.ReadDiagnostic(0x014u, out uint data), Is.True);
            Assert.That(data, Is.EqualTo(0xE023_4506u));
            Assert.That(mmu.ReadDiagnostic(0x314u, out uint upper), Is.True);
            Assert.That(upper, Is.EqualTo(0xFFED_9008u));
            Assert.That(mmu.ReadDiagnostic(0x114u, out uint lower), Is.True);
            Assert.That(lower, Is.EqualTo(0x4u));

            // The next access to the page hits the TLB: the table in memory is not read again.
            _memory.Clear();
            Assert.That(mmu.TranslateIo(0xFFED_9FFCu, isWrite: true, IocrEnable, IbarTable, out pa),
                Is.EqualTo(MicroSparc2Mmu.IoTranslation.Translated));
            Assert.That(pa, Is.EqualTo(0x0234_5FFCu));
        }

        [Test]
        public void ALargerRange_WidensTheIndex_AndDropsTheIbaBitsItCovers()
        {
            MicroSparc2Mmu mmu = NewMmu();
            // RANGE 2: 64 MB, X = 25. PA[30:16] = IBA[30:16], so IBA bits 15:14 do not count;
            // PA[15:2] = VA[25:12] = 0x2ED9 for 0xFEED9000.
            uint ibar = (0x0101_C000u >> 4);
            _memory[0x0101_0000u + 0x2ED9u * 4] = (0x0040_0000u >> 4) | IoPteValid;

            Assert.That(mmu.TranslateIo(0xFEED_9010u, isWrite: false, IocrEnable | (2u << 2), ibar, out uint pa),
                Is.EqualTo(MicroSparc2Mmu.IoTranslation.Translated));
            Assert.That(pa, Is.EqualTo(0x0040_0010u));
        }

        [Test]
        public void AnAddressOutsideTheRange_IsAnErrorToTheMaster()
        {
            MicroSparc2Mmu mmu = NewMmu();
            // VA[31:X+1] must be all ones (page 115): X = 23 for RANGE 0, 25 for RANGE 2.
            Assert.That(mmu.TranslateIo(0xFEFF_F000u, false, IocrEnable, IbarTable, out _),
                Is.EqualTo(MicroSparc2Mmu.IoTranslation.OutOfRange));
            Assert.That(mmu.TranslateIo(0xFBFF_F000u, false, IocrEnable | (2u << 2), IbarTable, out _),
                Is.EqualTo(MicroSparc2Mmu.IoTranslation.OutOfRange));
        }

        [Test]
        public void AnInvalidIopte_IsAnErrorToTheMaster_AndIsNotLoaded()
        {
            MicroSparc2Mmu mmu = NewMmu();
            uint entry = 0x0100_0000u + 0xFFFu * 4;
            _memory[entry] = 0x0040_0000u >> 4;   // V clear

            Assert.That(mmu.TranslateIo(0xFFFF_F000u, false, IocrEnable, IbarTable, out _),
                Is.EqualTo(MicroSparc2Mmu.IoTranslation.Invalid));
            Assert.That(mmu.ReadDiagnostic(0x314u, out uint upper), Is.True);
            Assert.That(upper & 0x8u, Is.EqualTo(0u), "nothing was loaded");

            // The table is read again on the next access.
            _memory[entry] |= IoPteValid;
            Assert.That(mmu.TranslateIo(0xFFFF_F000u, false, IocrEnable, IbarTable, out uint pa),
                Is.EqualTo(MicroSparc2Mmu.IoTranslation.Translated));
            Assert.That(pa, Is.EqualTo(0x0040_0000u));
        }

        [Test]
        public void AWriteToAPageWithWClear_IsAnErrorToTheMaster_AndAReadIsNot()
        {
            MicroSparc2Mmu mmu = NewMmu();
            _memory[0x0100_0000u + 0xFFEu * 4] = (0x0040_0000u >> 4) | IoPteValid;

            Assert.That(mmu.TranslateIo(0xFFFF_E004u, true, IocrEnable, IbarTable, out _),
                Is.EqualTo(MicroSparc2Mmu.IoTranslation.WriteProtected));
            Assert.That(mmu.TranslateIo(0xFFFF_E004u, false, IocrEnable, IbarTable, out uint pa),
                Is.EqualTo(MicroSparc2Mmu.IoTranslation.Translated));
            Assert.That(pa, Is.EqualTo(0x0040_0004u));
        }

        [Test]
        public void ABoardDeviceDoesNotBypass_AddressZeroIsOutOfRange()
        {
            // Section 5.8 and page 96: the board's devices share SSCR4, which is non-bypass.
            MicroSparc2Mmu mmu = NewMmu();
            Assert.That(mmu.TranslateIo(0x0000_1000u, isWrite: false, IocrEnable, IbarTable, out _),
                Is.EqualTo(MicroSparc2Mmu.IoTranslation.OutOfRange));
        }

        [Test]
        public void WhatTheManualDoesNotGive_Throws()
        {
            MicroSparc2Mmu mmu = NewMmu();
            _memory[0x0100_0000u + 0xFFFu * 4] = (0x0040_0000u >> 4) | IoPteValid;

            // ME clear.
            Assert.Throws<NotSupportedException>(() => mmu.TranslateIo(0xFFFF_F000u, false, 0u, IbarTable, out _));

            // TRCR IL: which of entries 48 to 63 takes the IOPTE (page 65).
            mmu.WriteRegister(0x1000u, TrcrSlot5 | (1u << 13));
            Assert.Throws<NotSupportedException>(() => mmu.TranslateIo(0xFFFF_F000u, false, IocrEnable, IbarTable, out _));
        }

        [Test]
        public void ADvmaLookupMeetingACpuPteForItsAddress_WalksTheIoTable()
        {
            // ASSUMPTION (BUGS.md, decided 2026-11-04): a DVMA lookup passes over an entry without
            // the IO bit (pages 67, 75, 76, 94 and Figure 5.8; see MicroSparc2Mmu.FindPte).
            MicroSparc2Mmu mmu = NewMmu();
            // Entry 0: a CPU PTE for VA 0xFFFFF000, level 000 (ASI 6, Table 41; lower tag SR SW).
            Assert.That(mmu.WriteDiagnostic(0x300u, 0xFFFF_F000u | 0x8u), Is.True);
            Assert.That(mmu.WriteDiagnostic(0x100u, 0x030u), Is.True);
            // The IOPTE for DVMA page 0xFFF of the 16 MB range (page 115).
            _memory[0x0100_0000u + 0xFFFu * 4] = (0x0234_5000u >> 4) | IoPteValid;

            Assert.That(mmu.TranslateIo(0xFFFF_F010u, false, IocrEnable, IbarTable, out uint pa), Is.EqualTo(MicroSparc2Mmu.IoTranslation.Translated));
            Assert.That(pa, Is.EqualTo(0x0234_5010u), "the IOPTE from the table, not the CPU PTE in entry 0");
            Assert.That(mmu.ReadDiagnostic(0x300u, out uint upper0), Is.True);
            Assert.That(upper0, Is.EqualTo(0xFFFF_F008u), "entry 0 keeps the CPU PTE");
        }

        [Test]
        public void TheControlSpace_TranslatesWithTheIocrAndIbarAsWritten()
        {
            MicroSparc2Mmu mmu = NewMmu();
            MicroSparc2ControlSpace cs = new MicroSparc2ControlSpace(mmu, Base);
            _memory[0x0100_0000u + 0xED9u * 4] = (0x0234_5000u >> 4) | IoPteValid;

            Assert.Throws<NotSupportedException>(() => cs.TranslateDvma(0xFFED_9000u, false, out _), "ME is clear after reset");

            Write(cs, 0x0000, IocrEnable);
            Write(cs, 0x0004, IbarTable);
            Assert.That(cs.TranslateDvma(0xFFED_9040u, false, out uint pa), Is.EqualTo(MicroSparc2Mmu.IoTranslation.Translated));
            Assert.That(pa, Is.EqualTo(0x0234_5040u));
        }

        private MicroSparc2Mmu NewMmu()
        {
            MicroSparc2Mmu mmu = new MicroSparc2Mmu
            {
                PhysicalReadUInt32 = pa => _memory.TryGetValue(pa, out uint v) ? v : 0u,
                PhysicalWriteUInt32 = (_, _) => { },
                ClockRead = () => 0,
            };
            mmu.Reset();
            mmu.WriteRegister(0x1000u, TrcrSlot5);
            return mmu;
        }

        private static void Write(MicroSparc2ControlSpace cs, uint offset, uint value)
        {
            uint a = Base + offset;
            cs.WriteByte(a, (byte)(value >> 24));
            cs.WriteByte(a + 1, (byte)(value >> 16));
            cs.WriteByte(a + 2, (byte)(value >> 8));
            cs.WriteByte(a + 3, (byte)value);
        }
    }
}
