//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.CPU.Intel8080.Tests
{
    /// <summary>
    /// Regression guard for Intel 8080's <see cref="CpuDescriptionAttribute"/>.
    /// CpuBase reads the attribute to push the bus's endian; deleting it (or
    /// flipping the endian string) silently degrades every machine hosting the
    /// CPU. This fixture pins both the presence and the values.
    /// </summary>
    [TestFixture]
    public class Cpu8080DescriptionTests
    {
        [Test]
        public void Cpu8080_DeclaresCpuDescriptionAttribute()
        {
            CpuDescriptionAttribute? desc =
                (CpuDescriptionAttribute?)Attribute.GetCustomAttribute(
                    typeof(Cpu8080), typeof(CpuDescriptionAttribute), inherit: true);
            Assert.That(desc, Is.Not.Null, "Cpu8080 must carry [CpuDescription]");
        }

        [Test]
        public void Cpu8080_Description_DeclaresLittleEndian()
        {
            CpuDescriptionAttribute desc =
                (CpuDescriptionAttribute)Attribute.GetCustomAttribute(
                    typeof(Cpu8080), typeof(CpuDescriptionAttribute), inherit: true)!;
            Assert.That(desc.Endian, Does.Contain("ittle").IgnoreCase
                .Or.EqualTo("le").IgnoreCase,
                "Intel 8080 is little-endian");
            Assert.That(desc.AddressBits, Is.EqualTo(16));
        }
    }
}
