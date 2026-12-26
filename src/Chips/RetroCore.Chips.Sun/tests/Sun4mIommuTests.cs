//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// Single-level IOPTE walk tests for <see cref="Sun4mIommu"/>. Builds a
    /// tiny in-memory IOPTE table and confirms DVMA-to-PA translation against
    /// the Table 4.19 formula of the TMS390S10 microSPARC Reference Guide.
    /// </summary>
    [TestFixture]
    public class Sun4mIommuTests
    {
        private Dictionary<uint, uint> _mem = null!;
        private uint Read(uint pa) => _mem.TryGetValue(pa, out uint v) ? v : 0u;

        [SetUp]
        public void SetUp() => _mem = new Dictionary<uint, uint>();

        [Test]
        public void Translate_Disabled_IsIdentity()
        {
            Sun4mIommu iommu = new Sun4mIommu();
            iommu.PhysicalReadUInt32 = Read;

            bool ok = iommu.Translate(0xFF12_3456u, isWrite: false, out uint pa);

            Assert.That(ok, Is.True);
            Assert.That(pa, Is.EqualTo(0xFF12_3456u),
                "When disabled, DVMA passes through unchanged");
        }

        [Test]
        public void Translate_ValidIopte_ResolvesToCorrectPa()
        {
            // IOPTE table at PA 0x01000000 → BaseRegister = 0x00100000 (PA >> 4).
            // Default range = 16 MB (RNGE=0), iostart = 0xFF000000.
            //
            // DVMA address: 0xFF002456
            //   page (DVMA & ~0xFFF) = 0xFF002000
            //   page & ~iostart = 0x00002000  (offset within DVMA window)
            //   (>> (12-2)) & ~3 = (0x00002000 >> 10) & ~3 = 0x8
            //   iopte_addr = (0x00100000 << 4) + 0x8 = 0x01000008
            //
            // IOPTE encoding for target frame 0x07654000:
            //   page-bits = 0x07654000 >> 4 = 0x00765400, in field 31:8 = 0x00765400
            //   iopte = 0x00765400 | VALID(0x2) = 0x00765402
            //
            // Expected PA = ((iopte & 0xFFFFFF00) << 4) | (DVMA & 0xFFF)
            //             = (0x00765400 << 4) | 0x456
            //             = 0x07654000 | 0x456 = 0x07654456
            _mem[0x01000008] = 0x00765402u;

            Sun4mIommu iommu = new Sun4mIommu();
            iommu.PhysicalReadUInt32 = Read;
            iommu.ControlRegister = 0x1u;             // enable, RNGE=0 (16 MB)
            iommu.BaseRegister = 0x00100000u;         // IOPTE table at PA 0x01000000

            bool ok = iommu.Translate(0xFF002456u, isWrite: false, out uint pa);

            Assert.That(ok, Is.True, "Walk must succeed for a valid IOPTE");
            Assert.That(pa, Is.EqualTo(0x07654456u),
                $"Expected PA 0x07654456, got 0x{pa:X8}");
        }

        [Test]
        public void Translate_InvalidIopte_FailsWithoutTouchingAfsr()
        {
            // IOPTE at the expected index = 0 (VALID bit clear).
            _mem[0x01000008] = 0;

            Sun4mIommu iommu = new Sun4mIommu();
            iommu.PhysicalReadUInt32 = Read;
            iommu.ControlRegister = 1;
            iommu.BaseRegister = 0x00100000u;

            bool ok = iommu.Translate(0xFF002000u, isWrite: false, out uint pa);

            Assert.That(ok, Is.False, "Invalid IOPTE must fail translation");
            Assert.That(pa, Is.EqualTo(0u));
            // microSPARC Reference Guide 4.0.6.5: the AFSR "is used only for PIO
            // operations". A DVMA failure goes back to the DMA master instead.
            Assert.That(iommu.AsyncFaultStatus, Is.EqualTo(0u),
                "A DVMA translation failure does not set the AFSR");
            Assert.That(iommu.AsyncFaultAddress, Is.EqualTo(0u),
                "A DVMA translation failure does not set the AFAR");
        }

        [Test]
        public void Translate_ReadOnlyIopte_RejectsWrite()
        {
            _mem[0x01000008] = 0x00765402u;            // VALID, WRITE clear

            Sun4mIommu iommu = new Sun4mIommu();
            iommu.PhysicalReadUInt32 = Read;
            iommu.ControlRegister = 1;
            iommu.BaseRegister = 0x00100000u;

            bool readOk = iommu.Translate(0xFF002000u, isWrite: false, out _);
            Assert.That(readOk, Is.True, "Read of a valid IOPTE must succeed");

            iommu.AsyncFaultStatus = 0;                 // clear previous state
            bool writeOk = iommu.Translate(0xFF002000u, isWrite: true, out _);

            Assert.That(writeOk, Is.False, "Write to a non-writable IOPTE must fail");
            Assert.That(iommu.AsyncFaultStatus, Is.EqualTo(0u), "The AFSR is for PIO only (4.0.6.5)");
        }

        [Test]
        public void ControlRegister_RangeField_PicksCorrectIostart()
        {
            Sun4mIommu iommu = new Sun4mIommu();

            iommu.WriteRegister(offset: 0, value: 0x00000001u);  // RNGE=0
            Assert.That(iommu.IoStart, Is.EqualTo(0xFF000000u), "RNGE=0 → 16 MB → 0xFF000000");

            iommu.WriteRegister(offset: 0, value: 0x0000000Du);  // RNGE=3 (128 MB)
            Assert.That(iommu.IoStart, Is.EqualTo(0xF8000000u), "RNGE=3 → 128 MB → 0xF8000000");

            iommu.WriteRegister(offset: 0, value: 0x0000001Du);  // RNGE=7 (2 GB)
            Assert.That(iommu.IoStart, Is.EqualTo(0x80000000u), "RNGE=7 → 2 GB → 0x80000000");
        }

        [Test]
        public void Registers_BaseMask_HonoursIommuBaseMask()
        {
            Sun4mIommu iommu = new Sun4mIommu();

            // Figure 4.17: IBA is bits 26:10, so the mask is 0x07FFFC00. Bits
            // outside the mask must be dropped.
            iommu.WriteRegister(offset: 4, value: 0xFFFFFFFFu);
            Assert.That(iommu.BaseRegister, Is.EqualTo(0x07FFFC00u));
        }

        [Test]
        public void Registers_ReadBack_RoundTrips()
        {
            Sun4mIommu iommu = new Sun4mIommu();
            iommu.WriteRegister(offset: 0, value: 0x0000_0005u);   // enable + RNGE=1
            iommu.WriteRegister(offset: 4, value: 0x0010_0000u);

            // Figure 4.16: IMPL hardwired to 0x4, VER to 0x1.
            Assert.That(iommu.ReadRegister(offset: 0), Is.EqualTo(0x4100_0005u));
            Assert.That(iommu.ReadRegister(offset: 4), Is.EqualTo(0x0010_0000u));
        }
    }
}
