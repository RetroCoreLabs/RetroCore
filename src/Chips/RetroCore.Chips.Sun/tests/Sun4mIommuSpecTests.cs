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
    /// <see cref="Sun4mIommu"/> checked against the TI TMS390S10 microSPARC Reference Guide
    /// (Revision 02, 15 December 1992), sections 4.0.2.5, 4.0.6 and 4.0.9.
    /// </summary>
    [TestFixture]
    public class Sun4mIommuSpecTests
    {
        private Dictionary<uint, uint> _mem = null!;

        [SetUp]
        public void SetUp() => _mem = new Dictionary<uint, uint>();

        [Test]
        public void DvmaAddressBelowTheRange_IsAnError()
        {
            // RANGE = 0 → 16 MB, valid DVMA 0xFF000000..0xFFFFFFFF. 0xFE002000 has
            // bit 24 clear: "All VA bits above this limit must be set to one for an
            // address to be valid" (4.0.6.1). The IOPTE it would alias to is valid.
            _mem[0x0100_0008u] = 0x0076_5406u;
            Sun4mIommu iommu = NewIommu(range: 0);

            bool ok = iommu.Translate(0xFE00_2000u, isWrite: false, out _);

            Assert.That(ok, Is.False);
        }

        [Test]
        public void Range2_TableAddressFollowsTable4_19()
        {
            // Table 4.19, RANGE = 2 (64 MB): PA[30:0] = IBAR[26:12], IOVA[25:12], b'00'.
            // IBAR = 0x00100400 has bits 11:10 set; RANGE 2 drops them, so the table
            // base is 0x01000000, not 0x01004000. IOVA 0xFC003ABC → VA[25:12] = 3.
            _mem[0x0100_0000u + (3u << 2)] = 0x0012_3402u;
            Sun4mIommu iommu = NewIommu(range: 2);
            iommu.BaseRegister = 0x0010_0400u;

            bool ok = iommu.Translate(0xFC00_3ABCu, isWrite: false, out uint pa);

            Assert.That(ok, Is.True);
            Assert.That(pa, Is.EqualTo(0x0123_4ABCu));
        }

        [Test]
        public void IopteReservedHighBits_AreNotPartOfThePhysicalAddress()
        {
            // Figure 4.7: PPN is bits 26:8 (PA[30:12]); bits 31:27 are reserved.
            _mem[0x0100_0008u] = 0xF876_5402u;
            Sun4mIommu iommu = NewIommu(range: 0);

            bool ok = iommu.Translate(0xFF00_2456u, isWrite: false, out uint pa);

            Assert.That(ok, Is.True);
            Assert.That(pa, Is.EqualTo(0x0765_4456u));
        }

        [Test]
        public void WritableIopte_AllowsWrite()
        {
            _mem[0x0100_0008u] = 0x0076_5406u;     // V | W
            Sun4mIommu iommu = NewIommu(range: 0);

            Assert.That(iommu.Translate(0xFF00_2000u, isWrite: true, out uint pa), Is.True);
            Assert.That(pa, Is.EqualTo(0x0765_4000u));
        }

        [Test]
        public void MidRegister_SbaeIsReadWrite_MidFieldIsTheConstant8()
        {
            // Figure 4.24: SBAE[4:0] in bits 20:16 read/write, MID bits 3:0 constant 0x8, the rest zero.
            Sun4mIommu iommu = new Sun4mIommu();
            Assert.That(iommu.ReadRegister(0x2000u), Is.EqualTo(0x8u));
            iommu.WriteRegister(0x2000u, 0xFFFF_FFFFu);
            Assert.That(iommu.ReadRegister(0x2000u), Is.EqualTo(0x001F_0008u));
        }

        [Test]
        public void SlotConfigurationRegisters_KeepOnlyTheImplementedBits()
        {
            // Figure 4.21: SA30 bit 16, BA16 bit 2, BA8 bit 1, BY bit 0; one register per slot.
            Sun4mIommu iommu = new Sun4mIommu();
            iommu.WriteRegister(0x1010u, 0xFFFF_FFFFu);
            iommu.WriteRegister(0x101Cu, 0x0000_0002u);
            Assert.That(iommu.ReadRegister(0x1010u), Is.EqualTo(0x0001_0007u));
            Assert.That(iommu.ReadRegister(0x1014u), Is.EqualTo(0u));
            Assert.That(iommu.ReadRegister(0x101Cu), Is.EqualTo(0x0000_0002u));
        }

        [Test]
        public void MemoryFaultRegisters_AreNotModelled_AndSayWhy()
        {
            // 4.0.6.8 / 4.0.6.9: loaded on every memory request; with no machine to say which, they throw.
            Sun4mIommu iommu = new Sun4mIommu();
            Assert.Throws<System.NotSupportedException>(() => iommu.ReadRegister(0x1020u));
            Assert.Throws<System.NotSupportedException>(() => iommu.WriteRegister(0x1024u, 0u));
        }

        [Test]
        public void MemoryFaultStatus_PutsTheLastRequestInFigure4_22Positions()
        {
            // Figure 4.22: S 24, CP 23, BM 12, C 11, Type 7:4. No parity error, so ERR, ME, PERR are 0.
            Sun4mIommu iommu = new Sun4mIommu();
            iommu.LastMemoryRequest = () => new Sun4mIommu.MemoryRequest(
                Sun4mIommu.MemoryRequestType.Read64, supervisor: true, fromCpu: true, bootMode: true,
                cacheable: true, physicalAddress: 0x8123_4568u);

            Assert.That(iommu.ReadRegister(0x1020u), Is.EqualTo((1u << 24) | (1u << 23) | (1u << 12) | (1u << 11) | (1u << 4)));
            // Figure 4.23: bit 31 reads as zero.
            Assert.That(iommu.ReadRegister(0x1024u), Is.EqualTo(0x0123_4568u));
        }

        [Test]
        public void MemoryFaultStatus_TypeCodesFollowTable4_20()
        {
            Sun4mIommu.MemoryRequestType type = Sun4mIommu.MemoryRequestType.Nop;
            Sun4mIommu iommu = new Sun4mIommu();
            iommu.LastMemoryRequest = () => new Sun4mIommu.MemoryRequest(type, false, false, false, false, 0u);

            type = Sun4mIommu.MemoryRequestType.Read256;
            Assert.That(iommu.ReadRegister(0x1020u), Is.EqualTo(0x4u << 4));
            type = Sun4mIommu.MemoryRequestType.Write8;
            Assert.That(iommu.ReadRegister(0x1020u), Is.EqualTo(0x9u << 4));
            type = Sun4mIommu.MemoryRequestType.Write64;
            Assert.That(iommu.ReadRegister(0x1020u), Is.EqualTo(0xCu << 4));
        }

        [Test]
        public void MemoryFaultWrite_IsReported_ButAnErrorBitFailsLoudly()
        {
            // Table 4.18 lists the MFSR as R/W; what writing ERR, ME or PERR does is not said.
            Sun4mIommu iommu = new Sun4mIommu();
            uint reportedOffset = 0;
            iommu.MemoryFaultWritten = (offset, value) => reportedOffset = offset;

            iommu.WriteRegister(0x1020u, 0x0180_1810u);
            Assert.That(reportedOffset, Is.EqualTo(0x1020u));

            Assert.Throws<System.NotSupportedException>(() => iommu.WriteRegister(0x1020u, 1u << 31), "ERR");
            Assert.Throws<System.NotSupportedException>(() => iommu.WriteRegister(0x1020u, 1u << 19), "ME");
            Assert.Throws<System.NotSupportedException>(() => iommu.WriteRegister(0x1020u, 1u << 13), "PERR[0]");
        }

        [Test]
        public void ReadingTheAfsr_ClearsIt()
        {
            Sun4mIommu iommu = new Sun4mIommu();
            iommu.AsyncFaultStatus = 0x8080_0000u;

            Assert.That(iommu.ReadRegister(0x1000u), Is.EqualTo(0x8080_0000u));
            // 4.0.6.5: reading this register clears it; Figure 4.19: bits 23:20 are forced to 1000.
            Assert.That(iommu.ReadRegister(0x1000u), Is.EqualTo(0x0080_0000u));
        }

        [Test]
        public void RefusedByteWrite_IsRecordedAsTheLxPromExpects()
        {
            // The LX PROM's E_CSR test (0x700043DC) makes a supervisor byte store that gets an
            // error acknowledge, then reads AFAR = 0x78400010 and AFSR = 0x93820000: ERR, BE,
            // SIZE 1 (byte), S, the forced 1000, FAV.
            Sun4mIommu iommu = new Sun4mIommu();
            int raised = 0;
            iommu.OnModuleErrorChanged += asserted => raised += asserted ? 1 : 0;

            iommu.RecordAsyncWriteFault(0x7840_0010u, timeout: false, widthBytes: 1, supervisor: true);

            Assert.That(iommu.ReadRegister(0x1004u), Is.EqualTo(0x7840_0010u));
            Assert.That(iommu.ReadRegister(0x1000u), Is.EqualTo(0x9382_0000u));
            Assert.That(raised, Is.EqualTo(1));
        }

        [Test]
        public void SecondFault_SetsMeOnly_AndTheAfarKeepsTheFirst()
        {
            // 4.0.6.5: "Multiple errors set the ME bit, but do not change any other states."
            Sun4mIommu iommu = new Sun4mIommu();
            iommu.RecordAsyncWriteFault(0x7840_0010u, timeout: false, widthBytes: 1, supervisor: true);

            iommu.RecordAsyncWriteFault(0x7000_0000u, timeout: true, widthBytes: 4, supervisor: false);

            Assert.That(iommu.ReadRegister(0x1004u), Is.EqualTo(0x7840_0010u));
            Assert.That(iommu.ReadRegister(0x1000u), Is.EqualTo(0x9382_0000u | (1u << 19)));
        }

        [Test]
        public void WordWriteTimeout_SetsToAndSizeZero()
        {
            Sun4mIommu iommu = new Sun4mIommu();

            iommu.RecordAsyncWriteFault(0xF000_0004u, timeout: true, widthBytes: 4, supervisor: false);

            Assert.That(iommu.ReadRegister(0x1000u), Is.EqualTo((1u << 31) | (1u << 29) | (0x8u << 20) | (1u << 17)));
            Assert.That(iommu.ReadRegister(0x1004u), Is.EqualTo(0x7000_0004u), "Figure 4.20: bit 31 reads as zero");
        }

        [Test]
        public void ReadingTheAfsr_DropsTheModuleError_APeekDoesNot()
        {
            Sun4mIommu iommu = new Sun4mIommu();
            bool level = false;
            iommu.OnModuleErrorChanged += asserted => level = asserted;
            iommu.RecordAsyncWriteFault(0x7840_0010u, timeout: false, widthBytes: 2, supervisor: true);
            Assert.That(level, Is.True);

            iommu.ReadRegister(0x1000u, peek: true);
            Assert.That(level, Is.True, "a debugger read changes nothing");

            iommu.ReadRegister(0x1000u);
            Assert.That(level, Is.False);
        }

        [Test]
        public void ControlRegister_ReservedBitsReadAsZero()
        {
            Sun4mIommu iommu = new Sun4mIommu();

            iommu.WriteRegister(0u, 0xFFFF_FFFFu);

            Assert.That(iommu.ReadRegister(0u), Is.EqualTo(0x4100_001Du),
                "Figure 4.16: IMPL 4, VER 1, RANGE and ME writable, the rest zero");
        }

        private Sun4mIommu NewIommu(int range)
        {
            Sun4mIommu iommu = new Sun4mIommu();
            iommu.PhysicalReadUInt32 = pa => _mem.TryGetValue(pa, out uint v) ? v : 0u;
            iommu.WriteRegister(0u, 1u | ((uint)range << 2));
            iommu.BaseRegister = 0x0010_0000u;     // table at PA 0x01000000
            return iommu;
        }
    }
}
