//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Chips.Sun;
using RetroCore.CPU.MC68K;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Construction smoke tests for every Sun-3 variant. Each test builds a
    /// machine via <see cref="Sun3Machine"/>'s public configId ctor and
    /// asserts the wired-up bus / CPU / MMU / config match the variant's
    /// declared row. Boot-to-POST is a separate fixture in
    /// <c>Sun3_60BootTests</c> once the PROM image is bundled.
    /// </summary>
    [TestFixture]
    public class Sun3MachineVariantTests
    {
        [TestCase("50")]
        [TestCase("60")]
        [TestCase("75")]
        [TestCase("110")]
        [TestCase("140")]
        [TestCase("160")]
        [TestCase("260")]
        public void Construction_BuildsBusCpuAndMmuForEveryVariant(string configId)
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create(configId);

            Assert.That(machine.Bus, Is.Not.Null);
            Assert.That(machine.Cpu, Is.Not.Null);
            Assert.That(machine.M68K, Is.SameAs(machine.Cpu),
                "M68K accessor must surface the same CPU instance as the base Cpu property");
            Assert.That(machine.MmuChip, Is.InstanceOf<Sun3MMU>(),
                "every Sun-3 variant must construct a Sun3MMU");
        }

        [TestCase("3x80")]
        [TestCase("3X80")]
        [TestCase("sun3x80")]
        [TestCase("80x")]
        [TestCase("3x460")]
        [TestCase("3X460")]
        [TestCase("sun3x460")]
        [TestCase("460x")]
        public void Construction_RejectsSun3xConfigId(string configId)
        {
            Assert.Throws<ArgumentException>(() => Sun3TestFixtureFactory.Create(configId));
        }

        [Test]
        public void Construction_Default_IsSun3_60()
        {
            Sun3Machine m = Sun3TestFixtureFactory.CreateDefault();
            Assert.That(m.Config.Variant, Is.EqualTo(Sun3MachineVariant.Sun3_60));
            Assert.That(m.Config.ConfigId, Is.EqualTo("60"));
        }

        [TestCase("50", CpuLevel.M68020)]
        [TestCase("60", CpuLevel.M68020)]
        [TestCase("75", CpuLevel.M68020)]
        [TestCase("110", CpuLevel.M68020)]
        [TestCase("140", CpuLevel.M68020)]
        [TestCase("160", CpuLevel.M68020)]
        [TestCase("260", CpuLevel.M68020)]
        public void Construction_PicksMc68020ForEveryVariant(string configId, CpuLevel expected)
        {
            Sun3Machine m = Sun3TestFixtureFactory.Create(configId);
            Assert.That(m.M68K.Level, Is.EqualTo(expected),
                "every Sun-3 variant runs an MC68020 — Sun-3x (68030) is a separate package");
        }

        [TestCase("60", 24u * 1024 * 1024)]
        [TestCase("50", 8u * 1024 * 1024)]
        [TestCase("160", 16u * 1024 * 1024)]
        public void Construction_ResolvesRamSizeFromVariant(string configId, uint expected)
        {
            Sun3Machine m = Sun3TestFixtureFactory.Create(configId);
            Assert.That(m.Config.RamSizeBytes, Is.EqualTo(expected));
        }

        [Test]
        public void Construction_NoLeakedBus_PerMachine()
        {
            Sun3Machine a = Sun3TestFixtureFactory.Create("60");
            Sun3Machine b = Sun3TestFixtureFactory.Create("60");
            Assert.That(a.Bus, Is.Not.SameAs(b.Bus),
                "every Sun3Machine instance owns its own SystemBus");
        }

        [Test]
        public void Construction_CpuBusEqualsMachineBus()
        {
            // Regression guard mirrored from the Sun-4c precedent: the
            // BuildBundle pattern must construct the bus once and hand it
            // to BOTH the MC68020 CPU and the MachineBase property — having
            // two different bus instances would leave CPU fetches hitting
            // a different memory than machine.Bus.* writes.
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            Assert.That(m.M68K.State.Bus, Is.SameAs(m.Bus),
                "CPU.State.Bus and MachineBase.Bus must reference the same SystemBus instance");
        }

        // ── MMU plug-in: always-set translator (Option a) ─────────────────

        [Test]
        public void Construction_Translator_AlwaysSet_FromCold()
        {
            // Option (a) per src/docs/architecture/sun3-machine-port-briefing.md:
            // the Sun3BootTranslator is installed permanently on the CPU and
            // routes FC=3 / boot-mode FC=6 / normal accesses internally. The
            // translator identity never changes; only its dispatch behaviour
            // reacts to the live NOTBOOT bit.
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            Assert.That(m.M68K.State.Translator, Is.SameAs(m.Translator),
                "Boot translator must be installed on the CPU from construction.");
            Assert.That(m.M68K.State.PhysicalBus, Is.SameAs(m.Bus),
                "PhysicalBus stays set always so PhysicalBus.ReadPhysical* lands on the right surface.");
        }

        [Test]
        public void Reset_LoadsInitialPcFromResetVector_DefaultVariant()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.CreateDefault();   // default = "60"
            machine.Reset();

            // Once the real Sun-3/60 v3.0.1 PROM image is loaded
            // (Sun3TestFixtureFactory.PromBytes), the documented reset vectors are
            // SSP = 0x0FE60C00 at PROM+0 and PC = 0x0FEF00EE at PROM+4.
            // BuildBundle mirrors the PROM's first 8 bytes into RAM[0..7]
            // so the MC68K Reset reads the canonical pair.
            Assert.That(machine.M68K.State.SSP, Is.EqualTo(0x0FE60C00u),
                "Reset should read SSP from physical 0 -> 0x0FE60C00 (Sun-3/60 stack base)");
            Assert.That(machine.M68K.State.PC, Is.EqualTo(0x0FEF00EEu),
                "Reset should read PC from physical 4 -> PROM entry point 0x0FEF00EE");
        }

        [Test]
        public void BootMode_FlatBus_ReadsAndWritesHitRam()
        {
            // Boot mode is the default — Translator is null and MemoryAccess
            // routes through cpu.Bus.ReadMemory*/WriteMemory*. Confirm a
            // write at a RAM address is visible to a subsequent read.
            //
            // Use a PA above 0xFFFF so the access lands in bulk RAM and not
            // in the vector-table ROM overlay (C1.2) which shadows
            // PA 0..0xFFFF for reads. The "writes hit RAM" property under
            // test is unchanged; only the chosen RAM page differs.
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            m.Bus.WriteMemory32(0x0001_1000, 0xDEAD_BEEF);
            Assert.That(m.Bus.ReadMemory32(0x0001_1000), Is.EqualTo(0xDEAD_BEEFu));
        }

        [Test]
        public void BootMode_FlatBus_PromReadsReturnRealBytes()
        {
            // Now that BuildBundle loads the Sun-3/60 v3.0.1 PROM bytes,
            // boot-mode supervisor instruction fetches via the flat bus
            // see the real PROM image, not the 0xFF placeholder. Spot-check
            // the byte at PROM+0x100 matches the Sun3TestFixtureFactory.PromBytes
            // image directly so any future PROM swap is caught.
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            byte busValue = m.Bus.ReadMemory(m.Config.PromBase + 0x100);
            byte imageValue = Sun3TestFixtureFactory.PromBytes[0x100];
            Assert.That(busValue, Is.EqualTo(imageValue),
                "Flat-bus read at PROM+0x100 must match the loaded PROM image byte.");
        }

        [Test]
        public void Construction_BusEndianIsBigEndian()
        {
            // Sun-3 is MC68020 → big-endian per Motorola spec. The MC68K
            // CPU sets Endian.BigEndian on the bus at construction.
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            // Write a 32-bit word, then read back the highest byte first —
            // big-endian places the MSB at the lowest address.
            //
            // Use a PA above 0xFFFF so the access lands in the bulk RAM range
            // and not in the vector-table ROM overlay (C1.2). The overlay
            // shadows PA 0..0xFFFF with PROM bytes for reads, matching legacy
            // MachineSun3Memory._romVector behaviour. The endian-property
            // being verified here is independent of which RAM page we use --
            // 0x0001_2000 is the canonical "post-vector, free RAM" choice.
            m.Bus.WriteMemory32(0x0001_2000, 0xAABB_CCDD);
            Assert.That(m.Bus.ReadMemory(0x0001_2000), Is.EqualTo((byte)0xAA),
                "Big-endian: MSB at lowest address");
            Assert.That(m.Bus.ReadMemory(0x0001_2003), Is.EqualTo((byte)0xDD),
                "Big-endian: LSB at highest address");
        }
    }
}
