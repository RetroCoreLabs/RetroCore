//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.Chips.Mostek.Tests
{
    /// <summary>
    /// The MK48T02 / MK48T08 as battery-backed memory the machine keeps between runs: a store
    /// to a RAM byte marks the image changed, and a saved image brings the RAM bytes back but not
    /// the clock, which keeps the host's time.
    /// </summary>
    [TestFixture]
    public class Mostek48TxxBatteryTests
    {
        [Test]
        public void StoreThatChangesARamByte_MarksTheImageChanged()
        {
            Mostek48T08 m = new Mostek48T08();
            Assert.That(m.NvramDirty, Is.False);
            m.Write(0x10, 0);                 // already 0: nothing changed
            Assert.That(m.NvramDirty, Is.False);
            m.Write(0x10, 0x5A);
            Assert.That(m.NvramDirty, Is.True);
            m.ClearNvramDirty();
            Assert.That(m.NvramDirty, Is.False);
        }

        [Test]
        public void SavedImage_RestoresTheRam_NotTheClock()
        {
            Mostek48T08 first = new Mostek48T08();
            first.Write(0x0000, 0x88);
            first.Write(0x1FD8, 0x01);
            byte[] image = first.GetNvramSnapshot();
            Assert.That(image.Length, Is.EqualTo(8192));
            image[0x1FFF] = 0x55;             // a year the host clock does not hold

            Mostek48T08 second = new Mostek48T08();
            byte yearBefore = second.NvramData[0x1FFF];
            second.LoadNvramSnapshot(image);
            Assert.That(second.NvramData[0x0000], Is.EqualTo(0x88));
            Assert.That(second.NvramData[0x1FD8], Is.EqualTo(0x01));
            Assert.That(second.NvramData[0x1FFF], Is.EqualTo(yearBefore));
            Assert.That(second.NvramDirty, Is.False);
        }

        [Test]
        public void SavedImageOfAnotherSize_Throws()
        {
            Mostek48T08 m = new Mostek48T08();
            Assert.Throws<ArgumentException>(() => m.LoadNvramSnapshot(new byte[2048]));
        }

        [Test]
        public void NvramId_DefaultsToThePart_AndCanBeSet()
        {
            Assert.That(new Mostek48T02().NvramId, Is.EqualTo("mk48t02"));
            Mostek48T08 m = new Mostek48T08();
            Assert.That(m.NvramId, Is.EqualTo("mk48t08"));
            m.NvramId = "ss20-mk48t08";
            Assert.That(m.NvramId, Is.EqualTo("ss20-mk48t08"));
        }
    }
}
