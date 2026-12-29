//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The SS10 / SS20 MBus-to-SBus bridge registers, against NetBSD iommureg.h / sbusreg.h and
    /// real SPARCstation 10 and 20 boot logs and prtconfs (see the MbusSbusBridge file comment).
    /// </summary>
    [TestFixture]
    public class MbusSbusBridgeTests
    {
        // IMPL in bits 31:28, VER in 27:24 (iommureg.h IOMMU_CTL_IMPL / IOMMU_CTL_VER).
        [Test]
        public void IommuControl_CarriesImplAndVersion()
        {
            MbusSbusBridge b = new MbusSbusBridge(1, 3, 8);
            Assert.That(b.ReadRegister(0x0000), Is.EqualTo(0x1300_0000u));
        }

        // iommureg.h: RANGE 4:2, DE 1, ME 0 are written; IMPL and VER are not.
        [Test]
        public void IommuControl_KeepsOnlyWritableBits()
        {
            MbusSbusBridge b = new MbusSbusBridge(1, 3, 8);
            b.WriteRegister(0x0000, 0xFFFF_FFFFu);
            Assert.That(b.ReadRegister(0x0000), Is.EqualTo(0x1300_001Fu));
        }

        // sbusreg.h: Arbiter Enable bits 3:0, 20:16 and 31.
        [Test]
        public void ArbiterEnable_KeepsDefinedBits()
        {
            MbusSbusBridge b = new MbusSbusBridge(1, 3, 8);
            b.WriteRegister(0x1008, 0xFFFF_FFFFu);
            Assert.That(b.ReadRegister(0x1008), Is.EqualTo(0x801F_000Fu));
            b.Reset();
            Assert.That(b.ReadRegister(0x1008), Is.EqualTo(0u));
        }

        // "cpu0 at mainbus0: mid 8"; the PROM compares this word with 8.
        [Test]
        public void ModuleId_ReadsTheBootProcessorId()
        {
            MbusSbusBridge b = new MbusSbusBridge(1, 3, 8);
            Assert.That(b.ReadRegister(0x2000), Is.EqualTo(8u));
        }

        // A machine whose value is not known: the read must stop the run, not answer a guess.
        [Test]
        public void UnknownIommuIdentity_Throws()
        {
            MbusSbusBridge b = new MbusSbusBridge(-1, 0, 8);
            Assert.Throws<NotSupportedException>(() => b.ReadRegister(0x0000));
        }

        // Registers that are not built throw. (0x1000, the AFSR, used to be the example here; it
        // is built since 2026-11-17, so 0x100C, which no source names, takes its place.)
        [Test]
        public void UnbuiltRegister_Throws()
        {
            MbusSbusBridge b = new MbusSbusBridge(1, 3, 8);
            Assert.Throws<NotSupportedException>(() => b.ReadRegister(0x100C));
            Assert.Throws<NotSupportedException>(() => b.WriteRegister(0x2000, 0));
        }

        // AFSR at 0x1000: after reset no error is recorded and the MID field (23:20) holds 8; a
        // write keeps the word but MID stays 8 (field layout: NetBSD sbusreg.h, SunOS 4.1.3
        // async.h; the reset value and the fixed MID are NOT confirmed by a Sun document).
        [Test]
        public void AsyncFaultStatus_ResetsToMid8_AndKeepsMidOnWrite()
        {
            MbusSbusBridge b = new MbusSbusBridge(1, 3, 8);
            Assert.That(b.ReadRegister(0x1000), Is.EqualTo(0x0080_0000u));
            b.WriteRegister(0x1000, 0x0000_0E00u);
            Assert.That(b.ReadRegister(0x1000), Is.EqualTo(0x0080_0E00u));
            b.Reset();
            Assert.That(b.ReadRegister(0x1000), Is.EqualTo(0x0080_0000u));
        }

        // A store to the AFSR with an error bit (ERR, LE, TO, BERR, ME) records no error; it used to
        // stop the run, because nothing recorded errors then.
        [Test]
        public void AsyncFaultStatus_WriteWithErrorBits_SetsNoError()
        {
            MbusSbusBridge b = new MbusSbusBridge(1, 3, 8);
            b.WriteRegister(0x1000, 0xF008_0000u);
            Assert.That(b.ReadRegister(0x1000), Is.EqualTo(0x0080_0000u));
        }

        // The PROM's self test (OBP 2.25, SS10), a store nothing answers: offset 0xFAD8 a word on the
        // EBus, 0xFCD8 a byte in an empty SBus slot, 0x7374 on and 0x8180 on a byte in a DMA2 register,
        // which gives an SBus error (NCR89C100, page 3-11). All in supervisor mode, by module 8.
        [TestCase(0xF110_0060u, 0xF, false, 4, 0x9580_000Fu)]
        [TestCase(0x0000_0E00u, 0xE, true, 1, 0xA180_020Eu)]
        [TestCase(0xF040_0004u, 0xE, false, 1, 0x9180_420Eu)]
        [TestCase(0xF480_0010u, 0xE, false, 1, 0x9181_020Eu)]
        [TestCase(0xF480_0012u, 0xE, false, 1, 0x9181_220Eu)]
        public void AFailedStore_IsRecorded_AndRequestsTheInterrupt(uint address, int space, bool timedOut, int size, uint expected)
        {
            MbusSbusBridge b = new MbusSbusBridge(0, 3, 8);
            bool active = false;
            b.InterruptChanged += on => active = on;

            b.RecordFailedStore(address, space, timedOut, size, supervisor: true);

            Assert.That(b.ReadRegister(0x1000), Is.EqualTo(expected));
            Assert.That(b.ReadRegister(0x1004), Is.EqualTo(address));
            Assert.That(active, Is.True);

            b.RecordFailedStore(0x10u, 0xE, timedOut: true, 4, supervisor: false);
            Assert.That(b.ReadRegister(0x1000), Is.EqualTo(expected | 0x0008_0000u), "ME, and the first error stays");
            Assert.That(b.ReadRegister(0x1004), Is.EqualTo(address));

            b.WriteRegister(0x1000, 0);
            Assert.That(b.ReadRegister(0x1000), Is.EqualTo(0x0080_0000u));
            Assert.That(active, Is.False);
        }

        // The IOMMU TLB in the diagnostic registers (PROM offsets 0xE058 to 0xE354).
        [Test]
        public void IommuTlb_KeepsTagsAndData_ComparesAndFlushes()
        {
            MbusSbusBridge b = new MbusSbusBridge(0, 3, 8);
            for (uint i = 0; i < 16; i++)
            {
                b.WriteRegister(0x100 + (i * 4), i << 12);
                b.WriteRegister(0x200 + (i * 4), 0xFFFF_FFFFu);
            }
            Assert.That(b.ReadRegister(0x10C), Is.EqualTo(0x3000u));
            Assert.That(b.ReadRegister(0x20C), Is.EqualTo(0xFFFF_FF86u));

            b.WriteRegister(0x140, 0x5000u);
            Assert.That(b.ReadRegister(0x150), Is.EqualTo(1u << 5), "only entry 5 is equal");

            b.WriteRegister(0x18, 0x5000u);
            Assert.That(b.ReadRegister(0x214), Is.EqualTo(0xFFFF_FF84u), "page flush: V of entry 5");
            Assert.That(b.ReadRegister(0x218), Is.EqualTo(0xFFFF_FF86u), "and of no other");
            b.WriteRegister(0x14, 0);
            Assert.That(b.ReadRegister(0x218), Is.EqualTo(0xFFFF_FF84u));
        }

        // Slot configuration (PROM offset 0xE4F0): bits 17:15 and 3:0 of each of the four.
        [Test]
        public void SlotConfiguration_KeepsItsBits_EachSlotItsOwn()
        {
            MbusSbusBridge b = new MbusSbusBridge(0, 3, 8);
            for (uint slot = 0; slot < 4; slot++)
            {
                b.WriteRegister(0x1010 + (slot * 4), 0xFFFF_FFF0u | slot);
            }
            for (uint slot = 0; slot < 4; slot++)
            {
                Assert.That(b.ReadRegister(0x1010 + (slot * 4)), Is.EqualTo(0x0003_8000u | slot));
            }
        }

        // AFAR at 0x1004 reads 0 after reset and keeps what is written.
        [Test]
        public void AsyncFaultAddress_ReadsBackAndResets()
        {
            MbusSbusBridge b = new MbusSbusBridge(1, 3, 8);
            Assert.That(b.ReadRegister(0x1004), Is.EqualTo(0u));
            b.WriteRegister(0x1004, 0x1234_5678u);
            Assert.That(b.ReadRegister(0x1004), Is.EqualTo(0x1234_5678u));
            b.Reset();
            Assert.That(b.ReadRegister(0x1004), Is.EqualTo(0u));
        }

        // iommureg.h: the TLB flush registers 0x14 (all) and 0x18 (page) are write only; a write
        // is accepted (no TLB is built), a read stops the run.
        [Test]
        public void TlbFlush_WritesAccepted_ReadsThrow()
        {
            MbusSbusBridge b = new MbusSbusBridge(1, 3, 8);
            Assert.DoesNotThrow(() => b.WriteRegister(0x14, 0));
            Assert.DoesNotThrow(() => b.WriteRegister(0x18, 0xFC00_0000u));
            Assert.Throws<NotSupportedException>(() => b.ReadRegister(0x14));
            Assert.Throws<NotSupportedException>(() => b.ReadRegister(0x18));
        }

        // ── DVMA translation (NetBSD iommureg.h / iommu.c) ──

        // RANGE 2: a 64 MB window from 0xFC000000, 16384 IOPTEs, a 64 KB table.
        private const uint ControlRange64MbOn = (2u << 2) | 1u;
        private const uint TableAddress = 0x0001_0000u;

        // A bridge with translation on and a table at PA 0x10000 in space 0, read from the given
        // words (address -> IOPTE); any other read fails the test.
        private static MbusSbusBridge NewTranslatingBridge(uint[] addresses, uint[] ioptes)
        {
            MbusSbusBridge b = new MbusSbusBridge(1, 1, 8);
            b.PhysicalRead = (uint address, int space) =>
            {
                Assert.That(space, Is.EqualTo(0), "the table is in space 0");
                for (int i = 0; i < addresses.Length; i++)
                {
                    if (addresses[i] == address)
                    {
                        return ioptes[i];
                    }
                }
                Assert.Fail($"unexpected table read at 0x{address:X8}");
                return 0;
            };
            b.WriteRegister(0x0000, ControlRange64MbOn);
            // iommu.c: io_bar = (table PA >> 4) & IBA.
            b.WriteRegister(0x0004, TableAddress >> 4);
            return b;
        }

        // DVMA 0xFC003123 is page 3 of the window: IOPTE at table + 12. PPN bits 31:8 = PA[35:12].
        [Test]
        public void TranslateDvma_WalksTheTable()
        {
            MbusSbusBridge b = NewTranslatingBridge(
                new[] { TableAddress + 12 },
                new[] { (0x0234_5000u >> 4) | 0x6u });   // PA 0x2345000, W, V
            b.TranslateDvma(0xFC00_3123u, isWrite: true, out uint pa, out int space);
            Assert.That(pa, Is.EqualTo(0x0234_5123u));
            Assert.That(space, Is.EqualTo(0));
        }

        // PPN bits 31:28 are PA[35:32]: an IOPTE can name a page outside space 0.
        [Test]
        public void TranslateDvma_GivesPaBits35To32()
        {
            MbusSbusBridge b = NewTranslatingBridge(
                new[] { TableAddress },
                new[] { 0xE0F0_0002u });                 // PA 0xE_0F000000, read only, V
            b.TranslateDvma(0xFC00_0010u, isWrite: false, out uint pa, out int space);
            Assert.That(pa, Is.EqualTo(0x0F00_0010u));
            Assert.That(space, Is.EqualTo(0xE));
        }

        // The cases no source covers are refused, each with its own reason; they do not stop the run.
        [Test]
        public void TranslateDvma_UnknownCases_AreRefused()
        {
            MbusSbusBridge b = NewTranslatingBridge(
                new[] { TableAddress, TableAddress + 4 },
                new[] { 0x0000_1000u, 0x0000_1002u });   // invalid; valid but read only
            Assert.That(b.TranslateDvma(0xFC00_0000u, false, out _, out _), Is.EqualTo(DvmaRefusal.InvalidEntry));
            Assert.That(b.TranslateDvma(0xFC00_1000u, true, out _, out _), Is.EqualTo(DvmaRefusal.ReadOnlyPage));
            Assert.That(b.TranslateDvma(0xFC00_1000u, false, out _, out _), Is.EqualTo(DvmaRefusal.None), "a read of that page");
            Assert.That(b.TranslateDvma(0xFB00_0000u, false, out _, out _), Is.EqualTo(DvmaRefusal.BelowWindow));

            b.WriteRegister(0x0004, (TableAddress + 0x4000u) >> 4);
            Assert.That(b.TranslateDvma(0xFC00_1000u, false, out _, out _), Is.EqualTo(DvmaRefusal.TableNotAligned));

            b.WriteRegister(0x0000, ControlRange64MbOn & ~1u);
            Assert.That(b.TranslateDvma(0xFC00_1000u, false, out _, out _), Is.EqualTo(DvmaRefusal.TranslationOff));
        }
    }
}
