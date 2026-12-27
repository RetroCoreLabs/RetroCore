//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Chips.Sun;
using RetroCore.CPU.SPARC;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4c.Tests
{
    /// <summary>
    /// Construction smoke tests for every Sun-4c variant. Each test builds a
    /// machine via <see cref="Sun4cMachine"/>'s public configId ctor and
    /// asserts the wired-up bus / CPU / MMU / chips match the variant's
    /// declared config. Boot-to-POST is a separate fixture in
    /// <c>Sun4cSS2BootTests</c> once the SPARC translator wiring lands.
    /// </summary>
    [TestFixture]
    public class Sun4cMachineVariantTests
    {
        [TestCase("ss1")]  [TestCase("ss1+")] [TestCase("ss2")]
        [TestCase("ipc")]  [TestCase("ipx")]  [TestCase("elc")] [TestCase("slc")]
        public void Construction_BuildsBusCpuAndMmuForEveryVariant(string configId)
        {
            Sun4cMachine machine = new Sun4cMachine(configId);

            Assert.That(machine.Bus, Is.Not.Null);
            Assert.That(machine.Cpu, Is.Not.Null);
            Assert.That(machine.Sparc, Is.SameAs(machine.Cpu),
                "Sparc accessor must surface the same CPU instance as the base Cpu property");
            Assert.That(machine.MmuChip, Is.InstanceOf<Sun4cMMU>(),
                "every Sun-4c variant must construct a Sun4cMMU");
        }

        [TestCase("ss5")]
        [TestCase("ss4")]
        [TestCase("ss10")]
        [TestCase("ss20")]
        [TestCase("lx")]
        [TestCase("4/30")]
        [TestCase("classic")]
        public void Construction_RejectsSun4mConfigId(string configId)
        {
            Assert.Throws<ArgumentException>(() => new Sun4cMachine(configId));
        }

        [Test]
        public void Construction_Default_IsSS2()
        {
            Sun4cMachine m = new Sun4cMachine();
            Assert.That(m.Config.Variant, Is.EqualTo(Sun4cMachineVariant.SS2));
        }

        [TestCase("ss1",  CpuLevel.MB86900)]
        [TestCase("ss1+", CpuLevel.MB86900)]
        [TestCase("ss2",  CpuLevel.CY7C601)]
        [TestCase("ipc",  CpuLevel.MB86900)]
        [TestCase("ipx",  CpuLevel.CY7C601)]
        [TestCase("elc",  CpuLevel.CY7C601)]
        [TestCase("slc",  CpuLevel.MB86900)]
        public void Construction_PicksCpuLevelByConfig(string configId, CpuLevel expected)
        {
            Sun4cMachine m = new Sun4cMachine(configId);
            Assert.That(m.Sparc.Level, Is.EqualTo(expected));
        }

        // Spec section 3 per-model table (S4 Chip Set PDF p29 for the SS1; 256 PMEGs on the SS2 / IPX).
        // Contexts of the SS2 and IPX: the counts their OpenBoot 2.9 PROMs step through and declare.
        [TestCase("ss1",  128, 8)]
        [TestCase("ss2",  256, 16)]
        [TestCase("ipx",  256, 8)]
        [TestCase("slc",  128, 8)]
        public void Construction_MmuSizedPerVariant(string configId, int pmegs, int contexts)
        {
            Sun4cMachine m = new Sun4cMachine(configId);
            Assert.That(m.MmuChip.PmegCount, Is.EqualTo(pmegs));
            Assert.That(m.MmuChip.ContextCount, Is.EqualTo(contexts));
        }

        // The SS2 and IPX PROMs both want 0x03F8FFFC back from a tag written with ones, so the IPX
        // tag has the fourth context bit although the board has 8 contexts.
        [TestCase("ss1", 0x01F8_FFFCu)]
        [TestCase("ss2", 0x03F8_FFFCu)]
        [TestCase("ipx", 0x03F8_FFFCu)]
        public void Construction_CacheTagHoldsTheBitsThePromTests(string configId, uint tagBits)
        {
            Assert.That(new Sun4cMachine(configId).CacheArrays.TagBits, Is.EqualTo(tagBits));
        }

        [Test]
        public void IdpromBlob_IsSeededIntoNvram_AtConstruction()
        {
            // The IDPROM is NVRAM 0x7D8-0x7F7 (spec section 8, S4 Chip Set PDF p19-20).
            Sun4cMachine m = new Sun4cMachine("ss2");
            // SS2 machine-type byte is 0x55 at IDPROM[1] (not verified against the SS2 PROM yet).
            Assert.That(m.Nvram.NvramData[0x7D8], Is.EqualTo((byte)0x01), "IDPROM version byte");
            Assert.That(m.Nvram.NvramData[0x7D9], Is.EqualTo((byte)0x55), "SS2 machine-type byte");
            // Sun OUI on bytes 2..4.
            Assert.That(m.Nvram.NvramData[0x7DA], Is.EqualTo((byte)0x08));
            Assert.That(m.Nvram.NvramData[0x7DB], Is.EqualTo((byte)0x00));
            Assert.That(m.Nvram.NvramData[0x7DC], Is.EqualTo((byte)0x20));
            Assert.That(m.Nvram.NvramData[1], Is.EqualTo((byte)0x00), "nothing seeded at offset 0");
        }

        [Test]
        public void Reset_ReturnsToCleanState_PreservesIdpromInNvram()
        {
            Sun4cMachine m = new Sun4cMachine("ss2");
            m.Sparc.State.PC = 0x12345678;
            m.SystemEnable.Write(Chips.Sun.Sun4cSystemEnable.ENA_NOTBOOT);
            m.AuxIO.Write(0);

            m.Reset();

            Assert.That(m.SystemEnable.NotBoot, Is.False, "System Enable must clear on Reset");
            // "All bits are set to one on reset" (Programmer's Model 4.2.1.10, S4 Chip Set PDF p22).
            Assert.That(m.AuxIO.Register, Is.EqualTo((byte)0xFF), "AUX I/O bits all set on Reset");
            Assert.That(m.Nvram.NvramData[0x7D9], Is.EqualTo((byte)0x55),
                "Reset must re-seed the SS2 IDPROM machine-type byte");
        }

        [Test]
        public void InterruptRegister_DrivesCpuPendingInterruptLevel()
        {
            Sun4cMachine m = new Sun4cMachine("ss2");
            Assert.That(m.Sparc.PendingInterruptLevel, Is.EqualTo(0));

            m.InterruptRegister.Write(Chips.Sun.Sun4cInterruptRegister.IR_ENA_INT);
            m.InterruptRegister.SetSccPending(true);

            Assert.That(m.Sparc.PendingInterruptLevel, Is.EqualTo(12),
                "SCC pending must drive CPU PendingInterruptLevel via the OnIplChanged wiring");
        }

        [Test]
        public void Construction_NoLeakedBus_PerMachine()
        {
            Sun4cMachine a = new Sun4cMachine("ss2");
            Sun4cMachine b = new Sun4cMachine("ss2");
            Assert.That(a.Bus, Is.Not.SameAs(b.Bus),
                "every Sun4cMachine instance owns its own SystemBus");
        }

        // ── MMU plug-in: boot-mode gate ─────────────────────────────────

        [Test]
        public void Construction_CpuBusEqualsMachineBus()
        {
            // Regression guard: BuildBundle must construct the bus once and
            // hand it to BOTH the SPARC CPU and the MachineBase property.
            // Earlier code path had a static BuildBus + BuildCpu pair that
            // each created its own bus instance, leaving CPU fetches
            // hitting a different memory than machine.Bus.* writes.
            Sun4cMachine m = new Sun4cMachine("ss2");
            Assert.That(m.Sparc.Bus, Is.SameAs(m.Bus),
                "CPU.Bus and MachineBase.Bus must reference the same SystemBus instance");
        }

        [Test]
        public void Construction_TranslatorIsTheMmu_InBootState()
        {
            // Boot state only redirects supervisor instruction fetches to the EPROM; every
            // other access is translated from power-up (spec section 4, conflict A; S4 Chip
            // Set PDF p11, p21). So the MMU is the CPU's translator from the start.
            Sun4cMachine m = new Sun4cMachine("ss2");
            Assert.That(m.Sparc.State.Translator, Is.SameAs(m.MmuChip),
                "the MMU translates in boot state too");
            Assert.That(m.MmuChip.BootState, Is.True, "reset clears ENA_NOTBOOT (PDF p11)");
            Assert.That(m.Sparc.State.PhysicalBus, Is.Not.Null);
        }

        [Test]
        public void SystemEnable_NotBootHigh_PlugsTranslatorIn()
        {
            Sun4cMachine m = new Sun4cMachine("ss2");
            m.SystemEnable.Write(Chips.Sun.Sun4cSystemEnable.ENA_NOTBOOT);

            Assert.That(m.Sparc.State.Translator, Is.SameAs(m.MmuChip),
                "NOTBOOT 0→1 must wire Sun4cMMU as the CPU's translator");
        }

        [Test]
        public void SystemEnable_NotBootLow_ReturnsMmuToBootState()
        {
            Sun4cMachine m = new Sun4cMachine("ss2");
            m.SystemEnable.Write(Chips.Sun.Sun4cSystemEnable.ENA_NOTBOOT);
            Assert.That(m.MmuChip.BootState, Is.False);

            // Clearing ENA_NOTBOOT puts the MMU back in boot state; it stays the translator
            // (spec section 4).
            m.SystemEnable.Write(0);
            Assert.That(m.MmuChip.BootState, Is.True, "NOTBOOT 1 -> 0 re-enters boot state");
            Assert.That(m.Sparc.State.Translator, Is.SameAs(m.MmuChip), "the MMU still translates");
        }

        [Test]
        public void BootState_RamIsTypeZeroPhysicalSpace()
        {
            // RAM is OBMEM, PTE type 0 (spec section 5, PDF p17); nothing is on the flat bus.
            Sun4cMachine m = new Sun4cMachine("ss2");
            SystemBus.SystemBus bus = (SystemBus.SystemBus)m.Bus;
            bus.WritePhysical32(0x0000_1000, (int)Sun4cMemorySpace.OBMEM, 0xDEAD_BEEF);
            Assert.That(bus.ReadPhysical32(0x0000_1000, (int)Sun4cMemorySpace.OBMEM), Is.EqualTo(0xDEAD_BEEFu));
        }

        [Test]
        public void BootState_PromWithoutImage_ReadsErased()
        {
            // No image given: the EPROM window at type 1 0xF6000000 (PDF p21) reads as an
            // erased EPROM, all ones.
            Sun4cMachine m = new Sun4cMachine("ss2");
            SystemBus.SystemBus bus = (SystemBus.SystemBus)m.Bus;
            Assert.That(bus.ReadPhysical32(0xF600_0000, (int)Sun4cMemorySpace.OBIO), Is.EqualTo(0xFFFF_FFFFu));
            Assert.That(bus.ReadPhysical32(0xF601_FFFC, (int)Sun4cMemorySpace.OBIO), Is.EqualTo(0xFFFF_FFFFu));
        }
    }
}
