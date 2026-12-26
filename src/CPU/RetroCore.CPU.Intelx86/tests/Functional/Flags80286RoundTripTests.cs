//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Focused regression tests isolating the 80286 FLAGS round-trip, written while
// diagnosing a SingleStepTests/80286 NOP divergence where initial FLAGS 0x0887
// (CF+OF+PF+SF) read back as 0x0086 (CF+OF lost) after a no-op NOP.
//

using RetroCore.Abstractions.Cpu;
using RetroCore.CPU.Intelx86.Tests.Functional.Moo;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Functional
{
    /// <summary>
    /// Pins the 80286 FLAGS pack/unpack round-trip and its preservation across
    /// a NOP, isolating CPU behaviour from the MOO harness.
    /// </summary>
    [TestFixture]
    [Category("Functional")]
    public class Flags80286RoundTripTests
    {
        /// <summary>Unpacking then packing 0x0887 on an 80286 must be the identity.</summary>
        [Test]
        public void UnpackThenPack_0887_IsIdentity()
        {
            MooFlatBus bus = new MooFlatBus();
            Cpu8086 cpu = new Cpu8086(bus, CpuLevel.Intel80286);
            cpu.Reset();

            FlagCompute.UnpackFlags(ref cpu.Registers.State, 0x0887);
            ushort packed = FlagCompute.PackFlags(ref cpu.Registers.State);

            Assert.That(packed, Is.EqualTo((ushort)0x0887));
        }

        /// <summary>A single NOP must preserve FLAGS 0x0887 on the 80286.</summary>
        [Test]
        public void Nop_Preserves_0887()
        {
            MooFlatBus bus = new MooFlatBus();
            Cpu8086 cpu = new Cpu8086(bus, CpuLevel.Intel80286);
            cpu.Reset();

            // Put a NOP (0x90) at CS:IP = 0000:0100 and point the CPU at it.
            cpu.Registers.State.CS = 0x0000;
            cpu.Registers.State.IP = 0x0100;
            bus.Memory[0x0100] = 0x90;
            FlagCompute.UnpackFlags(ref cpu.Registers.State, 0x0887);

            cpu.ExecuteOne();

            ushort packed = FlagCompute.PackFlags(ref cpu.Registers.State);
            Assert.That(packed, Is.EqualTo((ushort)0x0887));
        }
    }
}
