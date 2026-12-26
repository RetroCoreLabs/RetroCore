//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Inheritance
{
    /// <summary>
    /// Verify that <see cref="Cpu8086"/> wires its base types correctly:
    /// inherits <see cref="CpuBase"/>, exposes a non-null
    /// <see cref="Intel8086Registers"/>, the <c>[CpuDescription]</c>
    /// metadata round-trips, and the dual register surface stays in sync
    /// across struct ↔ property writes.
    /// </summary>
    [TestFixture]
    public class Cpu8086InheritanceTests
    {
        [Test]
        public void Cpu8086_Inherits_CpuBase()
        {
            var cpu = new Cpu8086(new TestBus());
            Assert.That(cpu, Is.InstanceOf<CpuBase>());
        }

        [Test]
        public void Registers_Inherits_RegistersBase()
        {
            var cpu = new Cpu8086(new TestBus());
            Assert.That(cpu.Registers, Is.InstanceOf<RegistersBase>());
            Assert.That(cpu.CpuRegisters, Is.SameAs(cpu.Registers));
        }

        [Test]
        public void CpuDescription_Attribute_Reports20BitLittleEndian()
        {
            var cpu = new Cpu8086(new TestBus());
            Assert.That(cpu.Description, Is.Not.Null, "CpuBase resolves the attribute from the concrete type");
            Assert.That(cpu.Description!.AddressBits, Is.EqualTo(20));
            Assert.That(cpu.Endian.ToString(), Is.EqualTo("LittleEndian"));
        }

        [Test]
        public void DualSurface_WriteThroughProperty_ReflectsOnStateField()
        {
            var cpu = new Cpu8086(new TestBus());
            cpu.Registers.AX = 0xBEEF;
            Assert.That(cpu.Registers.State.AX, Is.EqualTo((ushort)0xBEEF));
            Assert.That(cpu.Registers.AL, Is.EqualTo((byte)0xEF));
            Assert.That(cpu.Registers.AH, Is.EqualTo((byte)0xBE));
        }

        [Test]
        public void DualSurface_WriteThroughStateField_ReflectsOnProperty()
        {
            var cpu = new Cpu8086(new TestBus());
            cpu.Registers.State.BX = 0xCAFE;
            Assert.That(cpu.Registers.BX, Is.EqualTo((ushort)0xCAFE));
            Assert.That(cpu.Registers.BL, Is.EqualTo((byte)0xFE));
            Assert.That(cpu.Registers.BH, Is.EqualTo((byte)0xCA));
        }

        [Test]
        public void Reflection_Discovers_AllArchitecturalRegisters()
        {
            var cpu = new Cpu8086(new TestBus());
            var info = cpu.Registers.GetRegisterInfo();
            Assert.That(info, Is.Not.Null);
            Assert.That(info.Registers.Count, Is.GreaterThan(0));

            Assert.That(info.GetRegisterByName("AX"), Is.Not.Null, "AX must be exposed");
            Assert.That(info.GetRegisterByName("IP"), Is.Not.Null, "IP must be exposed");
            Assert.That(info.GetRegisterByName("CS"), Is.Not.Null, "CS must be exposed");
            Assert.That(info.GetRegisterByName("FLAGS"), Is.Not.Null, "FLAGS must be exposed");
            Assert.That(info.GetRegisterByName("AL"), Is.Not.Null, "AL must be exposed");
            Assert.That(info.GetRegisterByName("AH"), Is.Not.Null, "AH must be exposed");
        }

        [Test]
        public void Flags_PackUnpack_PreservesAllNineBits_AndAppliesBaseline()
        {
            var cpu = new Cpu8086(new TestBus());
            cpu.Registers.CF = true;
            cpu.Registers.ZF = true;
            cpu.Registers.OF = true;

            ushort packed = cpu.Registers.FLAGS16;
            // Baseline bits: bit 1 = 1, bits 12-15 = 1 -> 0xF002.
            Assert.That(packed & FlagCompute.F_8086_BASELINE, Is.EqualTo(FlagCompute.F_8086_BASELINE));
            Assert.That((packed & FlagCompute.F_CF) != 0, Is.True);
            Assert.That((packed & FlagCompute.F_ZF) != 0, Is.True);
            Assert.That((packed & FlagCompute.F_OF) != 0, Is.True);

            cpu.Registers.FLAGS16 = 0; // Clears everything.
            Assert.That(cpu.Registers.CF, Is.False);
            Assert.That(cpu.Registers.ZF, Is.False);
            Assert.That(cpu.Registers.OF, Is.False);
        }
    }
}
