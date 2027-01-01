//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Chips.MOS.CIA.MOS6526;
using static RetroCore.Chips.MOS.Tests.CiaTestChip;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The PC pin, which goes low for one clock after each access to port B. Sources: MOS 6526 data sheet, section
    /// Handshaking; Commodore 8520 specification, section 1.5.2; the transistor-level study of the 8521, section 5c.
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class CiaPcPinTests
    {
        private static CiaTestChip Watched(DeviceType part, List<long> changes)
        {
            CiaTestChip cia = new CiaTestChip(part);
            bool high = true;
            cia.Chip.OnPcOutput += level =>
            {
                if (level != high)
                {
                    high = level;
                    changes.Add(cia.Now);
                }
            };
            cia.Run(Settle);
            return cia;
        }

        private static void Access(CiaTestChip cia, bool write)
        {
            if (write)
            {
                cia.Write(PortB, 0x55);
            }
            else
            {
                _ = cia.Read(PortB);
            }
        }

        /// <summary>
        /// A read or write of port B in clock N: low in N+1 on the 6526 and 8521, in the third clock after it on the 8520,
        /// one clock long.
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        /// <param name="delay">
        /// Clocks from the access to the low level.
        /// </param>
        /// <param name="write">
        /// A write, else a read.
        /// </param>
        [Test]
        [TestCase(DeviceType.CIA6526R1, 1, false)]
        [TestCase(DeviceType.CIA6526R1, 1, true)]
        [TestCase(DeviceType.CIA6526R2, 1, false)]
        [TestCase(DeviceType.CIA6526R2, 1, true)]
        [TestCase(DeviceType.CIA8520, 3, false)]
        [TestCase(DeviceType.CIA8520, 3, true)]
        public void PortB_GivesOnePulse(DeviceType part, int delay, bool write)
        {
            List<long> changes = new List<long>();
            CiaTestChip cia = Watched(part, changes);
            for (int i = 0; i < 5; i++)
            {
                changes.Clear();
                Access(cia, write);
                long access = cia.Now;
                cia.Run(10);
                Assert.That(changes, Is.EqualTo(new[] { access + delay, access + delay + 1 }));
            }
        }

        /// <summary>
        /// No other register does it, nor does a look at port B without an effect.
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        [Test]
        public void OtherRegisters_DoNothing([Values(DeviceType.CIA6526R1, DeviceType.CIA8520)] DeviceType part)
        {
            List<long> changes = new List<long>();
            CiaTestChip cia = Watched(part, changes);
            for (uint register = 0; register < 16; register++)
            {
                if (register != PortB)
                {
                    _ = cia.Read(register);
                    cia.Run(5);
                    cia.Write(register, 0);
                    cia.Run(5);
                }
            }
            _ = cia.Peek(PortB);
            _ = cia.Chip.PeekPortB();
            cia.Run(5);
            Assert.That(changes, Is.Empty);
        }

        /// <summary>
        /// Accesses in two clocks that follow each other give one pulse of two clocks (a logic design made from the study;
        /// the pulse comes from an edge detector).
        /// </summary>
        [Test]
        public void AccessesInTwoClocks_GiveOneLongPulse()
        {
            List<long> changes = new List<long>();
            CiaTestChip cia = Watched(DeviceType.CIA6526R1, changes);
            long access = cia.Now;
            Access(cia, false);
            cia.Run(1);
            Access(cia, true);
            cia.Run(10);
            Assert.That(changes, Is.EqualTo(new[] { access + 1, access + 3 }));
        }

        /// <summary>
        /// Two accesses with one clock between them give only the first pulse (the same source).
        /// </summary>
        [Test]
        public void AccessesWithOneClockBetween_GiveTheFirstPulseOnly()
        {
            List<long> changes = new List<long>();
            CiaTestChip cia = Watched(DeviceType.CIA6526R1, changes);
            long access = cia.Now;
            Access(cia, false);
            cia.Run(2);
            Access(cia, false);
            cia.Run(10);
            Assert.That(changes, Is.EqualTo(new[] { access + 1, access + 2 }));
        }
    }
}
