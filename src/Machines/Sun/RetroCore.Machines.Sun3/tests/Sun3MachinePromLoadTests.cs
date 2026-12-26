//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// PROM loading regression: verify the Sun-3/60 v3.0.1 PROM bytes are
    /// resident at PA 0x0FEF0000 on both the flat-bus and the OBIO space,
    /// that the reset vectors match the documented values, and that
    /// MC68KCpu.Reset lands on the PROM entry point.
    /// </summary>
    [TestFixture]
    public class Sun3MachinePromLoadTests
    {
        private const uint PromBase = 0x0FEF_0000u;
        private const uint ExpectedSsp = 0x0FE6_0C00u;
        private const uint ExpectedPc = 0x0FEF_00EEu;

        [Test]
        public void FlatBus_PromBase_HasResetVectorPair()
        {
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            uint ssp = m.M68K.State.Bus.ReadMemory32(PromBase + 0);
            uint pc = m.M68K.State.Bus.ReadMemory32(PromBase + 4);
            Assert.That(ssp, Is.EqualTo(ExpectedSsp), "PROM[0..3] should be SSP 0x0FE60C00 (big endian)");
            Assert.That(pc, Is.EqualTo(ExpectedPc), "PROM[4..7] should be PC 0x0FEF00EE (big endian)");
        }

        [Test]
        public void ObmemSpace_PromBase_HasResetVectorPair()
        {
            // Sun-3 PROM lives in OBMEM (space=0), matching the legacy
            // MachineSun3Memory layout. The boot-mode FC=6 redirect in
            // Sun3BootTranslator returns space=OBMEM with PA = PROM_BASE |
            // (VA & PROM_MASK), so supervisor instruction fetches land on
            // this same PROM image.
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            uint ssp = m.M68K.State.PhysicalBus!.ReadPhysical32(PromBase + 0, Sun3Machine.SpaceObmem);
            uint pc = m.M68K.State.PhysicalBus!.ReadPhysical32(PromBase + 4, Sun3Machine.SpaceObmem);
            Assert.That(ssp, Is.EqualTo(ExpectedSsp));
            Assert.That(pc, Is.EqualTo(ExpectedPc));
        }

        [Test]
        public void Reset_LandsOnPromEntryPc_And_SspMatches()
        {
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            m.Reset();
            Assert.That(m.M68K.State.PC, Is.EqualTo(ExpectedPc), "After Reset PC must be the PROM entry point 0x0FEF00EE");
            // SSP is whichever stack pointer Reset selects -- the M68K uses
            // ISP/MSP depending on CPU level. Read the live A7 in supervisor
            // mode via the State Registers accessor.
            Assert.That(m.M68K.State.SSP, Is.EqualTo(ExpectedSsp), "After Reset SSP must be 0x0FE60C00");
        }
    }
}
