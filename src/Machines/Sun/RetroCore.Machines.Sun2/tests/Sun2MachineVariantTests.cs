//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Chips.Sun;
using RetroCore.Machines.Sun2.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun2.Tests
{
    /// <summary>
    /// Construction smoke tests for every Sun-2 variant. Each test builds a
    /// machine via <see cref="Sun2Machine"/>'s public configId ctor and
    /// asserts the wired-up bus / CPU / MMU / variant config match the
    /// variant's declared row in <see cref="Sun2MachineConfig.ForVariant"/>.
    /// </summary>
    [TestFixture]
    public class Sun2MachineVariantTests
    {
        [TestCase("50")]
        [TestCase("120")]
        public void Construction_BuildsBusAndCpuForEveryVariant(string configId)
        {
            Sun2Machine machine = Sun2TestFixtureFactory.Create(configId);

            Assert.That(machine.Bus, Is.Not.Null);
            Assert.That(machine.Cpu, Is.Not.Null);
            Assert.That(machine.Mmu, Is.InstanceOf<Sun2MMU>());
            // CpuState exposes the MMU plug-in slots — they should be wired
            // even though Translator stays null at construction (boot mode).
            Assert.That(machine.Cpu68010.State.PhysicalBus, Is.SameAs(machine.Bus));
        }

        [Test]
        public void Sun2_50_UsesVMEbus()
        {
            Sun2Machine machine = Sun2TestFixtureFactory.Create("50");
            Assert.That(machine.Config.BusType, Is.EqualTo(Sun2BusType.VMEbus));
            Assert.That(machine.Config.Variant, Is.EqualTo(Sun2MachineVariant.Sun2_50));
        }

        [Test]
        public void Sun2_120_UsesMultibus()
        {
            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            Assert.That(machine.Config.BusType, Is.EqualTo(Sun2BusType.Multibus));
            Assert.That(machine.Config.Variant, Is.EqualTo(Sun2MachineVariant.Sun2_120));
        }

        [Test]
        public void DefaultConstructor_BuildsSun2_120()
        {
            Sun2Machine machine = Sun2TestFixtureFactory.CreateDefault();
            Assert.That(machine.Config.Variant, Is.EqualTo(Sun2MachineVariant.Sun2_120));
        }

        [TestCase("")]
        [TestCase("ss1")]
        [TestCase("99")]
        public void Construction_RejectsUnknownConfigId(string configId)
        {
            Assert.Throws<ArgumentException>(() => new Sun2Machine(configId, System.Array.Empty<byte>()));
        }

        [Test]
        public void Reset_LoadsInitialPcFromResetVector()
        {
            // The MC68010 reset vector at bytes 0..7 is read from supervisor
            // data space (FC=5). In boot mode (Translator=null) the CPU
            // bypasses the MMU and reads from the flat bus, where Sun2Machine
            // installs a small "Sun2 boot-mode reset vector" overlay at
            // 0x0000_0000-0x0000_0007 holding PROM bytes 0..7.
            //
            // PROM byte 0..7 = 0x00 0x00 0x10 0x00  0x00 0xEF 0x00 0xE8
            // -> SSP = 0x0000_1000, PC = 0x00EF_00E8.
            Sun2Machine machine = Sun2TestFixtureFactory.CreateDefault();   // default = "120"
            machine.Reset();
            Assert.That(machine.Cpu68010.State.PC, Is.EqualTo(0x00EF_00E8u),
                "MC68010 reset vector must load PC from PROM bytes 4..7 via the boot-mode overlay.");
        }

        // ── Wired chip-graph smoke ──────────────────────────────────────

        [Test]
        public void Sun2_120_HasBwTwo_Scc1_Scc2_Rtc_ScsiAndNoEthernet()
        {
            Sun2Machine m = Sun2TestFixtureFactory.Create("120");
            Assert.That(m.BwTwo, Is.Not.Null);
            Assert.That(m.SccKeyboardMouse, Is.Not.Null);
            Assert.That(m.SccSerial, Is.Not.Null);
            Assert.That(m.Rtc, Is.Not.Null);
            Assert.That(m.Scsi, Is.Not.Null, "Sun-2/120 Multibus must have its Sun-2 Multibus SCSI board (sc0) wired");
            // Ethernet stays null — legacy MachineSun2Memory.cs:531 had it commented out.
            Assert.That(m.Ethernet, Is.Null);
        }

        [Test]
        public void Sun2_50_HasBwTwo_Scc1_Scc2_Rtc_NoScsi_NoEthernet()
        {
            Sun2Machine m = Sun2TestFixtureFactory.Create("50");
            Assert.That(m.BwTwo, Is.Not.Null);
            Assert.That(m.SccKeyboardMouse, Is.Not.Null);
            Assert.That(m.SccSerial, Is.Not.Null);
            Assert.That(m.Rtc, Is.Not.Null);
            // Per legacy MachineSun2Memory.cs:519, SCSI is installed only
            // for Multibus — VMEbus Sun-2/50 leaves it unwired.
            Assert.That(m.Scsi, Is.Null);
            Assert.That(m.Ethernet, Is.Null);
        }
    }
}
