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
    /// The SS10 / SS20 ECC memory controller registers, the empty memory slots and the SS20 SX
    /// soft reset (see the SunEccMemoryController, SunEccMemoryEmptySlots and SunSx file comments
    /// for the sources and which values are not confirmed by a Sun document).
    /// </summary>
    [TestFixture]
    public class SunEccMemoryControllerTests
    {
        // Enable register: IMPL 31:28 and VER 27:24 (NetBSD memeccreg.h); EMC = IMPL 1, SMC = IMPL
        // 2. The PROM's "EMC/SMC Control Regs Tests" (OBP 2.25, offset 0x93E0) expects bits 9:2 set
        // after power-on.
        [Test]
        public void Enable_AfterPowerOn_HoldsImplVerAndTheSlotBits()
        {
            SunEccMemoryController emc = new SunEccMemoryController(1, 0);
            SunEccMemoryController smc = new SunEccMemoryController(2, 0);
            Assert.That(emc.ReadRegister(0x0), Is.EqualTo(0x1000_03FCu));
            Assert.That(smc.ReadRegister(0x0), Is.EqualTo(0x2000_03FCu));
        }

        // The enable register keeps bits 0xBFF; IMPL and VER do not change.
        [Test]
        public void Enable_KeepsWritableBits_AndPowerOnSetsThemBack()
        {
            SunEccMemoryController c = new SunEccMemoryController(2, 0);
            c.WriteRegister(0x0, 0xFFFF_FFFFu);
            Assert.That(c.ReadRegister(0x0), Is.EqualTo(0x2000_0BFFu));
            c.PowerOn();
            Assert.That(c.ReadRegister(0x0), Is.EqualTo(0x2000_03FCu));
        }

        // The delay register: 0x20 after power-on (the same PROM test), then keeps bits 30:0.
        [Test]
        public void Delay_Is0x20AfterPowerOn_ThenKeeps31Bits()
        {
            SunEccMemoryController c = new SunEccMemoryController(1, 0);
            Assert.That(c.ReadRegister(0x4), Is.EqualTo(0x20u));
            c.WriteRegister(0x4, 0xFFFF_20A0u);
            Assert.That(c.ReadRegister(0x4), Is.EqualTo(0x7FFF_20A0u));
            Assert.That(c.Delay, Is.EqualTo(0x7FFF_20A0u));
            c.PowerOn();
            Assert.That(c.ReadRegister(0x4), Is.EqualTo(0x20u));
        }

        // The fault status register reads 0 after power-on. A store makes no error: software stores
        // 0 or the value it read (NetBSD memecc.c), both to clear it.
        [Test]
        public void FaultStatus_ReadsZero_AndAStoreSetsNothing()
        {
            SunEccMemoryController c = new SunEccMemoryController(1, 0);
            Assert.That(c.ReadRegister(0x8), Is.EqualTo(0u));
            c.WriteRegister(0x8, 0x10u);
            Assert.That(c.ReadRegister(0x8), Is.EqualTo(0u));
        }

        // The video configuration register reads 0 after power-on and keeps what is written.
        [Test]
        public void VideoConfiguration_ReadsBack()
        {
            SunEccMemoryController c = new SunEccMemoryController(2, 0);
            Assert.That(c.ReadRegister(0xC), Is.EqualTo(0u));
            c.WriteRegister(0xC, 0x0000_0123u);
            Assert.That(c.ReadRegister(0xC), Is.EqualTo(0x0000_0123u));
            c.PowerOn();
            Assert.That(c.ReadRegister(0xC), Is.EqualTo(0u));
        }

        // The register at 0x1C is not built: every access throws. (0x10, 0x14 and 0x18 were in this
        // list until they were built; SunEccMemoryErrorsTests has them.)
        [Test]
        public void UnbuiltRegister_Throws()
        {
            SunEccMemoryController c = new SunEccMemoryController(1, 0);
            uint[] offsets = { 0x1C };
            for (int i = 0; i < offsets.Length; i++)
            {
                uint off = offsets[i];
                Assert.Throws<NotSupportedException>(() => c.ReadRegister(off), $"read 0x{off:X2}");
                Assert.Throws<NotSupportedException>(() => c.WriteRegister(off, 0), $"write 0x{off:X2}");
            }
        }

        // An empty slot range: reads 0, writes are lost, no error.
        [Test]
        public void EmptySlots_ReadZero_WritesLost()
        {
            SunEccMemoryEmptySlots slots = new SunEccMemoryEmptySlots(0x0400_0000u, 0x1FFF_FFFFu, "empty");
            slots.WriteByte(0x1C00_0000u, 0x55);
            Assert.That(slots.ReadByte(0x1C00_0000u), Is.EqualTo(0));
            Assert.That(slots.IsMappedAddress(0x0400_0000u), Is.True);
            Assert.That(slots.IsMappedAddress(0x03FF_FFFFu), Is.False);
            Assert.That(slots.Size, Is.EqualTo(0x1C00_0000u));
        }

        // SX: only the soft reset register is built; after it the diagnostics register holds
        // 0x4804 (NetBSD sxreg.h SX_DIAG_INIT); every other access throws.
        [Test]
        public void Sx_SoftReset_SetsDiagnostics_OtherAccessesThrow()
        {
            SunSx sx = new SunSx();
            Assert.Throws<InvalidOperationException>(() => _ = sx.Diagnostics);
            sx.WriteRegister(0x30, 0);
            Assert.That(sx.HasBeenReset, Is.True);
            Assert.That(sx.Diagnostics, Is.EqualTo(0x4804u));
            Assert.Throws<NotSupportedException>(() => sx.ReadRegister(0x1C));
            Assert.Throws<NotSupportedException>(() => sx.WriteRegister(0x0, 0));
            sx.PowerOn();
            Assert.That(sx.HasBeenReset, Is.False);
        }
    }
}
