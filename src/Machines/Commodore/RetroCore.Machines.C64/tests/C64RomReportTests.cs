//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.C64;

using NUnit.Framework;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// Verifies the C64 reports missing ROMs so the host can warn when it runs on placeholders.
    /// </summary>
    [TestFixture]
    public sealed class C64RomReportTests
    {
        /// <summary>
        /// With no ROM images supplied, all three slots report missing/critical.
        /// </summary>
        [Test]
        public void NoRoms_ReportsAllThreeSlotsMissing()
        {
            C64Machine c64 = new C64Machine((byte[]?)null, null, null);

            Assert.That(c64.HasMissingRequiredRoms, Is.True, "C64 on placeholder ROMs should report missing ROMs");
            Assert.That(c64.RomReport.Count, Is.EqualTo(3), "BASIC + KERNAL + CHARGEN slots");

            int critical = 0;
            for (int i = 0; i < c64.RomReport.Count; i++)
            {
                if (c64.RomReport[i].IsCritical)
                {
                    critical++;
                }
            }

            Assert.That(critical, Is.EqualTo(3), "all three ROM slots are required and missing");
        }

        /// <summary>
        /// With all three ROM images supplied, nothing is reported missing.
        /// </summary>
        [Test]
        public void AllRoms_ReportsNothingMissing()
        {
            C64Machine c64 = new C64Machine(new byte[0x2000], new byte[0x2000], new byte[0x1000]);

            Assert.That(c64.HasMissingRequiredRoms, Is.False, "supplied ROMs should satisfy every slot");
        }
    }
}
