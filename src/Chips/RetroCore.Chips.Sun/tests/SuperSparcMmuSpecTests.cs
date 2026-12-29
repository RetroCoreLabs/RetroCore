//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Cpu;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The SuperSPARC (TI TMS390Z50) MMU control register, boot mode and breakpoint registers,
    /// against "The Viking Microprocessor (TI TMS390Z50) User Documentation", Nov 1990
    /// (Sun 800-4510-02). Manual page N is PDF page N + 18.
    /// </summary>
    [TestFixture]
    public class SuperSparcMmuSpecTests
    {
        private static SuperSparcMmu NewReset(bool mbusMode = true)
        {
            SuperSparcMmu mmu = new SuperSparcMmu(new Srmmu(), mbusMode);
            mmu.Reset();
            return mmu;
        }

        // Table 4-1 (page 53): after reset BT = 1 and every other MCNTL control bit is 0;
        // Impl and Ver (bits 31:24) are 0 (page 96).
        [Test]
        public void Reset_SetsBootModeOnly()
        {
            SuperSparcMmu mmu = NewReset(mbusMode: false);
            Assert.That(mmu.Control, Is.EqualTo(1u << 13));
            Assert.That(mmu.BootMode, Is.True);
        }

        // Page 97: MB (bit 11) is read-only and shows the CCRDY_ pin, 1 = MBus mode, no MXCC.
        [Test]
        public void MbusMode_ReadsMbBit_AndStoreCannotClearIt()
        {
            SuperSparcMmu mmu = NewReset(mbusMode: true);
            Assert.That(mmu.ReadRegister(0x000) & (1u << 11), Is.EqualTo(1u << 11));
            mmu.WriteRegister(0x000, 0);
            Assert.That(mmu.ReadRegister(0x000), Is.EqualTo(1u << 11));
        }

        // Page 96-98: only PF, TC, AC, SE, BT, PE, SB, IE, DE, PSO, NF and EN are writable;
        // Impl and Ver stay 0.
        [Test]
        public void McntlStore_KeepsOnlyWritableBits()
        {
            SuperSparcMmu mmu = NewReset(mbusMode: false);
            mmu.WriteRegister(0x000, 0xFFFF_FFFFu);
            uint writable = (1u << 18) | (1u << 16) | (1u << 15) | (1u << 14) | (1u << 13) | (1u << 12)
                          | (1u << 10) | (1u << 9) | (1u << 8) | (1u << 7) | (1u << 1) | (1u << 0);
            Assert.That(mmu.ReadRegister(0x000), Is.EqualTo(writable));
        }

        // Page 54 and the table on page 94: in boot mode an instruction fetch goes to
        // PA[35:28] = 0xFF, PA[27:0] = VA[27:0].
        [Test]
        public void BootMode_InstructionFetch_GoesToPromAddress()
        {
            SuperSparcMmu mmu = NewReset();
            bool ok = mmu.Translate(0x0002_6220u, AccessKind.InstructionFetch, 0x09,
                out uint pa, out int space, out TranslationFault fault);
            Assert.That(ok, Is.True);
            Assert.That(fault, Is.EqualTo(TranslationFault.None));
            Assert.That(space, Is.EqualTo(0xF));
            Assert.That(pa, Is.EqualTo(0xF002_6220u));
        }

        // Page 55 (4.3.4): an alternate space access with ASI 8 or 9 in boot mode goes to the
        // boot address as well.
        [Test]
        public void BootMode_Asi9Load_GoesToPromAddress()
        {
            SuperSparcMmu mmu = NewReset();
            mmu.Translate(0x1234_5678u, AccessKind.Read, 0x09, out uint pa, out int space, out _);
            Assert.That(space, Is.EqualTo(0xF));
            Assert.That(pa, Is.EqualTo(0xF234_5678u));
        }

        // Page 94: a normal data access does not see BT; with EN = 0 PA = VA in space 0.
        [Test]
        public void BootMode_DataLoad_IsNotRedirected()
        {
            SuperSparcMmu mmu = NewReset();
            mmu.Translate(0x0000_1000u, AccessKind.Read, 0x0B, out uint pa, out int space, out _);
            Assert.That(space, Is.EqualTo(0));
            Assert.That(pa, Is.EqualTo(0x0000_1000u));
        }

        // Clearing BT ends boot mode: the fetch goes through the (disabled) MMU, PA = VA.
        [Test]
        public void BootModeCleared_InstructionFetch_IsIdentity()
        {
            SuperSparcMmu mmu = NewReset();
            mmu.WriteRegister(0x000, 0);
            mmu.Translate(0x0002_6220u, AccessKind.InstructionFetch, 0x09, out uint pa, out int space, out _);
            Assert.That(space, Is.EqualTo(0));
            Assert.That(pa, Is.EqualTo(0x0002_6220u));
        }

        // Page 124: values and masks are kept through reset, enable and status bits cleared.
        [Test]
        public void Breakpoints_ResetKeepsValueAndClearsStatus()
        {
            SuperSparcMmu mmu = NewReset();
            mmu.WriteBreakpointRegister(0x000, 0x0000_0008u);   // BKV high word
            mmu.WriteBreakpointRegister(0x004, 0x1234_5678u);   // BKV low word
            mmu.WriteBreakpointRegister(0x304, 0x0000_000Fu);   // BKS
            mmu.Reset();
            Assert.That(mmu.ReadBreakpointRegister(0x000), Is.EqualTo(0x8u));
            Assert.That(mmu.ReadBreakpointRegister(0x004), Is.EqualTo(0x1234_5678u));
            Assert.That(mmu.ReadBreakpointRegister(0x304), Is.EqualTo(0u));
        }

        // Page 127: a load of BKS clears it.
        [Test]
        public void BreakpointStatus_LoadClears()
        {
            SuperSparcMmu mmu = NewReset();
            mmu.WriteBreakpointRegister(0x304, 0x0000_0005u);
            Assert.That(mmu.ReadBreakpointRegister(0x304), Is.EqualTo(5u));
            Assert.That(mmu.ReadBreakpointRegister(0x304), Is.EqualTo(0u));
        }

        // Table 4-9 (page 96): the fault registers at 0x1300 and 0x1400 take stores, which the ones at
        // 0x300 and 0x400 ignore (pages 101 and 105). MFSR has bits 17:0 (page 102); a read clears it.
        [Test]
        public void FaultRegisters_TakeStoresAtTheirSecondAddress()
        {
            SuperSparcMmu mmu = NewReset();
            mmu.WriteRegister(0x1300, 0xFFFF_FFFFu);
            mmu.WriteRegister(0x1400, 0x1234_5678u);
            mmu.WriteRegister(0x300, 0);
            mmu.WriteRegister(0x400, 0);
            Assert.That(mmu.ReadRegister(0x1400), Is.EqualTo(0x1234_5678u));
            Assert.That(mmu.ReadRegister(0x400), Is.EqualTo(0x1234_5678u));
            Assert.That(mmu.ReadRegister(0x1300), Is.EqualTo(0x3_FFFFu));
            Assert.That(mmu.ReadRegister(0x1300), Is.EqualTo(0u));
            mmu.WriteRegister(0x1300, 0x8000u);
            Assert.That(mmu.ReadRegister(0x300), Is.EqualTo(0x8000u));
        }

        // Page 101: MFSR.SB stays when another error comes; a store of 0 at 0x1300 clears it. Page 110: the
        // store buffer switches itself off, and with NF set no trap comes.
        [Test]
        public void StoreBufferError_StaysInMfsr_AndSwitchesTheBufferOff()
        {
            SuperSparcMmu mmu = NewReset();
            mmu.WriteRegister(0, 0x400u);
            Assert.That(mmu.RecordStoreBufferTimeout(), Is.True);
            Assert.That(mmu.StoreBufferEnabled, Is.False);
            mmu.RecordControlSpaceError(0x44, 0x39, isStore: false);
            Assert.That(mmu.ReadRegister(0x300), Is.EqualTo(0x1_8022u), "CS, SB, AT 1, FAV");

            mmu.WriteRegister(0, 0x402u);
            Assert.That(mmu.RecordStoreBufferTimeout(), Is.False);
            mmu.WriteRegister(0x1300, 0);
            Assert.That(mmu.ReadRegister(0x300), Is.EqualTo(0u));
        }

        // Page 106: the shadow register is written in Emulation mode only, which is not built.
        [Test]
        public void ShadowFaultStatus_ReadsZero_AndIgnoresStores()
        {
            SuperSparcMmu mmu = NewReset();
            mmu.WriteRegister(0x1500, 0xFFFF_FFFFu);
            Assert.That(mmu.ReadRegister(0x1500), Is.EqualTo(0u));
            Assert.That(mmu.ReadRegister(0x300), Is.EqualTo(0u));
        }

        // Breakpoint matching is not built: switching one on must stop the run.
        [Test]
        public void BreakpointControl_EnablingThrows()
        {
            SuperSparcMmu mmu = NewReset();
            Assert.Throws<NotSupportedException>(() => mmu.WriteBreakpointRegister(0x204, 0x8u));
        }
    }
}
