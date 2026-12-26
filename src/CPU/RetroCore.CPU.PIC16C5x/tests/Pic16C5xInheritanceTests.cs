//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;
using NUnit.Framework;

namespace RetroCore.CPU.PIC16C5x.Tests
{
    /// <summary>
    /// Smoke tests proving the PIC16C5x CPU sits correctly on the
    /// <see cref="CpuBase"/> / <see cref="RegistersBase"/> hierarchy: base fields are
    /// populated, the typed accessors avoid casts, registers reflect their attribute
    /// metadata, and a reset returns the machine to the documented clean state.
    /// </summary>
    [TestFixture]
    public class Pic16C5xInheritanceTests
    {
        private static Pic16C5xCpu NewCpu(Pic16C5xVariant variant = Pic16C5xVariant.Pic1654S)
        {
            return new Pic16C5xCpu(new Pic16C5xTestFixture.NullBus(), variant);
        }

        [Test]
        public void Cpu_Is_CpuBase()
        {
            Pic16C5xCpu cpu = NewCpu();
            Assert.That(cpu, Is.InstanceOf<CpuBase>());
        }

        [Test]
        public void Bus_MatchesConstructorArgument()
        {
            Pic16C5xTestFixture.NullBus bus = new Pic16C5xTestFixture.NullBus();
            Pic16C5xCpu cpu = new Pic16C5xCpu(bus);
            Assert.That(cpu.Bus, Is.SameAs(bus));
        }

        [Test]
        public void CpuRegisters_IsConcreteType_ViaImplicitUpcast()
        {
            Pic16C5xCpu cpu = NewCpu();
            Assert.That(cpu.CpuRegisters, Is.InstanceOf<Pic16C5xRegisters>());
            Assert.That(cpu.CpuRegisters, Is.SameAs(cpu.Registers));
        }

        [Test]
        public void Registers_ExposesConcreteType_WithoutCast()
        {
            Pic16C5xCpu cpu = NewCpu();
            cpu.Registers.W = 0xAB;
            Assert.That(cpu.Registers.W, Is.EqualTo((byte)0xAB));
        }

        [Test]
        public void Variant_DefaultsToPic1654S()
        {
            Pic16C5xCpu cpu = new Pic16C5xCpu(new Pic16C5xTestFixture.NullBus());
            Assert.That(cpu.Variant, Is.EqualTo(Pic16C5xVariant.Pic1654S));
        }

        [Test]
        public void Endian_IsLittleEndian()
        {
            Pic16C5xCpu cpu = NewCpu();
            Assert.That(cpu.Endian, Is.EqualTo(Endian.LittleEndian));
        }

        [Test]
        public void Pic1654S_ClockDivider_Is8()
        {
            // PIC1654S override: this part divides the oscillator by 8, not 4.
            Pic16C5xCpu cpu = NewCpu(Pic16C5xVariant.Pic1654S);
            Assert.That(cpu.ClockDivider, Is.EqualTo(8));
        }

        [Test]
        public void Pic16C54_ClockDivider_Is4()
        {
            Pic16C5xCpu cpu = NewCpu(Pic16C5xVariant.Pic16C54);
            Assert.That(cpu.ClockDivider, Is.EqualTo(4));
        }

        [Test]
        public void AddressMask_MatchesProgramWidth()
        {
            // PIC1654S: 9-bit program counter → 0x1FF.
            Assert.That(NewCpu(Pic16C5xVariant.Pic1654S).AddressMask, Is.EqualTo(0x1FFu));
            // PIC16C56: 10-bit → 0x3FF; PIC16C57: 11-bit → 0x7FF.
            Assert.That(NewCpu(Pic16C5xVariant.Pic16C56).AddressMask, Is.EqualTo(0x3FFu));
            Assert.That(NewCpu(Pic16C5xVariant.Pic16C57).AddressMask, Is.EqualTo(0x7FFu));
        }

        [Test]
        public void GetRegisterInfo_FindsAttributedRegisters()
        {
            Pic16C5xCpu cpu = NewCpu();
            RegisterInfo info = cpu.Registers.GetRegisterInfo();
            Assert.That(info, Is.Not.Null);
            Assert.That(info.Flags, Is.Not.Null.And.Not.Empty); // PIC flag string from the override
        }

        [Test]
        public void GetRegisterLayout_OrdersGroups_Core_Main_Control()
        {
            Pic16C5xCpu cpu = NewCpu();
            RegisterLayout layout = cpu.Registers.GetRegisterLayout();
            Assert.That(layout.Groups, Has.Count.GreaterThanOrEqualTo(3));
            Assert.That(layout.Groups[0].GroupName, Is.EqualTo("Core"));
            Assert.That(layout.Groups[1].GroupName, Is.EqualTo("Main"));
        }

        [Test]
        public void Flags_RoundTripViaString()
        {
            Pic16C5xCpu cpu = NewCpu();
            cpu.Registers.CF = true;
            cpu.Registers.DC = false;
            cpu.Registers.ZF = true;
            cpu.Registers.PD = false;
            cpu.Registers.TO = true;

            string rendered = cpu.Registers.GetFlagsAsString();
            Assert.That(rendered, Is.EqualTo("CdZpT"));

            Pic16C5xRegisters rebuilt = new Pic16C5xRegisters(Pic16C5xVariantProfile.Resolve(Pic16C5xVariant.Pic1654S));
            rebuilt.SetFlagsFromString(rendered);
            Assert.That(rebuilt.CF, Is.True);
            Assert.That(rebuilt.DC, Is.False);
            Assert.That(rebuilt.ZF, Is.True);
            Assert.That(rebuilt.PD, Is.False);
            Assert.That(rebuilt.TO, Is.True);
        }

        [Test]
        public void Reset_ClearsBaseCounters_And_SetsResetVector()
        {
            Pic16C5xCpu cpu = NewCpu();
            cpu.ExecuteOne();
            cpu.Reset();

            // PIC resets to the TOP of program memory (program_mask = 0x1FF for the 1654S).
            Assert.That(cpu.Registers.PC, Is.EqualTo(0x1FFu));
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE));
            Assert.That(cpu.TotalInstructionsExecuted, Is.EqualTo(0));
            Assert.That(cpu.TotalCycles, Is.EqualTo(0));
        }
    }
}
