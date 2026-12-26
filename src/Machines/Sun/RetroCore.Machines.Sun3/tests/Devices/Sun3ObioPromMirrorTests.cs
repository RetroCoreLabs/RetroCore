//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Cpu;
using RetroCore.Chips.Sun;
using RetroCore.Machines.Sun3.Devices;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests.Devices
{
    /// <summary>
    /// Behavioural coverage for the OBIO PROM mirror chip wrapper.
    /// Verifies the mirror returns PROM bytes indexed by the MMU's last-translated VA
    /// (TME / legacy <c>MachineSun3Memory.ReadObioRegister</c> lines 2630-2641),
    /// not the PA passed by the bus. The VA-based indexing is load-bearing for the
    /// PROM's mmu_init_segments table walk at LED 0x0D.
    /// </summary>
    [TestFixture]
    public class Sun3ObioPromMirrorTests
    {
        private static byte[] MakePromBytes(int size)
        {
            byte[] bytes = new byte[size];
            for (int i = 0; i < size; i++) bytes[i] = (byte)(i & 0xFF);
            return bytes;
        }

        /// <summary>
        /// Drive a translation through <paramref name="mmu"/> to set
        /// <see cref="Sun3MMU.LastTranslatedVA"/>. The walk only needs the
        /// side-effect of recording the VA -- a fault outcome is fine because
        /// the PROM mirror only consults LastTranslatedVA.
        /// </summary>
        private static void TouchVa(Sun3MMU mmu, uint va)
        {
            mmu.Translate(va, AccessKind.Read, 6, out _, out _, out _);
        }

        [Test]
        public void IsMappedAddress_CoversTheFullMirrorWindow()
        {
            byte[] prom = MakePromBytes(0x10000);
            Sun3MMU mmu = new Sun3MMU();
            Sun3ObioPromMirror mirror = new Sun3ObioPromMirror(prom, 0x10000, mmu);

            Assert.That(mirror.IsMappedAddress(Sun3ObioPromMirror.MirrorBase), Is.True);
            Assert.That(mirror.IsMappedAddress(Sun3ObioPromMirror.MirrorBase + 0xFFFF), Is.True);
            Assert.That(mirror.IsMappedAddress(Sun3ObioPromMirror.MirrorBase - 1), Is.False);
            Assert.That(mirror.IsMappedAddress(Sun3ObioPromMirror.MirrorBase + 0x10000), Is.False);
        }

        [Test]
        public void ReadByte_UsesMmuLastTranslatedVaToIndexProm()
        {
            byte[] prom = MakePromBytes(0x10000);
            Sun3MMU mmu = new Sun3MMU();
            Sun3ObioPromMirror mirror = new Sun3ObioPromMirror(prom, 0x10000, mmu);

            // VA-indexed: byte returned must match prom[VA & promMask] regardless
            // of the PA the bus dispatched on. This is the exact behaviour the
            // Sun-3 PROM relies on for mmu_init_segments at VA 0x0FEFD350.
            TouchVa(mmu, 0x0FEFD350u);
            Assert.That(mirror.ReadByte(Sun3ObioPromMirror.MirrorBase + 0x1350),
                Is.EqualTo(prom[0xD350]),
                "VA 0x0FEFD350 must read PROM byte 0xD350 (table data), not 0x1350.");

            TouchVa(mmu, 0x0FEF0000u);
            Assert.That(mirror.ReadByte(Sun3ObioPromMirror.MirrorBase + 0x0000),
                Is.EqualTo(prom[0x0000]));

            TouchVa(mmu, 0x0FEFABCDu);
            Assert.That(mirror.ReadByte(Sun3ObioPromMirror.MirrorBase + 0xABCD),
                Is.EqualTo(prom[0xABCD]));
        }

        [Test]
        public void WriteByte_SilentlyDropsWrites()
        {
            byte[] prom = MakePromBytes(0x10000);
            Sun3MMU mmu = new Sun3MMU();
            Sun3ObioPromMirror mirror = new Sun3ObioPromMirror(prom, 0x10000, mmu);

            byte before = prom[0x100];
            TouchVa(mmu, 0x0FEF0100u);
            mirror.WriteByte(Sun3ObioPromMirror.MirrorBase + 0x100, (byte)~before);

            // Write must not modify the PROM image.
            Assert.That(prom[0x100], Is.EqualTo(before),
                "Writes to the read-only OBIO PROM mirror must not touch the PROM image.");
            // Read still returns the original byte (via VA index).
            Assert.That(mirror.ReadByte(Sun3ObioPromMirror.MirrorBase + 0x100), Is.EqualTo(before));
        }
    }
}
