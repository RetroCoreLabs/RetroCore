//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Variant configuration round-trips and rejection-mode tests for
    /// <see cref="Sun3MachineConfig"/>. Exercised independently of the
    /// <see cref="Sun3Machine"/> ctor so the table stays trustworthy as
    /// new variants land.
    /// </summary>
    [TestFixture]
    public class Sun3MachineConfigTests
    {
        [TestCase("50", Sun3MachineVariant.Sun3_50)]
        [TestCase("60", Sun3MachineVariant.Sun3_60)]
        [TestCase("75", Sun3MachineVariant.Sun3_75)]
        [TestCase("110", Sun3MachineVariant.Sun3_110)]
        [TestCase("140", Sun3MachineVariant.Sun3_140)]
        [TestCase("160", Sun3MachineVariant.Sun3_160)]
        [TestCase("260", Sun3MachineVariant.Sun3_260)]
        public void ParseConfigId_ResolvesEverySun3Id(string configId, Sun3MachineVariant expected)
        {
            Assert.That(Sun3MachineConfig.ParseConfigId(configId), Is.EqualTo(expected));
        }

        [TestCase("3x80")]
        [TestCase("3X80")]
        [TestCase("sun3x80")]
        [TestCase("80x")]
        [TestCase("3x460")]
        [TestCase("3X460")]
        [TestCase("sun3x460")]
        [TestCase("460x")]
        public void ParseConfigId_RejectsSun3xIds(string configId)
        {
            Assert.Throws<ArgumentException>(() => Sun3MachineConfig.ParseConfigId(configId));
        }

        [Test]
        public void ParseConfigId_RejectsNullOrEmpty()
        {
            Assert.Throws<ArgumentException>(() => Sun3MachineConfig.ParseConfigId(""));
            Assert.Throws<ArgumentException>(() => Sun3MachineConfig.ParseConfigId(null!));
        }

        [Test]
        public void ParseConfigId_RejectsCompletelyUnknownIds()
        {
            Assert.Throws<ArgumentException>(() => Sun3MachineConfig.ParseConfigId("99"));
            Assert.Throws<ArgumentException>(() => Sun3MachineConfig.ParseConfigId("ss2"));
        }

        [Test]
        public void IsSun3xConfigId_OnlyTrueForSun3xNames()
        {
            string[] sun3x = { "3x80", "3X80", "sun3x80", "80x", "3x460", "3X460", "sun3x460", "460x" };
            for (int i = 0; i < sun3x.Length; i++)
            {
                Assert.That(Sun3MachineConfig.IsSun3xConfigId(sun3x[i]), Is.True,
                    $"'{sun3x[i]}' should be flagged as Sun-3x");
            }

            string[] sun3 = { "50", "60", "75", "110", "140", "160", "260", "" };
            for (int i = 0; i < sun3.Length; i++)
            {
                Assert.That(Sun3MachineConfig.IsSun3xConfigId(sun3[i]), Is.False,
                    $"'{sun3[i]}' should NOT be flagged as Sun-3x");
            }
        }

        [TestCase(Sun3MachineVariant.Sun3_50, 8u * 1024 * 1024)]
        [TestCase(Sun3MachineVariant.Sun3_60, 24u * 1024 * 1024)]
        [TestCase(Sun3MachineVariant.Sun3_75, 16u * 1024 * 1024)]
        [TestCase(Sun3MachineVariant.Sun3_160, 16u * 1024 * 1024)]
        [TestCase(Sun3MachineVariant.Sun3_260, 16u * 1024 * 1024)]
        public void ForVariant_RamSizeMatchesSilicon(Sun3MachineVariant variant, uint expected)
        {
            Sun3MachineConfig cfg = Sun3MachineConfig.ForVariant(variant);
            Assert.That(cfg.RamSizeBytes, Is.EqualTo(expected));
        }

        [TestCase(Sun3MachineVariant.Sun3_50, false)]
        [TestCase(Sun3MachineVariant.Sun3_60, false)]
        [TestCase(Sun3MachineVariant.Sun3_75, true)]
        [TestCase(Sun3MachineVariant.Sun3_110, true)]
        [TestCase(Sun3MachineVariant.Sun3_140, true)]
        [TestCase(Sun3MachineVariant.Sun3_160, true)]
        [TestCase(Sun3MachineVariant.Sun3_260, true)]
        public void ForVariant_HasVmeSlotsReflectsSilicon(Sun3MachineVariant variant, bool expected)
        {
            Sun3MachineConfig cfg = Sun3MachineConfig.ForVariant(variant);
            Assert.That(cfg.HasVmeSlots, Is.EqualTo(expected));
        }

        [TestCase(Sun3MachineVariant.Sun3_50, (byte)0x12)]
        [TestCase(Sun3MachineVariant.Sun3_60, (byte)0x17)]
        [TestCase(Sun3MachineVariant.Sun3_75, (byte)0x11)]
        [TestCase(Sun3MachineVariant.Sun3_110, (byte)0x14)]
        [TestCase(Sun3MachineVariant.Sun3_140, (byte)0x11)]
        [TestCase(Sun3MachineVariant.Sun3_160, (byte)0x11)]
        [TestCase(Sun3MachineVariant.Sun3_260, (byte)0x13)]
        public void ForVariant_IdpromMachineTypeMatchesSunOsHeader(Sun3MachineVariant variant, byte expected)
        {
            Sun3MachineConfig cfg = Sun3MachineConfig.ForVariant(variant);
            Assert.That(cfg.IdpromMachineType, Is.EqualTo(expected));
        }

        // Sun Field Engineer Handbook, Volume I, December 1990, the factory jumper settings: 3/50
        // page CPU-29 (J0123), the Sun 3004 board of the 3/75, 3/140 and 3/160 pages CPU-37 and
        // CPU-39 (J400), 3/260 page CPU-43 (J200). The 3/60: Sun-3 Hardware Configuration Guide,
        // November 1989, page 7, table 1-1. The 3/110: Sun-3 Customer Maintenance
        // Training, September 1988, page 1-2.
        [TestCase(Sun3MachineVariant.Sun3_50, 15_000_000u)]
        [TestCase(Sun3MachineVariant.Sun3_60, 20_000_000u)]
        [TestCase(Sun3MachineVariant.Sun3_75, 16_670_000u)]
        [TestCase(Sun3MachineVariant.Sun3_110, 16_670_000u)]
        [TestCase(Sun3MachineVariant.Sun3_140, 16_670_000u)]
        [TestCase(Sun3MachineVariant.Sun3_160, 16_670_000u)]
        [TestCase(Sun3MachineVariant.Sun3_260, 25_000_000u)]
        public void ForVariant_CpuClockMatchesSilicon(Sun3MachineVariant variant, uint expected)
        {
            Sun3MachineConfig cfg = Sun3MachineConfig.ForVariant(variant);
            Assert.That(cfg.CpuClockHz, Is.EqualTo(expected));
        }

        [Test]
        public void ForVariant_AllSevenVariants_PromBaseAndSizeAreSun3Canonical()
        {
            foreach (Sun3MachineVariant variant in Enum.GetValues<Sun3MachineVariant>())
            {
                Sun3MachineConfig cfg = Sun3MachineConfig.ForVariant(variant);
                Assert.That(cfg.PromBase, Is.EqualTo(0x0FEF0000u), $"variant {variant} PROM base");
                Assert.That(cfg.PromSize, Is.EqualTo(0x10000u), $"variant {variant} PROM size (64 KB)");
                Assert.That(cfg.MonitorStart, Is.EqualTo(0x0FE00000u));
                Assert.That(cfg.MonitorEnd, Is.EqualTo(0x0FF00000u));
            }
        }

        [Test]
        public void ForVariant_AllSevenVariants_ConfigIdRoundTripsCleanly()
        {
            foreach (Sun3MachineVariant variant in Enum.GetValues<Sun3MachineVariant>())
            {
                Sun3MachineConfig cfg = Sun3MachineConfig.ForVariant(variant);
                Assert.That(cfg.ConfigId, Is.Not.Empty,
                    $"variant {variant} must declare a non-empty configId");
                Assert.That(Sun3MachineConfig.ParseConfigId(cfg.ConfigId), Is.EqualTo(variant),
                    $"parse(forVariant({variant}).ConfigId) must round-trip");
            }
        }

        [Test]
        public void ForVariant_AllSevenVariants_DisplayNameIsSun3Prefixed()
        {
            foreach (Sun3MachineVariant variant in Enum.GetValues<Sun3MachineVariant>())
            {
                Sun3MachineConfig cfg = Sun3MachineConfig.ForVariant(variant);
                Assert.That(cfg.DisplayName, Does.StartWith("Sun-3/"),
                    $"variant {variant} DisplayName should be 'Sun-3/NNN'");
            }
        }
    }
}
