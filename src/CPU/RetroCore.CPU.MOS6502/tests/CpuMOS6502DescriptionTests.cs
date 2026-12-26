//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.CPU.MOS6502.Tests
{
    /// <summary>
    /// Regression guard for MOS 6502's <see cref="CpuDescriptionAttribute"/>.
    /// </summary>
    [TestFixture]
    public class CpuMOS6502DescriptionTests
    {
        [Test]
        public void CpuMOS6502_DeclaresCpuDescriptionAttribute()
        {
            CpuDescriptionAttribute? desc =
                (CpuDescriptionAttribute?)Attribute.GetCustomAttribute(
                    typeof(CpuMOS6502), typeof(CpuDescriptionAttribute), inherit: true);
            Assert.That(desc, Is.Not.Null, "CpuMOS6502 must carry [CpuDescription]");
        }

        [Test]
        public void CpuMOS6502_Description_DeclaresLittleEndian()
        {
            CpuDescriptionAttribute desc =
                (CpuDescriptionAttribute)Attribute.GetCustomAttribute(
                    typeof(CpuMOS6502), typeof(CpuDescriptionAttribute), inherit: true)!;
            Assert.That(desc.Endian, Does.Contain("ittle").IgnoreCase
                .Or.EqualTo("le").IgnoreCase,
                "MOS 6502 is little-endian");
            Assert.That(desc.AddressBits, Is.EqualTo(16));
        }
    }
}
