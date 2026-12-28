//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// Variant configuration round-trips and rejection-mode tests for
    /// <see cref="Sun4mMachineConfig"/>. Mirrors the Sun4cMachineConfigTests
    /// fixture shape so the catalogue surface stays consistent across the
    /// Sun-4 sibling packages.
    /// </summary>
    [TestFixture]
    public class Sun4mMachineConfigTests
    {
        /// <summary>
        /// Each model has the frame buffer its own Sun PROM names. The SS10 and SS20 said TCX, a name
        /// their PROMs do not hold.
        /// </summary>
        [TestCase("ss10", Sun4mDisplayType.CgFourteen, "cgfourteen")]
        [TestCase("ss20", Sun4mDisplayType.CgFourteen, "cgfourteen")]
        [TestCase("ss4", Sun4mDisplayType.Tcx, "tcx")]
        public void DefaultDisplay_IsTheFrameBufferThePromNames(string configId, Sun4mDisplayType display, string name)
        {
            Sun4mMachineConfig config = Sun4mMachineConfig.ForVariant(Sun4mMachineConfig.ParseConfigId(configId));

            Assert.That(config.DefaultDisplay, Is.EqualTo(display));

            string folder = RetroCorePaths.GetDeclaredMediaPath(typeof(Sun4mMachine), MachineMediaType.Firmware);
            string prom = Path.Combine(folder, config.PromFileNames[0]);
            Assert.That(File.Exists(prom), Is.True, "PROM not found: " + prom);
            string text = Encoding.Latin1.GetString(File.ReadAllBytes(prom));
            string[] others = { "cgfourteen", "tcx" };
            for (int i = 0; i < others.Length; i++)
            {
                Assert.That(text.Contains(others[i], StringComparison.OrdinalIgnoreCase), Is.EqualTo(others[i] == name), others[i]);
            }
        }

        [TestCase("ss5", Sun4mMachineVariant.SS5)]
        [TestCase("ss4", Sun4mMachineVariant.SS4)]
        [TestCase("ss10", Sun4mMachineVariant.SS10)]
        [TestCase("ss20", Sun4mMachineVariant.SS20)]
        [TestCase("lx", Sun4mMachineVariant.LX)]
        [TestCase("4/30", Sun4mMachineVariant.LX)]
        [TestCase("classic", Sun4mMachineVariant.Classic)]
        [TestCase("scls", Sun4mMachineVariant.Classic)]
        [TestCase("openbios", Sun4mMachineVariant.OpenBios)]
        public void ParseConfigId_ResolvesEverySun4mId(string configId, Sun4mMachineVariant expected)
        {
            Assert.That(Sun4mMachineConfig.ParseConfigId(configId), Is.EqualTo(expected));
        }

        [TestCase("ss1")]
        [TestCase("ss1+")]
        [TestCase("ss2")]
        [TestCase("ipc")]
        [TestCase("ipx")]
        [TestCase("elc")]
        [TestCase("slc")]
        [TestCase("4/60")]
        [TestCase("4/65")]
        [TestCase("4/75")]
        public void ParseConfigId_Sun4cId_ThrowsWithGuidance(string sun4cId)
        {
            ArgumentException ex = Assert.Throws<ArgumentException>(
                () => Sun4mMachineConfig.ParseConfigId(sun4cId))!;
            Assert.That(ex.Message, Does.Contain("Sun-4c"));
            Assert.That(ex.Message, Does.Contain("Machines.Sun4c"));
        }

        [TestCase("")]
        [TestCase(null)]
        [TestCase("unknown")]
        [TestCase("vax")]
        public void ParseConfigId_UnknownId_Throws(string? configId)
        {
            Assert.Throws<ArgumentException>(() => Sun4mMachineConfig.ParseConfigId(configId!));
        }

        [Test]
        public void ForVariant_EveryVariant_HasANonZeroIdpromMachineType()
        {
            // Not unique: real SPARCstation 5 and LX units share machine type 0x80 and differ in
            // the serial number and model fields (BUGS.md, Sun-4m config row).
            foreach (Sun4mMachineVariant v in Enum.GetValues<Sun4mMachineVariant>())
            {
                Sun4mMachineConfig cfg = Sun4mMachineConfig.ForVariant(v);
                Assert.That(cfg.IdpromMachineType, Is.Not.EqualTo((byte)0),
                    $"{v}: IDPROM machine-type byte must be non-zero so PROM POST can identify the variant.");
            }
        }

        [Test]
        public void ForVariant_SS10AndSS20_AllowMultiCpu()
        {
            Assert.That(Sun4mMachineConfig.ForVariant(Sun4mMachineVariant.SS10).MaxCpus, Is.EqualTo(4));
            Assert.That(Sun4mMachineConfig.ForVariant(Sun4mMachineVariant.SS20).MaxCpus, Is.EqualTo(4));
        }
    }
}
