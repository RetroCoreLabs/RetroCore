//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Phase O1 (ORACLE-VALIDATION-PLAN-2026-07-21.md): the canonical macro-visible state
    /// map round-trips through the microword CpuND5000UC without loss. This is the gate that
    /// lets the oracle seed BOTH engines from one identical state and compare their results.
    /// (The CpuND500 adapter + the flag-parity pin follow once the Emulated.HW reference is
    /// committed - see MacroOracleState remarks.)
    /// </summary>
    [TestFixture]
    public class MacroOracleStateTests
    {
        /// <summary>
        /// FromMicro after ToMicro reproduces every architectural field exactly (P/L, the
        /// X/A/E banks in WRF encoding order, and the four main-status flags).
        /// </summary>
        [Test]
        public void StateMap_RoundTripsThroughMicroword_NoLoss()
        {
            MacroOracleState src = new MacroOracleState
            {
                P = 0x00006000,
                L = 0x00001234,
                Zro = 1,
                Sgn = 0,
                Cry = 1,
                Ovfl = 0,
            };
            for (int i = 0; i < 4; i++)
            {
                src.X[i] = 0x1000_0000u + (uint)i;
                src.A[i] = 0x2000_0000u + (uint)i;
                src.E[i] = 0x3000_0000u + (uint)i;
            }

            CpuND5000UC cpu = new CpuND5000UC();
            src.ToMicro(cpu);
            MacroOracleState back = MacroOracleState.FromMicro(cpu);

            Assert.That(back.Diff(src), Is.Empty, "round-trip must reproduce every field");
        }

        /// <summary>
        /// The WRF encoding order is honoured: X/A/E land in the exact Wrf slots the microword
        /// engine reads (X1-X4=0..3, A1-A4=4..7, E1-E4=12..15), so a value seeded as A2 is read
        /// back as A2 and not, say, SC-something.
        /// </summary>
        [Test]
        public void StateMap_PlacesBanksAtCorrectWrfSlots()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            MacroOracleState s = new MacroOracleState();
            s.X[0] = 0xAAAA0001; // X1
            s.A[1] = 0xBBBB0002; // A2
            s.E[3] = 0xCCCC0003; // E4
            s.ToMicro(cpu);

            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(0xAAAA0001u), "X1 -> Wrf[0]");
            Assert.That(cpu.Regs.Wrf[5], Is.EqualTo(0xBBBB0002u), "A2 -> Wrf[5]");
            Assert.That(cpu.Regs.Wrf[15], Is.EqualTo(0xCCCC0003u), "E4 -> Wrf[15]");
        }

        /// <summary>
        /// The branch-free "nonzero = set" flag storage is normalised to strict 0/1 on the way
        /// out, so a microword flag left as 0x8000 compares equal to a functional-CPU flag of 1.
        /// </summary>
        [Test]
        public void StateMap_NormalisesFlagsToZeroOne()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Regs.Zro = 0x8000;   // any nonzero
            cpu.Regs.Sgn = 0;
            cpu.Regs.Cry = 42;
            cpu.Regs.Ovfl = 0;

            MacroOracleState s = MacroOracleState.FromMicro(cpu);

            Assert.That(s.Zro, Is.EqualTo(1));
            Assert.That(s.Sgn, Is.EqualTo(0));
            Assert.That(s.Cry, Is.EqualTo(1));
            Assert.That(s.Ovfl, Is.EqualTo(0));
        }
    }
}
