//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus;
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Round-trip tests for the functional-CPU oracle bridge (axis B). Proves that a
    /// <see cref="MacroOracleState"/> seeded INTO a real <see cref="CpuND500"/> via
    /// <see cref="MacroOracleNd500Bridge.ToNd500"/> reads back IDENTICALLY via
    /// <see cref="MacroOracleNd500Bridge.FromNd500"/> - registers AND the Z/C/S/O flags at
    /// their fixed ST1 bit positions. This pins the flag-parity assumption to executable
    /// evidence before the replay driver relies on it. Mirrors MacroOracleStateTests, which
    /// does the same round-trip on the microword side.
    /// </summary>
    [TestFixture]
    public class MacroOracleNd500BridgeTests
    {
        // A real CpuND500 needs a system bus over some memory; 1 MB is plenty for a pure
        // register round-trip (no instruction is executed here). Same construction the
        // ND-500 instruction test base uses.
        private static CpuND500 NewCpu()
        {
            GenericMachineMemory mem = new GenericMachineMemory(1 * 1024 * 1024);
            // SystemBusAdapter is marked obsolete in favour of MachineBuilder, but it is still
            // exactly what the ND-500 instruction test base uses to spin up a bare CpuND500 over
            // plain memory; a full MachineBuilder is overkill for a register round-trip. Suppress
            // the deprecation locally rather than drag in the machine layer. NOTE: fully-qualify
            // Registers - the microword engine ALSO has a type named Registers in scope here.
#pragma warning disable CS0618 // SystemBusAdapter deprecated
            SystemBusAdapter bus = new SystemBusAdapter(mem);
#pragma warning restore CS0618
            CpuND500 cpu = new CpuND500(new RetroCore.CPU.ND500.Registers(), bus);
            cpu.Generation = RetroCore.CPU.ND500.Servicer.Nd500Generation.ND5000;   // compared with the ND-5000 microcode
            return cpu;
        }

        [Test]
        public void ToNd500_ThenFromNd500_RoundTripsRegisters()
        {
            CpuND500 cpu = NewCpu();
            MacroOracleState seed = new MacroOracleState { P = 0x00012340, L = 0x0055AA00 };
            for (int i = 0; i < 4; i++)
            {
                seed.X[i] = 0x11110000u + (uint)i;   // distinct per-bank patterns so a
                seed.A[i] = 0x22220000u + (uint)i;   // mis-wired index (e.g. A written into E)
                seed.E[i] = 0x33330000u + (uint)i;   // shows up as a mismatch, not a false pass
            }

            MacroOracleNd500Bridge.ToNd500(cpu, seed);
            MacroOracleState back = MacroOracleNd500Bridge.FromNd500(cpu);

            Assert.That(back.Diff(seed), Is.Empty, "register/flag round-trip through CpuND500 must be lossless");
        }

        [Test]
        public void ToNd500_ThenFromNd500_RoundTripsAllFlagCombinations()
        {
            CpuND500 cpu = NewCpu();
            // Exhaustively round-trip every Z/C/S/O combination: proves each flag lands on its
            // OWN ST1 bit (5/6/7/9) and no two alias. 16 combinations.
            for (int bits = 0; bits < 16; bits++)
            {
                MacroOracleState seed = new MacroOracleState
                {
                    Zro = (bits & 1) != 0 ? 1 : 0,
                    Cry = (bits & 2) != 0 ? 1 : 0,
                    Sgn = (bits & 4) != 0 ? 1 : 0,
                    Ovfl = (bits & 8) != 0 ? 1 : 0,
                };
                MacroOracleNd500Bridge.ToNd500(cpu, seed);
                MacroOracleState back = MacroOracleNd500Bridge.FromNd500(cpu);
                Assert.That(back.Diff(seed), Is.Empty, $"flag round-trip failed for combo {bits:X}");
            }
        }

        [Test]
        public void FlagBits_MatchTheFixedNd500Layout()
        {
            // Pin the ACTUAL ST1 bit positions to evidence: set one flag at a time and read the
            // raw ST1 word back through the register contract; assert exactly the expected bit.
            CpuND500 cpu = NewCpu();
            IND500Cpu icpu = cpu;

            MacroOracleNd500Bridge.ToNd500(cpu, new MacroOracleState { Zro = 1 });
            Assert.That(icpu.ReadRegister(IND500Cpu.ND500Register.ST1), Is.EqualTo(1u << 5), "Z must be ST1 bit 5");

            MacroOracleNd500Bridge.ToNd500(cpu, new MacroOracleState { Cry = 1 });
            Assert.That(icpu.ReadRegister(IND500Cpu.ND500Register.ST1), Is.EqualTo(1u << 6), "C must be ST1 bit 6");

            MacroOracleNd500Bridge.ToNd500(cpu, new MacroOracleState { Sgn = 1 });
            Assert.That(icpu.ReadRegister(IND500Cpu.ND500Register.ST1), Is.EqualTo(1u << 7), "S must be ST1 bit 7");

            MacroOracleNd500Bridge.ToNd500(cpu, new MacroOracleState { Ovfl = 1 });
            Assert.That(icpu.ReadRegister(IND500Cpu.ND500Register.ST1), Is.EqualTo(1u << 9), "O must be ST1 bit 9");
        }
    }
}
