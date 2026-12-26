//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using NUnit.Framework;

namespace RetroCore.Chips.Mostek.Tests
{
    /// <summary>
    /// Smoke tests for the MK48T08 subclass. Most behaviour is inherited from
    /// <see cref="Mostek48T02"/> and covered by its own fixture — these tests
    /// pin the variant-specific details (size, clock-register window position,
    /// chip name).
    /// </summary>
    [TestFixture]
    public class Mostek48T08Tests
    {
        [Test]
        public void Construct_Reports_MK48T08_Name()
        {
            Mostek48T08 m = new Mostek48T08(startAddress: 0x71200000u);
            Assert.That(m.Name, Is.EqualTo("MK48T08"));
        }

        [Test]
        public void NvramData_Is8Kib()
        {
            Mostek48T08 m = new Mostek48T08();
            Assert.That(m.NvramData.Length, Is.EqualTo(8192));
        }

        [Test]
        public void NvramRoundTrip_InTheExtended6KibRegion()
        {
            Mostek48T08 m = new Mostek48T08();
            // Write at offset 0x1000 — well above the MK48T02 NVRAM ceiling
            // (0x7F7) to confirm the 8K region is reachable.
            m.NvramData[0x1000] = 0x42;
            Assert.That(m.Read(0x1000), Is.EqualTo((byte)0x42));
        }

        [Test]
        public void ClockRegisters_LiveAt_0x1FF8()
        {
            Mostek48T08 m = new Mostek48T08();

            // The MK48T08 clock window is at 0x1FF8..0x1FFF — at the very top of
            // the 8 KB NVRAM. Reading offset 0x1FF8 (control register) returns
            // whatever's in the register; the OS uses this to freeze the
            // clock for consistent reads.
            byte ctrl = m.Read(0x1FF8);
            Assert.That(ctrl, Is.EqualTo((byte)0),
                "Control register reads as 0 out of reset (READ + WRITE bits both clear)");

            // Year register should hold a BCD value derived from host year.
            // Just assert it's nonzero (any year past 1968 produces a nonzero BCD).
            byte year = m.Read(0x1FFF);
            Assert.That(year, Is.Not.EqualTo((byte)0));
        }

        // ── [ChipRegisterMap] decoration (Inherited=false → own attribute) ─

        [Test]
        public void ChipRegisterMap_PointsAt_ClockRegisterEnum_WithBaseOffset_0x1FF8()
        {
            // The base class's [ChipRegisterMap(BaseOffset=0x7F8)] does NOT
            // carry over because the attribute is Inherited=false. The MK48T08
            // must declare its own with the 8KB clock window position.
            object[] maps = typeof(Mostek48T08).GetCustomAttributes(typeof(ChipRegisterMapAttribute), false);
            Assert.That(maps, Has.Length.EqualTo(1));
            ChipRegisterMapAttribute m = (ChipRegisterMapAttribute)maps[0];
            Assert.That(m.RegisterEnum, Is.EqualTo(typeof(Mostek48TxxClockRegister)));
            Assert.That(m.BaseOffset, Is.EqualTo(0x1FF8));
            Assert.That(m.Stride, Is.EqualTo(1));
        }

        [Test]
        public void PeekByte_ClockRegister_DoesNotRefreshFromHostTime()
        {
            // Inherited PeekByte override from Mostek48T02 must still skip the
            // wall-clock refresh on the 8KB variant — clock window position
            // doesn't matter to the override.
            const uint NvramBase = 0x71200000u;
            Mostek48T08 m = new Mostek48T08(startAddress: NvramBase);

            m.NvramData[0x1FF9] = 0xCD; // sentinel into the seconds slot
            byte peeked = ((IMemoryDevice)m).PeekByte(NvramBase + 0x1FF9);
            Assert.That(peeked, Is.EqualTo((byte)0xCD));
        }
    }
}
