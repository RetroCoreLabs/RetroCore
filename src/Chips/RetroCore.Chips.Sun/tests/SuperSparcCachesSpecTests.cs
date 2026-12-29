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
    /// The SuperSPARC (TI TMS390Z50) on-chip cache arrays, store buffer and ACTION register
    /// against "The Viking Microprocessor (TI TMS390Z50) User Documentation", Nov 1990 (Sun
    /// 800-4510-02), sections 4.7, 4.8, 4.12 and 4.14.4.5. Manual page N is PDF page N + 18.
    /// </summary>
    [TestFixture]
    public class SuperSparcCachesSpecTests
    {
        // Tag type in address bits 31:30 (pages 72 and 78).
        private const uint Stag = 0x4000_0000u;
        private const uint Ptag = 0x8000_0000u;
        private const uint Low = 4u;

        // I-cache address of line 'line', set 'set' (Line 28:26, Set 11:6, page 72).
        private static uint IAddr(uint type, int line, int set)
        {
            return type | ((uint)line << 26) | ((uint)set << 6);
        }

        // D-cache address of line 'line', set 'set' (Line 27:26, Set 11:5, page 78).
        private static uint DAddr(uint type, int line, int set)
        {
            return type | ((uint)line << 26) | ((uint)set << 5);
        }

        // Page 73: the I-cache Ptag keeps Vbits 57:56 and Paddr 23:0; the rest reads 0.
        [Test]
        public void InstructionPtag_KeepsVbitsAndPaddrOnly()
        {
            SuperSparcCaches caches = new SuperSparcCaches();
            uint a = IAddr(Ptag, 4, 63);
            caches.WriteInstructionTag(a, 0xFFFF_FFFFu);
            caches.WriteInstructionTag(a | Low, 0xFFFF_FFFFu);
            Assert.That(caches.ReadInstructionTag(a), Is.EqualTo(0x0300_0000u));
            Assert.That(caches.ReadInstructionTag(a | Low), Is.EqualTo(0x00FF_FFFFu));
        }

        // Page 78: the D-cache Ptag keeps Valid 56, Dirty 48, Shared 40 and Paddr 23:0.
        [Test]
        public void DataPtag_KeepsValidDirtySharedAndPaddrOnly()
        {
            SuperSparcCaches caches = new SuperSparcCaches();
            uint a = DAddr(Ptag, 3, 127);
            caches.WriteDataTag(a, 0xFFFF_FFFFu);
            caches.WriteDataTag(a | Low, 0xFFFF_FFFFu);
            Assert.That(caches.ReadDataTag(a), Is.EqualTo(0x0101_0100u));
            Assert.That(caches.ReadDataTag(a | Low), Is.EqualTo(0x00FF_FFFFu));
        }

        // Page 73: I-cache Stag MRU 12:8, LCK 4:0 with bit 0 fixed 0; page 79: D-cache Stag
        // MRU 11:8, LCK 3:0 with bit 0 fixed 0. The high half is reserved and reads 0.
        [Test]
        public void Stags_KeepMruAndLock_BitZeroFixed()
        {
            SuperSparcCaches caches = new SuperSparcCaches();
            caches.WriteInstructionTag(IAddr(Stag, 0, 5) | Low, 0xFFFF_FFFFu);
            caches.WriteDataTag(DAddr(Stag, 0, 5) | Low, 0xFFFF_FFFFu);
            Assert.That(caches.ReadInstructionTag(IAddr(Stag, 0, 5) | Low), Is.EqualTo(0x1F1Eu));
            Assert.That(caches.ReadInstructionTag(IAddr(Stag, 0, 5)), Is.EqualTo(0u));
            Assert.That(caches.ReadDataTag(DAddr(Stag, 0, 5) | Low), Is.EqualTo(0xF0Eu));
        }

        // The Stag belongs to the set: written through line 0, read through line 3, and other
        // sets are separate.
        [Test]
        public void Stag_IsPerSet()
        {
            SuperSparcCaches caches = new SuperSparcCaches();
            caches.FlashClearData(0);
            caches.FlashClearData(0x8000_0000u);
            caches.WriteDataTag(DAddr(Stag, 0, 9) | Low, 0x0300u);
            Assert.That(caches.ReadDataTag(DAddr(Stag, 3, 9) | Low), Is.EqualTo(0x0300u));
            Assert.That(caches.ReadDataTag(DAddr(Stag, 0, 10) | Low), Is.EqualTo(0u));
        }

        // 4.7.6.1: type 0 clears every valid and MRU bit, type 1 every lock bit; the Paddr and
        // the data array are left alone (page 73).
        [Test]
        public void InstructionFlashClear_Type0ClearsValidAndMru_Type1ClearsLocks()
        {
            SuperSparcCaches caches = new SuperSparcCaches();
            uint p = IAddr(Ptag, 2, 17);
            uint s = IAddr(Stag, 0, 17) | Low;
            caches.WriteInstructionTag(p, 0x0300_0000u);
            caches.WriteInstructionTag(p | Low, 0x0012_3456u);
            caches.WriteInstructionTag(s, 0x1F1Eu);
            caches.WriteInstructionData(0x0800_0440u, 0xCAFE_F00Du);

            caches.FlashClearInstruction(0);
            Assert.That(caches.ReadInstructionTag(p), Is.EqualTo(0u), "Vbits");
            Assert.That(caches.ReadInstructionTag(p | Low), Is.EqualTo(0x0012_3456u), "Paddr");
            Assert.That(caches.ReadInstructionTag(s), Is.EqualTo(0x001Eu), "MRU gone, locks kept");
            Assert.That(caches.ReadInstructionData(0x0800_0440u), Is.EqualTo(0xCAFE_F00Du), "data");

            caches.FlashClearInstruction(0x8000_0000u);
            Assert.That(caches.ReadInstructionTag(s), Is.EqualTo(0u), "locks gone");
        }

        // 4.8.6.1: the same two types on the data cache; Dirty and Shared are not touched.
        [Test]
        public void DataFlashClear_Type0ClearsValidOnly()
        {
            SuperSparcCaches caches = new SuperSparcCaches();
            uint p = DAddr(Ptag, 1, 40);
            caches.WriteDataTag(p, 0x0101_0100u);
            caches.WriteDataTag(DAddr(Stag, 0, 40) | Low, 0x0F0Eu);
            caches.FlashClearData(0);
            Assert.That(caches.ReadDataTag(p), Is.EqualTo(0x0001_0100u));
            Assert.That(caches.ReadDataTag(DAddr(Stag, 0, 40) | Low), Is.EqualTo(0x000Eu));
            caches.FlashClearData(0x8000_0000u);
            Assert.That(caches.ReadDataTag(DAddr(Stag, 0, 40) | Low), Is.EqualTo(0u));
        }

        // Pages 73-74 and 79: data words are addressed by Line, Set and DblWrd, each word apart.
        [Test]
        public void DataArrays_AddressEveryWordApart()
        {
            SuperSparcCaches caches = new SuperSparcCaches();
            // I-cache: line 4, set 63, doubleword 7, low word; and line 0, set 0, doubleword 0.
            uint iLast = (4u << 26) | (63u << 6) | (7u << 3) | Low;
            caches.WriteInstructionData(iLast, 0x1111_1111u);
            caches.WriteInstructionData(0, 0x2222_2222u);
            Assert.That(caches.ReadInstructionData(iLast), Is.EqualTo(0x1111_1111u));
            Assert.That(caches.ReadInstructionData(0), Is.EqualTo(0x2222_2222u));
            // D-cache: line 3, set 127, doubleword 3, high word; and the same with line 2.
            uint dLast = (3u << 26) | (127u << 5) | (3u << 3);
            caches.WriteDataData(dLast, 0x3333_3333u);
            caches.WriteDataData(dLast & ~(1u << 26), 0x4444_4444u);
            Assert.That(caches.ReadDataData(dLast), Is.EqualTo(0x3333_3333u));
            Assert.That(caches.ReadDataData(dLast & ~(1u << 26)), Is.EqualTo(0x4444_4444u));
        }

        // Pages 68 and 74: the contents are undefined at power-on. A read before anything set
        // the field stops the run; after a flash clear the valid bits are known, the Paddr not.
        [Test]
        public void PowerOn_FieldsAreUndefinedUntilSet()
        {
            SuperSparcCaches caches = new SuperSparcCaches();
            uint p = IAddr(Ptag, 0, 0);
            Assert.Throws<NotSupportedException>(() => caches.ReadInstructionTag(p));
            Assert.Throws<NotSupportedException>(() => caches.ReadInstructionData(0));
            Assert.Throws<NotSupportedException>(() => caches.ReadDataTag(DAddr(Stag, 0, 0) | Low));
            Assert.That(caches.InstructionValidBitsKnown, Is.False);
            caches.FlashClearInstruction(0);
            Assert.That(caches.InstructionValidBitsKnown, Is.True);
            Assert.That(caches.ReadInstructionTag(p), Is.EqualTo(0u));
            Assert.Throws<NotSupportedException>(() => caches.ReadInstructionTag(p | Low));
            caches.PowerOn();
            Assert.Throws<NotSupportedException>(() => caches.ReadInstructionTag(p));
        }

        // Pages 72 and 78: T = 0 or 3, and I-cache line 5 to 7, are a data_access_exception.
        [Test]
        public void BadTypeOrLine_Throws()
        {
            SuperSparcCaches caches = new SuperSparcCaches();
            Assert.Throws<NotSupportedException>(() => caches.WriteInstructionTag(0, 0));
            Assert.Throws<NotSupportedException>(() => caches.WriteDataTag(0xC000_0000u, 0));
            Assert.Throws<NotSupportedException>(() => caches.WriteInstructionTag(IAddr(Ptag, 5, 0), 0));
            Assert.Throws<NotSupportedException>(() => caches.WriteInstructionData(5u << 26, 0));
        }

        // 4.12.9 (page 113) and Table 4-1: after reset EM = 1, both pointers 0; SE shows MCNTL.SB.
        [Test]
        public void StoreBufferControl_AfterReset()
        {
            SuperSparcStoreBuffer buffer = new SuperSparcStoreBuffer();
            Assert.That(buffer.ReadControl(false, false), Is.EqualTo(0x80u));
            Assert.That(buffer.ReadControl(true, false), Is.EqualTo(0x180u));
        }

        // 4.12.9: Dptr and Fptr are written, SE, EM and ER are read-only; a hardware reset puts
        // both pointers back to 0. Pointers that differ stop the run (see the class comment).
        [Test]
        public void StoreBufferControl_PointersWritable_ResetClearsThem()
        {
            SuperSparcStoreBuffer buffer = new SuperSparcStoreBuffer();
            buffer.WriteControl(0xFFFF_FE2Du);
            Assert.That(buffer.ReadControl(false, false), Is.EqualTo(0xADu));
            buffer.HardwareReset();
            Assert.That(buffer.ReadControl(false, false), Is.EqualTo(0x80u));
            Assert.Throws<NotSupportedException>(() => buffer.WriteControl(0x01u));
        }

        // 4.12.7 / 4.12.8: tags keep bits 42:0, data all 64 bits; a hardware reset clears V
        // only (Table 4-1); a tag stored with V = 1 stops the run.
        [Test]
        public void StoreBufferTagsAndData()
        {
            SuperSparcStoreBuffer buffer = new SuperSparcStoreBuffer();
            buffer.WriteTag(7u << 3, 0xFFFF_FEFFu);
            buffer.WriteTag((7u << 3) | Low, 0x1234_5678u);
            buffer.WriteData(2u << 3, 0xAAAA_AAAAu);
            buffer.WriteData((2u << 3) | Low, 0x5555_5555u);
            Assert.That(buffer.ReadTag(7u << 3), Is.EqualTo(0x6FFu));
            Assert.That(buffer.ReadTag((7u << 3) | Low), Is.EqualTo(0x1234_5678u));
            Assert.That(buffer.ReadData(2u << 3), Is.EqualTo(0xAAAA_AAAAu));
            Assert.That(buffer.ReadData((2u << 3) | Low), Is.EqualTo(0x5555_5555u));
            Assert.Throws<NotSupportedException>(() => buffer.WriteTag(0, 0x100u));
            Assert.Throws<NotSupportedException>(() => buffer.ReadTag(1u << 3), "never written");
        }

        // Once MCNTL.SB has been set, the model's empty buffer is not what the chip would show,
        // so the diagnostic reads stop the run until the next reset.
        [Test]
        public void StoreBuffer_ReadsStopAfterItWasEnabled()
        {
            SuperSparcStoreBuffer buffer = new SuperSparcStoreBuffer();
            buffer.OnStoreBufferEnable(true);
            buffer.OnStoreBufferEnable(false);
            Assert.Throws<NotSupportedException>(() => buffer.ReadControl(false, false));
            buffer.HardwareReset();
            Assert.That(buffer.ReadControl(false, false), Is.EqualTo(0x80u));
        }

        // 4.14.4.5 (page 129): ACTION keeps bits 12:0 and is 0 after reset.
        [Test]
        public void ActionRegister_KeepsBits12To0_ClearedByReset()
        {
            SuperSparcMmu mmu = new SuperSparcMmu(new Srmmu(), mbusMode: true);
            mmu.WriteActionRegister(0xFFFF_FFFFu);
            Assert.That(mmu.ReadActionRegister(), Is.EqualTo(0x1FFFu));
            mmu.Reset();
            Assert.That(mmu.ReadActionRegister(), Is.EqualTo(0u));
        }
    }
}
