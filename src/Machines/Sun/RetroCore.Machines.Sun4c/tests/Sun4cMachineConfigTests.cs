//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4c.Tests
{
    /// <summary>
    /// Variant configuration round-trips and rejection-mode tests for
    /// <see cref="Sun4cMachineConfig"/>. Exercised here independently of
    /// the future <c>Sun4cMachine</c> ctor so the table stays trustworthy
    /// as new variants land.
    /// </summary>
    [TestFixture]
    public class Sun4cMachineConfigTests
    {
        [TestCase("ss1",  Sun4cMachineVariant.SS1)]
        [TestCase("ss1+", Sun4cMachineVariant.SS1Plus)]
        [TestCase("ss2",  Sun4cMachineVariant.SS2)]
        [TestCase("ipc",  Sun4cMachineVariant.IPC)]
        [TestCase("ipx",  Sun4cMachineVariant.IPX)]
        [TestCase("elc",  Sun4cMachineVariant.ELC)]
        [TestCase("slc",  Sun4cMachineVariant.SLC)]
        public void ParseConfigId_ResolvesEverySun4cId(string configId, Sun4cMachineVariant expected)
        {
            Assert.That(Sun4cMachineConfig.ParseConfigId(configId), Is.EqualTo(expected));
        }

        [TestCase("4/60", Sun4cMachineVariant.SS1)]
        [TestCase("4/65", Sun4cMachineVariant.SS1Plus)]
        [TestCase("4/75", Sun4cMachineVariant.SS2)]
        [TestCase("4/40", Sun4cMachineVariant.IPC)]
        [TestCase("4/50", Sun4cMachineVariant.IPX)]
        [TestCase("4/25", Sun4cMachineVariant.ELC)]
        [TestCase("4/20", Sun4cMachineVariant.SLC)]
        public void ParseConfigId_AcceptsLegacyAliases(string alias, Sun4cMachineVariant expected)
        {
            Assert.That(Sun4cMachineConfig.ParseConfigId(alias), Is.EqualTo(expected));
        }

        [TestCase("SS2")]   // upper-case
        [TestCase("Ss2")]   // mixed-case
        public void ParseConfigId_IsCaseInsensitive(string configId)
        {
            Assert.That(Sun4cMachineConfig.ParseConfigId(configId), Is.EqualTo(Sun4cMachineVariant.SS2));
        }

        [TestCase("ss5")]
        [TestCase("ss4")]
        [TestCase("ss10")]
        [TestCase("ss20")]
        [TestCase("lx")]
        [TestCase("4/30")]
        [TestCase("classic")]
        [TestCase("scls")]
        public void ParseConfigId_RejectsSun4mIds(string configId)
        {
            Assert.Throws<ArgumentException>(() => Sun4cMachineConfig.ParseConfigId(configId));
        }

        [Test]
        public void ParseConfigId_RejectsNullOrEmpty()
        {
            Assert.Throws<ArgumentException>(() => Sun4cMachineConfig.ParseConfigId(""));
            Assert.Throws<ArgumentException>(() => Sun4cMachineConfig.ParseConfigId(null!));
        }

        [Test]
        public void ParseConfigId_RejectsCompletelyUnknownIds()
        {
            Assert.Throws<ArgumentException>(() => Sun4cMachineConfig.ParseConfigId("ss99"));
            Assert.Throws<ArgumentException>(() => Sun4cMachineConfig.ParseConfigId("nextstation"));
        }

        [Test]
        public void IsSun4mConfigId_OnlyTrueForSun4mNames()
        {
            string[] sun4m = { "ss5", "ss4", "ss10", "ss20", "lx", "4/30", "classic", "scls" };
            foreach (string id in sun4m)
            {
                Assert.That(Sun4cMachineConfig.IsSun4mConfigId(id), Is.True, $"'{id}' should be sun4m");
            }

            string[] sun4c = { "ss1", "ss1+", "ss2", "ipc", "ipx", "elc", "slc", "" };
            foreach (string id in sun4c)
            {
                Assert.That(Sun4cMachineConfig.IsSun4mConfigId(id), Is.False, $"'{id}' should NOT be sun4m");
            }
        }

        [TestCase(Sun4cMachineVariant.SS1, 16u * 1024 * 1024)]
        [TestCase(Sun4cMachineVariant.SS2, 32u * 1024 * 1024)]
        [TestCase(Sun4cMachineVariant.SLC, 16u * 1024 * 1024)]
        public void ForVariant_RamSizeMatchesSilicon(Sun4cMachineVariant variant, uint expected)
        {
            Sun4cMachineConfig cfg = Sun4cMachineConfig.ForVariant(variant);
            Assert.That(cfg.RamSizeBytes, Is.EqualTo(expected));
        }

        // MMU sizes from the spec's per-model table (sun4c-hardware-spec.md, section 3):
        // the SS1 Programmer's Model (S4 Chip Set 960-1043-03, PDF p29) gives 8 contexts and
        // 128 PMEGs for the first-generation boards; the SS2, IPX and ELC have 256 PMEGs
        // (not in the Sun documents we have), and the ELC has 8 contexts. No model has 64 PMEGs.
        // The IPX has 8 contexts: its OpenBoot 2.9 PROM declares mmu-nctx 8 and its context loops
        // count to 8 where the same loops of the SS2 PROM count to 16.
        [TestCase(Sun4cMachineVariant.SS1,     false, 128, 8)]
        [TestCase(Sun4cMachineVariant.SS1Plus, false, 128, 8)]
        [TestCase(Sun4cMachineVariant.SS2,     true,  256, 16)]
        [TestCase(Sun4cMachineVariant.IPC,     false, 128, 8)]
        [TestCase(Sun4cMachineVariant.IPX,     true,  256, 8)]
        [TestCase(Sun4cMachineVariant.ELC,     true,  256, 8)]
        [TestCase(Sun4cMachineVariant.SLC,     false, 128, 8)]
        public void ForVariant_MmuParametersMatchSilicon(
            Sun4cMachineVariant variant, bool isV8, int pmegs, int contexts)
        {
            Sun4cMachineConfig cfg = Sun4cMachineConfig.ForVariant(variant);
            Assert.That(cfg.IsSparcV8, Is.EqualTo(isV8), "CPU level");
            Assert.That(cfg.PmegCount, Is.EqualTo(pmegs), "PMEG count");
            Assert.That(cfg.ContextCount, Is.EqualTo(contexts), "context count");
        }

        [TestCase(Sun4cMachineVariant.SS1, true)]
        [TestCase(Sun4cMachineVariant.SS2, true)]
        [TestCase(Sun4cMachineVariant.IPX, true)]
        [TestCase(Sun4cMachineVariant.ELC, false)]   // diskless
        [TestCase(Sun4cMachineVariant.SLC, false)]   // diskless
        public void ForVariant_HasScsiReflectsDisklessModels(Sun4cMachineVariant variant, bool expected)
        {
            Sun4cMachineConfig cfg = Sun4cMachineConfig.ForVariant(variant);
            Assert.That(cfg.HasScsi, Is.EqualTo(expected));
        }

        [TestCase(Sun4cMachineVariant.SS1, (uint)(128 * 1024))]
        [TestCase(Sun4cMachineVariant.SS2, (uint)(256 * 1024))]
        [TestCase(Sun4cMachineVariant.SLC, (uint)(128 * 1024))]
        public void ForVariant_PromSizeMatchesSilicon(Sun4cMachineVariant variant, uint expected)
        {
            Sun4cMachineConfig cfg = Sun4cMachineConfig.ForVariant(variant);
            Assert.That(cfg.PromSize, Is.EqualTo(expected));
        }

        // SS1: S4 Chip Set CS p19-20. SS1+ and IPC: the PROM's own IDPROM check
        // ("1 idprom@ 53 =" in the SS1+ ROM Rev. 1.3, "1 idprom@ 52 =" in the IPC PROM).
        // SS2, IPX, ELC and SLC are NOT VERIFIED against a PROM yet.
        [TestCase(Sun4cMachineVariant.SS1,     (byte)0x51)]
        [TestCase(Sun4cMachineVariant.SS1Plus, (byte)0x53)]
        [TestCase(Sun4cMachineVariant.SS2,     (byte)0x55)]
        [TestCase(Sun4cMachineVariant.IPC,     (byte)0x52)]
        [TestCase(Sun4cMachineVariant.IPX,     (byte)0x57)]
        [TestCase(Sun4cMachineVariant.ELC,     (byte)0x56)]
        [TestCase(Sun4cMachineVariant.SLC,     (byte)0x54)]
        public void ForVariant_IdpromMachineTypeMatchesTheModel(Sun4cMachineVariant variant, byte expected)
        {
            Sun4cMachineConfig cfg = Sun4cMachineConfig.ForVariant(variant);
            Assert.That(cfg.IdpromMachineType, Is.EqualTo(expected));
        }

        [TestCase(Sun4cMachineVariant.SS1, Sun4cDisplayType.CgThree)]
        [TestCase(Sun4cMachineVariant.SS2, Sun4cDisplayType.CgThree)]
        [TestCase(Sun4cMachineVariant.IPX, Sun4cDisplayType.CgSix)]
        [TestCase(Sun4cMachineVariant.IPC, Sun4cDisplayType.BwTwo)]
        [TestCase(Sun4cMachineVariant.SLC, Sun4cDisplayType.BwTwo)]
        public void ForVariant_DefaultDisplayMatchesSilicon(Sun4cMachineVariant variant, Sun4cDisplayType expected)
        {
            Sun4cMachineConfig cfg = Sun4cMachineConfig.ForVariant(variant);
            Assert.That(cfg.DefaultDisplay, Is.EqualTo(expected));
        }

        [Test]
        public void ForVariant_AllSevenVariants_ConfigIdRoundTripsCleanly()
        {
            foreach (Sun4cMachineVariant variant in Enum.GetValues<Sun4cMachineVariant>())
            {
                Sun4cMachineConfig cfg = Sun4cMachineConfig.ForVariant(variant);
                Assert.That(cfg.ConfigId, Is.Not.Empty,
                    $"variant {variant} must declare a non-empty configId");
                Assert.That(Sun4cMachineConfig.ParseConfigId(cfg.ConfigId), Is.EqualTo(variant),
                    $"parse(forVariant({variant}).ConfigId) must round-trip");
            }
        }

        [Test]
        public void ForVariant_AllSevenVariants_MaxCpusIsOne()
        {
            foreach (Sun4cMachineVariant variant in Enum.GetValues<Sun4cMachineVariant>())
            {
                Sun4cMachineConfig cfg = Sun4cMachineConfig.ForVariant(variant);
                Assert.That(cfg.MaxCpus, Is.EqualTo(1),
                    $"sun4c silicon is single-CPU; {variant} must declare MaxCpus = 1");
            }
        }

        // The integer unit's cycle table: the SS1 and SS1+ carry the L64801 (Programmer's
        // Model), the SS2 the CY7C601 (Cypress SPARC RISC User's Guide). The others have no
        // table yet and keep one cycle per instruction.
        [TestCase("ss1",  RetroCore.CPU.SPARC.SparcTimingModel.L64801)]
        [TestCase("ss1+", RetroCore.CPU.SPARC.SparcTimingModel.L64801)]
        [TestCase("ss2",  RetroCore.CPU.SPARC.SparcTimingModel.CY7C601)]
        [TestCase("ipc",  RetroCore.CPU.SPARC.SparcTimingModel.L64801)]
        [TestCase("slc",  RetroCore.CPU.SPARC.SparcTimingModel.L64801)]
        [TestCase("elc",  RetroCore.CPU.SPARC.SparcTimingModel.OneCyclePerInstruction)]
        [TestCase("ipx",  RetroCore.CPU.SPARC.SparcTimingModel.OneCyclePerInstruction)]
        public void Machine_UsesTheCycleTableOfItsIntegerUnit(string configId, RetroCore.CPU.SPARC.SparcTimingModel expected)
        {
            Sun4cMachine m = new Sun4cMachine(configId);
            Assert.That(m.Sparc.Timing, Is.EqualTo(expected));
        }
    }
}
