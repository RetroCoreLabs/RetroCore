//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Sun3.Mmu;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Sun-3/60 wiring regression: verify the five FC=3 control-space chip
    /// wrappers are constructed and reachable through the always-installed
    /// <see cref="Sun3BootTranslator"/>, and that NOTBOOT transitions change
    /// the translator's dispatch behaviour (not the translator identity).
    /// </summary>
    /// <remarks>
    /// <para>Per the architectural Option (a) fix documented in
    /// <c>src/docs/architecture/sun3-machine-port-briefing.md</c>: the translator
    /// is set once at construction and never toggled. The chips live in a
    /// dedicated <see cref="Sun3Machine.SpaceControl"/> bucket so the
    /// upper-4-bit decode never overlaps with RAM in OBMEM.</para>
    /// </remarks>
    [TestFixture]
    public class Sun3MachineWiringTests
    {
        [Test]
        public void Construct_ExposesAllFiveControlChips()
        {
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            Assert.That(m.Idprom, Is.Not.Null);
            Assert.That(m.PagemapRegister, Is.Not.Null);
            Assert.That(m.SegmapRegister, Is.Not.Null);
            Assert.That(m.ContextRegister, Is.Not.Null);
            Assert.That(m.EnableRegister, Is.Not.Null);
            Assert.That(m.MmuChip, Is.Not.Null);
            Assert.That(m.Translator, Is.Not.Null);
        }

        [Test]
        public void Translator_AlwaysSet_FromConstruction()
        {
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            Assert.That(m.M68K.State.Translator, Is.SameAs(m.Translator),
                "Translator must be set on the CPU from construction (Option a -- never toggled).");
            Assert.That(m.M68K.State.PhysicalBus, Is.SameAs(m.Bus),
                "PhysicalBus must point at the machine bus so PhysicalBus.ReadPhysical* lands on the right surface.");
        }

        [Test]
        public void BootMode_NotBootClear_OnFreshConstruction()
        {
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            Assert.That(m.EnableRegister.NotBoot, Is.False,
                "Cold construction must leave NOTBOOT clear so boot-mode FC=6 redirect is active.");
        }

        [Test]
        public void EnableRegister_SetNotBoot_DoesNotChangeTranslatorIdentity()
        {
            // Option (a): NOTBOOT transitions change the translator's dispatch
            // behaviour (FC=6 redirect on/off), not the cpu.State.Translator
            // identity. Confirm the field stays pointing at the same boot
            // translator across the transition.
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            Sun3BootTranslator initial = (Sun3BootTranslator)m.M68K.State.Translator!;
            m.EnableRegister.WriteByte(0x4000_0000, Sun3EnableRegister.ENA_NOTBOOT);
            Assert.That(m.M68K.State.Translator, Is.SameAs(initial),
                "Translator identity must NOT change when NOTBOOT flips -- the dispatch behaviour does.");
            Assert.That(m.EnableRegister.NotBoot, Is.True);
        }

        [Test]
        public void Reset_RestoresBootMode_NotBootCleared_TranslatorStillSet()
        {
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            m.EnableRegister.WriteByte(0x4000_0000, Sun3EnableRegister.ENA_NOTBOOT);
            Assert.That(m.EnableRegister.NotBoot, Is.True, "sanity: NOTBOOT set before reset");
            Sun3BootTranslator beforeReset = (Sun3BootTranslator)m.M68K.State.Translator!;

            m.Reset();

            Assert.That(m.EnableRegister.NotBoot, Is.False, "After Reset() NOTBOOT must be clear (boot mode active)");
            Assert.That(m.M68K.State.Translator, Is.SameAs(beforeReset),
                "Translator stays installed across reset -- only NOTBOOT and MMU state reset.");
        }

        [Test]
        public void ControlSpace_ReadsIdpromByte1ViaPhysicalBus()
        {
            // Post-translator path: the FC=3 chips live exclusively in the
            // ControlSpace bucket. Read at FC=3 address 0x00000001 lands on
            // the IDPROM chip (upper-4-bit decode = 0, low-5-bit = 1).
            // Sun-3/60 machine type byte = 0x17.
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            byte machineType = m.M68K.State.PhysicalBus!.ReadPhysical(0x0000_0001, Sun3Machine.SpaceControl);
            Assert.That(machineType, Is.EqualTo((byte)0x17),
                "ControlSpace at FC=3 addr 0x01 must return IDPROM byte 1 (machine type 0x17 for Sun-3/60).");
        }

        [Test]
        public void ControlSpace_WriteEnable_TogglesNotBootBit()
        {
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            // Write the Enable register through the ControlSpace surface at
            // FC=3 type 4 (upper nibble = 4 -> register type ENABLE).
            m.M68K.State.PhysicalBus!.WritePhysical(0x4000_0000, Sun3Machine.SpaceControl, 0x80);
            Assert.That(m.EnableRegister.Register, Is.EqualTo((byte)0x80));
            Assert.That(m.EnableRegister.NotBoot, Is.True,
                "Writing NOTBOOT through ControlSpace must set the live bit the translator consults.");
        }

        [Test]
        public void IdpromMachineType_MatchesVariant()
        {
            Sun3Machine sun3_60 = Sun3TestFixtureFactory.Create("60");
            Assert.That(sun3_60.Idprom[1], Is.EqualTo((byte)0x17));

            Sun3Machine sun3_50 = Sun3TestFixtureFactory.Create("50");
            Assert.That(sun3_50.Idprom[1], Is.EqualTo((byte)0x12));

            Sun3Machine sun3_260 = Sun3TestFixtureFactory.Create("260");
            Assert.That(sun3_260.Idprom[1], Is.EqualTo((byte)0x13));
        }
    }
}
