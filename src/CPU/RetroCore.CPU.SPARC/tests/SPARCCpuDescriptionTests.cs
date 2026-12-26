//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests
{
    /// <summary>
    /// Regression guard for SPARC's <see cref="CpuDescriptionAttribute"/>.
    /// CpuBase reads the attribute to push the bus's endian; deleting it
    /// (or flipping the endian string) silently degrades every machine
    /// hosting the CPU. This fixture pins both the presence and the
    /// values.
    /// </summary>
    [TestFixture]
    public class SPARCCpuDescriptionTests
    {
        [Test]
        public void SPARCCpu_DeclaresCpuDescriptionAttribute()
        {
            CpuDescriptionAttribute? desc =
                (CpuDescriptionAttribute?)System.Attribute.GetCustomAttribute(
                    typeof(SPARCCpu), typeof(CpuDescriptionAttribute), inherit: true);
            Assert.That(desc, Is.Not.Null, "SPARCCpu must carry [CpuDescription]");
        }

        [Test]
        public void SPARCCpu_Endian_IsBigEndian()
        {
            TestBus bus = new TestBus(0x10000);
            SPARCCpu cpu = new SPARCCpu(bus, CpuLevel.MB86900);
            Assert.That(cpu.Endian, Is.EqualTo(Endian.BigEndian));
            Assert.That(bus.GetEndian(), Is.EqualTo(Endian.BigEndian),
                "CpuBase must push BigEndian to the bus on construction");
        }

        [Test]
        public void SPARCCpu_Description_HasExpectedValues()
        {
            TestBus bus = new TestBus(0x10000);
            SPARCCpu cpu = new SPARCCpu(bus, CpuLevel.MB86900);
            Assert.That(cpu.Description, Is.Not.Null);
            Assert.That(cpu.Description!.AddressBits, Is.EqualTo(32));
            Assert.That(cpu.Description.NumericPresentation, Is.EqualTo("Hex"));
        }
    }
}
