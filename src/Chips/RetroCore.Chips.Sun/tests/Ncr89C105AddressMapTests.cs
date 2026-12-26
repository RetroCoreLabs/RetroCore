//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Sun.Sun4mBus;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// <see cref="Ncr89C105AddressMap"/> against the NCR89C105 manual's chip-level address map.
    /// </summary>
    [TestFixture]
    public sealed class Ncr89C105AddressMapTests
    {
        [Test]
        public void Floppy_IsByteOnly_AWordIsAnErrorAcknowledge()
        {
            // The SS5 PROM reads a word at 0x71400300 and expects SFSR BE (ss5.bin 0x700062A8).
            Assert.That(Ncr89C105AddressMap.Classify(0x7140_0300u, 4), Is.EqualTo(Ncr89C105AddressMap.Response.ErrorAcknowledge));
            Assert.That(Ncr89C105AddressMap.Classify(0x7140_0004u, 1), Is.EqualTo(Ncr89C105AddressMap.Response.Acknowledge));
        }

        [Test]
        public void ReservedRanges_AreErrorAcknowledged()
        {
            Assert.That(Ncr89C105AddressMap.Classify(0x7150_0000u, 1), Is.EqualTo(Ncr89C105AddressMap.Response.ErrorAcknowledge));
            Assert.That(Ncr89C105AddressMap.Classify(0x717F_FFFCu, 4), Is.EqualTo(Ncr89C105AddressMap.Response.ErrorAcknowledge));
            Assert.That(Ncr89C105AddressMap.Classify(0x71C0_0000u, 4), Is.EqualTo(Ncr89C105AddressMap.Response.ErrorAcknowledge));
        }

        [Test]
        public void InterruptController_IsWordOnly()
        {
            Assert.That(Ncr89C105AddressMap.Classify(0x71E1_0000u, 4), Is.EqualTo(Ncr89C105AddressMap.Response.Acknowledge));
            Assert.That(Ncr89C105AddressMap.Classify(0x71E1_0000u, 1), Is.EqualTo(Ncr89C105AddressMap.Response.ErrorAcknowledge));
        }

        [Test]
        public void Prom_TakesByteHalfwordWord_ButNotABurst()
        {
            Assert.That(Ncr89C105AddressMap.Classify(0x7000_0002u, 2), Is.EqualTo(Ncr89C105AddressMap.Response.Acknowledge));
            Assert.That(Ncr89C105AddressMap.Classify(0x7000_0000u, 8), Is.EqualTo(Ncr89C105AddressMap.Response.ErrorAcknowledge));
        }

        [Test]
        public void CounterTimers_TakeAWordAndADoubleword()
        {
            Assert.That(Ncr89C105AddressMap.Classify(0x71D0_0000u, 8), Is.EqualTo(Ncr89C105AddressMap.Response.Acknowledge));
            Assert.That(Ncr89C105AddressMap.Classify(0x71D0_0000u, 2), Is.EqualTo(Ncr89C105AddressMap.Response.ErrorAcknowledge));
        }

        [Test]
        public void OutsideTheTwoMegabyteSteps_IsNotInTheMap()
        {
            Assert.That(Ncr89C105AddressMap.Classify(0x7200_0000u, 4), Is.EqualTo(Ncr89C105AddressMap.Response.NotInMap));
            Assert.That(Ncr89C105AddressMap.Classify(0x6FFF_FFFCu, 4), Is.EqualTo(Ncr89C105AddressMap.Response.NotInMap));
        }
    }
}
